using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// Locks which standby hosts the keeper takes down. It does so with nobody watching and does
/// not put them back, so the cases that matter most are the ones it must leave alone: a host
/// somebody just pointed at, one they started by hand, one serving anything at all, and one
/// whose project's age the scan cannot see.
/// </summary>
public class HostRetirePolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 22, 0, 0, DateTimeKind.Local);

    private const string StandbyLine =
        @"""C:\Users\kk\.local\bin\claude.exe"" rc --remote-control-session-name-prefix demo --spawn=same-dir --chrome";

    private static RemoteControlHost Host(string commandLine = StandbyLine, TimeSpan? upFor = null) => new()
    {
        Pid = 4242,
        Folder = @"C:\Users\kk\Code\demo\",
        ProcessName = "claude.exe",
        CommandLine = commandLine,
        Started = Now - (upFor ?? TimeSpan.FromDays(7)),
    };

    private static HostRestartPolicy.Look Idle() => new(new(SweepSafety.Safe, "serving nothing"), []);

    private static HostRetireVerdict Judge(
        RemoteControlHost? host = null,
        TimeSpan? quietFor = null,
        Standing standing = Standing.Active,
        HostRestartPolicy.Look? look = null,
        bool noSessions = false) =>
        HostRetirePolicy.Judge(
            host ?? Host(),
            noSessions ? null : Now - (quietFor ?? TimeSpan.FromDays(14)),
            standing,
            look ?? Idle(),
            Now);

    [Fact]
    public void AQuietProjectsIdleHost_IsRetired()
    {
        var verdict = Judge();
        Assert.True(verdict.Retire);
        Assert.Equal("last turn 14 days ago", verdict.Reason);
    }

    /// <summary>
    /// Inside the window the sweep would open it again, and a few days past it is still kept:
    /// a project at the edge of the week does not lose its host the moment it crosses.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    public void AProjectWorkedInLately_KeepsItsHost(int days)
    {
        var verdict = Judge(quietFor: TimeSpan.FromDays(days));
        Assert.False(verdict.Retire);
        Assert.False(verdict.Unwanted);
    }

    [Fact]
    public void TheThresholdIsNeverInsideTheWindowStandbyOpensWith() =>
        Assert.True(HostRetirePolicy.QuietFor > Standby.DefaultWindow);

    [Theory]
    [InlineData(Standing.Parked)]
    [InlineData(Standing.Done)]
    [InlineData(Standing.Automated)]
    public void ASetAsideProject_IsRetiredWhateverItsAge(Standing standing)
    {
        var verdict = Judge(quietFor: TimeSpan.FromHours(3), standing: standing);
        Assert.True(verdict.Retire);
        Assert.Contains("set aside on purpose", verdict.Reason);
    }

    /// <summary>A bare <c>claude rc</c> without standby's prefix is somebody's, not ours to end.</summary>
    [Fact]
    public void AHostStartedByHand_IsNeverRetired()
    {
        var verdict = Judge(host: Host(@"""C:\Users\kk\.local\bin\claude.exe"" rc"));
        Assert.False(verdict.Retire);
        Assert.False(verdict.Unwanted);
    }

    /// <summary>
    /// <c>standby --in</c> and the rc skill start hosts with standby's flags in whatever folder
    /// they are pointed at, old or parked. Pointing beats the rule, for a day.
    /// </summary>
    [Fact]
    public void AHostUpLessThanADay_IsHeldEvenInAParkedProject()
    {
        var verdict = Judge(host: Host(upFor: TimeSpan.FromHours(2)), standing: Standing.Parked);
        Assert.False(verdict.Retire);
        Assert.True(verdict.Unwanted);
        Assert.Contains("up less than a day", verdict.Reason);
    }

    [Fact]
    public void AHostWhoseAgeIsUnknown_IsHeld()
    {
        var verdict = Judge(host: Host() with { Started = null });
        Assert.False(verdict.Retire);
        Assert.True(verdict.Unwanted);
    }

    /// <summary>No session in the folder is not the same as quiet for ever.</summary>
    [Fact]
    public void AFolderWithNoSessionsScanned_IsKept()
    {
        var verdict = Judge(noSessions: true);
        Assert.False(verdict.Retire);
        Assert.False(verdict.Unwanted);
    }

    /// <summary>
    /// Stricter than a restart: an idle, settled conversation is Safe to restart through,
    /// because the host comes back. Retirement does not bring it back.
    /// </summary>
    [Fact]
    public void AHostServingAnIdleConversation_IsHeld()
    {
        var served = new HostRestartPolicy.Served(new LiveSession
        {
            Pid = 5150,
            SessionId = "1a4f7c62-0000-4000-8000-000000000001",
            Status = "idle",
            Entrypoint = "sdk-cli",
        }, SessionStatus.Complete);

        var verdict = Judge(look: new(new(SweepSafety.Safe, "serving one conversation, idle and settled"), [served]));

        Assert.False(verdict.Retire);
        Assert.Contains("serving a conversation", verdict.Reason);
    }

    [Fact]
    public void AHostThatHasJustSpawnedSomething_IsHeld()
    {
        var verdict = Judge(look: new(new(SweepSafety.Unsafe, "it has just spawned something"), []));
        Assert.False(verdict.Retire);
        Assert.Contains("just spawned", verdict.Reason);
    }

    [Fact]
    public void LastActiveIsFoldedPerFolderInAnySpelling()
    {
        var byFolder = HostRetirePolicy.LastActiveByFolder(
        [
            new SessionInfo { SessionId = "a", Cwd = @"C:\Users\kk\Code\demo", LastActive = Now.AddDays(-20) },
            new SessionInfo { SessionId = "b", Cwd = @"c:/users/kk/code/demo/", LastActive = Now.AddDays(-12) },
            new SessionInfo { SessionId = "c", Cwd = @"C:\Users\kk\Code\other", LastActive = Now },
        ]);

        Assert.Equal(Now.AddDays(-12), HostRetirePolicy.LastActiveIn(byFolder, @"C:\Users\kk\Code\demo\"));
        Assert.Null(HostRetirePolicy.LastActiveIn(byFolder, @"C:\Users\kk\Code\missing"));
    }
}
