using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Sockets;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public sealed record LinkCheckOptions(
    int Concurrency = 25,
    int TimeoutSeconds = 8,
    bool IgnoreSslErrors = true,
    string UserAgent = "VLC/3.0.20 LibVLC/3.0.20");

public sealed record LinkCheckProgress(
    int Completed,
    int Total,
    int Online,
    int Offline,
    int Errors,
    double ChannelsPerSecond);

public sealed record LinkCheckResult(
    ChannelItem Item,
    LinkCheckStatus Status,
    int? HttpStatusCode,
    int LatencyMs,
    string Detail);

public sealed class LinkCheckerService
{
    public async Task CheckAsync(
        IReadOnlyList<ChannelItem> targets,
        LinkCheckOptions options,
        Action<LinkCheckResult> onItemChecked,
        IProgress<LinkCheckProgress>? progress,
        PauseGate? pauseGate,
        CancellationToken cancellationToken)
    {
        if (targets.Count == 0) return;

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = Math.Max(4, options.Concurrency),
            ConnectTimeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 2, 60))
        };

        if (options.IgnoreSslErrors)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        using var httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 2, 60))
        };
        if (!string.IsNullOrWhiteSpace(options.UserAgent))
        {
            httpClient.DefaultRequestHeaders.UserAgent.TryParseAdd(options.UserAgent);
        }

        int total = targets.Count;
        int completed = 0;
        int online = 0;
        int offline = 0;
        int errors = 0;
        var totalSw = Stopwatch.StartNew();

        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(options.Concurrency, 1, 100),
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(targets, parallelOpts, async (item, ct) =>
        {
            if (pauseGate != null)
            {
                await pauseGate.WaitIfPausedAsync(ct).ConfigureAwait(false);
            }

            var result = await CheckSingleAsync(httpClient, item, options.TimeoutSeconds, ct).ConfigureAwait(false);
            onItemChecked(result);

            int done = Interlocked.Increment(ref completed);
            switch (result.Status)
            {
                case LinkCheckStatus.Online: Interlocked.Increment(ref online); break;
                case LinkCheckStatus.Offline: Interlocked.Increment(ref offline); break;
                default: Interlocked.Increment(ref errors); break;
            }

            if (progress != null && (done % 10 == 0 || done == total))
            {
                double elapsedSec = Math.Max(0.1, totalSw.Elapsed.TotalSeconds);
                progress.Report(new LinkCheckProgress(
                    done,
                    total,
                    Volatile.Read(ref online),
                    Volatile.Read(ref offline),
                    Volatile.Read(ref errors),
                    done / elapsedSec));
            }
        }).ConfigureAwait(false);
    }

    private static async Task<LinkCheckResult> CheckSingleAsync(
        HttpClient client,
        ChannelItem item,
        int timeoutSeconds,
        CancellationToken ct)
    {
        string url = item.Url?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new LinkCheckResult(item, LinkCheckStatus.Error, null, 0, "Geçersiz URL");
        }

        var sw = Stopwatch.StartNew();

        if (uri.Scheme is "http" or "https")
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                int code = (int)resp.StatusCode;
                sw.Stop();

                if (resp.IsSuccessStatusCode)
                {
                    string mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                    if (uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ||
                        mediaType.Contains("mpegurl", StringComparison.OrdinalIgnoreCase))
                    {
                        using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        byte[] buf = new byte[512];
                        int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
                        if (read == 0)
                        {
                            return new LinkCheckResult(item, LinkCheckStatus.Offline, code, (int)sw.ElapsedMilliseconds, $"HTTP {code} (Boş M3U8)");
                        }
                    }

                    return new LinkCheckResult(item, LinkCheckStatus.Online, code, (int)sw.ElapsedMilliseconds, $"HTTP {code}");
                }

                return new LinkCheckResult(item, LinkCheckStatus.Offline, code, (int)sw.ElapsedMilliseconds, $"HTTP {code} {resp.ReasonPhrase}");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                sw.Stop();
                return new LinkCheckResult(item, LinkCheckStatus.Timeout, null, (int)sw.ElapsedMilliseconds, "Zaman aşımı");
            }
            catch (HttpRequestException ex)
            {
                sw.Stop();
                string detail = ex.StatusCode.HasValue ? $"HTTP {(int)ex.StatusCode.Value}" : ex.Message;
                return new LinkCheckResult(item, LinkCheckStatus.Offline, (int?)ex.StatusCode, (int)sw.ElapsedMilliseconds, detail);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                return new LinkCheckResult(item, LinkCheckStatus.Error, null, (int)sw.ElapsedMilliseconds, ex.Message);
            }
        }

        // Non-HTTP stream protocols (rtsp, rtmp, mms, srt, udp) -> TCP handshake probe
        int port = uri.Port > 0 ? uri.Port : uri.Scheme.ToLowerInvariant() switch
        {
            "rtsp" => 554,
            "rtmp" => 1935,
            "mms" or "mmsh" => 1755,
            _ => 80
        };

        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 2, 60)));
            await tcp.ConnectAsync(uri.Host, port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();
            return new LinkCheckResult(item, LinkCheckStatus.Online, null, (int)sw.ElapsedMilliseconds, $"{uri.Scheme.ToUpperInvariant()} TCP OK");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            return new LinkCheckResult(item, LinkCheckStatus.Timeout, null, (int)sw.ElapsedMilliseconds, "TCP Zaman aşımı");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            return new LinkCheckResult(item, LinkCheckStatus.Offline, null, (int)sw.ElapsedMilliseconds, ex.Message);
        }
    }
}

public sealed class PauseGate
{
    private volatile TaskCompletionSource<bool>? _tcs;
    private readonly object _lock = new();

    public bool IsPaused => _tcs != null;

    public void Pause()
    {
        lock (_lock)
        {
            _tcs ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Resume()
    {
        TaskCompletionSource<bool>? toRelease;
        lock (_lock)
        {
            toRelease = _tcs;
            _tcs = null;
        }
        toRelease?.TrySetResult(true);
    }

    public Task WaitIfPausedAsync(CancellationToken ct)
    {
        var current = _tcs;
        return current == null ? Task.CompletedTask : current.Task.WaitAsync(ct);
    }
}
