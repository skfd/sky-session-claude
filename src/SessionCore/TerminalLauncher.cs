using System.Diagnostics;

namespace SessionCore;

/// <summary>
/// One tab wanted in a window: where it opens, what it is called, what it runs. A null title
/// leaves the tab to whatever the program paints there — what a session's tab wants, since
/// the app finds a session by the title the CLI writes.
/// </summary>
public sealed record TerminalTab(string Folder, string? Title, string Command);

/// <summary>
/// Open a terminal and run a command in it — the one way this app starts a session, whether
/// the ask came from a double-click, a CLI verb, or an agent.
///
/// Two things have to be true of the terminal, and each one dictates part of how it starts.
///
/// It needs a console of its own, so the command goes through <c>cmd /c start</c> rather
/// than straight to PowerShell. A child started directly inherits its parent's console:
/// harmless from the window, which is a GUI process and gets a fresh one, and fatal from the
/// CLI, where the console it inherits is whatever the caller had. Run from an agent's shell,
/// stdin is redirected, and Claude Code reads that as <c>--print</c> mode and exits with
/// "Input must be provided either through stdin or as a prompt argument" before the operator
/// sees anything. <c>start</c> always makes a new console.
///
/// And it must inherit nothing of ours, which is why this launches through the shell
/// (<see cref="ProcessStartInfo.UseShellExecute"/>) rather than editing the child's
/// environment directly. Starting a process with the environment edited means
/// <c>bInheritHandles</c>, and that inherits the whole table, not only what was redirected:
/// a terminal launched from <c>SessionCli new</c> held our stdout open for as long as the
/// operator left the window up, so a caller reading our JSON waited for an end of file that
/// only came when they closed the session we had just opened for them. ShellExecute passes
/// no handles at all.
///
/// That moves the environment edit into the command line. If this process was itself
/// launched from a Claude session it inherited that session's markers, and passing them on
/// makes the new session think it is a nested child and skip saving its transcript — so
/// <c>cmd</c> clears them before it starts anything.
///
/// Where Windows Terminal is installed and there is a second screen, every new window opens on
/// it (see <see cref="TerminalPlacement"/>) — which is why a session goes through <c>wt</c>
/// there instead of a plain <c>start</c>: only <c>wt</c> takes a position, and only <c>wt</c>
/// can put it in a tab of the <see cref="SessionWindow"/> rather than a window of its own.
/// </summary>
public static class TerminalLauncher
{
    /// <summary>
    /// Markers a session exports to its children, which a new session must not see.
    ///
    /// The first two make it a nested child that skips its transcript. The rest were found on
    /// 2026-12-10 in the environment of a phone conversation: <c>CLAUDE_CODE_ENTRYPOINT</c> is
    /// how eighteen terminals launched from such conversations registered as <c>sdk-cli</c>
    /// and fell out of every sweep; the messaging pair would hand the new session another's
    /// pipe and its token; the bridge and attendance ones describe a hosted conversation, not
    /// a terminal someone sits at. The <c>CLAUDE_CODE_*</c> variables settings.json sets are
    /// not here — every session applies those for itself.
    /// </summary>
    private static readonly string[] Inherited =
    [
        "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_SESSION_ID",
        "CLAUDE_CODE_ENTRYPOINT", "CLAUDECODE", "CLAUDE_PID",
        "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN",
        "CLAUDE_CODE_CHILD_NOTES_DIR", "CLAUDE_CODE_SESSION_ATTENDED",
        "CLAUDE_CODE_ENVIRONMENT_KIND", "CLAUDE_CODE_WORKER_EPOCH",
        "CLAUDE_CODE_BRIDGE_MCP_CARRIER", "CLAUDE_CODE_BRIDGE_OWNER_ACCOUNT_UUID",
        "CLAUDE_CODE_BRIDGE_OWNER_ORG_UUID", "CLAUDE_REMOTE_CONTROL_SESSION_NAME_PREFIX",
        "CLAUDE_CODE_STARTER_READS_FOLDER_SETTINGS",
    ];

    /// <summary>
    /// The Windows Terminal window standby's hosts share. A name rather than a handle, because
    /// a name is all <c>wt -w</c> needs: the first tab makes the window and every later one
    /// finds it — including the ones tomorrow's standby opens, which join today's window if it
    /// is still up.
    /// </summary>
    public const string StandbyWindow = "sky-standby";

    /// <summary>
    /// The Windows Terminal window every session the app opens joins as a tab — a resume, a
    /// new one, a fork, a revive. It used to be <c>-w new</c>, a window per session, which the
    /// second-screen placement then stacked into a pile of windows on that screen. Named for
    /// the same reason as <see cref="StandbyWindow"/>: the first launch makes it, where
    /// <see cref="TerminalPlacement"/> says, and every later one finds it wherever it has been
    /// dragged since. It is not the standby window, so closing that one to stop the hosts
    /// never takes a working session with it.
    /// </summary>
    public const string SessionWindow = "sky";

    /// <summary>
    /// Whether tabs are available at all. Callers word what they promise from this: standby
    /// opens one window with a tab per project where Windows Terminal is installed, and the
    /// old window per project where it is not.
    /// </summary>
    public static bool HasWindowsTerminal => FindWindowsTerminal() is not null;

    /// <summary>One command in a terminal of its own — a session, a resume, a fork.</summary>
    public static void Start(string command) => Run(WindowArguments(command, Placement(), HasWindowsTerminal));

    /// <summary>
    /// Where a new window should open, as <c>wt --pos</c> takes it: on the second screen (see
    /// <see cref="TerminalPlacement"/>), or null where there is none or no Windows Terminal to
    /// be told — a plain console cannot be placed from its command line.
    /// </summary>
    public static string? Placement() => FindWindowsTerminal() is null ? null : TerminalPlacement.Position();

    /// <summary>
    /// Open every host of a standby run as a tab in one window — the difference between a
    /// desktop you can still use afterwards and sixteen console windows to alt-tab through.
    ///
    /// It is one <c>wt</c> invocation for all of them rather than one per tab, and that is the
    /// point rather than an optimisation: <c>-w &lt;name&gt;</c> creates the window when no
    /// window wears the name, so sixteen invocations fired at once all look, all miss, and all
    /// create — and the desktop ends up with four windows instead of one. One command line
    /// asks once. Only a run long enough to overflow a command line is split, and the pieces
    /// after the first wait for the window they are joining.
    ///
    /// The console under each tab is a real one, which is what keeps the rest of this app
    /// working: <see cref="HostRestarter"/> walks to the PowerShell underneath a host and types
    /// the relaunch into it, the exit gesture goes into that same console, and the folder-trust
    /// prompt has somewhere to appear where it can be answered. A host with no console at all
    /// would cost all three, which is why hiding them is not the same as removing them.
    /// </summary>
    public static void StartTabs(IReadOnlyList<TerminalTab> tabs, string window)
    {
        if (tabs.Count == 0) return;

        if (FindWindowsTerminal() is null)
        {
            foreach (var tab in tabs)
                Start($"cd {SessionName.Quote(tab.Folder)}; {tab.Command}");
            return;
        }

        // Asked once for the whole run. Only the batch that creates the window uses it; Windows
        // Terminal ignores --pos on a tab that joins a window already up, today's or yesterday's.
        var position = TerminalPlacement.Position();
        var first = true;
        foreach (var batch in Batch(tabs, window, position))
        {
            // Only the first batch can create the window; the rest join one that was asked for
            // milliseconds ago and may not exist yet. The wait is cheap and only ever runs on
            // a sweep of thirty-odd projects.
            if (!first) Thread.Sleep(1500);
            Run(batch);
            first = false;
        }
    }

    /// <summary>
    /// The <c>cmd</c> line that opens one command in a terminal: a tab of the
    /// <see cref="SessionWindow"/> where Windows Terminal is installed, a console window of its
    /// own where it is not.
    ///
    /// Without Windows Terminal it is a plain <c>start</c>, and Windows puts the window where it
    /// likes. With it, <paramref name="position"/> is where the session window opens if this tab
    /// is the one that creates it (Windows Terminal ignores it otherwise), and with one screen
    /// there is none to give. <paramref name="windowsTerminal"/> defaults to whether a position
    /// was given, the two having arrived together before one screen could have a tab too. The
    /// shell under it is the same <c>powershell -NoExit</c> with the same readable command line,
    /// which <see cref="HostShells"/> reads to find a host's shell; the <c>;</c> after the
    /// <c>cd</c> goes to Windows Terminal escaped, and arrives as itself. The folder is this
    /// process's, which is the one a plain <c>start</c> would have inherited.
    /// </summary>
    public static string WindowArguments(string command, string? position = null, bool? windowsTerminal = null) =>
        !(windowsTerminal ?? position is not null)
            ? $"/c {Clear()}start \"\" powershell.exe -NoExit {Shell(command, CmdHazards)}"
            : $"/c {Clear()}start \"\" wt.exe -w \"{SessionWindow}\" "
              + (position is null ? "" : $"--pos {position} ")
              + $"new-tab -d \"{Folder(Environment.CurrentDirectory)}\""
              + $" powershell.exe -NoExit {EscapedShell(command)}";

    /// <summary>
    /// The <c>cmd</c> line that opens a run of tabs in the named window.
    ///
    /// <c>--title</c> is what makes the tab strip readable — sixteen tabs called "PowerShell"
    /// are not a list of your projects. Pinning it is safe here in a way it would not be for a
    /// session: the app finds a session's tab by the title the CLI paints into it, and a host's
    /// tab is never looked for that way, a host having no session of its own to look up.
    ///
    /// The <c>;</c> between tabs is Windows Terminal's own argument separator, and it passes
    /// through <c>cmd</c> untouched — unlike <c>&amp;</c>, it means nothing to the shell. It is
    /// also why a command that carries one goes in encoded (see <see cref="Shell"/>): the folder
    /// arrives quoted, and a host's command has none, but a prompt can have anything.
    /// </summary>
    public static string TabArguments(IEnumerable<TerminalTab> tabs, string window, string? position = null) =>
        $"/c {Clear()}start \"\" wt.exe -w \"{Escape(window)}\" "
        + (position is null ? "" : $"--pos {position} ")
        + string.Join(" ; ", tabs.Select(tab =>
            "new-tab"
            + (tab.Title is { Length: > 0 } title ? $" --title \"{Escape(title)}\"" : "")
            + $" -d \"{Folder(tab.Folder)}\""
            + $" powershell.exe -NoExit {Shell(tab.Command, TabHazards)}"));

    /// <summary>Characters <c>cmd</c> acts on even inside the quotes we wrap a command in.</summary>
    private const string CmdHazards = "\"%&|<>^\r\n";

    /// <summary>The same, plus Windows Terminal's own argument separator.</summary>
    private const string TabHazards = CmdHazards + ";";

    /// <summary>
    /// The command as PowerShell is handed it: plainly where nothing in it means anything to
    /// the programs in between, and encoded where something does.
    ///
    /// A command crosses <c>cmd</c> — and for a tab, Windows Terminal — before PowerShell sees
    /// it. Plain is what every host and resume has always used, and stays the form for them,
    /// because a readable command line is worth having in a process list. But a prompt is
    /// text somebody wrote, and <c>cmd</c> expands <c>%VAR%</c> inside quotes, takes the
    /// first <c>"</c> of its own as the end of the quoted command and anything after it as
    /// commands, and Windows Terminal splits a tab at every <c>;</c>. <c>-EncodedCommand</c>
    /// is base64 of the UTF-16 text, which none of them can read into.
    /// </summary>
    private static string Shell(string command, string hazards) =>
        command.IndexOfAny(hazards.ToCharArray()) < 0
            ? $"-Command \"{Escape(command)}\""
            : "-EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));

    /// <summary>
    /// The command for a shell under Windows Terminal, kept readable where it can be: a
    /// <c>;</c> goes in as <c>\;</c>, which Windows Terminal reads as a literal one rather than
    /// the end of the tab. Anything <c>cmd</c> acts on still goes in encoded, as does a command
    /// that already holds <c>\;</c>, whose backslash would then be eaten.
    /// </summary>
    private static string EscapedShell(string command) =>
        command.IndexOfAny(CmdHazards.ToCharArray()) < 0 && !command.Contains("\\;")
            ? $"-Command \"{command.Replace(";", "\\;")}\""
            : Shell(command, TabHazards);

    /// <summary>
    /// The longest <c>cmd</c> line this launches, under the 8191 characters <c>cmd</c> stops at.
    /// It truncates rather than complains, and a truncated encoded command is no command at all.
    /// </summary>
    public const int LineBudget = 8000;

    /// <summary>
    /// Command lines short enough for <c>cmd</c>, which stops at 8191 characters and truncates
    /// rather than complains — a limit twenty-odd projects can reach, and a truncated line
    /// would start the last host with half a command.
    /// </summary>
    private static IEnumerable<string> Batch(IReadOnlyList<TerminalTab> tabs, string window, string? position)
    {
        string TabArguments(IEnumerable<TerminalTab> run, string name) => TerminalLauncher.TabArguments(run, name, position);

        const int budget = 7000;

        var pending = new List<TerminalTab>();
        foreach (var tab in tabs)
        {
            pending.Add(tab);
            if (TabArguments(pending, window).Length <= budget) continue;

            // A single tab over the budget has nothing to fall back to, so it goes out alone
            // and is left to cmd — a long line is a better answer than a dropped project.
            if (pending.Count == 1)
            {
                yield return TabArguments(pending, window);
                pending.Clear();
                continue;
            }

            pending.RemoveAt(pending.Count - 1);
            yield return TabArguments(pending, window);
            pending.Clear();
            pending.Add(tab);
        }

        if (pending.Count > 0) yield return TabArguments(pending, window);
    }

    /// <summary>
    /// Start <c>cmd</c> with <paramref name="arguments"/>. Under the desktop app it goes through
    /// WMI so the terminal outlives the app (see <see cref="OutsideJob"/>); everywhere else,
    /// and whenever WMI will not do it, straight from here.
    /// </summary>
    private static void Run(string arguments)
    {
        if (OutsideJob.Needed
            && OutsideJob.Start($"\"{OutsideJob.CommandShell}\" {arguments}", Environment.CurrentDirectory, hidden: true) is not null)
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = arguments,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,   // cmd's own window; `start` still gives a terminal one
        })?.Dispose();
    }

    /// <summary>The environment edit, written as commands because the launch inherits nothing.</summary>
    private static string Clear() =>
        string.Concat(Inherited.Select(name => $"set \"{name}=\" & "));

    /// <summary>
    /// The command travels inside a quoted argument, so a double quote of its own would end it
    /// early — the tail of the line would then be read by cmd as commands of its own. Callers
    /// here quote with apostrophes (see <see cref="SessionName.Quote"/>) and so never hit this,
    /// but a session named from a model-written title is one edit away from doing.
    /// </summary>
    private static string Escape(string value) => value.Replace("\"", "\\\"");

    /// <summary>
    /// A folder as it can be handed to <c>-d "…"</c>. A trailing backslash would escape the
    /// closing quote and swallow the rest of the line; it is only ever a drive root, and
    /// <c>C:\</c> becomes <c>C:\.</c> — the same folder, spelled so it can be quoted.
    /// </summary>
    private static string Folder(string folder) =>
        folder.EndsWith('\\') ? folder + "." : folder;

    /// <summary>
    /// Windows Terminal, or nothing. It ships as an app execution alias under
    /// <c>WindowsApps</c> — a zero-length reparse point <c>File.Exists</c> still sees — and
    /// that folder is on the PATH of an interactive session but not always of a process started
    /// from a scheduled task, so both are asked.
    /// </summary>
    private static string? FindWindowsTerminal()
    {
        var alias = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "wt.exe");
        if (File.Exists(alias)) return alias;

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (dir.Length == 0) continue;
            string candidate;
            try { candidate = Path.Combine(dir, "wt.exe"); }
            catch (ArgumentException) { continue; }   // a PATH entry with characters a path cannot hold
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
