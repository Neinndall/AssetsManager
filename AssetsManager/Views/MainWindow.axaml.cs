using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Monitor;
using AssetsManager.Services.Updater;
using AssetsManager.Services.News;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.News;
using AssetsManager.Views.Models.Notifications;
using AssetsManager.Views.Models.Wad;

namespace AssetsManager.Views
{
    public partial class MainWindow : Window
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly LogService _logService;
        private readonly AppSettings _appSettings;
        private readonly ProgressUIManager _progressUIManager;
        private readonly TaskCancellationManager _taskCancellationManager;
        private readonly NotificationService _notificationService;
        private readonly UpdateCheckService _updateCheckService;
        private readonly HashResolverService _hashResolverService;
        private readonly BackupManager _backupManager;
        private readonly VersionService _versionService;
        private readonly WadComparatorService _wadComparatorService;
        private readonly ExtractionService _extractionService;

        private readonly Dictionary<string, (Button Button, Path Icon)> _navItems;
        private readonly TextBlock[] _collapsibleLabels;
        private const double CollapsedLogHeight = 36;
        private const double DefaultLogHeight = 170;
        private const double ExpandedLogThreshold = 42;

        private bool _sidebarCollapsed = true;
        private bool _isLogMinimized;
        private double _lastLogHeight = DefaultLogHeight;
        private TrayIcon _trayIcon;
        private WindowsTrayNotifier _trayNotifier;
        private string _activeModuleKey = "Home";
        private HashGuessingWindow _hashGuessingWindow;
        private ExplorerWindow _explorerWindow;
        private ViewerWindow _viewerWindow;

        private static readonly IBrush ActiveIconBrush = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush InactiveIconBrush = new SolidColorBrush(Color.Parse("#94A3B8"));

        public MainWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public MainWindow(
            IServiceProvider serviceProvider,
            LogService logService,
            AppSettings appSettings,
            ProgressUIManager progressUIManager,
            TaskCancellationManager taskCancellationManager,
            NotificationService notificationService,
            UpdateCheckService updateCheckService,
            HashResolverService hashResolverService,
            BackupManager backupManager,
            VersionService versionService,
            WadComparatorService wadComparatorService,
            ExtractionService extractionService)
        {
            InitializeComponent();

            _serviceProvider = serviceProvider;
            _logService = logService;
            _appSettings = appSettings;
            _progressUIManager = progressUIManager;
            _taskCancellationManager = taskCancellationManager;
            _notificationService = notificationService;
            _updateCheckService = updateCheckService;
            _hashResolverService = hashResolverService;
            _backupManager = backupManager;
            _versionService = versionService;
            _wadComparatorService = wadComparatorService;
            _extractionService = extractionService;

            _navItems = new Dictionary<string, (Button, Path)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Home"] = (NavHomeButton, NavIconHome),
                ["Comparator"] = (NavComparatorButton, NavIconComparator),
                ["Explorer"] = (NavExplorerButton, NavIconExplorer),
                ["Viewer"] = (NavViewerButton, NavIconViewer),
                ["HashLab"] = (NavHashLabButton, NavIconHashLab),
                ["News"] = (NavNewsButton, NavIconNews),
                ["Monitor"] = (NavMonitorButton, NavIconMonitor),
                ["Settings"] = (NavSettingsButton, NavIconSettings),
                ["Help"] = (NavHelpButton, NavIconHelp)
            };

            _collapsibleLabels = new[]
            {
                NavLabelPanel,
                NavGroupCoreLabel,
                NavGroupToolsLabel,
                NavLabelHome,
                NavLabelComparator,
                NavLabelExplorer,
                NavLabelViewer,
                NavLabelHashLab,
                NavLabelNews,
                NavLabelMonitor,
                NavLabelSettings,
                NavLabelHelp
            };

            SidebarVersionText.Text = VersionInfo.Version;

            // Wire LogConsole & StatusBar
            LogConsole.Initialize(_logService, _notificationService, this);
            StatusBar.Initialize(_progressUIManager, _taskCancellationManager, this);
            _progressUIManager.Initialize(StatusBar.ViewModel, this);
            _notificationService.NotificationsMarkedAsRead += OnNotificationMarkedAsRead;

            // Wire Monitor & Version progress events
            _backupManager.BackupStarted += _progressUIManager.OnBackupStarted;
            _backupManager.BackupProgressChanged += _progressUIManager.OnBackupProgressChanged;
            _backupManager.BackupCompleted += _progressUIManager.OnBackupCompletedAsync;

            _versionService.VersionDownloadStarted += _progressUIManager.OnVersionDownloadStarted;
            _versionService.VersionDownloadProgressChanged += _progressUIManager.OnVersionDownloadProgressChanged;
            _versionService.VersionDownloadCompleted += _progressUIManager.OnVersionDownloadCompletedAsync;

            _wadComparatorService.ComparisonStarted += _progressUIManager.OnComparisonStarted;
            _wadComparatorService.ComparisonProgressChanged += _progressUIManager.OnComparisonProgressChanged;
            _wadComparatorService.ComparisonCompleted += OnWadComparisonCompletedAsync;

            _extractionService.ExtractionStarted += _progressUIManager.OnExtractionStarted;
            _extractionService.ExtractionProgressChanged += _progressUIManager.OnExtractionProgressChanged;
            _extractionService.ExtractionCompleted += _progressUIManager.OnExtractionCompletedAsync;

            _extractionService.SavingStarted += _progressUIManager.OnSavingStarted;
            _extractionService.SavingProgressChanged += _progressUIManager.OnSavingProgressChanged;
            _extractionService.SavingCompleted += _progressUIManager.OnSavingCompletedAsync;

            _updateCheckService.UpdatesFound += OnUpdatesFound;

            SetupTrayIcon();
            Win32Properties.AddWndProcHookCallback(this, WndProcHook);

            KeyDown += MainWindow_KeyDown;
            PropertyChanged += MainWindow_PropertyChanged;
            Opened += MainWindow_Opened;
            Closing += MainWindow_Closing;

            ApplySidebarState();
            NavigateTo("Home");
        }

        private void MainWindow_Opened(object sender, EventArgs e)
        {
            Opened -= MainWindow_Opened;

            // Defer background monitors & startup hash sync until after the first frame paints
            Dispatcher.UIThread.Post(() =>
            {
                _updateCheckService.Start();
                _ = System.Threading.Tasks.Task.Run(InitializeApplicationAsync);
            }, DispatcherPriority.Background);
        }

        private async System.Threading.Tasks.Task InitializeApplicationAsync()
        {
            try
            {
                await _updateCheckService.CheckForAllUpdatesAsync();
                await _hashResolverService.LoadAllHashesAsync();
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Startup initialization failed.");
            }
        }

        private void OnUpdatesFound(
            string message,
            string latestVersion,
            NotificationCategory category,
            string title,
            NewsItemModel newsItem,
            Func<Window, System.Threading.Tasks.Task> updateAction)
        {
            Dispatcher.UIThread.Post(() =>
            {
                string actionText = category == NotificationCategory.News
                    ? "OPEN NEWS"
                    : updateAction != null
                        ? "OPEN"
                        : (category == NotificationCategory.Updates && !string.IsNullOrEmpty(latestVersion))
                            ? "UPDATE NOW"
                            : null;
                Action onClick = null;

                if (category == NotificationCategory.News && newsItem != null)
                {
                    onClick = () =>
                    {
                        _serviceProvider.GetService<NewsService>()?.SetPendingArticle(newsItem);
                        NavigateTo("News");
                    };
                }
                else if (updateAction != null)
                {
                    onClick = () => _ = updateAction(this);
                }
                else if (category == NotificationCategory.Updates && !string.IsNullOrEmpty(latestVersion))
                {
                    onClick = () =>
                    {
                        var updateManager = _serviceProvider.GetService<UpdateManager>();
                        if (updateManager != null) _ = updateManager.CheckForUpdatesAsync(this, true);
                    };
                }

                string toastTitle = NotificationTitleResolver.ResolveToastTitle(message, category, title, newsItem);
                if (!IsVisible)
                {
                    try
                    {
                        _trayNotifier?.ShowToast(toastTitle, message);
                    }
                    catch (Exception ex)
                    {
                        _logService.LogWarning($"Windows toast notification skipped: {ex.Message}");
                    }
                }

                _notificationService.AddNotification(
                    !string.IsNullOrEmpty(title) ? title : toastTitle,
                    message,
                    NotificationType.Info,
                    onClick,
                    category,
                    actionText,
                    newsItem?.ActionUrl,
                    newsItem?.PublishedAt);
            });
        }

        private void SetupTrayIcon()
        {
            try
            {
                _trayNotifier = new WindowsTrayNotifier();
                _trayNotifier.ToastClicked += () => Dispatcher.UIThread.Post(ShowAppFromTray);

                var iconUri = new Uri("avares://AssetsManager/Resources/Img/logo.ico");
                using var iconStream = AssetLoader.Open(iconUri);
                var menu = new NativeMenu();

                var showItem = new NativeMenuItem("Show AssetsManager");
                showItem.Click += (_, _) => ShowAppFromTray();
                menu.Items.Add(showItem);

                menu.Items.Add(new NativeMenuItemSeparator());

                var exitItem = new NativeMenuItem("Exit");
                exitItem.Click += (_, _) => ShutdownApp();
                menu.Items.Add(exitItem);

                _trayIcon = new TrayIcon
                {
                    Icon = new WindowIcon(iconStream),
                    ToolTipText = "AssetsManager",
                    Menu = menu,
                    IsVisible = false
                };
                _trayIcon.Clicked += (_, _) => ShowAppFromTray();
            }
            catch (Exception ex)
            {
                _logService.LogWarning($"TrayIcon initialization skipped: {ex.Message}");
            }
        }

        private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == SingleInstance.WM_SHOW_APP)
            {
                Dispatcher.UIThread.Post(ShowAppFromTray);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void ShowAppFromTray()
        {
            _trayNotifier?.Dismiss();
            Show();
            WindowState = WindowState.Normal;
            Topmost = true;
            Topmost = false;
            Activate();
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            WindowsTrayNotifier.BringToForeground(hwnd);
            if (_trayIcon != null) _trayIcon.IsVisible = false;
        }

        private void OnNotificationMarkedAsRead(NotificationModel note)
        {
            if (note?.Category == NotificationCategory.News && !string.IsNullOrEmpty(note.NewsArticleUrl))
            {
                var newsService = _serviceProvider.GetService<NewsService>();
                if (newsService != null)
                {
                    _ = newsService.MarkAsSeenAsync(note.NewsArticleUrl, note.NewsPublishedAt ?? DateTime.UtcNow);
                }
            }
        }

        private void ShutdownApp()
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
            else
            {
                Close();
            }
        }

        private void MainWindow_PropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized && _appSettings.MinimizeToTrayOnClose)
            {
                if (_trayIcon != null) _trayIcon.IsVisible = true;
                Hide();
            }
        }

        private void MainWindow_Closing(object sender, WindowClosingEventArgs e)
        {
            try { _updateCheckService.Stop(); } catch { }
            _updateCheckService.UpdatesFound -= OnUpdatesFound;
            _notificationService.NotificationsMarkedAsRead -= OnNotificationMarkedAsRead;

            _backupManager.BackupStarted -= _progressUIManager.OnBackupStarted;
            _backupManager.BackupProgressChanged -= _progressUIManager.OnBackupProgressChanged;
            _backupManager.BackupCompleted -= _progressUIManager.OnBackupCompletedAsync;

            _versionService.VersionDownloadStarted -= _progressUIManager.OnVersionDownloadStarted;
            _versionService.VersionDownloadProgressChanged -= _progressUIManager.OnVersionDownloadProgressChanged;
            _versionService.VersionDownloadCompleted -= _progressUIManager.OnVersionDownloadCompletedAsync;

            _wadComparatorService.ComparisonStarted -= _progressUIManager.OnComparisonStarted;
            _wadComparatorService.ComparisonProgressChanged -= _progressUIManager.OnComparisonProgressChanged;
            _wadComparatorService.ComparisonCompleted -= OnWadComparisonCompletedAsync;

            _extractionService.ExtractionStarted -= _progressUIManager.OnExtractionStarted;
            _extractionService.ExtractionProgressChanged -= _progressUIManager.OnExtractionProgressChanged;
            _extractionService.ExtractionCompleted -= _progressUIManager.OnExtractionCompletedAsync;

            _extractionService.SavingStarted -= _progressUIManager.OnSavingStarted;
            _extractionService.SavingProgressChanged -= _progressUIManager.OnSavingProgressChanged;
            _extractionService.SavingCompleted -= _progressUIManager.OnSavingCompletedAsync;

            if (_hashGuessingWindow != null)
            {
                _hashGuessingWindow.CleanupResources();
                _hashGuessingWindow = null;
            }
            if (_explorerWindow != null)
            {
                _explorerWindow.CleanupResources();
                _explorerWindow = null;
            }
            if (_viewerWindow != null)
            {
                _viewerWindow.CleanupResources();
                _viewerWindow = null;
            }

            Win32Properties.RemoveWndProcHookCallback(this, WndProcHook);
            PropertyChanged -= MainWindow_PropertyChanged;
            _progressUIManager.Cleanup();

            _trayNotifier?.Dispose();
            _trayNotifier = null;
            if (_trayIcon != null)
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            try { Serilog.Log.CloseAndFlush(); } catch { }
        }

        private void MainWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _taskCancellationManager.IsOperationRunning)
            {
                _taskCancellationManager.CancelCurrentOperation();
                e.Handled = true;
            }
        }

        private void ToggleSidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

        private void ToggleSidebar()
        {
            _sidebarCollapsed = !_sidebarCollapsed;
            ApplySidebarState();
        }

        private void ApplySidebarState()
        {
            WorkbenchGrid.ColumnDefinitions[0].Width = _sidebarCollapsed
                ? new GridLength(54)
                : new GridLength(214);

            foreach (var lbl in _collapsibleLabels)
            {
                lbl.IsVisible = !_sidebarCollapsed;
            }

            SidebarVersionText.Opacity = _sidebarCollapsed ? 0.0 : 0.6;
        }

        public void ToggleLogConsole()
        {
            var logRow = WorkspaceSplitGrid.RowDefinitions[2];
            double currentHeight = logRow.ActualHeight > 0 ? logRow.ActualHeight : GetLogRowHeight(logRow);
            var next = ComputeLogToggleState(_isLogMinimized, currentHeight, _lastLogHeight);

            logRow.Height = new GridLength(next.RowHeight);
            _lastLogHeight = next.LastExpandedHeight;
            _isLogMinimized = next.IsMinimized;
            LogConsole.SetExpanded(!_isLogMinimized);
        }

        private void LogConsoleSplitter_DragDelta(object sender, VectorEventArgs e)
        {
            var logRow = WorkspaceSplitGrid.RowDefinitions[2];
            var next = ComputeLogDragDeltaState(_isLogMinimized, GetLogRowHeight(logRow));
            if (next.ExpandedStateChanged)
            {
                _isLogMinimized = next.IsMinimized;
                LogConsole.SetExpanded(!_isLogMinimized);
            }
        }

        private void LogConsoleSplitter_DragCompleted(object sender, VectorEventArgs e)
        {
            var logRow = WorkspaceSplitGrid.RowDefinitions[2];
            var next = ComputeLogDragCompletedState(_isLogMinimized, GetLogRowHeight(logRow), _lastLogHeight);

            _lastLogHeight = next.LastExpandedHeight;
            if (next.SnapRowHeight.HasValue)
            {
                logRow.Height = new GridLength(next.SnapRowHeight.Value);
            }

            if (next.ExpandedStateChanged)
            {
                _isLogMinimized = next.IsMinimized;
                LogConsole.SetExpanded(!_isLogMinimized);
            }
        }

        private static double GetLogRowHeight(RowDefinition logRow)
        {
            return logRow.Height.IsAbsolute
                ? Math.Max(logRow.MinHeight, logRow.Height.Value)
                : logRow.ActualHeight;
        }

        internal static (bool IsMinimized, double RowHeight, double LastExpandedHeight) ComputeLogToggleState(
            bool isMinimized,
            double currentHeight,
            double lastExpandedHeight)
        {
            if (isMinimized || currentHeight <= ExpandedLogThreshold)
            {
                double restoredHeight = lastExpandedHeight > ExpandedLogThreshold ? lastExpandedHeight : DefaultLogHeight;
                return (false, restoredHeight, restoredHeight);
            }

            double savedHeight = currentHeight > ExpandedLogThreshold ? currentHeight : DefaultLogHeight;
            return (true, CollapsedLogHeight, savedHeight);
        }

        internal static (bool IsMinimized, bool ExpandedStateChanged) ComputeLogDragDeltaState(
            bool isMinimized,
            double currentHeight)
        {
            bool shouldBeMinimized = currentHeight <= ExpandedLogThreshold;
            return (shouldBeMinimized, shouldBeMinimized != isMinimized);
        }

        internal static (bool IsMinimized, double? SnapRowHeight, double LastExpandedHeight, bool ExpandedStateChanged) ComputeLogDragCompletedState(
            bool isMinimized,
            double currentHeight,
            double lastExpandedHeight)
        {
            if (currentHeight <= ExpandedLogThreshold)
            {
                double preservedHeight = lastExpandedHeight > ExpandedLogThreshold ? lastExpandedHeight : DefaultLogHeight;
                return (true, CollapsedLogHeight, preservedHeight, !isMinimized);
            }

            return (false, null, currentHeight, isMinimized);
        }

        public void ClearStatusBar()
        {
            _progressUIManager.ClearStatusText();
            StatusBar.ClearStatusBar();
        }

        public async void OpenNotificationHub()
        {
            var hubWindow = _serviceProvider.GetRequiredService<NotificationHubWindow>();
            await hubWindow.ShowDialog(this);
        }

        private void NavButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string target)
            {
                NavigateTo(target);
            }
        }

        public async void NavigateTo(string key)
        {
            // Settings & Help open as dedicated modal windows so active Explorer / 3D Studio sessions stay intact
            if (string.Equals(key, "Settings", StringComparison.OrdinalIgnoreCase))
            {
                var settingsWindow = _serviceProvider.GetRequiredService<SettingsWindow>();
                async void OnSettingsSaved(object s, EventArgs args)
                {
                    _updateCheckService.Stop();
                    _updateCheckService.Start();
                    if (_explorerWindow != null)
                    {
                        await _explorerWindow.RefreshIfSettingsChangedAsync();
                    }
                }
                settingsWindow.SettingsChanged += OnSettingsSaved;
                try
                {
                    await settingsWindow.ShowDialog(this);
                }
                finally
                {
                    settingsWindow.SettingsChanged -= OnSettingsSaved;
                }
                return;
            }

            if (string.Equals(key, "Help", StringComparison.OrdinalIgnoreCase))
            {
                var helpWindow = _serviceProvider.GetRequiredService<HelpWindow>();
                await helpWindow.ShowDialog(this);
                return;
            }

            string explorerMode = null;
            string navKey = key;
            if (key != null && key.StartsWith("Explorer_", StringComparison.OrdinalIgnoreCase))
            {
                explorerMode = key.Substring("Explorer_".Length);
                navKey = "Explorer";
            }

            _activeModuleKey = navKey;

            ActiveWorkspaceTitle.Text = navKey switch
            {
                "Home" => "Home",
                "Comparator" => "WAD Comparator",
                "Explorer" => "Asset Explorer",
                "Viewer" => "3D Studio",
                "HashLab" => "Hash Guessing Lab",
                "News" => "News Center",
                "Monitor" => "Monitor Suite",
                _ => "Home"
            };

            foreach (var kvp in _navItems)
            {
                bool isActive = string.Equals(kvp.Key, navKey, StringComparison.OrdinalIgnoreCase);
                if (isActive)
                {
                    if (!kvp.Value.Button.Classes.Contains("active"))
                        kvp.Value.Button.Classes.Add("active");
                    kvp.Value.Icon.Stroke = ActiveIconBrush;
                }
                else
                {
                    kvp.Value.Button.Classes.Remove("active");
                    kvp.Value.Icon.Stroke = InactiveIconBrush;
                }
            }

            // Edge-to-edge IDE canvas for Explorer & 3D Studio; padded surface for dashboard modules
            bool isEdgeToEdge = string.Equals(navKey, "Explorer", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(navKey, "Viewer", StringComparison.OrdinalIgnoreCase);
            ContentHostBorder.Padding = isEdgeToEdge ? new Thickness(0) : new Thickness(14, 12);

            // Cleanup previous Explorer/Viewer instance when navigating away
            if (!string.Equals(navKey, "Explorer", StringComparison.OrdinalIgnoreCase) && _explorerWindow != null)
            {
                _explorerWindow.OpenInStudioRequested -= OnExplorerOpenInStudioRequested;
                _explorerWindow.CleanupResources();
                _explorerWindow = null;
            }
            if (!string.Equals(navKey, "Viewer", StringComparison.OrdinalIgnoreCase) && _viewerWindow != null)
            {
                _viewerWindow.CleanupResources();
                _viewerWindow = null;
            }

            // Load migrated views (Phases 2-7)
            if (string.Equals(navKey, "Viewer", StringComparison.OrdinalIgnoreCase))
            {
                _viewerWindow ??= _serviceProvider.GetRequiredService<ViewerWindow>();
                ContentArea.Content = _viewerWindow;
                return;
            }

            if (string.Equals(navKey, "Explorer", StringComparison.OrdinalIgnoreCase))
            {
                if (_explorerWindow == null)
                {
                    _explorerWindow = _serviceProvider.GetRequiredService<ExplorerWindow>();
                    _explorerWindow.OpenInStudioRequested += OnExplorerOpenInStudioRequested;
                }

                ContentArea.Content = _explorerWindow;

                string targetMode = explorerMode ?? "PBE";
                await _explorerWindow.InitializeWithMode(targetMode);
                return;
            }

            ContentArea.Content = navKey switch
            {
                "Home" => CreateHomeView(),
                "Comparator" => _serviceProvider.GetRequiredService<ComparatorWindow>(),
                "News" => _serviceProvider.GetRequiredService<NewsWindow>(),
                "HashLab" => _hashGuessingWindow ??= _serviceProvider.GetRequiredService<HashGuessingWindow>(),
                "Monitor" => _serviceProvider.GetRequiredService<MonitorWindow>(),
                _ => CreateModulePlaceholder(ActiveWorkspaceTitle.Text, navKey)
            };
        }

        private async void OnExplorerOpenInStudioRequested(string path, bool isMapWad)
        {
            try
            {
                NavigateTo("Viewer");
                if (_viewerWindow == null) return;
                if (isMapWad)
                    await _viewerWindow.OpenMapWadAsync(path);
                else
                    await _viewerWindow.OpenProjectAsync(path);
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Failed to open '{path}' in 3D Studio.");
            }
        }

        private async System.Threading.Tasks.Task OnWadComparisonCompletedAsync(List<ChunkDiff> diffs, string oldPath, string newPath, string version)
        {
            await _progressUIManager.FinishComparisonAsync();
            if (diffs == null || diffs.Count == 0) return;

            var serializable = diffs.Select(d => new SerializableChunkDiff
            {
                Type = d.Type,
                OldPath = d.OldPath,
                NewPath = d.NewPath,
                OldPathHash = d.OldChunk.PathHash,
                NewPathHash = d.NewChunk.PathHash,
                SourceWadFile = d.SourceWadFile,
                OldUncompressedSize = d.Type != ChunkDiffType.New ? (ulong?)d.OldChunk.UncompressedSize : null,
                NewUncompressedSize = d.Type != ChunkDiffType.Removed ? (ulong?)d.NewChunk.UncompressedSize : null,
                OldCompressionType = d.Type != ChunkDiffType.New ? (LeagueToolkit.Core.Wad.WadChunkCompression?)d.OldChunk.Compression : null,
                NewCompressionType = d.Type != ChunkDiffType.Removed ? (LeagueToolkit.Core.Wad.WadChunkCompression?)d.NewChunk.Compression : null
            }).ToList();

            if (_appSettings.SaveWadComparisonHistory)
            {
                var historyService = _serviceProvider.GetService<ComparisonHistoryService>();
                if (historyService != null)
                {
                    var uniqueWads = serializable.Select(d => d.SourceWadFile).Distinct().ToList();
                    string displayName = uniqueWads.Count == 1
                        ? PathUtils.FormatWadDisplayName(uniqueWads[0])
                        : (System.IO.Path.GetFileName((newPath ?? string.Empty).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)) is { Length: > 0 } f ? f : "Root");

                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        try
                        {
                            await historyService.EnsureArchivedAsync(serializable, oldPath, newPath, version, displayName);
                        }
                        catch (Exception ex)
                        {
                            _logService.LogError(ex, "Failed to auto-save comparison history.");
                        }
                    });
                }
            }

            if (_appSettings.ReportGeneration.Enabled)
            {
                var reportService = _serviceProvider.GetService<ReportGenerationService>();
                if (reportService != null)
                {
                    await reportService.GenerateReportAsync(serializable, oldPath, newPath);
                    return;
                }
            }

            if (_appSettings.EnableExtraction)
            {
                var ct = _taskCancellationManager.PrepareNewOperation();
                await _extractionService.ExtractNewFilesFromComparisonAsync(serializable, newPath, ct);
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var resultWindow = _serviceProvider.GetRequiredService<WadComparisonResultWindow>();
                resultWindow.Initialize(serializable, oldPath, newPath, sourceJsonPath: null, version: version);
                resultWindow.Show(this);
            });
        }

        private HomeWindow CreateHomeView()
        {
            var home = _serviceProvider.GetRequiredService<HomeWindow>();
            home.ParentWindow = this;
            return home;
        }

        private static Control CreateModulePlaceholder(string title, string key)
        {
            string phaseHint = key switch
            {
                "Home" or "Settings" or "Help" => "Phase 2 — System, Settings, Help & Home",
                "News" or "HashLab" => "Phase 3 — News Center & Hash Guessing Lab",
                "Monitor" => "Phase 4 — Monitor Suite (Dashboard, Watcher, Backups, Versions, API, Tracker)",
                "Comparator" => "Phase 5 — WAD Comparator & Diff Viewers",
                "Explorer" => "Phase 6 — Asset Explorer, Previews & WebView2",
                "Viewer" => "Phase 7 — 3D Studio OpenGL Viewport & SKN Diff",
                _ => "Migration Pipeline"
            };

            return new Border
            {
                Classes = { "hero" },
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                MaxWidth = 560,
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "AVALONIA UI 11.2.5 — LUXURY OBSIDIAN SHELL",
                            FontSize = 10.5,
                            FontWeight = FontWeight.Bold,
                            Foreground = new SolidColorBrush(Color.Parse("#38BDF8"))
                        },
                        new TextBlock
                        {
                            Text = title,
                            FontSize = 22,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = new SolidColorBrush(Color.Parse("#F1F5F9"))
                        },
                        new TextBlock
                        {
                            Text = $"Scheduled in {phaseHint}. All original WPF logic is preserved on disk and will be migrated with 100% feature parity.",
                            FontSize = 12.5,
                            Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
                            TextWrapping = TextWrapping.Wrap
                        }
                    }
                }
            };
        }
    }
}
