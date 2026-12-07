using System;
using Avalonia.Controls;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class MonitorDashboardControl : UserControl, IDisposable
    {
        private MonitoredFilesService _monitoredFilesService;
        public MonitoredFilesService MonitoredFilesService { get => _monitoredFilesService; set { _monitoredFilesService = value; TryInitModel(); } }

        private AssetCatalogService _assetCatalog;
        public AssetCatalogService CatalogService { get => _assetCatalog; set { _assetCatalog = value; TryInitModel(); } }

        private PbeStatusService _pbeStatusService;
        public PbeStatusService PbeStatusService { get => _pbeStatusService; set { _pbeStatusService = value; TryInitModel(); } }

        private AppSettings _appSettings;
        public AppSettings AppSettings { get => _appSettings; set { _appSettings = value; TryInitModel(); } }

        private VersionService _versionService;
        public VersionService VersionService { get => _versionService; set { _versionService = value; TryInitModel(); } }

        private Status _statusService;
        public Status StatusService { get => _statusService; set { _statusService = value; TryInitModel(); } }

        private UpdateCheckService _updateCheckService;
        public UpdateCheckService UpdateCheckService { get => _updateCheckService; set { _updateCheckService = value; TryInitModel(); } }

        public MonitorDashboardModel ViewModel => DataContext as MonitorDashboardModel;

        public MonitorDashboardControl()
        {
            InitializeComponent();
        }

        public void Dispose()
        {
            if (DataContext is IDisposable disposableModel)
            {
                disposableModel.Dispose();
            }
            DataContext = null;
        }

        private void TryInitModel()
        {
            if (DataContext == null &&
                MonitoredFilesService != null &&
                CatalogService != null &&
                PbeStatusService != null &&
                AppSettings != null &&
                VersionService != null &&
                StatusService != null &&
                UpdateCheckService != null)
            {
                DataContext = new MonitorDashboardModel(
                    MonitoredFilesService,
                    CatalogService,
                    PbeStatusService,
                    AppSettings,
                    VersionService,
                    StatusService,
                    UpdateCheckService);
            }
        }
    }
}
