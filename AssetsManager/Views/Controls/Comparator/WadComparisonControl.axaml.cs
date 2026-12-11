using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Material.Icons;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Comparator;
using AssetsManager.Views.Models.Monitor;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Controls.Comparator
{
    public partial class WadComparisonControl : UserControl
    {
        public WadComparatorService WadComparatorService { get; set; }
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public AppSettings AppSettings { get; set; }
        public TaskCancellationManager TaskCancellationManager { get; set; }
        public BackupManager BackupManager { get; set; }
        public VersionService VersionService { get; set; }

        public WadComparisonModel ViewModel => DataContext as WadComparisonModel;

        private string _lastPreferredClientKey;
        private bool _isUpdatingSources;
        private readonly SemaphoreSlim _refreshGate = new(1, 1);

        // Badge brushes
        private static readonly IBrush PbeBg = new SolidColorBrush(Color.Parse("#0F2744"));
        private static readonly IBrush PbeBorder = new SolidColorBrush(Color.Parse("#1E4D8C"));
        private static readonly IBrush PbeFg = new SolidColorBrush(Color.Parse("#38BDF8"));

        private static readonly IBrush LiveBg = new SolidColorBrush(Color.Parse("#0D2620"));
        private static readonly IBrush LiveBorder = new SolidColorBrush(Color.Parse("#145344"));
        private static readonly IBrush LiveFg = new SolidColorBrush(Color.Parse("#34D399"));

        private static readonly IBrush MutedBg = new SolidColorBrush(Color.Parse("#111620"));
        private static readonly IBrush MutedBorder = new SolidColorBrush(Color.Parse("#1C2433"));
        private static readonly IBrush MutedFg = new SolidColorBrush(Color.Parse("#64748B"));

        private static readonly IBrush MainBg = new SolidColorBrush(Color.Parse("#0284C7"));
        private static readonly IBrush MainBorder = new SolidColorBrush(Color.Parse("#0284C7"));
        private static readonly IBrush MainFg = new SolidColorBrush(Color.Parse("#FFFFFF"));

        private static readonly IBrush BackupBg = new SolidColorBrush(Color.Parse("#161E2C"));
        private static readonly IBrush BackupBorder = new SolidColorBrush(Color.Parse("#263348"));
        private static readonly IBrush BackupFg = new SolidColorBrush(Color.Parse("#CBD5E1"));

        public WadComparisonControl()
        {
            InitializeComponent();
            var model = new WadComparisonModel();
            model.PropertyChanged += (_, _) =>
            {
                if (Dispatcher.UIThread.CheckAccess()) SyncViewFromModel();
                else Dispatcher.UIThread.Post(SyncViewFromModel);
            };
            DataContext = model;
            Loaded += WadComparisonControl_Loaded;
            Unloaded += WadComparisonControl_Unloaded;
        }

        private async void WadComparisonControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
            }

            SyncViewFromModel();
            await RefreshSourcesAsync();
        }

        private void WadComparisonControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
            }
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await RefreshSourcesAsync();
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Error refreshing comparison sources after configuration save.");
                }
            });
        }

        private async Task RefreshSourcesAsync()
        {
            await _refreshGate.WaitAsync();
            try
            {
                if (ViewModel == null || AppSettings == null || BackupManager == null || VersionService == null) return;

                string preferredClientKey = GetPreferredClientKey();
                bool resetSources = _lastPreferredClientKey != null
                    && !string.Equals(_lastPreferredClientKey, preferredClientKey, StringComparison.OrdinalIgnoreCase);
                _lastPreferredClientKey = preferredClientKey;

                _isUpdatingSources = true;
                try
                {
                    if (resetSources)
                    {
                        ViewModel.SelectedTargetBackup = null;
                        ViewModel.SelectedBaseBackup = null;
                        ViewModel.NewDirectoryPath = null;
                        ViewModel.OldDirectoryPath = null;
                        ViewModel.NewWadFilePath = null;
                        ViewModel.OldWadFilePath = null;
                    }

                    if (ViewModel.IsDirectoryMode && string.IsNullOrEmpty(ViewModel.NewDirectoryPath))
                    {
                        string defaultPath = GetPreferredInitialDirectory();
                        if (!string.IsNullOrEmpty(defaultPath) && Directory.Exists(defaultPath))
                        {
                            ViewModel.DirectorySyncSuffix = GetRelativeSubDirectory(defaultPath);
                            SetPathWithSync(false, defaultPath);
                        }
                    }
                }
                finally
                {
                    _isUpdatingSources = false;
                }

                await LoadBackupsAsync();

                await ViewModel.UpdateMetadataFromPathAsync(false, ViewModel.TargetSourcePath, VersionService, BackupManager);
                if (ViewModel.IsDirectoryMode && string.IsNullOrEmpty(ViewModel.OldDirectoryPath))
                {
                    await SyncDirectoryBaseAsync(ViewModel.NewDirectoryPath);
                }
                else
                {
                    await ViewModel.UpdateMetadataFromPathAsync(true, ViewModel.BaseSourcePath, VersionService, BackupManager);
                }

                SyncViewFromModel();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error refreshing comparison sources.");
            }
            finally
            {
                _refreshGate.Release();
            }
        }

        private string GetPreferredClientKey() =>
            $"{AppSettings?.PreferredClient}:{GetPreferredInitialDirectory()}";

        private string GetPreferredInitialDirectory()
        {
            if (AppSettings == null) return null;
            return AppSettings.PreferredClient == PreferredClient.PBE
                ? AppSettings.LolPbeDirectory
                : AppSettings.LolLiveDirectory;
        }

        private string GetRelativeSubDirectory(string path)
        {
            if (string.IsNullOrEmpty(path) || BackupManager == null) return null;
            string root = BackupManager.GetGameRoot(path);
            if (string.IsNullOrEmpty(root) || string.Equals(root, path, StringComparison.OrdinalIgnoreCase)) return null;
            string relative = Path.GetRelativePath(root, path);
            if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal)) return null;
            return relative;
        }

        private void SetPathWithSync(bool isBase, string path)
        {
            if (ViewModel == null) return;

            var match = ViewModel.AvailableBackups.FirstOrDefault(b =>
                string.Equals(ViewModel.IsDirectoryMode ? ViewModel.ApplySyncSuffix(b.Path) : b.Path,
                    path, StringComparison.OrdinalIgnoreCase));

            bool wasUpdatingSources = _isUpdatingSources;
            _isUpdatingSources = true;
            try
            {
                if (isBase)
                {
                    ViewModel.SelectedBaseBackup = match;
                    if (match == null && ViewModel.IsDirectoryMode) ViewModel.OldDirectoryPath = path;
                }
                else
                {
                    ViewModel.SelectedTargetBackup = match;
                    if (match == null && ViewModel.IsDirectoryMode) ViewModel.NewDirectoryPath = path;
                }
            }
            finally
            {
                _isUpdatingSources = wasUpdatingSources;
            }
        }

        private async Task LoadBackupsAsync()
        {
            if (BackupManager == null || ViewModel == null) return;
            try
            {
                PreferredClient client = AppSettings?.PreferredClient ?? PreferredClient.PBE;
                var backups = await BackupManager.GetBackupsAsync(includeStorageMetrics: false, client: client);

                string targetPath = ViewModel.TargetSourceRoot;
                string basePath = ViewModel.BaseSourceRoot;
                var previousBaseBackup = ViewModel.SelectedBaseBackup
                    ?? ViewModel.AvailableBackups.FirstOrDefault(b =>
                        string.Equals(ViewModel.ApplySyncSuffix(b.Path), basePath, StringComparison.OrdinalIgnoreCase));
                bool baseBackupRemoved = ViewModel.IsDirectoryMode
                    && previousBaseBackup != null
                    && !previousBaseBackup.IsMainClient
                    && !backups.Any(b => string.Equals(b.Path, previousBaseBackup.Path, StringComparison.OrdinalIgnoreCase));

                _isUpdatingSources = true;
                try
                {
                    ViewModel.AvailableBackups.Clear();
                    foreach (var backup in backups) ViewModel.AvailableBackups.Add(backup);

                    if (!string.IsNullOrEmpty(targetPath)) SetPathWithSync(false, targetPath);
                    if (baseBackupRemoved) ViewModel.OldDirectoryPath = null;
                    else if (!string.IsNullOrEmpty(basePath)) SetPathWithSync(true, basePath);
                }
                finally
                {
                    _isUpdatingSources = false;
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error loading backups.");
            }
        }

        private async Task SyncDirectoryBaseAsync(string targetPath)
        {
            if (ViewModel == null || !ViewModel.IsDirectoryMode || string.IsNullOrEmpty(targetPath)
                || !string.IsNullOrEmpty(ViewModel.OldDirectoryPath)) return;

            var (isPbe, _) = BackupManager.GetPathIdentification(targetPath);
            var suggestedBackup = ViewModel.AvailableBackups
                .Where(b => !b.IsMainClient && b.IsPbe == isPbe)
                .OrderByDescending(b => b.CreationDate)
                .FirstOrDefault();

            if (suggestedBackup == null) return;

            _isUpdatingSources = true;
            try
            {
                ViewModel.SelectedBaseBackup = suggestedBackup;
            }
            finally
            {
                _isUpdatingSources = false;
            }

            await ViewModel.UpdateMetadataFromPathAsync(
                true,
                ViewModel.ApplySyncSuffix(suggestedBackup.Path),
                VersionService,
                BackupManager);
        }

        private void SyncViewFromModel()
        {
            if (ViewModel == null) return;

            bool isDir = ViewModel.IsDirectoryMode;
            TxtBasePathLabel.Text = isDir ? "DIRECTORY PATH" : "WAD FILE PATH";
            TxtTargetPathLabel.Text = isDir ? "DIRECTORY PATH" : "WAD FILE PATH";
            IconBrowseBase.Kind = isDir ? MaterialIconKind.FolderOpenOutline : MaterialIconKind.FileFindOutline;
            IconBrowseTarget.Kind = isDir ? MaterialIconKind.FolderOpenOutline : MaterialIconKind.FileFindOutline;

            TxtBasePath.Text = isDir ? ViewModel.OldDirectoryPath ?? string.Empty : ViewModel.OldWadFilePath ?? string.Empty;
            TxtTargetPath.Text = isDir ? ViewModel.NewDirectoryPath ?? string.Empty : ViewModel.NewWadFilePath ?? string.Empty;

            ApplyMetadataHud(
                ViewModel.BaseVersion, ViewModel.IsBasePbe, ViewModel.IsBaseMain,
                TxtBaseVersion, BadgeBaseEnv, TxtBaseEnv, BadgeBaseRole, TxtBaseRole);

            ApplyMetadataHud(
                ViewModel.TargetVersion, ViewModel.IsTargetPbe, ViewModel.IsTargetMain,
                TxtTargetVersion, BadgeTargetEnv, TxtTargetEnv, BadgeTargetRole, TxtTargetRole);

            BtnCompare.IsEnabled = !ViewModel.IsComparing;
        }

        private static void ApplyMetadataHud(
            string version, bool isPbe, bool isMain,
            TextBlock versionText, Border envBadge, TextBlock envText, Border roleBadge, TextBlock roleText)
        {
            bool hasVersion = !string.IsNullOrWhiteSpace(version) && version != "---";
            versionText.Text = hasVersion ? version : "---";
            versionText.Foreground = hasVersion ? MainFg : MutedFg;

            if (!hasVersion)
            {
                envBadge.Background = MutedBg;
                envBadge.BorderBrush = MutedBorder;
                envText.Text = "---";
                envText.Foreground = MutedFg;
                roleBadge.IsVisible = false;
                return;
            }

            if (isPbe)
            {
                envBadge.Background = PbeBg;
                envBadge.BorderBrush = PbeBorder;
                envText.Text = "PBE";
                envText.Foreground = PbeFg;
            }
            else
            {
                envBadge.Background = LiveBg;
                envBadge.BorderBrush = LiveBorder;
                envText.Text = "LIVE";
                envText.Foreground = LiveFg;
            }

            roleBadge.IsVisible = true;
            if (isMain)
            {
                roleBadge.Background = MainBg;
                roleBadge.BorderBrush = MainBorder;
                roleText.Text = "MAIN";
                roleText.Foreground = MainFg;
            }
            else
            {
                roleBadge.Background = BackupBg;
                roleBadge.BorderBrush = BackupBorder;
                roleText.Text = "BACKUP";
                roleText.Foreground = BackupFg;
            }
        }

        private void DirectoryMode_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.IsDirectoryMode = true;
            if (!BtnDirectoryMode.Classes.Contains("active")) BtnDirectoryMode.Classes.Add("active");
            BtnSingleFileMode.Classes.Remove("active");
            SyncViewFromModel();
        }

        private void SingleFileMode_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.IsDirectoryMode = false;
            if (!BtnSingleFileMode.Classes.Contains("active")) BtnSingleFileMode.Classes.Add("active");
            BtnDirectoryMode.Classes.Remove("active");
            SyncViewFromModel();
        }

        private async void BaseBackupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_isUpdatingSources || ViewModel == null) return;
                if (BaseBackupCombo.SelectedItem is BackupModel backup)
                {
                    string effectivePath = ViewModel.IsDirectoryMode
                        ? ViewModel.ApplySyncSuffix(backup.Path)
                        : backup.Path;
                    await ViewModel.UpdateMetadataFromPathAsync(true, effectivePath, VersionService, BackupManager);
                    if (ViewModel.IsFileMode)
                    {
                        await SyncWadFilePathsAsync(backup.Path);
                    }
                    SyncViewFromModel();
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error updating base comparison source.");
            }
        }

        private async void TargetBackupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_isUpdatingSources || ViewModel == null) return;
                if (TargetBackupCombo.SelectedItem is BackupModel backup)
                {
                    string effectivePath = ViewModel.IsDirectoryMode
                        ? ViewModel.ApplySyncSuffix(backup.Path)
                        : backup.Path;
                    await ViewModel.UpdateMetadataFromPathAsync(false, effectivePath, VersionService, BackupManager);

                    if (ViewModel.IsDirectoryMode && string.IsNullOrEmpty(ViewModel.OldDirectoryPath))
                    {
                        await SyncDirectoryBaseAsync(effectivePath);
                    }
                    SyncViewFromModel();
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error updating target comparison source.");
            }
        }

        private async void BrowseBase_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ViewModel == null) return;
                var top = TopLevel.GetTopLevel(this);
                if (top?.StorageProvider == null) return;

                var startLocation = await top.StorageProvider.TryGetStartLocationAsync(GetPreferredInitialDirectory());

                if (ViewModel.IsDirectoryMode)
                {
                    var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    {
                        Title = "Select old directory",
                        SuggestedStartLocation = startLocation
                    });
                    if (folders.Count > 0)
                    {
                        string oldPath = folders[0].Path.LocalPath;
                        SetPathWithSync(true, oldPath);
                        await ViewModel.UpdateMetadataFromPathAsync(true, oldPath, VersionService, BackupManager);
                    }
                }
                else
                {
                    var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Select old WAD file",
                        SuggestedStartLocation = startLocation,
                        FileTypeFilter = new[] { new FilePickerFileType("WAD Archives") { Patterns = new[] { "*.wad.client", "*.wad" } } }
                    });
                    if (files.Count > 0)
                    {
                        ViewModel.OldWadFilePath = files[0].Path.LocalPath;
                        await ViewModel.UpdateMetadataFromPathAsync(true, ViewModel.OldWadFilePath, VersionService, BackupManager);
                    }
                }
                SyncViewFromModel();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error selecting base source.");
            }
        }

        private async void BrowseTarget_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ViewModel == null) return;
                var top = TopLevel.GetTopLevel(this);
                if (top?.StorageProvider == null) return;

                var startLocation = await top.StorageProvider.TryGetStartLocationAsync(GetPreferredInitialDirectory());

                if (ViewModel.IsDirectoryMode)
                {
                    var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    {
                        Title = "Select new directory",
                        SuggestedStartLocation = startLocation
                    });
                    if (folders.Count > 0)
                    {
                        string newPath = folders[0].Path.LocalPath;
                        ViewModel.DirectorySyncSuffix = GetRelativeSubDirectory(newPath);
                        SetPathWithSync(false, newPath);
                        await ViewModel.UpdateMetadataFromPathAsync(false, newPath, VersionService, BackupManager);

                        if (string.IsNullOrEmpty(ViewModel.OldDirectoryPath))
                        {
                            await SyncDirectoryBaseAsync(newPath);
                        }
                    }
                }
                else
                {
                    var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Select new WAD file",
                        SuggestedStartLocation = startLocation,
                        FileTypeFilter = new[] { new FilePickerFileType("WAD Archives") { Patterns = new[] { "*.wad.client", "*.wad" } } }
                    });
                    if (files.Count > 0)
                    {
                        string newPath = files[0].Path.LocalPath;
                        ViewModel.NewWadFilePath = newPath;
                        await ViewModel.UpdateMetadataFromPathAsync(false, newPath, VersionService, BackupManager);

                        if (string.IsNullOrEmpty(ViewModel.OldWadFilePath))
                        {
                            var (isPbe, _) = BackupManager.GetPathIdentification(newPath);
                            var suggestedBackup = ViewModel.AvailableBackups
                                .Where(b => !b.IsMainClient && b.IsPbe == isPbe)
                                .OrderByDescending(b => b.CreationDate)
                                .FirstOrDefault()
                                ?? ViewModel.AvailableBackups.FirstOrDefault(b => b.IsMainClient && b.IsPbe == !isPbe);

                            if (suggestedBackup != null)
                            {
                                _isUpdatingSources = true;
                                try { ViewModel.SelectedBaseBackup = suggestedBackup; }
                                finally { _isUpdatingSources = false; }

                                await SyncWadFilePathsAsync(suggestedBackup.Path);
                                SyncViewFromModel();
                                return;
                            }
                        }
                        await SyncWadFilePathsAsync();
                    }
                }
                SyncViewFromModel();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error selecting target source.");
            }
        }

        private async Task SyncWadFilePathsAsync(string overrideBaseRoot = null)
        {
            if (ViewModel == null || !ViewModel.IsFileMode || string.IsNullOrEmpty(ViewModel.NewWadFilePath)) return;

            string targetRoot = GetBaseGameDirectory(ViewModel.NewWadFilePath);
            if (string.IsNullOrEmpty(targetRoot)) return;

            try
            {
                string relativePath = Path.GetRelativePath(targetRoot, ViewModel.NewWadFilePath);
                string baseRoot = overrideBaseRoot ?? ViewModel.BaseSourceRoot;

                if (!string.IsNullOrEmpty(baseRoot))
                {
                    string expectedPath = Path.Combine(baseRoot, relativePath);
                    bool exists = await Task.Run(() => File.Exists(expectedPath));

                    if (!exists && expectedPath.EndsWith(".wad.client", StringComparison.OrdinalIgnoreCase))
                    {
                        string altPath = expectedPath.Substring(0, expectedPath.Length - 7);
                        if (await Task.Run(() => File.Exists(altPath))) { expectedPath = altPath; exists = true; }
                    }

                    if (exists)
                    {
                        ViewModel.OldWadFilePath = expectedPath;
                        await ViewModel.UpdateMetadataFromPathAsync(true, expectedPath, VersionService, BackupManager);
                    }
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error during WAD sync.");
            }
        }

        private string GetBaseGameDirectory(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return null;
            filePath = Path.GetFullPath(filePath);

            if (!string.IsNullOrEmpty(AppSettings?.LolPbeDirectory) && filePath.StartsWith(AppSettings.LolPbeDirectory, StringComparison.OrdinalIgnoreCase))
                return AppSettings.LolPbeDirectory;
            if (!string.IsNullOrEmpty(AppSettings?.LolLiveDirectory) && filePath.StartsWith(AppSettings.LolLiveDirectory, StringComparison.OrdinalIgnoreCase))
                return AppSettings.LolLiveDirectory;

            foreach (var backup in ViewModel.AvailableBackups)
            {
                if (filePath.StartsWith(backup.Path, StringComparison.OrdinalIgnoreCase))
                    return backup.Path;
            }

            string dir = Path.GetDirectoryName(filePath);
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "Game")) || Directory.Exists(Path.Combine(dir, "Plugins")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            return Path.GetDirectoryName(filePath);
        }

        private async void RunComparison_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;

            if (string.IsNullOrWhiteSpace(ViewModel.BaseSourcePath) || string.IsNullOrWhiteSpace(ViewModel.TargetSourcePath))
            {
                string msg = ViewModel.IsDirectoryMode
                    ? "Please select both directories before comparing."
                    : "Please select both WAD files before comparing.";
                await CustomMessageBoxService.ShowWarningAsync("Missing Paths", msg, owner);
                return;
            }

            ViewModel.IsComparing = true;
            SyncViewFromModel();
            try
            {
                var ct = TaskCancellationManager.PrepareNewOperation();
                string version = !string.IsNullOrWhiteSpace(ViewModel.TargetVersion) && ViewModel.TargetVersion != "---"
                    ? ViewModel.TargetVersion
                    : "Comparison";

                if (ViewModel.IsDirectoryMode)
                {
                    await WadComparatorService.CompareWadsAsync(ViewModel.BaseSourcePath, ViewModel.TargetSourcePath, version, ct);
                }
                else
                {
                    await WadComparatorService.CompareSingleWadAsync(ViewModel.BaseSourcePath, ViewModel.TargetSourcePath, version, ct);
                }
            }
            catch (OperationCanceledException)
            {
                LogService?.LogWarning("WAD comparison was cancelled.");
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "WAD comparison failed.");
                await CustomMessageBoxService.ShowErrorAsync("Comparison Error", ex.Message, owner);
            }
            finally
            {
                ViewModel.IsComparing = false;
                SyncViewFromModel();
            }
        }
    }
}
