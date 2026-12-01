using System.Text;
using M3UStudio.Core.Models;

namespace M3UStudio.Core.IO;

public static class PlaylistParser
{
    public static PlaylistDocument ParseFile(string filePath)
    {
        var (content, encodingName) = TurkishEncodingHelper.ReadAllTextSmart(filePath);
        PlaylistFormat format = DetectFormat(filePath, content);
        var doc = ParseContent(content, format, encodingName);
        doc.FilePath = filePath;
        return doc;
    }

    public static PlaylistFormat DetectFormat(string? filePath, string content)
    {
        string ext = Path.GetExtension(filePath ?? string.Empty).ToLowerInvariant();
        if (ext is ".m3u" or ".m3u8")
        {
            return PlaylistFormat.M3u;
        }
        if (ext == ".tv")
        {
            return PlaylistFormat.Enigma2;
        }

        // Content inspection fallback
        using var reader = new StringReader(content);
        for (int i = 0; i < 20; i++)
        {
            string? line = reader.ReadLine();
            if (line == null) break;
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            if (trimmed.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                return PlaylistFormat.M3u;
            }
            if (trimmed.StartsWith("#SERVICE ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("#NAME ", StringComparison.OrdinalIgnoreCase))
            {
                return PlaylistFormat.Enigma2;
            }
        }

        return ext == ".txt" ? PlaylistFormat.Text : PlaylistFormat.M3u;
    }

    public static PlaylistDocument ParseContent(string content, PlaylistFormat format, string encodingName = "UTF-8")
    {
        var doc = format switch
        {
            PlaylistFormat.Enigma2 => ParseEnigma2(content),
            PlaylistFormat.Text => ParseTextOrSiptv(content),
            _ => ParseM3u(content)
        };
        doc.DetectedEncoding = encodingName;
        doc.Reindex();
        return doc;
    }

    private static PlaylistDocument ParseM3u(string content)
    {
        var doc = new PlaylistDocument { Format = PlaylistFormat.M3u };
        ChannelItem? pending = null;
        string? pendingExtGrp = null;
        var pendingExtraLines = new List<string>();
        bool headerRead = false;

        using var reader = new StringReader(content);
        int lineNumber = 0;
        string? rawLine;

        while ((rawLine = reader.ReadLine()) != null)
        {
            lineNumber++;
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            if (!headerRead && line.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
            {
                doc.HeaderLine = line;
                headerRead = true;
                continue;
            }
            headerRead = true;

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                if (pending != null)
                {
                    doc.Issues.Add(new ParseIssue(
                        lineNumber,
                        IssueSeverity.Warning,
                        $"URL eksik: '{pending.Name}' kanalı için stream adresi bulunamadı, atlandı.",
                        pending.Name));
                }

                pending = ParseExtInfLine(line, lineNumber, doc.Issues);
                if (pendingExtraLines.Count > 0)
                {
                    pending.ExtraLines.AddRange(pendingExtraLines);
                    pendingExtraLines.Clear();
                }
                if (!string.IsNullOrEmpty(pendingExtGrp) && string.IsNullOrEmpty(pending.Group))
                {
                    pending.Group = pendingExtGrp;
                }
                pendingExtGrp = null;
                continue;
            }

            if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase))
            {
                string grp = line.Substring(8).Trim();
                if (pending != null)
                {
                    if (string.IsNullOrEmpty(pending.Group))
                    {
                        pending.Group = grp;
                    }
                }
                else
                {
                    pendingExtGrp = grp;
                }
                continue;
            }

            if (line.StartsWith('#'))
            {
                if (pending != null)
                {
                    pending.ExtraLines.Add(line);
                }
                else
                {
                    pendingExtraLines.Add(line);
                }
                continue;
            }

            // Stream URL line
            if (pending == null)
            {
                pending = new ChannelItem
                {
                    Name = GuessNameFromUrl(line),
                    Group = pendingExtGrp ?? string.Empty
                };
                if (pendingExtraLines.Count > 0)
                {
                    pending.ExtraLines.AddRange(pendingExtraLines);
                    pendingExtraLines.Clear();
                }
                pendingExtGrp = null;
                doc.Issues.Add(new ParseIssue(
                    lineNumber,
                    IssueSeverity.Info,
                    "#EXTINF satırı olmadan doğrudan link bulundu; otomatik kanal adı üretildi.",
                    line));
            }

            pending.Url = line;
            doc.Channels.Add(pending);
            pending = null;
        }

        if (pending != null)
        {
            doc.Issues.Add(new ParseIssue(
                lineNumber,
                IssueSeverity.Warning,
                $"Dosya sonunda URL eksik: '{pending.Name}' kanalı atlandı.",
                pending.Name));
        }

        return doc;
    }

    internal static ChannelItem ParseExtInfLine(string line, int lineNumber, List<ParseIssue> issues)
    {
        var item = new ChannelItem();
        // Skip "#EXTINF:"
        ReadOnlySpan<char> body = line.AsSpan(8).TrimStart();

        // Find comma separating metadata from channel display name OUTSIDE quotes
        int commaIndex = FindCommaOutsideQuotes(body);
        ReadOnlySpan<char> metaSpan;
        if (commaIndex >= 0)
        {
            metaSpan = body.Slice(0, commaIndex);
            item.Name = body.Slice(commaIndex + 1).Trim().ToString();
        }
        else
        {
            metaSpan = body;
            issues.Add(new ParseIssue(lineNumber, IssueSeverity.Warning, "#EXTINF satırında virgül (kanal adı ayırıcı) bulunamadı.", line));
        }

        // First token before whitespace is duration
        metaSpan = metaSpan.TrimStart();
        int firstSpace = -1;
        for (int i = 0; i < metaSpan.Length; i++)
        {
            if (char.IsWhiteSpace(metaSpan[i]))
            {
                firstSpace = i;
                break;
            }
        }

        ReadOnlySpan<char> attrsSpan;
        if (firstSpace < 0)
        {
            item.Duration = metaSpan.ToString();
            attrsSpan = ReadOnlySpan<char>.Empty;
        }
        else
        {
            item.Duration = metaSpan.Slice(0, firstSpace).ToString();
            attrsSpan = metaSpan.Slice(firstSpace + 1);
        }

        ParseAttributes(attrsSpan, item);
        return item;
    }

    private static int FindCommaOutsideQuotes(ReadOnlySpan<char> span)
    {
        char quote = '\0';
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (quote != '\0')
            {
                if (c == quote && (i == 0 || span[i - 1] != '\\'))
                {
                    quote = '\0';
                }
            }
            else
            {
                if (c == '"' || c == '\'')
                {
                    quote = c;
                }
                else if (c == ',')
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static void ParseAttributes(ReadOnlySpan<char> span, ChannelItem item)
    {
        int i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;
            if (i >= span.Length) break;

            int eq = -1;
            int start = i;
            while (i < span.Length && span[i] != '=' && !char.IsWhiteSpace(span[i]))
            {
                i++;
            }
            if (i < span.Length && span[i] == '=')
            {
                eq = i;
            }
            else
            {
                // Stray token without '=', skip
                while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
                continue;
            }

            string key = span.Slice(start, eq - start).ToString().Trim();
            i = eq + 1;
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;

            string value;
            if (i < span.Length && (span[i] == '"' || span[i] == '\''))
            {
                char q = span[i++];
                var sb = new StringBuilder();
                while (i < span.Length)
                {
                    char c = span[i++];
                    if (c == '\\' && i < span.Length && span[i] == q)
                    {
                        sb.Append(span[i++]);
                    }
                    else if (c == q)
                    {
                        break;
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                value = sb.ToString();
            }
            else
            {
                int valStart = i;
                while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
                value = span.Slice(valStart, i - valStart).ToString();
            }

            AssignAttribute(item, key, value);
        }
    }

    private static void AssignAttribute(ChannelItem item, string key, string value)
    {
        switch (key.ToLowerInvariant())
        {
            case "group-title":
                item.Group = value;
                break;
            case "tvg-id":
                item.TvgId = value;
                break;
            case "tvg-name":
                item.TvgName = value;
                break;
            case "tvg-logo":
                item.TvgLogo = value;
                break;
            case "tvg-logo-small":
                item.TvgLogoSmall = value;
                break;
            case "parent-code":
                item.ParentCode = value;
                break;
            case "audio-track":
                item.AudioTrack = value;
                break;
            case "tvg-rec":
                item.TvgRec = value;
                break;
            case "e2-reference":
                item.E2Reference = value;
                break;
            default:
                item.ExtraAttributes[key] = value;
                break;
        }
    }

    private static PlaylistDocument ParseEnigma2(string content)
    {
        var doc = new PlaylistDocument { Format = PlaylistFormat.Enigma2 };
        string currentGroup = "Enigma2";
        ChannelItem? lastChannel = null;

        using var reader = new StringReader(content);
        string? rawLine;
        int lineNumber = 0;

        while ((rawLine = reader.ReadLine()) != null)
        {
            lineNumber++;
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("#NAME ", StringComparison.OrdinalIgnoreCase))
            {
                currentGroup = line.Substring(6).Trim();
                continue;
            }

            if (line.StartsWith("#DESCRIPTION ", StringComparison.OrdinalIgnoreCase))
            {
                if (lastChannel != null)
                {
                    string desc = line.Substring(13).Trim();
                    if (!string.IsNullOrEmpty(desc))
                    {
                        lastChannel.Name = desc;
                    }
                }
                continue;
            }

            if (line.StartsWith("#SERVICE ", StringComparison.OrdinalIgnoreCase))
            {
                string payload = line.Substring(9).Trim();
                // Skip bouquet marker entries like 1:64:0:... or FROM BOUQUET
                if (payload.Contains("FROM BOUQUET", StringComparison.OrdinalIgnoreCase) ||
                    payload.StartsWith("1:64:", StringComparison.OrdinalIgnoreCase))
                {
                    lastChannel = null;
                    continue;
                }

                // E2 service format: 10 colon-separated fields + url + optional :ChannelName
                if (!TrySplitEnigma2Service(payload, out string e2Ref, out string url, out string name))
                {
                    doc.Issues.Add(new ParseIssue(lineNumber, IssueSeverity.Warning, "Geçersiz Enigma2 #SERVICE satırı.", line));
                    continue;
                }

                var item = new ChannelItem
                {
                    E2Reference = e2Ref,
                    Url = Uri.UnescapeDataString(url),
                    Name = string.IsNullOrEmpty(name) ? GuessNameFromUrl(Uri.UnescapeDataString(url)) : name,
                    Group = currentGroup
                };
                doc.Channels.Add(item);
                lastChannel = item;
            }
        }

        return doc;
    }

    private static bool TrySplitEnigma2Service(string payload, out string e2Ref, out string encodedUrl, out string name)
    {
        e2Ref = "4097:0:1:0:0:0:0:0:0:0:";
        encodedUrl = string.Empty;
        name = string.Empty;

        int colonCount = 0;
        int refEnd = -1;
        for (int i = 0; i < payload.Length; i++)
        {
            if (payload[i] == ':')
            {
                colonCount++;
                if (colonCount == 10)
                {
                    refEnd = i + 1;
                    break;
                }
            }
        }

        if (refEnd < 0 || refEnd >= payload.Length)
        {
            return false;
        }

        e2Ref = payload.Substring(0, refEnd);
        string rest = payload.Substring(refEnd);
        int nameColon = rest.IndexOf(':');
        if (nameColon >= 0)
        {
            encodedUrl = rest.Substring(0, nameColon);
            name = rest.Substring(nameColon + 1).Trim();
        }
        else
        {
            encodedUrl = rest;
        }
        return !string.IsNullOrWhiteSpace(encodedUrl);
    }

    private static PlaylistDocument ParseTextOrSiptv(string content)
    {
        // Check if text file actually contains #EXTINF lines
        if (content.Contains("#EXTINF:", StringComparison.OrdinalIgnoreCase))
        {
            var m3u = ParseM3u(content);
            m3u.Format = PlaylistFormat.Text;
            return m3u;
        }

        var doc = new PlaylistDocument { Format = PlaylistFormat.Text };
        using var reader = new StringReader(content);
        string? rawLine;
        int lineNumber = 0;

        while ((rawLine = reader.ReadLine()) != null)
        {
            lineNumber++;
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            // Support: Group;Name;Url or Name,Url or Name|Url or bare Url
            if (line.Contains(';'))
            {
                var parts = line.Split(';');
                if (parts.Length >= 3)
                {
                    doc.Channels.Add(new ChannelItem { Group = parts[0].Trim(), Name = parts[1].Trim(), Url = parts[2].Trim() });
                    continue;
                }
                if (parts.Length == 2)
                {
                    doc.Channels.Add(new ChannelItem { Name = parts[0].Trim(), Url = parts[1].Trim() });
                    continue;
                }
            }

            int comma = line.IndexOf(',');
            if (comma > 0 && comma < line.Length - 1)
            {
                string left = line.Substring(0, comma).Trim();
                string right = line.Substring(comma + 1).Trim();
                if (Uri.IsWellFormedUriString(right, UriKind.Absolute) || right.Contains("://"))
                {
                    doc.Channels.Add(new ChannelItem { Name = left, Url = right });
                    continue;
                }
            }

            if (line.Contains("://"))
            {
                doc.Channels.Add(new ChannelItem { Name = GuessNameFromUrl(line), Url = line });
            }
            else
            {
                doc.Issues.Add(new ParseIssue(lineNumber, IssueSeverity.Warning, "Tanınmayan TXT satırı atlandı.", line));
            }
        }

        return doc;
    }

    private static string GuessNameFromUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            string seg = uri.Segments.LastOrDefault()?.Trim('/') ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(seg))
            {
                return seg;
            }
            return uri.Host;
        }
        return "Kanal";
    }
}
