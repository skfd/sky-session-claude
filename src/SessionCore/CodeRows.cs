using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SessionCore;

/// <summary>
/// The rows on the phone's Code list, read and archived the way the Claude CLI does: the
/// <c>/v1/code/sessions</c> API, with the CLI's own claude.ai login from
/// <c>~/.claude/.credentials.json</c>. Archiving is the call the CLI makes when a session ends.
/// It hides the row and can be undone on claude.ai. Nothing else on the API is used.
///
/// The token is read fresh for each call and never refreshed here. When it has expired, the
/// CLI renews it on its next turn, and until then every call answers "could not ask".
/// </summary>
public sealed class CodeRows : ICodeRows
{
    private const string Base = "https://api.anthropic.com/v1/code/sessions/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public async Task<RowLookup?> GetAsync(string rowId)
    {
        try
        {
            using var request = Request(HttpMethod.Get, rowId);
            if (request is null) return null;
            using var response = await Http.SendAsync(request);

            // An id the server never issued is a 400, not a 404.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return new RowLookup(null);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var row = doc.RootElement.TryGetProperty("response_shape", out var shape) ? shape : doc.RootElement;
            return new RowLookup(new QuietRows.Row(
                Text(row, "status") ?? "",
                Text(row, "worker_status"),
                Text(row, "title"),
                When(row, "last_event_at") - When(row, "created_at")));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return null;
        }
    }

    public async Task<bool> ArchiveAsync(string rowId)
    {
        try
        {
            using var request = Request(HttpMethod.Post, rowId + "/archive");
            if (request is null) return false;
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var response = await Http.SendAsync(request);

            // 409: archived already.
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return false;
        }
    }

    private static HttpRequestMessage? Request(HttpMethod method, string path)
    {
        if (Token() is not { } token) return null;
        var request = new HttpRequestMessage(method, Base + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Add("anthropic-client-platform", "cli");
        return request;
    }

    /// <summary>The CLI's claude.ai access token, or null when there is none or it has expired.</summary>
    private static string? Token()
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth)) return null;
            if (oauth.TryGetProperty("expiresAt", out var exp) && exp.TryGetInt64(out var ms)
                && DateTimeOffset.FromUnixTimeMilliseconds(ms) < DateTimeOffset.UtcNow)
                return null;
            return Text(oauth, "accessToken");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static DateTimeOffset? When(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Text(e, name), out var at) ? at : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
