using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Dialogs;
using AssetsManager.Views.Models.Dialogs.Controls;
using AssetsManager.Views.Models.Wad;

namespace AssetsManager.Views.Dialogs
{
    public partial class WadComparisonResultWindow : Window
    {
        private readonly LogService _logService;
        private readonly DiffViewService _diffViewService;
        private readonly HashResolverService _hashResolverService;
        private readonly ComparisonHistoryService _comparisonHistoryService;
        private readonly ReportGenerationService _reportGenerationService;
        private readonly ExtractionService _extractionService;
        private readonly WadContentProvider _wadContentProvider;
        private readonly TaskCancellationManager _taskCancellationManager;
        private readonly CustomMessageBoxService _messageBoxService;

        public WadComparisonResultModel ViewModel { get; } = new();

        private List<SerializableChunkDiff> _allDiffs = new();
        private List<WadResultItemModel> _resultItems = new();
        private List<WadResultItemModel> _filteredResultItems = new();
        private bool _resultsDirty = true;
        private string _oldPath;
        private string _newPath;
        private string _sourceJsonPath;
        private string _version;
        private CancellationTokenSource _thumbCts = new();
        private readonly SemaphoreSlim _thumbGate = new(4, 4);
        private readonly ConcurrentDictionary<SerializableChunkDiff, byte> _thumbRequested = new();
        private readonly SelectionSession<ISelectableTreeNode> _treeSelection = new();
        private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private volatile bool _isClosing;

        private static readonly IBrush ActiveNavFg = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush InactiveNavFg = new SolidColorBrush(Color.Parse("#94A3B8"));

        public WadComparisonResultWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public WadComparisonResultWindow(
            LogService logService,
            DiffViewService diffViewService,
            HashResolverService hashResolverService,
            ComparisonHistoryService comparisonHistoryService,
            ReportGenerationService reportGenerationService,
            ExtractionService extractionService,
            WadContentProvider wadContentProvider,
            TaskCancellationManager taskCancellationManager,
            CustomMessageBoxService messageBoxService)
        {
            InitializeComponent();
            _logService = logService;
            _diffViewService = diffViewService;
            _hashResolverService = hashResolverService;
            _comparisonHistoryService = comparisonHistoryService;
            _reportGenerationService = reportGenerationService;
            _extractionService = extractionService;
            _wadContentProvider = wadContentProvider;
            _taskCancellationManager = taskCancellationManager;
            _messageBoxService = messageBoxService;

            DataContext = ViewModel;

            _searchTimer.Tick += SearchTimer_Tick;
            ViewModel.TreeModel.FilterChanged += (_, _) =>
            {
                _searchTimer.Stop();
                RebuildFilteredViews();
            };
            ResultsTreeView.AddHandler(InputElement.PointerPressedEvent, ResultsTreeView_PointerPressed, RoutingStrategies.Tunnel);
            ResultsView.ExportRequested += HandleBatchExportAsync;
            ResultsView.InspectRequested += OpenDiffForItemAsync;
            ResultsView.RowRealized += OnResultsRowRealized;

            Closing += (_, _) =>
            {
                _isClosing = true;
                _searchTimer.Stop();
                _thumbCts.Cancel();
            };
        }

        public void Initialize(List<ChunkDiff> diffs, string oldPath, string newPath, string version = null)
        {
            var serializable = (diffs ?? new List<ChunkDiff>()).Select(d => new SerializableChunkDiff
            {
                Type = d.Type,
                OldPath = d.OldPath,
                NewPath = d.NewPath,
                OldPathHash = d.OldChunk.PathHash,
                NewPathHash = d.NewChunk.PathHash,
                SourceWadFile = d.SourceWadFile,
                OldUncompressedSize = d.Type != ChunkDiffType.New ? (ulong?)d.OldChunk.UncompressedSize : null,
                NewUncompressedSize = d.Type != ChunkDiffType.Removed ? (ulong?)d.NewChunk.UncompressedSize : null,
                OldCompressionType = d.Type != ChunkDiffType.New ? (LeagueToolkit.Core.Wad.WadChunkCompression?)d.OldChunk.Compression : null,
                NewCompressionType = d.Type != ChunkDiffType.Removed ? (LeagueToolkit.Core.Wad.WadChunkCompression?)d.NewChunk.Compression : null
            }).ToList();

            Initialize(serializable, oldPath, newPath, sourceJsonPath: null, version: version);
        }

        public void Initialize(List<SerializableChunkDiff> diffs, string oldPath, string newPath, string sourceJsonPath = null, string version = null)
        {
            _oldPath = oldPath;
            _newPath = newPath;
            _sourceJsonPath = sourceJsonPath;
            _version = version;
            _allDiffs = diffs ?? new List<SerializableChunkDiff>();

            TxtHeaderTitle.Text = string.IsNullOrEmpty(version) ? "DIAGNOSTIC OVERVIEW" : $"DIAGNOSTIC OVERVIEW · {version}";
            TxtHeaderSubtitle.Text = $"{_allDiffs.Count:N0} total differences across {_allDiffs.Select(d => d.SourceWadFile).Distinct(StringComparer.OrdinalIgnoreCase).Count()} WADs";

            ResolveMissingPaths();
            RefreshAllData();
            SwitchView(ComparisonViewMode.Hierarchy);
        }

        private void ResolveMissingPaths()
        {
            string backupRoot = !string.IsNullOrEmpty(_sourceJsonPath) ? Path.GetDirectoryName(_sourceJsonPath) : null;
            foreach (var d in _allDiffs)
            {
                if (backupRoot != null)
                {
                    d.BackupChunkPath = WadNodeLoaderService.GetBackupChunkPath(backupRoot, d);
                }

                if (_hashResolverService != null)
                {
                    ResolveStoredPath(d.OldPathHash, d.OldPath, v => d.OldPath = v);
                    ResolveStoredPath(d.NewPathHash, d.NewPath, v => d.NewPath = v);
                }
            }
        }

        private void ResolveStoredPath(ulong pathHash, string currentPath, Action<string> assign)
        {
            if (pathHash == 0) return;
            if (!string.IsNullOrEmpty(currentPath) && !IsHexHash(currentPath)) return;

            string resolved = _hashResolverService.ResolveHash(pathHash);
            if (resolved != pathHash.ToString("x16")) assign(resolved);
        }

        private static bool IsHexHash(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string name = Path.GetFileNameWithoutExtension(path);
            return name.Length == 16 && name.All(Uri.IsHexDigit);
        }

        private void RefreshAllData()
        {
            int cNew = _allDiffs.Count(d => d.Type == ChunkDiffType.New);
            int cMod = _allDiffs.Count(d => d.Type == ChunkDiffType.Modified);
            int cRem = _allDiffs.Count(d => d.Type == ChunkDiffType.Removed);
            int cRen = _allDiffs.Count(d => d.Type == ChunkDiffType.Renamed);

            ViewModel.CountNew = cNew.ToString();
            ViewModel.CountModified = cMod.ToString();
            ViewModel.CountRemoved = cRem.ToString();
            ViewModel.CountRenamed = cRen.ToString();
            ViewModel.SummaryText = $"Showing {_allDiffs.Count:N0} changes ({cNew} New · {cMod} Modified · {cRem} Removed · {cRen} Renamed)";
            ViewModel.ResultsSummaryText = $"{_allDiffs.Count:N0} assets ready for extraction or smart conversion";

            _thumbRequested.Clear();
            _resultItems = _allDiffs.Select(d => new WadResultItemModel(d)).ToList();
            RebuildFilteredViews();
        }

        private void RebuildFilteredViews()
        {
            string query = TxtGlobalSearch?.Text?.Trim() ?? string.Empty;
            var tm = ViewModel.TreeModel;

            var filtered = _allDiffs.Where(d =>
            {
                bool typeAllowed = d.Type switch
                {
                    ChunkDiffType.New => tm.ShowNew,
                    ChunkDiffType.Modified => tm.ShowModified,
                    ChunkDiffType.Removed => tm.ShowRemoved,
                    ChunkDiffType.Renamed => tm.ShowRenamed,
                    _ => true
                };
                if (!typeAllowed) return false;

                if (string.IsNullOrEmpty(query)) return true;
                return (d.Path ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (d.OldPath ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (d.SourceWadFile ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
            }).ToList();

            // Build 3-level Hierarchy Tree: WAD (full relative path) -> Type -> Files
            _treeSelection.Clear(resetAnchor: true);
            var wadGroups = filtered
                .GroupBy(d => string.IsNullOrEmpty(d.SourceWadFile) ? "Unknown WAD" : d.SourceWadFile, StringComparer.OrdinalIgnoreCase)
                .Select(wg =>
                {
                    var group = new WadGroupViewModel
                    {
                        WadName = PathUtils.FormatWadDisplayName(wg.Key),
                        DiffCount = wg.Count()
                    };

                    var typeGroups = wg
                        .GroupBy(d => d.Type)
                        .OrderBy(tg => tg.Key)
                        .Select(tg =>
                        {
                            var tvm = new DiffTypeGroupViewModel
                            {
                                Type = tg.Key,
                                DiffCount = tg.Count()
                            };
                            var groupItems = tg.ToList();
                            var duplicateNames = groupItems
                                .GroupBy(d => d.FileName, StringComparer.OrdinalIgnoreCase)
                                .Where(g => g.Count() > 1)
                                .Select(g => g.Key)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);

                            foreach (var item in groupItems)
                            {
                                string parent = duplicateNames.Contains(item.FileName)
                                    ? Path.GetFileName(Path.GetDirectoryName(item.Path))
                                    : null;
                                item.TreeDisplayName = string.IsNullOrEmpty(parent)
                                    ? item.FileName
                                    : $"{parent}/{item.FileName}";
                            }

                            tvm.Diffs.ReplaceRange(groupItems.OrderBy(d => d.TreeDisplayName, StringComparer.OrdinalIgnoreCase));
                            return tvm;
                        });

                    group.Types.ReplaceRange(typeGroups);
                    return group;
                })
                .OrderBy(g => g.WadName.StartsWith("Plugins\\", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(g => g.WadName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            ViewModel.SetResults(filtered, wadGroups);

            // Sync Results view lazily (only build virtualized rows when Results tab is active)
            var filteredSet = new HashSet<SerializableChunkDiff>(filtered);
            _filteredResultItems = _resultItems.Where(r => filteredSet.Contains(r.Diff)).ToList();
            _resultsDirty = true;
            if (ViewModel.ActiveView == ComparisonViewMode.Results)
            {
                SyncResultsView();
            }
        }

        private void SyncResultsView()
        {
            if (!_resultsDirty) return;
            _resultsDirty = false;
            ResultsView.SetItems(_filteredResultItems);
        }

        private void OnResultsRowRealized(IReadOnlyList<WadResultItemModel> row)
        {
            if (_isClosing || _wadContentProvider == null || row == null) return;
            var ct = _thumbCts.Token;
            if (ct.IsCancellationRequested) return;

            foreach (var item in row)
            {
                var diff = item.Diff;
                if (diff.ImagePreview != null || !SupportedFileTypes.IsImage(diff.FileName)) continue;
                if (!_thumbRequested.TryAdd(diff, 0)) continue;

                _ = Task.Run(async () =>
                {
                    bool acquired = false;
                    try
                    {
                        await _thumbGate.WaitAsync(ct);
                        acquired = true;
                        if (ct.IsCancellationRequested || diff.ImagePreview != null) return;
                        bool useOld = diff.Type == ChunkDiffType.Removed;
                        byte[] data = await _wadContentProvider.GetDiffSideBytesAsync(diff, useOld ? _oldPath : _newPath, isOld: useOld);
                        if (data == null || data.Length == 0 || ct.IsCancellationRequested) return;

                        using var ms = new MemoryStream(data);
                        var bmp = TextureUtils.LoadTexture(ms, Path.GetExtension(diff.FileName), maxWidth: 160, maxHeight: 160);
                        if (bmp != null && !ct.IsCancellationRequested)
                        {
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (!_isClosing) diff.ImagePreview = bmp;
                            });
                        }
                    }
                    catch { }
                    finally
                    {
                        if (acquired) _thumbGate.Release();
                    }
                }, ct);
            }
        }

        private void SwitchView(ComparisonViewMode mode)
        {
            ViewModel.ActiveView = mode;
            ViewHierarchy.IsVisible = mode == ComparisonViewMode.Hierarchy;
            ResultsView.IsVisible = mode == ComparisonViewMode.Results;
            OverviewView.IsVisible = mode == ComparisonViewMode.Overview;

            if (mode == ComparisonViewMode.Results)
            {
                SyncResultsView();
            }

            SetNavButton(BtnNavHierarchy, IconNavHierarchy, mode == ComparisonViewMode.Hierarchy);
            SetNavButton(BtnNavResults, IconNavResults, mode == ComparisonViewMode.Results);
            SetNavButton(BtnNavOverview, IconNavOverview, mode == ComparisonViewMode.Overview);
        }

        private static void SetNavButton(Button btn, Material.Icons.Avalonia.MaterialIcon icon, bool active)
        {
            if (active)
            {
                if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
                icon.Foreground = ActiveNavFg;
            }
            else
            {
                btn.Classes.Remove("active");
                icon.Foreground = InactiveNavFg;
            }
        }

        private void NavHierarchy_Click(object sender, RoutedEventArgs e) => SwitchView(ComparisonViewMode.Hierarchy);
        private void NavResults_Click(object sender, RoutedEventArgs e) => SwitchView(ComparisonViewMode.Results);
        private void NavOverview_Click(object sender, RoutedEventArgs e) => SwitchView(ComparisonViewMode.Overview);

        private void TxtGlobalSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void SearchTimer_Tick(object sender, EventArgs e)
        {
            _searchTimer.Stop();
            if (!_isClosing) RebuildFilteredViews();
        }

        private void ResultsTreeView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ResultsTreeView.SelectedItem is SerializableChunkDiff diff)
            {
                ViewModel.SelectedItem = diff;
                InspectorEmptyState.IsVisible = false;
                InspectorContentScroll.IsVisible = true;
            }
            else
            {
                ViewModel.SelectedItem = null;
                InspectorEmptyState.IsVisible = true;
                InspectorContentScroll.IsVisible = false;
            }
        }

        private List<ISelectableTreeNode> CollectVisibleHierarchyNodes()
            => SelectionBehavior.CollectVisibleTreeItems<ISelectableTreeNode>(ViewModel.TreeModel.WadGroups);

        private void ResultsTreeView_KeyDown(object sender, KeyEventArgs e)
            => _treeSelection.HandleKeyDown(e, CollectVisibleHierarchyNodes);

        private void ResultsTreeView_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(this).Properties;
            if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed) return;

            if (e.Source is Visual v)
            {
                if (v is Button or ToggleButton || v.FindAncestorOfType<Button>() != null || v.FindAncestorOfType<ToggleButton>() != null)
                    return;

                var tvi = v as TreeViewItem ?? v.FindAncestorOfType<TreeViewItem>();
                if (tvi?.DataContext is ISelectableTreeNode selectable)
                {
                    if (props.IsRightButtonPressed)
                    {
                        if (_treeSelection.HandleRightClick(selectable))
                        {
                            ResultsTreeView.SelectedItem = selectable;
                        }
                        return;
                    }

                    if (_treeSelection.HandleLeftClick(selectable, e.KeyModifiers, CollectVisibleHierarchyNodes, ResultsTreeView.SelectedItem as ISelectableTreeNode))
                    {
                        ResultsTreeView.SelectedItem = selectable;
                        e.Handled = true;
                        return;
                    }

                    if (selectable is WadGroupViewModel or DiffTypeGroupViewModel)
                    {
                        ResultsTreeView.SelectedItem = selectable;
                        tvi.IsExpanded = !tvi.IsExpanded;
                        e.Handled = true;
                    }
                }
            }
        }

        private async void DiffNode_DoubleTapped(object sender, TappedEventArgs e)
        {
            if (sender is Control ctl && ctl.DataContext is SerializableChunkDiff diff)
            {
                await OpenDiffForItemAsync(diff);
            }
        }

        private async Task OpenDiffForItemAsync(SerializableChunkDiff diff)
        {
            if (diff == null || _diffViewService == null) return;
            await _diffViewService.ShowWadDiffAsync(diff, _oldPath, _newPath, this, _sourceJsonPath);
        }

        private async Task HandleBatchExportAsync(List<SerializableChunkDiff> diffs, bool smart)
        {
            if (diffs == null || diffs.Count == 0 || _extractionService == null) return;
            var ct = _taskCancellationManager?.PrepareNewOperation() ?? CancellationToken.None;

            try
            {
                var results = smart
                    ? await _extractionService.ExtractSmartAsync(diffs, _oldPath, _newPath, ct)
                    : await _extractionService.ExtractRawAsync(diffs, _oldPath, _newPath, ct);

                ResultsView.UpdateExtractionResults(results);
            }
            catch (OperationCanceledException)
            {
                _logService?.LogWarning("Comparison asset extraction cancelled.");
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Comparison asset extraction failed.");
                _messageBoxService?.ShowError("Extraction Error", ex.Message, this);
            }
        }

        private SerializableChunkDiff ResolveCtxDiff(object sender)
            => (sender as Control)?.DataContext as SerializableChunkDiff ?? ViewModel.SelectedItem;

        private List<SerializableChunkDiff> ResolveBatchDiffs(object sender)
        {
            var contextNode = (sender as Control)?.DataContext as ISelectableTreeNode
                ?? ResultsTreeView.SelectedItem as ISelectableTreeNode;
            var targets = _treeSelection.ResolveBatchTargets(contextNode);

            var result = new List<SerializableChunkDiff>();
            var seen = new HashSet<SerializableChunkDiff>();
            void AddDiff(SerializableChunkDiff d)
            {
                if (d != null && seen.Add(d)) result.Add(d);
            }

            foreach (var target in targets)
            {
                switch (target)
                {
                    case SerializableChunkDiff diff:
                        AddDiff(diff);
                        break;
                    case DiffTypeGroupViewModel typeGroup:
                        foreach (var d in typeGroup.Diffs) AddDiff(d);
                        break;
                    case WadGroupViewModel wadGroup:
                        foreach (var tg in wadGroup.Types)
                            foreach (var d in tg.Diffs) AddDiff(d);
                        break;
                }
            }

            return result;
        }

        private void TreeContextMenu_Opening(object sender, CancelEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var diffs = ResolveBatchDiffs(menu.PlacementTarget);
            if (menu.Items.Count > 0 && menu.Items[0] is MenuItem viewDiffItem)
            {
                viewDiffItem.Header = ResolveViewDifferencesHeader(diffs.Count);
            }
        }

        internal static string ResolveViewDifferencesHeader(int selectedDiffCount)
            => selectedDiffCount > 1 ? "View Selected Differences" : "View Differences";

        private async void CtxViewDiff_Click(object sender, RoutedEventArgs e)
        {
            var diffs = ResolveBatchDiffs(sender);
            if (diffs.Count > 1 && _diffViewService != null)
            {
                await _diffViewService.ShowBatchWadDiffAsync(diffs, 0, _oldPath, _newPath, this, _sourceJsonPath);
                return;
            }

            await OpenDiffForItemAsync(diffs.Count == 1 ? diffs[0] : ResolveCtxDiff(sender));
        }

        private async void CtxExtractRaw_Click(object sender, RoutedEventArgs e)
        {
            var diffs = ResolveBatchDiffs(sender);
            if (diffs.Count > 0) await HandleBatchExportAsync(diffs, smart: false);
        }

        private async void CtxSaveSmart_Click(object sender, RoutedEventArgs e)
        {
            var diffs = ResolveBatchDiffs(sender);
            if (diffs.Count > 0) await HandleBatchExportAsync(diffs, smart: true);
        }

        private async void CtxCopyName_Click(object sender, RoutedEventArgs e)
        {
            var diffs = ResolveBatchDiffs(sender);
            var top = TopLevel.GetTopLevel(this);
            if (diffs.Count > 0 && top?.Clipboard != null)
            {
                await top.Clipboard.SetTextAsync(string.Join(Environment.NewLine, diffs.Select(d => d.FileName)));
            }
        }

        private async void CtxCopyPath_Click(object sender, RoutedEventArgs e)
        {
            var diffs = ResolveBatchDiffs(sender);
            var top = TopLevel.GetTopLevel(this);
            if (diffs.Count > 0 && top?.Clipboard != null)
            {
                await top.Clipboard.SetTextAsync(string.Join(Environment.NewLine, diffs.Select(d => d.DisplayPath)));
            }
        }

        private async void ReloadHashes_Click(object sender, RoutedEventArgs e)
        {
            if (_hashResolverService == null) return;
            try
            {
                _logService?.Log("Reloading hash dictionaries...");
                await _hashResolverService.ForceReloadHashesAsync();
                ResolveMissingPaths();
                RefreshAllData();
                _logService?.LogSuccess("Hashes reloaded and comparison results refreshed.");
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Failed to reload hashes.");
            }
        }

        private async void SaveHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_comparisonHistoryService == null || _allDiffs.Count == 0) return;
            try
            {
                var inputDlg = new InputDialog();
                inputDlg.Initialize("Save Comparison to History", "Enter a descriptive name for this comparison:", $"Comparison {_version ?? DateTime.Now.ToString("yyyy-MM-dd")}");
                if (await inputDlg.ShowDialog<bool?>(this) == true && !string.IsNullOrWhiteSpace(inputDlg.InputText))
                {
                    var result = await _comparisonHistoryService.EnsureArchivedAsync(_allDiffs, _oldPath, _newPath, _version, inputDlg.InputText.Trim());
                    if (result.AlreadyArchived)
                    {
                        _logService?.Log("This comparison is already archived in History.");
                    }
                    else
                    {
                        _logService?.LogSuccess($"Comparison saved to History as '{inputDlg.InputText.Trim()}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Failed to save comparison to History.");
                await _messageBoxService.ShowErrorAsync("History Error", ex.Message, this);
            }
        }

        private async void ExportReport_Click(object sender, RoutedEventArgs e)
        {
            if (_reportGenerationService == null || _allDiffs.Count == 0) return;
            try
            {
                await _reportGenerationService.GenerateReportAsync(_allDiffs, _oldPath, _newPath);
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Failed to export comparison report.");
                await _messageBoxService.ShowErrorAsync("Export Report Error", ex.Message, this);
            }
        }
    }
}
