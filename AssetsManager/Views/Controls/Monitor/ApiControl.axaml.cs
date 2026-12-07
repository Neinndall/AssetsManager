using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class ApiControl : UserControl
    {
        public RiotApiService RiotApiService { get; set; }
        public AppSettings AppSettings { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public LogService LogService { get; set; }
        public DirectoriesCreator DirectoriesCreator { get; set; }
        public AssetCatalogService CatalogService { get; set; }
        public AssetDownloader AssetDownloader { get; set; }

        private readonly ApiModel _viewModel = new();
        private readonly DispatcherTimer _lcuConnectionTimer = new() { Interval = TimeSpan.FromSeconds(2) };
        public ApiModel ViewModel => _viewModel;
        private int _activeApiTab;

        public ApiControl()
        {
            InitializeComponent();
            DataContext = _viewModel;

            Loaded += ApiControl_Loaded;
            Unloaded += ApiControl_Unloaded;
        }

        private async void ApiControl_Loaded(object sender, RoutedEventArgs e)
        {
            CdnCatalogControl.CatalogService = CatalogService;
            CdnCatalogControl.AssetDownloader = AssetDownloader;
            CdnCatalogControl.AppSettings = AppSettings;
            CdnCatalogControl.LogService = LogService;
            CdnCatalogControl.CustomMessageBoxService = CustomMessageBoxService;

            _lcuConnectionTimer.Tick -= LcuConnectionTimer_Tick;
            _lcuConnectionTimer.Tick += LcuConnectionTimer_Tick;

            UpdateAuthenticationStatus();
            if (RiotApiService != null)
            {
                bool connected = await RiotApiService.ReadLockfileAsync(false);
                UpdateConnectionStatus(connected);
                if (connected) _lcuConnectionTimer.Start();
            }

            await LoadAvailablePassesAsync();
            UpdateApiStates();
        }

        private void ApiControl_Unloaded(object sender, RoutedEventArgs e)
        {
            _lcuConnectionTimer.Stop();
            _lcuConnectionTimer.Tick -= LcuConnectionTimer_Tick;
        }

        private async void LcuConnectionTimer_Tick(object sender, EventArgs e)
        {
            if (RiotApiService == null) return;
            bool connected = await RiotApiService.ReadLockfileAsync(false);
            UpdateConnectionStatus(connected);
            if (!connected) _lcuConnectionTimer.Stop();
        }

        private void UpdateConnectionStatus(bool connected)
        {
            ViewModel.IsConnected = connected;
            ViewModel.StatusText = connected ? $"Connected ({RiotApiService?.GetEffectiveClientType()})" : "Disconnected";
            ViewModel.StatusColor = new SolidColorBrush(Color.Parse(connected ? "#34D399" : "#F87171"));
            ViewModel.ButtonContent = connected ? "Reconnect" : "Connect";
            if (!connected && AppSettings?.ApiSettings != null)
            {
                AppSettings.ApiSettings.Token = null;
                UpdateAuthenticationStatus();
            }
        }

        private void UpdateAuthenticationStatus()
        {
            bool hasToken = AppSettings?.ApiSettings?.Token != null && AppSettings.ApiSettings.Token.Expiration > DateTime.UtcNow;
            ViewModel.IsAuthenticated = hasToken;
            ViewModel.AuthenticationStatusText = hasToken ? "Authenticated" : "Not Authenticated";
            ViewModel.AuthenticationStatusColor = new SolidColorBrush(Color.Parse(hasToken ? "#34D399" : "#F59E0B"));
            ViewModel.AuthButtonContent = hasToken ? "Refresh Token" : "Authenticate";
            ViewModel.Update(AppSettings);
        }

        private async void ConnectLcu_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                bool connected = await RiotApiService.ReadLockfileAsync(true);
                UpdateConnectionStatus(connected);
                if (connected) _lcuConnectionTimer.Start();
            }
            finally { ViewModel.IsBusy = false; }
        }

        private async void Authenticate_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                await RiotApiService.AuthenticateForUiDisplayAsync();
                UpdateAuthenticationStatus();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "API authentication failed.");
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                CustomMessageBoxService?.ShowError("Authentication", ex.Message, owner);
            }
            finally { ViewModel.IsBusy = false; }
        }

        private async void FetchSales_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                var catalog = await RiotApiService.GetSalesCatalogAsync();
                if (catalog?.Catalog != null)
                {
                    var salesOnly = catalog.Catalog
                        .Where(item => item.InventoryType == "CHAMPION_SKIN" && item.Sale != null && item.SubInventoryType != "RECOLOR")
                        .ToList();
                    ViewModel.SetFullSalesCatalog(salesOnly);
                    LogService?.LogSuccess($"Loaded {salesOnly.Count} active skin sales.");
                    UpdateApiStates();
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to fetch store sales."); }
            finally { ViewModel.IsBusy = false; }
        }

        private async void FetchMythicShop_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                var response = await RiotApiService.GetMythicShopResponseAsync();
                if (response != null)
                {
                    var categories = MythicShopParser.Parse(response);
                    ViewModel.MythicShopCategories.ReplaceRange(categories);
                    LogService?.LogSuccess($"Loaded {categories.Count} Mythic Shop categories.");
                    UpdateApiStates();
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to fetch Mythic Shop."); }
            finally { ViewModel.IsBusy = false; }
        }

        private async void FetchPass_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                string passId = ViewModel.ManualPassId;
                if (string.IsNullOrWhiteSpace(passId))
                {
                    var active = await RiotApiService.GetActivePassGroupIdAsync();
                    passId = active.Id;
                }
                if (!string.IsNullOrWhiteSpace(passId))
                {
                    await RiotApiService.GetPassRewardsProgressionAsync(passId);
                    await LoadAvailablePassesAsync();
                    LogService?.LogSuccess("Event Pass data synchronized.");
                    UpdateApiStates();
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to fetch Event Pass."); }
            finally { ViewModel.IsBusy = false; }
        }

        private async Task LoadAvailablePassesAsync()
        {
            if (DirectoriesCreator == null || !Directory.Exists(DirectoriesCreator.ApiCachePath)) return;
            var files = Directory.GetFiles(DirectoriesCreator.ApiCachePath, "*_progression.json");
            var names = files.Select(f => PathUtils.CleanPassName(Path.GetFileName(f).Replace("_progression.json", ""), forUI: true)).Distinct().ToList();
            ViewModel.AvailablePasses.Clear();
            foreach (var n in names) ViewModel.AvailablePasses.Add(n);
            await Task.CompletedTask;
        }

        private void SelectApiTab(int index)
        {
            _activeApiTab = index;
            SetPillActive(BtnTabSales, index == 0);
            SetPillActive(BtnTabMythic, index == 1);
            SetPillActive(BtnTabPasses, index == 2);
            SetPillActive(BtnTabCdn, index == 3);

            PassConfigCard.IsVisible = index == 2;
            ActionsSales.IsVisible = index == 0;
            ActionsMythic.IsVisible = index == 1;
            ActionsPasses.IsVisible = index == 2;
            ActionsCdn.IsVisible = index == 3;

            PanelSales.IsVisible = index == 0;
            PanelMythic.IsVisible = index == 1;
            PanelPasses.IsVisible = index == 2;
            PanelCdn.IsVisible = index == 3;
            UpdateApiStates();
        }

        private async void CdnSync_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.SynchronizeAsync();
        }

        private async void CdnScan_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.VerifyAsync();
        }

        private async void CdnDownload_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.DownloadCurrentPageAsync();
        }

        private async void ExportSalesPng_Click(object sender, RoutedEventArgs e)
            => await ExportControlSnapshotAsync(SalesListControl, "store_sales.png", ViewModel.SalesCatalog.Count > 0);

        private async void ExportMythicPng_Click(object sender, RoutedEventArgs e)
            => await ExportControlSnapshotAsync(MythicListControl, "mythic_shop.png", ViewModel.MythicShopCategories.Count > 0);

        private async void ExportPassPng_Click(object sender, RoutedEventArgs e)
            => await ExportControlSnapshotAsync(PassListControl, "event_pass.png", ViewModel.PassRewards.Count > 0);

        private async Task ExportControlSnapshotAsync(Control target, string defaultFileName, bool hasData)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (!hasData || target == null)
            {
                CustomMessageBoxService?.ShowInfo("Export PNG", "Load data first before exporting an image.", owner);
                return;
            }

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var file = await top.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Export API View as PNG",
                SuggestedFileName = defaultFileName,
                FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } } }
            });

            if (file == null) return;

            try
            {
                await ImageExportUtils.SaveAsPngAsync(target, file.Path.LocalPath, LogService);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to export API view as PNG.");
                CustomMessageBoxService?.ShowError("Export PNG", ex.Message, owner);
            }
        }

        private static void SetPillActive(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private void TabSales_Click(object sender, RoutedEventArgs e) => SelectApiTab(0);
        private void TabMythic_Click(object sender, RoutedEventArgs e) => SelectApiTab(1);
        private void TabPasses_Click(object sender, RoutedEventArgs e) => SelectApiTab(2);
        private void TabCdn_Click(object sender, RoutedEventArgs e) => SelectApiTab(3);

        private void UpdateApiStates()
        {
            EmptySalesState.IsVisible = ViewModel.SalesCatalog.Count == 0;
            EmptyMythicState.IsVisible = ViewModel.MythicShopCategories.Count == 0;
            EmptyPassState.IsVisible = ViewModel.PassRewards.Count == 0;

            if (_activeApiTab == 0 && ViewModel.Paginator.TotalPages > 1)
            {
                SalesPaginationBar.IsVisible = true;
                TxtSalesPageInfo.Text = ViewModel.Paginator.PageInfo;
                BtnSalesPrev.IsEnabled = ViewModel.Paginator.CanGoToPreviousPage;
                BtnSalesNext.IsEnabled = ViewModel.Paginator.CanGoToNextPage;
            }
            else
            {
                SalesPaginationBar.IsVisible = false;
            }
        }

        private void PassBrowser_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void SalesPrevPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.PreviousPage();
            UpdateApiStates();
        }

        private void SalesNextPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.NextPage();
            UpdateApiStates();
        }
    }
}
