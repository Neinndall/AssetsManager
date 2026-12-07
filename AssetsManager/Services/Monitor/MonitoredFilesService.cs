using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Media;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Services.Monitor;

public sealed class MonitoredFilesService
{
    private readonly AppSettings _appSettings;
    private readonly AssetWatcherService _assetWatcherService;
    public ObservableRangeCollection<MonitoredAsset> MonitoredAssets { get; } = new();

    public MonitoredFilesService(AppSettings appSettings, AssetWatcherService assetWatcherService)
    {
        _appSettings = appSettings;
        _assetWatcherService = assetWatcherService;
        LoadMonitoredAssets();
    }

    public void LoadMonitoredAssets()
    {
        MonitoredAssets.Clear();
        if (_appSettings.MonitoredAssets != null)
        {
            foreach (var asset in _appSettings.MonitoredAssets)
            {
                // Update visual state based on current data
                if (asset.LastUpdated != DateTime.MinValue && !asset.HasChanges)
                {
                    asset.Status = AssetStatus.UpToDate;
                    asset.StatusColor = new SolidColorBrush(Color.Parse("#34D399"));
                }
                else if (asset.HasChanges)
                {
                    asset.Status = AssetStatus.Updated;
                    asset.StatusColor = new SolidColorBrush(Color.Parse("#38BDF8"));
                }
                else
                {
                    asset.Status = AssetStatus.Pending;
                    asset.StatusColor = new SolidColorBrush(Color.Parse("#64748B"));
                }

                MonitoredAssets.Add(asset);
            }
        }
    }

    public Task<(bool anyUpdated, List<string> updatedAssetNames)> CheckAssetsUpdatesAsync(bool silent = false) =>
        _assetWatcherService.CheckAssetsAsync(MonitoredAssets, silent);
}
