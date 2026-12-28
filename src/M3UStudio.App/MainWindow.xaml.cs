using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using M3UStudio.App.Helpers;
using M3UStudio.App.Views;
using M3UStudio.Core.IO;
using M3UStudio.Core.Models;
using M3UStudio.Core.Services;

namespace M3UStudio.App;

public partial class MainWindow : Window
{
    private const string AllGroupsKey = "__ALL__";
    private const string UngroupedKey = "__UNGROUPED__";

    private sealed record GroupListEntry(string Key, string DisplayName, int TotalCount, int IncludedCount)
    {
        public string CountText => TotalCount == IncludedCount
            ? $"{TotalCount:N0}"
            : $"{IncludedCount:N0}/{TotalCount:N0}";
    }

    private PlaylistDocument _document = new();
    private readonly UndoRedoManager _undoRedo = new();
    private readonly BulkObservableCollection<ChannelItem> _visibleChannels = new();
    private readonly List<ChannelItem> _internalClipboard = new();
    private readonly DispatcherTimer _searchDebounceTimer;

    private string _selectedGroupKey = AllGroupsKey;
    private bool _hasActiveSort;
    private string? _activeSortPath;
    private ListSortDirection? _activeSortDirection;
    private bool _suppressSelectionUpdate;
    private bool _suppressGroupSelection;
    private bool _suppressQuickSortSync;
    private bool _groupsPanelVisible = true;
    private bool _detailsPanelVisible = true;
    private bool _userToggledDetailsPanel;
    private GridLength _lastLeftWidth = new(235);
    private GridLength _lastRightWidth = new(310);

    private Point _dragStartPoint;
    private bool _isDraggingRow;

    private CancellationTokenSource? _scanCts;
    private PauseGate? _scanPauseGate;
    private bool _isScanning;

    public MainWindow()
    {
        InitializeComponent();

        FitWindowToWorkArea();

        GridChannels.ItemsSource = _visibleChannels;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            ApplyFilters(preserveSelection: true);
        };

        _undoRedo.StateChanged += (_, _) => UpdateUndoRedoButtons();
        LocalizationManager.LanguageChanged += OnLanguageChanged;

        Closing += MainWindow_Closing;
        Loaded += MainWindow_Loaded;
        RefreshRecentMenu();
        ApplyLocalization();
        RefreshAllUi();
    }

    private void FitWindowToWorkArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0) return;

        Width = Math.Max(MinWidth, Math.Min(Width, workArea.Width * 0.94));
        Height = Math.Max(MinHeight, Math.Min(Height, workArea.Height * 0.92));

        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + (workArea.Height - Height) / 2;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await CheckForUpdatesSilentlyAsync();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscardIfDirty())
        {
            e.Cancel = true;
            return;
        }
        LocalizationManager.LanguageChanged -= OnLanguageChanged;
        _scanCts?.Cancel();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        ApplyLocalization();
        RefreshGroupsList();
        UpdateUndoRedoButtons();
        UpdateTitleAndStatus();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (!_userToggledDetailsPanel)
        {
            bool shouldShowDetails = ActualWidth >= 1060;
            if (shouldShowDetails != _detailsPanelVisible)
            {
                SetDetailsPanelVisible(shouldShowDetails);
            }
        }
    }

    private void SetGroupsPanelVisible(bool visible)
    {
        _groupsPanelVisible = visible;
        MiToggleGroupsPanel.IsChecked = visible;
        if (visible)
        {
            BorderLeftPanel.Visibility = Visibility.Visible;
            SplitterLeft.Visibility = Visibility.Visible;
            ColLeft.MinWidth = 160;
            ColLeft.Width = _lastLeftWidth.Value > 100 ? _lastLeftWidth : new GridLength(235);
            ColLeftSplitter.Width = new GridLength(5);
        }
        else
        {
            if (ColLeft.ActualWidth > 100) _lastLeftWidth = new GridLength(ColLeft.ActualWidth);
            BorderLeftPanel.Visibility = Visibility.Collapsed;
            SplitterLeft.Visibility = Visibility.Collapsed;
            ColLeft.MinWidth = 0;
            ColLeft.Width = new GridLength(0);
            ColLeftSplitter.Width = new GridLength(0);
        }
    }

    private void SetDetailsPanelVisible(bool visible)
    {
        _detailsPanelVisible = visible;
        MiToggleDetailsPanel.IsChecked = visible;
        if (visible)
        {
            BorderRightPanel.Visibility = Visibility.Visible;
            SplitterRight.Visibility = Visibility.Visible;
            ColRight.MinWidth = 240;
            ColRight.Width = _lastRightWidth.Value > 160 ? _lastRightWidth : new GridLength(310);
            ColRightSplitter.Width = new GridLength(5);
        }
        else
        {
            if (ColRight.ActualWidth > 160) _lastRightWidth = new GridLength(ColRight.ActualWidth);
            BorderRightPanel.Visibility = Visibility.Collapsed;
            SplitterRight.Visibility = Visibility.Collapsed;
            ColRight.MinWidth = 0;
            ColRight.Width = new GridLength(0);
            ColRightSplitter.Width = new GridLength(0);
        }
    }

    private void MenuToggleGroupsPanel_Click(object sender, RoutedEventArgs e)
        => SetGroupsPanelVisible(!_groupsPanelVisible);

    private void MenuToggleDetailsPanel_Click(object sender, RoutedEventArgs e)
    {
        _userToggledDetailsPanel = true;
        SetDetailsPanelVisible(!_detailsPanelVisible);
    }

    // -------------------------------------------------------------------------
    // Document Refresh & Filtering
    // -------------------------------------------------------------------------

    private void RefreshAllUi(IReadOnlyCollection<Guid>? selectIds = null)
    {
        _document.Reindex();
        RefreshGroupsList();
        RefreshGroupComboSuggestions();
        ApplyFilters(preserveSelection: selectIds == null, explicitSelectIds: selectIds);
        UpdateUndoRedoButtons();
        UpdateTitleAndStatus();
    }

    private void RefreshGroupsList()
    {
        _suppressGroupSelection = true;
        try
        {
            string groupFilter = TxtGroupSearch.Text.Trim();
            var entries = new List<GroupListEntry>
            {
                new(AllGroupsKey, "Tümü", _document.Channels.Count, _document.Channels.Count(c => c.IsIncluded))
            };

            int ungroupedTotal = 0;
            int ungroupedInc = 0;
            var groupOrder = new List<string>();
            var counts = new Dictionary<string, (int Total, int Included)>(StringComparer.Ordinal);

            foreach (var ch in _document.Channels)
            {
                string g = ch.Group.Trim();
                if (string.IsNullOrEmpty(g))
                {
                    ungroupedTotal++;
                    if (ch.IsIncluded) ungroupedInc++;
                    continue;
                }

                if (!counts.TryGetValue(g, out var tuple))
                {
                    groupOrder.Add(g);
                    counts[g] = (1, ch.IsIncluded ? 1 : 0);
                }
                else
                {
                    counts[g] = (tuple.Total + 1, tuple.Included + (ch.IsIncluded ? 1 : 0));
                }
            }

            if (ungroupedTotal > 0)
            {
                entries.Add(new GroupListEntry(UngroupedKey, "(Grupsuz)", ungroupedTotal, ungroupedInc));
            }

            foreach (string g in groupOrder)
            {
                if (!string.IsNullOrEmpty(groupFilter) &&
                    !g.Contains(groupFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var (t, inc) = counts[g];
                entries.Add(new GroupListEntry(g, g, t, inc));
            }

            LstGroups.ItemsSource = entries;
            var match = entries.FirstOrDefault(x => string.Equals(x.Key, _selectedGroupKey, StringComparison.Ordinal));
            if (match == null)
            {
                _selectedGroupKey = AllGroupsKey;
                match = entries[0];
            }
            LstGroups.SelectedItem = match;
        }
        finally
        {
            _suppressGroupSelection = false;
        }
    }

    private void RefreshGroupComboSuggestions()
    {
        var distinctGroups = _document.Channels
            .Select(c => c.Group.Trim())
            .Where(g => !string.IsNullOrEmpty(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
            .ToList();

        CmbDetGroup.ItemsSource = distinctGroups;
        CmbBulkGroup.ItemsSource = distinctGroups;
    }

    private void ApplyFilters(bool preserveSelection, IReadOnlyCollection<Guid>? explicitSelectIds = null)
    {
        var selectedIds = explicitSelectIds != null
            ? explicitSelectIds.ToHashSet()
            : preserveSelection
                ? GetSelectedChannels().Select(c => c.Id).ToHashSet()
                : new HashSet<Guid>();

        string search = TxtSearch.Text.Trim();
        string searchCol = (CmbSearchColumn.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";

        bool onlyIncluded = RbIncluded.IsChecked == true;
        bool onlyOnline = RbOnline.IsChecked == true;
        bool onlyOffline = RbOffline.IsChecked == true;

        var filtered = new List<ChannelItem>(_document.Channels.Count);
        foreach (var ch in _document.Channels)
        {
            if (_selectedGroupKey == UngroupedKey)
            {
                if (!string.IsNullOrWhiteSpace(ch.Group)) continue;
            }
            else if (_selectedGroupKey != AllGroupsKey)
            {
                if (!string.Equals(ch.Group.Trim(), _selectedGroupKey, StringComparison.Ordinal)) continue;
            }

            if (onlyIncluded && !ch.IsIncluded) continue;
            if (onlyOnline && ch.LinkStatus != LinkCheckStatus.Online) continue;
            if (onlyOffline && ch.LinkStatus is not (LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error)) continue;

            if (!string.IsNullOrEmpty(search) && !MatchesSearch(ch, search, searchCol)) continue;

            filtered.Add(ch);
        }

        _suppressSelectionUpdate = true;
        try
        {
            if (_activeSortPath != null && _activeSortDirection != null)
            {
                ApplyCurrentSort(filtered);
                _hasActiveSort = true;
                BtnCommitSort.Visibility = Visibility.Visible;
                BtnClearSort.Visibility = Visibility.Visible;
                foreach (var col in GridChannels.Columns)
                {
                    col.SortDirection = string.Equals(col.SortMemberPath, _activeSortPath, StringComparison.Ordinal)
                        ? _activeSortDirection
                        : null;
                }
            }
            else
            {
                _hasActiveSort = false;
                BtnCommitSort.Visibility = Visibility.Collapsed;
                BtnClearSort.Visibility = Visibility.Collapsed;
                foreach (var col in GridChannels.Columns)
                {
                    col.SortDirection = null;
                }
            }

            SyncQuickSortCombo();
            _visibleChannels.ReplaceAll(filtered);

            if (selectedIds.Count > 0)
            {
                GridChannels.SelectedItems.Clear();
                foreach (var ch in _visibleChannels)
                {
                    if (selectedIds.Contains(ch.Id))
                    {
                        GridChannels.SelectedItems.Add(ch);
                    }
                }
            }
        }
        finally
        {
            _suppressSelectionUpdate = false;
        }

        UpdateDetailsPanel();
        UpdateTitleAndStatus();
    }

    private static bool MatchesSearch(ChannelItem ch, string search, string col)
    {
        return col switch
        {
            "Name" => ch.Name.Contains(search, StringComparison.OrdinalIgnoreCase),
            "Group" => ch.Group.Contains(search, StringComparison.OrdinalIgnoreCase),
            "Url" => ch.Url.Contains(search, StringComparison.OrdinalIgnoreCase),
            "TvgId" => ch.TvgId.Contains(search, StringComparison.OrdinalIgnoreCase),
            "Status" => ch.LinkStatusText.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                        ch.StatusDetail.Contains(search, StringComparison.OrdinalIgnoreCase),
            _ => ch.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                 ch.Group.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                 ch.Url.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                 ch.TvgId.Contains(search, StringComparison.OrdinalIgnoreCase)
        };
    }

    private void UpdateTitleAndStatus()
    {
        string fileLabel = string.IsNullOrEmpty(_document.FilePath)
            ? LocalizationManager.T("Yeni Liste", "New Playlist")
            : Path.GetFileName(_document.FilePath);
        string dirty = _document.IsDirty ? " *" : string.Empty;
        Title = $"M3U Studio Pro v{UpdateCheckerService.CurrentVersionText} — {fileLabel}{dirty}";

        int total = _document.Channels.Count;
        int visible = _visibleChannels.Count;
        int selected = GridChannels.SelectedItems.Count;
        int included = _document.Channels.Count(c => c.IsIncluded);
        int online = _document.Channels.Count(c => c.LinkStatus == LinkCheckStatus.Online);
        int offline = _document.Channels.Count(c => c.LinkStatus is LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error);

        LblStatusBar.Text = LocalizationManager.T(
            $"Toplam: {total:N0} | Görünen: {visible:N0} | Seçili: {selected:N0} | Dahil: {included:N0} | Çevrimiçi: {online:N0} | Çevrimdışı: {offline:N0} | {_document.DetectedEncoding}",
            $"Total: {total:N0} | Visible: {visible:N0} | Selected: {selected:N0} | Included: {included:N0} | Online: {online:N0} | Offline: {offline:N0} | {_document.DetectedEncoding}");

        BtnDeleteOfflineToolbar.IsEnabled = offline > 0;
        BtnDeleteOfflineToolbar.ToolTip = offline > 0
            ? LocalizationManager.T(
                $"Tüm Çevrimdışı, Zaman Aşımı ve Hatalı kanalları toplu sil ({offline:N0} kanal)",
                $"Delete all Offline, Timeout and Error channels ({offline:N0})")
            : LocalizationManager.T("Silinecek çevrimdışı/hatalı kanal yok", "No offline/error channels to delete");
        BtnDeleteOfflineQuick.Content = LocalizationManager.T($"Açılmayanları Sil ({offline:N0})", $"Delete Offline ({offline:N0})");
        BtnDeleteOfflineQuick.Visibility = offline > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateUndoRedoButtons()
    {
        BtnUndo.IsEnabled = _undoRedo.CanUndo;
        BtnRedo.IsEnabled = _undoRedo.CanRedo;
        BtnUndo.ToolTip = _undoRedo.CanUndo ? $"Geri Al: {_undoRedo.UndoDescription} (Ctrl+Z)" : "Geri Al (Ctrl+Z)";
        BtnRedo.ToolTip = _undoRedo.CanRedo ? $"İleri Al: {_undoRedo.RedoDescription} (Ctrl+Y)" : "İleri Al (Ctrl+Y)";
        MiUndo.IsEnabled = _undoRedo.CanUndo;
        MiRedo.IsEnabled = _undoRedo.CanRedo;
        MiUndo.Header = _undoRedo.CanUndo ? $"Geri Al ({_undoRedo.UndoDescription})" : "Geri Al";
        MiRedo.Header = _undoRedo.CanRedo ? $"İleri Al ({_undoRedo.RedoDescription})" : "İleri Al";
    }

    private List<ChannelItem> GetSelectedChannels()
        => GridChannels.SelectedItems.Cast<ChannelItem>().ToList();

    private void MarkDirty() => _document.IsDirty = true;

    private bool ConfirmDiscardIfDirty()
    {
        if (!_document.IsDirty) return true;
        var res = MessageBox.Show(
            "Kaydedilmemiş değişiklikler var. Kaydetmek istiyor musunuz?",
            "M3U Studio Pro",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Cancel) return false;
        if (res == MessageBoxResult.Yes) return SaveDocument(forceSaveAs: false);
        return true;
    }

    // -------------------------------------------------------------------------
    // File Open / Save / Import / Export
    // -------------------------------------------------------------------------

    private void LoadFile(string path)
    {
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var doc = PlaylistParser.ParseFile(path);
            _document = doc;
            _undoRedo.Clear();
            _selectedGroupKey = AllGroupsKey;
            _activeSortPath = null;
            _activeSortDirection = null;
            AppSettingsService.AddRecentFile(App.Settings, path);
            AppSettingsService.Save(App.Settings);
            RefreshRecentMenu();
            RefreshAllUi();

            if (doc.Issues.Count > 0)
            {
                LblStatusBar.Text += $"   |   Uyarı: {doc.Issues.Count} (Sağlık Raporu'na bakın)";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dosya okunamadı:\n{ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void ImportFile(string path)
    {
        try
        {
            var imported = PlaylistParser.ParseFile(path);
            if (imported.Channels.Count == 0)
            {
                MessageBox.Show("İçe aktarılacak kanal bulunamadı.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var cmd = new InsertChannelsCommand(
                _document.Channels,
                imported.Channels,
                _document.Channels.Count,
                $"İçe Aktar ({imported.Channels.Count} kanal)");
            _undoRedo.Execute(cmd);
            MarkDirty();
            RefreshAllUi(imported.Channels.Select(c => c.Id).ToList());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dosya içe aktarılamadı:\n{ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool SaveDocument(bool forceSaveAs, bool onlyIncluded = false)
    {
        string? targetPath = _document.FilePath;
        if (forceSaveAs || string.IsNullOrWhiteSpace(targetPath))
        {
            var dlg = new SaveFileDialog
            {
                Filter = "M3U8 Playlist (UTF-8)|*.m3u8|M3U Playlist|*.m3u|Enigma2 Userbouquet|*.tv|SIPTV / Metin Dosyası|*.txt",
                FileName = string.IsNullOrWhiteSpace(targetPath) ? "playlist.m3u" : Path.GetFileName(targetPath)
            };
            if (dlg.ShowDialog() != true) return false;
            targetPath = dlg.FileName;
        }

        try
        {
            PlaylistWriter.WriteFile(
                _document,
                targetPath,
                onlyIncluded: onlyIncluded,
                writeUtf8Bom: App.Settings.SaveUtf8Bom,
                createBackup: App.Settings.CreateBackupOnSave);

            if (!onlyIncluded)
            {
                _document.FilePath = targetPath;
                _document.IsDirty = false;
                AppSettingsService.AddRecentFile(App.Settings, targetPath);
                AppSettingsService.Save(App.Settings);
                RefreshRecentMenu();
            }

            UpdateTitleAndStatus();
            MessageBox.Show($"Liste başarıyla kaydedildi:\n{targetPath}", "Kaydedildi", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dosya kaydedilemedi:\n{ex.Message}", "Kayıt Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void RefreshRecentMenu()
    {
        MenuRecent.Items.Clear();
        if (App.Settings.RecentFiles.Count == 0)
        {
            MenuRecent.Items.Add(new MenuItem { Header = "(Son dosya yok)", IsEnabled = false });
            return;
        }

        foreach (string path in App.Settings.RecentFiles)
        {
            var mi = new MenuItem { Header = path, Tag = path };
            mi.Click += (_, _) =>
            {
                if (!File.Exists(path))
                {
                    MessageBox.Show("Dosya artık mevcut değil.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (ConfirmDiscardIfDirty()) LoadFile(path);
            };
            MenuRecent.Items.Add(mi);
        }
    }

    // -------------------------------------------------------------------------
    // Drag & Drop
    // -------------------------------------------------------------------------

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        if (_document.Channels.Count == 0)
        {
            LoadFile(files[0]);
            for (int i = 1; i < files.Length; i++) ImportFile(files[i]);
        }
        else
        {
            var choice = MessageBox.Show(
                "Bırakılan dosya mevcut listeye eklensin mi?\n(Evet: İçe Aktar / Birleştir | Hayır: Yeni Liste Olarak Aç)",
                "Dosya Bırakıldı",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (choice == MessageBoxResult.Yes)
            {
                foreach (string f in files) ImportFile(f);
            }
            else if (choice == MessageBoxResult.No && ConfirmDiscardIfDirty())
            {
                LoadFile(files[0]);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Sorting (Fast + Preserves Selection by Guid)
    // -------------------------------------------------------------------------

    private void GridChannels_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        _activeSortPath = e.Column.SortMemberPath;
        _activeSortDirection = direction;

        ApplyFilters(preserveSelection: App.Settings.KeepSelectionAfterSort);
    }

    private void ApplyCurrentSort(List<ChannelItem> items)
    {
        if (string.IsNullOrEmpty(_activeSortPath) || _activeSortDirection == null) return;
        var direction = _activeSortDirection.Value;

        IEnumerable<ChannelItem> sorted = (_activeSortPath, direction) switch
        {
            ("OrderIndex", ListSortDirection.Ascending) => items.OrderBy(c => c.OrderIndex),
            ("OrderIndex", ListSortDirection.Descending) => items.OrderByDescending(c => c.OrderIndex),
            ("IsIncluded", ListSortDirection.Ascending) => items.OrderBy(c => c.IsIncluded),
            ("IsIncluded", ListSortDirection.Descending) => items.OrderByDescending(c => c.IsIncluded),
            ("Name", ListSortDirection.Ascending) => items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
            ("Name", ListSortDirection.Descending) => items.OrderByDescending(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
            ("Group", ListSortDirection.Ascending) => items.OrderBy(c => c.Group, StringComparer.CurrentCultureIgnoreCase),
            ("Group", ListSortDirection.Descending) => items.OrderByDescending(c => c.Group, StringComparer.CurrentCultureIgnoreCase),
            ("Url", ListSortDirection.Ascending) => items.OrderBy(c => c.Url, StringComparer.OrdinalIgnoreCase),
            ("Url", ListSortDirection.Descending) => items.OrderByDescending(c => c.Url, StringComparer.OrdinalIgnoreCase),
            ("LinkStatus", ListSortDirection.Ascending) => items.OrderBy(c => c.LinkStatus),
            ("LinkStatus", ListSortDirection.Descending) => items.OrderByDescending(c => c.LinkStatus),
            ("LatencyMs", ListSortDirection.Ascending) => items.OrderBy(c => c.LatencyMs ?? int.MaxValue),
            ("LatencyMs", ListSortDirection.Descending) => items.OrderByDescending(c => c.LatencyMs ?? -1),
            ("TvgId", ListSortDirection.Ascending) => items.OrderBy(c => c.TvgId, StringComparer.OrdinalIgnoreCase),
            ("TvgId", ListSortDirection.Descending) => items.OrderByDescending(c => c.TvgId, StringComparer.OrdinalIgnoreCase),
            _ => items
        };

        var ordered = sorted.ToList();
        items.Clear();
        items.AddRange(ordered);
    }

    private void BtnCommitSort_Click(object sender, RoutedEventArgs e)
    {
        if (!_hasActiveSort) return;

        var newOrder = ChannelOrderHelper.CommitVisibleOrder(_document.Channels, _visibleChannels);
        var selectedIds = GetSelectedChannels().Select(c => c.Id).ToList();
        _activeSortPath = null;
        _activeSortDirection = null;
        _undoRedo.Execute(new ReorderChannelsCommand(_document.Channels, newOrder, "Sıralamayı Kalıcı Yap"));
        MarkDirty();
        RefreshAllUi(selectedIds);
    }

    private void BtnClearSort_Click(object sender, RoutedEventArgs e)
    {
        _activeSortPath = null;
        _activeSortDirection = null;
        ApplyFilters(preserveSelection: true);
    }

    private void CmbQuickSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressQuickSortSync) return;
        if (CmbQuickSort.SelectedItem is not ComboBoxItem item) return;
        string tag = item.Tag?.ToString() ?? "Default";

        switch (tag)
        {
            case "Name_Asc":
                _activeSortPath = "Name";
                _activeSortDirection = ListSortDirection.Ascending;
                break;
            case "Name_Desc":
                _activeSortPath = "Name";
                _activeSortDirection = ListSortDirection.Descending;
                break;
            case "Group_Asc":
                _activeSortPath = "Group";
                _activeSortDirection = ListSortDirection.Ascending;
                break;
            case "Group_Desc":
                _activeSortPath = "Group";
                _activeSortDirection = ListSortDirection.Descending;
                break;
            case "LinkStatus_Asc":
                _activeSortPath = "LinkStatus";
                _activeSortDirection = ListSortDirection.Ascending;
                break;
            case "LatencyMs_Asc":
                _activeSortPath = "LatencyMs";
                _activeSortDirection = ListSortDirection.Ascending;
                break;
            default:
                _activeSortPath = null;
                _activeSortDirection = null;
                break;
        }

        ApplyFilters(preserveSelection: App.Settings.KeepSelectionAfterSort);
    }

    private void SyncQuickSortCombo()
    {
        string targetTag = (_activeSortPath, _activeSortDirection) switch
        {
            ("Name", ListSortDirection.Ascending) => "Name_Asc",
            ("Name", ListSortDirection.Descending) => "Name_Desc",
            ("Group", ListSortDirection.Ascending) => "Group_Asc",
            ("Group", ListSortDirection.Descending) => "Group_Desc",
            ("LinkStatus", ListSortDirection.Ascending) => "LinkStatus_Asc",
            ("LatencyMs", ListSortDirection.Ascending) => "LatencyMs_Asc",
            (null, _) => "Default",
            _ => string.Empty
        };

        _suppressQuickSortSync = true;
        try
        {
            if (string.IsNullOrEmpty(targetTag))
            {
                CmbQuickSort.SelectedIndex = -1;
                return;
            }
            foreach (var obj in CmbQuickSort.Items)
            {
                if (obj is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), targetTag, StringComparison.Ordinal))
                {
                    CmbQuickSort.SelectedItem = cbi;
                    break;
                }
            }
        }
        finally
        {
            _suppressQuickSortSync = false;
        }
    }

    // -------------------------------------------------------------------------
    // Details & Bulk Edit Sidebar
    // -------------------------------------------------------------------------

    private void GridChannels_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionUpdate) return;
        UpdateDetailsPanel();
        UpdateTitleAndStatus();
    }

    private void UpdateDetailsPanel()
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0)
        {
            PanelEmptyDetails.Visibility = Visibility.Visible;
            PanelSingleDetails.Visibility = Visibility.Collapsed;
            PanelBulkDetails.Visibility = Visibility.Collapsed;
            return;
        }

        if (selected.Count == 1)
        {
            PanelEmptyDetails.Visibility = Visibility.Collapsed;
            PanelBulkDetails.Visibility = Visibility.Collapsed;
            PanelSingleDetails.Visibility = Visibility.Visible;
            LoadSingleDetails(selected[0]);
            return;
        }

        PanelEmptyDetails.Visibility = Visibility.Collapsed;
        PanelSingleDetails.Visibility = Visibility.Collapsed;
        PanelBulkDetails.Visibility = Visibility.Visible;
        LblBulkHeader.Text = $"Toplu Düzenleme ({selected.Count:N0} kanal seçili)";
    }

    private void LoadSingleDetails(ChannelItem ch)
    {
        ChkDetIncluded.IsChecked = ch.IsIncluded;
        TxtDetName.Text = ch.Name;
        CmbDetGroup.Text = ch.Group;
        TxtDetUrl.Text = ch.Url;
        TxtDetTvgId.Text = ch.TvgId;
        TxtDetTvgName.Text = ch.TvgName;
        TxtDetTvgLogo.Text = ch.TvgLogo;
        TxtDetTvgLogoSmall.Text = ch.TvgLogoSmall;
        TxtDetParentCode.Text = ch.ParentCode;
        TxtDetAudioTrack.Text = ch.AudioTrack;
        TxtDetTvgRec.Text = ch.TvgRec;
        TxtDetDuration.Text = ch.Duration;
        TxtDetE2Ref.Text = ch.E2Reference;

        string ms = ch.LatencyMs.HasValue ? $" ({ch.LatencyMs.Value} ms)" : string.Empty;
        string detail = string.IsNullOrWhiteSpace(ch.StatusDetail) ? string.Empty : $" - {ch.StatusDetail}";
        LblDetailStatus.Text = $"Durum: {ch.LinkStatusText}{ms}{detail}";

        LoadLogoPreview(ch.TvgLogo);
    }

    private void LoadLogoPreview(string logoUrl)
    {
        ImgLogoPreview.Source = null;
        if (string.IsNullOrWhiteSpace(logoUrl) ||
            !Uri.TryCreate(logoUrl.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.DecodePixelWidth = 64;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            ImgLogoPreview.Source = bmp;
        }
        catch
        {
            ImgLogoPreview.Source = null;
        }
    }

    private void BtnResetDetails_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 1) LoadSingleDetails(selected[0]);
    }

    private void BtnApplyDetails_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedChannels();
        if (selected.Count != 1) return;

        var ch = selected[0];
        var before = ChannelSnapshot.From(ch);
        var after = new ChannelSnapshot(
            ChkDetIncluded.IsChecked == true,
            TxtDetName.Text.Trim(),
            CmbDetGroup.Text.Trim(),
            TxtDetUrl.Text.Trim(),
            TxtDetTvgId.Text.Trim(),
            TxtDetTvgName.Text.Trim(),
            TxtDetTvgLogo.Text.Trim(),
            TxtDetTvgLogoSmall.Text.Trim(),
            TxtDetParentCode.Text.Trim(),
            TxtDetAudioTrack.Text.Trim(),
            TxtDetTvgRec.Text.Trim(),
            string.IsNullOrWhiteSpace(TxtDetDuration.Text) ? "-1" : TxtDetDuration.Text.Trim(),
            string.IsNullOrWhiteSpace(TxtDetE2Ref.Text) ? "4097:0:1:0:0:0:0:0:0:0:" : TxtDetE2Ref.Text.Trim());

        if (before == after) return;

        _undoRedo.Execute(new EditChannelsCommand(new[] { (ch, before, after) }, $"Kanal Düzenle: {after.Name}"));
        MarkDirty();
        RefreshAllUi(new[] { ch.Id });
    }

    private void BtnApplyBulk_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedChannels();
        if (selected.Count <= 1) return;

        bool chGroup = ChkBulkGroup.IsChecked == true;
        bool chInc = ChkBulkIncluded.IsChecked == true;
        bool chLogo = ChkBulkTvgLogo.IsChecked == true;
        bool chParent = ChkBulkParentCode.IsChecked == true;
        bool chAudio = ChkBulkAudioTrack.IsChecked == true;
        bool chE2 = ChkBulkE2Ref.IsChecked == true;

        if (!chGroup && !chInc && !chLogo && !chParent && !chAudio && !chE2)
        {
            MessageBox.Show("En az bir değişiklik alanı işaretleyin.", "Toplu Düzenleme", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string newGroup = CmbBulkGroup.Text.Trim();
        bool newInc = ChkBulkIncludedVal.IsChecked == true;
        string newLogo = TxtBulkTvgLogo.Text.Trim();
        string newParent = TxtBulkParentCode.Text.Trim();
        string newAudio = TxtBulkAudioTrack.Text.Trim();
        string newE2 = TxtBulkE2Ref.Text.Trim();

        var changes = new List<(ChannelItem, ChannelSnapshot, ChannelSnapshot)>(selected.Count);
        foreach (var ch in selected)
        {
            var before = ChannelSnapshot.From(ch);
            var after = before with
            {
                Group = chGroup ? newGroup : before.Group,
                IsIncluded = chInc ? newInc : before.IsIncluded,
                TvgLogo = chLogo ? newLogo : before.TvgLogo,
                ParentCode = chParent ? newParent : before.ParentCode,
                AudioTrack = chAudio ? newAudio : before.AudioTrack,
                E2Reference = chE2 ? newE2 : before.E2Reference
            };
            if (before != after)
            {
                changes.Add((ch, before, after));
            }
        }

        if (changes.Count == 0) return;
        _undoRedo.Execute(new EditChannelsCommand(changes, $"Toplu Düzenle ({changes.Count} kanal)"));
        MarkDirty();
        RefreshAllUi(selected.Select(c => c.Id).ToList());
    }

    // -------------------------------------------------------------------------
    // Group Management
    // -------------------------------------------------------------------------

    private string? GetSelectedRealGroupName()
    {
        if (LstGroups.SelectedItem is not GroupListEntry entry) return null;
        if (entry.Key == AllGroupsKey || entry.Key == UngroupedKey) return null;
        return entry.Key;
    }

    private void LstGroups_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressGroupSelection) return;
        if (LstGroups.SelectedItem is GroupListEntry entry)
        {
            _selectedGroupKey = entry.Key;
            ApplyFilters(preserveSelection: false);
        }
    }

    private void TxtGroupSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshGroupsList();

    private void GroupRename_Click(object sender, RoutedEventArgs e)
    {
        string? group = GetSelectedRealGroupName();
        if (group == null) return;

        var prompt = new InputPromptDialog("Grubu Yeniden Adlandır", $"'{group}' grubunun yeni adı:", group) { Owner = this };
        if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.ValueText)) return;
        string newName = prompt.ValueText;
        if (string.Equals(group, newName, StringComparison.Ordinal)) return;

        var changes = new List<(ChannelItem, ChannelSnapshot, ChannelSnapshot)>();
        foreach (var ch in _document.Channels.Where(c => string.Equals(c.Group.Trim(), group, StringComparison.Ordinal)))
        {
            var before = ChannelSnapshot.From(ch);
            changes.Add((ch, before, before with { Group = newName }));
        }

        if (changes.Count > 0)
        {
            _undoRedo.Execute(new EditChannelsCommand(changes, $"Grup Adı: {group} -> {newName}"));
            _selectedGroupKey = newName;
            MarkDirty();
            RefreshAllUi();
        }
    }

    private void GroupMerge_Click(object sender, RoutedEventArgs e)
    {
        string? source = GetSelectedRealGroupName();
        if (source == null) return;

        var others = _document.Channels
            .Select(c => c.Group.Trim())
            .Where(g => !string.IsNullOrEmpty(g) && !string.Equals(g, source, StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g)
            .ToList();

        var prompt = new InputPromptDialog("Grubu Birleştir", $"'{source}' grubundaki kanallar hangi hedef gruba taşınsın?", others.FirstOrDefault() ?? "", others) { Owner = this };
        if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.ValueText)) return;
        string target = prompt.ValueText;

        var changes = new List<(ChannelItem, ChannelSnapshot, ChannelSnapshot)>();
        foreach (var ch in _document.Channels.Where(c => string.Equals(c.Group.Trim(), source, StringComparison.Ordinal)))
        {
            var before = ChannelSnapshot.From(ch);
            changes.Add((ch, before, before with { Group = target }));
        }

        if (changes.Count > 0)
        {
            _undoRedo.Execute(new EditChannelsCommand(changes, $"Grup Birleştir: {source} -> {target}"));
            _selectedGroupKey = target;
            MarkDirty();
            RefreshAllUi();
        }
    }

    private void GroupInclude_Click(object sender, RoutedEventArgs e) => SetGroupIncluded(true);
    private void GroupExclude_Click(object sender, RoutedEventArgs e) => SetGroupIncluded(false);

    private void SetGroupIncluded(bool included)
    {
        if (LstGroups.SelectedItem is not GroupListEntry entry) return;

        IEnumerable<ChannelItem> targets = entry.Key switch
        {
            AllGroupsKey => _document.Channels,
            UngroupedKey => _document.Channels.Where(c => string.IsNullOrWhiteSpace(c.Group)),
            _ => _document.Channels.Where(c => string.Equals(c.Group.Trim(), entry.Key, StringComparison.Ordinal))
        };

        var changes = new List<(ChannelItem, ChannelSnapshot, ChannelSnapshot)>();
        foreach (var ch in targets)
        {
            if (ch.IsIncluded == included) continue;
            var before = ChannelSnapshot.From(ch);
            changes.Add((ch, before, before with { IsIncluded = included }));
        }

        if (changes.Count > 0)
        {
            _undoRedo.Execute(new EditChannelsCommand(changes, included ? "Grubu Dahil Et" : "Grubu Hariç Tut"));
            MarkDirty();
            RefreshAllUi();
        }
    }

    private void GroupMoveUp_Click(object sender, RoutedEventArgs e) => MoveGroup(-1);
    private void GroupMoveDown_Click(object sender, RoutedEventArgs e) => MoveGroup(1);

    private void MoveGroup(int delta)
    {
        string? group = GetSelectedRealGroupName();
        if (group == null) return;

        var groupOrder = _document.Channels
            .Select(c => c.Group.Trim())
            .Where(g => !string.IsNullOrEmpty(g))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        int idx = groupOrder.IndexOf(group);
        int targetIdx = idx + delta;
        if (idx < 0 || targetIdx < 0 || targetIdx >= groupOrder.Count) return;

        (groupOrder[idx], groupOrder[targetIdx]) = (groupOrder[targetIdx], groupOrder[idx]);

        var grouped = _document.Channels
            .Where(c => !string.IsNullOrWhiteSpace(c.Group))
            .GroupBy(c => c.Group.Trim(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var newOrder = new List<ChannelItem>(_document.Channels.Count);
        foreach (string g in groupOrder)
        {
            if (grouped.TryGetValue(g, out var list)) newOrder.AddRange(list);
        }
        newOrder.AddRange(_document.Channels.Where(c => string.IsNullOrWhiteSpace(c.Group)));

        _undoRedo.Execute(new ReorderChannelsCommand(_document.Channels, newOrder, $"Grubu Taşı: {group}"));
        MarkDirty();
        RefreshAllUi();
    }

    private void GroupExport_Click(object sender, RoutedEventArgs e)
    {
        if (LstGroups.SelectedItem is not GroupListEntry entry) return;

        var channels = entry.Key switch
        {
            AllGroupsKey => _document.Channels.Where(c => c.IsIncluded).ToList(),
            UngroupedKey => _document.Channels.Where(c => string.IsNullOrWhiteSpace(c.Group)).ToList(),
            _ => _document.Channels.Where(c => string.Equals(c.Group.Trim(), entry.Key, StringComparison.Ordinal)).ToList()
        };

        if (channels.Count == 0) return;

        var dlg = new SaveFileDialog
        {
            Filter = "M3U Playlist|*.m3u|M3U8 Playlist|*.m3u8|Enigma2 Bouquet|*.tv",
            FileName = PlaylistWriter.SanitizeFileName(entry.DisplayName) + ".m3u"
        };
        if (dlg.ShowDialog() != true) return;

        var tempDoc = new PlaylistDocument
        {
            FilePath = dlg.FileName,
            HeaderLine = _document.HeaderLine,
            Channels = channels
        };
        PlaylistWriter.WriteFile(tempDoc, dlg.FileName, writeUtf8Bom: App.Settings.SaveUtf8Bom, createBackup: App.Settings.CreateBackupOnSave);
        MessageBox.Show($"{channels.Count:N0} kanal dışa aktarıldı.", "Dışa Aktar", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void GroupDelete_Click(object sender, RoutedEventArgs e)
    {
        string? group = GetSelectedRealGroupName();
        if (group == null) return;

        var ids = _document.Channels
            .Where(c => string.Equals(c.Group.Trim(), group, StringComparison.Ordinal))
            .Select(c => c.Id)
            .ToList();
        if (ids.Count == 0) return;

        if (MessageBox.Show(
                $"'{group}' grubundaki {ids.Count:N0} kanal silinecek. Devam edilsin mi?",
                "Grubu Sil",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        _undoRedo.Execute(new DeleteChannelsCommand(_document.Channels, ids, $"Grubu Sil: {group}"));
        _selectedGroupKey = AllGroupsKey;
        MarkDirty();
        RefreshAllUi();
    }

    // -------------------------------------------------------------------------
    // Search & Filter Controls
    // -------------------------------------------------------------------------

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) ApplyFilters(preserveSelection: true);
    }

    private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
    {
        TxtSearch.Clear();
        RbAll.IsChecked = true;
        CmbSearchColumn.SelectedIndex = 0;
        ApplyFilters(preserveSelection: true);
    }

    // -------------------------------------------------------------------------
    // Channel Edit Actions (Cut / Copy / Paste / Delete / Move / Add)
    // -------------------------------------------------------------------------

    private void CopySelectedToInternalClipboard()
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;
        _internalClipboard.Clear();
        foreach (var ch in selected)
        {
            _internalClipboard.Add(ch.Clone(newId: true));
        }
    }

    private void GridChannels_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsTextInputFocused()) return;

        if (e.Key == Key.Delete)
        {
            DeleteSelected();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            ClearSelection();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space)
        {
            ToggleSelectedIncluded();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
            switch (actualKey)
            {
                case Key.Up:
                    MoveSelectedChannels(ChannelMoveMode.Up);
                    e.Handled = true;
                    break;
                case Key.Down:
                    MoveSelectedChannels(ChannelMoveMode.Down);
                    e.Handled = true;
                    break;
                case Key.Home:
                    MoveSelectedChannels(ChannelMoveMode.Top);
                    e.Handled = true;
                    break;
                case Key.End:
                    MoveSelectedChannels(ChannelMoveMode.Bottom);
                    e.Handled = true;
                    break;
            }
        }
    }

    private void ClearSelection()
    {
        GridChannels.UnselectAll();
        UpdateDetailsPanel();
        UpdateTitleAndStatus();
    }

    private void ToggleSelectedIncluded()
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;
        bool targetState = !selected.All(c => c.IsIncluded);
        SetChannelsIncluded(selected, targetState, targetState ? "Seçilileri Dahil Et" : "Seçilileri Hariç Tut");
    }

    private void GridChannels_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(GridChannels);
        _isDraggingRow = false;
    }

    private void GridChannels_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDraggingRow) return;

        // Ignore drags starting on checkboxes, headers, scrollbars, or resize grips
        if (e.OriginalSource is DependencyObject dep)
        {
            if (FindParent<CheckBox>(dep) != null ||
                FindParent<System.Windows.Controls.Primitives.DataGridColumnHeader>(dep) != null ||
                FindParent<System.Windows.Controls.Primitives.ScrollBar>(dep) != null)
            {
                return;
            }
            if (FindParent<DataGridRow>(dep) == null) return;
        }

        Point current = e.GetPosition(GridChannels);
        Vector diff = _dragStartPoint - current;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var selectedIds = GetSelectedChannels().Select(c => c.Id).ToList();
        if (selectedIds.Count == 0) return;

        _isDraggingRow = true;
        try
        {
            var data = new DataObject("M3UStudioChannelIds", selectedIds);
            DragDrop.DoDragDrop(GridChannels, data, DragDropEffects.Move);
        }
        finally
        {
            _isDraggingRow = false;
        }
    }

    private void GridChannels_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent("M3UStudioChannelIds"))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void GridChannels_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("M3UStudioChannelIds")) return;
        e.Handled = true;

        if (e.Data.GetData("M3UStudioChannelIds") is not List<Guid> draggedIds || draggedIds.Count == 0) return;
        if (e.OriginalSource is not DependencyObject dep) return;
        var targetRow = FindParent<DataGridRow>(dep);
        if (targetRow?.Item is not ChannelItem targetItem) return;

        Point dropPos = e.GetPosition(targetRow);
        bool insertAfter = dropPos.Y >= targetRow.ActualHeight / 2.0;

        // If a column sort is active, commit it first so drag reordering works visibly
        var baseList = _hasActiveSort
            ? ChannelOrderHelper.CommitVisibleOrder(_document.Channels, _visibleChannels)
            : _document.Channels;

        var reordered = ChannelOrderHelper.MoveChannelsRelativeTo(baseList, draggedIds, targetItem.Id, insertAfter);
        if (reordered == null) return;

        _activeSortPath = null;
        _activeSortDirection = null;
        _undoRedo.Execute(new ReorderChannelsCommand(_document.Channels, reordered, "Sürükle-Bırak Sıralama"));
        MarkDirty();
        RefreshAllUi(draggedIds);
        ScrollFirstSelectedIntoView();
    }

    private void CutSelected()
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;
        var ids = selected.Select(c => c.Id).ToList();
        int anchorIndex = FindAnchorVisibleIndex(ids);

        CopySelectedToInternalClipboard();
        var cmd = new DeleteChannelsCommand(_document.Channels, ids, $"Kes ({selected.Count} kanal)");
        _undoRedo.Execute(cmd);
        MarkDirty();
        RefreshAndSelectNextAfterRemoval(anchorIndex);
    }

    private void PasteFromInternalClipboard()
    {
        if (_internalClipboard.Count == 0) return;

        int insertAt = _document.Channels.Count;
        var selected = GetSelectedChannels();
        if (selected.Count > 0)
        {
            int idx = _document.Channels.FindIndex(c => c.Id == selected[^1].Id);
            if (idx >= 0) insertAt = idx + 1;
        }

        var clones = _internalClipboard.Select(c =>
        {
            var copy = c.Clone(newId: true);
            if (_selectedGroupKey != AllGroupsKey && _selectedGroupKey != UngroupedKey && string.IsNullOrWhiteSpace(copy.Group))
            {
                copy.Group = _selectedGroupKey;
            }
            return copy;
        }).ToList();

        _undoRedo.Execute(new InsertChannelsCommand(_document.Channels, clones, insertAt, $"Yapıştır ({clones.Count} kanal)"));
        MarkDirty();
        RefreshAllUi(clones.Select(c => c.Id).ToList());
    }

    private void DeleteSelected()
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;

        var ids = selected.Select(c => c.Id).ToList();
        int anchorIndex = FindAnchorVisibleIndex(ids);
        var cmd = new DeleteChannelsCommand(_document.Channels, ids, $"Sil ({selected.Count} kanal)");
        if (!cmd.HasItems) return;

        _undoRedo.Execute(cmd);
        MarkDirty();
        RefreshAndSelectNextAfterRemoval(anchorIndex);
    }

    private int FindAnchorVisibleIndex(IReadOnlyCollection<Guid> ids)
    {
        var idSet = ids as HashSet<Guid> ?? ids.ToHashSet();
        for (int i = 0; i < _visibleChannels.Count; i++)
        {
            if (idSet.Contains(_visibleChannels[i].Id))
            {
                return i;
            }
        }
        return 0;
    }

    private void RefreshAndSelectNextAfterRemoval(int anchorIndex)
    {
        RefreshAllUi(Array.Empty<Guid>());
        if (_visibleChannels.Count == 0) return;

        int nextIdx = Math.Clamp(anchorIndex, 0, _visibleChannels.Count - 1);
        var nextItem = _visibleChannels[nextIdx];

        _suppressSelectionUpdate = true;
        try
        {
            GridChannels.SelectedItems.Clear();
            GridChannels.SelectedItem = nextItem;
            GridChannels.CurrentItem = nextItem;
        }
        finally
        {
            _suppressSelectionUpdate = false;
        }

        GridChannels.ScrollIntoView(nextItem);
        UpdateDetailsPanel();
        UpdateTitleAndStatus();

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (GridChannels.ItemContainerGenerator.ContainerFromItem(nextItem) is DataGridRow row)
            {
                row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
            else
            {
                GridChannels.Focus();
            }
        });
    }

    private void MoveSelectedChannels(ChannelMoveMode mode)
    {
        var selectedIds = GetSelectedChannels().Select(c => c.Id).ToHashSet();
        if (selectedIds.Count == 0) return;

        // Fix: if a column sort is active, commit visible order first so the move is immediately visible
        IReadOnlyList<ChannelItem> baseList = _hasActiveSort
            ? ChannelOrderHelper.CommitVisibleOrder(_document.Channels, _visibleChannels)
            : _document.Channels;

        var reordered = ChannelOrderHelper.MoveChannels(baseList, selectedIds, mode);
        if (reordered == null)
        {
            if (_hasActiveSort)
            {
                _activeSortPath = null;
                _activeSortDirection = null;
                _undoRedo.Execute(new ReorderChannelsCommand(_document.Channels, baseList.ToList(), "Sıralamayı Kalıcı Yap"));
                MarkDirty();
                RefreshAllUi(selectedIds);
            }
            return;
        }

        _activeSortPath = null;
        _activeSortDirection = null;
        _undoRedo.Execute(new ReorderChannelsCommand(_document.Channels, reordered, "Kanal Sırasını Değiştir"));
        MarkDirty();
        RefreshAllUi(selectedIds);
        ScrollFirstSelectedIntoView();
    }

    private void ScrollFirstSelectedIntoView()
    {
        if (GridChannels.SelectedItems.Count > 0 && GridChannels.SelectedItems[0] is ChannelItem first)
        {
            GridChannels.ScrollIntoView(first);
        }
    }

    private void SetSelectedIncluded(bool included)
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;
        SetChannelsIncluded(selected, included, included ? "Seçilileri Dahil Et" : "Seçilileri Hariç Tut");
    }

    private void SetChannelsIncluded(IReadOnlyList<ChannelItem> targets, bool included, string undoLabel)
    {
        if (targets.Count == 0) return;

        var changes = new List<(ChannelItem, ChannelSnapshot, ChannelSnapshot)>();
        foreach (var ch in targets)
        {
            if (ch.IsIncluded == included) continue;
            var before = ChannelSnapshot.From(ch);
            changes.Add((ch, before, before with { IsIncluded = included }));
        }

        if (changes.Count == 0) return;
        _undoRedo.Execute(new EditChannelsCommand(changes, undoLabel));
        MarkDirty();
        RefreshAllUi(GetSelectedChannels().Select(c => c.Id).ToList());
    }

    // -------------------------------------------------------------------------
    // Link Checker (Non-blocking with Pause/Resume/Stop)
    // -------------------------------------------------------------------------

    private async Task StartLinkCheckAsync(IReadOnlyList<ChannelItem> targets)
    {
        if (_isScanning)
        {
            MessageBox.Show("Zaten devam eden bir link taraması var.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (targets.Count == 0)
        {
            MessageBox.Show("Kontrol edilecek kanal bulunamadı.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _isScanning = true;
        _scanCts = new CancellationTokenSource();
        _scanPauseGate = new PauseGate();

        PanelScanProgress.Visibility = Visibility.Visible;
        PbScan.Maximum = targets.Count;
        PbScan.Value = 0;
        BtnPauseScan.Content = "Duraklat";
        LblScanText.Text = $"0 / {targets.Count:N0}";

        foreach (var ch in targets)
        {
            ch.LinkStatus = LinkCheckStatus.Checking;
            ch.LatencyMs = null;
            ch.StatusDetail = string.Empty;
        }

        var checker = new LinkCheckerService();
        var options = new LinkCheckOptions(
            App.Settings.LinkCheckConcurrency,
            App.Settings.LinkCheckTimeoutSeconds,
            App.Settings.IgnoreSslErrors,
            App.Settings.DefaultUserAgent);

        var progress = new Progress<LinkCheckProgress>(p =>
        {
            PbScan.Value = p.Completed;
            LblScanText.Text = $"{p.Completed:N0} / {p.Total:N0} (Açık: {p.Online:N0} | Kapalı: {p.Offline:N0} | {p.ChannelsPerSecond:F1}/sn)";
            UpdateTitleAndStatus();
        });

        try
        {
            await checker.CheckAsync(
                targets,
                options,
                result =>
                {
                    result.Item.LinkStatus = result.Status;
                    result.Item.HttpStatusCode = result.HttpStatusCode;
                    result.Item.LatencyMs = result.LatencyMs;
                    result.Item.StatusDetail = result.Detail;
                },
                progress,
                _scanPauseGate,
                _scanCts.Token);
        }
        catch (OperationCanceledException)
        {
            foreach (var ch in targets.Where(c => c.LinkStatus == LinkCheckStatus.Checking))
            {
                ch.LinkStatus = LinkCheckStatus.Unknown;
            }
        }
        finally
        {
            _isScanning = false;
            _scanCts?.Dispose();
            _scanCts = null;
            _scanPauseGate = null;
            PanelScanProgress.Visibility = Visibility.Collapsed;
            UpdateTitleAndStatus();
            if (GridChannels.SelectedItems.Count == 1)
            {
                LoadSingleDetails(GetSelectedChannels()[0]);
            }
        }
    }

    private void BtnPauseScan_Click(object sender, RoutedEventArgs e)
    {
        if (_scanPauseGate == null) return;
        if (_scanPauseGate.IsPaused)
        {
            _scanPauseGate.Resume();
            BtnPauseScan.Content = "Duraklat";
        }
        else
        {
            _scanPauseGate.Pause();
            BtnPauseScan.Content = "Devam Et";
        }
    }

    private void BtnStopScan_Click(object sender, RoutedEventArgs e) => _scanCts?.Cancel();

    // -------------------------------------------------------------------------
    // Command & Menu Handlers
    // -------------------------------------------------------------------------

    private void CmdNew_Executed(object sender, ExecutedRoutedEventArgs e) => MenuNew_Click(sender, e);
    private void CmdOpen_Executed(object sender, ExecutedRoutedEventArgs e) => MenuOpen_Click(sender, e);
    private void CmdSave_Executed(object sender, ExecutedRoutedEventArgs e) => MenuSave_Click(sender, e);
    private void CmdSaveAs_Executed(object sender, ExecutedRoutedEventArgs e) => MenuSaveAs_Click(sender, e);
    private void CmdUndo_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _undoRedo.CanUndo;
    private void CmdRedo_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _undoRedo.CanRedo;
    private void CmdUndo_Executed(object sender, ExecutedRoutedEventArgs e) => MenuUndo_Click(sender, e);
    private void CmdRedo_Executed(object sender, ExecutedRoutedEventArgs e) => MenuRedo_Click(sender, e);
    private void CmdFocusSearch_Executed(object sender, ExecutedRoutedEventArgs e) => TxtSearch.Focus();
    private void CmdFindReplace_Executed(object sender, ExecutedRoutedEventArgs e) => MenuFindReplace_Click(sender, e);
    private void CmdCut_Executed(object sender, ExecutedRoutedEventArgs e) { if (!IsTextInputFocused()) CutSelected(); }
    private void CmdCopy_Executed(object sender, ExecutedRoutedEventArgs e) { if (!IsTextInputFocused()) CopySelectedToInternalClipboard(); }
    private void CmdPaste_Executed(object sender, ExecutedRoutedEventArgs e) { if (!IsTextInputFocused()) PasteFromInternalClipboard(); }
    private void CmdDelete_Executed(object sender, ExecutedRoutedEventArgs e) { if (!IsTextInputFocused()) DeleteSelected(); }

    private static bool IsTextInputFocused() => Keyboard.FocusedElement is TextBox or PasswordBox;

    private void MenuNew_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardIfDirty()) return;
        _document = new PlaylistDocument();
        _undoRedo.Clear();
        _selectedGroupKey = AllGroupsKey;
        _activeSortPath = null;
        _activeSortDirection = null;
        RefreshAllUi();
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardIfDirty()) return;
        var dlg = new OpenFileDialog
        {
            Filter = "Tüm Playlistler|*.m3u;*.m3u8;*.tv;*.txt|M3U / M3U8|*.m3u;*.m3u8|Enigma2 Bouquet|*.tv|Metin / SIPTV|*.txt|Tüm Dosyalar|*.*",
            Title = "Playlist Dosyası Aç"
        };
        if (dlg.ShowDialog() == true)
        {
            LoadFile(dlg.FileName);
        }
    }

    private void MenuOpenUrl_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new UrlImportDialog(App.Settings.DefaultUserAgent) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.DownloadedDocument == null) return;

        if (dlg.AppendToCurrent && _document.Channels.Count > 0)
        {
            var incoming = dlg.DownloadedDocument.Channels;
            _undoRedo.Execute(new InsertChannelsCommand(_document.Channels, incoming, _document.Channels.Count, $"URL'den İçe Aktar ({incoming.Count} kanal)"));
            MarkDirty();
            RefreshAllUi(incoming.Select(c => c.Id).ToList());
        }
        else if (ConfirmDiscardIfDirty())
        {
            _document = dlg.DownloadedDocument;
            _document.IsDirty = true;
            _undoRedo.Clear();
            _selectedGroupKey = AllGroupsKey;
            _activeSortPath = null;
            _activeSortDirection = null;
            RefreshAllUi();
        }
    }

    private void MenuImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Tüm Playlistler|*.m3u;*.m3u8;*.tv;*.txt|Tüm Dosyalar|*.*",
            Multiselect = true,
            Title = "Mevcut Listeye İçe Aktar"
        };
        if (dlg.ShowDialog() == true)
        {
            foreach (string f in dlg.FileNames) ImportFile(f);
        }
    }

    private void MenuMergePlaylists_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new MergePlaylistsDialog(
            hasCurrentChannels: _document.Channels.Count > 0,
            existingUrls: _document.Channels.Select(c => c.Url))
        {
            Owner = this
        };

        if (dlg.ShowDialog() != true || dlg.MergedChannels.Count == 0) return;

        if (dlg.AppendToCurrent)
        {
            var cmd = new InsertChannelsCommand(
                _document.Channels,
                dlg.MergedChannels,
                _document.Channels.Count,
                LocalizationManager.T(
                    $"Listeleri Birleştir ({dlg.MergedChannels.Count} kanal)",
                    $"Merge Playlists ({dlg.MergedChannels.Count} channels)"));
            _undoRedo.Execute(cmd);
            MarkDirty();
            RefreshAllUi(dlg.MergedChannels.Select(c => c.Id).ToList());
        }
        else if (ConfirmDiscardIfDirty())
        {
            _document = new PlaylistDocument
            {
                Channels = dlg.MergedChannels.ToList(),
                IsDirty = true
            };
            _undoRedo.Clear();
            _selectedGroupKey = AllGroupsKey;
            _activeSortPath = null;
            _activeSortDirection = null;
            RefreshAllUi();
        }

        string skippedNote = dlg.SkippedDuplicates > 0
            ? LocalizationManager.T(
                $"\nAtlanan tekrar link sayısı: {dlg.SkippedDuplicates:N0}",
                $"\nSkipped duplicate URLs: {dlg.SkippedDuplicates:N0}")
            : string.Empty;

        MessageBox.Show(
            LocalizationManager.T(
                $"{dlg.FileCount} dosyadan {dlg.MergedChannels.Count:N0} kanal birleştirildi.{skippedNote}",
                $"Merged {dlg.MergedChannels.Count:N0} channels from {dlg.FileCount} file(s).{skippedNote}"),
            LocalizationManager.T("Birleştirme Tamamlandı", "Merge Completed"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void MenuSave_Click(object sender, RoutedEventArgs e) => SaveDocument(forceSaveAs: false);
    private void MenuSaveAs_Click(object sender, RoutedEventArgs e) => SaveDocument(forceSaveAs: true);
    private void MenuSaveIncluded_Click(object sender, RoutedEventArgs e) => SaveDocument(forceSaveAs: true, onlyIncluded: true);

    private void MenuSplitByGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_document.Channels.Count == 0) return;
        var dlg = new OpenFolderDialog { Title = "Grupların Kaydedileceği Klasörü Seçin" };
        if (dlg.ShowDialog() != true) return;

        int count = PlaylistWriter.ExportSplitByGroup(_document, dlg.FolderName, onlyIncluded: true, writeUtf8Bom: App.Settings.SaveUtf8Bom);
        MessageBox.Show($"{count} grup dosyası (.m3u) oluşturuldu:\n{dlg.FolderName}", "Gruplara Böl", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void MenuExit_Click(object sender, RoutedEventArgs e) => Close();

    private void MenuUndo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoRedo.Undo())
        {
            MarkDirty();
            RefreshAllUi();
        }
    }

    private void MenuRedo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoRedo.Redo())
        {
            MarkDirty();
            RefreshAllUi();
        }
    }

    private void MenuAddChannel_Click(object sender, RoutedEventArgs e)
    {
        var groups = _document.Channels.Select(c => c.Group.Trim()).Where(g => !string.IsNullOrEmpty(g)).Distinct().OrderBy(g => g).ToList();
        string? defaultGrp = GetSelectedRealGroupName();

        var dlg = new AddChannelDialog(groups, defaultGrp, newChannel =>
        {
            int insertIdx = _document.Channels.Count;
            var sel = GetSelectedChannels();
            if (sel.Count > 0)
            {
                int found = _document.Channels.FindIndex(c => c.Id == sel[^1].Id);
                if (found >= 0) insertIdx = found + 1;
            }
            _undoRedo.Execute(new InsertChannelsCommand(_document.Channels, new[] { newChannel }, insertIdx, $"Kanal Ekle: {newChannel.Name}"));
            MarkDirty();
            RefreshAllUi(new[] { newChannel.Id });
        }) { Owner = this };

        dlg.ShowDialog();
    }

    private void MenuCut_Click(object sender, RoutedEventArgs e) => CutSelected();
    private void MenuCopy_Click(object sender, RoutedEventArgs e) => CopySelectedToInternalClipboard();
    private void MenuPaste_Click(object sender, RoutedEventArgs e) => PasteFromInternalClipboard();
    private void MenuDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void MenuSelectAll_Click(object sender, RoutedEventArgs e) => GridChannels.SelectAll();
    private void MenuClearSelection_Click(object sender, RoutedEventArgs e) => ClearSelection();
    private void MenuIncludeAllVisible_Click(object sender, RoutedEventArgs e)
        => SetChannelsIncluded(_visibleChannels.ToList(), true, LocalizationManager.T("Görünenlerin Tümünü Dahil Et", "Include All Visible"));
    private void MenuExcludeAllVisible_Click(object sender, RoutedEventArgs e)
        => SetChannelsIncluded(_visibleChannels.ToList(), false, LocalizationManager.T("Görünenlerin Tümünü Hariç Tut", "Exclude All Visible"));

    private void MenuInvertSelection_Click(object sender, RoutedEventArgs e)
    {
        var current = GetSelectedChannels().Select(c => c.Id).ToHashSet();
        _suppressSelectionUpdate = true;
        try
        {
            GridChannels.SelectedItems.Clear();
            foreach (var ch in _visibleChannels)
            {
                if (!current.Contains(ch.Id))
                {
                    GridChannels.SelectedItems.Add(ch);
                }
            }
        }
        finally
        {
            _suppressSelectionUpdate = false;
        }
        UpdateDetailsPanel();
        UpdateTitleAndStatus();
    }

    private void MenuIncludeSelected_Click(object sender, RoutedEventArgs e) => SetSelectedIncluded(true);
    private void MenuExcludeSelected_Click(object sender, RoutedEventArgs e) => SetSelectedIncluded(false);
    private void MenuMoveUp_Click(object sender, RoutedEventArgs e) => MoveSelectedChannels(ChannelMoveMode.Up);
    private void MenuMoveDown_Click(object sender, RoutedEventArgs e) => MoveSelectedChannels(ChannelMoveMode.Down);
    private void MenuMoveTop_Click(object sender, RoutedEventArgs e) => MoveSelectedChannels(ChannelMoveMode.Top);
    private void MenuMoveBottom_Click(object sender, RoutedEventArgs e) => MoveSelectedChannels(ChannelMoveMode.Bottom);

    private void ContextAssignGroup_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;

        var groups = _document.Channels.Select(c => c.Group.Trim()).Where(g => !string.IsNullOrEmpty(g)).Distinct().OrderBy(g => g).ToList();
        var prompt = new InputPromptDialog("Gruba Ata", $"Seçili {selected.Count:N0} kanal hangi gruba atansın?", selected[0].Group, groups) { Owner = this };
        if (prompt.ShowDialog() != true) return;

        string targetGroup = prompt.ValueText;
        var changes = selected.Select(ch =>
        {
            var before = ChannelSnapshot.From(ch);
            return (ch, before, before with { Group = targetGroup });
        }).ToList();

        _undoRedo.Execute(new EditChannelsCommand(changes, $"Gruba Ata: {targetGroup}"));
        MarkDirty();
        RefreshAllUi(selected.Select(c => c.Id).ToList());
    }

    private void ContextCopyUrl_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedChannels();
        if (selected.Count == 0) return;
        Clipboard.SetText(string.Join(Environment.NewLine, selected.Select(c => c.Url)));
    }

    private void MenuFindReplace_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new FindReplaceDialog(
            scope => scope switch
            {
                "Filtered" => _visibleChannels.ToList(),
                "Selected" => GetSelectedChannels(),
                _ => _document.Channels
            },
            cmd =>
            {
                _undoRedo.Execute(cmd);
                MarkDirty();
                RefreshAllUi();
            }) { Owner = this };

        dlg.ShowDialog();
    }

    private void MenuDuplicates_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DuplicateCleanerDialog(
            _document.Channels,
            ids =>
            {
                _selectedGroupKey = AllGroupsKey;
                RbAll.IsChecked = true;
                TxtSearch.Clear();
                RefreshAllUi(ids);
            },
            ids =>
            {
                var cmd = new DeleteChannelsCommand(_document.Channels, ids, $"Tekrarları Temizle ({ids.Count} kanal)");
                _undoRedo.Execute(cmd);
                MarkDirty();
                RefreshAllUi();
            }) { Owner = this };

        dlg.ShowDialog();
    }

    private async void MenuCheckSelected_Click(object sender, RoutedEventArgs e)
    {
        var sel = GetSelectedChannels();
        if (sel.Count == 0)
        {
            MessageBox.Show("Lütfen kontrol edilecek kanalları seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await StartLinkCheckAsync(sel);
    }

    private async void MenuCheckVisible_Click(object sender, RoutedEventArgs e)
        => await StartLinkCheckAsync(_visibleChannels.ToList());

    private async void MenuCheckAll_Click(object sender, RoutedEventArgs e)
        => await StartLinkCheckAsync(_document.Channels.ToList());

    private void MenuSelectOffline_Click(object sender, RoutedEventArgs e)
    {
        var ids = _document.Channels
            .Where(c => c.LinkStatus is LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error)
            .Select(c => c.Id)
            .ToList();

        if (ids.Count == 0)
        {
            MessageBox.Show("Çevrimdışı veya hatalı kanal bulunamadı.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _selectedGroupKey = AllGroupsKey;
        RbAll.IsChecked = true;
        RefreshAllUi(ids);
    }

    private static bool IsOfflineLike(ChannelItem c)
        => c.LinkStatus is LinkCheckStatus.Offline or LinkCheckStatus.Timeout or LinkCheckStatus.Error;

    private void MenuDeleteOffline_Click(object sender, RoutedEventArgs e)
    {
        if (_isScanning)
        {
            var stopChoice = MessageBox.Show(
                "Link kontrol taraması hala devam ediyor. Taramayı durdurup şu ana kadar açılmayanları silmek istiyor musunuz?",
                "Tarama Devam Ediyor",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (stopChoice != MessageBoxResult.Yes) return;
            _scanCts?.Cancel();
        }

        var allOfflineIds = _document.Channels.Where(IsOfflineLike).Select(c => c.Id).ToList();
        var visibleOfflineIds = _visibleChannels.Where(IsOfflineLike).Select(c => c.Id).ToList();

        if (allOfflineIds.Count == 0)
        {
            MessageBox.Show(
                "Silinecek açılmayan (Çevrimdışı / Zaman Aşımı / Hatalı) kanal bulunamadı.\nÖnce 'Tümünü Kontrol' veya 'Seçili Kontrol' çalıştırın.",
                "Bilgi",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        List<Guid> idsToDelete;
        if (visibleOfflineIds.Count > 0 && visibleOfflineIds.Count < allOfflineIds.Count)
        {
            var res = MessageBox.Show(
                $"Seçili görünümde {visibleOfflineIds.Count:N0}, tüm listede toplam {allOfflineIds.Count:N0} açılmayan kanal var.\n\n" +
                $"• Evet: Tüm listedeki {allOfflineIds.Count:N0} açılmayan kanalı sil\n" +
                $"• Hayır: Sadece görünen {visibleOfflineIds.Count:N0} açılmayan kanalı sil\n" +
                $"• İptal: Vazgeç",
                "Açılmayanları Toplu Sil",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Cancel) return;
            idsToDelete = res == MessageBoxResult.Yes ? allOfflineIds : visibleOfflineIds;
        }
        else
        {
            if (MessageBox.Show(
                    $"{allOfflineIds.Count:N0} açılmayan (Çevrimdışı / Zaman Aşımı / Hatalı) kanal silinecek. Devam edilsin mi?",
                    "Açılmayanları Toplu Sil",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }
            idsToDelete = allOfflineIds;
        }

        int anchorIndex = FindAnchorVisibleIndex(idsToDelete);
        var cmd = new DeleteChannelsCommand(_document.Channels, idsToDelete, $"Açılmayanları Sil ({idsToDelete.Count} kanal)");
        if (!cmd.HasItems) return;

        _undoRedo.Execute(cmd);
        MarkDirty();
        RefreshAndSelectNextAfterRemoval(anchorIndex);
    }

    private void MenuHealthReport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new HealthReportDialog(_document, ids =>
        {
            _selectedGroupKey = AllGroupsKey;
            RbAll.IsChecked = true;
            TxtSearch.Clear();
            RefreshAllUi(ids);
        }) { Owner = this };
        dlg.ShowDialog();
    }

    private void MenuPlayVlc_Click(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = MediaPlayerService.PlayChannels(GetSelectedChannels(), App.Settings.PlayerPath);
        if (!ok)
        {
            MessageBox.Show(msg, "VLC Oynatıcı", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void GridChannels_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!App.Settings.DoubleClickPlaysInVlc) return;
        if (e.OriginalSource is DependencyObject dep && FindParent<DataGridRow>(dep) != null)
        {
            MenuPlayVlc_Click(sender, e);
        }
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T t) return t;
            child = System.Windows.Media.VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void MenuEnigma2_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Enigma2FtpDialog(_document.Channels) { Owner = this };
        dlg.ShowDialog();
    }

    private void MenuToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Theme = ThemeManager.CurrentTheme == "Dark" ? "Light" : "Dark";
        ThemeManager.ApplyTheme(App.Settings.Theme);
        AppSettingsService.Save(App.Settings);
    }

    private void MenuToggleLanguage_Click(object sender, RoutedEventArgs e)
    {
        LocalizationManager.ToggleLanguage();
        App.Settings.Language = LocalizationManager.CurrentLanguage;
        AppSettingsService.Save(App.Settings);
    }

    private async void MenuCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        var result = await UpdateCheckerService.CheckForUpdatesAsync();
        if (result.IsError)
        {
            MessageBox.Show(
                LocalizationManager.T(
                    "Güncelleme sunucusuna ulaşılamadı. İnternet bağlantınızı kontrol edin.",
                    "Could not reach update server. Check your internet connection."),
                LocalizationManager.T("Güncelleme Kontrolü", "Update Check"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (result.IsUpdateAvailable)
        {
            var answer = MessageBox.Show(
                LocalizationManager.T(
                    $"Yeni bir sürüm mevcut: v{result.LatestVersion}\nMevcut sürüm: v{result.CurrentVersion}\n\nİndirme sayfasını açmak istiyor musunuz?",
                    $"New version available: v{result.LatestVersion}\nCurrent version: v{result.CurrentVersion}\n\nOpen the download page?"),
                LocalizationManager.T("Güncelleme Mevcut", "Update Available"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (answer == MessageBoxResult.Yes)
            {
                OpenExternalUrl(result.ReleaseUrl);
            }
        }
        else
        {
            MessageBox.Show(
                LocalizationManager.T(
                    $"Uygulamanız güncel (v{result.CurrentVersion}).",
                    $"You are up to date (v{result.CurrentVersion})."),
                LocalizationManager.T("Güncelleme Kontrolü", "Update Check"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private async Task CheckForUpdatesSilentlyAsync()
    {
        var result = await UpdateCheckerService.CheckForUpdatesAsync();
        if (result.IsError || !result.IsUpdateAvailable) return;

        var answer = MessageBox.Show(
            LocalizationManager.T(
                $"M3U Studio Pro için yeni bir sürüm mevcut: v{result.LatestVersion}\n(Mevcut sürüm: v{result.CurrentVersion})\n\nİndirme sayfasını açmak ister misiniz?",
                $"A new version of M3U Studio Pro is available: v{result.LatestVersion}\n(Current version: v{result.CurrentVersion})\n\nDo you want to open the download page?"),
            LocalizationManager.T("Güncelleme Mevcut", "Update Available"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (answer == MessageBoxResult.Yes)
        {
            OpenExternalUrl(result.ReleaseUrl);
        }
    }

    private void StatusLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        OpenExternalUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void ApplyLocalization()
    {
        bool en = LocalizationManager.IsEnglish;

        MenuFile.Header = en ? "_File" : "_Dosya";
        MiNew.Header = en ? "New Playlist" : "Yeni Liste";
        MiOpen.Header = en ? "Open File (M3U / M3U8 / TV / TXT)..." : "Dosya Aç (M3U / M3U8 / TV / TXT)...";
        MiOpenUrl.Header = en ? "Open from URL / Xtream Codes..." : "URL / Xtream Codes'dan Aç...";
        MiImport.Header = en ? "Import File..." : "Dosyayı İçe Aktar...";
        MiMergePlaylists.Header = en ? "Merge Multiple Playlists..." : "Birden Fazla Listeyi Birleştir...";
        MenuRecent.Header = en ? "Recent Files" : "Son Dosyalar";
        MiSave.Header = en ? "Save" : "Kaydet";
        MiSaveAs.Header = en ? "Save As..." : "Farklı Kaydet...";
        MiSaveIncluded.Header = en ? "Save Included Only..." : "Sadece Dahil Olanları Kaydet...";
        MiSplitByGroup.Header = en ? "Export Split by Group..." : "Gruplara Bölerek Dışa Aktar...";
        MiExit.Header = en ? "Exit" : "Çıkış";

        MenuEdit.Header = en ? "_Edit" : "_Düzenle";
        MiAddChannel.Header = en ? "Add New Channel..." : "Yeni Kanal Ekle...";
        MiCut.Header = en ? "Cut" : "Kes";
        MiCopy.Header = en ? "Copy" : "Kopyala";
        MiPaste.Header = en ? "Paste" : "Yapıştır";
        MiDelete.Header = en ? "Delete Selected Channels" : "Seçili Kanalları Sil";
        MiSelectAll.Header = en ? "Select All" : "Tümünü Seç";
        MiClearSelection.Header = en ? "Clear Selection" : "Seçimi Kaldır";
        MiInvertSelection.Header = en ? "Invert Selection" : "Seçimi Tersine Çevir";
        MiIncludeAll.Header = en ? "Include All Visible (Check)" : "Tümünü Dahil Et (İşaretle)";
        MiExcludeAll.Header = en ? "Exclude All Visible (Uncheck)" : "Tüm İşaretleri Kaldır (Hariç Tut)";
        MiIncludeSelected.Header = en ? "Include Selected" : "Seçilileri Dahil Et";
        MiExcludeSelected.Header = en ? "Exclude Selected" : "Seçilileri Hariç Tut";
        MiMoveUp.Header = en ? "Move Up" : "Yukarı Taşı";
        MiMoveDown.Header = en ? "Move Down" : "Aşağı Taşı";
        MiMoveTop.Header = en ? "Move to Top" : "En Üste Taşı";
        MiMoveBottom.Header = en ? "Move to Bottom" : "En Alta Taşı";
        MiFindReplace.Header = en ? "Find and Replace..." : "Bul ve Değiştir...";

        MenuTools.Header = en ? "_Tools" : "_Araçlar";
        MiCheckSelected.Header = en ? "Check Selected Links" : "Seçili Linkleri Kontrol Et";
        MiCheckVisible.Header = en ? "Check Visible Links" : "Tüm Görünen Linkleri Kontrol Et";
        MiCheckAll.Header = en ? "Check All Links" : "Tüm Listeyi Kontrol Et";
        MiDuplicates.Header = en ? "Find and Clean Duplicates..." : "Tekrar Eden Kanalları Bul ve Temizle...";
        MiSelectOffline.Header = en ? "Select Offline / Error Channels" : "Çevrimdışı / Hatalı Kanalları Seç";
        MiDeleteOffline.Header = en ? "Delete Offline Channels" : "Çevrimdışı Kanalları Sil";
        MiHealthReport.Header = en ? "Playlist Health Report..." : "Liste Sağlık Raporu...";
        MiPlayVlc.Header = en ? "Play in VLC Media Player" : "VLC Media Player'da Oynat";

        MenuEnigma2.Header = "_Enigma2";
        MiEnigma2Ftp.Header = en ? "FTP Bouquet Manager..." : "FTP Buket Yöneticisi...";

        MenuView.Header = en ? "_View" : "_Görünüm";
        MiToggleGroupsPanel.Header = en ? "Show Groups Panel" : "Gruplar Panelini Göster";
        MiToggleDetailsPanel.Header = en ? "Show Details Panel" : "Detay Panelini Göster";
        MiToggleTheme.Header = en ? "Toggle Dark / Light Theme" : "Koyu / Açık Tema Değiştir";
        MiToggleLanguage.Header = en ? "Language: Switch TR / EN" : "Dil: TR / EN Değiştir";
        MiSettings.Header = en ? "Settings..." : "Ayarlar...";

        MenuHelp.Header = en ? "_Help" : "_Yardım";
        MiCheckUpdates.Header = en ? "Check for Updates..." : "Güncellemeleri Kontrol Et...";
        MiWebsite.Header = en ? "Website (eroldizdar.tr)" : "Web Sitesi (eroldizdar.tr)";
        MiGitHub.Header = en ? "GitHub Repository" : "GitHub Deposu";
        MiAbout.Header = en ? "About..." : "Hakkında...";

        BtnOpen.Content = en ? "Open" : "Aç";
        BtnUrl.Content = "URL / Xtream";
        BtnImport.Content = en ? "Import" : "İçe Aktar";
        BtnMerge.Content = en ? "Merge" : "Birleştir";
        BtnSave.Content = en ? "Save" : "Kaydet";
        BtnUndo.Content = en ? "Undo" : "Geri Al";
        BtnRedo.Content = en ? "Redo" : "İleri Al";
        BtnAdd.Content = en ? "+ Add" : "+ Ekle";
        BtnCut.Content = en ? "Cut" : "Kes";
        BtnCopy.Content = en ? "Copy" : "Kopyala";
        BtnPaste.Content = en ? "Paste" : "Yapıştır";
        BtnDelete.Content = en ? "Delete" : "Sil";
        BtnFindReplace.Content = en ? "Find/Replace" : "Bul/Değiştir";
        BtnDuplicates.Content = en ? "Duplicates" : "Tekrarlar";
        BtnHealthReport.Content = en ? "Health" : "Sağlık";
        BtnCheckSelected.Content = en ? "Check Sel." : "Seçili Kontrol";
        BtnCheckAll.Content = en ? "Check All" : "Tümünü Kontrol";
        BtnDeleteOfflineToolbar.Content = en ? "Delete Offline" : "Açılmayanları Sil";
        BtnPlayVlc.Content = "VLC";
        BtnEnigma2.Content = "Enigma2";
        BtnToggleGroups.Content = en ? "Groups" : "Gruplar";
        BtnToggleDetails.Content = en ? "Details" : "Detaylar";
        BtnTheme.Content = en ? "Theme" : "Tema";
        BtnLanguage.Content = en ? "EN / TR" : "TR / EN";

        LblGroupsTitle.Text = en ? "Groups" : "Gruplar";
        BtnClearSearch.Content = en ? "Clear" : "Temizle";
        RbAll.Content = en ? "All" : "Tümü";
        RbIncluded.Content = en ? "Included" : "Dahil";
        RbOnline.Content = en ? "Online" : "Çevrimiçi";
        RbOffline.Content = en ? "Offline / Error" : "Çevrimdışı / Hatalı";
        BtnClearSort.Content = en ? "Reset Sort" : "Sıralamayı Sıfırla";
        BtnCommitSort.Content = en ? "Commit Sort" : "Sıralamayı Kalıcı Yap";

        BtnSelAll.Content = en ? "Select All" : "Tümünü Seç";
        BtnSelClear.Content = en ? "Clear Sel." : "Seçimi Kaldır";
        BtnSelInvert.Content = en ? "Invert" : "Ters Çevir";
        BtnIncAll.Content = en ? "Include All" : "Tümünü Dahil";
        BtnExcAll.Content = en ? "Exclude All" : "Tümünü Hariç";
        BtnStopScan.Content = en ? "Stop" : "Durdur";
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog { Owner = this };
        dlg.ShowDialog();
    }

    private void MenuOpenWebsite_Click(object sender, RoutedEventArgs e)
        => OpenExternalUrl("https://www.eroldizdar.tr");

    private void MenuOpenGitHub_Click(object sender, RoutedEventArgs e)
        => OpenExternalUrl("https://github.com/edizdar/M3U-Studio");

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new AboutDialog { Owner = this };
        dlg.ShowDialog();
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }
}
