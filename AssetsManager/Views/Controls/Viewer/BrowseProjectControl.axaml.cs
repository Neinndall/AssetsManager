using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class BrowseProjectControl : UserControl
    {
        private readonly ObservableRangeCollection<ProjectBrowserFile> _files = new();
        private readonly SemaphoreSlim _previewGate = new(1);
        private CancellationTokenSource _browseCancellation;
        private CancellationTokenSource _previewCancellation;
        private SharedCancellation _treeCancellation;
        private SharedCancellation _thumbnailsCancellation;
        private Bitmap _previewBitmap;
        private readonly ObservableRangeCollection<ProjectBrowserFolder> _rootFolders = new();
        private string _root;
        private string _folder;
        internal LogService LogService { get; set; }
        public event EventHandler CloseRequested;
        public event Action<string> RemoveFolderRequested;
        public event Action<string> OpenInStudioRequested;

        public static readonly StyledProperty<bool> IsStandaloneProperty =
            AvaloniaProperty.Register<BrowseProjectControl, bool>(nameof(IsStandalone), false);

        public bool IsStandalone
        {
            get => GetValue(IsStandaloneProperty);
            set => SetValue(IsStandaloneProperty, value);
        }

        public static readonly StyledProperty<bool> IsThumbnailEnabledProperty =
            AvaloniaProperty.Register<BrowseProjectControl, bool>(nameof(IsThumbnailEnabled), true);

        public bool IsThumbnailEnabled
        {
            get => GetValue(IsThumbnailEnabledProperty);
            set => SetValue(IsThumbnailEnabledProperty, value);
        }

        static BrowseProjectControl()
        {
            IsThumbnailEnabledProperty.Changed.AddClassHandler<BrowseProjectControl>((s, _) => s.OnThumbnailModeChanged());
        }

        public BrowseProjectControl()
        {
            InitializeComponent();
            FilesList.ItemsSource = _files;
            FoldersTree.ContainerPrepared += FoldersTree_ContainerPrepared;
            FoldersTree.AddHandler(InputElement.PointerPressedEvent, FoldersTree_PointerPressed, RoutingStrategies.Tunnel);
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            PropertyChanged += OnControlPropertyChanged;
        }

        private void FoldersTree_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual v)
            {
                if (v is Button or ToggleButton || v.FindAncestorOfType<Button>() != null || v.FindAncestorOfType<ToggleButton>() != null)
                    return;

                var tvi = v as TreeViewItem ?? v.FindAncestorOfType<TreeViewItem>();
                if (tvi?.DataContext is ProjectBrowserFolder)
                {
                    FoldersTree.SelectedItem = tvi.DataContext;
                    tvi.IsExpanded = !tvi.IsExpanded;
                    e.Handled = true;
                }
            }
        }

        private void FoldersTree_ContainerPrepared(object sender, ContainerPreparedEventArgs e)
        {
            if (e.Container is TreeViewItem item)
            {
                item.PropertyChanged -= FolderItem_PropertyChanged;
                item.PropertyChanged += FolderItem_PropertyChanged;
                item.ContainerPrepared -= FoldersTree_ContainerPrepared;
                item.ContainerPrepared += FoldersTree_ContainerPrepared;
            }
        }

        private async void FolderItem_PropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TreeViewItem.IsExpandedProperty && e.NewValue is true &&
                IsLoaded && IsVisible && _root != null &&
                sender is TreeViewItem { DataContext: ProjectBrowserFolder { FullPath: not null } folder })
            {
                SharedCancellation scopeSource = EnsureTreeCancellation();
                using IDisposable lease = scopeSource.Acquire(out CancellationToken token);
                try { await LoadFolderAsync(folder, token); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { LogService?.LogError(ex, "Failed to expand project folder."); }
            }
        }

        internal void SetProject(string path) => SetProjects(string.IsNullOrWhiteSpace(path) ? Array.Empty<string>() : new[] { path });

        internal void SetProjects(IReadOnlyList<string> paths)
        {
            string[] roots = paths.Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (_rootFolders.Select(folder => folder.FullPath).SequenceEqual(roots, StringComparer.OrdinalIgnoreCase)) return;
            CancelWork();
            var folders = roots.Select(path => _rootFolders.FirstOrDefault(folder =>
                string.Equals(folder.FullPath, path, StringComparison.OrdinalIgnoreCase)) ??
                ProjectBrowserFolder.Create(path)).ToArray();
            _rootFolders.ReplaceRange(folders);
            FoldersTree.ItemsSource = _rootFolders;
            _root = _folder == null ? roots.FirstOrDefault() : ProjectBrowserService.FindRoot(roots, _folder);
            if (_root == null) _root = roots.FirstOrDefault();
            if (_folder == null || _root == null || !ProjectBrowserService.IsWithinRoot(_root, _folder)) _folder = _root;
            ProjectBrowserFolder selectedRoot = folders.FirstOrDefault(folder => string.Equals(folder.FullPath, _root, StringComparison.OrdinalIgnoreCase));
            if (selectedRoot != null) selectedRoot.IsExpanded = true;
            if (_root == null) { Clear(); return; }
            if (IsLoaded && IsVisible) _ = BrowseAsync();
        }

        private void RemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Control { DataContext: ProjectBrowserFolder { IsRoot: true } folder }) return;
            if (IsStandalone) SetProjects(_rootFolders.Where(root => root != folder).Select(root => root.FullPath).ToArray());
            else RemoveFolderRequested?.Invoke(folder.FullPath);
        }

        private void OnLoaded(object sender, RoutedEventArgs e) => _ = BrowseAsync();
        private void OnUnloaded(object sender, RoutedEventArgs e) => CancelWork();
        private void OnControlPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible) _ = BrowseAsync();
            else CancelWork();
        }

        private void CancelWork()
        {
            _browseCancellation?.Cancel();
            _previewCancellation?.Cancel();
            CancelSharedCancellation(ref _treeCancellation);
            CancelThumbnails();
            SetPreviewImage(null);
        }

        internal void Clear()
        {
            CancelWork();
            _root = _folder = null;
            UpButton.IsEnabled = false;
            _rootFolders.Clear();
            FoldersTree.ItemsSource = null;
            _files.Clear();
            BreadcrumbBar.Children.Clear();
            SelectionLabel.Text = string.Empty;
            SummaryText.Text = string.Empty;
            PreviewPanel.IsVisible = PreviewSplitter.IsVisible = false;
            EmptyMessage.Text = "Open a project to browse its files.";
            EmptyMessage.IsVisible = true;
            PreviewMessage.Text = "Select a texture to preview it.";
            PreviewMessage.IsVisible = true;
        }

        private void SetBreadcrumbs(IReadOnlyList<string> chain)
        {
            BreadcrumbBar.Children.Clear();
            for (int i = 0; i < chain.Count; i++)
            {
                string path = chain[i];
                if (i > 0)
                {
                    BreadcrumbBar.Children.Add(new TextBlock
                    {
                        Text = "/",
                        FontSize = 10.5,
                        Foreground = Avalonia.Media.Brushes.Gray,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        Margin = new Thickness(2, 0)
                    });
                }
                string label = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                var btn = new Button
                {
                    Content = string.IsNullOrEmpty(label) ? path : label,
                    FontSize = 10.5,
                    Padding = new Thickness(4, 2),
                    Tag = path
                };
                btn.Classes.Add("studio-icon");
                btn.Click += (_, _) => Navigate(path);
                BreadcrumbBar.Children.Add(btn);
            }
            BreadcrumbScroll.Offset = new Vector(double.MaxValue, 0);
        }

        private async Task BrowseAsync()
        {
            _browseCancellation?.Cancel();
            if (string.IsNullOrEmpty(_root) || !IsLoaded || !IsVisible) return;
            var cancellation = new CancellationTokenSource();
            _browseCancellation = cancellation;
            string root = _root, folder = _folder, query = SearchBox.Text ?? string.Empty;
            UpButton.IsEnabled = !string.Equals(root, folder, StringComparison.OrdinalIgnoreCase);
            string[] roots = _rootFolders.Select(item => item.FullPath).ToArray();
            try
            {
                CancelPreview();
                CancelThumbnails();
                if (IsThumbnailEnabled) _thumbnailsCancellation = new SharedCancellation();
                _files.Clear();
                EmptyMessage.Text = "Reading project files...";
                EmptyMessage.IsVisible = true;
                var chain = new List<string> { root };
                string relative = Path.GetRelativePath(root, folder);
                if (relative != ".")
                    foreach (string part in relative.Split(Path.DirectorySeparatorChar))
                        chain.Add(Path.Combine(chain[^1], part));
                SetBreadcrumbs(chain);
                ProjectBrowserResult result = await Task.Run(() =>
                    string.IsNullOrWhiteSpace(query) ? ProjectBrowserService.Read(root, folder, query, cancellation.Token)
                        : ProjectBrowserService.Search(roots, query, cancellation.Token), cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                _files.ReplaceRange(result.Files);
                EmptyMessage.Text = result.Files.Count == 0 ? "No matching files." : string.Empty;
                EmptyMessage.IsVisible = result.Files.Count == 0;
                SummaryText.Text = result.IsTruncated ? "First 1,000 matches · refine your search" : $"{result.Files.Count} items";
                await SynchronizeTreeAsync(folder, cancellation.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (cancellation.IsCancellationRequested) return;
                LogService?.LogError(ex, "Failed to browse Studio project files.");
                EmptyMessage.Text = "Unable to read this folder.";
                EmptyMessage.IsVisible = true;
            }
            finally
            {
                if (ReferenceEquals(_browseCancellation, cancellation)) _browseCancellation = null;
                cancellation.Dispose();
            }
        }

        private void SetPreviewImage(Bitmap next)
        {
            if (ReferenceEquals(_previewBitmap, next))
            {
                PreviewImage.Source = next;
                return;
            }
            Bitmap previous = _previewBitmap;
            _previewBitmap = next;
            PreviewImage.Source = next;
            previous?.Dispose();
        }

        private void CancelPreview()
        {
            _previewCancellation?.Cancel();
            SetPreviewImage(null);
            PreviewPanel.IsVisible = PreviewSplitter.IsVisible = false;
            PreviewMessage.Text = "Select a texture to preview it.";
            PreviewMessage.IsVisible = true;
        }

        private async void Files_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            CancelPreview();
            if (FilesList.SelectedItem is not ProjectBrowserFile item) return;
            SelectionLabel.Text = item.Name;
            if (item.IsDirectory || !SupportedFileTypes.IsImage(item.FullPath)) return;
            PreviewPanel.IsVisible = PreviewSplitter.IsVisible = true;
            var cancellation = new CancellationTokenSource();
            _previewCancellation = cancellation;
            bool entered = false;
            Bitmap image = null;
            try
            {
                PreviewMessage.Text = "Loading texture...";
                await _previewGate.WaitAsync(cancellation.Token);
                entered = true;
                image = await Task.Run(() =>
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    return TextureUtils.LoadTextureFromFile(item.FullPath);
                }, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                SetPreviewImage(image);
                image = null;
                PreviewMessage.IsVisible = false;
            }
            catch (OperationCanceledException)
            {
                image?.Dispose();
            }
            catch (Exception ex)
            {
                image?.Dispose();
                if (cancellation.IsCancellationRequested) return;
                LogService?.LogError(ex, $"Failed to preview Studio texture: {item.FullPath}");
                PreviewMessage.Text = "Texture preview unavailable.";
            }
            finally
            {
                if (entered) _previewGate.Release();
                if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
                cancellation.Dispose();
            }
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e) => _ = BrowseAsync();

        private void Navigate(string path, string rootPath = null)
        {
            if (string.IsNullOrEmpty(path)) return;
            string root = rootPath ?? (string.IsNullOrEmpty(SearchBox.Text) && _root != null && ProjectBrowserService.IsWithinRoot(_root, path)
                ? _root : ProjectBrowserService.FindRoot(_rootFolders.Select(folder => folder.FullPath), path));
            if (root == null) return;
            if (!ProjectBrowserService.IsWithinRoot(root, path)) return;
            _root = root;
            if (string.Equals(_folder, path, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(SearchBox.Text)) return;
            _folder = path;
            if (string.IsNullOrEmpty(SearchBox.Text)) _ = BrowseAsync();
            else SearchBox.Text = string.Empty;
        }

        private void Up_Click(object sender, RoutedEventArgs e)
        {
            if (_folder != null && _root != null && !string.Equals(_folder, _root, StringComparison.OrdinalIgnoreCase))
                Navigate(Directory.GetParent(_folder)?.FullName ?? _folder, _root);
        }

        private void FilesList_DoubleTapped(object sender, TappedEventArgs e)
        {
            if (FilesList.SelectedItem is ProjectBrowserFile { IsDirectory: true } item)
            {
                Navigate(item.FullPath);
                e.Handled = true;
            }
        }

        private void Reveal_Click(object sender, RoutedEventArgs e)
        {
            string path = (FilesList.SelectedItem as ProjectBrowserFile)?.FullPath ?? _folder;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                start.ArgumentList.Add("/select," + path);
                Process.Start(start);
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to reveal Studio project file."); }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

        private SharedCancellation EnsureTreeCancellation()
            => _treeCancellation ??= new SharedCancellation();

        private static void CancelSharedCancellation(ref SharedCancellation slot)
        {
            SharedCancellation current = slot;
            slot = null;
            current?.Cancel();
        }

        private async Task LoadFolderAsync(ProjectBrowserFolder folder, CancellationToken token)
        {
            if (folder.IsLoaded) return;
            if (folder.LoadingTask != null && folder.LoadingToken.IsCancellationRequested)
                await folder.LoadingTask;
            token.ThrowIfCancellationRequested();
            if (folder.IsLoaded) return;
            if (folder.LoadingTask == null)
            {
                folder.LoadingToken = token;
                folder.LoadingTask = ReadFolderAsync(folder, token);
            }
            await folder.LoadingTask;
        }

        private async Task ReadFolderAsync(ProjectBrowserFolder folder, CancellationToken token)
        {
            try
            {
                string root = folder.RootPath;
                var paths = await Task.Run(() => ProjectBrowserService.ReadFolders(root, folder.FullPath, token), token);
                token.ThrowIfCancellationRequested();
                folder.Children.ReplaceRange(paths.Select(path => ProjectBrowserFolder.Create(path, folder.RootPath)));
                folder.IsLoaded = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to read project folders."); }
            finally { folder.LoadingTask = null; }
        }

        private async Task SynchronizeTreeAsync(string path, CancellationToken token)
        {
            ProjectBrowserFolder current = _rootFolders.FirstOrDefault(folder => string.Equals(folder.FullPath, _root, StringComparison.OrdinalIgnoreCase));
            if (current == null) return;
            string relative = Path.GetRelativePath(current.FullPath, path);
            if (relative != ".")
            {
                foreach (string name in relative.Split(Path.DirectorySeparatorChar))
                {
                    await LoadFolderAsync(current, token);
                    token.ThrowIfCancellationRequested();
                    current.IsExpanded = true;
                    current = current.Children.FirstOrDefault(child => child.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (current == null) return;
                }
            }
            await LoadFolderAsync(current, token);
            token.ThrowIfCancellationRequested();
            foreach (ProjectBrowserFolder root in _rootFolders) ClearTreeSelection(root);
            current.IsSelected = current.IsMultiSelected = true;
        }

        private static void ClearTreeSelection(ProjectBrowserFolder folder)
        {
            folder.IsSelected = folder.IsMultiSelected = false;
            foreach (ProjectBrowserFolder child in folder.Children) ClearTreeSelection(child);
        }

        private void Folders_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FoldersTree.SelectedItem is ProjectBrowserFolder { FullPath: not null } folder)
                Navigate(folder.FullPath, folder.RootPath);
        }

        private void CancelThumbnails()
        {
            CancelSharedCancellation(ref _thumbnailsCancellation);
            foreach (ProjectBrowserFile file in _files) file.Thumbnail = null;
        }

        private void OnThumbnailModeChanged()
        {
            if (FilesList == null) return;
            CancelThumbnails();
            if (IsThumbnailEnabled)
            {
                _thumbnailsCancellation = new SharedCancellation();
                foreach (var img in FilesList.GetVisualDescendants().OfType<Image>())
                    RequestThumbnail(img);
            }
        }

        private void Thumbnail_Attached(object sender, VisualTreeAttachmentEventArgs e) => RequestThumbnail(sender as Control);

        private async void RequestThumbnail(Control image)
        {
            SharedCancellation scopeSource = _thumbnailsCancellation;
            if (!IsThumbnailEnabled || !IsVisible || image == null || scopeSource == null ||
                image.DataContext is not ProjectBrowserFile { IsDirectory: false } file ||
                file.HasThumbnail || file.IsThumbnailLoading || !SupportedFileTypes.IsImage(file.FullPath)) return;
            using IDisposable lease = scopeSource.Acquire(out CancellationToken token);
            if (token.IsCancellationRequested) return;
            file.IsThumbnailLoading = true;
            bool entered = false;
            Bitmap bitmap = null;
            try
            {
                await _previewGate.WaitAsync(token);
                entered = true;
                bitmap = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    return TextureUtils.LoadTextureFromFile(file.FullPath, 96, 96);
                }, token);
                token.ThrowIfCancellationRequested();
                file.Thumbnail = bitmap;
                bitmap = null;
            }
            catch (OperationCanceledException)
            {
                bitmap?.Dispose();
            }
            catch (Exception ex)
            {
                bitmap?.Dispose();
                LogService?.LogError(ex, $"Failed to load project thumbnail: {file.FullPath}");
            }
            finally
            {
                if (entered) _previewGate.Release();
                file.IsThumbnailLoading = false;
            }
        }

        internal sealed class SharedCancellation
        {
            private readonly object _gate = new();
            private readonly CancellationTokenSource _cts = new();
            private int _activeLeases;
            private bool _cancelled;
            private bool _disposed;

            internal bool IsDisposed
            {
                get { lock (_gate) return _disposed; }
            }

            internal IDisposable Acquire(out CancellationToken token)
            {
                lock (_gate)
                {
                    if (_cancelled || _disposed)
                    {
                        token = new CancellationToken(canceled: true);
                        return EmptyLease.Instance;
                    }
                    _activeLeases++;
                    token = _cts.Token;
                    return new Lease(this);
                }
            }

            internal void Cancel()
            {
                bool shouldCancel = false;
                lock (_gate)
                {
                    if (_cancelled) return;
                    _cancelled = true;
                    _activeLeases++;
                    shouldCancel = true;
                }
                if (shouldCancel)
                {
                    try { _cts.Cancel(); }
                    finally { Release(); }
                }
            }

            private void Release()
            {
                bool shouldDispose = false;
                lock (_gate)
                {
                    if (_activeLeases > 0) _activeLeases--;
                    if (_cancelled && !_disposed && _activeLeases == 0)
                    {
                        _disposed = true;
                        shouldDispose = true;
                    }
                }
                if (shouldDispose)
                    _cts.Dispose();
            }

            private sealed class Lease(SharedCancellation owner) : IDisposable
            {
                private SharedCancellation _owner = owner;
                public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
            }

            private sealed class EmptyLease : IDisposable
            {
                internal static readonly EmptyLease Instance = new();
                public void Dispose() { }
            }
        }

        private void ClosePreview_Click(object sender, RoutedEventArgs e) => CancelPreview();

        private async void ChangeProject_Click(object sender, RoutedEventArgs e)
        {
            if (!IsStandalone) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;
            var startLocation = await top.StorageProvider.TryGetStartLocationAsync(_root);
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Browse extracted project files",
                SuggestedStartLocation = startLocation
            });
            if (folders.Count > 0) SetProject(folders[0].Path.LocalPath);
        }

        private void OpenStudio_Click(object sender, RoutedEventArgs e)
        {
            if (IsStandalone && _root != null) OpenInStudioRequested?.Invoke(_root);
        }
    }
}
