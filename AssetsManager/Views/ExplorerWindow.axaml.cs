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
        private readonly List<FileGridViewModel> _selectedGalleryItems = new();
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
            var filtered = _activeGalleryFilter == "All"
                ? _allGalleryItems
                : _allGalleryItems.Where(i => SupportedFileTypes.MatchesFilter(_activeGalleryFilter, i.Node.Extension)).ToList();

            GalleryItemsControl.ItemsSource = filtered;
            TxtGalleryCount.Text = filtered.Count.ToString();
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

        private async void GalleryItem_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control ctl && ctl.DataContext is FileGridViewModel item && item.Node != null)
            {
                bool isCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                bool isShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

                if (isCtrl || isShift)
                {
                    item.IsMultiSelected = !item.IsMultiSelected;
                    if (item.IsMultiSelected)
                    {
                        if (!_selectedGalleryItems.Contains(item)) _selectedGalleryItems.Add(item);
                    }
                    else
                    {
                        _selectedGalleryItems.Remove(item);
                    }
                    UpdateGalleryActionBar();
                    return;
                }

                ClearGallerySelection();
                await FileExplorer.ActivateNodeFromGalleryAsync(item.Node, pinTab: e.ClickCount >= 2);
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
