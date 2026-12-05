namespace SessionCore;

/// <summary>
/// The <c>claude</c> command line this app launches a session with — new, resumed or forked.
///
/// Every one of them carries <c>--remote-control</c>. Remote Control is opt-in per session
/// and can only be asked for at launch or from inside the session, so a window opened
/// without it is reachable only from the machine it sits on: it shows up on the phone and
/// nothing can be typed at it. The sessions this app starts are precisely the ones that
/// want reaching from elsewhere — it opened them in a terminal nobody was watching.
///
/// Every one of them carries <c>--chrome</c> too, and so does every host. Claude drives the
/// browser all the time here, and a session that wakes up without its Chrome tools finds out
/// mid-task. The "Enabled by default" setting does not cover this: the CLI ignores it for a
/// remote session, and a <c>--print</c> child of a host starts with no Chrome tools at all
/// unless the flag was passed. Spelled out, it stops depending on any of that. Someone
/// without the extension turns it off with <c>"chrome": false</c> in Sky's settings file
/// (<see cref="SkySettings.Chrome"/>), and then no launch or host carries it.
///
/// The name goes in under <c>--name</c>, never as the optional argument to
/// <c>--remote-control</c>: the two are separate flags inside the CLI and only <c>--name</c>
/// reaches the registry (see <see cref="RestartPolicy.ResumeCommand"/>).
/// </summary>
public static class ClaudeLaunch
{
    /// <summary>
    /// A session that does not exist yet, started in whatever folder the shell is in — at an
    /// empty prompt, or already working on <paramref name="prompt"/>.
    ///
    /// The prompt goes first, ahead of every flag. <c>--remote-control</c> takes an optional
    /// name, so a prompt after it would be swallowed as that name and the session would start
    /// at an empty box with a very long title.
    /// </summary>
    public static string New(string? name = null, string? prompt = null) =>
        prompt is { Length: > 0 }
            ? "claude " + PromptArgument(prompt) + Line(null, name)["claude".Length..]
            : Line(null, name);

    /// <summary>
    /// A prompt as one PowerShell argument that reaches <c>claude.exe</c> unchanged.
    ///
    /// Apostrophes are doubled, which is all a single-quoted PowerShell string needs. The
    /// double quotes are for the next hop: Windows PowerShell 5.1 hands a native program its
    /// arguments by wrapping any that contain a space in quotes and escaping nothing inside,
    /// so a <c>"</c> of the prompt's own would end the argument there and the rest of the
    /// brief would arrive as stray words. Escaped the way the program's own parser reads them
    /// back — <c>\"</c>, with any backslashes in front of it doubled, and the backslashes at
    /// the very end doubled too since a closing quote is about to follow them — it survives.
    /// Sky always launches through <c>powershell.exe</c>, never PowerShell 7, whose native
    /// argument passing does this itself and would pass the backslashes on.
    /// </summary>
    internal static string PromptArgument(string prompt)
    {
        var escaped = System.Text.RegularExpressions.Regex.Replace(prompt, @"(\\*)""", m => m.Groups[1].Value + m.Groups[1].Value + "\\\"");
        if (escaped.Any(char.IsWhiteSpace))
            escaped = System.Text.RegularExpressions.Regex.Replace(escaped, @"(\\+)$", m => m.Groups[1].Value + m.Groups[1].Value);
        return SessionName.Quote(escaped);
    }

    /// <summary>The command that brings <paramref name="sessionId"/> back.</summary>
    public static string Resume(string sessionId, string? name = null) => Line(sessionId, name);

    /// <summary>
    /// A Remote Control <b>host</b> for the folder the shell is in — not a session, but the
    /// server that makes them. <c>claude rc</c> serves the folder and spawns a conversation
    /// there whenever the phone asks for one.
    ///
    /// <paramref name="namePrefix"/> is what every session it spawns is named after, and it
    /// is the difference between a usable phone list and an unusable one. Left off, the prefix
    /// defaults to the machine's hostname and the rows read <c>cc-pc-sorted-stallman</c> —
    /// which says nothing about which repo you are about to type into. Given the project, they
    /// read <c>sky-session-claude-wondrous-seal</c>, and the eye finds the repo.
    ///
    /// Note this is the opposite rule to <see cref="Line"/>, where a name must go under
    /// <c>--name</c> and never on <c>--remote-control</c>. Different flag, different command,
    /// and this one is the naming lever that works.
    ///
    /// Pre-creation is left on — the CLI's default — although it costs an empty row now and
    /// then, because it is also the switch for the host coming back as itself. A host
    /// registers an <i>environment</i> on the server, and every conversation it serves is
    /// pinned to that environment for good: the server will not move one to another. With
    /// pre-creation on, the host records its environment in
    /// <c>projects/&lt;folder&gt;/bridge-pointer.json</c> and the next <c>claude rc</c> in that
    /// folder registers on it again, so after a reboot or a restart every conversation in the
    /// phone's list is served again. With <c>--no-create-session-in-dir</c> (passed from
    /// v1.11.1 to keep empty rows off the phone) the CLI skips that pointer altogether: each
    /// standby made a new environment, crossed out every conversation of the last one, and
    /// left the phone filing new conversations on dead environments. Found 2026-11-27 after
    /// a reboot; see NEXT.md. The empty row is real, though: on 2026-12-05 the hosts the
    /// keeper put back after a Wi-Fi drop each made a new one, fourteen on the phone by
    /// morning. So a sweep's hosts have their rows archived once they are up (see
    /// <see cref="QuietRows"/>), and a host you asked for by name keeps its row.
    ///
    /// <c>--spawn</c> is written out for a harder reason: unset, and with no answer recorded
    /// for the project, the host stops on a "same-dir or worktree?" question before it serves
    /// anything. Standby opens terminals nobody is watching, so a question there is a host
    /// that never starts — seventeen of them, on a desk the user has left. <c>same-dir</c> is
    /// the CLI's own default and the one standby wants: the folder is the project, and a
    /// worktree per phone session is not something to choose on the user's behalf.
    ///
    /// <c>--chrome</c> is here for the conversations rather than the host: <c>rc</c> hands the
    /// flag down to each session it spawns, and those are the ones the phone is typing into.
    /// </summary>
    public static string Host(string? namePrefix = null) =>
        "claude rc"
        + (namePrefix is { Length: > 0 }
            ? $" --remote-control-session-name-prefix {SessionName.Quote(namePrefix)}"
            : "")
        + " --spawn=same-dir"
        + ChromeFlag();

    private static string Line(string? sessionId, string? name)
    {
        var line = "claude";
        if (sessionId is { Length: > 0 }) line += $" --resume {sessionId}";
        if (name is { Length: > 0 }) line += $" --name {SessionName.Quote(name)}";

        // Last, and with no value of its own: --remote-control takes an optional name, so
        // anything following it would have to be that name. Nothing follows it here, and
        // the one thing ever appended downstream — --fork-session — starts with a dash,
        // which the flag will not swallow.
        return $"{line}{ChromeFlag()} --remote-control";
    }

    private static string ChromeFlag() => SkySettings.Chrome() ? " --chrome" : "";
}
