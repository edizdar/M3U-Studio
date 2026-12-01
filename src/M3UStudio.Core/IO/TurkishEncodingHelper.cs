using System.Text;

namespace M3UStudio.Core.IO;

public static class TurkishEncodingHelper
{
    // Windows-1254 (Turkish) mapping for byte values 0x80..0xFF
    private static readonly char[] Cp1254HighChars =
    {
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u008E', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u009E', '\u0178',
        '\u00A0', '\u00A1', '\u00A2', '\u00A3', '\u00A4', '\u00A5', '\u00A6', '\u00A7',
        '\u00A8', '\u00A9', '\u00AA', '\u00AB', '\u00AC', '\u00AD', '\u00AE', '\u00AF',
        '\u00B0', '\u00B1', '\u00B2', '\u00B3', '\u00B4', '\u00B5', '\u00B6', '\u00B7',
        '\u00B8', '\u00B9', '\u00BA', '\u00BB', '\u00BC', '\u00BD', '\u00BE', '\u00BF',
        '\u00C0', '\u00C1', '\u00C2', '\u00C3', '\u00C4', '\u00C5', '\u00C6', '\u00C7',
        '\u00C8', '\u00C9', '\u00CA', '\u00CB', '\u00CC', '\u00CD', '\u00CE', '\u00CF',
        '\u011E', '\u00D1', '\u00D2', '\u00D3', '\u00D4', '\u00D5', '\u00D6', '\u00D7',
        '\u00D8', '\u00D9', '\u00DA', '\u00DB', '\u00DC', '\u0130', '\u015E', '\u00DF',
        '\u00E0', '\u00E1', '\u00E2', '\u00E3', '\u00E4', '\u00E5', '\u00E6', '\u00E7',
        '\u00E8', '\u00E9', '\u00EA', '\u00EB', '\u00EC', '\u00ED', '\u00EE', '\u00EF',
        '\u011F', '\u00F1', '\u00F2', '\u00F3', '\u00F4', '\u00F5', '\u00F6', '\u00F7',
        '\u00F8', '\u00F9', '\u00FA', '\u00FB', '\u00FC', '\u0131', '\u015F', '\u00FF'
    };

    private static readonly Dictionary<char, byte> Cp1254ReverseMap = BuildReverseMap();

    private static Dictionary<char, byte> BuildReverseMap()
    {
        var map = new Dictionary<char, byte>(128);
        for (int i = 0; i < Cp1254HighChars.Length; i++)
        {
            map[Cp1254HighChars[i]] = (byte)(0x80 + i);
        }
        return map;
    }

    public static (string Content, string EncodingName) ReadAllTextSmart(string filePath)
    {
        byte[] bytes = File.ReadAllBytes(filePath);
        return DecodeSmart(bytes);
    }

    public static (string Content, string EncodingName) DecodeSmart(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 (BOM)");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        }

        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        try
        {
            string text = strictUtf8.GetString(bytes);
            return (text, "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            return (DecodeWindows1254(bytes), "Windows-1254 (Türkçe)");
        }
    }

    public static string DecodeWindows1254(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        foreach (byte b in bytes)
        {
            sb.Append(b < 0x80 ? (char)b : Cp1254HighChars[b - 0x80]);
        }
        return sb.ToString();
    }

    public static byte[] EncodeWindows1254(string text)
    {
        var output = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x80)
            {
                output[i] = (byte)c;
            }
            else if (Cp1254ReverseMap.TryGetValue(c, out byte mapped))
            {
                output[i] = mapped;
            }
            else
            {
                output[i] = (byte)'?';
            }
        }
        return output;
    }

    public static void AtomicWriteAllText(string path, string content, bool writeUtf8Bom = false, bool createBackup = true)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = Path.Combine(directory ?? ".", $"{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: writeUtf8Bom);

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(fs, encoding))
            {
                writer.Write(content);
                writer.Flush();
                fs.Flush(true);
            }

            if (createBackup && File.Exists(fullPath))
            {
                string backupPath = fullPath + ".bak";
                File.Copy(fullPath, backupPath, overwrite: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
