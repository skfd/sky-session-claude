using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// Locks which terminals the keeper closes because their conversation was archived from the
/// phone. It quits a process with nobody watching, so the cases that matter most are the ones
/// it must leave alone: a link that merely dropped, a session somebody typed into afterwards,
/// one that reconnected, and one whose process is not at rest.
/// </summary>
public class DismissedTerminalsTests
{
    // Fifteen hours after the record below, whatever zone the tests run in.
    private static readonly DateTime Now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc).ToLocalTime();
    private const string SessionId = "7c0da819-2dc8-4128-afe7-9c25d88951d2";

    // The records as CLI 2.1.354 wrote them on 2026-12-30, cut down to the fields that are read.
    private const string Dismissed =
        """{"parentUuid":"8d29","isSidechain":false,"type":"system","subtype":"informational","content":"Remote Control disconnected — this session was ended or archived from another device or app (code 4090)","isMeta":false,"timestamp":"2026-12-30T20:50:10.733Z","level":"warning"}""";
    private const string Connected =
        """{"type":"system","subtype":"bridge_status","content":"/remote-control is active · Continue here, on your phone, or at https://claude.ai/code/session_01Test","timestamp":"2026-12-27T18:27:40.156Z"}""";
    private const string Bookkeeping =
        """{"type":"bridge-session","sessionId":"7c0da819","bridgeSessionId":"cse_01Test","lastSequenceNum":238}""";
    private const string Summary =
        """{"type":"system","subtype":"away_summary","content":"I applied all five fixes.","timestamp":"2026-12-30T20:55:00.000Z"}""";
    private const string Prompt =
        """{"type":"user","message":{"role":"user","content":"one more thing"},"timestamp":"2026-12-30T20:58:00.000Z"}""";
    private const string Reply =
        """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"Done."}]}}""";

    private static LiveSession Live(
        string? status = "idle", string entrypoint = "cli", string? bridge = null, TimeSpan? idleFor = null,
        int pid = 4242, string cwd = @"C:\Users\kk\Code\morning-briefs") => new()
        {
            Pid = pid,
            SessionId = SessionId,
            Cwd = cwd,
            Status = status,
            StatusUpdatedAt = Now - (idleFor ?? TimeSpan.FromMinutes(10)),
            BridgeSessionId = bridge,
            Kind = "interactive",
            Entrypoint = entrypoint,
            Name = "Night advice of Dec 28",
        };

    private static readonly DismissedTerminals.Dismissal At = new(new DateTime(2026, 12, 30, 20, 50, 10, DateTimeKind.Utc));

    private static DismissedTerminals.Dismissal Ago(TimeSpan ago) => new(Now.ToUniversalTime() - ago);

    private const string Undated =
        """{"type":"system","content":"Remote Control disconnected — this session was ended or archived from another device or app (code 4090)"}""";

    // --- the transcript ----------------------------------------------------

    [Fact]
    public void The_cli_record_is_a_dismissal_and_carries_its_time()
    {
        var standing = DismissedTerminals.Standing([Connected, Prompt, Reply, Dismissed]);
        Assert.Equal(new DateTime(2026, 12, 30, 20, 50, 10, 733, DateTimeKind.Utc), standing!.AtUtc);
    }

    [Fact]
    public void Bookkeeping_written_afterwards_leaves_it_standing() =>
        Assert.NotNull(DismissedTerminals.Standing([Dismissed, Bookkeeping, Summary, """{"type":"cost-state"}"""]));

    [Fact]
    public void A_transcript_that_never_had_one_has_none() =>
        Assert.Null(DismissedTerminals.Standing([Connected, Prompt, Reply, Bookkeeping]));

    [Fact]
    public void A_prompt_typed_afterwards_clears_it() =>
        Assert.Null(DismissedTerminals.Standing([Dismissed, Bookkeeping, Prompt]));

    [Fact]
    public void A_reply_afterwards_clears_it() =>
        Assert.Null(DismissedTerminals.Standing([Dismissed, Reply]));

    [Fact]
    public void Remote_control_coming_back_clears_it() =>
        Assert.Null(DismissedTerminals.Standing([Dismissed, Bookkeeping, Connected]));

    [Fact]
    public void A_second_dismissal_after_a_reconnect_stands() =>
        Assert.NotNull(DismissedTerminals.Standing([Dismissed, Connected, Prompt, Reply, Dismissed]));

    [Theory]
    // A link the network dropped is not a decision.
    [InlineData("""{"type":"system","subtype":"informational","content":"Remote Control disconnected — connection lost (code 1006)"}""")]
    // The words quoted back by somebody are not the CLI saying it.
    [InlineData("""{"type":"user","message":{"role":"user","content":"why does it say Remote Control disconnected (code 4090)?"}}""")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"Remote Control disconnected — this session was ended or archived from another device or app (code 4090)"}]}}""")]
    [InlineData("""{"type":"system","subtype":"informational","content":"Note: (code 4090) was seen"}""")]
    public void Anything_else_is_not_a_dismissal(string line) =>
        Assert.Null(DismissedTerminals.Standing([Connected, line]));

    [Fact]
    public void A_line_cut_in_half_is_passed_over() =>
        Assert.NotNull(DismissedTerminals.Standing(["""ted (code 4090)","isMeta":false}""", Dismissed, """{"type":"cost-st"""]));

    [Fact]
    public void A_record_with_no_time_still_counts()
    {
        var standing = DismissedTerminals.Standing([Undated]);
        Assert.NotNull(standing);
        Assert.Null(standing.AtUtc);
    }

    // --- the judgement -----------------------------------------------------

    [Fact]
    public void A_dismissed_idle_terminal_is_closed_and_says_when()
    {
        var verdict = DismissedTerminals.Judge(Live(), At, Now);
        Assert.Equal(SweepSafety.Safe, verdict!.Value.Safety);
        Assert.StartsWith("archived from the phone at ", verdict.Value.Reason);
    }

    /// <summary>
    /// A session resumed after it was archived gets the record again seconds after its first
    /// reply, with somebody sitting in front of it.
    /// </summary>
    [Fact]
    public void A_dismissal_only_minutes_old_holds_the_close()
    {
        var verdict = DismissedTerminals.Judge(Live(), Ago(TimeSpan.FromMinutes(29)), Now);
        Assert.Equal(SweepSafety.Ask, verdict!.Value.Safety);
        Assert.Contains("may have just been resumed", verdict.Value.Reason);
    }

    [Fact]
    public void A_dismissal_that_has_stood_for_the_grace_is_closed() =>
        Assert.True(DismissedTerminals.Judge(Live(), Ago(TimeSpan.FromMinutes(31)), Now)!.Value.CanSweep);

    [Fact]
    public void A_dismissal_nothing_dates_is_held() =>
        Assert.Equal(SweepSafety.Ask, DismissedTerminals.Judge(Live(), new(null), Now)!.Value.Safety);

    [Fact]
    public void No_dismissal_is_no_verdict() =>
        Assert.Null(DismissedTerminals.Judge(Live(), null, Now));

    [Fact]
    public void A_session_still_linked_to_the_phone_was_not_dismissed() =>
        Assert.Null(DismissedTerminals.Judge(Live(bridge: "session_01Test"), At, Now));

    [Theory]
    [InlineData("claude-desktop")]
    [InlineData("sdk-cli")]
    public void A_session_with_no_terminal_is_not_ours_to_close(string entrypoint) =>
        Assert.Null(DismissedTerminals.Judge(Live(entrypoint: entrypoint), At, Now));

    [Fact]
    public void A_turn_in_flight_holds_the_close() =>
        Assert.Equal(SweepSafety.Unsafe, DismissedTerminals.Judge(Live(status: "busy"), At, Now)!.Value.Safety);

    [Fact]
    public void A_pending_approval_holds_the_close() =>
        Assert.Equal(SweepSafety.Ask, DismissedTerminals.Judge(Live(status: "waiting"), At, Now)!.Value.Safety);

    [Fact]
    public void An_idle_too_fresh_to_trust_holds_the_close() =>
        Assert.Equal(SweepSafety.Ask,
            DismissedTerminals.Judge(Live(idleFor: TimeSpan.FromSeconds(5)), At, Now)!.Value.Safety);

    // --- the files ---------------------------------------------------------

    [Fact]
    public void Look_reads_each_candidates_transcript_from_its_project_folder()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(projects, "C--Users-kk-Code-morning-briefs")).FullName;
            File.WriteAllLines(Path.Combine(folder, SessionId + ".jsonl"), [Connected, Prompt, Reply, Dismissed, Bookkeeping]);

            var found = Assert.Single(DismissedTerminals.Look([Live(), Live(bridge: "session_01Test", pid: 7)], Now, projects));
            Assert.Equal(4242, found.Live.Pid);
            Assert.True(found.Verdict.CanSweep);
            Assert.Equal("Night advice of Dec 28", found.Name);
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
        }
    }

    [Fact]
    public void A_session_that_moved_folders_is_still_found()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(projects, "C--Users-kk-Code-morning-briefs")).FullName;
            File.WriteAllLines(Path.Combine(folder, SessionId + ".jsonl"), [Dismissed]);

            Assert.Single(DismissedTerminals.Look([Live(cwd: @"C:\Users\kk\Code\elsewhere")], Now, projects));
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
        }
    }

    [Fact]
    public void A_record_with_no_time_is_dated_by_the_files_last_write()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(projects, "C--Users-kk-Code-morning-briefs")).FullName;
            var file = Path.Combine(folder, SessionId + ".jsonl");
            File.WriteAllLines(file, [Undated, Bookkeeping]);

            File.SetLastWriteTimeUtc(file, Now.ToUniversalTime() - TimeSpan.FromHours(2));
            Assert.True(Assert.Single(DismissedTerminals.Look([Live()], Now, projects)).Verdict.CanSweep);

            File.SetLastWriteTimeUtc(file, Now.ToUniversalTime() - TimeSpan.FromMinutes(2));
            Assert.Equal(SweepSafety.Ask, Assert.Single(DismissedTerminals.Look([Live()], Now, projects)).Verdict.Safety);
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
        }
    }

    [Fact]
    public void A_terminal_nobody_typed_into_has_no_transcript_and_is_left()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        try
        {
            Assert.Empty(DismissedTerminals.Look([Live()], Now, projects));
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
        }
    }

    [Fact]
    public void Only_the_end_of_a_long_transcript_is_read()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(projects, "C--Users-kk-Code-morning-briefs")).FullName;
            var file = Path.Combine(folder, SessionId + ".jsonl");
            var filler = """{"type":"cost-state","pad":"__"}""".Replace("__", new string('x', 1000));

            // The dismissal sits within the tail, behind more than the tail's worth of history.
            File.WriteAllLines(file, Enumerable.Repeat(Prompt, 6000).Append(Dismissed).Append(Bookkeeping));
            Assert.True(new FileInfo(file).Length > DismissedTerminals.TailBytes);
            Assert.NotNull(DismissedTerminals.ReadTail(file));

            // Pushed out of the tail by what was written since, it is not found, which is the safe answer.
            File.WriteAllLines(file, new[] { Dismissed }.Concat(Enumerable.Repeat(filler, 400)));
            Assert.Null(DismissedTerminals.ReadTail(file));
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
        }
    }

    [Fact]
    public void Looking_again_drops_a_terminal_that_was_prompted_meanwhile()
    {
        var projects = Directory.CreateTempSubdirectory("dismissed-").FullName;
        var registry = Directory.CreateTempSubdirectory("registry-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(projects, "C--Users-kk-Code-morning-briefs")).FullName;
            var file = Path.Combine(folder, SessionId + ".jsonl");
            File.WriteAllLines(file, [Dismissed]);
            var entry = Path.Combine(registry, "4242.json");
            File.WriteAllText(entry,
                $$"""{"pid":4242,"sessionId":"{{SessionId}}","cwd":"C:\\Users\\kk\\Code\\morning-briefs","kind":"interactive","entrypoint":"cli","status":"idle","statusUpdatedAt":1,"bridgeSessionId":null}""");

            var found = Assert.Single(DismissedTerminals.Look([Live()], Now, projects));
            Assert.NotNull(DismissedTerminals.Again(found, Now, projects, registry));

            File.AppendAllLines(file, [Prompt]);
            Assert.Null(DismissedTerminals.Again(found, Now, projects, registry));

            File.WriteAllLines(file, [Dismissed]);
            File.Delete(entry);
            Assert.Null(DismissedTerminals.Again(found, Now, projects, registry));
        }
        finally
        {
            Directory.Delete(projects, recursive: true);
            Directory.Delete(registry, recursive: true);
        }
    }
}
