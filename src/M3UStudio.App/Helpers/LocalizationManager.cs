namespace M3UStudio.App.Helpers;

public static class LocalizationManager
{
    public static string CurrentLanguage { get; private set; } = "tr";

    public static bool IsEnglish => string.Equals(CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

    public static event EventHandler? LanguageChanged;

    public static void SetLanguage(string language)
    {
        string normalized = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
        if (string.Equals(CurrentLanguage, normalized, StringComparison.Ordinal)) return;
        CurrentLanguage = normalized;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ToggleLanguage()
    {
        SetLanguage(IsEnglish ? "tr" : "en");
    }

    public static string T(string tr, string en) => IsEnglish ? en : tr;
}
