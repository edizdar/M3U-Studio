using System.Windows;
using M3UStudio.App.Helpers;
using M3UStudio.Core.Services;

namespace M3UStudio.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        Settings = AppSettingsService.Load();
        ThemeManager.ApplyTheme(Settings.Theme);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"Beklenmeyen bir hata oluştu:\n{args.Exception.Message}",
                "M3U Studio Pro",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }
}
