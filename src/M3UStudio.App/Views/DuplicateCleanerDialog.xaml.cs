using System.Windows;
using System.Windows.Controls;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class DuplicateCleanerDialog : Window
{
    private readonly IReadOnlyList<ChannelItem> _channels;
    private readonly Action<IReadOnlyCollection<Guid>> _selectCallback;
    private readonly Action<IReadOnlyCollection<Guid>> _deleteCallback;
    private List<DuplicateGroup> _groups = new();

    public sealed record DuplicateRow(string KeptName, string Group, int RemoveCount, string Key);

    public DuplicateCleanerDialog(
        IReadOnlyList<ChannelItem> channels,
        Action<IReadOnlyCollection<Guid>> selectCallback,
        Action<IReadOnlyCollection<Guid>> deleteCallback)
    {
        InitializeComponent();
        _channels = channels;
        _selectCallback = selectCallback;
        _deleteCallback = deleteCallback;
        Loaded += (_, _) => RunScan();
    }

    private void RunScan()
    {
        string modeTag = (CmbMatchMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "NormalizedUrl";
        string keepTag = (CmbKeep.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "PreferOnline";
        Enum.TryParse<DuplicateMatchMode>(modeTag, out var mode);
        Enum.TryParse<DuplicateKeepStrategy>(keepTag, out var strategy);

        _groups = DuplicateFinderService.FindDuplicates(_channels, mode, strategy);
        int removeTotal = _groups.Sum(g => g.DuplicatesToRemove.Count);

        GridDuplicates.ItemsSource = _groups.Select(g => new DuplicateRow(
            g.Kept.Name,
            g.Kept.Group,
            g.DuplicatesToRemove.Count,
            g.Key)).ToList();

        LblSummary.Text = $"{_groups.Count:N0} tekrar grubu bulundu — silinmeye hazır {removeTotal:N0} tekrar kanal var.";
        BtnSelectDupes.IsEnabled = removeTotal > 0;
        BtnDeleteDupes.IsEnabled = removeTotal > 0;
    }

    private void BtnScan_Click(object sender, RoutedEventArgs e) => RunScan();

    private void BtnSelect_Click(object sender, RoutedEventArgs e)
    {
        var ids = _groups.SelectMany(g => g.DuplicatesToRemove).Select(c => c.Id).ToList();
        _selectCallback(ids);
        Close();
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        var ids = _groups.SelectMany(g => g.DuplicatesToRemove).Select(c => c.Id).ToList();
        if (ids.Count == 0) return;

        if (MessageBox.Show(
                $"{ids.Count:N0} tekrar kanal silinecek. Devam edilsin mi?",
                "Tekrar Temizliği",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _deleteCallback(ids);
            DialogResult = true;
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
