using System.Windows;
using System.Windows.Controls;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class UrlImportDialog : Window
{
    public PlaylistDocument? DownloadedDocument { get; private set; }
    public bool AppendToCurrent { get; private set; }

    public UrlImportDialog(string defaultUserAgent)
    {
        InitializeComponent();
        TxtUserAgent.Text = defaultUserAgent;
        TxtDirectUrl.Focus();
    }

    private async void BtnLoad_Click(object sender, RoutedEventArgs e)
    {
        string url;
        bool append;

        if (Tabs.SelectedIndex == 0)
        {
            url = TxtDirectUrl.Text.Trim();
            append = ChkAppendDirect.IsChecked == true;
            if (string.IsNullOrWhiteSpace(url))
            {
                MessageBox.Show("Lütfen geçerli bir M3U/M3U8 URL girin.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            string host = TxtXtreamHost.Text.Trim();
            string user = TxtXtreamUser.Text.Trim();
            string pass = TxtXtreamPass.Password;
            string fmt = (CmbOutput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ts";
            append = ChkAppendXtream.IsChecked == true;

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user))
            {
                MessageBox.Show("Sunucu adresi ve kullanıcı adı zorunludur.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            url = PlaylistDownloaderService.BuildXtreamUrl(host, user, pass, fmt);
        }

        try
        {
            BtnLoad.IsEnabled = false;
            LblBusy.Text = "Liste indiriliyor...";
            string ua = string.IsNullOrWhiteSpace(TxtUserAgent.Text) ? App.Settings.DefaultUserAgent : TxtUserAgent.Text.Trim();
            DownloadedDocument = await PlaylistDownloaderService.DownloadAsync(url, ua, App.Settings.IgnoreSslErrors);
            AppendToCurrent = append;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Liste indirilemedi:\n{ex.Message}", "İndirme Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            LblBusy.Text = string.Empty;
            BtnLoad.IsEnabled = true;
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
