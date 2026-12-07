using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Material.Icons;
using Material.Icons.Avalonia;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Explorer.Tree;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Views
{
    public partial class ExplorerWindow : UserControl
    {
        private readonly ExplorerPreviewService _explorerPreviewService;
        private readonly LogService _logService;
        private CancellationTokenSource _galleryThumbCts;
        private bool _isGalleryOpen;
        private bool _isBreadcrumbVisible = true;
        private FileSystemNodeModel _currentBreadcrumbNode;
        private FileSystemNodeModel _currentGalleryFolder;
        private List<FileGridViewModel> _allGalleryItems = new();
        private List<FileGridViewModel> _filteredGalleryItems = new();
        private readonly List<FileGridViewModel> _selectedGalleryItems = new();
        private FileGridViewModel _galleryAnchorItem;
        private string _activeGalleryFilter = "All";

        private static readonly IBrush CrumbNormalFg = new SolidColorBrush(Color.Parse("#94A3B8"));
        private static readonly IBrush CrumbActiveFg = new SolidColorBrush(Color.Parse("#F1F5F9"));
        private static readonly IBrush CrumbChevronFg = new SolidColorBrush(Color.Parse("#475569"));

        public ExplorerWindow(
            LogService logService,
            CustomMessageBoxService customMessageBoxService,
            WadContentProvider wadContentProvider,
            WadNodeLoaderService wadNodeLoaderService,
            WadSearchBoxService wadSearchBoxService,
            DiffViewService diffViewService,
            DirectoriesCreator directoriesCreator,
            AppSettings appSettings,
            TreeBuilderService treeBuilderService,
            TreeUIManager treeUIManager,
            AudioBankService audioBankService,
            AudioBankLinkerService audioBankLinkerService,
            HashResolverService hashResolverService,
            VersionService versionService,
            TaskCancellationManager taskCancellationManager,
            FavoritesManager favoritesManager,
            ImageMergerService imageMergerService,
            MonitoredFilesService monitoredFilesService,
            BackupManager backupManager,
            AssetWatcherService assetWatcherService,
            ProgressUIManager progressUIManager,
            ExtractionService extractionService,
            ExplorerPreviewService explorerPreviewService)
        {
            InitializeComponent();
            _explorerPreviewService = explorerPreviewService;
            _logService = logService;

            FileExplorer.LogService = logService;
            FileExplorer.CustomMessageBoxService = customMessageBoxService;
            FileExplorer.WadContentProvider = wadContentProvider;
            FileExplorer.WadNodeLoaderService = wadNodeLoaderService;
            FileExplorer.WadSearchBoxService = wadSearchBoxService;
            FileExplorer.DiffViewService = diffViewService;
            FileExplorer.DirectoriesCreator = directoriesCreator;
            FileExplorer.AppSettings = appSettings;
            FileExplorer.TreeBuilderService = treeBuilderService;
            FileExplorer.TreeUIManager = treeUIManager;
            FileExplorer.AudioBankService = audioBankService;
            FileExplorer.AudioBankLinkerService = audioBankLinkerService;
            FileExplorer.HashResolverService = hashResolverService;
            FileExplorer.VersionService = versionService;
            FileExplorer.TaskCancellationManager = taskCancellationManager;
            FileExplorer.FavoritesManager = favoritesManager;
            FileExplorer.ImageMergerService = imageMergerService;
            FileExplorer.MonitoredFilesService = monitoredFilesService;
            FileExplorer.BackupManager = backupManager;
            FileExplorer.AssetWatcherService = assetWatcherService;
            FileExplorer.ProgressUIManager = progressUIManager;
            FileExplorer.ExtractionService = extractionService;
            FileExplorer.ExplorerPreviewService = explorerPreviewService;

            FilePreviewer.LogService = logService;
            FilePreviewer.CustomMessageBoxService = customMessageBoxService;
            FilePreviewer.DirectoriesCreator = directoriesCreator;
            FilePreviewer.ExplorerPreviewService = explorerPreviewService;
            FilePreviewer.TreeUIManager = treeUIManager;
            FilePreviewer.ImageMergerService = imageMergerService;

            FileExplorer.FilePreviewer = FilePreviewer;
            FilePreviewer.FileExplorer = FileExplorer;

            FileExplorer.GridModeChanged += OnGridModeChanged;
            FileExplorer.ActiveFolderChanged += OnActiveFolderChanged;
            FileExplorer.ActiveFileSelected += OnActiveFileSelected;
            FileExplorer.BreadcrumbNodeChanged += OnBreadcrumbNodeChanged;
            FileExplorer.BreadcrumbVisibilityChanged += OnBreadcrumbVisibilityChanged;

            RebuildBreadcrumbBar();
        }

        private void OnBreadcrumbVisibilityChanged(bool isVisible)
        {
            _isBreadcrumbVisible = isVisible;
            RebuildBreadcrumbBar();
        }

        private void OnBreadcrumbNodeChanged(FileSystemNodeModel node)
        {
            _currentBreadcrumbNode = node;
            RebuildBreadcrumbBar();
        }

        private void RebuildBreadcrumbBar()
        {
            BreadcrumbSegmentsPanel.Children.Clear();
            if (!_isBreadcrumbVisible || _currentBreadcrumbNode == null)
            {
                BreadcrumbHeaderBar.IsVisible = false;
                return;
            }

            var chain = new List<FileSystemNodeModel>();
            for (var cur = _currentBreadcrumbNode; cur != null; cur = cur.Parent)
            {
                chain.Add(cur);
            }
            chain.Reverse();

            for (int i = 0; i < chain.Count; i++)
            {
                var segmentNode = chain[i];
                bool isLast = i == chain.Count - 1;

                if (i > 0)
                {
                    BreadcrumbSegmentsPanel.Children.Add(new MaterialIcon
                    {
                        Kind = MaterialIconKind.ChevronRight,
                        Width = 12,
                        Height = 12,
                        Foreground = CrumbChevronFg,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                var btn = new Button
                {
                    Classes = { "ghost" },
                    Padding = new Thickness(5, 2),
                    CornerRadius = new CornerRadius(4),
                    Tag = segmentNode,
                    Content = new TextBlock
                    {
                        Text = segmentNode.Name,
                        FontSize = 11.5,
                        FontWeight = isLast ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = isLast ? CrumbActiveFg : CrumbNormalFg,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                btn.Click += BreadcrumbSegment_Click;
                BreadcrumbSegmentsPanel.Children.Add(btn);
            }

            BreadcrumbHeaderBar.IsVisible = chain.Count > 0;
        }

        private async void BreadcrumbSegment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is FileSystemNodeModel targetNode)
            {
                await FileExplorer.NavigateToNodeFromBreadcrumbAsync(targetNode);
            }
        }

        private async void CopyBreadcrumbPath_Click(object sender, RoutedEventArgs e)
        {
            if (_currentBreadcrumbNode == null) return;
            string path = _currentBreadcrumbNode.VirtualPath ?? _currentBreadcrumbNode.Name;
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard != null && !string.IsNullOrEmpty(path))
            {
                await top.Clipboard.SetTextAsync(path);
                _logService?.Log($"Copied path: {path}");
            }
        }

        private void OnGridModeChanged(bool isOpen, FileSystemNodeModel activeFolder)
        {
            _isGalleryOpen = isOpen;
            if (isOpen)
            {
                GridGalleryPane.IsVisible = true;
                PopulateGallery(activeFolder);
            }
            else
            {
                GridGalleryPane.IsVisible = false;
                ClearGallery();
            }
        }

        private void OnActiveFolderChanged(FileSystemNodeModel folderNode)
        {
            if (_isGalleryOpen)
            {
                GridGalleryPane.IsVisible = true;
                PopulateGallery(folderNode);
            }
        }

        private void OnActiveFileSelected(FileSystemNodeModel fileNode)
        {
            // Hide Gallery overlay when inspecting a file so Previewer gets the full 60% right pane
            if (GridGalleryPane.IsVisible)
            {
                GridGalleryPane.IsVisible = false;
            }
        }

        private void PopulateGallery(FileSystemNodeModel folderNode)
        {
            ClearGallery();
            if (folderNode == null) return;

            var target = FileSystemNodeModel.CanHaveChildren(folderNode.Type)
                ? folderNode
                : folderNode.Parent ?? folderNode;

            _currentGalleryFolder = target;
            BtnGalleryUp.IsEnabled = target.Parent != null;
            TxtGalleryFolder.Text = target.Name ?? "Gallery";
            var children = target.Children?
                .Where(c => c.Name != "Loading...")
                .ToList() ?? new List<FileSystemNodeModel>();
            TxtGalleryCount.Text = children.Count.ToString();

            _galleryThumbCts = new CancellationTokenSource();
            var ct = _galleryThumbCts.Token;

            _allGalleryItems = children.Select(c => new FileGridViewModel(
                c,
                (node, token) => _explorerPreviewService != null
                    ? _explorerPreviewService.GetImagePreviewAsync(node, 112, token)
                    : Task.FromResult<IImage>(null),
                ct,
                ex => _logService?.LogDebug($"Thumbnail skipped: {ex.Message}"))).ToList();

            ApplyGalleryFilter();
        }

        private void ApplyGalleryFilter()
        {
            ClearGallerySelection();
            _galleryAnchorItem = null;
            _filteredGalleryItems = _activeGalleryFilter == "All"
                ? _allGalleryItems.ToList()
                : _allGalleryItems.Where(i => SupportedFileTypes.MatchesFilter(_activeGalleryFilter, i.Node.Extension)).ToList();

            GalleryItemsControl.ItemsSource = _filteredGalleryItems;
            TxtGalleryCount.Text = _filteredGalleryItems.Count.ToString();
        }

        private void GalleryFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string filter)
            {
                _activeGalleryFilter = filter;
                SetFilterPill(BtnFilterAll, filter == "All");
                SetFilterPill(BtnFilterImages, filter == "Images");
                SetFilterPill(BtnFilterData, filter == "Data");
                SetFilterPill(BtnFilterAudio, filter == "Audio");
                SetFilterPill(BtnFilterModels, filter == "Models");
                ApplyGalleryFilter();
            }
        }

        private static void SetFilterPill(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private void ClearGallerySelection()
        {
            foreach (var item in _selectedGalleryItems) item.IsMultiSelected = false;
            _selectedGalleryItems.Clear();
            GalleryActionBar.IsVisible = false;
        }

        private void UpdateGalleryActionBar()
        {
            int count = _selectedGalleryItems.Count;
            GalleryActionBar.IsVisible = count > 0;
            TxtGallerySelectedCount.Text = count == 1 ? "1 selected" : $"{count} selected";
        }

        private void ClearGallery()
        {
            _galleryThumbCts?.Cancel();
            _galleryThumbCts?.Dispose();
            _galleryThumbCts = null;

            ClearGallerySelection();
            _galleryAnchorItem = null;
            _filteredGalleryItems.Clear();
            foreach (var item in _allGalleryItems) item.Dispose();
            _allGalleryItems.Clear();
            GalleryItemsControl.ItemsSource = null;
            TxtGalleryCount.Text = "0";
        }

        private async void GalleryExtractRaw_Click(object sender, RoutedEventArgs e)
        {
            var nodes = _selectedGalleryItems.Select(i => i.Node).Where(n => n != null).ToList();
            if (nodes.Count > 0) await FileExplorer.ExportNodesBatchAsync(nodes, smart: false);
        }

        private async void GallerySaveSmart_Click(object sender, RoutedEventArgs e)
        {
            var nodes = _selectedGalleryItems.Select(i => i.Node).Where(n => n != null).ToList();
            if (nodes.Count > 0) await FileExplorer.ExportNodesBatchAsync(nodes, smart: true);
        }

        private async void GalleryAddMerger_Click(object sender, RoutedEventArgs e)
        {
            var nodes = _selectedGalleryItems.Select(i => i.Node).Where(n => n != null).ToList();
            if (nodes.Count > 0) await FileExplorer.AddNodesToMergerAsync(nodes);
        }

        private void GalleryClearSelection_Click(object sender, RoutedEventArgs e) => ClearGallerySelection();

        private void CloseGallery_Click(object sender, RoutedEventArgs e)
        {
            FileExplorer.SetGridMode(false);
        }

        private async void GalleryUp_Click(object sender, RoutedEventArgs e)
        {
            if (_currentGalleryFolder?.Parent != null)
            {
                await FileExplorer.ActivateNodeFromGalleryAsync(_currentGalleryFolder.Parent, pinTab: false);
            }
        }

        private void SelectGalleryItem(FileGridViewModel item, bool selected)
        {
            if (item == null) return;
            item.IsMultiSelected = selected;
            if (selected)
            {
                if (!_selectedGalleryItems.Contains(item)) _selectedGalleryItems.Add(item);
            }
            else
            {
                _selectedGalleryItems.Remove(item);
            }
        }

        private void GridGalleryPane_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                foreach (var item in _filteredGalleryItems) SelectGalleryItem(item, true);
                if (_filteredGalleryItems.Count > 0) _galleryAnchorItem = _filteredGalleryItems[0];
                UpdateGalleryActionBar();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _selectedGalleryItems.Count > 0)
            {
                ClearGallerySelection();
                e.Handled = true;
            }
        }

        private void GalleryBackground_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _selectedGalleryItems.Count > 0)
            {
                ClearGallerySelection();
            }
        }

        private async void GalleryItem_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is not Control ctl || ctl.DataContext is not FileGridViewModel item || item.Node == null) return;

            var props = e.GetCurrentPoint(this).Properties;
            GridGalleryPane.Focus();

            if (props.IsRightButtonPressed)
            {
                // Keep multi-selection if right-clicking an already selected card; otherwise select just this card
                if (!item.IsMultiSelected)
                {
                    ClearGallerySelection();
                    _galleryAnchorItem = item;
                }
                return;
            }

            if (!props.IsLeftButtonPressed) return;
            e.Handled = true;

            bool isCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            bool isShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

            if (isShift)
            {
                int targetIdx = _filteredGalleryItems.IndexOf(item);
                int anchorIdx = _galleryAnchorItem != null ? _filteredGalleryItems.IndexOf(_galleryAnchorItem) : -1;

                if (!isCtrl) ClearGallerySelection();

                if (targetIdx >= 0 && anchorIdx >= 0)
                {
                    int start = Math.Min(anchorIdx, targetIdx);
                    int end = Math.Max(anchorIdx, targetIdx);
                    for (int i = start; i <= end; i++)
                    {
                        SelectGalleryItem(_filteredGalleryItems[i], true);
                    }
                }
                else
                {
                    SelectGalleryItem(item, true);
                    _galleryAnchorItem = item;
                }

                UpdateGalleryActionBar();
                return;
            }

            if (isCtrl)
            {
                if (_selectedGalleryItems.Count == 0 && _galleryAnchorItem != null && !ReferenceEquals(_galleryAnchorItem, item))
                {
                    SelectGalleryItem(_galleryAnchorItem, true);
                }

                SelectGalleryItem(item, !item.IsMultiSelected);
                _galleryAnchorItem = item;
                UpdateGalleryActionBar();
                return;
            }

            ClearGallerySelection();
            _galleryAnchorItem = item;
            await FileExplorer.ActivateNodeFromGalleryAsync(item.Node, pinTab: e.ClickCount >= 2);
        }

        // ── Gallery Card Context Menu ────────────────────────────────────
        private FileSystemNodeModel ResolveGalleryContextNode(object sender)
            => ((sender as Control)?.DataContext as FileGridViewModel)?.Node;

        private List<FileSystemNodeModel> ResolveGalleryBatchNodes(object sender)
        {
            var clicked = (sender as Control)?.DataContext as FileGridViewModel;
            if (clicked != null && clicked.IsMultiSelected && _selectedGalleryItems.Count > 0)
            {
                return _selectedGalleryItems.Select(i => i.Node).Where(n => n != null).ToList();
            }
            return clicked?.Node != null ? new List<FileSystemNodeModel> { clicked.Node } : new List<FileSystemNodeModel>();
        }

        private void GalleryCardContextMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var node = ((menu.PlacementTarget as Control)?.DataContext as FileGridViewModel)?.Node;

            bool canViewChanges = node?.ChunkDiff != null && node.Status != DiffStatus.Dependency;
            bool canPin = node != null && !FileSystemNodeModel.CanHaveChildren(node.Type);
            bool isWad = FileExplorer.IsWadSourceMode;
            bool isBackup = FileExplorer.IsBackupMode;

            foreach (var item in menu.Items)
            {
                if (item is Control ctl && ctl.Tag is string tag)
                {
                    switch (tag)
                    {
                        case "ViewChanges":
                        case "ViewChangesSep":
                            ctl.IsVisible = canViewChanges;
                            break;
                        case "PinNode":
                            ctl.IsEnabled = canPin;
                            break;
                        case "AddFavorite":
                            ctl.IsEnabled = isWad && !isBackup;
                            break;
                        case "WatchAsset":
                            ctl.IsEnabled = isWad && !isBackup && node?.Type == NodeType.VirtualFile;
                            break;
                    }
                }
            }
        }

        private async void GalleryCtxViewChanges_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveGalleryContextNode(sender);
            if (node != null) await FileExplorer.ShowNodeChangesAsync(node);
        }

        private async void GalleryCtxPinNode_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveGalleryContextNode(sender);
            if (node != null) await FileExplorer.ActivateNodeFromGalleryAsync(node, pinTab: true);
        }

        private void GalleryCtxAddFavorite_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveGalleryContextNode(sender);
            if (node != null) FileExplorer.AddNodeToFavorites(node);
        }

        private async void GalleryCtxExportSmart_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveGalleryBatchNodes(sender);
            if (nodes.Count > 0) await FileExplorer.ExportNodesBatchAsync(nodes, smart: true);
        }

        private async void GalleryCtxExportRaw_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveGalleryBatchNodes(sender);
            if (nodes.Count > 0) await FileExplorer.ExportNodesBatchAsync(nodes, smart: false);
        }

        private async void GalleryCtxAddMerger_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveGalleryBatchNodes(sender);
            if (nodes.Count > 0) await FileExplorer.AddNodesToMergerAsync(nodes);
        }

        private async void GalleryCtxWatchAsset_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveGalleryContextNode(sender);
            if (node != null) await FileExplorer.WatchNodeAsync(node);
        }

        private async void GalleryCtxCopyPath_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveGalleryBatchNodes(sender);
            if (nodes.Count == 0) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard != null)
            {
                string text = string.Join(Environment.NewLine, nodes.Select(n => n.VirtualPath ?? n.Name));
                await top.Clipboard.SetTextAsync(text);
                _logService?.Log(nodes.Count == 1 ? $"Copied path: {text}" : $"Copied {nodes.Count} paths.");
            }
        }

        public async Task InitializeWithMode(string mode)
        {
            if (FileExplorer != null)
            {
                await FileExplorer.InitializeWithMode(mode);
            }
        }

        public void CleanupResources()
        {
            FileExplorer.GridModeChanged -= OnGridModeChanged;
            FileExplorer.ActiveFolderChanged -= OnActiveFolderChanged;
            FileExplorer.ActiveFileSelected -= OnActiveFileSelected;
            FileExplorer.BreadcrumbNodeChanged -= OnBreadcrumbNodeChanged;
            FileExplorer.BreadcrumbVisibilityChanged -= OnBreadcrumbVisibilityChanged;
            ClearGallery();

            FileExplorer?.CleanupResources();
            FilePreviewer?.CleanupResources();

            if (FileExplorer != null) FileExplorer.FilePreviewer = null;
            if (FilePreviewer != null) FilePreviewer.FileExplorer = null;
        }
    }
}
