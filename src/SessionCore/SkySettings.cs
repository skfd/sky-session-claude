using System.Text.Json;

namespace SessionCore;

/// <summary>
/// The plain switches in <c>%APPDATA%\sky-session-claude\settings.json</c>, the hand-edited
/// file <see cref="LinkRoots"/> also reads. That one is an allowlist, so a broken file must
/// allow nothing; these are preferences, so a broken or missing file means the default and
/// nothing worse.
///
/// Read on every call rather than once: the file is a few bytes, launches are rare, and a
/// change takes effect without restarting the app that keeps standby up.
/// </summary>
public static class SkySettings
{
    /// <summary>
    /// Whether the sessions and hosts Sky launches carry <c>--chrome</c>. On unless the file
    /// says <c>"chrome": false</c>: someone without the Claude in Chrome extension has no use
    /// for the flag, and everyone else wants it on every launch (see <see cref="ClaudeLaunch"/>).
    /// </summary>
    public static bool Chrome(string? path = null) => ChromeOverride ?? ReadBool(path, "chrome") ?? true;

    /// <summary>For tests: a value that wins over the file, on this thread only.</summary>
    [ThreadStatic] internal static bool? ChromeOverride;

    /// <summary>
    /// For tests: the file read when no path is given, set once for the whole test run so
    /// that a developer's own settings never change what the launch-line tests expect.
    /// </summary>
    internal static string? DefaultPathOverride;

    internal static bool? ReadBool(string? path, string key)
    {
        path ??= DefaultPathOverride ?? LinkRoots.DefaultPath();
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path), Options);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)) continue;
                return property.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return null;
    }

    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
