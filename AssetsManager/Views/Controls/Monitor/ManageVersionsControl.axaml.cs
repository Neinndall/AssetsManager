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
        private bool _isGameTab;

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

        private void OnBackupsChanged() => Dispatcher.UIThread.Post(async () => await RefreshTargetInstallationsAsync());
        private void OnConfigurationSaved(object sender, EventArgs e) => Dispatcher.UIThread.Post(async () =>
        {
            _viewModel?.SyncPreferredLocale();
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
        {
            _isGameTab = false;
            if (!BtnTabClient.Classes.Contains("active")) BtnTabClient.Classes.Add("active");
            BtnTabGame.Classes.Remove("active");
            PanelLeagueClient.IsVisible = true;
            PanelGameClient.IsVisible = false;
            _viewModel?.SetActiveTab(false);
            UpdateTabsAndPagination();
        }

        private void TabGame_Click(object sender, RoutedEventArgs e)
        {
            _isGameTab = true;
            if (!BtnTabGame.Classes.Contains("active")) BtnTabGame.Classes.Add("active");
            BtnTabClient.Classes.Remove("active");
            PanelLeagueClient.IsVisible = false;
            PanelGameClient.IsVisible = true;
            _viewModel?.SetActiveTab(true);
            UpdateTabsAndPagination();
        }

        private void VersionCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control ctl && ctl.DataContext is VersionFileInfo info)
            {
                bool multiSelect = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                if (!multiSelect)
                {
                    bool wasSelected = info.IsSelected;
                    var list = _isGameTab ? _viewModel?.AllLoLGameClientVersions : _viewModel?.AllLeagueClientVersions;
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

            IPaginationModel paginator = _isGameTab ? _viewModel.LoLGameClientPaginator : _viewModel.LeagueClientPaginator;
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
            IPaginationModel paginator = _isGameTab ? _viewModel?.LoLGameClientPaginator : _viewModel?.LeagueClientPaginator;
            if (paginator != null && paginator.CanGoToPreviousPage)
            {
                paginator.PreviousPage();
                UpdateTabsAndPagination();
            }
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            IPaginationModel paginator = _isGameTab ? _viewModel?.LoLGameClientPaginator : _viewModel?.LeagueClientPaginator;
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
                    ? new HashSet<string>(_viewModel.AllLeagueClientVersions.Concat(_viewModel.AllLoLGameClientVersions).Select(f => f.FileName))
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
                    }
                    _viewModel.LeagueClientPaginator.SetFullList(_viewModel.AllLeagueClientVersions);
                    _viewModel.LoLGameClientPaginator.SetFullList(_viewModel.AllLoLGameClientVersions);
                    UpdateTabsAndPagination();
                }
            }
        }
    }
}
