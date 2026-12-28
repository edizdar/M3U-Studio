using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace M3UStudio.App.Helpers;

public static class ThemeManager
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    private static bool _classHandlerRegistered;

    public static string CurrentTheme { get; private set; } = "Dark";

    public static bool IsDark => !string.Equals(CurrentTheme, "Light", StringComparison.OrdinalIgnoreCase);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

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

        EnsureGlobalWindowHandler();

        foreach (Window win in app.Windows)
        {
            ApplyWindowChrome(win);
        }
    }

    private static void EnsureGlobalWindowHandler()
    {
        if (_classHandlerRegistered) return;
        _classHandlerRegistered = true;

        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window win)
                {
                    ApplyWindowChrome(win);
                }
            }));
    }

    public static void ApplyWindowChrome(Window window)
    {
        try
        {
            window.SetResourceReference(ControlBackgroundProperty(), "WindowBgBrush");
            window.SetResourceReference(ControlForegroundProperty(), "TextPrimaryBrush");

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int useDark = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // Ignore on older Windows versions without DWM dark mode support
        }
    }

    private static DependencyProperty ControlBackgroundProperty() => System.Windows.Controls.Control.BackgroundProperty;
    private static DependencyProperty ControlForegroundProperty() => System.Windows.Controls.Control.ForegroundProperty;
}
