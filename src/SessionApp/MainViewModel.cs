using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SessionCore;

namespace SessionApp;

public partial class MainViewModel : ObservableObject
{
    private readonly SessionScanner _scanner = new();
    /// <summary>The sidecars other processes write; the live tick re-reads them all in one call.</summary>
    private readonly SharedStores _stores = new();
    private DispositionStore _dispositions => _stores.Dispositions;

    /// <summary>
    /// What Ctrl+Z and Ctrl+Y walk back and forth over. Marks only, for now, and only this
    /// window's own — see <see cref="EditHistory"/> for why it neither persists nor guards
    /// against the store's other writers.
    /// </summary>
    private readonly EditHistory _history = new();

    /// <summary>
    /// Which names are Sky's own. Held here rather than looked up per call because the
    /// background pass reads it on every tick, and because one instance per window is what
    /// keeps its reload-merge-replace meaningful.
    /// </summary>
    private NameStore _names => _stores.Names;

    /// <summary>Every live session's current name, for the collision rule.</summary>
    private IReadOnlyCollection<string> _liveNames = [];

    /// <summary>What agents have declared about their sessions, for the project fold.</summary>
    private DeclarationStore _declarations => _stores.Declarations;

    /// <summary>
    /// Which projects the operator set aside — parked, done, automated. Their sessions and
    /// rows leave the default views and the count by the clock: a red card on a project parked
    /// on purpose is a question nobody is going to answer. Show-all brings them back.
    /// </summary>
    private ProjectStandingStore _standings => _stores.Standings;

    private bool SetAside(string? folder) =>
        folder is { Length: > 0 } f && _standings.Of(f) != Standing.Active;

    /// <summary>Backing list; the grid binds to <see cref="RowsView"/> so filters apply.</summary>
    public ObservableCollection<SessionRow> Rows { get; } = new();

    public ICollectionView RowsView { get; }

    /// <summary>
    /// The same scan rolled up one level: one row per project instead of one per session.
    ///
    /// A second list rather than a grouping of the first, which is the shape
    /// <c>list --projects</c> settled on and for the same reasons. Most projects are quiet,
    /// so grouping would mostly produce headers over nothing; the note wants a line of its
    /// own, which a header has nowhere to put; and the fold arrives sorted by urgency while
    /// the cards are sorted by recency, which is one sort order too many for one list.
    /// </summary>
    public ObservableCollection<ProjectRow> Projects { get; } = new();

    public ICollectionView ProjectsView { get; }

    // --- filter-bar state ---------------------------------------------------
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _hideCompleted = true;
    [ObservableProperty] private bool _showAbandoned;
    [ObservableProperty] private string _statusFilter = AllStatusesLabel;
    [ObservableProperty] private string _projectFilter = AllProjectsLabel;

    // --- scan options -------------------------------------------------------
    [ObservableProperty] private bool _allProjects = true;

    /// <summary>Effective row cap passed to the scanner ("All" maps to int.MaxValue).</summary>
    [ObservableProperty] private int _top = int.MaxValue;

    /// <summary>
    /// Label bound to the "Show" dropdown; drives <see cref="Top"/>. Defaults to "All":
    /// a capped list can hide an old unfinished session just past the cut, and the parse
    /// cache keys on (path, mtime, size), so the full scan is paid once per run.
    /// </summary>
    [ObservableProperty] private string _topSelection = "All";

    public ObservableCollection<string> TopOptions { get; } =
        new() { "50", "100", "250", "500", "All" };

    /// <summary>When on, a filesystem watcher auto-refreshes on session file changes.</summary>
    [ObservableProperty] private bool _liveUpdates = true;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusLine = "";

    /// <summary>
    /// Footer build label, e.g. "v1.6.0 · 5c5afdc", from the assembly so it can never
    /// drift from the csproj version. The "· sha" comes from InformationalVersion's
    /// "+commit" suffix and is what tells two builds of the same version apart — so a
    /// rebuild is visibly current — and is dropped when the suffix is absent.
    /// </summary>
    public static string VersionLabel { get; } = BuildVersionLabel();

    private static string BuildVersionLabel()
    {
        var info = System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute a, ..]
                ? a.InformationalVersion
                : "?";

        var parts = info.Split('+');
        var version = parts[0];
        var sha = parts.Length > 1 ? parts[1] : "";
        return sha.Length >= 7 ? $"v{version} · {sha[..7]}" : $"v{version}";
    }

    /// <summary>
    /// Window/taskbar caption: "Sky N sessions", N = rows still open (not completed,
    /// not abandoned) regardless of the current filters.
    /// </summary>
    [ObservableProperty] private string _windowTitle = "Sky sessions";

    /// <summary>
    /// How many sessions are still on the hook — not settled, not crossed out, not in a
    /// set-aside project, and somebody actually sat in them (an unattended run reports
    /// through its own channel or its parent session). The window title says it in words
    /// and the tray icon <em>is</em> it, so both read the one number.
    /// </summary>
    [ObservableProperty] private int _unfinishedCount;

    public const string AllStatusesLabel = "(all statuses)";
    public const string AllProjectsLabel = "(all projects)";

    public ObservableCollection<string> StatusOptions { get; } = new() { AllStatusesLabel };
    public ObservableCollection<string> ProjectOptions { get; } = new() { AllProjectsLabel };

    /// <summary>
    /// Set by the view: runs the given update and re-applies the list selection afterwards.
    /// A view refresh (or a row move) raises a collection reset, and WPF's Selector drops
    /// the selection on reset, so the view has to put it back.
    /// </summary>
    public Action<Action>? SelectionKeeper { get; set; }

    public MainViewModel()
    {
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = FilterRow;

        ProjectsView = new CollectionViewSource { Source = Projects }.View;
        ProjectsView.Filter = FilterProject;
    }

    private void KeepingSelection(Action update)
    {
        if (SelectionKeeper is null) update();
        else SelectionKeeper(update);
    }

    private void RefreshView() => KeepingSelection(() =>
    {
        RowsView.Refresh();
        ProjectsView.Refresh();
    });

    // --- the two lists ------------------------------------------------------

    /// <summary>
    /// Which list the window is showing. False (the default) is the session cards this app
    /// has always been: the project view answers a different question and should be asked
    /// for, not arrived in.
    /// </summary>
    [ObservableProperty] private bool _showProjects;

    /// <summary>
    /// Drop the projects with nothing to say. Quiet is most of them — 26 of 49 on the machine
    /// this was built on — and a list of "nothing pending" is a list nobody reads.
    /// </summary>
    [ObservableProperty] private bool _hideQuietProjects = true;

    partial void OnShowProjectsChanged(bool value) => UpdateStatusLine();
    partial void OnHideQuietProjectsChanged(bool value) => RefreshView();

    private bool FilterProject(object obj)
    {
        if (obj is not ProjectRow p) return false;

        if (HideQuietProjects && !p.WantsSomething) return false;
        if (HideQuietProjects && SetAside(p.Folder)) return false;

        // Search reads the project's own words: its name, the folder, and the note — which is
        // where "the thing about the bike parking" actually is.
        if (SearchText is { Length: > 0 } q
            && !p.Project.Contains(q, StringComparison.OrdinalIgnoreCase)
            && !p.Folder.Contains(q, StringComparison.OrdinalIgnoreCase)
            && !p.Note.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;

        return true;
    }

    /// <summary>
    /// Drop into one project's sessions: set the project filter and switch lists. Both
    /// controls already exist, so drilling down is driving them rather than new machinery.
    /// </summary>
    public void OpenProject(ProjectRow project)
    {
        AllProjects = true;
        ProjectFilter = project.Project;
        ShowProjects = false;
    }

    // Re-apply filters whenever any filter input changes.
    partial void OnSearchTextChanged(string value) => RefreshView();
    partial void OnHideCompletedChanged(bool value) => RefreshView();
    partial void OnShowAbandonedChanged(bool value) => RefreshView();
    partial void OnStatusFilterChanged(string value) => RefreshView();
    partial void OnProjectFilterChanged(string value) => RefreshView();

    // Changing scan scope re-scans (fire-and-forget; the command guards reentrancy).
    partial void OnAllProjectsChanged(bool value)
    {
        if (RefreshCommand.CanExecute(null)) RefreshCommand.Execute(null);
    }

    partial void OnTopSelectionChanged(string value)
    {
        Top = value == "All" ? int.MaxValue : int.Parse(value);
        if (RefreshCommand.CanExecute(null)) RefreshCommand.Execute(null);
    }

    private bool FilterRow(object obj)
    {
        if (obj is not SessionRow r) return false;

        if (HideCompleted && r.Settled) return false;
        if (HideCompleted && SetAside(r.Info.RealCwd)) return false;
        // Nobody sat in it, so nobody is on the hook for it: a scheduled run reports through
        // its own channel or its parent session. Hidden with the settled rather than always,
        // so turning Hide completed off still shows everything that is on disk.
        if (HideCompleted && r.Info.Unattended) return false;
        if (!ShowAbandoned && r.Abandoned) return false;
        if (StatusFilter != AllStatusesLabel && r.Status != StatusFilter) return false;
        if (ProjectFilter != AllProjectsLabel && r.Project != ProjectFilter) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var q = SearchText.Trim();
            bool hit =
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Project.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.LastPrompt.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Recap.Contains(q, StringComparison.OrdinalIgnoreCase);
            if (!hit) return false;
        }
        return true;
    }

    // Concurrent execution allowed so a live-watcher tick can refresh even while a
    // manual refresh is resolving; both resume on the UI thread and merge serially.
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        StatusLine = "Scanning...";
        try
        {
            var options = new ScanOptions { All = AllProjects, Top = Top };
            // Parse off the UI thread; the cache makes repeat scans cheap.
            var infos = await Task.Run(() => _scanner.Scan(options));

            KeepingSelection(() =>
            {
                Merge(infos);
                SyncDispositions();
                SyncDeclarations();
                RebuildFilterOptions();
                RowsView.Refresh();
            });
            await RefreshLiveAsync();
            // After the live pass, not before: the fold rules `broken` out for a session whose
            // process is there, and without the dots it would call every mid-turn session a
            // corpse — including, reliably, the one doing the reading.
            KeepingSelection(MergeProjects);
            UpdateWindowTitle();
            _lastScanCount = infos.Count;
            UpdateStatusLine();   // carries the dispositions warning itself
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Light the dot on every row whose session is open in a terminal right now.
    /// Called after each scan and on the view's timer — a terminal closing writes to no
    /// session file, so the filesystem watcher would never notice the dot going out.
    /// Cheap enough to poll: a handful of small registry files plus a pid lookup each.
    /// </summary>
    public async Task RefreshLiveAsync()
    {
        Dictionary<string, List<LiveSession>> live;
        try
        {
            live = await Task.Run(LiveSessions.Scan);
        }
        catch
        {
            return;   // registry unreadable — leave the dots as they were
        }

        foreach (var row in Rows)
            row.Live = live.TryGetValue(row.Info.SessionId, out var running) && running.Count > 0
                ? running[0]
                : null;

        _liveNames = SessionNaming.LiveNamesOf(live);

        // Every sidecar here has writers outside this process -- `SessionCli rename`, `done`,
        // `state`, `project`, or a session renaming itself -- and none of them touches a
        // session file, so the watcher never hears. Sky outlives those calls by days; whatever
        // is not re-read here is frozen at launch (the 10-12 regression). Before the rename
        // pass, which would otherwise read a name recorded elsewhere as the operator's.
        var changed = _stores.Reload();

        UpdateStaleCount();
        await UpdateStandbyCountAsync();
        await RenamePassAsync(live);

        if (changed.HasFlag(StoreChange.Dispositions))
        {
            KeepingSelection(() =>
            {
                SyncDispositions();
                RowsView.Refresh();
            });
            UpdateWindowTitle();
        }

        if (changed.HasFlag(StoreChange.Declarations))
        {
            // A declaration can settle its session now, so the rows, the filter and the
            // title all have to re-read, not just the project fold.
            KeepingSelection(() =>
            {
                SyncDeclarations();
                RowsView.Refresh();
                MergeProjects();
            });
            UpdateWindowTitle();
            UpdateStatusLine();
        }

        Beat();
        ReadDoctor();

        if (changed.HasFlag(StoreChange.Standings))
        {
            KeepingSelection(() =>
            {
                RowsView.Refresh();
                ProjectsView.Refresh();
            });
            UpdateWindowTitle();
            UpdateStatusLine();
        }
    }

    /// <summary>
    /// The command that reopens a session, under the name the policy chose for it — and
    /// recorded as Sky's in the same breath, because a name that reaches a transcript without
    /// a record is one nothing will ever improve on again.
    ///
    /// Recorded even for the copy-to-clipboard path, which may never be run: a record whose
    /// name never lands is inert, since a record only speaks while it still matches what the
    /// session answers to.
    /// </summary>
    public string ResumeCommandFor(SessionRow row) =>
        row.Info.CommandNamed(SessionNaming.NameForLaunch(
            SessionNaming.InputsFor(row.Info, row.Live, _liveNames), _names));

    // --- naming -------------------------------------------------------------

    /// <summary>
    /// Give every live session a better name where one is available.
    ///
    /// This runs on the existing poll rather than at restart time, which is what makes
    /// "the name follows the conversation" true rather than aspirational: doing it only when
    /// something restarts would leave a session under a wrong name until an unrelated event
    /// happened to move it.
    ///
    /// It is safe to have at all because there is exactly one app -- a second launch signals
    /// the window already up and exits (SingleInstance) -- so there is one actor and no
    /// leader to elect. And it is allowed to happen unasked because renaming is the only
    /// thing that cannot lose anything: a restart can drop a pending approval, `trust` can
    /// close a session, answering a question puts words in your mouth.
    /// </summary>
    private async Task RenamePassAsync(Dictionary<string, List<LiveSession>> live)
    {
        if (_renaming) return;
        _renaming = true;
        try
        {
            // Over the live registry, not over the rows. A session with no transcript yet has
            // no row -- and a terminal that was opened and not yet used is exactly the session
            // sitting on a derived name, which is the case the floor exists for. Walking rows
            // skipped every one of them.
            var rows = Rows.ToDictionary(r => r.Info.SessionId, StringComparer.OrdinalIgnoreCase);

            foreach (var session in live.Values.SelectMany(v => v).ToList())
            {
                // Per session, not around the loop. One that throws must not end the pass for
                // the ones after it -- the order is stable, so a single bad session would
                // otherwise hide the same tail of the registry on every tick, forever.
                try
                {
                    if (!Renameable(session)) continue;

                    var inputs = rows.TryGetValue(session.SessionId, out var row)
                        ? SessionNaming.InputsFor(row.Info, session, _liveNames)
                        : SessionNaming.InputsFor(session, _liveNames);

                    var decision = NamePolicy.Decide(inputs, _names);
                    if (!decision.HasName || decision.Origin is not { } origin) continue;

                    var was = session.Name;
                    var result = await SessionNaming.RenameAsync(session, decision.Name!, origin, _names);
                    if (result.Ok) StatusLine = $"Renamed \"{was}\" to \"{decision.Name}\" -- {decision.Why}.";
                }
                catch
                {
                    // Nothing was lost; the next tick tries this one again.
                }
            }
        }
        finally
        {
            _renaming = false;
        }
    }

    /// <summary>One pass at a time: a tick during a pass would decide from the same stale rows.</summary>
    private bool _renaming;

    /// <summary>
    /// Whether the background pass should try this session at all.
    ///
    /// Only `cli` sessions act on a rename -- the desktop app and the SDK publish the pipe,
    /// accept the bytes and do nothing. The verb still tries anything, because a build that
    /// starts honouring these should quietly begin working; a poll loop must not, or every
    /// tick spends ten seconds of timeouts per session that will never comply, forever.
    ///
    /// Nor is a session mid-turn worth waiting on: it is not lost, it is just busy, and the
    /// next tick costs nothing.
    /// </summary>
    private static bool Renameable(LiveSession live) =>
        live.CanRename
        && string.Equals(live.Entrypoint, "cli", StringComparison.OrdinalIgnoreCase)
        && (string.Equals(live.Status, "idle", StringComparison.OrdinalIgnoreCase)
            || string.Equals(live.Status, "waiting", StringComparison.OrdinalIgnoreCase));

    /// <summary>Push the store's marks onto every row, whoever wrote them.</summary>
    private void SyncDispositions()
    {
        foreach (var row in Rows)
            row.Disposition = _dispositions.Get(row.Info.SessionId);
    }

    /// <summary>
    /// Push what agents have declared onto every row, the same way. A standing exhausted or
    /// needs-read claim settles its session, so the filter and the title read these too.
    /// </summary>
    private void SyncDeclarations()
    {
        foreach (var row in Rows)
            row.Declaration = _declarations.Get(row.Info.SessionId);
    }

    // --- restarting ---------------------------------------------------------

    /// <summary>
    /// How many running sessions are behind the installed build and can be swept up without
    /// asking. Drives the toolbar button's label, so it says what the button will actually do.
    /// </summary>
    [ObservableProperty] private int _staleCount;

    [ObservableProperty] private bool _isRestarting;

    /// <summary>
    /// Whether a sweep may start: one at a time, and neither twice. Not because they would
    /// corrupt each other — a restart borrows a console and types into it (see ConsoleInput),
    /// which a terminal opening elsewhere cannot disturb — but because they share the one
    /// status line and the desk. Two running at once means a progress line that names one of
    /// them while the other is what is actually happening.
    /// </summary>
    public bool NotSweeping => !IsRestarting && !IsStandingBy && !IsPlanningStandby;

    public string RestartStaleLabel =>
        StaleCount > 0 ? $"Restart stale ({StaleCount})" : "Restart stale";

    partial void OnStaleCountChanged(int value) =>
        OnPropertyChanged(nameof(RestartStaleLabel));

    partial void OnIsRestartingChanged(bool value) =>
        OnPropertyChanged(nameof(NotSweeping));

    private void UpdateStaleCount() => StaleCount = Sweepable().Count;

    /// <summary>
    /// The sessions a sweep may take: running, behind the installed build, provably idle,
    /// and not ones you have crossed out. Anything merely plausible is left for you to
    /// restart yourself — see <see cref="RestartPolicy"/>.
    /// </summary>
    private List<SessionRow> Sweepable() =>
        Rows.Where(r => r.IsLive && r.IsStale && !r.Abandoned && r.Verdict.CanSweep).ToList();

    /// <summary>Restart the rows the operator picked, including the ones only offered.</summary>
    public async Task RestartSelectedAsync(IReadOnlyList<SessionRow> rows)
    {
        var targets = rows.Where(r => r.CanRestart).ToList();
        if (targets.Count == 0)
        {
            var blocked = rows.FirstOrDefault(r => r.IsLive);
            StatusLine = blocked is not null
                ? $"Cannot restart \"{blocked.Name}\": {blocked.Verdict.Reason}."
                : "Select a session that is open in a terminal.";
            return;
        }

        await RestartAll(targets, Array.Empty<SessionRow>());
    }

    /// <summary>
    /// Restart every stale session that is provably idle, and account for the ones skipped —
    /// silence about them would read as "all done" when half the terminals still nag.
    /// </summary>
    public async Task RestartStaleAsync()
    {
        var targets = Sweepable();
        var skipped = Rows.Where(r => r.IsLive && r.IsStale && !r.Abandoned && !r.Verdict.CanSweep).ToList();

        if (targets.Count == 0)
        {
            StatusLine = skipped.Count == 0
                ? "Nothing to restart — every running session is on the installed build."
                : $"Nothing can be restarted unattended right now: {Tally(skipped)}.";
            return;
        }

        await RestartAll(targets, skipped);
    }

    private async Task RestartAll(IReadOnlyList<SessionRow> targets, IReadOnlyList<SessionRow> skipped)
    {
        if (IsRestarting) return;
        IsRestarting = true;
        try
        {
            int done = 0;
            var failures = new List<string>();

            for (int i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                if (row.Live is not { } live) continue;

                StatusLine = $"Restarting \"{row.Name}\" ({i + 1} of {targets.Count})…";

                // Decided here rather than inside the restart, and recorded as it is decided:
                // a launch path that names a session for itself re-freezes the last
                // placeholder every time, and the store buys nothing.
                var name = SessionNaming.NameForLaunch(
                    SessionNaming.InputsFor(row.Info, live, _liveNames), _names);

                var result = await SessionRestarter.RestartAsync(live, name);
                if (result.Ok) done++;
                else failures.Add($"\"{row.Name}\" — {result.Message}");

                await RefreshLiveAsync();
            }

            var parts = new List<string> { $"Restarted {done} of {targets.Count}" };
            if (skipped.Count > 0) parts.Add($"skipped {skipped.Count} ({Tally(skipped)})");
            if (failures.Count > 0) parts.Add(string.Join("; ", failures));
            StatusLine = string.Join("  ·  ", parts) + ".";
        }
        finally
        {
            IsRestarting = false;
        }
    }

    // --- standby ------------------------------------------------------------

    /// <summary>
    /// How many projects worked in lately have no <c>claude rc</c> host answering for them —
    /// what the toolbar button would open. Read off the rows already on screen rather than a
    /// scan of its own, so it inherits whatever the filter bar is scoped to; the plan the
    /// button states is decided on a full scan when it is clicked, which is why this number
    /// is allowed to be an estimate and the plan never is.
    /// </summary>
    [ObservableProperty] private int _standbyCount;

    [ObservableProperty] private bool _isStandingBy;

    /// <summary>
    /// The half of standby the other flag does not cover: working out the plan, and the dialog
    /// waiting on an answer. The scan behind a plan takes seconds on a machine with a few
    /// hundred sessions and nothing on screen says so, so a second click lands in the gap — and
    /// a second click used to mean a second plan, a second dialog, and two hosts per project
    /// once both were answered. <see cref="IsStandingBy"/> cannot be reused for it: it is what
    /// <see cref="StandbyAsync"/> checks to refuse a re-entry, and setting it early would make
    /// the sweep refuse its own plan.
    /// </summary>
    [ObservableProperty] private bool _isPlanningStandby;

    public string StandbyLabel => StandbyCount > 0 ? $"Standby ({StandbyCount})" : "Standby";

    partial void OnStandbyCountChanged(int value) =>
        OnPropertyChanged(nameof(StandbyLabel));

    partial void OnIsStandingByChanged(bool value) =>
        OnPropertyChanged(nameof(NotSweeping));

    partial void OnIsPlanningStandbyChanged(bool value) =>
        OnPropertyChanged(nameof(NotSweeping));

    /// <summary>
    /// Recount on the live tick, not on the scan: what changes the answer is a host coming up
    /// or going away, and neither writes a session file for the watcher to notice.
    /// </summary>
    private async Task UpdateStandbyCountAsync()
    {
        var infos = Rows.Select(r => r.Info).ToList();
        var now = DateTime.Now;
        try
        {
            StandbyCount = await Task.Run(() => Standby.Decide(infos, now).Open.Count);
        }
        catch
        {
            // A folder that went away mid-stat, or a pointer being rewritten. The next tick
            // counts again; a wrong number on a button is not worth a dialog.
        }
    }

    /// <summary>
    /// What standby would do, decided the way the CLI decides it: over every project, not the
    /// ones the filter bar happens to be showing. The scanner's cache makes the second scan of
    /// a session cheap, so this costs about what a refresh does.
    /// </summary>
    public async Task<StandbyPlan> PlanStandbyAsync()
    {
        var now = DateTime.Now;
        return await Task.Run(() => Standby.Reuse(
            Standby.Decide(_scanner.Scan(new ScanOptions { All = true, Top = int.MaxValue }), now),
            HostShells.Dead()));
    }

    /// <summary>
    /// What to say above the plan. The trust line is read rather than warned about now: a
    /// folder Claude Code has never been trusted with does not start a host, and <c>claude rc</c>
    /// will not ask — it says to run <c>claude</c> there once and stops, where nothing outside
    /// that terminal can see it happen. Clicking Open is the answer to that prompt, given for
    /// every folder in the list at once, so it has to be said before the click and not after.
    /// </summary>
    public static string StandbyPreamble(StandbyPlan plan) =>
        $"A claude rc host in each of these {plan.Open.Count} project(s): the phone can open a"
        + " session in any of them whenever you ask it to, and nothing is opened until then."
        + (TerminalLauncher.HasWindowsTerminal
            ? " They share one Windows Terminal window, a tab each — close a tab to stop that"
              + " host, close the window to stop them all."
            : " Each opens a terminal of its own.")
        + (plan.Open.Count(t => t.NeedsTrust) is var untrusted && untrusted > 0
            ? $" {(untrusted == 1 ? "One has" : $"{untrusted} have")} never been trusted with"
              + " Claude Code and would stop at the folder-trust gate, so opening records the"
              + " trust for them — ~/.claude.json is backed up first."
            : "");

    /// <summary>
    /// Open a host per project. Nothing here can lose work — every terminal it opens is one it
    /// just made — so the only thing to account for afterwards is what it passed over.
    /// </summary>
    public async Task StandbyAsync(StandbyPlan plan)
    {
        if (IsStandingBy || (plan.Open.Count == 0 && plan.Close.Count == 0)) return;
        IsStandingBy = true;
        try
        {
            // Nothing to open, only dead tabs to clear: a short errand with a short report.
            if (plan.Open.Count == 0)
            {
                var swept = await Task.Run(() => StandbyLauncher.Launch(plan));
                StatusLine = $"Standby is up; {swept.Summary()}.";
                StandbyLog.Write(swept.Summary());
                return;
            }

            StatusLine = plan.Open.Count == 1
                ? $"Opening a host in \"{plan.Open[0].Project}\"…"
                : $"Opening {plan.Open.Count} hosts…";

            // Trust before terminals: a folder the gate stops is a tab that opens and a host
            // that never comes up, and the click that got here is the answer to that gate.
            var untrusted = plan.Open.Where(t => t.NeedsTrust).ToList();
            var refused = 0;
            if (untrusted.Count > 0)
                refused = await Task.Run(() =>
                    untrusted.Count(t => !ClaudeTrust.Grant(t.Folder).Ok));

            // Off the UI thread: typing into old tabs and a run of new ones long enough to be
            // split both wait between steps. See StandbyLauncher for which tab each host gets.
            var outcome = await Task.Run(() => StandbyLauncher.Launch(plan));
            Keeper.Attempted(plan.Open.Select(t => t.Folder), DateTime.Now);

            // Every way in here is a sweep: the button, the sign-in start, the keeper putting
            // back what it lost. None of them should leave an empty row per host on the phone.
            QuietRows.Expect(plan.Open.Select(t => t.Folder), DateTime.UtcNow);
            StandbyLog.Write($"opened {string.Join(", ", plan.Open.Select(t => t.Project))}: {outcome.Summary()}");

            var named = string.Join(", ", plan.Open.Select(t => t.Project));
            var also = plan.Skipped.Count > 0 ? $"; skipping {plan.Skipped.Count}" : "";
            StatusLine = $"{plan.Open.Count} project(s) on standby: {named}{also}"
                + (outcome.Summary() is { Length: > 0 } how ? $" ({how})." : ".")
                + " Give them a moment to connect."
                + (refused > 0
                    ? $" {refused} could not be trusted and will stop at the gate — check its tab."
                    : "");

            await RefreshLiveAsync();
        }
        finally
        {
            IsStandingBy = false;
        }
    }

    /// <summary>
    /// Remembers when each folder was last given a host, so the keeper backs off one that
    /// keeps going down. Every way of opening hosts counts against it — the button and the
    /// sign-in sweep too — so the keeper never relaunches what was opened a minute ago.
    /// </summary>
    public StandbyKeeper Keeper { get; } = new();

    /// <summary>Which held reasons the log has already been told — see <see cref="KeeperNotes"/>.</summary>
    private readonly KeeperNotes _keeperNotes = new();

    // --- heartbeat and the doctor's verdict ----------------------------------

    /// <summary>
    /// Whether this window runs the keeper; set by the window before its first tick. Only that
    /// one beats: a <c>--multi</c> window is a second look, not the Sky that keeps standby up.
    /// </summary>
    public bool KeeperOn { get; set; }

    /// <summary>Whether the keeper may grant folder trust — a <c>--standby</c> start.</summary>
    public bool KeeperMayGrantTrust { get; set; }

    private DateTimeOffset? _keeperLookedAt;
    private DateTime _lastBeat;
    private static readonly TimeSpan BeatEvery = TimeSpan.FromSeconds(30);

    private DoctorReport? _doctor;
    private DateTime _doctorStamp;

    /// <summary>A verdict older than this is the scheduled check not running, not news.</summary>
    private static readonly TimeSpan DoctorFresh = TimeSpan.FromHours(24);

    /// <summary>
    /// Say, in <c>heartbeat.json</c>, that this Sky is alive, that its tick turns, when the
    /// keeper last looked and which write of each shared store it holds. Written from the
    /// tick that reloads the stores, after the reload, so <c>SessionCli doctor</c> comparing
    /// the stamps to the files is checking the same thing the 10-12 regression broke.
    /// </summary>
    private void Beat()
    {
        if (!KeeperOn || DateTime.UtcNow - _lastBeat < BeatEvery) return;
        _lastBeat = DateTime.UtcNow;
        new Heartbeat
        {
            At = DateTimeOffset.Now,
            Pid = Environment.ProcessId,
            Version = VersionLabel,
            KeeperOn = KeeperOn,
            KeeperMayGrantTrust = KeeperMayGrantTrust,
            KeeperLookedAt = _keeperLookedAt,
            Stores = new(_stores.LoadedStamps),
        }.Write();
    }

    /// <summary>Pick up a new verdict from the scheduled doctor; one stat when there is none.</summary>
    private void ReadDoctor()
    {
        DateTime stamp;
        try { stamp = System.IO.File.Exists(DoctorReport.DefaultPath) ? System.IO.File.GetLastWriteTimeUtc(DoctorReport.DefaultPath) : default; }
        catch { return; }
        if (stamp == _doctorStamp) return;

        _doctorStamp = stamp;
        _doctor = stamp == default ? null : DoctorReport.Read();
        UpdateStatusLine();
    }

    /// <summary>
    /// The keeper's turn: put back any host this week's projects have lost, and clear the
    /// tabs dead ones left, without asking. See <see cref="StandbyKeeper"/> for the restraint,
    /// and <paramref name="mayGrantTrust"/> for the one thing it will not do unless told.
    ///
    /// The full plan costs a scan, so it is only made when there is something to find: the
    /// button's own count says a project has no host, or a dead tab is sitting there.
    /// </summary>
    public async Task KeepStandbyAsync(bool mayGrantTrust)
    {
        _keeperLookedAt = DateTimeOffset.Now;
        if (!NotSweeping)
        {
            StandbyLog.Write($"keeper: waiting on a sweep already running (restart {IsRestarting}, standby {IsStandingBy}, planning {IsPlanningStandby})");
            return;
        }
        IsPlanningStandby = true;
        try
        {
            // Behind the gate on purpose: a restart sweep takes sessions down for a moment,
            // and those are not closed.
            await Task.Run(() => OpenTerminals.Observe(LiveSessions.All(), SignIn.TimeUtc()));

            // Before the early return below too: a terminal archived from the phone is closed
            // whether or not any host is missing.
            await CloseDismissedTerminalsAsync();

            // Before the early return below, which is the usual case: retirement is about the
            // hosts that are up, and those are exactly what "nothing missing" leaves alone.
            if (Keeper.RetireDue(DateTime.Now))
                await RetireQuietHostsAsync();

            // The empty rows the last sweep's hosts made, archived once each host is up.
            foreach (var line in await Task.Run(() => QuietRows.Settle(_codeRows, DateTime.UtcNow)))
                StandbyLog.Write(line);

            if (StandbyCount == 0 && (await Task.Run(() => HostShells.Dead())).Count == 0)
            {
                Keeper.AllUp();
                return;
            }

            var plan = Keeper.Hold(await PlanStandbyAsync(), DateTime.Now, mayGrantTrust);
            foreach (var line in _keeperNotes.Lines(plan.Skipped.Where(s => !s.Reason.StartsWith("already on standby"))))
                StandbyLog.Write(line);
            if (plan.Open.Count == 0 && plan.Close.Count == 0) return;

            StandbyLog.Write("keeper: putting back " + (plan.Open.Count > 0
                ? string.Join(", ", plan.Open.Select(t => t.Project))
                : "nothing") + $"; {plan.Close.Count} dead tab(s) to close");
            await StandbyAsync(plan);
        }
        catch (Exception ex)
        {
            // A process that went mid-read, a folder that went mid-stat. The next minute asks
            // again; the log is the only one told.
            StandbyLog.Write($"keeper: failed — {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            IsPlanningStandby = false;
        }
    }

    /// <summary>
    /// Reopen the Remote Control terminals the last sign-in left unfinished (see
    /// <see cref="OpenTerminals"/>). Once, on a <c>--standby</c> start, and before the keeper's
    /// first look, which replaces the snapshot this reads.
    /// </summary>
    public async Task ReopenTerminalsAsync()
    {
        try
        {
            var plan = await Task.Run(() =>
            {
                var last = OpenTerminals.Read();
                var signedIn = SignIn.TimeUtc();
                if (last is null || last.SignedInUtc == signedIn) return ReopenPlan.Nothing;

                // Its own copy: reloading the window's here would swallow the change the live
                // tick redraws the cards from.
                var stores = new SharedStores();
                var made = OpenTerminals.Plan(
                    last,
                    signedIn,
                    _scanner.Scan(new ScanOptions { All = true, Top = int.MaxValue }),
                    stores,
                    id => SessionReviver.Holders(id).Count > 0);
                OpenTerminals.Reopen(made, stores.Names);
                return made;
            });

            foreach (var skip in plan.Skipped)
                StandbyLog.Write($"sign-in: did not reopen {skip.Name} — {skip.Reason}");
            if (plan.Open.Count == 0) return;

            var titles = string.Join(", ", plan.Open.Select(s => s.Title ?? s.SessionId));
            StandbyLog.Write($"sign-in: reopened {titles}");
            StatusLine = $"Reopened {plan.Open.Count} terminal(s) that were open before the restart: {titles}.";
        }
        catch (Exception ex)
        {
            StandbyLog.Write($"sign-in: could not reopen terminals — {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// The terminals a close was tried on and that would not go, by pid. Each is said once and
    /// left alone after that, where it would otherwise be tried and logged every minute.
    /// </summary>
    private readonly HashSet<int> _dismissedLeft = [];

    /// <summary>
    /// Close the terminals whose conversation was archived from the phone (see
    /// <see cref="DismissedTerminals"/>), one at a time and each looked at again just before it
    /// goes. Runs under the keeper's own gate, so never alongside a restart or a sweep.
    /// </summary>
    private async Task CloseDismissedTerminalsAsync()
    {
        var found = await Task.Run(() => DismissedTerminals.Look(LiveSessions.All(), DateTime.Now));
        var closed = false;

        foreach (var first in found.Where(f => f.Verdict.CanSweep && !_dismissedLeft.Contains(f.Live.Pid)))
        {
            if (await Task.Run(() => DismissedTerminals.Again(first, DateTime.Now)) is not { Verdict.CanSweep: true } still)
                continue;

            var result = await SessionCloser.CloseAsync(still.Live);
            if (result.Ok) closed = true;
            else _dismissedLeft.Add(still.Live.Pid);

            StandbyLog.Write(result.Ok
                ? $"keeper: closed \"{still.Name}\" (pid {still.Live.Pid}) — {still.Verdict.Reason}; {result.Message}"
                : $"keeper: did not close \"{still.Name}\" (pid {still.Live.Pid}), {still.Verdict.Reason} — {result.Message}");
        }

        if (closed) await RefreshLiveAsync();
    }

    /// <summary>The phone's rows on the server, for archiving a sweep's empty ones.</summary>
    private readonly CodeRows _codeRows = new();

    /// <summary>Which retirement holds the log has already been told — kept apart from the keeper's own.</summary>
    private readonly KeeperNotes _retireNotes = new();

    /// <summary>
    /// The keeper's slower look: take down the standby hosts whose project has gone quiet or
    /// been set aside, when nothing would be lost (see <see cref="HostRetirePolicy"/>), one at
    /// a time and each judged again just before it goes. Runs under the keeper's own gate, so
    /// never alongside the button or a restart.
    /// </summary>
    private async Task RetireQuietHostsAsync()
    {
        var now = DateTime.Now;
        var verdicts = await Task.Run(() => JudgeHostsForRetirement(now));

        foreach (var line in _retireNotes.Lines(verdicts
                     .Where(v => v.Unwanted && !v.Retire)
                     .Select(v => new StandbySkip { Folder = v.Host.Folder, Project = v.Host.Project, Reason = v.Reason })))
            StandbyLog.Write(line);

        foreach (var verdict in Keeper.HoldRetire(verdicts))
        {
            var host = verdict.Host;
            var result = await HostRetirer.RetireAsync(host, () => StillRetirable(host));
            StandbyLog.Write(result.Ok
                ? $"keeper: retired {host.Project} (pid {host.Pid}) — {verdict.Reason}; {result.Message}"
                : $"keeper: did not retire {host.Project} (pid {host.Pid}) — {result.Message}");
        }
    }

    /// <summary>Every live host, judged for retirement over a full scan.</summary>
    private IReadOnlyList<HostRetireVerdict> JudgeHostsForRetirement(DateTime now)
    {
        var scanned = _scanner.Scan(new ScanOptions { All = true, Top = int.MaxValue });
        var lastActive = HostRetirePolicy.LastActiveByFolder(scanned);
        var tails = new Dictionary<string, SessionStatus?>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in scanned) tails[info.SessionId] = info.Status;

        var standings = new ProjectStandingStore();
        var live = LiveSessions.All();
        var tree = ProcessTree.Snapshot();

        return RemoteControlHosts.Running()
            .Select(host => HostRetirePolicy.Judge(
                host,
                HostRetirePolicy.LastActiveIn(lastActive, host.Folder),
                standings.Of(host.Folder),
                HostRestartPolicy.LookAt(host, live, tree, id => tails.GetValueOrDefault(id), now),
                now))
            .ToList();
    }

    /// <summary>
    /// The same host, still up, still serving nothing — asked right before the gesture, since
    /// the phone may have started a conversation on it since the look.
    /// </summary>
    private static bool StillRetirable(RemoteControlHost host)
    {
        if (RemoteControlHosts.Running().FirstOrDefault(h =>
                h.Pid == host.Pid && RemoteControlHosts.SameFolder(h.Folder, host.Folder)) is not { } current)
            return false;

        var look = HostRestartPolicy.LookAt(current, LiveSessions.All(), ProcessTree.Snapshot(), _ => null, DateTime.Now);
        return look.Serving.Count == 0 && look.Verdict.Safety == SweepSafety.Safe;
    }

    /// <summary>"2 busy, 4 run under the desktop app" — the reasons, counted.</summary>
    private static string Tally(IEnumerable<SessionRow> rows) =>
        string.Join(", ", rows
            .GroupBy(r => r.Verdict.Reason)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()} {g.Key}"));

    /// <summary>
    /// Reconcile the incoming scan into <see cref="Rows"/> in place, keyed by SessionId,
    /// so unchanged rows keep their identity (and the grid keeps selection + scroll).
    /// </summary>
    private void Merge(IReadOnlyList<SessionInfo> incoming)
    {
        var incomingIds = new HashSet<string>(incoming.Select(i => i.SessionId));
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!incomingIds.Contains(Rows[i].Info.SessionId)) Rows.RemoveAt(i);

        var bySid = Rows.ToDictionary(r => r.Info.SessionId);
        for (int idx = 0; idx < incoming.Count; idx++)
        {
            var info = incoming[idx];
            if (bySid.TryGetValue(info.SessionId, out var existing))
            {
                existing.Info = info;                       // in-place update; bindings refresh
                int cur = Rows.IndexOf(existing);
                if (cur != idx) Rows.Move(cur, idx);
            }
            else
            {
                var row = new SessionRow(info)
                {
                    Disposition = _dispositions.Get(info.SessionId),
                };
                Rows.Insert(idx, row);
                bySid[info.SessionId] = row;
            }
        }
    }

    private int _lastScanCount;

    /// <summary>
    /// The bottom line, which says different things for the two lists because the two lists
    /// are for different things. Rebuilt on a mode switch as well as on a scan, so the hints
    /// never describe the list you are not looking at.
    /// </summary>
    private void UpdateStatusLine()
    {
        var clock = DateTime.Now.ToString("HH:mm:ss");

        if (ShowProjects)
        {
            var wanting = Projects.Count(p => p.WantsSomething);
            StatusLine = $"{wanting} of {Projects.Count} project(s) want something  ·  {clock}"
                + "  —  double-click to open its sessions · P: back to sessions · R: refresh";
        }
        else
        {
            StatusLine = $"{_lastScanCount} session(s)  ·  {clock}"
                + "  —  double-click to resume · A: hide/show completed · D: done · X: abandon"
                + " · Ctrl+Z/Ctrl+Y: undo/redo marks"
                + " · R: refresh · Ctrl+R: restart · F: fork · P: projects";
        }

        if (_dispositions.LoadWarning is { Length: > 0 } warning)
            StatusLine = $"Dispositions: {warning}.  ·  {StatusLine}";

        // First, because it is the one thing here that says the tooling itself is broken.
        if (_doctor is { Ok: false } verdict && DateTimeOffset.Now - verdict.At < DoctorFresh)
        {
            var failures = verdict.Failures.ToList();
            StatusLine = $"Doctor ({verdict.At.ToLocalTime():ddd HH:mm}): {failures.Count} problem(s) — "
                + $"{failures[0].Message}  ·  {StatusLine}";
        }
    }

    /// <summary>
    /// Roll the current rows up into project rows, in place. Same merge discipline as
    /// <see cref="Merge"/>: an existing row takes the new roll rather than being replaced,
    /// so the selection and scroll survive a live tick.
    /// </summary>
    private void MergeProjects()
    {
        // The dots the live pass just set, read back per session. A harness under the SDK or
        // answering a phone publishes no busy or idle, so it comes back Live rather than
        // Working and the fold treats being there as enough on its own.
        var live = Rows
            .Where(r => r.Live is not null)
            .ToDictionary(
                r => r.Info.SessionId,
                r => string.Equals(r.Live!.Status, "busy", StringComparison.OrdinalIgnoreCase)
                    ? Liveness.Working
                    : Liveness.Live,
                StringComparer.OrdinalIgnoreCase);

        Liveness Of(string id) => live.TryGetValue(id, out var l) ? l : Liveness.Gone;

        var rolls = ProjectFold.Roll(
            Rows.Select(r => r.Info),
            _dispositions.Get,
            _declarations.Get,
            Of).ToList();

        var byFolder = Projects.ToDictionary(p => p.Folder, StringComparer.OrdinalIgnoreCase);
        for (int idx = 0; idx < rolls.Count; idx++)
        {
            var roll = rolls[idx];
            if (byFolder.TryGetValue(roll.Folder, out var existing))
            {
                existing.Roll = roll;
                int cur = Projects.IndexOf(existing);
                if (cur != idx) Projects.Move(cur, idx);
            }
            else
            {
                var row = new ProjectRow(roll);
                Projects.Insert(idx, row);
                byFolder[roll.Folder] = row;
            }
        }

        // A folder whose last session was filtered out of the scan has no roll any more.
        while (Projects.Count > rolls.Count) Projects.RemoveAt(Projects.Count - 1);

        ProjectsView.Refresh();
    }

    /// <summary>Toggle the hide-completed filter (bound to the A hotkey).</summary>
    public void ToggleHideCompleted() => HideCompleted = !HideCompleted;

    /// <summary>Swap the window between session cards and project rows (the P hotkey).</summary>
    public void ToggleProjects() => ShowProjects = !ShowProjects;

    /// <summary>
    /// Record the operator's verdict on the given rows: Done (D) or Abandoned (X).
    /// Pressing the same key again clears the mark, so one key both sets and undoes it,
    /// and a mixed selection sets — one keypress covers everything selected.
    /// </summary>
    public void Mark(IReadOnlyList<SessionRow> rows, Disposition disposition)
    {
        if (rows.Count == 0)
        {
            StatusLine = "No rows selected.";
            return;
        }

        var target = rows.Any(r => r.Disposition != disposition) ? disposition : Disposition.None;

        var before = rows.ToDictionary(
            r => r.Info.SessionId, r => r.Disposition, StringComparer.OrdinalIgnoreCase);
        var after = before.Keys.ToDictionary(
            id => id, _ => target, StringComparer.OrdinalIgnoreCase);

        // What the change is called, kept free of the filter hints: the same sentence has to
        // read right behind "Undone:", where "untick Hide completed" would be advice about a
        // card the undo has just put back on screen.
        var label = target switch
        {
            Disposition.Done => $"Marked {rows.Count} session(s) done.",
            Disposition.Abandoned => $"Abandoned {rows.Count} session(s).",
            _ => $"Restored {rows.Count} session(s).",
        };

        // No guard for "nothing moved" here: target is derived from the rows, so a keystroke
        // that would change nothing has already become the one that clears the mark instead.
        _history.Push(new MarkEdit(before, after, label));
        Apply(after, label + WhereTheyWent(target));
    }

    /// <summary>
    /// Where a mark just sent the rows, when the filters are about to hide them. Said at the
    /// moment they vanish and not at any other, which is the only moment it answers anything.
    /// </summary>
    private string WhereTheyWent(Disposition target) => target switch
    {
        Disposition.Done when HideCompleted => "  Untick \"Hide completed\" to see them.",
        Disposition.Abandoned when !ShowAbandoned => "  Tick \"Show abandoned\" to see them.",
        _ => "",
    };

    /// <summary>
    /// The one path every mark change takes, whether it came from a keystroke, a Ctrl+Z or a
    /// Ctrl+Y: one reload-merge-replace for the whole map, then push what the store now holds
    /// onto whatever rows exist. Onto rows by id rather than onto the rows the caller was
    /// holding, because a live scan between the mark and the undo can have replaced them.
    /// </summary>
    private void Apply(IReadOnlyDictionary<string, Disposition> wanted, string statusLine)
    {
        _dispositions.SetMany(wanted);
        SyncDispositions();

        // The fold counts marks too, and Ctrl+Z is reachable from the project list, where a
        // stale roll would be the only thing on screen not answering the keystroke.
        KeepingSelection(MergeProjects);

        RefreshView();
        UpdateWindowTitle();
        StatusLine = statusLine;
    }

    /// <summary>
    /// Ctrl+Z: put the marks back the way they were before the last D or X.
    ///
    /// It needs no selection and works in either list — the edit remembers its own sessions,
    /// which is the point: the rows it touched may well have been filtered out of sight by the
    /// very mark you are undoing.
    /// </summary>
    public void Undo()
    {
        if (_history.Undo() is not { } edit)
        {
            StatusLine = "Nothing to undo.";
            return;
        }

        Apply(edit.Before, $"Undone: {edit.Label}  ·  Ctrl+Y to redo.");
    }

    /// <summary>Ctrl+Y: do the last undone mark again.</summary>
    public void Redo()
    {
        if (_history.Redo() is not { } edit)
        {
            StatusLine = "Nothing to redo.";
            return;
        }

        // Redo hides the same rows the mark did, so it owes the same sentence about it.
        var target = edit.After.Values.FirstOrDefault();
        Apply(edit.After, $"Redone: {edit.Label}{WhereTheyWent(target)}");
    }

    private void UpdateWindowTitle()
    {
        int n = Rows.Count(r =>
            !r.Settled && !r.Abandoned && !SetAside(r.Info.RealCwd) && !r.Info.Unattended);
        UnfinishedCount = n;
        WindowTitle = $"Sky {n} session{(n == 1 ? "" : "s")}";
    }

    private void RebuildFilterOptions()
    {
        var statuses = Rows.Select(r => r.Status).Distinct().OrderBy(s => s).ToList();
        StatusOptions.Clear();
        StatusOptions.Add(AllStatusesLabel);
        foreach (var s in statuses) StatusOptions.Add(s);
        if (!StatusOptions.Contains(StatusFilter)) StatusFilter = AllStatusesLabel;

        var projects = Rows.Select(r => r.Project).Distinct().OrderBy(p => p).ToList();
        ProjectOptions.Clear();
        ProjectOptions.Add(AllProjectsLabel);
        foreach (var p in projects) ProjectOptions.Add(p);
        if (!ProjectOptions.Contains(ProjectFilter)) ProjectFilter = AllProjectsLabel;
    }
}
