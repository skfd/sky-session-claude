namespace SessionCore;

/// <summary>
/// The shell line that opens a session in a folder: into the folder first, because the
/// terminal starts wherever it likes, then Claude.
///
/// Separate from <see cref="ClaudeLaunch"/>, which composes the <c>claude</c> command alone
/// and knows nothing about shells. This is the pair of them, and it lives here rather than
/// in either front end because both of them open terminals — <c>SessionCli new</c> and the
/// app when a <c>skysession://new</c> link is clicked — and a folder that is quoted in one
/// place and not the other is a bug nobody finds until a path has an apostrophe in it.
/// </summary>
public static class LaunchLine
{
    public static string NewIn(string folder, string? name = null, string? prompt = null) =>
        $"cd {SessionName.Quote(folder)}; {ClaudeLaunch.New(name, prompt)}";

    /// <summary>
    /// A Remote Control host for a folder — what <c>standby</c> leaves running. The sessions
    /// it creates are named after <paramref name="namePrefix"/>; see
    /// <see cref="ClaudeLaunch.Host"/> for why that is not optional in practice.
    /// </summary>
    public static string HostIn(string folder, string? namePrefix = null) =>
        $"cd {SessionName.Quote(folder)}; {ClaudeLaunch.Host(namePrefix)}";

    /// <summary>
    /// The line that puts a host back up after a restart: the flags it was already running
    /// with, verbatim, in the folder it was serving.
    ///
    /// Verbatim rather than rebuilt, because not every host is standby's. A bare
    /// <c>claude rc</c> typed by hand is a host too, and coming back with standby's session
    /// prefix and spawn mode bolted on would hand back a different host from the one the
    /// restart took away. Only when the command line cannot be read — a process that exited
    /// mid-inspection, or one not ours to inspect — does this fall back to what standby
    /// would have opened, which is the best guess available and worth saying out loud.
    ///
    /// Two flags are the exception to verbatim. Standby once spelt out
    /// <c>--create-session-in-dir</c> and later <c>--no-create-session-in-dir</c>, and hosts
    /// from both eras are still running. Either way the flag goes: pre-creation is the CLI's
    /// default, and leaving it on is what lets the host come back on its own environment
    /// (see <see cref="ClaudeLaunch.Host"/>), so a restart is how an older host is moved onto
    /// that. Only standby's own hosts are rewritten, known by the name prefix nobody types by
    /// hand; a hand-typed host keeps whatever it said.
    ///
    /// The other is <c>--chrome</c>, which standby did not always pass. A host stays up for
    /// days and a served folder is passed over, so this is the only road by which an older
    /// host ever gets it. Only standby's own hosts are given it, known by the name prefix
    /// nobody types by hand, and a <c>--no-chrome</c> somebody chose is left where it is.
    /// With Chrome turned off in Sky's settings nothing is added, and nothing is taken away
    /// either: a host that already says <c>--chrome</c> was started that way on purpose.
    /// </summary>
    public static string HostAgain(string folder, string? commandLine) =>
        ProcessCommandLine.ArgumentsOf(commandLine) is { } arguments && RemoteControlHosts.IsHostCommand(arguments)
            ? $"cd {SessionName.Quote(folder)}; claude {WithChrome(WithDefaultPreCreation(arguments))}"
            : HostIn(folder, Standby.ProjectOf(folder));

    /// <summary>
    /// One of standby's hosts with the pre-creation flag dropped, whichever form it took, so
    /// the CLI's default (on) applies. Anyone else's host is returned as it was.
    /// </summary>
    private static string WithDefaultPreCreation(string arguments)
    {
        if (!IsStandbys(arguments)) return arguments;

        var dropped = System.Text.RegularExpressions.Regex.Replace(
            arguments, @"\s*(?<![\w-])--(no-)?create-session-in-dir(?![\w-])", "");
        return dropped.Trim();
    }

    /// <summary>
    /// Whether a host's arguments are standby's own — known by the name prefix nobody types by
    /// hand. A host started without it is somebody's, and standby neither rewrites nor retires it.
    /// </summary>
    public static bool IsStandbys(string arguments) =>
        System.Text.RegularExpressions.Regex.IsMatch(arguments, @"(?<![\w-])--remote-control-session-name-prefix(?![\w-])");

    /// <summary>The arguments of one of standby's hosts with Chrome on, unless they already say.</summary>
    private static string WithChrome(string arguments) =>
        IsStandbys(arguments)
        && SkySettings.Chrome()
        && !System.Text.RegularExpressions.Regex.IsMatch(arguments, @"(?<![\w-])--(no-)?chrome(?![\w-])")
            ? $"{arguments} --chrome"
            : arguments;
}
