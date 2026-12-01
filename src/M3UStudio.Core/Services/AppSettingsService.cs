using System.Text.Json;

namespace M3UStudio.Core.Services;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string Language { get; set; } = "tr";
    public bool KeepSelectionAfterSort { get; set; } = true;
    public bool CreateBackupOnSave { get; set; } = true;
    public bool SaveUtf8Bom { get; set; }
    public bool DoubleClickPlaysInVlc { get; set; } = true;
    public string PlayerPath { get; set; } = string.Empty;
    public int LinkCheckConcurrency { get; set; } = 25;
    public int LinkCheckTimeoutSeconds { get; set; } = 8;
    public bool IgnoreSslErrors { get; set; } = true;
    public string DefaultUserAgent { get; set; } = "VLC/3.0.20 LibVLC/3.0.20";
    public Enigma2Profile Enigma2 { get; set; } = new();
    public List<string> RecentFiles { get; set; } = new();
}

public static class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string GetSettingsPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string portablePath = Path.Combine(baseDir, "M3UStudio.settings.json");
        try
        {
            // Check writability next to executable for true portability
            if (File.Exists(portablePath))
            {
                using var _ = File.Open(portablePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                return portablePath;
            }
            string probe = Path.Combine(baseDir, $".write_probe_{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return portablePath;
        }
        catch
        {
            string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "M3UStudio");
            Directory.CreateDirectory(appDataDir);
            return Path.Combine(appDataDir, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            string path = GetSettingsPath();
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // Return defaults if corrupted
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        string path = GetSettingsPath();
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        IO.TurkishEncodingHelper.AtomicWriteAllText(path, json, writeUtf8Bom: false, createBackup: false);
    }

    public static void AddRecentFile(AppSettings settings, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        settings.RecentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        settings.RecentFiles.Insert(0, filePath);
        if (settings.RecentFiles.Count > 10)
        {
            settings.RecentFiles.RemoveRange(10, settings.RecentFiles.Count - 10);
        }
    }
}
