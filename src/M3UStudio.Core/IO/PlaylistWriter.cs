using System.Text;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.IO;

public static class PlaylistWriter
{
    public static void WriteFile(
        PlaylistDocument document,
        string filePath,
        PlaylistFormat? targetFormat = null,
        bool onlyIncluded = false,
        bool writeUtf8Bom = false,
        bool createBackup = true)
    {
        PlaylistFormat format = targetFormat ?? InferFormatFromPath(filePath, document.Format);
        string text = Serialize(document, format, onlyIncluded);
        TurkishEncodingHelper.AtomicWriteAllText(filePath, text, writeUtf8Bom, createBackup);
    }

    public static PlaylistFormat InferFormatFromPath(string filePath, PlaylistFormat fallback)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".m3u" or ".m3u8" => PlaylistFormat.M3u,
            ".tv" => PlaylistFormat.Enigma2,
            ".txt" => PlaylistFormat.Text,
            _ => fallback
        };
    }

    public static string Serialize(PlaylistDocument document, PlaylistFormat format, bool onlyIncluded = false, string? enigmaBouquetName = null)
    {
        IEnumerable<ChannelItem> items = onlyIncluded
            ? document.Channels.Where(c => c.IsIncluded)
            : document.Channels;

        return format switch
        {
            PlaylistFormat.Enigma2 => SerializeEnigma2(items, enigmaBouquetName ?? Path.GetFileNameWithoutExtension(document.FilePath ?? "IPTV")),
            PlaylistFormat.Text => SerializeText(items),
            _ => SerializeM3u(document.HeaderLine, items)
        };
    }

    public static string SerializeM3u(string headerLine, IEnumerable<ChannelItem> channels)
    {
        var sb = new StringBuilder(65536);
        string header = string.IsNullOrWhiteSpace(headerLine) ? "#EXTM3U" : headerLine.Trim();
        sb.AppendLine(header);

        foreach (var ch in channels)
        {
            sb.Append("#EXTINF:");
            sb.Append(string.IsNullOrWhiteSpace(ch.Duration) ? "-1" : ch.Duration);

            AppendAttr(sb, "tvg-id", ch.TvgId);
            AppendAttr(sb, "tvg-name", ch.TvgName);
            AppendAttr(sb, "tvg-logo", ch.TvgLogo);
            AppendAttr(sb, "tvg-logo-small", ch.TvgLogoSmall);
            AppendAttr(sb, "parent-code", ch.ParentCode);
            AppendAttr(sb, "audio-track", ch.AudioTrack);
            AppendAttr(sb, "tvg-rec", ch.TvgRec);
            AppendAttr(sb, "group-title", ch.Group);

            if (!string.IsNullOrWhiteSpace(ch.E2Reference) &&
                !string.Equals(ch.E2Reference, "4097:0:1:0:0:0:0:0:0:0:", StringComparison.Ordinal))
            {
                AppendAttr(sb, "e2-reference", ch.E2Reference);
            }

            foreach (var kvp in ch.ExtraAttributes)
            {
                AppendAttr(sb, kvp.Key, kvp.Value);
            }

            sb.Append(',');
            sb.AppendLine(ch.Name.Replace("\r", string.Empty).Replace("\n", " "));

            foreach (string extra in ch.ExtraLines)
            {
                if (!string.IsNullOrWhiteSpace(extra))
                {
                    sb.AppendLine(extra);
                }
            }

            sb.AppendLine(ch.Url.Trim());
        }

        return sb.ToString();
    }

    public static string SerializeEnigma2(IEnumerable<ChannelItem> channels, string bouquetName = "IPTV")
    {
        var sb = new StringBuilder(16384);
        sb.Append("#NAME ").AppendLine(string.IsNullOrWhiteSpace(bouquetName) ? "IPTV" : bouquetName.Trim());

        foreach (var ch in channels)
        {
            if (string.IsNullOrWhiteSpace(ch.Url)) continue;
            string e2Ref = NormalizeE2Reference(ch.E2Reference);
            string encodedUrl = EncodeEnigma2Url(ch.Url.Trim());
            string cleanName = (ch.Name ?? string.Empty).Replace(":", " ").Replace("\r", string.Empty).Replace("\n", " ").Trim();

            sb.Append("#SERVICE ")
              .Append(e2Ref)
              .Append(encodedUrl);
            if (!string.IsNullOrEmpty(cleanName))
            {
                sb.Append(':').Append(cleanName);
            }
            sb.AppendLine();

            if (!string.IsNullOrEmpty(cleanName))
            {
                sb.Append("#DESCRIPTION ").AppendLine(cleanName);
            }
        }

        return sb.ToString();
    }

    public static string SerializeText(IEnumerable<ChannelItem> channels)
    {
        var sb = new StringBuilder(16384);
        foreach (var ch in channels)
        {
            string grp = (ch.Group ?? string.Empty).Replace(";", " ");
            string name = (ch.Name ?? string.Empty).Replace(";", " ");
            sb.Append(grp).Append(';').Append(name).Append(';').AppendLine(ch.Url.Trim());
        }
        return sb.ToString();
    }

    public static int ExportSplitByGroup(
        PlaylistDocument document,
        string outputDirectory,
        bool onlyIncluded = true,
        bool writeUtf8Bom = false)
    {
        Directory.CreateDirectory(outputDirectory);
        var groups = document.Channels
            .Where(c => !onlyIncluded || c.IsIncluded)
            .GroupBy(c => string.IsNullOrWhiteSpace(c.Group) ? "Grupsuz" : c.Group.Trim(), StringComparer.OrdinalIgnoreCase);

        int filesWritten = 0;
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var grp in groups)
        {
            string safeName = SanitizeFileName(grp.Key);
            string candidate = safeName;
            int suffix = 2;
            while (!usedNames.Add(candidate))
            {
                candidate = $"{safeName}_{suffix++}";
            }

            string targetPath = Path.Combine(outputDirectory, candidate + ".m3u");
            string content = SerializeM3u(document.HeaderLine, grp);
            TurkishEncodingHelper.AtomicWriteAllText(targetPath, content, writeUtf8Bom, createBackup: false);
            filesWritten++;
        }

        return filesWritten;
    }

    public static string EncodeEnigma2Url(string url)
    {
        // Enigma2 expects ':' in stream URL to be encoded as '%3a'
        return url.Replace(":", "%3a");
    }

    private static string NormalizeE2Reference(string? e2Ref)
    {
        if (string.IsNullOrWhiteSpace(e2Ref))
        {
            return "4097:0:1:0:0:0:0:0:0:0:";
        }
        string trimmed = e2Ref.Trim();
        return trimmed.EndsWith(':') ? trimmed : trimmed + ":";
    }

    private static void AppendAttr(StringBuilder sb, string key, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        sb.Append(' ').Append(key).Append("=\"").Append(value.Replace("\"", "'")).Append('"');
    }

    public static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        string result = sb.ToString().Trim().Trim('.');
        return string.IsNullOrWhiteSpace(result) ? "Grup" : result;
    }
}
