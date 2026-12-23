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
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Helpers;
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
        public event Action<string, bool> OpenInStudioRequested;
        public event Action<bool> BreadcrumbVisibilityChanged;

        private string _currentRootPath;
        private string _currentMode = "PBE";
        private string _previousSourceMode = "PBE";
        private PreferredDirectory? _mountedPreferredDirectory;
        private bool _isBackupMode;
        private bool _isBackupSortingEnabled = true;
        private string _backupJsonPath;
        private string _newLolPath;
        private string _oldLolPath;
        private bool _isGridMode;
        private bool _isBreadcrumbEnabled = true;
        private bool _isFavoritesEnabled;
        private bool _isFavoritesExpanded = true;
        private CancellationTokenSource _loadCts;
        private int _loadGeneration;
        private bool _isLoading;
        private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
        private readonly HashSet<FileSystemNodeModel> _expandedAudioBanks = new();
        private readonly HashSet<FileSystemNodeModel> _loadingNodes = new();
        private readonly HashSet<TreeViewItem> _wiredContainers = new();
        private readonly SelectionSession<FileSystemNodeModel> _treeSelection = new();
        private readonly ContextMenu _assetContextMenu;
        private FileSystemNodeModel _tabRevealTarget;
        private int _tabRevealGeneration;

        private bool IsWadSourceMode => _currentMode is "PBE" or "LIVE";

        public FileExplorerControl()
        {
            InitializeComponent();
            _assetContextMenu = (ContextMenu)Resources["AssetContextMenu"];
            _searchTimer.Tick += SearchTimer_Tick;
            TxtSearch.AddHandler(KeyDownEvent, TxtSearch_KeyDown, RoutingStrategies.Tunnel);
            TxtSearch.AddHandler(PointerPressedEvent, Search_PointerPressed, RoutingStrategies.Tunnel);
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
            // Navigation can finish with an empty tree before Loaded fires.
            if (_loadGeneration == 0 && !string.IsNullOrEmpty(_currentMode))
            {
                await InitializeWithMode(_currentMode);
            }
            else if (!_isLoading)
            {
                await RefreshFavoriteIconsAsync(_loadCts?.Token ?? CancellationToken.None);
                RefreshFavoritesVisibility();
            }
        }

        private void FileExplorerControl_Unloaded(object sender, RoutedEventArgs e)
        {
            CancelTabReveal();
            if (_contentScan != null) CancelContentScan();
            ResetAssetContextMenu();
            _searchTimer.Stop();
            SearchHistoryPopup.IsOpen = false;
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
        }

        private void OnFavoritesChanged(object sender, NotifyCollectionChangedEventArgs e)
            => Dispatcher.UIThread.Post(RefreshFavoritesVisibility);

        private void RefreshFavoritesVisibility()
        {
            int count = FavoritesManager?.Favorites?.Count ?? 0;
            bool showFavorites = !_isLoading && !_isBackupMode && RootNodes.Count > 0 && _isFavoritesEnabled && count > 0;
            FavoritesSection.IsVisible = showFavorites;
            TxtFavCount.Text = count.ToString();
            FavoritesScroll.IsVisible = showFavorites && _isFavoritesExpanded;
            IconFavChevron.Kind = _isFavoritesExpanded ? MaterialIconKind.ChevronDown : MaterialIconKind.ChevronRight;
            IconFavoritesToggle.Kind = _isFavoritesEnabled ? MaterialIconKind.Star : MaterialIconKind.StarOutline;
        }

        private async Task RefreshFavoriteIconsAsync(CancellationToken sourceToken)
        {
            if (_isBackupMode || RootNodes.Count == 0 || WadSearchBoxService == null || FavoritesManager == null) return;

            try
            {
                foreach (var favorite in FavoritesManager.Favorites.ToArray())
                {
                    var node = await WadSearchBoxService.FindPathAsync(favorite.VirtualPath, RootNodes, sourceToken);
                    sourceToken.ThrowIfCancellationRequested();
                    favorite.UpdateNodeIcon(node);
                }
            }
            catch (OperationCanceledException) when (sourceToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to refresh favorite icons.");
            }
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
                await MountSourceAsync(DirectoriesCreator?.AssetsExtractedPath, isWadMode: false, label: "LOCAL");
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

        private void SetEmptyTreeMessage(string title = "No source mounted", string hint = "Select PBE, LIVE or Local, or use Open Custom Folder.")
        {
            EmptyTreeTitle.Text = title;
            EmptyTreeHint.Text = hint;
        }

        private async Task MountSourceAsync(string rootPath, bool isWadMode, string label)
        {
            if (TreeBuilderService == null) return;
            ResetSearchSource();

            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;
            int myGen = ++_loadGeneration;
            _isLoading = true;
            RefreshFavoritesVisibility();

            _expandedAudioBanks.Clear();
            _treeSelection.Clear(resetAnchor: true);
            ResetAssetContextMenu();
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();
            _currentRootPath = rootPath;
            SetEmptyTreeMessage();
            var prefDir = AppSettings?.PreferredDirectory ?? PreferredDirectory.All;
            _mountedPreferredDirectory = isWadMode ? prefDir : null;

            try
            {
                if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                {
                    if (!isWadMode && !string.IsNullOrWhiteSpace(rootPath))
                        SetEmptyTreeMessage($"{Path.GetFileName(rootPath)} folder not found", "Use Open Custom Folder in the toolbar to choose another folder.");
                    EmptyTreeState.IsVisible = true;
                    LogService?.LogWarning($"Explorer source path for {label} is not configured or does not exist.");
                    return;
                }

                EmptyTreeState.IsVisible = false;
                LoadingOverlay.IsVisible = true;
                TxtLoadingStatus.Text = isWadMode ? $"Scanning {label} WAD archives..." : $"Scanning {Path.GetFileName(rootPath)}...";

                ObservableRangeCollection<FileSystemNodeModel> loaded;
                if (isWadMode)
                {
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
                await RefreshFavoriteIconsAsync(ct);
                ct.ThrowIfCancellationRequested();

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
                    RefreshFavoritesVisibility();
                }
            }
        }

        private async void LoadPbe_Click(object sender, RoutedEventArgs e) => await InitializeWithMode("PBE");
        private async void LoadLive_Click(object sender, RoutedEventArgs e) => await InitializeWithMode("LIVE");
        private async void LoadLocal_Click(object sender, RoutedEventArgs e) => await InitializeWithMode("LOCAL");

        private async void OpenCustomFolder_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open Custom Folder" });
            if (folders.Count > 0)
            {
                ClearBackupModeState();
                _currentMode = "LOCAL";
                _previousSourceMode = "LOCAL";
                UpdateModeButtons("LOCAL");
                await MountSourceAsync(folders[0].Path.LocalPath, isWadMode: false, label: "LOCAL");
            }
        }

        public async Task RefreshIfSettingsChangedAsync()
        {
            if (_isBackupMode || _currentMode is not ("PBE" or "LIVE")) return;

            string targetPath = _currentMode == "PBE"
                ? AppSettings?.LolPbeDirectory
                : AppSettings?.LolLiveDirectory;
            var targetPrefDir = AppSettings?.PreferredDirectory ?? PreferredDirectory.All;

            bool pathChanged = !string.Equals(targetPath, _currentRootPath, StringComparison.OrdinalIgnoreCase);
            bool dirChanged = targetPrefDir != _mountedPreferredDirectory;

            if (pathChanged || dirChanged)
            {
                await MountSourceAsync(targetPath, isWadMode: true, label: _currentMode);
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
            string targetPath = _currentMode switch
            {
                "PBE" => AppSettings?.LolPbeDirectory,
                "LIVE" => AppSettings?.LolLiveDirectory,
                _ => _currentRootPath
            };
            await MountSourceAsync(targetPath, isWad, _currentMode);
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
            ResetSearchSource();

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
            _treeSelection.Clear(resetAnchor: true);
            ResetAssetContextMenu();
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();

            if (FilePreviewer != null)
            {
                await FilePreviewer.ResetToDefaultStateAsync();
            }

            SetEmptyTreeMessage();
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
            IconBackupSort.Kind = _isBackupSortingEnabled
                ? MaterialIconKind.FileTree
                : MaterialIconKind.FormatListBulleted;
            ToolTip.SetTip(BtnToggleBackupSort, _isBackupSortingEnabled
                ? "Folder Tree view (click to switch to Flat List)"
                : "Flat List view (click to switch to Folder Tree)");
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
                    if (_contentMode) ResetSearchSource();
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

        private void Search_GotFocus(object sender, GotFocusEventArgs e) => ShowSearchHistory();

        private void Search_LostFocus(object sender, RoutedEventArgs e) => SearchHistoryPopup.IsOpen = false;

        private void Search_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (TxtSearch.IsFocused && e.GetCurrentPoint(TxtSearch).Properties.IsLeftButtonPressed) ShowSearchHistory();
        }

        private void ShowSearchHistory()
        {
            if (_contentMode) return;
            HistoryList.ItemsSource = AppSettings?.SearchHistory.ToArray();
            HistoryList.SelectedIndex = -1;
            SearchHistoryPopup.IsOpen = HistoryList.ItemCount > 0;
        }

        internal static bool AddSearchToHistory(AppSettings settings, string query)
        {
            if (settings == null || string.IsNullOrWhiteSpace(query)) return false;

            query = query.Trim();
            var history = settings.SearchHistory;
            if (string.Equals(history.FirstOrDefault(), query, StringComparison.OrdinalIgnoreCase)) return false;

            settings.SearchHistory = history.Prepend(query).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
            return true;
        }

        private async Task SaveSearchHistoryAsync()
        {
            try
            {
                await AppSettings.PersistAsync();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to save Explorer search history.");
            }
        }

        private void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            if (AppSettings?.SearchHistory == null) return;
            AppSettings.SearchHistory.Clear();
            SearchHistoryPopup.IsOpen = false;
            _ = SaveSearchHistoryAsync();
        }

        private void RemoveHistory_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: string query } && AppSettings?.SearchHistory.Remove(query) == true)
            {
                ShowSearchHistory();
                _ = SaveSearchHistoryAsync();
            }
        }

        private void UseHistory_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: string query }) ApplySearchHistory(query);
        }

        private void ApplySearchHistory(string query)
        {
            SearchHistoryPopup.IsOpen = false;
            TxtSearch.Text = query;
            TxtSearch.CaretIndex = query.Length;
            _searchTimer.Stop();
            _ = ExecuteSearchAsync(query);
        }

        private void TxtSearch_TextChanging(object sender, TextChangingEventArgs e)
        {
            SearchHistoryPopup.IsOpen = false;
            BtnClearSearch.IsVisible = !string.IsNullOrEmpty(TxtSearch.Text);
            _searchTimer.Stop();
            if (_contentMode)
            {
                ClearContentResults();
                return;
            }
            _searchTimer.Start();
        }

        private async void SearchTimer_Tick(object sender, EventArgs e)
        {
            _searchTimer.Stop();
            await ExecuteSearchAsync(TxtSearch.Text ?? string.Empty);
        }

        private async void TxtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (_contentMode && e.Key is Key.Enter or Key.Escape)
            {
                e.Handled = true;
                if (e.Key == Key.Enter) await RunContentSearchAsync();
                else if (_contentScan != null) CancelContentScan();
                else TxtSearch.Text = string.Empty;
                return;
            }
            if (e.Key == Key.Down && !SearchHistoryPopup.IsOpen)
            {
                ShowSearchHistory();
                e.Handled = SearchHistoryPopup.IsOpen;
                return;
            }

            if (SearchHistoryPopup.IsOpen)
            {
                if (e.Key is Key.Up or Key.Down)
                {
                    int count = HistoryList.ItemCount;
                    if (count > 0)
                    {
                        int index = HistoryList.SelectedIndex;
                        HistoryList.SelectedIndex = e.Key == Key.Down ? (index + 1) % count : index <= 0 ? count - 1 : index - 1;
                    }
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Escape)
                {
                    SearchHistoryPopup.IsOpen = false;
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Enter && HistoryList.SelectedItem is string query)
                {
                    ApplySearchHistory(query);
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SearchHistoryPopup.IsOpen = false;
                _searchTimer.Stop();
                await ExecuteSearchAsync(TxtSearch.Text ?? string.Empty);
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
            if (_contentMode || WadSearchBoxService == null || RootNodes.Count == 0) return;
            if (AddSearchToHistory(AppSettings, query)) _ = SaveSearchHistoryAsync();
            var currentSelected = FileTreeView.SelectedItem as FileSystemNodeModel;
            var navTarget = await WadSearchBoxService.PerformSearchAsync(query, RootNodes, currentSelected);
            if (_contentMode) return;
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
            if (_contentMode) UpdateScopeShortcut();
            if (FileTreeView.SelectedItem is FileSystemNodeModel node)
            {
                UpdateBreadcrumb(node);
                // A tab already owns this preview. Only synchronize the tree and breadcrumb.
                if (node == _tabRevealTarget) return;
                CancelTabReveal();
                if (_isGridMode && FileSystemNodeModel.CanHaveChildren(node.Type))
                {
                    await EnsureChildrenLoadedAsync(node);
                    ActiveFolderChanged?.Invoke(node);
                }

                if (IsAudioBankNode(node)) return;

                await SelectAndPreviewNodeAsync(node, pinTab: false);
            }
        }

        private List<FileSystemNodeModel> CollectVisibleTreeNodes()
            => SelectionBehavior.CollectVisibleTreeItems(RootNodes, n => n.Name != "Loading...");

        private void FileTreeView_KeyDown(object sender, KeyEventArgs e)
            => _treeSelection.HandleKeyDown(e, CollectVisibleTreeNodes);

        private async void FileTreeView_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(this).Properties;
            if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed) return;
            CancelTabReveal();

            if (e.Source is Visual v)
            {
                if (v is Button or ToggleButton || v.FindAncestorOfType<Button>() != null || v.FindAncestorOfType<ToggleButton>() != null)
                    return;

                var tvi = v as TreeViewItem ?? v.FindAncestorOfType<TreeViewItem>();
                if (tvi?.DataContext is FileSystemNodeModel node)
                {
                    if (props.IsRightButtonPressed)
                    {
                        if (_treeSelection.HandleRightClick(node))
                        {
                            FileTreeView.SelectedItem = node;
                        }
                        return;
                    }

                    if (_treeSelection.HandleLeftClick(node, e.KeyModifiers, CollectVisibleTreeNodes, FileTreeView.SelectedItem as FileSystemNodeModel))
                    {
                        FileTreeView.SelectedItem = node;
                        e.Handled = true;
                        return;
                    }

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

        internal void CancelTabReveal()
        {
            if (_tabRevealTarget == null) return;
            _tabRevealTarget = null;
            TreeUIManager?.CancelNavigation(FileTreeView);
        }

        internal async Task RevealNodeInTreeAsync(FileSystemNodeModel node)
        {
            if (node == null || TreeUIManager == null) return;
            CancelTabReveal();
            ActiveFileSelected?.Invoke(node);
            _treeSelection.Clear(resetAnchor: true);
            if (FileTreeView.SelectedItem == node) UpdateBreadcrumb(node);
            int generation = ++_tabRevealGeneration;
            _tabRevealTarget = node;
            try
            {
                await TreeUIManager.SelectAndFocusNodeAsync(FileTreeView, RootNodes, node,
                    focusNode: false, cancellationToken: _loadCts?.Token ?? CancellationToken.None);
            }
            finally
            {
                if (_tabRevealGeneration == generation) _tabRevealTarget = null;
            }
        }

        // ── Context Menu Actions ─────────────────────────────────────────
        private void ResetAssetContextMenu()
        {
            _assetContextMenu.Close();
            _assetContextMenu.DataContext = null;
        }

        private void FileTreeView_ContextRequested(object sender, ContextRequestedEventArgs e)
        {
            var anchor = (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
            if (anchor?.DataContext is not FileSystemNodeModel node) return;

            ResetAssetContextMenu();
            OpenAssetContextMenu(anchor, e, new AssetContextTarget(node));
        }

        internal void OpenGalleryContextMenu(Control anchor, ContextRequestedEventArgs e, FileSystemNodeModel node, List<FileSystemNodeModel> nodes)
        {
            ResetAssetContextMenu();
            OpenAssetContextMenu(anchor, e, new AssetContextTarget(node, nodes, FromGallery: true));
        }

        private void OpenAssetContextMenu(Control anchor, ContextRequestedEventArgs e, AssetContextTarget target)
        {
            var node = target.Node;
            bool canViewChanges = node.ChunkDiff != null && node.Status != DiffStatus.Dependency;
            bool isWad = IsWadSourceMode && !_isBackupMode;
            bool canOpenInStudio = TryResolveStudioTarget(node, out _, out _);

            foreach (var item in _assetContextMenu.Items)
            {
                if (item is Control ctl && ctl.Tag is string tag)
                {
                    switch (tag)
                    {
                        case "ViewChanges":
                        case "ViewChangesSep":
                            ctl.IsVisible = canViewChanges;
                            break;
                        case "OpenInStudio":
                            ctl.IsEnabled = canOpenInStudio;
                            break;
                        case "PinNode":
                            ctl.IsEnabled = !FileSystemNodeModel.CanHaveChildren(node.Type);
                            break;
                        case "AddFavorite":
                            ctl.IsEnabled = isWad;
                            break;
                        case "WatchAsset":
                            ctl.IsEnabled = isWad && node.Type == NodeType.VirtualFile;
                            break;
                    }
                }
            }

            _assetContextMenu.DataContext = target;
            _assetContextMenu.Placement = e.TryGetPosition(anchor, out _) ? PlacementMode.Pointer : PlacementMode.Bottom;
            _assetContextMenu.Open(anchor);
            e.Handled = true;
        }

        private static AssetContextTarget GetAssetContextTarget(object sender)
            => (sender as Control)?.DataContext as AssetContextTarget;

        private async void CtxViewChanges_Click(object sender, RoutedEventArgs e)
            => await ShowNodeChangesAsync(GetAssetContextTarget(sender)?.Node);

        private void CtxOpenInStudio_Click(object sender, RoutedEventArgs e)
        {
            var node = GetAssetContextTarget(sender)?.Node;
            if (!TryResolveStudioTarget(node, out string path, out bool isMapWad))
                return;

            OpenInStudioRequested?.Invoke(path, isMapWad);
        }

        private bool TryResolveStudioTarget(FileSystemNodeModel node, out string path, out bool isMapWad)
        {
            path = null;
            isMapWad = false;
            if (node == null || _isBackupMode)
                return false;

            if (node.Type == NodeType.WadFile)
            {
                string wadPath = !string.IsNullOrWhiteSpace(node.SourceWadPath) ? node.SourceWadPath : node.VirtualPath;
                if (!string.IsNullOrWhiteSpace(wadPath) && StudioProjectCatalog.IsMapWadFileName(wadPath))
                {
                    path = wadPath;
                    isMapWad = true;
                    return true;
                }
                return false;
            }

            if (!IsWadSourceMode && node.Type == NodeType.RealDirectory && !string.IsNullOrWhiteSpace(node.VirtualPath))
            {
                path = node.VirtualPath;
                isMapWad = false;
                return true;
            }

            return false;
        }

        private async Task ShowNodeChangesAsync(FileSystemNodeModel node)
        {
            if (node?.ChunkDiff == null || node.Status == DiffStatus.Dependency || DiffViewService == null) return;

            string oldPath = _isBackupMode ? null : _oldLolPath;
            string newPath = _isBackupMode ? null : _newLolPath;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            await DiffViewService.ShowWadDiffAsync(node.ChunkDiff, oldPath, newPath, owner, _isBackupMode ? _backupJsonPath : null);
        }

        private List<FileSystemNodeModel> ResolveBatchTargetNodes(object sender)
        {
            var target = GetAssetContextTarget(sender);
            if (target == null) return [];

            return target.BatchNodes ?? TreeUIManager?.GetSelectedNodes(RootNodes, target.Node) ?? [target.Node];
        }

        private async void CtxPinNode_Click(object sender, RoutedEventArgs e)
        {
            var target = GetAssetContextTarget(sender);
            if (target == null) return;

            if (target.FromGallery)
                await ActivateNodeFromGalleryAsync(target.Node, pinTab: true);
            else
                await SelectAndPreviewNodeAsync(target.Node, pinTab: true);
        }

        private void CtxAddFavorite_Click(object sender, RoutedEventArgs e)
            => AddNodeToFavorites(GetAssetContextTarget(sender)?.Node);

        private void AddNodeToFavorites(FileSystemNodeModel node)
        {
            if (node == null || FavoritesManager == null || _isBackupMode) return;

            var nodePath = TreeUIManager?.FindNodePath(RootNodes, node);
            string favoritePath = nodePath != null && nodePath.Count > 0
                ? string.Join("/", nodePath.Select(n => n.Name))
                : node.VirtualPath;

            if (!string.IsNullOrEmpty(favoritePath))
            {
                FavoritesManager.AddFavorite(favoritePath, node);
                LogService?.LogSuccess($"Added to Favorites: {node.Name}");
            }
        }

        private async void CtxExportSmart_Click(object sender, RoutedEventArgs e)
            => await ExportNodesBatchAsync(ResolveBatchTargetNodes(sender), smart: true);

        private async void CtxExportRaw_Click(object sender, RoutedEventArgs e)
            => await ExportNodesBatchAsync(ResolveBatchTargetNodes(sender), smart: false);

        public async Task ExportNodesBatchAsync(List<FileSystemNodeModel> nodes, bool smart)
        {
            if (nodes == null || nodes.Count == 0 || ExtractionService == null) return;

            string dest = ResolveConfiguredExtractionDirectory(AppSettings?.DefaultExtractedSelectDirectory);
            if (string.IsNullOrEmpty(dest))
            {
                var top = TopLevel.GetTopLevel(this);
                if (top?.StorageProvider == null) return;

                var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = smart ? "Export (Smart) Destination Folder" : "Export Original (RAW) Destination Folder"
                });
                if (folders.Count == 0) return;

                dest = folders[0].TryGetLocalPath() ?? folders[0].Path.LocalPath;
            }

            bool preserveFolderStructure = _isBackupMode
                ? _isBackupSortingEnabled
                : (AppSettings?.OrganizeExtractedAssets ?? true);
            var ct = TaskCancellationManager.PrepareNewOperation();
            try
            {
                if (smart)
                    await ExtractionService.SaveNodesAsync(nodes, dest, RootNodes, _currentRootPath, ct, preserveFolderStructure: preserveFolderStructure);
                else
                    await ExtractionService.ExtractNodesAsync(nodes, dest, RootNodes, _currentRootPath, ct, preserveFolderStructure: preserveFolderStructure);

                string label = nodes.Count == 1 ? nodes[0].Name : $"{nodes.Count} items";
                string destName = Path.GetFileName(dest.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(destName)) destName = dest;
                LogService?.LogInteractiveSuccess($"Exported {label} to {destName}.", dest, destName);
            }
            catch (OperationCanceledException) { LogService?.LogWarning("Export cancelled."); }
            catch (Exception ex) { LogService?.LogError(ex, "Export failed."); }
        }

        internal static string ResolveConfiguredExtractionDirectory(string configuredDirectory)
        {
            if (string.IsNullOrWhiteSpace(configuredDirectory)) return null;
            string trimmed = configuredDirectory.Trim();
            return Directory.Exists(trimmed) ? trimmed : null;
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
            => await WatchNodeAsync(GetAssetContextTarget(sender)?.Node);

        private async Task WatchNodeAsync(FileSystemNodeModel node)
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

        private sealed record AssetContextTarget(
            FileSystemNodeModel Node,
            List<FileSystemNodeModel> BatchNodes = null,
            bool FromGallery = false);

        public void CleanupResources()
        {
            ResetSearchSource();
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            _searchTimer.Stop();
            SearchHistoryPopup.IsOpen = false;
            ResetAssetContextMenu();
            WadSearchBoxService?.InvalidateIndex(RootNodes);
            RootNodes.Clear();
        }
    }
}
