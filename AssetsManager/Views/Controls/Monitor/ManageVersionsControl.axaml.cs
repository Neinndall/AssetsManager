using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Shared;
using AssetsManager.Views.Models.Versions;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class ManageVersionsControl : UserControl
    {
        public VersionService VersionService { get; set; }
        public LogService LogService { get; set; }
        public AppSettings AppSettings { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public TaskCancellationManager TaskCancellationManager { get; set; }
        public BackupManager BackupManager { get; set; }

        private ManageVersions _viewModel;
        public ManageVersions ViewModel => _viewModel;
        private ManageVersionsTab _activeTab = ManageVersionsTab.LeagueClient;

        public ManageVersionsControl()
        {
            InitializeComponent();
            Loaded += ManageVersionsControl_Loaded;
            Unloaded += ManageVersionsControl_Unloaded;
        }

        private async void ManageVersionsControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_viewModel == null && VersionService != null && LogService != null)
            {
                _viewModel = new ManageVersions(VersionService, LogService, AppSettings);
                DataContext = _viewModel;
                await _viewModel.LoadVersionFilesAsync();
            }

            if (VersionService != null)
            {
                VersionService.ManifestLocalesDiscovered -= OnManifestLocalesDiscovered;
                VersionService.ManifestLocalesDiscovered += OnManifestLocalesDiscovered;
            }

            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
            }

            if (BackupManager != null)
            {
                BackupManager.BackupsChanged -= OnBackupsChanged;
                BackupManager.BackupsChanged += OnBackupsChanged;
            }

            await RefreshTargetInstallationsAsync();
            UpdateTabsAndPagination();
        }

        private void ManageVersionsControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (VersionService != null) VersionService.ManifestLocalesDiscovered -= OnManifestLocalesDiscovered;
            if (AppSettings != null) AppSettings.ConfigurationSaved -= OnConfigurationSaved;
            if (BackupManager != null) BackupManager.BackupsChanged -= OnBackupsChanged;
        }

        private void OnManifestLocalesDiscovered(IReadOnlyCollection<string> locales)
            => Dispatcher.UIThread.Post(() => _viewModel?.MergeDiscoveredLocales(locales));

        private void LocaleFlyout_Opened(object sender, EventArgs e)
        {
            _viewModel?.ResetLocaleSearch();
        }

        private void OnlyPreferredLocale_Click(object sender, RoutedEventArgs e)
        {
            _viewModel?.SelectOnlyPreferredLocale();
        }

        private void ClearLocales_Click(object sender, RoutedEventArgs e)
        {
            _viewModel?.ClearLocales();
        }

        private void OnBackupsChanged() => Dispatcher.UIThread.Post(async () => await RefreshTargetInstallationsAsync());
        private void OnConfigurationSaved(object sender, EventArgs e) => Dispatcher.UIThread.Post(async () =>
        {
            _viewModel?.SyncPreferredLocale();
            _viewModel?.RefreshTftTargetDisplay();
            await RefreshTargetInstallationsAsync();
        });

        private async Task RefreshTargetInstallationsAsync()
        {
            if (_viewModel == null) return;
            try
            {
                await _viewModel.LoadTargetInstallationsAsync(BackupManager, AppSettings);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to refresh target installations.");
            }
        }

        private void TabClient_Click(object sender, RoutedEventArgs e)
            => SwitchTab(ManageVersionsTab.LeagueClient);

        private void TabGame_Click(object sender, RoutedEventArgs e)
            => SwitchTab(ManageVersionsTab.GameClient);

        private void TabTft_Click(object sender, RoutedEventArgs e)
            => SwitchTab(ManageVersionsTab.TftPbe);

        private void SwitchTab(ManageVersionsTab tab)
        {
            _activeTab = tab;

            SetPillActive(BtnTabClient, tab == ManageVersionsTab.LeagueClient);
            SetPillActive(BtnTabGame, tab == ManageVersionsTab.GameClient);
            SetPillActive(BtnTabTft, tab == ManageVersionsTab.TftPbe);

            PanelLeagueClient.IsVisible = tab == ManageVersionsTab.LeagueClient;
            PanelGameClient.IsVisible = tab == ManageVersionsTab.GameClient;
            PanelTftPbe.IsVisible = tab == ManageVersionsTab.TftPbe;

            bool isTft = tab == ManageVersionsTab.TftPbe;
            TxtLoLTargetSummary.IsVisible = !isTft;
            TxtTftTargetSummary.IsVisible = isTft;
            CmbTargetInstallation.IsVisible = !isTft;
            CmbTftTargetInstallation.IsVisible = isTft;

            _viewModel?.SetActiveTab(tab);
            _viewModel?.RefreshTftTargetDisplay();
            UpdateTabsAndPagination();
        }

        private static void SetPillActive(Button button, bool active)
        {
            if (active)
            {
                if (!button.Classes.Contains("active")) button.Classes.Add("active");
            }
            else
            {
                button.Classes.Remove("active");
            }
        }

        private List<VersionFileInfo> GetActiveVersionList() => _activeTab switch
        {
            ManageVersionsTab.GameClient => _viewModel?.AllLoLGameClientVersions,
            ManageVersionsTab.TftPbe => _viewModel?.AllTftPbeVersions,
            _ => _viewModel?.AllLeagueClientVersions
        };

        private IPaginationModel GetActivePaginator() => _activeTab switch
        {
            ManageVersionsTab.GameClient => _viewModel?.LoLGameClientPaginator,
            ManageVersionsTab.TftPbe => _viewModel?.TftPbePaginator,
            _ => _viewModel?.LeagueClientPaginator
        };

        private void VersionCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control ctl && ctl.DataContext is VersionFileInfo info)
            {
                bool multiSelect = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                if (!multiSelect)
                {
                    bool wasSelected = info.IsSelected;
                    var list = GetActiveVersionList();
                    if (list != null)
                    {
                        foreach (var item in list) item.IsSelected = false;
                    }
                    info.IsSelected = !wasSelected;
                }
                else
                {
                    info.IsSelected = !info.IsSelected;
                }
            }
        }

        private void UpdateTabsAndPagination()
        {
            if (_viewModel == null) return;

            EmptyClientState.IsVisible = _viewModel.LeagueClientPaginator.PagedItems.Count == 0;
            EmptyGameState.IsVisible = _viewModel.LoLGameClientPaginator.PagedItems.Count == 0;
            EmptyTftState.IsVisible = _viewModel.TftPbePaginator.PagedItems.Count == 0;

            IPaginationModel paginator = GetActivePaginator();
            if (paginator != null && paginator.TotalPages > 1)
            {
                PaginationPanel.IsVisible = true;
                TxtPageInfo.Text = paginator.PageInfo;
                BtnPrevPage.IsEnabled = paginator.CanGoToPreviousPage;
                BtnNextPage.IsEnabled = paginator.CanGoToNextPage;
            }
            else
            {
                PaginationPanel.IsVisible = false;
            }
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            IPaginationModel paginator = GetActivePaginator();
            if (paginator != null && paginator.CanGoToPreviousPage)
            {
                paginator.PreviousPage();
                UpdateTabsAndPagination();
            }
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            IPaginationModel paginator = GetActivePaginator();
            if (paginator != null && paginator.CanGoToNextPage)
            {
                paginator.NextPage();
                UpdateTabsAndPagination();
            }
        }

        private async void FetchVersions_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (VersionService == null || LogService == null)
            {
                await CustomMessageBoxService.ShowErrorAsync("Error", "Services not initialized.", owner);
                return;
            }

            try
            {
                var knownFileNames = _viewModel != null
                    ? new HashSet<string>(_viewModel.AllLeagueClientVersions
                        .Concat(_viewModel.AllLoLGameClientVersions)
                        .Concat(_viewModel.AllTftPbeVersions)
                        .Select(f => f.FileName))
                    : new HashSet<string>();

                DateTime? manifestDate = _viewModel?.SelectedManifestDate?.Date;
                await VersionService.FetchAllVersionsAsync(manifestDate);
                if (_viewModel != null)
                {
                    await _viewModel.LoadVersionFilesAsync();
                    _viewModel.MarkNewFiles(knownFileNames);
                    UpdateTabsAndPagination();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService.LogError(ex, "Failed to fetch versions.");
                await CustomMessageBoxService.ShowErrorAsync("Error", $"Failed to fetch versions: {ex.Message}", owner);
            }
        }

        private async void GetLeagueClient_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var selected = _viewModel?.AllLeagueClientVersions.Where(v => v.IsSelected).ToList();
            if (selected == null || selected.Count == 0)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select a League Client version from the list first.", owner);
                return;
            }
            if (selected.Count > 1)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select only one League Client version at a time.", owner);
                return;
            }

            var (target, locales) = await ValidateDownloadTargetAndLocalesAsync(owner);
            if (target == null || locales == null) return;

            var ct = TaskCancellationManager.PrepareNewOperation();
            await VersionService.DownloadPluginsAsync(selected[0].Content, target.Path, locales, ct);
        }

        private async void GetLoLGameClient_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var selected = _viewModel?.AllLoLGameClientVersions.Where(v => v.IsSelected).ToList();
            if (selected == null || selected.Count == 0)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select a Game Client version from the list first.", owner);
                return;
            }
            if (selected.Count > 1)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select only one Game Client version at a time.", owner);
                return;
            }

            var (target, locales) = await ValidateDownloadTargetAndLocalesAsync(owner);
            if (target == null || locales == null) return;

            var ct = TaskCancellationManager.PrepareNewOperation();
            await VersionService.DownloadGameClientAsync(selected[0].Content, target.Path, locales, ct);
        }

        private async void GetTftPbe_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var selected = _viewModel?.AllTftPbeVersions.Where(v => v.IsSelected).ToList();
            if (selected == null || selected.Count == 0)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select a TFT PBE version from the list first.", owner);
                return;
            }
            if (selected.Count > 1)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select only one TFT PBE version at a time.", owner);
                return;
            }

            string tftDirectory = _viewModel?.SelectedTftTargetInstallation?.Path ?? AppSettings?.TftPbeDirectory;
            if (string.IsNullOrWhiteSpace(tftDirectory))
            {
                await CustomMessageBoxService.ShowErrorAsync("Error", "TFT PBE directory is not configured. Set it in Settings > Default Paths > TFT PBE Directory.", owner);
                return;
            }

            var ct = TaskCancellationManager.PrepareNewOperation();
            await VersionService.DownloadTftClientAsync(selected[0].Content, tftDirectory, ct);
        }

        private async Task<(TargetInstallationOption Target, List<string> Locales)> ValidateDownloadTargetAndLocalesAsync(Window owner)
        {
            var target = _viewModel?.SelectedTargetInstallation;
            if (target == null || string.IsNullOrEmpty(target.Path))
            {
                await CustomMessageBoxService.ShowErrorAsync("Error", "No target installation selected. Configure paths in Settings > Default Paths.", owner);
                return (null, null);
            }

            var locales = _viewModel.AvailableLocales.Where(l => l.IsSelected).Select(l => l.Code).ToList();
            if (locales.Count == 0)
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "Please select at least one locale to download.", owner);
                return (null, null);
            }

            return (target, locales);
        }

        private async void DeleteSelectedVersions_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var selected = _viewModel.AllLeagueClientVersions.Where(v => v.IsSelected)
                .Concat(_viewModel.AllLoLGameClientVersions.Where(v => v.IsSelected))
                .Concat(_viewModel.AllTftPbeVersions.Where(v => v.IsSelected))
                .ToList();

            if (!selected.Any())
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", "No versions selected to delete.", owner);
                return;
            }

            if (await CustomMessageBoxService.ShowYesNoAsync("Delete Versions", $"Delete {selected.Count} selected version file(s)?", owner) == true)
            {
                if (VersionService.DeleteVersionFiles(selected))
                {
                    foreach (var v in selected)
                    {
                        _viewModel.AllLeagueClientVersions.Remove(v);
                        _viewModel.AllLoLGameClientVersions.Remove(v);
                        _viewModel.AllTftPbeVersions.Remove(v);
                    }
                    _viewModel.LeagueClientPaginator.SetFullList(_viewModel.AllLeagueClientVersions);
                    _viewModel.LoLGameClientPaginator.SetFullList(_viewModel.AllLoLGameClientVersions);
                    _viewModel.TftPbePaginator.SetFullList(_viewModel.AllTftPbeVersions);
                    UpdateTabsAndPagination();
                }
            }
        }
    }
}
