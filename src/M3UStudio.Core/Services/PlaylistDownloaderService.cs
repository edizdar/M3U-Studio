using M3UStudio.Core.IO;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public static class PlaylistDownloaderService
{
    public static string BuildXtreamUrl(string serverUrl, string username, string password, string outputFormat = "ts")
    {
        string baseUrl = serverUrl.Trim().TrimEnd('/');
        if (!baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = "http://" + baseUrl;
        }

        string u = Uri.EscapeDataString(username.Trim());
        string p = Uri.EscapeDataString(password.Trim());
        string fmt = string.IsNullOrWhiteSpace(outputFormat) ? "ts" : outputFormat.Trim();
        return $"{baseUrl}/get.php?username={u}&password={p}&type=m3u_plus&output={fmt}";
    }

    public static async Task<PlaylistDocument> DownloadAsync(
        string url,
        string userAgent = "VLC/3.0.20 LibVLC/3.0.20",
        bool ignoreSslErrors = true,
        CancellationToken ct = default)
    {
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };
        if (ignoreSslErrors)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            client.DefaultRequestHeaders.UserAgent.TryParseAdd(userAgent);
        }

        byte[] bytes = await client.GetByteArrayAsync(url.Trim(), ct).ConfigureAwait(false);
        var (content, encoding) = TurkishEncodingHelper.DecodeSmart(bytes);
        var format = PlaylistParser.DetectFormat(url, content);
        return PlaylistParser.ParseContent(content, format, encoding);
    }
}
