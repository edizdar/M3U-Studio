using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using M3UStudio.App.Helpers;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class SettingsDialog : Window
{
    public SettingsDialog()
    {
        InitializeComponent();
        var s = App.Settings;

        CmbTheme.SelectedIndex = string.Equals(s.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        ChkKeepSelection.IsChecked = s.KeepSelectionAfterSort;
        ChkBackup.IsChecked = s.CreateBackupOnSave;
        ChkUtf8Bom.IsChecked = s.SaveUtf8Bom;
        ChkDoubleClickVlc.IsChecked = s.DoubleClickPlaysInVlc;
        TxtConcurrency.Text = s.LinkCheckConcurrency.ToString();
        TxtTimeout.Text = s.LinkCheckTimeoutSeconds.ToString();
        TxtUserAgent.Text = s.DefaultUserAgent;
        ChkIgnoreSsl.IsChecked = s.IgnoreSslErrors;
        TxtPlayerPath.Text = s.PlayerPath;
    }

    private void BtnBrowsePlayer_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Çalıştırılabilir Dosyalar|*.exe|Tüm Dosyalar|*.*",
            Title = "Medya Oynatıcı Seç"
        };
        if (dlg.ShowDialog() == true)
        {
            TxtPlayerPath.Text = dlg.FileName;
        }
    }

    private void BtnAutoVlc_Click(object sender, RoutedEventArgs e)
    {
        string? detected = MediaPlayerService.DetectVlcPath();
        if (!string.IsNullOrEmpty(detected))
        {
            TxtPlayerPath.Text = detected;
        }
        else
        {
            MessageBox.Show("VLC otomatik olarak bulunamadı.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var s = App.Settings;
        s.Theme = (CmbTheme.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Dark";
        s.KeepSelectionAfterSort = ChkKeepSelection.IsChecked == true;
        s.CreateBackupOnSave = ChkBackup.IsChecked == true;
        s.SaveUtf8Bom = ChkUtf8Bom.IsChecked == true;
        s.DoubleClickPlaysInVlc = ChkDoubleClickVlc.IsChecked == true;
        s.LinkCheckConcurrency = int.TryParse(TxtConcurrency.Text, out int c) ? Math.Clamp(c, 1, 100) : 25;
        s.LinkCheckTimeoutSeconds = int.TryParse(TxtTimeout.Text, out int t) ? Math.Clamp(t, 2, 60) : 8;
        s.DefaultUserAgent = string.IsNullOrWhiteSpace(TxtUserAgent.Text) ? "VLC/3.0.20 LibVLC/3.0.20" : TxtUserAgent.Text.Trim();
        s.IgnoreSslErrors = ChkIgnoreSsl.IsChecked == true;
        s.PlayerPath = TxtPlayerPath.Text.Trim();

        AppSettingsService.Save(s);
        ThemeManager.ApplyTheme(s.Theme);
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
