using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Dialogs.Controls;
using AssetsManager.Views.Models.Wad;

namespace AssetsManager.Views.Dialogs.Controls
{
    public partial class WadResultsControl : UserControl
    {
        private List<WadResultItemModel> _allItems = new();
        private List<WadResultItemModel> _filteredItems = new();
        private readonly SelectionSession<WadResultItemModel> _selection = new();
        private string _activeFilter = "All";
        private int _columnsPerRow = 7;

        public event Func<List<SerializableChunkDiff>, bool, Task> ExportRequested;
        public event Func<SerializableChunkDiff, Task> InspectRequested;
        public event Action<IReadOnlyList<WadResultItemModel>> RowRealized;

        public WadResultsControl()
        {
            InitializeComponent();
            ResultsRowsListBox.ContainerPrepared += ResultsRowsListBox_ContainerPrepared;
        }

        private void ResultsRowsListBox_ContainerPrepared(object sender, ContainerPreparedEventArgs e)
        {
            if (e.Container?.DataContext is IReadOnlyList<WadResultItemModel> row && row.Count > 0)
            {
                RowRealized?.Invoke(row);
            }
        }

        private void ResultsRowsListBox_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double available = Math.Max(160, e.NewSize.Width - 48);
            int cols = Math.Max(1, (int)((available + 12) / 172));
            if (cols != _columnsPerRow)
            {
                _columnsPerRow = cols;
                RebuildVirtualRows();
            }
        }

        public void SetItems(List<WadResultItemModel> items)
        {
            _allItems = items ?? new List<WadResultItemModel>();
            ApplyFilter();
            UpdateRetryVisibility();
        }

        public void UpdateExtractionResults(List<ExtractResultItem> results)
        {
            if (results == null) return;
            var map = new Dictionary<SerializableChunkDiff, ExtractResultItem>(results.Count);
            foreach (var res in results)
            {
                if (res?.Diff != null) map[res.Diff] = res;
            }
            foreach (var item in _allItems)
            {
                if (map.TryGetValue(item.Diff, out var res))
                {
                    item.UpdateResult(res);
                }
            }
            UpdateRetryVisibility();
            UpdateActionBar();
        }

        private void UpdateRetryVisibility()
        {
            RetryFailedButton.IsVisible = _allItems.Any(i => i.IsFailed);
        }

        private void ApplyFilter()
        {
            ClearSelection();
            _filteredItems = _activeFilter == "All"
                ? _allItems
                : _allItems.Where(i => SupportedFileTypes.MatchesFilter(_activeFilter, Path.GetExtension(i.FileName))).ToList();

            CountText.Text = $"{_filteredItems.Count} results";
            EmptyStatePanel.IsVisible = _filteredItems.Count == 0;
            RebuildVirtualRows();
        }

        private void RebuildVirtualRows()
        {
            int cols = Math.Max(1, _columnsPerRow);
            if (_filteredItems.Count == 0)
            {
                ResultsRowsListBox.ItemsSource = null;
                return;
            }

            var rows = new List<List<WadResultItemModel>>((_filteredItems.Count + cols - 1) / cols);
            for (int i = 0; i < _filteredItems.Count; i += cols)
            {
                int count = Math.Min(cols, _filteredItems.Count - i);
                var row = new List<WadResultItemModel>(count);
                for (int j = 0; j < count; j++)
                {
                    row.Add(_filteredItems[i + j]);
                }
                rows.Add(row);
            }

            ResultsRowsListBox.ItemsSource = rows;
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string filter)
            {
                _activeFilter = filter;
                SetPill(BtnResFilterAll, filter == "All");
                SetPill(BtnResFilterImages, filter == "Images");
                SetPill(BtnResFilterData, filter == "Data");
                SetPill(BtnResFilterAudio, filter == "Audio");
                SetPill(BtnResFilterModels, filter == "Models");
                ApplyFilter();
            }
        }

        private static void SetPill(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private async void ResultCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is not Control ctl || ctl.DataContext is not WadResultItemModel item) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            if (e.ClickCount >= 2 && InspectRequested != null)
            {
                await InspectRequested(item.Diff);
                return;
            }

            if (!_selection.HandleLeftClick(item, e.KeyModifiers, () => _filteredItems))
            {
                _selection.SetSelected(item, true);
            }

            UpdateActionBar();
        }

        private void ClearSelection()
        {
            _selection.Clear(resetAnchor: true);
            UpdateActionBar();
        }

        private void UpdateActionBar()
        {
            int count = _selection.Count;
            ActionBarBorder.IsVisible = count > 0;
            SelectedCountText.Text = count == 1 ? "1 selected" : $"{count} selected";
            OpenFolderButton.IsVisible = _selection.SelectedItems.Any(i => i.IsSuccess && !string.IsNullOrEmpty(i.OutputPath));
        }

        private async void ActionExtract_Click(object sender, RoutedEventArgs e)
        {
            var diffs = _selection.SelectedItems.Select(i => i.Diff).ToList();
            if (diffs.Count > 0 && ExportRequested != null) await ExportRequested(diffs, false);
        }

        private async void ActionSaveSmart_Click(object sender, RoutedEventArgs e)
        {
            var diffs = _selection.SelectedItems.Select(i => i.Diff).ToList();
            if (diffs.Count > 0 && ExportRequested != null) await ExportRequested(diffs, true);
        }

        private void ActionOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            string dir = _selection.SelectedItems.FirstOrDefault(i => i.IsSuccess && !string.IsNullOrEmpty(i.OutputPath))?.OutputPath;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
        }

        private async void ActionCopyPaths_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard == null || _selection.Count == 0) return;
            string text = string.Join(Environment.NewLine, _selection.SelectedItems.Select(i => i.DisplayPath));
            await top.Clipboard.SetTextAsync(text);
        }

        private void ActionClearSelection_Click(object sender, RoutedEventArgs e) => ClearSelection();

        private async void RetryFailed_Click(object sender, RoutedEventArgs e)
        {
            if (ExportRequested == null) return;
            var failedRaw = _allItems.Where(i => i.IsFailed && i.Mode != WadExportMode.Smart).Select(i => i.Diff).ToList();
            var failedSmart = _allItems.Where(i => i.IsFailed && i.Mode == WadExportMode.Smart).Select(i => i.Diff).ToList();

            if (failedRaw.Count > 0) await ExportRequested(failedRaw, false);
            if (failedSmart.Count > 0) await ExportRequested(failedSmart, true);
        }
    }
}
