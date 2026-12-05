using System.Runtime.CompilerServices;
using SessionCore;

namespace SessionCore.Tests;

/// <summary>
/// Points Sky's settings at a file that does not exist before any test runs, so every test
/// sees the defaults whatever the machine's own <c>%APPDATA%\sky-session-claude\settings.json</c>
/// says. Someone who builds from source with <c>"chrome": false</c> still gets a green suite.
/// </summary>
internal static class TestSettings
{
    [ModuleInitializer]
    internal static void UseDefaults() =>
        SkySettings.DefaultPathOverride = Path.Combine(
            Path.GetTempPath(), $"sky-no-settings-{Guid.NewGuid():N}", "settings.json");
}
