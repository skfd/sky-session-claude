using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// Locks what sign-in reopens after a restart. It opens terminals with nobody asked, so what
/// matters most is what it must not do: reopen anything when Sky was merely republished, bring
/// back a session that is over, or forget the desktop because the shutdown got to the
/// terminals first.
/// </summary>
public class OpenTerminalsTests : IDisposable
{
    private static readonly DateTime Before = new(2026, 12, 11, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime After = new(2026, 12, 15, 23, 31, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"open-terminals-{Guid.NewGuid():N}");
    private readonly SharedStores _stores;

    public OpenTerminalsTests()
    {
        Directory.CreateDirectory(_dir);
        _stores = new SharedStores(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static LiveSession Live(string id, string entrypoint = "cli", string? bridge = "session_x") => new()
    {
        Pid = 1, SessionId = id, Kind = "interactive", Entrypoint = entrypoint, BridgeSessionId = bridge, Name = id,
    };

    private SessionInfo Info(
        string id = "a", SessionStatus status = SessionStatus.CutOff, bool operatorSpoke = true,
        bool cleared = false, string? folder = null) => new()
    {
        SessionId = id,
        Name = id,
        Cwd = folder ?? _dir,
        Command = $"cd \"{folder ?? _dir}\"; claude --resume {id}",
        Status = status,
        LastPromptUuid = "u1",
        HasOperator = operatorSpoke,
        ClearedAway = cleared,
    };

    private void Declare(Declared state, string atTurn = "u1") =>
        _stores.Declarations.Set("a", new Declaration { State = state, AtTurn = atTurn, At = DateTimeOffset.Now });

    private ReopenPlan Plan(SessionInfo info, DateTime? signedIn = null, bool held = false) =>
        OpenTerminals.Plan(
            new TerminalSnapshot(Before, [new OpenTerminal(info.SessionId, info.Name)]),
            signedIn ?? After, [info], _stores, _ => held);

    // --- the snapshot ------------------------------------------------------

    [Fact]
    public void OnlyTerminalsWithRemoteControlAreWrittenDown()
    {
        var next = OpenTerminals.Next(null,
            [Live("a"), Live("no-remote", bridge: null), Live("hosted", "sdk-cli"), Live("app", "claude-desktop")], Before);

        Assert.Equal("a", Assert.Single(next.Open).SessionId);
    }

    [Fact]
    public void OneEmptyLookDuringAShutdownLosesNothing()
    {
        var up = OpenTerminals.Next(null, [Live("a")], Before);
        var dying = OpenTerminals.Next(up, [], Before);

        Assert.Equal("a", Assert.Single(dying.Open).SessionId);
    }

    [Fact]
    public void ATerminalClosedForTwoLooksIsForgotten()
    {
        var up = OpenTerminals.Next(null, [Live("a")], Before);
        var gone = OpenTerminals.Next(OpenTerminals.Next(up, [], Before), [], Before);

        Assert.Empty(gone.Open);
    }

    [Fact]
    public void ATerminalSeenAgainIsNoLongerMissing()
    {
        var up = OpenTerminals.Next(null, [Live("a")], Before);
        var back = OpenTerminals.Next(OpenTerminals.Next(up, [], Before), [Live("a")], Before);

        Assert.False(Assert.Single(back.Open).Missing);
    }

    [Fact]
    public void ANewSignInStartsItsOwnList()
    {
        var old = OpenTerminals.Next(null, [Live("a")], Before);

        Assert.Equal("b", Assert.Single(OpenTerminals.Next(old, [Live("b")], After).Open).SessionId);
    }

    [Fact]
    public void TheSnapshotComesBackFromDiskAsItWasWritten()
    {
        var path = Path.Combine(_dir, "snapshot.json");
        var signedIn = Before.AddTicks(1234567);
        OpenTerminals.Observe([Live("a")], signedIn, path);

        var read = OpenTerminals.Read(path)!;
        Assert.Equal(signedIn, read.SignedInUtc);
        Assert.Equal(new OpenTerminal("a", "a"), Assert.Single(read.Open));
    }

    [Fact]
    public void ABrokenFileReadsAsNoSnapshot()
    {
        var path = Path.Combine(_dir, "snapshot.json");
        File.WriteAllText(path, "{ half");

        Assert.Null(OpenTerminals.Read(path));
    }

    [Fact]
    public void AFileThatCannotBeWrittenDoesNotStopTheKeeper()
    {
        // A folder sits where the file should go.
        var path = Path.Combine(_dir, "snapshot.json");
        Directory.CreateDirectory(path);

        Assert.Null(Record.Exception(() => OpenTerminals.Observe([Live("a")], Before, path)));
    }

    [Fact]
    public void NothingIsWrittenWhenTheSignInIsUnknown()
    {
        var path = Path.Combine(_dir, "snapshot.json");
        OpenTerminals.Observe([Live("a")], null, path);

        Assert.False(File.Exists(path));
    }

    // --- sign-in -----------------------------------------------------------

    [Fact]
    public void AnUnfinishedSessionComesBackAfterARestart() =>
        Assert.Equal("a", Assert.Single(Plan(Info()).Open).SessionId);

    [Fact]
    public void ARepublishInTheSameSignInReopensNothing() =>
        Assert.Empty(Plan(Info(), signedIn: Before).Open);

    [Fact]
    public void AnUnknownSignInReopensNothing() =>
        Assert.Empty(OpenTerminals.Plan(
            new TerminalSnapshot(Before, [new OpenTerminal("a", "a")]), null, [Info()], _stores, _ => false).Open);

    [Fact]
    public void ASessionAlreadyOpenIsNotOpenedTwice() =>
        Assert.Equal("it is open already", Assert.Single(Plan(Info(), held: true).Skipped).Reason);

    [Fact]
    public void ASessionNeverTypedIntoIsLeftClosed() =>
        Assert.Single(OpenTerminals.Plan(
            new TerminalSnapshot(Before, [new OpenTerminal("a", "a")]), After, [], _stores, _ => false).Skipped);

    [Fact]
    public void AFolderThatIsGoneIsLeftClosed() =>
        Assert.Equal("its folder is gone",
            Assert.Single(Plan(Info(folder: Path.Combine(_dir, "deleted"))).Skipped).Reason);

    [Theory]
    [InlineData(Disposition.Done)]
    [InlineData(Disposition.Abandoned)]
    public void AMarkedSessionIsLeftClosed(Disposition mark)
    {
        _stores.Dispositions.Set("a", mark);
        Assert.Empty(Plan(Info()).Open);
    }

    [Fact]
    public void ASessionInAParkedProjectIsLeftClosed()
    {
        _stores.Standings.Set(_dir, new ProjectStanding { Standing = Standing.Parked });
        Assert.Empty(Plan(Info()).Open);
    }

    [Theory]
    [InlineData(Declared.Exhausted)]
    [InlineData(Declared.NeedsRead)]
    public void ASessionThatSaidItWasOverIsLeftClosed(Declared state)
    {
        Declare(state);
        Assert.Empty(Plan(Info()).Open);
    }

    [Fact]
    public void ACompleteSessionIsLeftClosed() =>
        Assert.Empty(Plan(Info(status: SessionStatus.Complete)).Open);

    // "iPhone dark mode", 2026-12-15: a clean report, waiting on the owner's screenshots.
    [Theory]
    [InlineData(Declared.Blocked)]
    [InlineData(Declared.Runnable)]
    public void ACompleteSessionThatSaidWorkRemainsComesBack(Declared state)
    {
        Declare(state);
        Assert.Single(Plan(Info(status: SessionStatus.Complete)).Open);
    }

    [Fact]
    public void AClaimFromBeforeTheLastPromptDecidesNothing()
    {
        Declare(Declared.Blocked, atTurn: "older");
        Assert.Empty(Plan(Info(status: SessionStatus.Complete)).Open);

        Declare(Declared.Exhausted, atTurn: "older");
        Assert.Single(Plan(Info()).Open);
    }

    [Fact]
    public void AClearedOrUnattendedSessionIsLeftClosed()
    {
        Assert.Empty(Plan(Info(cleared: true)).Open);
        Assert.Empty(Plan(Info(operatorSpoke: false)).Open);
    }

    [Fact]
    public void WindowsSaysWhenThisSignInBeganAndSaysTheSameTwice()
    {
        // Null where there is no interactive sign-in, a build agent say; never a guess.
        var first = SignIn.TimeUtc();
        Assert.Equal(first, SignIn.TimeUtc());
        if (first is { } at) Assert.InRange(at, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), DateTime.UtcNow);
    }
}
