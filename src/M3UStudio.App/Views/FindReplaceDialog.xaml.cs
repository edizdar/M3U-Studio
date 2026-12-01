using System.Windows;
using System.Windows.Controls;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class FindReplaceDialog : Window
{
    private readonly Func<string, IReadOnlyList<ChannelItem>> _getScopeItems;
    private readonly Action<ReplaceTextCommand> _applyCommand;

    public sealed record PreviewRow(string ChannelName, string Field, string Before, string After);

    public FindReplaceDialog(
        Func<string, IReadOnlyList<ChannelItem>> getScopeItems,
        Action<ReplaceTextCommand> applyCommand)
    {
        InitializeComponent();
        _getScopeItems = getScopeItems;
        _applyCommand = applyCommand;
        Loaded += (_, _) =>
        {
            TxtFind.Focus();
            RefreshPreview();
        };
    }

    private FindReplaceOptions BuildOptions()
    {
        string colTag = (CmbColumn.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Name";
        string modeTag = (CmbMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ReplaceAll";
        Enum.TryParse<ReplaceTargetColumn>(colTag, out var col);
        Enum.TryParse<ReplaceMode>(modeTag, out var mode);

        return new FindReplaceOptions(
            TxtFind.Text,
            TxtReplace.Text,
            col,
            mode,
            ChkCase.IsChecked == true,
            ChkRegex.IsChecked == true);
    }

    private IReadOnlyList<ChannelItem> GetTargets()
    {
        string scope = (CmbScope.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
        return _getScopeItems(scope);
    }

    private void RefreshPreview()
    {
        if (!IsLoaded) return;
        try
        {
            var opts = BuildOptions();
            var targets = GetTargets();
            var (count, samples) = FindReplaceService.Preview(targets, opts, 40);
            GridSamples.ItemsSource = samples.Select(s => new PreviewRow(s.ChannelName, s.Field, s.Before, s.After)).ToList();
            LblPreviewInfo.Text = $"Hedef: {targets.Count:N0} kanal | Etkilenecek alan sayısı: {count:N0}";
            BtnApply.IsEnabled = count > 0;
        }
        catch (Exception ex)
        {
            LblPreviewInfo.Text = $"Desen hatası: {ex.Message}";
            GridSamples.ItemsSource = null;
            BtnApply.IsEnabled = false;
        }
    }

    private void Input_Changed(object sender, EventArgs e) => RefreshPreview();
    private void BtnPreview_Click(object sender, RoutedEventArgs e) => RefreshPreview();

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var opts = BuildOptions();
            var targets = GetTargets();
            var cmd = FindReplaceService.BuildCommand(targets, opts);
            if (cmd.ChangeCount == 0)
            {
                MessageBox.Show("Değiştirilecek eşleşme bulunamadı.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _applyCommand(cmd);
            MessageBox.Show($"{cmd.ChangeCount:N0} alanda değişiklik uygulandı (Geri Al ile geri alınabilir).", "Tamamlandı", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshPreview();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Hata: {ex.Message}", "Bul ve Değiştir", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
