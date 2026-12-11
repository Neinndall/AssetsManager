using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Controls.Monitor;

namespace AssetsManager.Views
{
    public partial class MonitorWindow : UserControl
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly MonitoredFilesService _monitoredFilesService;
        private readonly PbeStatusService _pbeStatusService;
        private readonly AppSettings _appSettings;
        private readonly VersionService _versionService;
        private readonly Status _statusService;
        private readonly UpdateCheckService _updateCheckService;
        private readonly DiffViewService _diffViewService;
        private readonly AssetWatcherService _assetWatcherService;
        private readonly LogService _logService;
        private readonly CustomMessageBoxService _customMessageBoxService;
        private readonly ComparisonHistoryService _comparisonHistoryService;
        private readonly AssetDownloader _assetDownloader;
        private readonly TaskCancellationManager _taskCancellationManager;
        private readonly BackupManager _backupManager;
        private readonly RiotApiService _riotApiService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly AssetCatalogService _assetCatalog;

        private readonly Dictionary<string, UserControl> _tabControls = new(StringComparer.Ordinal);
        private readonly Button[] _tabButtons;
        private string _activeTab;

        public MonitorWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public MonitorWindow(
            IServiceProvider serviceProvider,
            MonitoredFilesService monitoredFilesService,
            PbeStatusService pbeStatusService,
            AppSettings appSettings,
            VersionService versionService,
            Status statusService,
            UpdateCheckService updateCheckService,
            DiffViewService diffViewService,
            AssetWatcherService assetWatcherService,
            LogService logService,
            CustomMessageBoxService customMessageBoxService,
            ComparisonHistoryService comparisonHistoryService,
            AssetDownloader assetDownloader,
            TaskCancellationManager taskCancellationManager,
            BackupManager backupManager,
            RiotApiService riotApiService,
            DirectoriesCreator directoriesCreator,
            AssetCatalogService assetCatalog)
        {
            _serviceProvider = serviceProvider;
            _monitoredFilesService = monitoredFilesService;
            _pbeStatusService = pbeStatusService;
            _appSettings = appSettings;
            _versionService = versionService;
            _statusService = statusService;
            _updateCheckService = updateCheckService;
            _diffViewService = diffViewService;
            _assetWatcherService = assetWatcherService;
            _logService = logService;
            _customMessageBoxService = customMessageBoxService;
            _comparisonHistoryService = comparisonHistoryService;
            _assetDownloader = assetDownloader;
            _taskCancellationManager = taskCancellationManager;
            _backupManager = backupManager;
            _riotApiService = riotApiService;
            _directoriesCreator = directoriesCreator;
            _assetCatalog = assetCatalog;

            InitializeComponent();

            _tabButtons = new[]
            {
                TabDashboard,
                TabFileWatcher,
                TabHistory,
                TabAssetTracker,
                TabVersions,
                TabBackups,
                TabApi
            };

            Unloaded += MonitorWindow_Unloaded;
            LoadTab("Dashboard");
        }

        private void TabButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string key)
            {
                LoadTab(key);
            }
        }

        private void LoadTab(string tabKey)
        {
            if (string.IsNullOrWhiteSpace(tabKey) || (_activeTab == tabKey && MonitorContentArea.Content != null))
                return;

            foreach (var btn in _tabButtons)
            {
                if (string.Equals(btn.Tag?.ToString(), tabKey, StringComparison.Ordinal))
                {
                    if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
                }
                else
                {
                    btn.Classes.Remove("active");
                }
            }

            if (!_tabControls.TryGetValue(tabKey, out var control))
            {
                control = CreateTabControl(tabKey);
                if (control == null) return;
                _tabControls[tabKey] = control;
            }

            MonitorContentArea.Content = control;
            _activeTab = tabKey;
        }

        private UserControl CreateTabControl(string key) => key switch
        {
            "Dashboard" => new MonitorDashboardControl
            {
                MonitoredFilesService = _monitoredFilesService,
                CatalogService = _assetCatalog,
                PbeStatusService = _pbeStatusService,
                AppSettings = _appSettings,
                VersionService = _versionService,
                StatusService = _statusService,
                UpdateCheckService = _updateCheckService
            },
            "Watcher" => new AssetWatcherControl
            {
                MonitoredFilesService = _monitoredFilesService,
                ServiceProvider = _serviceProvider,
                DiffViewService = _diffViewService,
                AssetWatcherService = _assetWatcherService,
                AppSettings = _appSettings,
                LogService = _logService,
                CustomMessageBoxService = _customMessageBoxService
            },
            "History" => new HistoryViewControl
            {
                AppSettings = _appSettings,
                LogService = _logService,
                CustomMessageBoxService = _customMessageBoxService,
                DiffViewService = _diffViewService,
                ComparisonHistoryService = _comparisonHistoryService,
                ServiceProvider = _serviceProvider
            },
            "Tracker" => new AssetTrackerControl
            {
                CatalogService = _assetCatalog,
                AssetDownloader = _assetDownloader,
                LogService = _logService,
                CustomMessageBoxService = _customMessageBoxService,
                AppSettings = _appSettings
            },
            "Versions" => new ManageVersionsControl
            {
                VersionService = _versionService,
                LogService = _logService,
                AppSettings = _appSettings,
                CustomMessageBoxService = _customMessageBoxService,
                TaskCancellationManager = _taskCancellationManager,
                BackupManager = _backupManager
            },
            "Backups" => new BackupsControl
            {
                BackupManager = _backupManager,
                LogService = _logService,
                AppSettings = _appSettings,
                CustomMessageBoxService = _customMessageBoxService,
                TaskCancellationManager = _taskCancellationManager,
                ServiceProvider = _serviceProvider
            },
            "Api" => new ApiControl
            {
                RiotApiService = _riotApiService,
                AppSettings = _appSettings,
                CustomMessageBoxService = _customMessageBoxService,
                LogService = _logService,
                DirectoriesCreator = _directoriesCreator,
                CatalogService = _assetCatalog,
                AssetDownloader = _assetDownloader
            },
            _ => null
        };

        private void MonitorWindow_Unloaded(object sender, RoutedEventArgs e)
        {
            foreach (var ctrl in _tabControls.Values)
            {
                if (ctrl is IDisposable disposable) disposable.Dispose();
            }
            _tabControls.Clear();
        }
    }
}
