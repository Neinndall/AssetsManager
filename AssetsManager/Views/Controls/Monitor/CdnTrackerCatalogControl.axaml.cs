using System;
using System.Collections.Generic;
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
using AssetsManager.Views.Models.Shared;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class CdnTrackerCatalogControl : UserControl, INotifyPropertyChanged
    {
        public AssetCatalogService CatalogService { get; set; }
        public AssetDownloader AssetDownloader { get; set; }
        public AppSettings AppSettings { get; set; }
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public PaginationModel<TrackedAsset> Paginator { get; } = new() { PageSize = 12 };
        public string Summary { get; private set; } = "Fetch Catalog to discover images.";
        public event Action<AssetCatalogImportBatch> CatalogFetched;
        public bool CanInteract => !_busy;
        public bool IsBusy => _busy;
        public new event PropertyChangedEventHandler PropertyChanged;

        private CancellationTokenSource _lifetime;
        private CancellationTokenSource _operation;
        private bool _busy;

        public CdnTrackerCatalogControl()
        {
            InitializeComponent();
            DataContext = this;
            Loaded += ControlLoaded;
            Unloaded += ControlUnloaded;
        }

        private void ControlLoaded(object sender, RoutedEventArgs e)
        {
            if (CatalogService == null) return;
            _lifetime = new CancellationTokenSource();
            CatalogService.Changed -= CatalogChanged;
            CatalogService.Changed += CatalogChanged;
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= SettingsChanged;
                AppSettings.ConfigurationSaved += SettingsChanged;
            }

            var items = new[] { new AssetCategory { Id = "", Name = "All categories" } }.Concat(CatalogService.Categories).ToList();
            CategoryFilter.ItemsSource = items;
            if (CategoryFilter.SelectedItem == null) CategoryFilter.SelectedIndex = 0;
            Refresh();
        }

        private void ControlUnloaded(object sender, RoutedEventArgs e)
        {
            if (CatalogService != null) CatalogService.Changed -= CatalogChanged;
            if (AppSettings != null) AppSettings.ConfigurationSaved -= SettingsChanged;
            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
        }

        private void CatalogChanged(object sender, EventArgs e) => Dispatcher.UIThread.Post(() => { if (IsLoaded) Refresh(); });
        private void SettingsChanged(object sender, EventArgs e) => Dispatcher.UIThread.Post(() => { if (IsLoaded) Refresh(); });
        private void FilterChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Refresh(true); }
        private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Refresh(true); }

        private string SelectedCategoryId => (CategoryFilter?.SelectedItem as AssetCategory)?.Id ?? string.Empty;

        private void Refresh(bool resetPage = false)
        {
            if (CatalogService == null) return;
            string category = SelectedCategoryId;
            IEnumerable<TrackedAsset> rows = CatalogService.GetCatalogAssets(string.IsNullOrEmpty(category) ? null : category)
                .Where(row => row.Source?.StartsWith("LCU", StringComparison.Ordinal) == true || row.CanDownload);

            string search = SearchBox?.Text?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                rows = rows.Where(row =>
                    (row.DisplayName ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (row.Url ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.AssetId.ToString().Contains(search, StringComparison.Ordinal) ||
                    (row.ItemId?.ToString() ?? "").Contains(search, StringComparison.Ordinal));
            }

            var list = rows.ToList();
            Paginator.SetFullList(list, !resetPage);
            Summary = list.Count == 0
                ? "No images yet. Fetch Catalog from the connected client."
                : $"{list.Count} entries · {list.Where(row => row.CanDownload).Select(row => row.Url).Distinct(StringComparer.Ordinal).Count()} images available";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
            UpdateEmptyStateAndPagination();
        }

        private void UpdateEmptyStateAndPagination()
        {
            bool isEmpty = Paginator.PagedItems.Count == 0;
            EmptyCatalogState.IsVisible = isEmpty;
            TxtSummary.IsVisible = !isEmpty;
            if (Paginator.TotalPages > 1)
            {
                PaginationBar.IsVisible = true;
                TxtPageInfo.Text = Paginator.PageInfo;
                BtnPrevPage.IsEnabled = Paginator.CanGoToPreviousPage;
                BtnNextPage.IsEnabled = Paginator.CanGoToNextPage;
            }
            else
            {
                PaginationBar.IsVisible = false;
            }
        }

        private async Task RunAsync(Func<CancellationToken, Task> action)
        {
            if (_busy || CatalogService == null || _lifetime == null) return;
            _busy = true;
            NotifyOperationState();
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _operation = operation;
            try { await action(operation.Token); }
            catch (OperationCanceledException) { LogService?.LogDebug("CDN Tracker catalog operation cancelled."); }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "CDN Tracker catalog operation failed.");
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                if (IsLoaded) CustomMessageBoxService?.ShowError("CDN Tracker", "The operation could not be completed. See the application log for details.", owner);
            }
            finally
            {
                _operation = null;
                _busy = false;
                NotifyOperationState();
                if (IsLoaded) Refresh();
            }
        }

        private void NotifyOperationState()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanInteract)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsBusy)));
        }

        private async void FetchCatalog_Click(object sender, RoutedEventArgs e) => await SynchronizeAsync();
        private async void Verify_Click(object sender, RoutedEventArgs e) => await VerifyAsync();
        private void CancelClicked(object sender, RoutedEventArgs e) => _operation?.Cancel();

        public Task SynchronizeAsync()
        {
            string categoryId = SelectedCategoryId;
            return RunAsync(async token =>
            {
                var batch = await CatalogService.SyncSourcesAsync(token, string.IsNullOrEmpty(categoryId) ? null : categoryId);
                CatalogFetched?.Invoke(batch);
                if (!batch.ApiReadSucceeded && IsLoaded)
                {
                    var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                    CustomMessageBoxService?.ShowError("Fetch Catalog", batch.Status, owner);
                }
            });
        }

        public async Task VerifyAsync()
        {
            string selected = SelectedCategoryId;
            await RunAsync(async token =>
            {
                foreach (var category in CatalogService.Categories.Where(item => string.IsNullOrEmpty(selected) || item.Id == selected))
                {
                    var targets = CatalogService.GetCatalogAssets(category.Id)
                        .Where(row => row.Source?.StartsWith("LCU", StringComparison.Ordinal) == true && row.Url != null && !row.CanDownload)
                        .OrderBy(row => row.LastChecked ?? DateTime.MinValue)
                        .DistinctBy(row => row.Url, StringComparer.Ordinal)
                        .Take(Math.Max(1, category.ForwardScanWindow)).ToList();
                    await CatalogService.ScanAsync(category, targets, token);
                }
            });
        }

        public async Task DownloadCurrentPageAsync()
        {
            if (AssetDownloader == null) return;
            var available = Paginator.PagedItems.Where(a => a.CanDownload && !string.IsNullOrWhiteSpace(a.Url)).ToList();
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (available.Count == 0)
            {
                CustomMessageBoxService?.ShowInfo("Download Page", "No available images on the current page.", owner);
                return;
            }

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Select destination folder for CDN images" });
            if (folders.Count == 0) return;

            string destDir = folders[0].Path.LocalPath;
            await RunAsync(async token =>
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
                LogService?.LogInteractiveSuccess($"Saved {saved} CDN images to {Path.GetFileName(destDir)}.", destDir, Path.GetFileName(destDir));
            });
        }

        private async void CopyUrlClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is TrackedAsset row && !string.IsNullOrEmpty(row.Url))
            {
                var top = TopLevel.GetTopLevel(this);
                if (top?.Clipboard != null) await top.Clipboard.SetTextAsync(row.Url);
            }
        }

        private async void SaveClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not TrackedAsset row || string.IsNullOrEmpty(row.Url)) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Catalog Image",
                SuggestedFileName = $"{row.AssetId}.png"
            });

            if (file != null)
            {
                await AssetDownloader.DownloadAssetToCustomPathAsync(row.Url, file.Path.LocalPath);
                LogService?.LogSuccess($"Saved catalog image to {Path.GetFileName(file.Path.LocalPath)}");
            }
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            Paginator.PreviousPage();
            UpdateEmptyStateAndPagination();
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            Paginator.NextPage();
            UpdateEmptyStateAndPagination();
        }
    }
}
