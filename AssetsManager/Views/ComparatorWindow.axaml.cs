using Microsoft.Extensions.DependencyInjection;
using Avalonia.Controls;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;

namespace AssetsManager.Views
{
    public partial class ComparatorWindow : UserControl
    {
        public ComparatorWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ComparatorWindow(
            WadComparatorService wadComparatorService,
            LogService logService,
            CustomMessageBoxService customMessageBoxService,
            AppSettings appSettings,
            TaskCancellationManager taskCancellationManager,
            BackupManager backupManager,
            VersionService versionService)
        {
            InitializeComponent();

            ComparisonControl.WadComparatorService = wadComparatorService;
            ComparisonControl.LogService = logService;
            ComparisonControl.CustomMessageBoxService = customMessageBoxService;
            ComparisonControl.AppSettings = appSettings;
            ComparisonControl.TaskCancellationManager = taskCancellationManager;
            ComparisonControl.BackupManager = backupManager;
            ComparisonControl.VersionService = versionService;
        }
    }
}
