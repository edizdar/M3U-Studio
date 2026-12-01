using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using M3UStudio.Core.IO;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.Services;

public sealed class Enigma2Profile
{
    public string Host { get; set; } = "192.168.1.100";
    public int FtpPort { get; set; } = 21;
    public int WebPort { get; set; } = 80;
    public string Username { get; set; } = "root";
    public string Password { get; set; } = "dreambox";
    public bool PassiveMode { get; set; } = true;
    public bool DefaultRestartGui { get; set; }
    public bool DefaultReloadBouquets { get; set; } = true;
}

public sealed record RemoteBouquetInfo(string FileName, string DisplayName, bool IsManagedByEditor);

public sealed class Enigma2FtpService
{
    private const string RemoteDir = "/etc/enigma2";
    private const string ManagedMarkerPrefix = "userbouquet.m3ustudio_";
    private const string LegacyMarkerSubstring = "c_m3ueditor";

    public async Task<(bool Success, string Message)> TestConnectionAsync(Enigma2Profile profile, CancellationToken ct = default)
    {
        try
        {
            using var ftp = await FtpSession.ConnectAsync(profile, ct).ConfigureAwait(false);
            await ftp.ChangeDirectoryAsync(RemoteDir, ct).ConfigureAwait(false);
            return (true, $"Bağlantı başarılı: {profile.Host}:{profile.FtpPort} ({RemoteDir})");
        }
        catch (Exception ex)
        {
            return (false, $"Bağlantı hatası: {ex.Message}");
        }
    }

    public async Task<List<RemoteBouquetInfo>> ListBouquetsAsync(Enigma2Profile profile, CancellationToken ct = default)
    {
        using var ftp = await FtpSession.ConnectAsync(profile, ct).ConfigureAwait(false);
        await ftp.ChangeDirectoryAsync(RemoteDir, ct).ConfigureAwait(false);

        var files = await ftp.ListNamesAsync(ct).ConfigureAwait(false);
        var bouquets = new List<RemoteBouquetInfo>();

        string bouquetsTvContent = string.Empty;
        if (files.Contains("bouquets.tv", StringComparer.OrdinalIgnoreCase))
        {
            bouquetsTvContent = await ftp.DownloadStringAsync("bouquets.tv", ct).ConfigureAwait(false);
        }

        foreach (string f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(f);
            if (!fileName.StartsWith("userbouquet.", StringComparison.OrdinalIgnoreCase) ||
                !fileName.EndsWith(".tv", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool isManaged = fileName.StartsWith(ManagedMarkerPrefix, StringComparison.OrdinalIgnoreCase) ||
                             fileName.Contains(LegacyMarkerSubstring, StringComparison.OrdinalIgnoreCase);

            string displayName = fileName;
            // Try extracting #NAME from file only for managed bouquets or small number of bouquets to stay fast
            if (isManaged || files.Count < 60)
            {
                try
                {
                    string content = await ftp.DownloadStringAsync(fileName, ct).ConfigureAwait(false);
                    using var sr = new StringReader(content);
                    string? first = sr.ReadLine();
                    if (first != null && first.StartsWith("#NAME ", StringComparison.OrdinalIgnoreCase))
                    {
                        displayName = first.Substring(6).Trim();
                    }
                }
                catch
                {
                    // Fallback to filename
                }
            }

            bouquets.Add(new RemoteBouquetInfo(fileName, displayName, isManaged));
        }

        return bouquets;
    }

    public async Task SyncBouquetsAsync(
        Enigma2Profile profile,
        IReadOnlyList<string> bouquetsToDelete,
        IReadOnlyList<(string GroupName, List<ChannelItem> Channels)> groupsToUpload,
        bool updateBouquetsTv,
        bool reloadBouquets,
        bool restartGui,
        IProgress<string>? log,
        CancellationToken ct = default)
    {
        using var ftp = await FtpSession.ConnectAsync(profile, ct).ConfigureAwait(false);
        await ftp.ChangeDirectoryAsync(RemoteDir, ct).ConfigureAwait(false);
        log?.Report($"FTP bağlantısı kuruldu ({profile.Host}:{profile.FtpPort}).");

        string bouquetsTv = string.Empty;
        try
        {
            bouquetsTv = await ftp.DownloadStringAsync("bouquets.tv", ct).ConfigureAwait(false);
        }
        catch
        {
            bouquetsTv = "#NAME User - bouquets (TV)\n";
        }

        var lines = bouquetsTv.Replace("\r\n", "\n").Split('\n').ToList();

        foreach (string delFile in bouquetsToDelete)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await ftp.DeleteFileAsync(delFile, ct).ConfigureAwait(false);
                lines.RemoveAll(l => l.Contains($"\"{delFile}\"", StringComparison.OrdinalIgnoreCase));
                log?.Report($"Silindi: {delFile}");
            }
            catch (Exception ex)
            {
                log?.Report($"Silinemedi ({delFile}): {ex.Message}");
            }
        }

        var usedFilenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (groupName, channels) in groupsToUpload)
        {
            ct.ThrowIfCancellationRequested();
            if (channels.Count == 0) continue;

            string slug = BuildSlug(groupName);
            string fileName = $"{ManagedMarkerPrefix}{slug}.tv";
            int suffix = 2;
            while (!usedFilenames.Add(fileName))
            {
                fileName = $"{ManagedMarkerPrefix}{slug}_{suffix++}.tv";
            }

            string payload = PlaylistWriter.SerializeEnigma2(channels, groupName);
            await ftp.UploadStringAsync(fileName, payload, ct).ConfigureAwait(false);
            log?.Report($"Yüklendi: {fileName} ({channels.Count} kanal)");

            if (updateBouquetsTv && !lines.Any(l => l.Contains($"\"{fileName}\"", StringComparison.OrdinalIgnoreCase)))
            {
                lines.Add($"#SERVICE 1:7:1:0:0:0:0:0:0:0:FROM BOUQUET \"{fileName}\" ORDER BY bouquet");
            }
        }

        if (updateBouquetsTv)
        {
            string updatedBouquets = string.Join("\n", lines.Where(l => !string.IsNullOrWhiteSpace(l))) + "\n";
            await ftp.UploadStringAsync("bouquets.tv", updatedBouquets, ct).ConfigureAwait(false);
            log?.Report("bouquets.tv güncellendi.");
        }

        if (reloadBouquets)
        {
            await SendOpenWebifCommandAsync(profile, "/web/servicelistreload?mode=2", log, ct).ConfigureAwait(false);
        }

        if (restartGui)
        {
            await SendOpenWebifCommandAsync(profile, "/web/powerstate?newstate=3", log, ct).ConfigureAwait(false);
        }
    }

    private static async Task SendOpenWebifCommandAsync(
        Enigma2Profile profile,
        string path,
        IProgress<string>? log,
        CancellationToken ct)
    {
        try
        {
            using var handler = new HttpClientHandler();
            if (!string.IsNullOrEmpty(profile.Username))
            {
                handler.Credentials = new NetworkCredential(profile.Username, profile.Password);
            }
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            string url = $"http://{profile.Host}:{profile.WebPort}{path}";
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            log?.Report($"OpenWebif ({path}) -> HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            log?.Report($"OpenWebif uyarısı ({path}): {ex.Message}");
        }
    }

    private static string BuildSlug(string name)
    {
        string normalized = name.ToLowerInvariant()
            .Replace('ğ', 'g').Replace('ü', 'u').Replace('ş', 's')
            .Replace('ı', 'i').Replace('ö', 'o').Replace('ç', 'c');
        string clean = Regex.Replace(normalized, @"[^a-z0-9]+", "_").Trim('_');
        return string.IsNullOrEmpty(clean) ? "iptv" : clean;
    }

    private sealed class FtpSession : IDisposable
    {
        private readonly TcpClient _control;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly bool _passive;

        private FtpSession(TcpClient control, StreamReader reader, StreamWriter writer, bool passive)
        {
            _control = control;
            _reader = reader;
            _writer = writer;
            _passive = passive;
        }

        public static async Task<FtpSession> ConnectAsync(Enigma2Profile profile, CancellationToken ct)
        {
            var tcp = new TcpClient();
            await tcp.ConnectAsync(profile.Host, profile.FtpPort, ct).ConfigureAwait(false);
            var stream = tcp.GetStream();
            var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };

            var session = new FtpSession(tcp, reader, writer, profile.PassiveMode);
            await session.ExpectAsync(ct, 220).ConfigureAwait(false);
            await session.CommandAsync($"USER {profile.Username}", ct, 230, 331).ConfigureAwait(false);
            await session.CommandAsync($"PASS {profile.Password}", ct, 230, 202).ConfigureAwait(false);
            try { await session.CommandAsync("OPTS UTF8 ON", ct, 200, 202, 500, 502).ConfigureAwait(false); } catch { /* optional */ }
            await session.CommandAsync("TYPE I", ct, 200).ConfigureAwait(false);
            return session;
        }

        public Task ChangeDirectoryAsync(string path, CancellationToken ct)
            => CommandAsync($"CWD {path}", ct, 250);

        public Task DeleteFileAsync(string fileName, CancellationToken ct)
            => CommandAsync($"DELE {fileName}", ct, 250);

        public async Task<List<string>> ListNamesAsync(CancellationToken ct)
        {
            using var data = await OpenDataStreamAsync("NLST", ct).ConfigureAwait(false);
            using var dr = new StreamReader(data, Encoding.UTF8);
            string body = await dr.ReadToEndAsync(ct).ConfigureAwait(false);
            await ExpectAsync(ct, 226, 250).ConfigureAwait(false);

            return body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .ToList();
        }

        public async Task<string> DownloadStringAsync(string fileName, CancellationToken ct)
        {
            using var data = await OpenDataStreamAsync($"RETR {fileName}", ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            await data.CopyToAsync(ms, ct).ConfigureAwait(false);
            await ExpectAsync(ct, 226, 250).ConfigureAwait(false);
            return TurkishEncodingHelper.DecodeSmart(ms.ToArray()).Content;
        }

        public async Task UploadStringAsync(string fileName, string content, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            using (var data = await OpenDataStreamAsync($"STOR {fileName}", ct).ConfigureAwait(false))
            {
                await data.WriteAsync(bytes, ct).ConfigureAwait(false);
                await data.FlushAsync(ct).ConfigureAwait(false);
            }
            await ExpectAsync(ct, 226, 250).ConfigureAwait(false);
        }

        private async Task<Stream> OpenDataStreamAsync(string transferCmd, CancellationToken ct)
        {
            if (!_passive)
            {
                // Active mode fallback using ephemeral local listener
                var localEp = (IPEndPoint)_control.Client.LocalEndPoint!;
                var listener = new TcpListener(localEp.Address, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                byte[] addrBytes = localEp.Address.GetAddressBytes();
                string portCmd = string.Format(CultureInfo.InvariantCulture, "PORT {0},{1},{2},{3},{4},{5}",
                    addrBytes[0], addrBytes[1], addrBytes[2], addrBytes[3], port >> 8, port & 0xFF);
                await CommandAsync(portCmd, ct, 200).ConfigureAwait(false);
                await CommandAsync(transferCmd, ct, 125, 150).ConfigureAwait(false);
                var accepted = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                listener.Stop();
                return new OwnedNetworkStream(accepted);
            }

            var (code, msg) = await CommandAsync("PASV", ct, 227).ConfigureAwait(false);
            var m = Regex.Match(msg, @"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)");
            if (!m.Success)
            {
                throw new IOException($"PASV yanıtı ayrıştırılamadı: {code} {msg}");
            }

            string ip = $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}.{m.Groups[4].Value}";
            int dataPort = (int.Parse(m.Groups[5].Value) << 8) + int.Parse(m.Groups[6].Value);

            var dataTcp = new TcpClient();
            await dataTcp.ConnectAsync(ip, dataPort, ct).ConfigureAwait(false);
            await CommandAsync(transferCmd, ct, 125, 150).ConfigureAwait(false);
            return new OwnedNetworkStream(dataTcp);
        }

        private async Task<(int Code, string Message)> CommandAsync(string cmd, CancellationToken ct, params int[] expectedCodes)
        {
            await _writer.WriteLineAsync(cmd.AsMemory(), ct).ConfigureAwait(false);
            return await ExpectAsync(ct, expectedCodes).ConfigureAwait(false);
        }

        private async Task<(int Code, string Message)> ExpectAsync(CancellationToken ct, params int[] expectedCodes)
        {
            string? line = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line == null) throw new IOException("FTP sunucusu bağlantıyı kapattı.");

            if (line.Length < 3 || !int.TryParse(line.AsSpan(0, 3), out int code))
            {
                throw new IOException($"Beklenmeyen FTP yanıtı: {line}");
            }

            var fullMsg = new StringBuilder(line);
            if (line.Length >= 4 && line[3] == '-')
            {
                string prefix = $"{code:000} ";
                while (true)
                {
                    string? next = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (next == null) break;
                    fullMsg.AppendLine().Append(next);
                    if (next.StartsWith(prefix, StringComparison.Ordinal)) break;
                }
            }

            if (expectedCodes.Length > 0 && Array.IndexOf(expectedCodes, code) < 0)
            {
                throw new IOException($"FTP hatası ({code}): {fullMsg}");
            }

            return (code, fullMsg.ToString());
        }

        public void Dispose()
        {
            try { _writer.WriteLine("QUIT"); } catch { /* ignore */ }
            _writer.Dispose();
            _reader.Dispose();
            _control.Dispose();
        }

        private sealed class OwnedNetworkStream : Stream
        {
            private readonly TcpClient _client;
            private readonly NetworkStream _inner;
            public OwnedNetworkStream(TcpClient client) { _client = client; _inner = client.GetStream(); }
            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override void Flush() => _inner.Flush();
            public override Task FlushAsync(CancellationToken ct) => _inner.FlushAsync(ct);
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => _inner.ReadAsync(buffer, ct);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => _inner.WriteAsync(buffer, ct);
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                    _client.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
