using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using M3UStudio.App.Helpers;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        Title = LocalizationManager.T("Hakkında — M3U Studio Pro", "About — M3U Studio Pro");
        LblSubtitle.Text = LocalizationManager.T(
            $"Sürüm v{UpdateCheckerService.CurrentVersionText} — Modern IPTV Oynatma Listesi Düzenleyici",
            $"Version v{UpdateCheckerService.CurrentVersionText} — Modern IPTV Playlist Editor");
        RunDevLabel.Text = LocalizationManager.T("Geliştirici: ", "Developer: ");
        RunWebLabel.Text = LocalizationManager.T("Web Sitesi: ", "Website: ");
        LblLicense.Text = LocalizationManager.T(
            "Lisans: MIT Lisansı © 2026 Erol Dizdar",
            "License: MIT License © 2026 Erol Dizdar");
        BtnCheckUpdate.Content = LocalizationManager.T("Güncellemeleri Kontrol Et", "Check for Updates");
        BtnClose.Content = LocalizationManager.T("Kapat", "Close");
    }

    private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdate.IsEnabled = false;
        LblUpdateStatus.Text = LocalizationManager.T("Güncellemeler kontrol ediliyor...", "Checking for updates...");

        var result = await UpdateCheckerService.CheckForUpdatesAsync();
        BtnCheckUpdate.IsEnabled = true;

        if (result.IsError)
        {
            LblUpdateStatus.Text = LocalizationManager.T(
                "Güncelleme sunucusuna ulaşılamadı (çevrimdışı veya ağ hatası).",
                "Could not reach update server (offline or network error).");
            return;
        }

        if (result.IsUpdateAvailable)
        {
            LblUpdateStatus.Text = LocalizationManager.T(
                $"Yeni sürüm mevcut: v{result.LatestVersion} (Mevcut: v{result.CurrentVersion})",
                $"New version available: v{result.LatestVersion} (Current: v{result.CurrentVersion})");

            var answer = MessageBox.Show(
                LocalizationManager.T(
                    $"Yeni bir sürüm bulundu: v{result.LatestVersion}\nMevcut sürümünüz: v{result.CurrentVersion}\n\nİndirme sayfasını açmak istiyor musunuz?",
                    $"A new version is available: v{result.LatestVersion}\nCurrent version: v{result.CurrentVersion}\n\nDo you want to open the download page?"),
                LocalizationManager.T("Güncelleme Mevcut", "Update Available"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (answer == MessageBoxResult.Yes)
            {
                OpenUrl(result.ReleaseUrl);
            }
        }
        else
        {
            LblUpdateStatus.Text = LocalizationManager.T(
                $"Uygulamanız güncel (v{result.CurrentVersion}).",
                $"You are up to date (v{result.CurrentVersion}).");
        }
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
