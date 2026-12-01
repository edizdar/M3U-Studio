using System.Windows;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class HealthReportDialog : Window
{
    private readonly List<Guid> _brokenIds = new();
    private readonly Action<IReadOnlyCollection<Guid>> _selectCallback;

    public sealed record HealthRow(string Category, string Location, string Description, string Snippet);

    public HealthReportDialog(PlaylistDocument doc, Action<IReadOnlyCollection<Guid>> selectCallback)
    {
        InitializeComponent();
        _selectCallback = selectCallback;

        var rows = new List<HealthRow>();
        foreach (var issue in doc.Issues)
        {
            rows.Add(new HealthRow(
                issue.Severity == IssueSeverity.Warning ? "Ayrıştırma Uyarısı" : "Ayrıştırma Bilgisi",
                $"Satır {issue.LineNumber}",
                issue.Message,
                issue.RawSnippet ?? string.Empty));
        }

        int missingUrl = 0;
        int missingName = 0;
        int missingGroup = 0;
        int offlineCount = 0;

        for (int i = 0; i < doc.Channels.Count; i++)
        {
            var ch = doc.Channels[i];
            if (string.IsNullOrWhiteSpace(ch.Url) || !Uri.TryCreate(ch.Url.Trim(), UriKind.Absolute, out _))
            {
                missingUrl++;
                _brokenIds.Add(ch.Id);
                rows.Add(new HealthRow("Geçersiz / Boş URL", $"#{i + 1}", $"'{ch.Name}' geçerli bir URL içermiyor.", ch.Url));
            }
            if (string.IsNullOrWhiteSpace(ch.Name))
            {
                missingName++;
                rows.Add(new HealthRow("İsimsiz Kanal", $"#{i + 1}", "Kanal adı boş.", ch.Url));
            }
            if (string.IsNullOrWhiteSpace(ch.Group))
            {
                missingGroup++;
            }
            if (ch.LinkStatus is LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error)
            {
                offlineCount++;
                _brokenIds.Add(ch.Id);
            }
        }

        int dupCount = DuplicateFinderService
            .FindDuplicates(doc.Channels, DuplicateMatchMode.NormalizedUrl, DuplicateKeepStrategy.KeepFirst)
            .Sum(g => g.DuplicatesToRemove.Count);

        LblSummary.Text =
            $"Toplam Kanal: {doc.Channels.Count:N0}   |   Kodlama: {doc.DetectedEncoding}   |   " +
            $"Ayrıştırma Uyarısı: {doc.Issues.Count:N0}   |   Geçersiz URL: {missingUrl:N0}   |   " +
            $"İsimsiz: {missingName:N0}   |   Grupsuz: {missingGroup:N0}   |   Tekrar URL: {dupCount:N0}   |   Çevrimdışı/Hatalı: {offlineCount:N0}";

        GridIssues.ItemsSource = rows;
        BtnSelectBroken.IsEnabled = _brokenIds.Count > 0;
    }

    private void BtnSelectBroken_Click(object sender, RoutedEventArgs e)
    {
        _selectCallback(_brokenIds.Distinct().ToList());
        Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
