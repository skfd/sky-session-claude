using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// <c>"chrome": false</c> in Sky's settings file takes <c>--chrome</c> off every launch and
/// host, for people without the Claude in Chrome extension. Anything else, including no file
/// and a broken one, leaves it on as it always was.
/// </summary>
public sealed class ChromeSettingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"sky-chrome-{Guid.NewGuid():N}");

    public ChromeSettingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// The override is per thread, so it is set and cleared inside the test body itself:
    /// left set, it would leak into whatever test the runner puts on this thread next.
    /// </summary>
    private static void With(bool chrome, Action body)
    {
        SkySettings.ChromeOverride = chrome;
        try { body(); }
        finally { SkySettings.ChromeOverride = null; }
    }

    private string Settings(string text)
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void NoFileMeansOn() =>
        Assert.True(SkySettings.Chrome(Path.Combine(_dir, "missing.json")));

    [Fact]
    public void FalseTurnsItOff() =>
        Assert.False(SkySettings.Chrome(Settings("""{ "linkRoots": ["~/Code"], "Chrome": false }""")));

    [Theory]
    [InlineData("""{ "chrome": true }""")]
    [InlineData("""{ "linkRoots": ["~/Code"] }""")]
    [InlineData("""{ "chrome": "no" }""")]
    [InlineData("not json at all")]
    [InlineData("[]")]
    public void AnythingElseLeavesItOn(string text) =>
        Assert.True(SkySettings.Chrome(Settings(text)));

    [Fact]
    public void CommentsAndTrailingCommasAreFine() =>
        Assert.False(SkySettings.Chrome(Settings("""
            {
              // no extension on this machine
              "chrome": false,
            }
            """)));

    [Fact]
    public void OffLeavesTheFlagOutOfEveryLaunch()
    {
        With(false, () =>
        {
            Assert.Equal("claude --remote-control", ClaudeLaunch.New());
            Assert.Equal("claude --resume abc --remote-control", ClaudeLaunch.Resume("abc"));
            Assert.Equal("claude rc --spawn=same-dir", ClaudeLaunch.Host());
        });
    }

    /// <summary>
    /// Off means standby stops adding it to the hosts it brings back, not that it strips it
    /// from one somebody started with it.
    /// </summary>
    [Fact]
    public void OffAddsNothingToARestartedHostAndRemovesNothing()
    {
        With(false, () =>
        {
            Assert.Equal(
                @"cd 'C:\Code\demo'; claude rc --remote-control-session-name-prefix demo --spawn=same-dir",
                LaunchLine.HostAgain(@"C:\Code\demo",
                    @"""C:\claude.exe"" rc --remote-control-session-name-prefix demo --spawn=same-dir"));
            Assert.Equal(
                @"cd 'C:\Code\demo'; claude rc --remote-control-session-name-prefix demo --spawn=same-dir --chrome",
                LaunchLine.HostAgain(@"C:\Code\demo",
                    @"""C:\claude.exe"" rc --remote-control-session-name-prefix demo --spawn=same-dir --chrome"));
        });
    }

    [Fact]
    public void OnIsWhatItAlwaysWas()
    {
        With(true, () =>
        {
            Assert.Equal("claude --chrome --remote-control", ClaudeLaunch.New());
            Assert.Equal("claude rc --spawn=same-dir --chrome", ClaudeLaunch.Host());
        });
    }
}
