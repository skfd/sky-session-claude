using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// Locks which rows the keeper archives after a sweep. It acts on the server, where the phone
/// reads, with nobody watching, so the cases that matter most are the ones it must leave
/// alone: a row somebody has typed into, a pointer the host that went down left behind, and
/// a folder whose host never came up.
/// </summary>
public class QuietRowsTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 10, 52, 0, DateTimeKind.Utc);
    private const string Folder = @"C:\Users\kk\Code\sky-session-claude";

    private static QuietRows.Pending Asked(TimeSpan? ago = null) => new(Folder, Now - (ago ?? TimeSpan.FromMinutes(1)));
    private static QuietRows.Pointer Pointer(string dir = Folder) => new("session_01TestTestTestTestTestTest", 4242, dir);

    [Theory]
    [InlineData("sky-session-claude-reflective-hennessy", "sky-session-claude", true)]
    [InlineData("mscrmtools-usersettingsutility-e2e-glittery-dusk", "MsCrmTools.UserSettingsUtility-e2e", true)]
    [InlineData("Retiring stale standby hosts — sky-session-claude", "sky-session-claude", false)]
    [InlineData("sky-session-claude-reflective", "sky-session-claude", false)]
    [InlineData("cowork-humble-lovelace", "sky-session-claude", false)]
    [InlineData(null, "sky-session-claude", false)]
    public void Only_the_generated_title_reads_as_untouched(string? title, string project, bool untouched) =>
        Assert.Equal(untouched, QuietRows.Untouched(title, project));

    [Fact]
    public void The_row_id_is_the_pointer_session_with_the_server_prefix() =>
        Assert.Equal("cse_01TestTestTestTestTestTest", QuietRows.RowId("session_01TestTestTestTestTestTest"));

    [Fact]
    public void A_folder_waited_on_too_long_is_given_up() =>
        Assert.Equal(QuietRows.Call.Done, QuietRows.BeforeRow(Asked(TimeSpan.FromMinutes(21)), null, null, Now));

    [Fact]
    public void No_pointer_yet_means_wait() =>
        Assert.Equal(QuietRows.Call.Wait, QuietRows.BeforeRow(Asked(), null, null, Now));

    [Fact]
    public void A_pointer_for_another_folder_means_wait() =>
        Assert.Equal(QuietRows.Call.Wait, QuietRows.BeforeRow(Asked(), Pointer(@"C:\Users\kk\Code\cowork"), Now, Now));

    [Fact]
    public void A_pointer_whose_pid_is_no_host_means_wait() =>
        Assert.Equal(QuietRows.Call.Wait, QuietRows.BeforeRow(Asked(), Pointer(), null, Now));

    [Fact]
    public void A_pointer_from_a_host_older_than_the_sweep_is_not_this_start() =>
        Assert.Equal(QuietRows.Call.Wait, QuietRows.BeforeRow(Asked(), Pointer(), Now - TimeSpan.FromHours(5), Now));

    [Fact]
    public void A_host_typed_in_just_before_the_sweep_was_recorded_still_counts() =>
        Assert.Null(QuietRows.BeforeRow(Asked(), Pointer(), Now - TimeSpan.FromMinutes(1) - TimeSpan.FromSeconds(10), Now));

    [Fact]
    public void The_folder_path_is_compared_as_a_folder() =>
        Assert.Null(QuietRows.BeforeRow(Asked(), Pointer(Folder.ToUpperInvariant() + "\\"), Now, Now));

    [Fact]
    public void An_untouched_row_is_archived() =>
        Assert.Equal(QuietRows.Call.Archive,
            QuietRows.OnRow(Asked(), new("active", "idle", "sky-session-claude-reflective-hennessy")));

    [Fact]
    public void A_row_with_a_turn_running_stays() =>
        Assert.Equal(QuietRows.Call.Leave,
            QuietRows.OnRow(Asked(), new("active", "running", "sky-session-claude-reflective-hennessy")));

    [Fact]
    public void A_row_somebody_has_written_in_stays() =>
        Assert.Equal(QuietRows.Call.Leave,
            QuietRows.OnRow(Asked(), new("active", "idle", "Empty phone rows after host relaunch — sky-session-claude")));

    [Fact]
    public void A_row_with_events_after_it_was_made_stays()
    {
        Assert.Equal(QuietRows.Call.Leave,
            QuietRows.OnRow(Asked(), new("active", "idle", "sky-session-claude-reflective-hennessy", TimeSpan.FromMinutes(5))));
        Assert.Equal(QuietRows.Call.Archive,
            QuietRows.OnRow(Asked(), new("active", "idle", "sky-session-claude-reflective-hennessy", TimeSpan.Zero)));
    }

    [Fact]
    public void A_row_archived_already_or_gone_needs_nothing()
    {
        Assert.Equal(QuietRows.Call.Done, QuietRows.OnRow(Asked(), new("archived", "idle", "sky-session-claude-reflective-hennessy")));
        Assert.Equal(QuietRows.Call.Done, QuietRows.OnRow(Asked(), null));
    }

    [Fact]
    public void Asking_again_for_a_folder_replaces_its_entry()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quiet-rows-{Guid.NewGuid():N}.json");
        try
        {
            QuietRows.Expect([Folder, @"C:\Users\kk\Code\cowork"], Now - TimeSpan.FromMinutes(5), path);
            QuietRows.Expect([Folder.ToUpperInvariant()], Now, path);

            var pending = QuietRows.Read(path);
            Assert.Equal(2, pending.Count);
            Assert.Equal(Now, pending.Single(p => RemoteControlHosts.SameFolder(p.Folder, Folder)).SinceUtc);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_host_asked_for_by_name_takes_its_folder_off_the_queue()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quiet-rows-{Guid.NewGuid():N}.json");
        try
        {
            QuietRows.Expect([Folder, @"C:\Users\kk\Code\cowork"], Now, path);
            QuietRows.Forget([Folder + "\\"], path);

            Assert.Equal(@"C:\Users\kk\Code\cowork", Assert.Single(QuietRows.Read(path)).Folder);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_folder_given_up_on_leaves_the_queue_without_asking_the_server()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quiet-rows-{Guid.NewGuid():N}.json");
        var rows = new Rows();
        try
        {
            QuietRows.Expect([Folder], Now - TimeSpan.FromHours(1), path);
            var said = await QuietRows.Settle(rows, Now, path, Path.GetTempPath());

            Assert.Empty(said);
            Assert.Empty(QuietRows.Read(path));
            Assert.Equal(0, rows.Asked);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A server that is never reached: every lookup "could not ask".</summary>
    private sealed class Rows : ICodeRows
    {
        public int Asked { get; private set; }
        public Task<RowLookup?> GetAsync(string rowId) { Asked++; return Task.FromResult<RowLookup?>(null); }
        public Task<bool> ArchiveAsync(string rowId) { Asked++; return Task.FromResult(false); }
    }

    [Fact]
    public void The_pointer_is_read_from_the_folders_project_directory()
    {
        var projects = Path.Combine(Path.GetTempPath(), $"projects-{Guid.NewGuid():N}");
        var dir = Path.Combine(projects, "C--Users-kk-Code-sky-session-claude");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "bridge-pointer.json"),
                """{"sessionId":"session_01TestTestTestTestTestTest","environmentId":"env_01TestTestTestTestTestTe","source":"standalone","pid":4242,"dir":"C:\\Users\\kk\\Code\\sky-session-claude"}""");

            var pointer = QuietRows.PointerFor(Folder, projects);
            Assert.Equal(new QuietRows.Pointer("session_01TestTestTestTestTestTest", 4242, Folder), pointer);
            Assert.Null(QuietRows.PointerFor(@"C:\Users\kk\Code\cowork", projects));
        }
        finally
        {
            Directory.Delete(projects, true);
        }
    }
}
