using System.Text.Json;

namespace SessionCore;

/// <summary>A terminal session with Remote Control on, as the last look saw it.</summary>
/// <param name="Missing">
/// The last look did not find it, the one before did. It is dropped if the next look misses
/// it too.
/// </param>
public sealed record OpenTerminal(string SessionId, string? Name, bool Missing = false);

/// <summary>The terminals that were open, and which sign-in they were open in.</summary>
public sealed record TerminalSnapshot(DateTime SignedInUtc, IReadOnlyList<OpenTerminal> Open);

/// <summary>A terminal that was open before the restart and is not being reopened.</summary>
public sealed record TerminalSkip(string Name, string Reason);

/// <summary>What sign-in reopens, and what it leaves closed and why.</summary>
public sealed record ReopenPlan(IReadOnlyList<SessionInfo> Open, IReadOnlyList<TerminalSkip> Skipped)
{
    public static readonly ReopenPlan Nothing = new([], []);
}

/// <summary>
/// Puts back, at sign-in, the Remote Control terminals a restart took down.
///
/// A host comes back by itself (the sign-in standby) and serves its conversations again. A
/// session opened in a terminal has no host: it is bridged by its own process, and when that
/// goes, the phone and the desktop app show the conversation crossed out until somebody runs
/// <c>claude --resume</c> on it. On 2026-12-15 Windows Update restarted the PC and four of them
/// stayed that way until they were resumed by hand.
///
/// So the keeper calls <see cref="Observe"/> every minute, which writes down the ones that are
/// open, and a <c>--standby</c> start calls <see cref="Plan"/> once, before the keeper's first
/// look overwrites the file. Only a snapshot from an earlier sign-in counts: Sky is also
/// started with <c>--standby</c> after every publish, when nothing has been lost.
///
/// Only unfinished sessions come back (<see cref="WhyOver"/>). Reopening runs no turn: the
/// session sits at its prompt, reachable, as it did before.
/// </summary>
public static class OpenTerminals
{
    public static string Path { get; } =
        System.IO.Path.Combine(DispositionStore.DefaultDir(), "open-terminals.json");

    // --- the snapshot ------------------------------------------------------

    /// <summary>
    /// Write down what is open now. The file is only touched when the answer changed. A file
    /// that cannot be written is left for the next look: this runs in the keeper's turn, and
    /// putting hosts back matters more than one minute of this list.
    /// </summary>
    public static void Observe(IEnumerable<LiveSession> live, DateTime? signedInUtc, string? path = null)
    {
        // Not knowing which sign-in this is, a later start could not tell a restart from a
        // publish, and reopening something closed on purpose is the worse mistake.
        if (signedInUtc is not { } signedIn) return;

        path ??= Path;
        var last = Read(path);
        var next = Next(last, live, signedIn);
        if (last is not null && last.SignedInUtc == next.SignedInUtc && last.Open.SequenceEqual(next.Open)) return;

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var draft = path + ".tmp";
            File.WriteAllText(draft, JsonSerializer.Serialize(next));
            File.Move(draft, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The snapshot after one more look. A session that is gone stays for one look marked
    /// <see cref="OpenTerminal.Missing"/>: a shutdown can end the terminals before it ends Sky,
    /// and a look landing in between would otherwise record an empty desktop.
    /// </summary>
    public static TerminalSnapshot Next(TerminalSnapshot? last, IEnumerable<LiveSession> live, DateTime signedInUtc)
    {
        var open = live
            .Where(s => s.InTerminal && s.RemoteControl)
            .DistinctBy(s => s.SessionId, StringComparer.OrdinalIgnoreCase)
            .Select(s => new OpenTerminal(s.SessionId, s.Name))
            .ToList();

        if (last is not null && last.SignedInUtc == signedInUtc)
            open.AddRange(last.Open
                .Where(was => !was.Missing
                    && !open.Any(o => string.Equals(o.SessionId, was.SessionId, StringComparison.OrdinalIgnoreCase)))
                .Select(was => was with { Missing = true })
                .ToList());

        return new TerminalSnapshot(
            signedInUtc, open.OrderBy(o => o.SessionId, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The snapshot on disk, or null when there is none or it will not parse.</summary>
    public static TerminalSnapshot? Read(string? path = null)
    {
        path ??= Path;
        try
        {
            return File.Exists(path)
                && JsonSerializer.Deserialize<TerminalSnapshot>(File.ReadAllText(path)) is { Open: not null } read
                    ? read
                    : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // --- sign-in -----------------------------------------------------------

    /// <summary>
    /// What to reopen. Nothing when the snapshot is from this same sign-in, or when Windows
    /// will not say which sign-in this is.
    /// </summary>
    /// <param name="isHeld">Whether something already runs the session (see <see cref="SessionReviver.Holders"/>).</param>
    public static ReopenPlan Plan(
        TerminalSnapshot? last,
        DateTime? signedInUtc,
        IEnumerable<SessionInfo> sessions,
        SharedStores stores,
        Func<string, bool> isHeld)
    {
        if (last is null || signedInUtc is not { } signedIn || last.SignedInUtc == signedIn)
            return ReopenPlan.Nothing;

        var byId = new Dictionary<string, SessionInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in sessions) byId[info.SessionId] = info;

        var open = new List<SessionInfo>();
        var skipped = new List<TerminalSkip>();
        foreach (var was in last.Open)
        {
            var info = byId.GetValueOrDefault(was.SessionId);
            var why = info is null ? "nothing was ever typed into it"
                : WhyOver(info, stores)
                ?? (info.RealCwd is not { } folder || info.Command.Length == 0 ? "its folder is not known"
                    : !Directory.Exists(folder) ? "its folder is gone"
                    : isHeld(info.SessionId) ? "it is open already"
                    : null);

            if (why is null) open.Add(info!);
            else skipped.Add(new TerminalSkip(info?.Title ?? was.Name ?? was.SessionId, why));
        }
        return new ReopenPlan(open, skipped);
    }

    /// <summary>
    /// Why a session is over, or null while it is unfinished.
    ///
    /// The operator's mark comes first, then the session's own standing claim, and only then
    /// the classifier. That last order matters: a session that ends on a clean report while it
    /// waits for something from you reads <c>complete</c>, and its <c>blocked</c> claim is the
    /// only thing that says otherwise. One of the four lost on 2026-12-15 was exactly that.
    /// </summary>
    public static string? WhyOver(SessionInfo info, SharedStores stores)
    {
        if (stores.Dispositions.Get(info.SessionId) is var mark && mark == Disposition.Done) return "marked done";
        if (mark == Disposition.Abandoned) return "abandoned";
        if (info.RealCwd is { } folder && stores.Standings.Of(folder) is var standing && standing != Standing.Active)
            return $"its project is {ProjectStanding.ToWire(standing)}";
        if (info.ClearedAway) return "cleared away with /clear";
        if (info.Unattended) return "nobody ever typed into it";

        if (stores.Declarations.Get(info.SessionId) is { } claim && claim.StillStands(info))
        {
            if (claim.Settles(info)) return "it said it was finished";
            if (claim.State is Declared.Blocked or Declared.Runnable) return null;
        }
        return info.Complete ? "it was finished" : null;
    }

    /// <summary>
    /// Open them as tabs of the session window, in one go (see
    /// <see cref="TerminalLauncher.StartTabs"/> for why it has to be one).
    /// </summary>
    public static void Reopen(ReopenPlan plan, NameStore names) =>
        TerminalLauncher.StartTabs(
            plan.Open
                .Select(info => new TerminalTab(info.RealCwd!, null, SessionResume.Plan(info, names).Command!))
                .ToList(),
            TerminalLauncher.SessionWindow);
}
