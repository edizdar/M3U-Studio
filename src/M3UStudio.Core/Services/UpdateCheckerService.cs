using System.Net.Http;
using System.Text.Json;

namespace M3UStudio.Core.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    bool IsError,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage = null);

public static class UpdateCheckerService
{
    public const string CurrentVersionText = "1.1.4";
    private const string ReleasesApiUrl = "https://api.github.com/repos/edizdar/M3U-Studio/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/edizdar/M3U-Studio/releases/latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    static UpdateCheckerService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"M3UStudioPro/{CurrentVersionText}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string? currentVersion = null,
        CancellationToken ct = default)
    {
        string current = NormalizeVersionText(currentVersion ?? CurrentVersionText);
        try
        {
            using var response = await Http.GetAsync(ReleasesApiUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, true, current, current, ReleasesPageUrl, $"HTTP {(int)response.StatusCode}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            string tagName = doc.RootElement.TryGetProperty("tag_name", out var tagEl)
                ? tagEl.GetString() ?? current
                : current;
            string htmlUrl = doc.RootElement.TryGetProperty("html_url", out var urlEl)
                ? urlEl.GetString() ?? ReleasesPageUrl
                : ReleasesPageUrl;

            string latest = NormalizeVersionText(tagName);
            bool isNewer = CompareVersions(latest, current) > 0;

            return new UpdateCheckResult(isNewer, false, current, latest, htmlUrl);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, true, current, current, ReleasesPageUrl, ex.Message);
        }
    }

    public static string NormalizeVersionText(string raw)
    {
        string cleaned = raw.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }
        return cleaned;
    }

    public static int CompareVersions(string left, string right)
    {
        var l = ParseVersionSafe(left);
        var r = ParseVersionSafe(right);
        return l.CompareTo(r);
    }

    private static Version ParseVersionSafe(string text)
    {
        string normalized = NormalizeVersionText(text);
        int dashIdx = normalized.IndexOf('-');
        if (dashIdx >= 0) normalized = normalized[..dashIdx];
        if (Version.TryParse(normalized, out var v))
        {
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
        return new Version(0, 0, 0);
    }
}
