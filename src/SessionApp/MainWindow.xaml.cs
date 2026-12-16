using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SessionCore;

namespace SessionApp;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private ProjectsWatcher? _watcher;
    private DispatcherTimer? _liveTimer;
    private TrayIcon? _tray;
    private bool _started;

    /// <summary>
    /// Run the Standby sweep once the first scan is in, without the dialog — what a
    /// <c>--standby</c> launch asks for. See <see cref="StandbyUnattendedAsync"/> for what
    /// "without the dialog" commits to.
    /// </summary>
    public bool StandbyOnStart { get; init; }

    /// <summary>
    /// Keep this week's projects on standby for as long as Sky runs (see
    /// <see cref="StandbyKeeper"/>). Off for a <c>--multi</c> instance, which is a second
    /// copy beside the real one: two keepers would each see the same missing host and open
    /// it twice.
    /// </summary>
    public bool KeepStandby { get; init; } = true;

    /// <summary>Set for a <c>--snapshot</c> launch: draw, save and exit once the data is in.</summary>
    public SnapshotRequest? Snapshot { get; init; }

    private DispatcherTimer? _keeperTimer;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        ThemeManager.Attach(this);   // dark title bar + live system theme switching
        _vm.SelectionKeeper = KeepSelection;
        StartTray();
        Loaded += async (_, _) => await StartAsync();
        // The X puts Sky in the tray instead of quitting it. Everything that keeps the
        // count honest — the watcher, the three-second poll, the parse cache — carries on
        // behind the hidden window, so the number by the clock stays true and coming back
        // costs nothing. Leaving for good is the tray menu's Exit, and App.Exiting is how
        // this tells that (and a Windows sign-out) apart from a click on the X.
        Closing += (_, e) =>
        {
            if (App.Exiting) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) =>
        {
            _watcher?.Dispose();
            _liveTimer?.Stop();
            _keeperTimer?.Stop();
            _tray?.Dispose();
        };
    }

    /// <summary>
    /// One live tick — the dots, the stores, the doctor's verdict — then the picture, then out.
    /// A failure is written beside the PNG rather than shown: nobody is looking at this window.
    /// </summary>
    private async Task TakeSnapshotAsync(SnapshotRequest request)
    {
        try
        {
            await _vm.RefreshLiveAsync();
            if (request.Projects) _vm.ToggleProjects();
            if (request.Search is { Length: > 0 } q) _vm.SearchText = q;
            await Task.Delay(TimeSpan.FromSeconds(1));   // let the bindings land and lay out
            UpdateLayout();

            var target = request.Element is { } name
                ? FindName(name) as FrameworkElement
                    ?? throw new InvalidOperationException($"No element named '{name}' in the window.")
                : (FrameworkElement)Content;
            SessionApp.SnapshotRequest.Save(target, Background, request.Path);
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText(request.Path + ".error.txt", ex.ToString());
        }
        finally
        {
            App.Quit();
        }
    }

    /// <summary>
    /// Come up with nothing on screen — how a sign-in start arrives (see App.OnStartup).
    /// <c>EnsureHandle</c> builds the window's HWND without showing it, and that handle is
    /// all the tray icon and the themed title bar were waiting on, so the count appears by
    /// the clock while the window itself stays where the X would have put it.
    /// </summary>
    public void StartHidden()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _ = StartAsync();
    }

    // Everything that has to be running for the count to be true. Loaded is the usual way in,
    // but it does not fire until the window is first shown and a tray start may never show it
    // — so that path calls this itself, and the flag keeps the Loaded that eventually arrives
    // (the first time you click the icon) from starting a second watcher and a second poll.
    private async Task StartAsync()
    {
        if (_started) return;
        _started = true;

        await _vm.RefreshAsync();
        if (Snapshot is not null)
        {
            await TakeSnapshotAsync(Snapshot);
            return;
        }
        DrawTray();          // first real count: the icon appears now, not saying 0
        StartWatcher();
        StartLiveTimer();

        // After the scan, because the plan is decided over the scanner's cache and a cold
        // plan would cost a second full read. After the watcher and the poll, because the
        // sweep ends by refreshing the dots and there is no reason to hold the count back
        // for it. A sign-in start reaches here a few seconds after the desktop appears; the
        // pause is for Wi-Fi, which on a laptop is often still connecting at that moment, and
        // a host that starts before it is up stops in its tab with nothing to serve.
        if (StandbyOnStart)
        {
            await Task.Delay(SignInGrace);
            await StandbyUnattendedAsync();

            // Before the keeper starts: its first look replaces the list this works from.
            if (KeepStandby) await _vm.ReopenTerminalsAsync();
        }

        StartKeeper();
    }

    /// <summary>
    /// How often the keeper looks. A minute is quick enough that a phone rarely finds a project
    /// missing, and slow enough that a host just launched has long since shown up in the
    /// process table — a check sooner than that would see it absent and open a second one.
    /// </summary>
    private static readonly TimeSpan KeeperInterval = TimeSpan.FromMinutes(1);

    // Hosts die while nobody is at the desk — a network drop, a sleep — and the tab they were
    // in stays up looking alive. This is what puts them back, in that same tab. It may grant
    // folder trust only on a --standby start, the consent the sign-in sweep already has.
    private void StartKeeper()
    {
        if (!KeepStandby) return;
        _vm.KeeperOn = true;
        _vm.KeeperMayGrantTrust = StandbyOnStart;

        _keeperTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = KeeperInterval };
        _keeperTimer.Tick += async (_, _) => await _vm.KeepStandbyAsync(mayGrantTrust: StandbyOnStart);
        _keeperTimer.Start();
    }

    /// <summary>How long a <c>--standby</c> start waits before opening hosts.</summary>
    private static readonly TimeSpan SignInGrace = TimeSpan.FromSeconds(15);

    // Rescans and filter changes reset the collection view, and the ListBox drops its
    // selection on reset. Rows keep their identity across a merge, so re-select the same
    // ones afterwards, minus any the filter now hides.
    private void KeepSelection(Action update)
    {
        var selected = Grid.SelectedItems.OfType<SessionRow>().ToList();
        update();
        if (selected.Count == 0) return;

        var survivors = selected.Where(_vm.RowsView.Contains).ToList();
        if (survivors.Count == Grid.SelectedItems.Count
            && survivors.All(Grid.SelectedItems.Contains)) return;

        Grid.SelectedItems.Clear();
        foreach (var row in survivors) Grid.SelectedItems.Add(row);
    }

    // The icon by the clock. It lives on this window's HWND (see TrayIcon), so it is built
    // here rather than in App, and it shows the same number the title bar spells out.
    private void StartTray()
    {
        _tray = new TrayIcon(this);
        _tray.Clicked += ToggleFromTray;
        _tray.MenuRequested += () => TrayMenu.ShowAtCursor(((App)Application.Current).ShowMainWindow);

        // Every scan recomputes the count, so the icon follows the view model rather than
        // running a poll of its own.
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.UnfinishedCount)) DrawTray();
        };
    }

    private void DrawTray()
    {
        int n = _vm.UnfinishedCount;
        // The tooltip carries the exact figure, which matters above 99 where the glyph
        // gives up and says "99+".
        _tray?.Update(n, $"Sky Session Claude\n{n} session{(n == 1 ? "" : "s")} still on the hook");
    }

    // A left click on the icon toggles: up if Sky is away or minimised, back to the tray if
    // it is already up. Deliberately not "activate if not focused" — clicking the tray hands
    // the foreground to the taskbar first, so the window's own IsActive is false by the time
    // this runs and every click would read as "show".
    private void ToggleFromTray()
    {
        if (IsVisible && WindowState != WindowState.Minimized) Hide();
        else ((App)Application.Current).ShowMainWindow();
    }

    // Auto-refresh when a session file changes (debounced in ProjectsWatcher).
    private void StartWatcher()
    {
        var dir = SessionScanner.DefaultProjectsDir();
        if (!System.IO.Directory.Exists(dir)) return;

        _watcher = new ProjectsWatcher(dir);
        _watcher.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            if (_vm.LiveUpdates && _vm.RefreshCommand.CanExecute(null))
                _vm.RefreshCommand.Execute(null);
        });
    }

    // Keep the "open in a terminal" dots honest. Polled rather than watched: opening a
    // session touches its file (so the watcher would catch the dot coming on), but closing
    // the terminal touches nothing, and a dot left lit sends a double-click looking for a
    // window that is gone. Background priority so it never competes with scrolling.
    private void StartLiveTimer()
    {
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3),
        };
        _liveTimer.Tick += async (_, _) => await _vm.RefreshLiveAsync();
        _liveTimer.Start();
    }

    // A: hide/show completed · D: done · X: abandon · Ctrl+Z/Ctrl+Y: undo/redo marks ·
    // R: refresh · Ctrl+R: restart · F: fork. Ignore while typing — the search box keeps its
    // own Ctrl+Z, which is what you mean while the caret is in it.
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                // Ctrl+R before plain R, or the refresh would swallow it.
                case Key.R:
                    _ = _vm.RestartSelectedAsync(Grid.SelectedItems.OfType<SessionRow>().ToList());
                    e.Handled = true;
                    return;
                // Ctrl+Shift+Z is redo everywhere else, so it is redo here too.
                case Key.Z when shift:
                case Key.Y:
                    _vm.Redo();
                    e.Handled = true;
                    return;
                case Key.Z:
                    _vm.Undo();
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.P:
                _vm.ToggleProjects();
                e.Handled = true;
                break;
            case Key.A:
                _vm.ToggleHideCompleted();
                e.Handled = true;
                break;
            case Key.D:
                _vm.Mark(Grid.SelectedItems.OfType<SessionRow>().ToList(), Disposition.Done);
                e.Handled = true;
                break;
            case Key.X:
                _vm.Mark(Grid.SelectedItems.OfType<SessionRow>().ToList(), Disposition.Abandoned);
                e.Handled = true;
                break;
            case Key.R:
                if (_vm.RefreshCommand.CanExecute(null)) _vm.RefreshCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F:
                ForkSelected();
                e.Handled = true;
                break;
        }
    }

    // F: fork the selected session — at the tip via the official --fork-session, or
    // from just before an earlier prompt via a truncated-copy fork (SessionForker).
    // Either way the original session file is never modified.
    private async void ForkSelected()
    {
        if (Grid.SelectedItems.OfType<SessionRow>().ToList() is not [var row])
        {
            _vm.StatusLine = "Select exactly one session to fork (F).";
            return;
        }

        var info = row.Info;
        if (string.IsNullOrEmpty(info.FilePath) || string.IsNullOrEmpty(info.Command))
        {
            _vm.StatusLine = "This session has no resumable file.";
            return;
        }

        IReadOnlyList<ForkPoint> points;
        try
        {
            points = await Task.Run(() => SessionForker.ListForkPoints(info.FilePath));
        }
        catch (Exception ex)
        {
            _vm.StatusLine = $"Could not read the session file: {ex.Message}";
            return;
        }

        var choices = new List<ForkChoice>
        {
            new("At the tip — everything up to now",
                "Official fork (claude --resume --fork-session)", null),
        };
        // Newest first, so recent fork points sit next to the tip option.
        foreach (var p in points.Reverse())
        {
            var when = p.Timestamp is DateTime t ? $"  ·  {t:yyyy-MM-dd HH:mm}" : "";
            choices.Add(new($"Before prompt #{p.Ordinal}{when}", $"“{p.Prompt}”", p.LeafUuid));
        }

        var dlg = new ForkDialog(row.Name, choices) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Choice is not { } choice) return;

        if (choice.LeafUuid is null)
        {
            Start(info.Command + " --fork-session");
            _vm.StatusLine = $"Forking \"{row.Name}\" at the tip in a new terminal.";
            return;
        }

        try
        {
            var newId = await Task.Run(() => SessionForker.ForkFrom(info.FilePath, choice.LeafUuid));
            Start($"cd \"{info.Cwd}\"; claude --resume {newId}");
            _vm.StatusLine = $"Forked \"{row.Name}\" ({choice.Title.ToLowerInvariant()}) → new session {newId[..8]}…";
        }
        catch (Exception ex)
        {
            _vm.StatusLine = $"Fork failed: {ex.Message}";
        }
    }

    // Double-click a row -> jump to the terminal already running this session if one is
    // open; otherwise open a new terminal in that folder and resume the session.
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is not SessionRow row || string.IsNullOrEmpty(row.Command)) return;

        if (TryFocusRunning(row))
        {
            _vm.StatusLine = $"Switched to the terminal already running \"{row.Name}\".";
            return;
        }

        Start(_vm.ResumeCommandFor(row));
    }

    /// <summary>
    /// Drop into one project's sessions. The project dropdown and the list switch already
    /// exist, so this drives them rather than opening anything of its own — which also means
    /// the way back out is the control the operator can already see.
    /// </summary>
    private void ProjectGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ProjectGrid.SelectedItem is not ProjectRow project) return;

        _vm.OpenProject(project);
        _vm.StatusLine = $"Showing the {_vm.Rows.Count(r => r.Info.Project == project.Project)}"
            + $" session(s) in \"{project.Project}\" — untick Projects' filter to see them all.";
    }

    // True if this session is live in a terminal and we brought that window to the front.
    // Any failure (not running, or no focusable window) falls through to a fresh resume.
    private static bool TryFocusRunning(SessionRow row)
    {
        try
        {
            if (!LiveSessions.Scan().TryGetValue(row.Info.SessionId, out var running)) return false;
            return running.Any(session => SessionWindows.TryFocus(session.Pid));
        }
        catch
        {
            return false;
        }
    }

    private void RestartStaleBtn_Click(object sender, RoutedEventArgs e) =>
        _ = _vm.RestartStaleAsync();

    // Standby: a claude rc host per recently worked-in project, the same sweep as
    // `SessionCli standby --yes`. The plan comes back first and the dialog is the --yes —
    // nothing here is at risk, but a terminal per project is a thing to be told about before
    // it lands on the desktop rather than after.
    private async void StandbyBtn_Click(object sender, RoutedEventArgs e) =>
        await StandbyOnceAsync(ask: true);

    /// <summary>
    /// The sweep a <c>--standby</c> launch runs: the same plan, opened without the dialog.
    /// Nothing the dialog protects is at risk — every terminal it opens is one it just made —
    /// but the dialog was also where the trust grants were read out before the click, and an
    /// unattended run gives that answer for every folder in the plan unasked. That is what
    /// putting <c>--standby</c> on the Run entry consents to, and the README says so.
    /// </summary>
    private Task StandbyUnattendedAsync() => StandbyOnceAsync(ask: false);

    private async Task StandbyOnceAsync(bool ask)
    {
        // The button is disabled for the whole errand, but the check is here too: the scan
        // behind a plan takes seconds and nothing on screen says so, and a click that lands in
        // that gap used to buy a second plan, a second dialog and two hosts per project. It
        // also keeps a click on the button and the sign-in sweep from running at once.
        if (!_vm.NotSweeping) return;
        _vm.IsPlanningStandby = true;
        try
        {
            await StandbyAsync(ask);
        }
        finally
        {
            _vm.IsPlanningStandby = false;
        }
    }

    private async Task StandbyAsync(bool ask)
    {
        StandbyPlan plan;
        _vm.StatusLine = "Looking for projects to put on standby…";
        try
        {
            plan = await _vm.PlanStandbyAsync();
        }
        catch (Exception ex)
        {
            _vm.StatusLine = $"Could not work out what to put on standby: {ex.Message}";
            return;
        }

        // Every project has a host and only dead tabs are left over: clear them without the
        // dialog, which is there for terminals about to appear, not for ones about to go.
        if (plan.Open.Count == 0 && plan.Close.Count > 0)
        {
            await _vm.StandbyAsync(plan);
            return;
        }

        if (plan.Open.Count == 0)
        {
            // Most of the time every skip says the same thing — already on standby — so the
            // reasons are counted rather than listed.
            var why = string.Join(", ", plan.Skipped
                .GroupBy(s => s.Reason)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Count()} {g.Key}"));

            _vm.StatusLine = plan.Skipped.Count > 0
                ? $"Nothing to put on standby — all {plan.Skipped.Count} project(s) found were passed over: {why}."
                : "No project has been worked in within the last 7 days.";
            return;
        }

        if (ask)
        {
            _vm.StatusLine = $"{plan.Open.Count} project(s) to put on standby"
                + (plan.Skipped.Count > 0 ? $", {plan.Skipped.Count} passed over" : "")
                + " — the plan is up, waiting on your say-so.";

            var dlg = new StandbyDialog(plan, MainViewModel.StandbyPreamble(plan)) { Owner = this };
            if (dlg.ShowDialog() != true)
            {
                _vm.StatusLine = "Standby cancelled — nothing was opened.";
                return;
            }
        }

        await _vm.StandbyAsync(plan);
    }

    private void CopyBtn_Click(object sender, RoutedEventArgs e)
    {
        var commands = Grid.SelectedItems.OfType<SessionRow>()
            .Select(_vm.ResumeCommandFor)
            .Where(c => !string.IsNullOrEmpty(c))
            .ToList();

        if (commands.Count == 0)
        {
            _vm.StatusLine = "No rows selected.";
            return;
        }

        Clipboard.SetText(string.Join(Environment.NewLine, commands));
        _vm.StatusLine = $"Copied {commands.Count} resume command(s) to the clipboard.";
    }

    private void Changelog_Click(object sender, RoutedEventArgs e)
    {
        // ShellExecute so the URL opens in the default browser.
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://github.com/skfd/sky-session-claude/releases",
            UseShellExecute = true,
        });
    }

    // Where every terminal this window opens comes from; TerminalLauncher explains why it
    // takes the route it does.
    private static void Start(string command) => TerminalLauncher.Start(command);
}
