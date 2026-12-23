using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Services.Viewer.Vfx.Loading;
using AssetsManager.Utils;
using AssetsManager.Views.Controls.Viewer;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views
{
    public partial class ViewerWindow : UserControl
    {
        private readonly StudioHomeModel _model = new();
        private readonly LogService _logService;
        private readonly AppSettings _appSettings;
        private readonly SknLoadingService _sknLoadingService;
        private readonly MapViewerSceneService _mapSceneService;
        private readonly ChromaLoadingService _chromaLoadingService;
        private readonly VfxLoadingService _vfxLoadingService;
        private readonly CustomMessageBoxService _messageBox;

        private StudioControl _studio;
        private ChromaSelectionControl _homeChromas;
        private bool _isCleanedUp;

        public ViewerWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ViewerWindow(
            LogService logService,
            AppSettings appSettings,
            SknLoadingService sknLoadingService,
            MapViewerSceneService mapSceneService,
            ChromaLoadingService chromaLoadingService,
            VfxLoadingService vfxLoadingService,
            CustomMessageBoxService customMessageBoxService)
        {
            InitializeComponent();
            _logService = logService;
            _appSettings = appSettings;
            _sknLoadingService = sknLoadingService;
            _mapSceneService = mapSceneService;
            _chromaLoadingService = chromaLoadingService;
            _vfxLoadingService = vfxLoadingService;
            _messageBox = customMessageBoxService;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_isCleanedUp) return;
            _appSettings.ConfigurationSaved -= OnConfigurationSaved;
            _appSettings.ConfigurationSaved += OnConfigurationSaved;
            RefreshRecentProjects();
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(() => { if (!_isCleanedUp) RefreshRecentProjects(); });

        private void RefreshRecentProjects()
        {
            _model.SetRecentProjects(_appSettings.StudioRecentProjects);
            RecentProjectsList.ItemsSource = _model.RecentProjects.ToList();
            bool hasRecent = _model.RecentProjects.Count > 0;
            RecentCountBadge.IsVisible = hasRecent;
            TxtRecentCount.Text = $"{_model.RecentProjects.Count} recent";
            EmptyRecentPanel.IsVisible = !hasRecent;
        }

        private void UpdateActiveSurface()
        {
            StudioHost.IsVisible = _model.IsStudioVisible;
            ChromaHost.IsVisible = _model.IsChromaLibraryVisible;
            HomeScrollViewer.IsVisible = !_model.IsStudioVisible && !_model.IsChromaLibraryVisible;
        }

        private bool EnsureStudioEntered()
        {
            if (_isCleanedUp) return false;
            try
            {
                if (_studio == null)
                {
                    _studio = new StudioControl
                    {
                        LogService = _logService,
                        AppSettings = _appSettings,
                        SknLoadingService = _sknLoadingService,
                        MapViewerSceneService = _mapSceneService,
                        ChromaLoadingService = _chromaLoadingService,
                        VfxLoadingService = _vfxLoadingService,
                        CustomMessageBoxService = _messageBox
                    };
                    _studio.ExitRequested += OnStudioExitRequested;
                    StudioHost.Content = _studio;
                }
                _model.IsStudioVisible = true;
                _model.IsChromaLibraryVisible = false;
                UpdateActiveSurface();
                _studio.Activate();
                return true;
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to open 3D Studio.");
                _model.IsStudioVisible = false;
                UpdateActiveSurface();
                return false;
            }
        }

        private void OnStudioExitRequested(object sender, EventArgs e)
        {
            _studio?.Deactivate();
            _model.IsStudioVisible = false;
            UpdateActiveSurface();
            RefreshRecentProjects();
        }

        private void OpenStudio_Click(object sender, RoutedEventArgs e) => EnsureStudioEntered();

        private async void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;
            var startLocation = await top.StorageProvider.TryGetStartLocationAsync(_appSettings?.DefaultExtractedSelectDirectory);
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Open 3D Studio Project Folder",
                SuggestedStartLocation = startLocation
            });
            if (folders.Count > 0)
            {
                string localPath = folders[0].Path.LocalPath;
                if (localPath.Length > 3)
                    localPath = localPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                await OpenProjectAsync(localPath);
            }
        }

        private async void OpenRecent_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: StudioRecentProject project })
                await OpenProjectAsync(project.Path);
        }

        public async Task OpenProjectAsync(string path)
        {
            if (_isCleanedUp) return;
            if (!Directory.Exists(path))
            {
                _messageBox?.ShowWarning("Project Unavailable", "This project folder is no longer available.", TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance);
                return;
            }
            if (!EnsureStudioEntered()) return;
            await _studio.LoadExtractedContainerAsync(path);
        }

        public async Task OpenMapWadAsync(string wadPath)
        {
            if (_isCleanedUp) return;
            if (string.IsNullOrWhiteSpace(wadPath) || !File.Exists(wadPath))
            {
                _messageBox?.ShowWarning("MAP WAD Unavailable", "This MAP WAD file is no longer available.", TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance);
                return;
            }
            if (!EnsureStudioEntered()) return;
            await _studio.LoadMapWadAsync(wadPath);
        }

        private void RemoveRecent_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: StudioRecentProject project }) return;
            _appSettings.StudioRecentProjects = _appSettings.StudioRecentProjects
                .Where(p => !string.Equals(p, project.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            try { _appSettings.Save(); }
            catch (Exception ex) { _logService.LogError(ex, "Failed to save recent Studio projects."); }
            RefreshRecentProjects();
        }

        private async void OpenChromas_Click(object sender, RoutedEventArgs e) => await ChooseHomeChromaFolderAsync();

        private async Task ChooseHomeChromaFolderAsync()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;
            var startLocation = await top.StorageProvider.TryGetStartLocationAsync(_homeChromas?.ViewModel.CurrentSourcePath ?? _appSettings?.DefaultExtractedSelectDirectory);
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select the skins folder for Chroma Library",
                SuggestedStartLocation = startLocation
            });
            if (folders.Count > 0) await ShowChromaLibraryAsync(folders[0].Path.LocalPath);
        }

        private async Task ShowChromaLibraryAsync(string skinsPath)
        {
            if (_isCleanedUp || !Directory.Exists(skinsPath)) return;
            if (_homeChromas == null)
            {
                _homeChromas = new ChromaSelectionControl
                {
                    ChromaLoadingService = _chromaLoadingService,
                    CustomMessageBoxService = _messageBox
                };
                _homeChromas.CloseRequested += OnHomeChromasCloseRequested;
                _homeChromas.SourceChangeRequested += OnHomeChromasSourceChangeRequested;
                _homeChromas.SelectionRequested += OnHomeChromasSelectionRequested;
                ChromaHost.Content = _homeChromas;
            }
            _model.IsChromaLibraryVisible = true;
            UpdateActiveSurface();
            await _homeChromas.InitializeAsync(skinsPath);
        }

        private void OnHomeChromasCloseRequested(object sender, EventArgs e)
        {
            _model.IsChromaLibraryVisible = false;
            UpdateActiveSurface();
            _homeChromas?.Reset();
        }

        private async void OnHomeChromasSourceChangeRequested(object sender, EventArgs e) => await ChooseHomeChromaFolderAsync();

        private async void OnHomeChromasSelectionRequested(IReadOnlyList<ChromaSkinModel> selected, bool addToScene)
        {
            if (selected == null || selected.Count == 0 || _isCleanedUp) return;
            if (!EnsureStudioEntered()) return;
            await _studio.LoadChromasAsync(selected, addToScene);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => CleanupResources();

        public void CleanupResources()
        {
            if (_isCleanedUp) return;
            _isCleanedUp = true;
            Loaded -= OnLoaded;
            Unloaded -= OnUnloaded;
            _appSettings.ConfigurationSaved -= OnConfigurationSaved;

            if (_homeChromas != null)
            {
                _homeChromas.CloseRequested -= OnHomeChromasCloseRequested;
                _homeChromas.SourceChangeRequested -= OnHomeChromasSourceChangeRequested;
                _homeChromas.SelectionRequested -= OnHomeChromasSelectionRequested;
                _homeChromas.Reset();
                ChromaHost.Content = null;
                _homeChromas = null;
            }
            if (_studio != null)
            {
                _studio.ExitRequested -= OnStudioExitRequested;
                try { _studio.Cleanup(); } catch (Exception ex) { _logService.LogError(ex, "Failed to release 3D Studio."); }
                StudioHost.Content = null;
                _studio = null;
            }
            try { _vfxLoadingService?.Dispose(); } catch { }
        }
    }
}
