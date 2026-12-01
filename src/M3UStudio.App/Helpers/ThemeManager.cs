using System.Windows;

namespace M3UStudio.App.Helpers;

public static class ThemeManager
{
    public static string CurrentTheme { get; private set; } = "Dark";

    public static void ApplyTheme(string theme)
    {
        CurrentTheme = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        string uriStr = CurrentTheme == "Light"
            ? "Themes/LightTheme.xaml"
            : "Themes/DarkTheme.xaml";

        var dict = new ResourceDictionary { Source = new Uri(uriStr, UriKind.Relative) };
        var app = Application.Current;
        if (app == null) return;

        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(dict);
    }
}
