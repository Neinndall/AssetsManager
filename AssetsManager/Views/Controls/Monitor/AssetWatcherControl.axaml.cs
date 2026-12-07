using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class AssetWatcherControl : UserControl
    {
        public MonitoredFilesService MonitoredFilesService { get; set; }
        public IServiceProvider ServiceProvider { get; set; }
        public DiffViewService DiffViewService { get; set; }
        public AssetWatcherService AssetWatcherService { get; set; }
        public AppSettings AppSettings { get; set; }
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }

        private readonly AssetWatcherModel _viewModel = new();
        public AssetWatcherModel ViewModel => _viewModel;

        public AssetWatcherControl()
        {
            InitializeComponent();
            DataContext = _viewModel;

            Loaded += AssetWatcherControl_Loaded;
            Unloaded += AssetWatcherControl_Unloaded;
        }

        private void AssetWatcherControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
            }
            RefreshList();
        }

        private void AssetWatcherControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(RefreshList);

        private void RefreshList()
        {
            if (MonitoredFilesService == null) return;

            string filter = TxtSearch?.Text?.Trim() ?? string.Empty;
            var filtered = MonitoredFilesService.MonitoredAssets
                .Where(u => string.IsNullOrEmpty(filter) ||
                            (u.Alias?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (u.WadName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (u.AssetPath?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();

            ViewModel.Paginator.SetFullList(filtered);
            UpdateEmptyStateAndPagination();
        }

        private void UpdateEmptyStateAndPagination()
        {
            EmptyWatcherState.IsVisible = ViewModel.Paginator.PagedItems.Count == 0;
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

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

        private async void CheckNow_Click(object sender, RoutedEventArgs e)
        {
            if (MonitoredFilesService == null) return;
            await MonitoredFilesService.CheckAssetsUpdatesAsync(silent: false);
            RefreshList();
        }

        private async void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (await CustomMessageBoxService.ShowYesNoAsync("Clear Watcher", "Are you sure you want to remove all monitored assets?", owner) == true)
            {
                AppSettings.MonitoredAssets.Clear();
                AppSettings.Save();
                MonitoredFilesService.LoadMonitoredAssets();
                RefreshList();
            }
        }

        private async void ViewChanges_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is MonitoredAsset asset && asset.HasChanges)
            {
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                if (DiffViewService != null)
                {
                    await DiffViewService.ShowFileDiffAsync(asset.OldFilePath, asset.NewFilePath, owner);
                    asset.HasChanges = false;
                    asset.Status = AssetStatus.UpToDate;
                    asset.StatusColor = new SolidColorBrush(Color.Parse("#34D399"));
                    AppSettings?.Save();
                }
            }
        }

        private void ValidateChanges_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is MonitoredAsset asset && asset.HasChanges)
            {
                asset.HasChanges = false;
                asset.Status = AssetStatus.UpToDate;
                asset.StatusColor = new SolidColorBrush(Color.Parse("#34D399"));
                AppSettings.Save();
            }
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is MonitoredAsset asset)
            {
                if (AppSettings.MonitoredAssets.Remove(asset))
                {
                    AppSettings.Save();
                    MonitoredFilesService.LoadMonitoredAssets();
                    RefreshList();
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
