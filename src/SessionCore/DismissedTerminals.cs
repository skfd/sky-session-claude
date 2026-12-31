using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SessionCore;

/// <summary>
/// Finds the terminals whose conversation was archived from the phone, so the keeper can
/// close them.
///
/// A terminal session with Remote Control on is a row on the phone's Code list. Archiving
/// that row there only archives the row: the server drops the link, and the <c>claude</c>
/// process stays at its prompt in a window nobody is looking at. The desktop app lists every
/// session running on the machine, so it goes on showing one it can no longer talk to. On
/// 2026-12-30 two advice sessions had sat like that for a day and for nine days.
///
/// The CLI writes down what happened, as the last thing of note in its transcript:
/// <c>Remote Control disconnected — this session was ended or archived from another device or
/// app (code 4090)</c>. Nothing else writes that code. A link the network dropped, or one
/// turned off at the terminal, reads differently, so this is the one disconnect that was
/// somebody's decision. No server is asked: the server's own "archived" is also what it writes
/// when a finished run's row expires by itself, and it cannot tell the two apart.
///
/// The dismissal stands until something happens in the session again: a prompt, a reply, or
/// Remote Control coming back. A session somebody went on typing into is in use, whatever the
/// phone was told.
///
/// It also has to be <see cref="Grace"/> old. An archived row stays archived: resume its
/// session in a terminal and the link comes back for one turn, then the server ends it again
/// with the same record. Three sessions resumed on 2026-12-21 got it 3, 13 and 28 seconds
/// after their first reply. Somebody reading that reply at the terminal has not dismissed
/// anything, and their next prompt clears the record for good, since the link does not come
/// back a second time. The wait is what keeps the terminal open until then.
///
/// Archiving is the operator saying the conversation is over, the same as a done mark. So like
/// a mark (see <see cref="ClosePolicy"/>) it settles whether the work is finished and nothing
/// about the process: a turn in flight or an approval pending still holds the close.
/// </summary>
public static class DismissedTerminals
{
    /// <summary>How the record starts, and the code that says it was a decision.</summary>
    private const string Lead = "Remote Control disconnected";
    private const string Code = "(code 4090)";

    /// <summary>
    /// How much of the end of a transcript is read. After a dismissal the CLI writes a few
    /// small bookkeeping records and nothing else. If more than this follows it, the session
    /// has been used since, and missing the record is the right answer.
    /// </summary>
    public const int TailBytes = 256 * 1024;

    /// <summary>
    /// How long a dismissal must have stood, with nothing typed since, before the terminal is
    /// closed. Long enough to read a reply and answer it in a session resumed after it was
    /// archived; nothing next to the days a forgotten one sits.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(30);

    /// <summary>
    /// A dismissal that still stands. <paramref name="AtUtc"/> is null when the record carried
    /// no time and no file was there to date it by.
    /// </summary>
    public sealed record Dismissal(DateTime? AtUtc);

    /// <summary>A terminal that was dismissed, and whether it can be closed now.</summary>
    public sealed record Found(LiveSession Live, Dismissal Dismissal, SweepVerdict Verdict)
    {
        public string Name => Live.Name is { Length: > 0 } name ? name : Live.SessionId;
    }

    // --- the transcript ----------------------------------------------------

    /// <summary>
    /// The dismissal the transcript ends on, or null when there is none or something has
    /// happened since. Only the CLI's own record counts: the same words quoted in a prompt, a
    /// reply or a tool result are activity, and clear it.
    /// </summary>
    public static Dismissal? Standing(IEnumerable<string> lines)
    {
        Dismissal? standing = null;
        foreach (var line in lines)
        {
            // Nearly every record is neither, and parsing each one is the whole cost here.
            if (standing is null && !line.Contains(Code, StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;

                switch (Str(root, "type"))
                {
                    case "system":
                        var content = Str(root, "content");
                        if (content.StartsWith(Lead, StringComparison.Ordinal) && content.Contains(Code, StringComparison.Ordinal))
                            standing = new Dismissal(When(root));
                        else if (Str(root, "subtype") == "bridge_status")
                            standing = null;
                        break;
                    case "user" or "assistant":
                        standing = null;
                        break;
                }
            }
            catch (JsonException)
            {
                // A line the tail cut in half, or one still being written.
            }
        }
        return standing;
    }

    /// <summary>The same, read from the end of a transcript file. Null when it cannot be read.</summary>
    public static Dismissal? ReadTail(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var cut = stream.Length > TailBytes;
            if (cut) stream.Seek(-TailBytes, SeekOrigin.End);

            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (cut) reader.ReadLine();   // the line the cut landed in

            var lines = new List<string>();
            while (reader.ReadLine() is { } line) lines.Add(line);

            // A record with no time is dated by the file's last write, which is never earlier.
            return Standing(lines) is { } standing
                ? standing with { AtUtc = standing.AtUtc ?? File.GetLastWriteTimeUtc(file) }
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The session's transcript, or null when it has none: in the project folder its working
    /// directory names, or in any other when the session has since moved.
    /// </summary>
    public static string? TranscriptOf(LiveSession live, string? projectsDir = null)
    {
        if (live.SessionId.Length == 0 || live.SessionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;

        var root = projectsDir is { Length: > 0 } ? projectsDir : SessionScanner.DefaultProjectsDir();
        var name = live.SessionId + ".jsonl";
        try
        {
            if (live.Cwd is { Length: > 0 } cwd)
            {
                var direct = Path.Combine(root, Regex.Replace(cwd.TrimEnd('\\', '/'), "[^A-Za-z0-9]", "-"), name);
                if (File.Exists(direct)) return direct;
            }
            return Directory.Exists(root)
                ? Directory.EnumerateDirectories(root).Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // --- the judgement -----------------------------------------------------

    /// <summary>
    /// Whether this could be a dismissed terminal at all, before any file is opened: one we
    /// can type into, with no link to the phone now. A hosted conversation and a desktop-app
    /// session have no terminal to close, and a session still linked was not dismissed.
    /// </summary>
    public static bool Candidate(LiveSession live) => live.InTerminal && !live.RemoteControl;

    /// <summary>
    /// Whether to close it now, or null when it was not dismissed. The file is left out of the
    /// process's judgement on purpose: what it ended on is the question archiving answered.
    /// </summary>
    public static SweepVerdict? Judge(LiveSession live, Dismissal? dismissal, DateTime now)
    {
        if (dismissal is null || !Candidate(live)) return null;

        var quiet = RestartPolicy.Judge(live, null, now);
        if (quiet.Safety != SweepSafety.Safe) return quiet;

        // Undated is treated as just now: it cannot be shown to have stood long enough.
        if (dismissal.AtUtc is not { } at || now.ToUniversalTime() - at < Grace)
            return new(SweepSafety.Ask,
                $"archived from the phone less than {Grace.TotalMinutes:0} minutes ago — it may have just been resumed");

        return new(SweepSafety.Safe, $"archived from the phone at {at.ToLocalTime():MMM d HH:mm}");
    }

    /// <summary>Every dismissed terminal among <paramref name="live"/>, each with its verdict.</summary>
    public static IReadOnlyList<Found> Look(IEnumerable<LiveSession> live, DateTime now, string? projectsDir = null)
    {
        var found = new List<Found>();
        foreach (var session in live.Where(Candidate).DistinctBy(s => s.Pid))
        {
            if (TranscriptOf(session, projectsDir) is not { } file) continue;
            var dismissal = ReadTail(file);
            if (Judge(session, dismissal, now) is { } verdict) found.Add(new Found(session, dismissal!, verdict));
        }
        return found;
    }

    /// <summary>
    /// The same terminal looked at again, right before it is closed: each close can take
    /// twenty seconds, and the next one in the list may have been prompted meanwhile. Null
    /// when it has gone, or is no longer dismissed.
    /// </summary>
    public static Found? Again(Found found, DateTime now, string? projectsDir = null, string? registryDir = null)
    {
        if (LiveSessionRegistry.ReadOne(found.Live.Pid, registryDir) is not { } current
            || !string.Equals(current.SessionId, found.Live.SessionId, StringComparison.OrdinalIgnoreCase))
            return null;

        // Whether it sits in a terminal was read from the process tree, which has not changed.
        current = current with { ShellParented = found.Live.ShellParented };
        return Look([current], now, projectsDir).FirstOrDefault();
    }

    private static DateTime? When(JsonElement root) =>
        DateTimeOffset.TryParse(Str(root, "timestamp"), out var at) ? at.UtcDateTime : null;

    private static string Str(JsonElement o, string prop) =>
        o.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
