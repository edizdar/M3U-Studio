using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class Enigma2FtpDialog : Window
{
    private readonly Enigma2FtpService _service = new();
    private readonly ObservableCollection<RemoteRow> _remoteRows = new();
    private readonly ObservableCollection<LocalGroupRow> _localRows = new();

    public sealed class RemoteRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        public RemoteBouquetInfo Info { get; }
        public string DisplayLabel => Info.IsManagedByEditor
            ? $"[M3U] {Info.DisplayName} ({Info.FileName})"
            : $"{Info.DisplayName} ({Info.FileName})";
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); }
        }
        public RemoteRow(RemoteBouquetInfo info) => Info = info;
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class LocalGroupRow : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        public string GroupName { get; }
        public List<ChannelItem> Channels { get; }
        public string DisplayLabel => $"{GroupName} ({Channels.Count:N0} kanal)";
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); }
        }
        public LocalGroupRow(string groupName, List<ChannelItem> channels)
        {
            GroupName = groupName;
            Channels = channels;
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public Enigma2FtpDialog(IReadOnlyList<ChannelItem> allChannels)
    {
        InitializeComponent();

        var p = App.Settings.Enigma2;
        TxtHost.Text = p.Host;
        TxtFtpPort.Text = p.FtpPort.ToString();
        TxtWebPort.Text = p.WebPort.ToString();
        TxtUser.Text = p.Username;
        TxtPass.Password = p.Password;
        ChkPassive.IsChecked = p.PassiveMode;
        ChkReloadBouquets.IsChecked = p.DefaultReloadBouquets;
        ChkRestartGui.IsChecked = p.DefaultRestartGui;

        var grouped = allChannels
            .Where(c => c.IsIncluded)
            .GroupBy(c => string.IsNullOrWhiteSpace(c.Group) ? "IPTV" : c.Group.Trim(), StringComparer.OrdinalIgnoreCase);

        foreach (var grp in grouped)
        {
            _localRows.Add(new LocalGroupRow(grp.Key, grp.ToList()));
        }

        LstRemote.ItemsSource = _remoteRows;
        LstLocal.ItemsSource = _localRows;
    }

    private Enigma2Profile ReadProfileAndSave()
    {
        var p = App.Settings.Enigma2;
        p.Host = TxtHost.Text.Trim();
        p.FtpPort = int.TryParse(TxtFtpPort.Text, out int fp) ? fp : 21;
        p.WebPort = int.TryParse(TxtWebPort.Text, out int wp) ? wp : 80;
        p.Username = TxtUser.Text.Trim();
        p.Password = TxtPass.Password;
        p.PassiveMode = ChkPassive.IsChecked == true;
        p.DefaultReloadBouquets = ChkReloadBouquets.IsChecked == true;
        p.DefaultRestartGui = ChkRestartGui.IsChecked == true;
        AppSettingsService.Save(App.Settings);
        return p;
    }

    private void AppendLog(string text)
    {
        TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        TxtLog.ScrollToEnd();
    }

    private async void BtnTest_Click(object sender, RoutedEventArgs e)
    {
        var profile = ReadProfileAndSave();
        BtnTest.IsEnabled = false;
        AppendLog("Bağlantı test ediliyor...");
        var (ok, msg) = await _service.TestConnectionAsync(profile);
        AppendLog(msg);
        BtnTest.IsEnabled = true;
        if (!ok)
        {
            MessageBox.Show(msg, "Enigma2 FTP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnConnectList_Click(object sender, RoutedEventArgs e)
    {
        var profile = ReadProfileAndSave();
        BtnConnectList.IsEnabled = false;
        AppendLog("Cihazdaki buketler listeleniyor...");
        try
        {
            var list = await _service.ListBouquetsAsync(profile);
            _remoteRows.Clear();
            foreach (var b in list)
            {
                _remoteRows.Add(new RemoteRow(b));
            }
            AppendLog($"{list.Count} userbouquet dosyası listelendi.");
        }
        catch (Exception ex)
        {
            AppendLog($"Hata: {ex.Message}");
            MessageBox.Show($"Buketler alınamadı:\n{ex.Message}", "Enigma2 FTP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnConnectList.IsEnabled = true;
        }
    }

    private async void BtnStartFtp_Click(object sender, RoutedEventArgs e)
    {
        var profile = ReadProfileAndSave();
        var toDelete = _remoteRows.Where(r => r.IsSelected).Select(r => r.Info.FileName).ToList();
        var toUpload = _localRows.Where(l => l.IsSelected).Select(l => (l.GroupName, l.Channels)).ToList();

        if (toDelete.Count == 0 && toUpload.Count == 0)
        {
            MessageBox.Show("Silinecek buket veya yüklenecek grup seçilmedi.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        BtnStartFtp.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(AppendLog);
            await _service.SyncBouquetsAsync(
                profile,
                toDelete,
                toUpload,
                ChkUpdateBouquetsTv.IsChecked == true,
                ChkReloadBouquets.IsChecked == true,
                ChkRestartGui.IsChecked == true,
                progress);
            AppendLog("Aktarım tamamlandı.");
            MessageBox.Show("Enigma2 aktarımı başarıyla tamamlandı!", "Tamamlandı", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppendLog($"Aktarım hatası: {ex.Message}");
            MessageBox.Show($"Aktarım sırasında hata oluştu:\n{ex.Message}", "Enigma2 FTP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnStartFtp.IsEnabled = true;
        }
    }

    private void BtnSelectManaged_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _remoteRows) r.IsSelected = r.Info.IsManagedByEditor;
    }

    private void BtnDeselectRemote_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _remoteRows) r.IsSelected = false;
    }

    private void BtnSelectAllLocal_Click(object sender, RoutedEventArgs e)
    {
        foreach (var l in _localRows) l.IsSelected = true;
    }

    private void BtnDeselectLocal_Click(object sender, RoutedEventArgs e)
    {
        foreach (var l in _localRows) l.IsSelected = false;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
