using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class AssetTrackerControl : UserControl
    {
        public AssetCatalogService CatalogService { get; set; }
        public AssetDownloader AssetDownloader { get; set; }
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public AppSettings AppSettings { get; set; }

        private readonly AssetTrackerModel _viewModel = new();
        private CancellationTokenSource _lifetimeCancellation;
        private CancellationTokenSource _operationCancellation;
        public AssetTrackerModel ViewModel => _viewModel;

        public AssetTrackerControl()
        {
            InitializeComponent();
            DataContext = _viewModel;

            Loaded += AssetTrackerControl_Loaded;
            Unloaded += AssetTrackerControl_Unloaded;
        }

        private void AssetTrackerControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null) return;
            _lifetimeCancellation = new CancellationTokenSource();

            CatalogService.Changed -= OnCatalogChanged;
            CatalogService.Changed += OnCatalogChanged;

            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
            }

            LoadTrackerData();
        }

        private void AssetTrackerControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (CatalogService != null) CatalogService.Changed -= OnCatalogChanged;
            if (AppSettings != null) AppSettings.ConfigurationSaved -= OnConfigurationSaved;
            if (ViewModel?.SelectedCategory != null)
                ViewModel.SelectedCategory.PropertyChanged -= OnCategoryPropertyChanged;
            _lifetimeCancellation?.Cancel();
            _lifetimeCancellation?.Dispose();
            _lifetimeCancellation = null;
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(() => { if (IsLoaded) LoadTrackerData(); });

        private void OnCatalogChanged(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(() => { if (IsLoaded) RefreshAssetList(); });

        private void LoadTrackerData()
        {
            string selectedId = (CategoryComboBox.SelectedItem as AssetCategory)?.Id ?? ViewModel.SelectedCategory?.Id;
            CatalogService.RefreshCategories();
            ViewModel.Categories.ReplaceRange(CatalogService.Categories);

            CategoryComboBox.ItemsSource = ViewModel.Categories;
            CategoryComboBox.SelectedItem = ViewModel.Categories.FirstOrDefault(c => c.Id == selectedId) ?? ViewModel.Categories.FirstOrDefault();
        }

        private void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is AssetCategory oldCat)
                oldCat.PropertyChanged -= OnCategoryPropertyChanged;

            ViewModel.SelectedCategory = CategoryComboBox.SelectedItem as AssetCategory;

            if (ViewModel.SelectedCategory != null)
            {
                ViewModel.SelectedCategory.PropertyChanged -= OnCategoryPropertyChanged;
                ViewModel.SelectedCategory.PropertyChanged += OnCategoryPropertyChanged;
            }

            RefreshAssetList();
        }

        private void OnCategoryPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AssetCategory.Start))
                Dispatcher.UIThread.Post(RefreshAssetList);
        }

        private void RefreshAssetList()
        {
            if (ViewModel.SelectedCategory == null || CatalogService == null)
            {
                ViewModel.Assets.Clear();
                return;
            }

            var assets = CatalogService.GetAssetListForCategory(ViewModel.SelectedCategory);
            ViewModel.Assets.ReplaceRange(assets);
            ViewModel.Paginator.SetFullList(ViewModel.Assets, true);
            UpdateEmptyStateAndPagination();
        }

        private void UpdateEmptyStateAndPagination()
        {
            EmptyTrackerState.IsVisible = ViewModel.Paginator.PagedItems.Count == 0;
            if (ViewModel.Paginator.TotalPages > 1)
            {
                PaginationBar.IsVisible = true;
                TxtPageInfo.Text = ViewModel.Paginator.PageInfo;
                BtnPrevPage.IsEnabled = ViewModel.Paginator.CanGoToPreviousPage;
                BtnNextPage.IsEnabled = ViewModel.Paginator.CanGoToNextPage;
            }
            else
            {
                PaginationBar.IsVisible = false;
            }
        }

        private async void SyncCatalogButton_Click(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null || ViewModel.IsBusy) return;
            string categoryId = ViewModel.SelectedCategory?.Id;
            await RunOperationAsync(async token => { await CatalogService.SyncSourcesAsync(token, categoryId); });
        }

        private async void ScanForward_Click(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null || ViewModel.IsBusy || ViewModel.SelectedCategory == null) return;
            var category = ViewModel.SelectedCategory;
            await RunOperationAsync(async token =>
            {
                var targets = ViewModel.Assets.Where(a => a.State != TrackedAssetState.Available).ToList();
                if (targets.Count == 0) targets = CatalogService.GetAssetListForCategory(category);
                await CatalogService.ScanAsync(category, targets, token);
            });
        }

        private void LoadMore_Click(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null || ViewModel.SelectedCategory == null || ViewModel.IsBusy) return;
            try
            {
                var more = CatalogService.GenerateMoreAssets(ViewModel.Assets, ViewModel.SelectedCategory, 10);
                ViewModel.Assets.AddRange(more);
                ViewModel.Paginator.SetFullList(ViewModel.Assets);
                ViewModel.Paginator.GoToLastPage();
                UpdateEmptyStateAndPagination();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error loading more assets.");
            }
        }

        private async void DownloadAll_Click(object sender, RoutedEventArgs e)
        {
            if (AssetDownloader == null || ViewModel.IsBusy) return;
            var available = ViewModel.Assets.Where(a => a.CanDownload && !string.IsNullOrEmpty(a.Url)).ToList();
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (available.Count == 0)
            {
                await CustomMessageBoxService.ShowInfoAsync("Download All", "No available images to download in this category.", owner);
                return;
            }

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Select destination folder for CDN images" });
            if (folders.Count == 0) return;

            string destDir = folders[0].Path.LocalPath;
            await RunOperationAsync(async token =>
            {
                int saved = 0;
                foreach (var asset in available)
                {
                    token.ThrowIfCancellationRequested();
                    string ext = Path.GetExtension(new Uri(asset.Url).AbsolutePath);
                    if (string.IsNullOrEmpty(ext)) ext = ".png";
                    string filePath = Path.Combine(destDir, $"{asset.AssetId}{ext}");
                    await AssetDownloader.DownloadAssetToCustomPathAsync(asset.Url, filePath, token);
                    saved++;
                }
                LogService?.LogInteractiveSuccess($"Saved {saved} CDN assets to {Path.GetFileName(destDir)}.", destDir, Path.GetFileName(destDir));
            });
        }

        private async void CleanFound_Click(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null || ViewModel.SelectedCategory == null || ViewModel.IsBusy) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (await CustomMessageBoxService.ShowYesNoAsync("Clean Found", $"Reset discovered assets for '{ViewModel.SelectedCategory.Name}'?", owner) == true)
            {
                CatalogService.RemoveAllFoundAssets(ViewModel.SelectedCategory);
                RefreshAssetList();
            }
        }

        private async void RemoveAsset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not TrackedAsset asset || ViewModel.SelectedCategory == null) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (await CustomMessageBoxService.ShowYesNoAsync("Remove Asset", $"Remove '{asset.DisplayName}' from tracked list?", owner) == true)
            {
                CatalogService.RemoveAsset(ViewModel.SelectedCategory, asset);
                RefreshAssetList();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e) => _operationCancellation?.Cancel();

        private async Task RunOperationAsync(Func<CancellationToken, Task> action)
        {
            if (ViewModel.IsBusy || _lifetimeCancellation == null) return;
            ViewModel.IsBusy = true;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
            _operationCancellation = operation;
            try { await action(operation.Token); }
            catch (OperationCanceledException) { LogService?.LogDebug("Asset Tracker operation cancelled."); }
            catch (Exception ex) { LogService?.LogError(ex, "Asset Tracker operation failed."); }
            finally
            {
                _operationCancellation = null;
                ViewModel.IsBusy = false;
                if (IsLoaded) RefreshAssetList();
            }
        }

        private async void CopyUrl_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is TrackedAsset asset && !string.IsNullOrEmpty(asset.Url))
            {
                var top = TopLevel.GetTopLevel(this);
                if (top?.Clipboard != null)
                {
                    await top.Clipboard.SetTextAsync(asset.Url);
                    LogService?.Log("Asset URL copied to clipboard.");
                }
            }
        }

        private async void SaveAsset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not TrackedAsset asset || string.IsNullOrEmpty(asset.Url)) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            string ext = Path.GetExtension(new Uri(asset.Url).AbsolutePath);
            if (string.IsNullOrEmpty(ext)) ext = ".png";

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Tracked Asset",
                SuggestedFileName = $"{asset.AssetId}{ext}"
            });

            if (file != null)
            {
                try
                {
                    await AssetDownloader.DownloadAssetToCustomPathAsync(asset.Url, file.Path.LocalPath);
                    LogService?.LogSuccess($"Saved tracked asset to {Path.GetFileName(file.Path.LocalPath)}");
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Failed to save tracked asset.");
                }
            }
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.PreviousPage();
            UpdateEmptyStateAndPagination();
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.NextPage();
            UpdateEmptyStateAndPagination();
        }
    }
}
