using System.Diagnostics;
using M3UStudio.Core.IO;
using M3UStudio.Core.Models;
using Microsoft.Win32;

namespace M3UStudio.Core.Services;

public static class MediaPlayerService
{
    public static string? DetectVlcPath()
    {
        string[] candidates =
        {
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            @"C:\Program Files (x86)\VideoLAN\VLC\vlc.exe"
        };

        foreach (string path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
            if (key?.GetValue(null) is string regPath && File.Exists(regPath))
            {
                return regPath;
            }
        }
        catch
        {
            // Ignore registry errors
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "vlc.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    public static (bool Success, string Message) PlayChannels(IReadOnlyList<ChannelItem> channels, string? configuredPlayerPath)
    {
        if (channels.Count == 0)
        {
            return (false, "Oynatılacak kanal seçilmedi.");
        }

        string? playerPath = !string.IsNullOrWhiteSpace(configuredPlayerPath) && File.Exists(configuredPlayerPath)
            ? configuredPlayerPath
            : DetectVlcPath();

        if (string.IsNullOrEmpty(playerPath))
        {
            return (false, "VLC Media Player bulunamadı. Ayarlar'dan oynatıcı yolunu seçebilirsiniz.");
        }

        try
        {
            if (channels.Count == 1)
            {
                var ch = channels[0];
                string url = ch.Url.Trim();
                if (string.IsNullOrEmpty(url))
                {
                    return (false, "Kanal linki boş.");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = playerPath,
                    UseShellExecute = false
                };
                psi.ArgumentList.Add(url);
                if (Path.GetFileName(playerPath).Contains("vlc", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(ch.Name))
                {
                    psi.ArgumentList.Add($"--meta-title={ch.Name}");
                }
                Process.Start(psi);
                return (true, $"Oynatılıyor: {ch.Name}");
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "M3UStudio");
            Directory.CreateDirectory(tempDir);
            string tempPlaylist = Path.Combine(tempDir, "preview.m3u8");
            string content = PlaylistWriter.SerializeM3u("#EXTM3U", channels);
            TurkishEncodingHelper.AtomicWriteAllText(tempPlaylist, content, writeUtf8Bom: true, createBackup: false);

            var multiPsi = new ProcessStartInfo
            {
                FileName = playerPath,
                UseShellExecute = false
            };
            multiPsi.ArgumentList.Add(tempPlaylist);
            Process.Start(multiPsi);
            return (true, $"{channels.Count} kanal oynatıcıda açıldı.");
        }
        catch (Exception ex)
        {
            return (false, $"Oynatıcı başlatılamadı: {ex.Message}");
        }
    }
}
