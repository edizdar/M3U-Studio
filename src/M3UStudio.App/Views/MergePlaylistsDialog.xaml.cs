using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using M3UStudio.App.Helpers;
using M3UStudio.Core.IO;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App.Views;

public partial class MergePlaylistsDialog : Window
{
    private readonly ObservableCollection<string> _files = new();
    private readonly bool _hasCurrentChannels;

    public List<ChannelItem> MergedChannels { get; } = new();
    public bool AppendToCurrent { get; private set; }
    public int SkippedDuplicates { get; private set; }
    public int FileCount => _files.Count;

    public MergePlaylistsDialog(bool hasCurrentChannels, IEnumerable<string>? existingUrls = null)
    {
        InitializeComponent();
        _hasCurrentChannels = hasCurrentChannels;
        _existingUrls = existingUrls != null
            ? new HashSet<string>(existingUrls.Select(DuplicateFinderService.NormalizeUrl), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        LstFiles.ItemsSource = _files;
        ChkAppendCurrent.IsEnabled = hasCurrentChannels;
        ChkAppendCurrent.IsChecked = hasCurrentChannels;

        ApplyLocalization();
        UpdateCountLabel();
    }

    private readonly HashSet<string> _existingUrls;

    private void ApplyLocalization()
    {
        bool en = LocalizationManager.IsEnglish;
        Title = en ? "Merge Playlists — M3U Studio Pro" : "Oynatma Listelerini Birleştir — M3U Studio Pro";
        LblHeader.Text = en
            ? "Add the M3U, M3U8, Enigma2 (.tv) or TXT files you want to merge and adjust their order."
            : "Birleştirmek istediğiniz M3U, M3U8, Enigma2 (.tv) veya TXT dosyalarını ekleyin ve sırasını ayarlayın.";
        BtnAddFiles.Content = en ? "+ Add Files" : "+ Dosya Ekle";
        BtnRemoveFile.Content = en ? "Remove" : "Listeden Kaldır";
        BtnMoveUp.Content = en ? "▲ Up" : "▲ Yukarı";
        BtnMoveDown.Content = en ? "▼ Down" : "▼ Aşağı";
        BtnClear.Content = en ? "Clear" : "Temizle";
        ChkAppendCurrent.Content = en
            ? "Append to currently open playlist (unchecked creates a new list)"
            : "Mevcut açık listenin sonuna ekle (işaretli değilse yeni liste oluşturur)";
        ChkSkipDuplicates.Content = en
            ? "Automatically skip duplicate stream URLs"
            : "Tekrar eden yayın linklerini (URL) otomatik atla";
        ChkUseFileNameAsGroup.Content = en
            ? "Use source file name as group for ungrouped channels"
            : "Grupsuz kanallara kaynak dosya adını grup olarak ata";
        BtnCancel.Content = en ? "Cancel" : "İptal";
        BtnMerge.Content = en ? "Merge Playlists" : "Listeleri Birleştir";
    }

    private void UpdateCountLabel()
    {
        LblCount.Text = LocalizationManager.T(
            $"{_files.Count} dosya seçili",
            $"{_files.Count} file(s) selected");
        BtnMerge.IsEnabled = _files.Count > 0;
    }

    private void BtnAddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = LocalizationManager.T(
                "Tüm Playlistler|*.m3u;*.m3u8;*.tv;*.txt|M3U / M3U8|*.m3u;*.m3u8|Enigma2 Bouquet|*.tv|Metin / SIPTV|*.txt|Tüm Dosyalar|*.*",
                "All Playlists|*.m3u;*.m3u8;*.tv;*.txt|M3U / M3U8|*.m3u;*.m3u8|Enigma2 Bouquet|*.tv|Text / SIPTV|*.txt|All Files|*.*"),
            Multiselect = true,
            Title = LocalizationManager.T("Birleştirilecek Playlistleri Seç", "Select Playlists to Merge")
        };

        if (dlg.ShowDialog() != true) return;

        foreach (string path in dlg.FileNames)
        {
            if (!_files.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)))
            {
                _files.Add(path);
            }
        }
        UpdateCountLabel();
    }

    private void BtnRemoveFile_Click(object sender, RoutedEventArgs e)
    {
        if (LstFiles.SelectedIndex < 0) return;
        _files.RemoveAt(LstFiles.SelectedIndex);
        UpdateCountLabel();
    }

    private void BtnMoveUp_Click(object sender, RoutedEventArgs e)
    {
        int idx = LstFiles.SelectedIndex;
        if (idx <= 0) return;
        _files.Move(idx, idx - 1);
        LstFiles.SelectedIndex = idx - 1;
    }

    private void BtnMoveDown_Click(object sender, RoutedEventArgs e)
    {
        int idx = LstFiles.SelectedIndex;
        if (idx < 0 || idx >= _files.Count - 1) return;
        _files.Move(idx, idx + 1);
        LstFiles.SelectedIndex = idx + 1;
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        _files.Clear();
        UpdateCountLabel();
    }

    private void BtnMerge_Click(object sender, RoutedEventArgs e)
    {
        if (_files.Count == 0) return;

        bool append = _hasCurrentChannels && ChkAppendCurrent.IsChecked == true;
        bool skipDupes = ChkSkipDuplicates.IsChecked == true;
        bool useFileAsGroup = ChkUseFileNameAsGroup.IsChecked == true;

        var seenUrls = append
            ? new HashSet<string>(_existingUrls, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var collected = new List<ChannelItem>();
        int skipped = 0;

        foreach (string file in _files)
        {
            try
            {
                var doc = PlaylistParser.ParseFile(file);
                string fallbackGroup = Path.GetFileNameWithoutExtension(file);

                foreach (var ch in doc.Channels)
                {
                    if (useFileAsGroup && string.IsNullOrWhiteSpace(ch.Group))
                    {
                        ch.Group = fallbackGroup;
                    }

                    if (skipDupes && !string.IsNullOrWhiteSpace(ch.Url))
                    {
                        string normalized = DuplicateFinderService.NormalizeUrl(ch.Url);
                        if (!seenUrls.Add(normalized))
                        {
                            skipped++;
                            continue;
                        }
                    }

                    collected.Add(ch);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    LocalizationManager.T(
                        $"Dosya okunamadı:\n{file}\n\n{ex.Message}",
                        $"Failed to read file:\n{file}\n\n{ex.Message}"),
                    LocalizationManager.T("Birleştirme Hatası", "Merge Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        if (collected.Count == 0)
        {
            MessageBox.Show(
                LocalizationManager.T(
                    "Birleştirilecek yeni kanal bulunamadı (dosyalar boş olabilir veya tümü tekrar olarak atlandı).",
                    "No new channels found to merge (files may be empty or all URLs were skipped as duplicates)."),
                LocalizationManager.T("Bilgi", "Information"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        MergedChannels.Clear();
        MergedChannels.AddRange(collected);
        AppendToCurrent = append;
        SkippedDuplicates = skipped;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
