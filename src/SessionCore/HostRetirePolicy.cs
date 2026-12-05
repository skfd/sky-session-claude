namespace SessionCore;

/// <summary>What the keeper makes of one live host: keep it, or take it down, and why.</summary>
public sealed record HostRetireVerdict
{
    public required RemoteControlHost Host { get; init; }

    /// <summary>
    /// The project no longer wants a host: it has gone quiet, or has been set aside. True for
    /// every host that is retired, and for the ones held back from it, whose reason says what
    /// is holding them.
    /// </summary>
    public required bool Unwanted { get; init; }

    /// <summary>Take it down now.</summary>
    public required bool Retire { get; init; }

    public required string Reason { get; init; }
}

/// <summary>
/// Which standby hosts have outlived their project.
///
/// Standby opens a host in every project worked in this week, and the keeper puts back any
/// that go down, but nothing used to take one away. A host lives as long as the machine stays
/// up, so on a laptop that is not rebooted for a fortnight the phone list grew into every
/// project of the fortnight, and a project set aside on purpose stayed reachable until the
/// next reboot anyway. Reboots were the only retirement there was.
///
/// So a host goes when its project no longer wants one — no turn there for
/// <see cref="QuietFor"/>, or the project parked, done or automated — and only when nothing
/// is lost by it. That last part is stricter than a restart's: a restart puts the host back,
/// and retirement does not, so a host serving any conversation at all is left up, however
/// idle that conversation is. What the phone loses is the folder's row; its old
/// conversations stay in their transcripts and come back with the next host in the folder.
///
/// Three kinds of host are never retired, whatever the project's age:
/// <list type="bullet">
/// <item>A host somebody started by hand, without standby's name prefix. Not ours to end.</item>
/// <item>A host up less than <see cref="Grace"/>. <c>standby --in</c> and the rc skill start a
/// host carrying standby's flags in whatever folder they are pointed at, old or parked, and
/// pointing at a folder beats any rule about it. A day is long enough to have used it, and
/// short on purpose: every <c>restart --stale</c> starts the clock again.</item>
/// <item>A host whose project's age is unknown — no session in its folder that the scan can
/// see. Unknown is not quiet.</item>
/// </list>
///
/// Pure, like <see cref="HostRestartPolicy"/>: the caller supplies the scan, the standing and
/// the host's look, and gets back a verdict it can print without touching anything.
/// </summary>
public static class HostRetirePolicy
{
    /// <summary>
    /// How long a project goes without a turn before its host is retired. Longer than the
    /// window standby opens with, so a host is never taken down for a project the sweep
    /// would open again: a project at the edge of the week keeps its host a few days more.
    /// </summary>
    public static readonly TimeSpan QuietFor = Standby.DefaultWindow + TimeSpan.FromDays(3);

    /// <summary>A host younger than this was just asked for, whatever its project's age.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(24);

    /// <param name="host">The live host.</param>
    /// <param name="lastActive">
    /// The newest turn in any session in the host's folder, or null when there is none —
    /// see <see cref="LastActiveByFolder"/>.
    /// </param>
    /// <param name="standing">The operator's standing for the folder.</param>
    /// <param name="look">What the host is serving and the verdict on it (<see cref="HostRestartPolicy.LookAt"/>).</param>
    /// <param name="now">The clock, injected so a test can pick one.</param>
    public static HostRetireVerdict Judge(
        RemoteControlHost host,
        DateTime? lastActive,
        Standing standing,
        HostRestartPolicy.Look look,
        DateTime now)
    {
        if (ProcessCommandLine.ArgumentsOf(host.CommandLine) is not { Length: > 0 } arguments
            || !LaunchLine.IsStandbys(arguments))
            return Keep(host, "started by hand, not by standby");

        string? unwanted = standing != Standing.Active
            ? $"{ProjectStanding.ToWire(standing)} — set aside on purpose"
            : lastActive is { } quiet && now - quiet >= QuietFor
                ? $"last turn {Ago(now - quiet)}"
                : null;

        if (unwanted is null)
            return Keep(host, lastActive is { } last
                ? $"last turn {Ago(now - last)}"
                : "no session found in its folder, so how long it has been quiet is unknown");

        if (host.Started is not { } started)
            return Held(host, unwanted, "cannot tell how long it has been up");

        if (now - started < Grace)
            return Held(host, unwanted, "up less than a day, so it may have just been asked for");

        // Stricter than the restart verdict on purpose: Safe still allows idle conversations,
        // and a restart brings them a host back where retirement does not.
        if (look.Serving.Count > 0)
            return Held(host, unwanted, look.Serving.Count == 1
                ? "serving a conversation, which would go with it"
                : $"serving {look.Serving.Count} conversations, which would go with it");

        if (look.Verdict.Safety != SweepSafety.Safe)
            return Held(host, unwanted, look.Verdict.Reason);

        return new HostRetireVerdict { Host = host, Unwanted = true, Retire = true, Reason = unwanted };
    }

    /// <summary>
    /// The newest turn per folder across every scanned session, keyed by folder in any
    /// spelling. Its own fold rather than <see cref="Standby.Decide"/>'s, which drops what is
    /// older than the window — exactly the sessions this needs to see.
    /// </summary>
    public static IReadOnlyDictionary<string, DateTime> LastActiveByFolder(IEnumerable<SessionInfo> sessions)
    {
        var newest = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            if (session.RealCwd is not { Length: > 0 } cwd) continue;
            var key = Key(cwd);
            if (!newest.TryGetValue(key, out var seen) || session.LastActive > seen)
                newest[key] = session.LastActive;
        }
        return newest;
    }

    /// <summary>A folder's entry in <see cref="LastActiveByFolder"/>, or null.</summary>
    public static DateTime? LastActiveIn(IReadOnlyDictionary<string, DateTime> byFolder, string folder) =>
        byFolder.TryGetValue(Key(folder), out var last) ? last : null;

    /// <summary>"14 days ago", "today" — coarse on purpose, it is a log line.</summary>
    private static string Ago(TimeSpan span) =>
        span.TotalDays >= 2 ? $"{(int)span.TotalDays} days ago"
        : span.TotalDays >= 1 ? "yesterday"
        : "today";

    private static HostRetireVerdict Keep(RemoteControlHost host, string reason) =>
        new() { Host = host, Unwanted = false, Retire = false, Reason = reason };

    private static HostRetireVerdict Held(RemoteControlHost host, string unwanted, string holding) =>
        new() { Host = host, Unwanted = true, Retire = false, Reason = $"{unwanted} — not retired: {holding}" };

    private static string Key(string folder) => folder.Replace('/', '\\').TrimEnd('\\');
}
