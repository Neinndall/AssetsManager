using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetsManager.Services.Explorer;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Views.Controls.Explorer
{
    public partial class FileExplorerControl
    {
        private const string ContentHint = "Literal text · Press Enter to search";
        private bool _contentMode;
        private bool _contentFiltered;
        private FileSystemNodeModel _contentScope;
        private CancellationTokenSource _contentScan;

        private void ToggleContentSearch_Click(object sender, RoutedEventArgs e)
            => SetContentMode(!_contentMode, null);

        private void ClearScope_Click(object sender, RoutedEventArgs e) => SetContentMode(true, null);

        private static bool CanSearchFolder(FileSystemNodeModel node) =>
            node?.Type is NodeType.RealDirectory or NodeType.VirtualDirectory ||
            (node?.Type == NodeType.WadFile && node.LoadedChildren?.Count > 0);

        private void UpdateScopeShortcut()
        {
            var selected = FileTreeView.SelectedItem as FileSystemNodeModel;
            LimitToSelection.IsVisible = _contentScope == null && CanSearchFolder(selected);
            if (!LimitToSelection.IsVisible) return;
            LimitLabel.Text = $"Limit to {selected.Name}";
            ToolTip.SetTip(LimitToSelection, $"Search only in {selected.CopyFullPath}");
        }

        private void LimitToSelection_Click(object sender, RoutedEventArgs e)
        {
            if (FileTreeView.SelectedItem is FileSystemNodeModel selected && CanSearchFolder(selected))
                SetContentMode(true, selected);
        }

        private void SetContentMode(bool enabled, FileSystemNodeModel scope)
        {
            _searchTimer.Stop();
            SearchHistoryPopup.IsOpen = false;
            bool resetFilter = !_contentMode && !string.IsNullOrEmpty(TxtSearch.Text);
            ClearContentResults();
            if (resetFilter) RestoreTree();
            if (!enabled) TxtSearch.Text = string.Empty;
            _contentMode = enabled;
            _contentScope = scope;
            ContentSearchInfo.IsVisible = enabled;
            ClearScope.IsVisible = scope != null;
            UpdateScopeShortcut();
            ContentScope.Text = scope == null ? "All loaded files" : $"In {scope.CopyFullPath}";
            ToolTip.SetTip(ContentScope, scope?.CopyFullPath ?? "All supported files in the loaded tree");
            SetPillActive(BtnContentSearch, enabled);
            TxtSearch.Watermark = enabled ? "Search inside files..." : "Filter assets, *metadata, or path...";
            TxtSearch.Focus();
            TxtSearch.SelectAll();
            SearchHistoryPopup.IsOpen = false;
        }

        private void ResetSearchSource()
        {
            _contentFiltered = false;
            ClearContentResults();
            _contentScope = null;
            ContentSearchInfo.IsVisible = false;
            TxtSearch.Text = string.Empty;
            _contentMode = false;
            TxtSearch.Watermark = "Filter assets, *metadata, or path...";
            SetPillActive(BtnContentSearch, false);
            _searchTimer.Stop();
            SearchHistoryPopup.IsOpen = false;
        }

        private void RestoreTree()
        {
            if (RootNodes.Count > 0 && WadSearchBoxService != null)
                _ = WadSearchBoxService.PerformSearchAsync(string.Empty, RootNodes);
        }

        private void ClearContentResults()
        {
            _contentScan?.Cancel();
            _contentScan = null;
            ScanArc.Classes.Remove("scanning");
            ContentOverlay.IsVisible = false;
            ContentProgress.IsIndeterminate = false;
            ContentStatus.Text = ContentHint;
            if (_contentFiltered) RestoreTree();
            _contentFiltered = false;
        }

        private void CancelContentScan()
        {
            ClearContentResults();
            ContentStatus.Text = "Search cancelled · Press Enter to retry";
        }

        private void ContentAction_Click(object sender, RoutedEventArgs e)
        {
            if (_contentScan != null) CancelContentScan();
            else TxtSearch.Text = string.Empty;
            TxtSearch.Focus();
        }

        private async Task RunContentSearchAsync()
        {
            string query = TxtSearch.Text;
            if (_contentScan != null || string.IsNullOrWhiteSpace(query)) return;
            if (_isLoading || RootNodes.Count == 0)
            {
                ContentStatus.Text = _isLoading ? "Wait for the tree to finish loading." : "Load a folder or client first.";
                return;
            }

            using var scan = new CancellationTokenSource();
            _contentScan = scan;
            _contentFiltered = true;
            ContentStatus.Text = "Searching file contents · Esc to cancel";
            ContentHeading.Text = "Searching in files";
            ContentSource.Text = "Preparing search...";
            ContentCount.Text = "0 matching files";
            ContentProgress.IsVisible = true;
            ContentProgress.IsIndeterminate = true;
            ContentProgress.Value = 0;
            ContentAction.Content = "Cancel Search";
            ScanArc.Classes.Add("scanning");
            ContentOverlay.IsVisible = true;
            var timer = Stopwatch.StartNew();
            var progress = new Progress<ContentSearchProgress>(p =>
            {
                if (_contentScan != scan) return;
                ContentProgress.IsIndeterminate = false;
                ContentProgress.Value = p.Total == 0 ? 100 : 100d * p.Scanned / p.Total;
                ContentHeading.Text = $"{p.Scanned:N0} / {p.Total:N0} files · {ContentProgress.Value:F0}%";
                ContentSource.Text = p.Scanned == p.Total ? "Filtering tree..." : p.Source;
                ContentCount.Text = $"{p.Matches:N0} matching files";
            });
            try
            {
                var result = await WadSearchBoxService.SearchContentsAsync(
                    RootNodes, _contentScope, query, WadContentProvider, progress, scan.Token);
                if (_contentScan != scan) return;
                string skipped = result.Skipped > 0 ? $" · {result.Skipped:N0} unreadable" : string.Empty;
                ContentStatus.Text = $"{result.Matches:N0} matching files · {result.Total - result.Skipped:N0} searched · {timer.Elapsed.TotalSeconds:F1}s{skipped}";
                ContentOverlay.IsVisible = result.Matches == 0;
                if (result.Matches == 0)
                {
                    ContentHeading.Text = result.Total == 0 ? "No supported files" :
                        result.Skipped == result.Total ? "Could not read files" : "No matches found";
                    ContentSource.Text = query;
                    ContentProgress.IsVisible = false;
                    ContentCount.Text = string.Empty;
                    ContentAction.Content = "Clear Search";
                }
                else await TreeUIManager.ScrollToStartAsync(FileTreeView);
            }
            catch (OperationCanceledException)
            {
                if (_contentScan == scan) CancelContentScan();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to search file contents.");
                if (_contentScan == scan)
                {
                    ClearContentResults();
                    ContentStatus.Text = "Search failed · See the output console";
                }
            }
            finally
            {
                if (_contentScan == scan)
                {
                    _contentScan = null;
                    ScanArc.Classes.Remove("scanning");
                    ContentProgress.IsIndeterminate = false;
                }
            }
        }
    }
}
