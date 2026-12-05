using System.Text.Json;
using System.Text.RegularExpressions;

namespace SessionCore;

/// <summary>
/// Keeps a mass start of hosts off the phone's session list.
///
/// Every <c>claude rc</c> host pre-creates one session, and that session is a row on the
/// phone, named <c>&lt;project&gt;-&lt;word&gt;-&lt;word&gt;</c>, with nothing in it. Standby leaves the
/// pre-creation on because it is also what lets a host come back on its old environment (see
/// <see cref="ClaudeLaunch.Host"/>). One row is right when you asked for a host by name
/// (<c>standby --in</c>, the rc skill, <c>restart --host</c>): it is the session you are about
/// to open. Eighteen rows are not right after a sweep, the keeper putting back hosts lost to
/// a Wi-Fi drop, or <c>restart --stale</c>. On 2026-12-05 one outage left fourteen of them.
///
/// So a mass start calls <see cref="Expect"/> for its folders, and the keeper calls
/// <see cref="Settle"/> every minute. Settle waits for each folder's new host to write its
/// <c>bridge-pointer.json</c>, which names the pre-created session. It then archives that
/// session on the server, but only if the row is still untouched: the title is still the
/// generated one and no turn is running. Archiving only hides the row. The host keeps
/// serving, and the environment the pointer names is still reused next time.
///
/// The queue is a file because the CLI's sweeps exit long before the host has registered,
/// and Sky's keeper is what is still running a minute later.
/// </summary>
public static class QuietRows
{
    /// <summary>How long a folder waits for its host's row before it is given up on.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(20);

    /// <summary>
    /// How far a host's start may precede the <see cref="Expect"/> call that asked for it: the
    /// launcher types the line before the caller gets to record it.
    /// </summary>
    public static readonly TimeSpan Slack = TimeSpan.FromSeconds(30);

    public static string Path { get; } =
        System.IO.Path.Combine(DispositionStore.DefaultDir(), "quiet-rows.json");

    private static readonly object Gate = new();

    /// <summary>One folder whose next host's pre-created row should not stay on the phone.</summary>
    public sealed record Pending(string Folder, DateTime SinceUtc);

    /// <summary>What <c>bridge-pointer.json</c> says: which session a host pre-created, and the host's pid.</summary>
    public sealed record Pointer(string SessionId, int Pid, string Dir);

    /// <summary>
    /// The row on the server, as much of it as the judgement needs. <paramref name="Activity"/>
    /// is how long after its creation the row's last event came, or null when the server did
    /// not say. Every untouched row looked at on 2026-12-05 had none at all, hours later.
    /// </summary>
    public sealed record Row(string Status, string? WorkerStatus, string? Title, TimeSpan? Activity = null);

    /// <summary>More activity on a row than this, and somebody has been in it.</summary>
    public static readonly TimeSpan Stir = TimeSpan.FromMinutes(1);

    public enum Call
    {
        /// <summary>The host has not come up, or has not written its pointer yet. Look next minute.</summary>
        Wait,
        /// <summary>Untouched: archive it.</summary>
        Archive,
        /// <summary>Somebody is using it. It stays, and the folder leaves the queue.</summary>
        Leave,
        /// <summary>Nothing left to do: archived already, gone, or waited for too long.</summary>
        Done,
    }

    // --- the queue ---------------------------------------------------------

    /// <summary>Ask for the rows of the hosts about to come up in these folders to be archived.</summary>
    public static void Expect(IEnumerable<string> folders, DateTime nowUtc, string? path = null)
    {
        var add = folders.Select(f => new Pending(f, nowUtc)).ToList();
        if (add.Count == 0) return;
        Update(path ?? Path, pending => pending
            .Where(p => !add.Any(a => RemoteControlHosts.SameFolder(a.Folder, p.Folder)))
            .Concat(add)
            .ToList());
    }

    /// <summary>
    /// Take folders off the queue: a host you just asked for by name keeps its row, even when
    /// an earlier sweep's entry for that folder is still waiting. That is when people use rc,
    /// right after the sweep's host died.
    /// </summary>
    public static void Forget(IEnumerable<string> folders, string? path = null)
    {
        var drop = folders.ToList();
        if (drop.Count == 0) return;
        Update(path ?? Path, pending => pending
            .Where(p => !drop.Any(d => RemoteControlHosts.SameFolder(d, p.Folder)))
            .ToList());
    }

    public static IReadOnlyList<Pending> Read(string? path = null)
    {
        lock (Gate) return Load(path ?? Path);
    }

    private static void Update(string path, Func<List<Pending>, List<Pending>> change)
    {
        try
        {
            lock (Gate)
            {
                var next = change(Load(path));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (next.Count == 0) File.Delete(path);
                else File.WriteAllText(path, JsonSerializer.Serialize(next));
            }
        }
        catch (IOException)
        {
            // The CLI and Sky both write here. If the other one holds the file, the worst
            // case is one empty row left on the phone.
        }
    }

    private static List<Pending> Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<List<Pending>>(File.ReadAllText(path)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }

    // --- the judgement -----------------------------------------------------

    /// <summary>
    /// The first half of the judgement, before the server is asked: has this folder's new host
    /// come up and said which session it pre-created? <paramref name="hostStartedUtc"/> is when
    /// the pointer's pid started, or null when that pid is not a host in this folder. Returns
    /// null when the row must be read to decide.
    /// </summary>
    public static Call? BeforeRow(Pending pending, Pointer? pointer, DateTime? hostStartedUtc, DateTime nowUtc)
    {
        if (nowUtc - pending.SinceUtc > Window) return Call.Done;
        if (pointer is null || !RemoteControlHosts.SameFolder(pointer.Dir, pending.Folder)) return Call.Wait;

        // A pointer left by the host that went down, or one an older host is still
        // refreshing, names a row that is not this start's.
        if (hostStartedUtc is not { } started || started < pending.SinceUtc - Slack) return Call.Wait;
        return null;
    }

    /// <summary>The second half: the row as the server has it, or null when it is not there.</summary>
    public static Call OnRow(Pending pending, Row? row)
    {
        if (row is null || row.Status == "archived") return Call.Done;
        if (row.WorkerStatus == "running"
            || row.Activity > Stir
            || !Untouched(row.Title, Standby.ProjectOf(pending.Folder)))
            return Call.Leave;
        return Call.Archive;
    }

    /// <summary>
    /// Whether a title is still the one the host generated: the project as the CLI writes the
    /// prefix (lower case, anything but a letter or digit as a dash), then two words. The first
    /// turn replaces it with a written title, so anything else means somebody has been there.
    /// </summary>
    public static bool Untouched(string? title, string project)
    {
        if (title is null) return false;
        var prefix = Regex.Replace(project.ToLowerInvariant(), "[^a-z0-9]+", "-");
        return title.StartsWith(prefix + "-", StringComparison.Ordinal)
            && Regex.IsMatch(title[(prefix.Length + 1)..], "^[a-z]+-[a-z]+$");
    }

    /// <summary>The server's id for a pointer's session: same suffix, <c>cse_</c> in front.</summary>
    public static string RowId(string sessionId) =>
        sessionId.StartsWith("session_", StringComparison.Ordinal) ? "cse_" + sessionId["session_".Length..] : sessionId;

    // --- reading the machine -----------------------------------------------

    /// <summary>The folder's <c>bridge-pointer.json</c>, or null when it has none or it will not parse.</summary>
    public static Pointer? PointerFor(string folder, string? projectsDir = null)
    {
        var file = System.IO.Path.Combine(
            projectsDir is { Length: > 0 } ? projectsDir : SessionScanner.DefaultProjectsDir(),
            Regex.Replace(folder.TrimEnd('\\', '/'), "[^A-Za-z0-9]", "-"),
            "bridge-pointer.json");
        try
        {
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            return root.TryGetProperty("sessionId", out var id) && id.GetString() is { Length: > 0 } sid
                   && root.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out var p)
                   && root.TryGetProperty("dir", out var dir) && dir.GetString() is { } d
                ? new Pointer(sid, p, d)
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // --- the keeper's turn -------------------------------------------------

    /// <summary>
    /// Look at every queued folder once: archive what is ready and untouched, and drop what is
    /// done. Returns a line for the log for each row archived or left alone.
    /// </summary>
    public static async Task<IReadOnlyList<string>> Settle(
        ICodeRows rows, DateTime nowUtc, string? path = null, string? projectsDir = null)
    {
        path ??= Path;
        var pending = Read(path);
        if (pending.Count == 0) return [];

        var hosts = RemoteControlHosts.Running();
        var said = new List<string>();
        var finished = new List<Pending>();

        foreach (var p in pending)
        {
            var pointer = PointerFor(p.Folder, projectsDir);
            var host = pointer is null ? null : hosts.FirstOrDefault(h =>
                h.Pid == pointer.Pid && RemoteControlHosts.SameFolder(h.Folder, p.Folder));
            var call = BeforeRow(p, pointer, host?.Started?.ToUniversalTime(), nowUtc);

            if (call is null)
            {
                // A server that would not answer will not answer for the next folder either,
                // and each try can take its full timeout while the keeper's gate is held. So stop
                // and try again next minute.
                var id = RowId(pointer!.SessionId);
                if (await rows.GetAsync(id) is not { } got) break;
                var row = got.Row;
                call = OnRow(p, row);
                if (call == Call.Archive)
                {
                    if (!await rows.ArchiveAsync(id)) break;
                    said.Add($"keeper: archived {row!.Title}, the empty row {Standby.ProjectOf(p.Folder)}'s new host made");
                    call = Call.Done;
                }
                else if (call == Call.Leave)
                    said.Add($"keeper: left {row!.Title} of {Standby.ProjectOf(p.Folder)} on the phone — it is in use");
            }

            if (call is Call.Done or Call.Leave) finished.Add(p);
        }

        if (finished.Count > 0)
            Update(path, now => now.Where(p => !finished.Any(f =>
                RemoteControlHosts.SameFolder(f.Folder, p.Folder) && f.SinceUtc == p.SinceUtc)).ToList());
        return said;
    }
}

/// <summary>A row lookup that answered: the row, or null when the server says there is none.</summary>
public sealed record RowLookup(QuietRows.Row? Row);

/// <summary>The two calls <see cref="QuietRows"/> makes to the server, behind a seam for the tests.</summary>
public interface ICodeRows
{
    /// <summary>The row, a lookup holding null when it does not exist, or null when the server could not be asked.</summary>
    Task<RowLookup?> GetAsync(string rowId);

    /// <summary>Whether the row is archived now.</summary>
    Task<bool> ArchiveAsync(string rowId);
}
