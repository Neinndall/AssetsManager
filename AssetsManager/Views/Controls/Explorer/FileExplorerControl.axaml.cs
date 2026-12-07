using System;
using System.Collections.Generic;
using System.Collections.Specialized;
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
using Material.Icons;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Explorer.Tree;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Controls.Explorer
{
    public partial class FileExplorerControl : UserControl
    {
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public WadContentProvider WadContentProvider { get; set; }
        public WadNodeLoaderService WadNodeLoaderService { get; set; }
        public WadSearchBoxService WadSearchBoxService { get; set; }
        public DiffViewService DiffViewService { get; set; }
        public DirectoriesCreator DirectoriesCreator { get; set; }
        public AppSettings AppSettings { get; set; }
        public TreeBuilderService TreeBuilderService { get; set; }
        public TreeUIManager TreeUIManager { get; set; }
        public AudioBankService AudioBankService { get; set; }
        public AudioBankLinkerService AudioBankLinkerService { get; set; }
        public HashResolverService HashResolverService { get; set; }
        public VersionService VersionService { get; set; }
        public TaskCancellationManager TaskCancellationManager { get; set; }
        public FavoritesManager FavoritesManager { get; set; }
        public ImageMergerService ImageMergerService { get; set; }
        public MonitoredFilesService MonitoredFilesService { get; set; }
        public BackupManager BackupManager { get; set; }
        public AssetWatcherService AssetWatcherService { get; set; }
        public ProgressUIManager ProgressUIManager { get; set; }
        public ExtractionService ExtractionService { get; set; }
        public ExplorerPreviewService ExplorerPreviewService { get; set; }
        public FilePreviewerControl FilePreviewer { get; set; }

        public ObservableRangeCollection<FileSystemNodeModel> RootNodes { get; } = new();

        public event Action<bool, FileSystemNodeModel> GridModeChanged;
        public event Action<FileSystemNodeModel> ActiveFolderChanged;
        public event Action<FileSystemNodeModel> ActiveFileSelected;
        public event Action<FileSystemNodeModel> BreadcrumbNodeChanged;
        public event Action<bool> BreadcrumbVisibilityChanged;

        private string _currentRootPath;
        private string _currentMode = "PBE";
        private string _previousSourceMode = "PBE";
        private bool _isBackupMode;
        private bool _isBackupSortingEnabled;
        private string _backupJsonPath;
        private string _newLolPath;
        private string _oldLolPath;
        private bool _isGridMode;
        private bool _isBreadcrumbEnabled = true;
        private bool _isFavoritesEnabled = true;
        private bool _isFavoritesExpanded = true;
        private CancellationTokenSource _loadCts;
        private int _loadGeneration;
        private bool _isLoading;
        private CancellationTokenSource _searchDebounceCts;
        private readonly HashSet<FileSystemNodeModel> _expandedAudioBanks = new();
        private readonly HashSet<FileSystemNodeModel> _loadingNodes = new();
        private readonly HashSet<TreeViewItem> _wiredContainers = new();
        private readonly HashSet<FileSystemNodeModel> _multiSelectedNodes = new();
        private FileSystemNodeModel _selectionAnchorNode;

        public bool IsBackupMode => _isBackupMode;
        public bool IsWadSourceMode => _currentMode is "PBE" or "LIVE";

        public FileExplorerControl()
        {
            InitializeComponent();
            FileTreeView.ItemsSource = RootNodes;
            FileTreeView.ContainerPrepared += FileTreeView_ContainerPrepared;
            FileTreeView.AddHandler(InputElement.PointerPressedEvent, FileTreeView_PointerPressed, RoutingStrategies.Tunnel);
            Loaded += FileExplorerControl_Loaded;
            Unloaded += FileExplorerControl_Unloaded;
        }

        private void FileTreeView_ContainerPrepared(object sender, ContainerPreparedEventArgs e)
        {
            if (e.Container is TreeViewItem tvi && _wiredContainers.Add(tvi))
            {
                tvi.PropertyChanged += TreeViewItem_PropertyChanged;
                tvi.ContainerPrepared += FileTreeView_ContainerPrepared;
            }
        }

        private async void TreeViewItem_PropertyChanged(object sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TreeViewItem.IsExpandedProperty &&
                sender is TreeViewItem tvi &&
                tvi.IsExpanded &&
                tvi.DataContext is FileSystemNodeModel node)
            {
                await EnsureChildrenLoadedAsync(node);
            }
        }

        private async Task EnsureChildrenLoadedAsync(FileSystemNodeModel node)
        {
            if (node == null) return;

            if (IsAudioBankNode(node))
            {
                if (_expandedAudioBanks.Add(node) && TreeBuilderService != null)
                {
                    await TreeBuilderService.ExpandAudioBankAsync(node, RootNodes, _currentRootPath, _newLolPath, _oldLolPath);
                }
                return;
            }

            if (WadNodeLoaderService == null) return;

            bool needsLazyLoad = node.Children.Count == 1 && node.Children[0].Name == "Loading...";
            if (!needsLazyLoad || !_loadingNodes.Add(node)) return;

            try
            {
                var loadedChildren = await WadNodeLoaderService.LoadChildrenAsync(node, _loadCts?.Token ?? CancellationToken.None);
                node.Children.ReplaceRange(loadedChildren);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to expand '{node.Name}'.");
            }
            finally
            {
                _loadingNodes.Remove(node);
            }
        }

        private async void FileExplorerControl_Loaded(object sender, RoutedEventArgs e)
        {
            WireFavorites();
            if (!_isLoading && RootNodes.Count == 0 && !string.IsNullOrEmpty(_currentMode))
            {
                await InitializeWithMode(_currentMode);
            }
        }

        private void FileExplorerControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (FavoritesManager?.Favorites != null)
            {
                FavoritesManager.Favorites.CollectionChanged -= OnFavoritesChanged;
            }
        }

        private void WireFavorites()
        {
            if (FavoritesManager?.Favorites == null) return;
            FavoritesManager.Favorites.CollectionChanged -= OnFavoritesChanged;
            FavoritesManager.Favorites.CollectionChanged += OnFavoritesChanged;
            FavoritesItems.ItemsSource = FavoritesManager.Favorites;
            RefreshFavoritesVisibility();
        }

        private void OnFavoritesChanged(object sender, NotifyCollectionChangedEventArgs e)
            => Dispatcher.UIThread.Post(RefreshFavoritesVisibility);

        private void RefreshFavoritesVisibility()
        {
            int count = FavoritesManager?.Favorites?.Count ?? 0;
            bool showFavorites = !_isBackupMode && _isFavoritesEnabled && count > 0;
            FavoritesSection.IsVisible = showFavorites;
            TxtFavCount.Text = count.ToString();
            FavoritesScroll.IsVisible = showFavorites && _isFavoritesExpanded;
            IconFavChevron.Kind = _isFavoritesExpanded ? MaterialIconKind.ChevronDown : MaterialIconKind.ChevronRight;
            IconFavoritesToggle.Kind = _isFavoritesEnabled ? MaterialIconKind.Star : MaterialIconKind.StarOutline;
        }

        private void ClearBackupModeState()
        {
            _isBackupMode = false;
            _backupJsonPath = null;
            _newLolPath = null;
            _oldLolPath = null;
            ResultModeBanner.IsVisible = false;
            IconLoadResults.Foreground = new SolidColorBrush(Color.Parse("#F59E0B"));
            RefreshFavoritesVisibility();
        }

        public async Task InitializeWithMode(string mode)
        {
            string normalized = (mode ?? "PBE").Replace("Explorer_", string.Empty, StringComparison.OrdinalIgnoreCase).Trim().ToUpperInvariant();
            if (normalized is not ("PBE" or "LIVE" or "LOCAL"))
            {
                normalized = AppSettings?.PreferredClient == PreferredClient.LIVE ? "LIVE" : "PBE";
            }

            ClearBackupModeState();
            _currentMode = normalized;
            _previousSourceMode = normalized;
            UpdateModeButtons(normalized);

            if (normalized == "PBE")
            {
                string path = AppSettings?.LolPbeDirectory;
                await MountSourceAsync(path, isWadMode: true, label: "PBE");
            }
            else if (normalized == "LIVE")
            {
                string path = AppSettings?.LolLiveDirectory;
                await MountSourceAsync(path, isWadMode: true, label: "LIVE");
            }
            else
            {
                string path = DirectoriesCreator?.AssetsDownloadedPath;
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                    path = DirectoriesCreator?.AppDirectory;
                await MountSourceAsync(path, isWadMode: false, label: "LOCAL");
            }
        }

        private void UpdateModeButtons(string mode)
        {
            SetPillActive(BtnModePbe, mode == "PBE");
            SetPillActive(BtnModeLive, mode == "LIVE");
            SetPillActive(BtnModeLocal, mode == "LOCAL");
        }

        private static void SetPillActive(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private async Task MountSourceAsync(string rootPath, bool isWadMode, string label)
        {
            if (TreeBuilderService == null) return;

            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;
            int myGen = ++_loadGeneration;
            _isLoading = true;

            _expandedAudioBanks.Clear();
            ClearMultiSelection();
            _selectionAnchorNode = null;
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();
            _currentRootPath = rootPath;

            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                LoadingOverlay.IsVisible = false;
                EmptyTreeState.IsVisible = true;
                LogService?.LogWarning($"Explorer source path for {label} is not configured or does not exist.");
                return;
            }

            EmptyTreeState.IsVisible = false;
            LoadingOverlay.IsVisible = true;
            TxtLoadingStatus.Text = isWadMode ? $"Scanning {label} WAD archives..." : $"Scanning {Path.GetFileName(rootPath)}...";

            try
            {
                ObservableRangeCollection<FileSystemNodeModel> loaded;
                if (isWadMode)
                {
                    var prefDir = AppSettings?.PreferredDirectory ?? PreferredDirectory.All;
                    loaded = await TreeBuilderService.BuildWadTreeAsync(
                        rootPath,
                        ct,
                        prefDir,
                        onScanningProgress: msg => Dispatcher.UIThread.Post(() => TxtLoadingStatus.Text = msg),
                        onMountingProgress: msg => Dispatcher.UIThread.Post(() => TxtLoadingStatus.Text = msg));
                }
                else
                {
                    loaded = await TreeBuilderService.BuildDirectoryTreeAsync(
                        rootPath,
                        ct,
                        onScanningProgress: msg => Dispatcher.UIThread.Post(() => TxtLoadingStatus.Text = msg),
                        onMountingProgress: msg => Dispatcher.UIThread.Post(() => TxtLoadingStatus.Text = msg));
                }

                ct.ThrowIfCancellationRequested();
                RootNodes.ReplaceRange(loaded);
                WadSearchBoxService?.RebuildIndex(RootNodes);
                EmptyTreeState.IsVisible = RootNodes.Count == 0;
                LogService?.LogDebug($"Explorer mounted {label}: {rootPath}");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to mount Explorer source '{rootPath}'.");
                EmptyTreeState.IsVisible = true;
            }
            finally
            {
                if (myGen == _loadGeneration)
                {
                    _isLoading = false;
                    LoadingOverlay.IsVisible = false;
                }
            }
        }

        private async void LoadPbe_Click(object sender, RoutedEventArgs e) => await InitializeWithMode("PBE");
        private async void LoadLive_Click(object sender, RoutedEventArgs e) => await InitializeWithMode("LIVE");

        private async void LoadLocal_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Select Local Directory to Explore" });
            if (folders.Count > 0)
            {
                ClearBackupModeState();
                _currentMode = "LOCAL";
                _previousSourceMode = "LOCAL";
                UpdateModeButtons("LOCAL");
                await MountSourceAsync(folders[0].Path.LocalPath, isWadMode: false, label: "LOCAL");
            }
        }

        private async void ReloadTree_Click(object sender, RoutedEventArgs e)
        {
            if (_isBackupMode && !string.IsNullOrEmpty(_backupJsonPath))
            {
                await BuildTreeFromBackupAsync(_backupJsonPath);
                return;
            }
            bool isWad = _currentMode is "PBE" or "LIVE";
            await MountSourceAsync(_currentRootPath, isWad, _currentMode);
        }

        private void CollapseAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var root in RootNodes)
            {
                TreeUIManager?.CollapseAll(root);
            }
        }

        private void OpenImageMerger_Click(object sender, RoutedEventArgs e) => ImageMergerService?.ShowWindow();

        private async void LoadResults_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            IStorageFolder startLocation = null;
            if (!string.IsNullOrWhiteSpace(DirectoriesCreator?.WadComparisonSavePath) &&
                Directory.Exists(DirectoriesCreator.WadComparisonSavePath))
            {
                startLocation = await top.StorageProvider.TryGetFolderFromPathAsync(DirectoriesCreator.WadComparisonSavePath);
            }

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select a comparison result file (.json)",
                AllowMultiple = false,
                SuggestedStartLocation = startLocation,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("WadComparison (*.json)") { Patterns = new[] { "*.json" } }
                }
            });

            if (files.Count == 0) return;

            string jsonPath = files[0].Path.LocalPath;
            await BuildTreeFromBackupAsync(jsonPath);
        }

        private async Task BuildTreeFromBackupAsync(string jsonPath)
        {
            if (TreeBuilderService == null || string.IsNullOrWhiteSpace(jsonPath)) return;

            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;
            int myGen = ++_loadGeneration;
            _isLoading = true;

            if (_currentMode is "PBE" or "LIVE" or "LOCAL")
            {
                _previousSourceMode = _currentMode;
            }

            _isBackupMode = true;
            _backupJsonPath = jsonPath;
            _currentMode = "RESULT";
            _currentRootPath = null;
            _newLolPath = null;
            _oldLolPath = null;

            UpdateModeButtons("RESULT");
            ResultModeBanner.IsVisible = true;
            TxtResultFileName.Text = Path.GetFileNameWithoutExtension(jsonPath);
            ToolTip.SetTip(ResultModeBanner, jsonPath);
            IconLoadResults.Foreground = new SolidColorBrush(Color.Parse("#2DD4BF"));
            UpdateBackupSortIcon();
            RefreshFavoritesVisibility();

            _expandedAudioBanks.Clear();
            ClearMultiSelection();
            _selectionAnchorNode = null;
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();

            if (FilePreviewer != null)
            {
                await FilePreviewer.ResetToDefaultStateAsync();
            }

            EmptyTreeState.IsVisible = false;
            LoadingOverlay.IsVisible = true;
            TxtLoadingStatus.Text = "Loading comparison backup...";

            try
            {
                if (HashResolverService?.HasLocalHashCatalogs == true)
                {
                    TxtLoadingStatus.Text = "Loading hash catalogs...";
                    await HashResolverService.LoadAllHashesAsync().WaitAsync(ct);
                }

                ct.ThrowIfCancellationRequested();
                TxtLoadingStatus.Text = "Building backup tree...";

                var (nodes, newLolPath, oldLolPath) = await TreeBuilderService.BuildTreeFromBackupAsync(
                    jsonPath,
                    _isBackupSortingEnabled,
                    ct);

                ct.ThrowIfCancellationRequested();
                _newLolPath = newLolPath;
                _oldLolPath = oldLolPath;

                RootNodes.ReplaceRange(nodes);
                WadSearchBoxService?.RebuildIndex(RootNodes);
                EmptyTreeState.IsVisible = RootNodes.Count == 0;
                LogService?.LogDebug($"Explorer mounted comparison backup: {jsonPath}");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to build tree from backup '{jsonPath}'.");
                EmptyTreeState.IsVisible = true;
                var top = TopLevel.GetTopLevel(this);
                CustomMessageBoxService?.ShowError("Load Results", $"Failed to build tree from backup: {ex.Message}", top as Window ?? App.MainWindowInstance);
            }
            finally
            {
                if (myGen == _loadGeneration)
                {
                    _isLoading = false;
                    LoadingOverlay.IsVisible = false;
                }
            }
        }

        private async void ToggleBackupSort_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBackupMode || string.IsNullOrEmpty(_backupJsonPath)) return;
            _isBackupSortingEnabled = !_isBackupSortingEnabled;
            UpdateBackupSortIcon();
            await BuildTreeFromBackupAsync(_backupJsonPath);
        }

        private void UpdateBackupSortIcon()
        {
            IconBackupSort.Foreground = new SolidColorBrush(Color.Parse(_isBackupSortingEnabled ? "#2DD4BF" : "#94A3B8"));
        }

        private async void ExitResultMode_Click(object sender, RoutedEventArgs e)
        {
            if (FilePreviewer != null)
            {
                await FilePreviewer.ResetToDefaultStateAsync();
            }
            await InitializeWithMode(_previousSourceMode);
        }

        private void ToggleBreadcrumb_Click(object sender, RoutedEventArgs e)
        {
            _isBreadcrumbEnabled = !_isBreadcrumbEnabled;
            IconBreadcrumbToggle.Foreground = new SolidColorBrush(Color.Parse(_isBreadcrumbEnabled ? "#38BDF8" : "#64748B"));
            BreadcrumbVisibilityChanged?.Invoke(_isBreadcrumbEnabled);
        }

        public async Task NavigateToNodeFromBreadcrumbAsync(FileSystemNodeModel targetNode)
        {
            if (targetNode == null) return;
            if (FileSystemNodeModel.CanHaveChildren(targetNode.Type))
            {
                await EnsureChildrenLoadedAsync(targetNode);
                targetNode.IsExpanded = true;
            }
            if (TreeUIManager != null)
            {
                await TreeUIManager.SelectAndFocusNodeAsync(FileTreeView, RootNodes, targetNode);
            }
            UpdateBreadcrumb(targetNode);
            if (_isGridMode && FileSystemNodeModel.CanHaveChildren(targetNode.Type))
            {
                ActiveFolderChanged?.Invoke(targetNode);
            }
        }

        private void ToggleFavoritesVisible_Click(object sender, RoutedEventArgs e)
        {
            _isFavoritesEnabled = !_isFavoritesEnabled;
            IconFavoritesToggle.Foreground = new SolidColorBrush(Color.Parse(_isFavoritesEnabled ? "#F59E0B" : "#64748B"));
            RefreshFavoritesVisibility();
        }

        public void SetGridMode(bool enabled)
        {
            _isGridMode = enabled;
            IconGridToggle.Foreground = new SolidColorBrush(Color.Parse(_isGridMode ? "#38BDF8" : "#94A3B8"));
            var activeNode = FileTreeView.SelectedItem as FileSystemNodeModel ?? RootNodes.FirstOrDefault();
            GridModeChanged?.Invoke(_isGridMode, activeNode);
        }

        private async void ToggleGridMode_Click(object sender, RoutedEventArgs e)
        {
            bool next = !_isGridMode;
            if (next)
            {
                var activeNode = FileTreeView.SelectedItem as FileSystemNodeModel ?? RootNodes.FirstOrDefault();
                if (activeNode != null && FileSystemNodeModel.CanHaveChildren(activeNode.Type))
                {
                    await EnsureChildrenLoadedAsync(activeNode);
                }
            }
            SetGridMode(next);
        }

        public async Task ActivateNodeFromGalleryAsync(FileSystemNodeModel node, bool pinTab)
        {
            if (node == null) return;
            if (FileSystemNodeModel.CanHaveChildren(node.Type))
            {
                await EnsureChildrenLoadedAsync(node);
                node.IsExpanded = true;
                UpdateBreadcrumb(node);
                ActiveFolderChanged?.Invoke(node);
            }
            else
            {
                await SelectAndPreviewNodeAsync(node, pinTab: pinTab);
            }
        }

        private void ToggleFavoritesSection_Click(object sender, RoutedEventArgs e)
        {
            _isFavoritesExpanded = !_isFavoritesExpanded;
            RefreshFavoritesVisibility();
        }

        private async void FavoriteItem_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.Source is Visual v && (v is Button || v.FindAncestorOfType<Button>() != null)) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (sender is Control ctl && ctl.DataContext is FavoriteItemModel fav && !string.IsNullOrEmpty(fav.VirtualPath))
            {
                try
                {
                    var found = await WadSearchBoxService.NavigateToPathAsync(fav.VirtualPath, RootNodes);
                    if (found != null)
                    {
                        await TreeUIManager.SelectAndFocusNodeAsync(FileTreeView, RootNodes, found);
                        await SelectAndPreviewNodeAsync(found, pinTab: false);
                    }
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Failed to navigate to favorite.");
                }
            }
        }

        private void RemoveFavorite_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is FavoriteItemModel fav)
            {
                FavoritesManager?.RemoveFavorite(fav);
            }
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            string query = TxtSearch.Text ?? string.Empty;
            BtnClearSearch.IsVisible = !string.IsNullOrEmpty(query);

            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();
            _searchDebounceCts = new CancellationTokenSource();
            var ct = _searchDebounceCts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(280, ct);
                    await Dispatcher.UIThread.InvokeAsync(async () => await ExecuteSearchAsync(query));
                }
                catch (OperationCanceledException) { }
            }, ct);
        }

        private async void TxtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _searchDebounceCts?.Cancel();
                await ExecuteSearchAsync(TxtSearch.Text ?? string.Empty);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                TxtSearch.Text = string.Empty;
                e.Handled = true;
            }
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e) => TxtSearch.Text = string.Empty;

        private async Task ExecuteSearchAsync(string query)
        {
            if (WadSearchBoxService == null || RootNodes.Count == 0) return;
            var currentSelected = FileTreeView.SelectedItem as FileSystemNodeModel;
            var navTarget = await WadSearchBoxService.PerformSearchAsync(query, RootNodes, currentSelected);
            if (navTarget != null)
            {
                await TreeUIManager.SelectAndFocusNodeAsync(FileTreeView, RootNodes, navTarget, focusNode: false);
            }
            else if (!string.IsNullOrWhiteSpace(query))
            {
                await TreeUIManager.ScrollToStartAsync(FileTreeView);
            }
        }

        private async void FileTreeView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FileTreeView.SelectedItem is FileSystemNodeModel node)
            {
                UpdateBreadcrumb(node);
                if (_isGridMode && FileSystemNodeModel.CanHaveChildren(node.Type))
                {
                    await EnsureChildrenLoadedAsync(node);
                    ActiveFolderChanged?.Invoke(node);
                }

                if (IsAudioBankNode(node)) return;

                await SelectAndPreviewNodeAsync(node, pinTab: false);
            }
        }

        private void ClearMultiSelection()
        {
            foreach (var n in _multiSelectedNodes)
            {
                n.IsMultiSelected = false;
            }
            _multiSelectedNodes.Clear();
        }

        private void SetNodeMultiSelected(FileSystemNodeModel node, bool selected)
        {
            if (node == null) return;
            node.IsMultiSelected = selected;
            if (selected) _multiSelectedNodes.Add(node);
            else _multiSelectedNodes.Remove(node);
        }

        private List<FileSystemNodeModel> CollectVisibleTreeNodes()
        {
            var result = new List<FileSystemNodeModel>();
            void Walk(IEnumerable<FileSystemNodeModel> nodes)
            {
                if (nodes == null) return;
                foreach (var n in nodes)
                {
                    if (!n.IsVisible || n.Name == "Loading...") continue;
                    result.Add(n);
                    if (n.IsExpanded && n.HasLoadedChildren)
                    {
                        Walk(n.LoadedChildren);
                    }
                }
            }
            Walk(RootNodes);
            return result;
        }

        private void FileTreeView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                var visible = CollectVisibleTreeNodes();
                foreach (var n in visible) SetNodeMultiSelected(n, true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _multiSelectedNodes.Count > 0)
            {
                ClearMultiSelection();
                e.Handled = true;
            }
        }

        private async void FileTreeView_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(this).Properties;
            if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed) return;

            if (e.Source is Visual v)
            {
                if (v is Button or ToggleButton || v.FindAncestorOfType<Button>() != null || v.FindAncestorOfType<ToggleButton>() != null)
                    return;

                var tvi = v as TreeViewItem ?? v.FindAncestorOfType<TreeViewItem>();
                if (tvi?.DataContext is FileSystemNodeModel node)
                {
                    if (props.IsRightButtonPressed)
                    {
                        // Preserve existing multi-selection when right-clicking a selected item
                        if (!_multiSelectedNodes.Contains(node))
                        {
                            ClearMultiSelection();
                            _selectionAnchorNode = node;
                            FileTreeView.SelectedItem = node;
                        }
                        return;
                    }

                    bool isCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                    bool isShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

                    if (isShift)
                    {
                        var visible = CollectVisibleTreeNodes();
                        var anchor = _selectionAnchorNode ?? FileTreeView.SelectedItem as FileSystemNodeModel;
                        int targetIdx = visible.IndexOf(node);
                        int anchorIdx = anchor != null ? visible.IndexOf(anchor) : -1;

                        if (!isCtrl) ClearMultiSelection();

                        if (targetIdx >= 0 && anchorIdx >= 0)
                        {
                            int start = Math.Min(anchorIdx, targetIdx);
                            int end = Math.Max(anchorIdx, targetIdx);
                            for (int i = start; i <= end; i++)
                            {
                                SetNodeMultiSelected(visible[i], true);
                            }
                        }
                        else
                        {
                            SetNodeMultiSelected(node, true);
                            _selectionAnchorNode = node;
                        }

                        FileTreeView.SelectedItem = node;
                        e.Handled = true;
                        return;
                    }

                    if (isCtrl)
                    {
                        if (_multiSelectedNodes.Count == 0 &&
                            FileTreeView.SelectedItem is FileSystemNodeModel prevSelected &&
                            !ReferenceEquals(prevSelected, node))
                        {
                            SetNodeMultiSelected(prevSelected, true);
                        }

                        SetNodeMultiSelected(node, !node.IsMultiSelected);
                        _selectionAnchorNode = node;
                        FileTreeView.SelectedItem = node;
                        e.Handled = true;
                        return;
                    }

                    // Normal left click clears multi-selection and sets new anchor
                    if (_multiSelectedNodes.Count > 0) ClearMultiSelection();
                    _selectionAnchorNode = node;

                    if (IsAudioBankNode(node))
                    {
                        FileTreeView.SelectedItem = node;
                        e.Handled = true;
                        if (!node.IsExpanded)
                        {
                            if (_expandedAudioBanks.Add(node) && TreeBuilderService != null)
                            {
                                await TreeBuilderService.ExpandAudioBankAsync(node, RootNodes, _currentRootPath, _newLolPath, _oldLolPath);
                            }
                            node.IsExpanded = true;
                        }
                        else
                        {
                            node.IsExpanded = false;
                        }
                    }
                    else if (FileSystemNodeModel.CanHaveChildren(node.Type))
                    {
                        FileTreeView.SelectedItem = node;
                        e.Handled = true;
                        if (!node.IsExpanded)
                        {
                            await EnsureChildrenLoadedAsync(node);
                            node.IsExpanded = true;
                        }
                        else
                        {
                            node.IsExpanded = false;
                        }
                    }
                }
            }
        }

        private async void TreeNode_DoubleTapped(object sender, TappedEventArgs e)
        {
            if (sender is Control ctl && ctl.DataContext is FileSystemNodeModel node)
            {
                if (!IsAudioBankNode(node) && !FileSystemNodeModel.CanHaveChildren(node.Type))
                {
                    await SelectAndPreviewNodeAsync(node, pinTab: true);
                }
            }
        }

        private static bool IsAudioBankNode(FileSystemNodeModel node) =>
            node != null &&
            node.Type == NodeType.SoundBank &&
            SupportedFileTypes.IsExpandableAudioBank(node.Name) &&
            node.Children.Count > 0;

        private void UpdateBreadcrumb(FileSystemNodeModel node)
        {
            BreadcrumbNodeChanged?.Invoke(node);
        }

        private async Task SelectAndPreviewNodeAsync(FileSystemNodeModel node, bool pinTab)
        {
            if (FilePreviewer == null || node == null) return;
            if (!FileSystemNodeModel.CanHaveChildren(node.Type) && !IsAudioBankNode(node) && node.Type != NodeType.AudioEvent)
            {
                ActiveFileSelected?.Invoke(node);
            }
            await FilePreviewer.PreviewNodeAsync(node, pinTab);
        }

        public async Task RevealNodeInTreeAsync(FileSystemNodeModel node)
        {
            if (node == null || TreeUIManager == null) return;
            await TreeUIManager.SelectAndFocusNodeAsync(FileTreeView, RootNodes, node, focusNode: false);
        }

        // ── Context Menu Actions ─────────────────────────────────────────
        private FileSystemNodeModel ResolveContextNode(object sender)
            => (sender as Control)?.DataContext as FileSystemNodeModel ?? FileTreeView.SelectedItem as FileSystemNodeModel;

        private void TreeNodeContextMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var node = (menu.PlacementTarget as Control)?.DataContext as FileSystemNodeModel ?? FileTreeView.SelectedItem as FileSystemNodeModel;

            bool canViewChanges = node?.ChunkDiff != null && node.Status != DiffStatus.Dependency;
            bool canPin = node != null && !FileSystemNodeModel.CanHaveChildren(node.Type);
            bool isWadMode = _currentMode is "PBE" or "LIVE";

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
                            ctl.IsEnabled = isWadMode && !_isBackupMode;
                            break;
                        case "WatchAsset":
                            ctl.IsEnabled = isWadMode && !_isBackupMode && node?.Type == NodeType.VirtualFile;
                            break;
                    }
                }
            }
        }

        private async void CtxViewChanges_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveContextNode(sender);
            await ShowNodeChangesAsync(node);
        }

        public async Task ShowNodeChangesAsync(FileSystemNodeModel node)
        {
            if (node?.ChunkDiff == null || node.Status == DiffStatus.Dependency || DiffViewService == null) return;

            string oldPath = _isBackupMode ? null : _oldLolPath;
            string newPath = _isBackupMode ? null : _newLolPath;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            await DiffViewService.ShowWadDiffAsync(node.ChunkDiff, oldPath, newPath, owner, _isBackupMode ? _backupJsonPath : null);
        }

        private List<FileSystemNodeModel> ResolveBatchTargetNodes(object sender)
        {
            var contextNode = ResolveContextNode(sender);
            if (TreeUIManager != null)
            {
                return TreeUIManager.GetSelectedNodes(RootNodes, contextNode);
            }
            return contextNode != null ? new List<FileSystemNodeModel> { contextNode } : new List<FileSystemNodeModel>();
        }

        private async void CtxPinNode_Click(object sender, RoutedEventArgs e)
        {
            var node = ResolveContextNode(sender);
            if (node != null) await SelectAndPreviewNodeAsync(node, pinTab: true);
        }

        private void CtxAddFavorite_Click(object sender, RoutedEventArgs e)
        {
            AddNodeToFavorites(ResolveContextNode(sender));
        }

        public void AddNodeToFavorites(FileSystemNodeModel node)
        {
            if (node == null || FavoritesManager == null || _isBackupMode) return;

            var nodePath = TreeUIManager?.FindNodePath(RootNodes, node);
            string favoritePath = nodePath != null && nodePath.Count > 0
                ? string.Join("/", nodePath.Select(n => n.Name))
                : node.VirtualPath;

            if (!string.IsNullOrEmpty(favoritePath))
            {
                FavoritesManager.AddFavorite(favoritePath);
                LogService?.LogSuccess($"Added to Favorites: {node.Name}");
            }
        }

        private async void CtxExportSmart_Click(object sender, RoutedEventArgs e)
            => await ExportNodesBatchAsync(ResolveBatchTargetNodes(sender), smart: true);

        private async void CtxExportRaw_Click(object sender, RoutedEventArgs e)
            => await ExportNodesBatchAsync(ResolveBatchTargetNodes(sender), smart: false);

        private async Task ExportNodeAsync(FileSystemNodeModel node, bool smart)
        {
            if (node == null) return;
            await ExportNodesBatchAsync(new List<FileSystemNodeModel> { node }, smart);
        }

        public async Task ExportNodesBatchAsync(List<FileSystemNodeModel> nodes, bool smart)
        {
            if (nodes == null || nodes.Count == 0 || ExtractionService == null) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = smart ? "Export (Smart) Destination Folder" : "Export Original (RAW) Destination Folder"
            });
            if (folders.Count == 0) return;

            string dest = folders[0].Path.LocalPath;
            var ct = TaskCancellationManager.PrepareNewOperation();
            try
            {
                if (smart)
                    await ExtractionService.SaveNodesAsync(nodes, dest, RootNodes, _currentRootPath, ct);
                else
                    await ExtractionService.ExtractNodesAsync(nodes, dest, RootNodes, _currentRootPath, ct);

                string label = nodes.Count == 1 ? $"'{nodes[0].Name}'" : $"{nodes.Count} items";
                LogService?.LogInteractiveSuccess($"Exported {label} to {Path.GetFileName(dest)}.", dest, Path.GetFileName(dest));
            }
            catch (OperationCanceledException) { LogService?.LogWarning("Export cancelled."); }
            catch (Exception ex) { LogService?.LogError(ex, "Export failed."); }
        }

        public async Task AddNodesToMergerAsync(List<FileSystemNodeModel> nodes)
        {
            if (nodes == null || ImageMergerService == null) return;
            int added = 0;
            foreach (var node in nodes)
            {
                if (await ImageMergerService.AddNodeAsync(node)) added++;
            }
            if (added > 0) LogService?.LogSuccess($"Added {added} image(s) to Image Merger.");
            else LogService?.LogWarning("No supported images found in selection.");
        }

        private async void CtxAddToMerger_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveBatchTargetNodes(sender);
            if (nodes.Count > 0) await AddNodesToMergerAsync(nodes);
        }

        private async void CtxWatchAsset_Click(object sender, RoutedEventArgs e)
            => await WatchNodeAsync(ResolveContextNode(sender));

        public async Task WatchNodeAsync(FileSystemNodeModel node)
        {
            if (node == null || AssetWatcherService == null || TreeUIManager == null || _isBackupMode) return;

            try
            {
                var nodePath = TreeUIManager.FindNodePath(RootNodes, node);
                if (nodePath == null || nodePath.Count == 0) return;

                string baseDir = _currentRootPath ?? AppSettings?.LolPbeDirectory;
                string versionDir = _currentMode == "LIVE" ? AppSettings?.LolLiveDirectory : AppSettings?.LolPbeDirectory;
                var (added, duplicatePath) = await AssetWatcherService.AddAssetAsync(node, nodePath, baseDir, versionDir);
                if (added)
                {
                    LogService?.LogSuccess($"Added '{node.Name}' to Asset Watcher.");
                }
                else if (!string.IsNullOrEmpty(duplicatePath))
                {
                    LogService?.LogWarning($"'{node.Name}' is already in Asset Watcher ({duplicatePath}).");
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to add '{node.Name}' to Asset Watcher.");
            }
        }

        private async void CtxCopyPath_Click(object sender, RoutedEventArgs e)
        {
            var nodes = ResolveBatchTargetNodes(sender);
            if (nodes.Count == 0) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard != null)
            {
                string text = string.Join(Environment.NewLine, nodes.Select(n => n.VirtualPath ?? n.Name));
                await top.Clipboard.SetTextAsync(text);
                LogService?.Log(nodes.Count == 1 ? $"Copied path: {text}" : $"Copied {nodes.Count} paths.");
            }
        }

        public void CleanupResources()
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();
            _searchDebounceCts = null;
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();
        }
    }
}
