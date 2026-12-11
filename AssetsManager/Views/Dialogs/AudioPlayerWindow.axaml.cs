using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Material.Icons;
using Material.Icons.Avalonia;
using Microsoft.Web.WebView2.Core;
using VideoLibrary;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Core;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Controls.Shared;
using AssetsManager.Views.Models.Audio;
using AssetsManager.Views.Models.Dialogs;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Dialogs
{
    public partial class AudioPlayerWindow : Window
    {
        private const string AudioEngineHtml = """
<!DOCTYPE html>
<html>
<head><meta charset="utf-8"></head>
<body>
<audio id="a" preload="auto"></audio>
<script>
const a = document.getElementById('a');
const post = (obj) => { try { window.chrome.webview.postMessage(JSON.stringify(obj)); } catch {} };
a.addEventListener('loadedmetadata', () => post({ type: 'loaded', duration: isFinite(a.duration) ? a.duration : 0 }));
a.addEventListener('timeupdate', () => post({ type: 'time', currentTime: a.currentTime || 0, duration: isFinite(a.duration) ? a.duration : 0 }));
a.addEventListener('ended', () => post({ type: 'ended' }));
a.addEventListener('error', () => post({ type: 'error', message: (a.error && a.error.message) || 'Audio playback error' }));
window.audioLoad = (src, vol, autoplay) => {
  a.pause();
  a.src = src;
  a.volume = Math.max(0, Math.min(1, vol));
  a.load();
  if (autoplay) { a.play().catch(e => post({ type: 'error', message: e.message || 'Playback blocked' })); }
};
window.audioPlay = () => a.play().catch(() => {});
window.audioPause = () => a.pause();
window.audioSeek = (sec) => { if (isFinite(sec)) a.currentTime = Math.max(0, sec); };
window.audioSetVolume = (vol) => { a.volume = Math.max(0, Math.min(1, vol)); };
window.audioStop = () => { a.pause(); a.removeAttribute('src'); a.load(); };
</script>
</body>
</html>
""";

        private static readonly string[] SupportedAudioExtensions = { ".mp3", ".ogg", ".wav", ".flac", ".wem", ".m4a", ".aac" };

        private readonly AudioConversionService _audioConversionService;
        private readonly CustomMessageBoxService _customMessageBoxService;
        private readonly AppSettings _settings;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly LogService _logService;

        private WebView2Host _webView;
        private Task _engineInitTask;
        private string _tempAudioDir;
        private string _activeTempFile;
        private bool _isDraggingSlider;
        private bool _isClosing;
        private int _playbackRequestId;
        private double _volumeBeforeMute = 0.5;
        private AudioPlaylistItem _activeItem;

        public AudioPlayerModel ViewModel { get; }

        internal static bool TryCreatePlaybackUri(string input, out Uri uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(input)) return false;
            return Uri.TryCreate(input.Trim(), UriKind.Absolute, out uri);
        }

        public AudioPlayerWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public AudioPlayerWindow(
            AudioPlayerService audioService,
            AudioConversionService audioConversionService,
            CustomMessageBoxService customMessageBoxService,
            AppSettings settings,
            DirectoriesCreator directoriesCreator,
            LogService logService)
        {
            _audioConversionService = audioConversionService;
            _customMessageBoxService = customMessageBoxService;
            _settings = settings;
            _directoriesCreator = directoriesCreator;
            _logService = logService;

            ViewModel = new AudioPlayerModel(audioService);
            DataContext = ViewModel;

            InitializeComponent();

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.Service.Playlist.CollectionChanged += OnPlaylistChanged;
            ViewModel.Service.RequestPlay += OnRequestPlay;
            _settings.ConfigurationSaved += OnConfigurationSaved;

            AddHandler(DragDrop.DragOverEvent, Window_DragOver);
            AddHandler(DragDrop.DragLeaveEvent, Window_DragLeave);
            AddHandler(DragDrop.DropEvent, Window_Drop);

            AudioSlider.AddHandler(InputElement.PointerPressedEvent, AudioSlider_PointerPressed, RoutingStrategies.Tunnel);
            AudioSlider.AddHandler(InputElement.PointerReleasedEvent, AudioSlider_PointerReleased, RoutingStrategies.Tunnel);
            AudioSlider.AddHandler(InputElement.PointerCaptureLostEvent, AudioSlider_PointerCaptureLost, RoutingStrategies.Tunnel);

            LoadPacks();
            UpdatePlaylistUi();
            UpdateVolumeUi(ViewModel.Volume);

            Opened += (_, _) => _engineInitTask = EnsureAudioEngineAsync();

            Closing += (_, _) =>
            {
                _isClosing = true;
                _playbackRequestId++;
                ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
                ViewModel.Service.Playlist.CollectionChanged -= OnPlaylistChanged;
                ViewModel.Service.RequestPlay -= OnRequestPlay;
                _settings.ConfigurationSaved -= OnConfigurationSaved;

                try
                {
                    if (_webView?.CoreWebView2 != null)
                    {
                        _ = _webView.CoreWebView2.ExecuteScriptAsync("window.audioStop && window.audioStop();");
                    }
                    _webView?.Dispose();
                }
                catch { }

                TryCleanupTempFile();
            };
        }

        private async Task EnsureAudioEngineAsync()
        {
            if (_webView?.CoreWebView2 != null || _isClosing) return;

            try
            {
                _tempAudioDir = Path.Combine(Path.GetTempPath(), "AssetsManager_AudioPlayer");
                Directory.CreateDirectory(_tempAudioDir);

                string userDataFolder = Path.Combine(Path.GetTempPath(), "AssetsManager_WebView2_AudioPlayer");
                Directory.CreateDirectory(userDataFolder);

                var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
                if (_isClosing) return;

                _webView = new WebView2Host();
                AudioEngineHost.Children.Clear();
                AudioEngineHost.Children.Add(_webView);

                await _webView.EnsureCoreWebView2Async(env);
                if (_isClosing || _webView.CoreWebView2 == null) return;

                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "audio.assets",
                    _tempAudioDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                _webView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

                var navTcs = new TaskCompletionSource<bool>();
                void OnNavCompleted(object s, CoreWebView2NavigationCompletedEventArgs e)
                {
                    _webView.CoreWebView2.NavigationCompleted -= OnNavCompleted;
                    navTcs.TrySetResult(e.IsSuccess);
                }

                _webView.CoreWebView2.NavigationCompleted += OnNavCompleted;
                _webView.CoreWebView2.NavigateToString(AudioEngineHtml);
                await navTcs.Task;
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Failed to initialize AudioPlayer WebView2 engine.");
            }
        }

        private void CoreWebView2_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                string json = e.TryGetWebMessageAsString();
                string type;
                double dur = 0;
                double cur = 0;
                double total = 0;
                string errMsg = null;

                using (var doc = JsonDocument.Parse(json))
                {
                    type = doc.RootElement.GetProperty("type").GetString();
                    switch (type)
                    {
                        case "loaded":
                            if (doc.RootElement.TryGetProperty("duration", out var durProp)) dur = durProp.GetDouble();
                            break;
                        case "time":
                            if (doc.RootElement.TryGetProperty("currentTime", out var curProp)) cur = curProp.GetDouble();
                            if (doc.RootElement.TryGetProperty("duration", out var totProp)) total = totProp.GetDouble();
                            break;
                        case "error":
                            errMsg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "Playback error";
                            break;
                    }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (_isClosing) return;
                    switch (type)
                    {
                        case "loaded":
                            if (dur > 0)
                            {
                                ViewModel.TotalTime = dur;
                                ViewModel.TotalTimeText = FormatTime(TimeSpan.FromSeconds(dur));
                            }
                            break;
                        case "time":
                            if (!_isDraggingSlider)
                            {
                                if (total > 0 && Math.Abs(ViewModel.TotalTime - total) > 0.5)
                                {
                                    ViewModel.TotalTime = total;
                                    ViewModel.TotalTimeText = FormatTime(TimeSpan.FromSeconds(total));
                                }
                                ViewModel.CurrentTime = cur;
                                ViewModel.CurrentTimeText = FormatTime(TimeSpan.FromSeconds(cur));
                            }
                            break;
                        case "ended":
                            ViewModel.IsPlaying = false;
                            if (ViewModel.Service.Playlist.Count > 1)
                            {
                                SkipForward_Click(null, null);
                            }
                            break;
                        case "error":
                            ViewModel.IsPlaying = false;
                            _logService?.LogWarning($"AudioPlayer playback notice: {errMsg}");
                            break;
                    }
                });
            }
            catch { }
        }

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AudioPlayerModel.IsPlaying))
            {
                PlayPauseIcon.Kind = ViewModel.IsPlaying ? MaterialIconKind.Pause : MaterialIconKind.Play;
            }
        }

        private void OnPlaylistChanged(object sender, NotifyCollectionChangedEventArgs e)
            => Dispatcher.UIThread.Post(UpdatePlaylistUi);

        private void OnRequestPlay(object sender, AudioPlaylistItem item)
            => Dispatcher.UIThread.Post(async () => await PlayItemAsync(item));

        private void OnConfigurationSaved(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(LoadPacks);

        private void LoadPacks()
        {
            ViewModel.SavedPacks.Clear();
            if (_settings.AudioPlaylists != null)
            {
                foreach (var pack in _settings.AudioPlaylists)
                {
                    ViewModel.SavedPacks.Add(pack);
                }
            }
        }

        private void UpdatePlaylistUi()
        {
            int count = ViewModel.Service.Playlist.Count;
            EmptyDropZone.IsVisible = count == 0;
            PlaylistListBox.IsVisible = count > 0;
            TxtTrackCount.Text = count == 1 ? "1 track" : $"{count} tracks";
        }

        // ──────────────────────────────────────────────────────────────────────
        // Playback Controls
        // ──────────────────────────────────────────────────────────────────────

        private async void PlaylistListBox_DoubleTapped(object sender, TappedEventArgs e)
        {
            if (PlaylistListBox.SelectedItem is not AudioPlaylistItem selectedItem) return;
            if (_activeItem == selectedItem && ViewModel.IsPlaying) return;
            await PlayItemAsync(selectedItem);
        }

        private async void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing || ViewModel.Service.Playlist.Count == 0) return;

            var selectedItem = PlaylistListBox.SelectedItem as AudioPlaylistItem;
            if (selectedItem == null)
            {
                PlaylistListBox.SelectedIndex = 0;
                selectedItem = PlaylistListBox.SelectedItem as AudioPlaylistItem;
                if (selectedItem == null) return;
            }

            if (_activeItem == selectedItem && _webView?.CoreWebView2 != null)
            {
                if (ViewModel.IsPlaying)
                {
                    await _webView.CoreWebView2.ExecuteScriptAsync("window.audioPause && window.audioPause();");
                    ViewModel.IsPlaying = false;
                }
                else
                {
                    await _webView.CoreWebView2.ExecuteScriptAsync("window.audioPlay && window.audioPlay();");
                    ViewModel.IsPlaying = true;
                }
            }
            else
            {
                await PlayItemAsync(selectedItem);
            }
        }

        private async Task PlayItemAsync(AudioPlaylistItem item)
        {
            if (_isClosing || item == null) return;

            int requestId = ++_playbackRequestId;
            PlaylistListBox.SelectedItem = item;
            ViewModel.CurrentTrackName = item.IsYouTube ? $"Loading {item.Name}..." : item.Name;
            NowPlayingIcon.Kind = item.IsYouTube ? MaterialIconKind.Youtube : MaterialIconKind.MusicNote;
            NowPlayingIcon.Foreground = item.IsYouTube
                ? new SolidColorBrush(Color.Parse("#F87171"))
                : new SolidColorBrush(Color.Parse("#38BDF8"));

            try
            {
                if (_engineInitTask != null) await _engineInitTask;
                else await EnsureAudioEngineAsync();

                if (_isClosing || requestId != _playbackRequestId || _webView?.CoreWebView2 == null) return;

                string playSrc = null;

                // 1. In-memory bytes (e.g. sent from Asset Explorer)
                if (item.Data != null && item.Data.Length > 0)
                {
                    string ext = Path.GetExtension(item.OriginalUrl ?? item.Name).ToLowerInvariant();
                    byte[] bytes = item.Data;
                    if (ext == ".wem")
                    {
                        bytes = await _audioConversionService.ConvertAudioToFormatAsync(bytes, ".wem", AudioExportFormat.Wav, CancellationToken.None);
                        ext = ".wav";
                    }
                    playSrc = await StageTempAudioAsync(bytes, string.IsNullOrEmpty(ext) ? ".wav" : ext);
                }
                // 2. YouTube URL (resolve fresh stream URI)
                else if (item.IsYouTube)
                {
                    try
                    {
                        var video = await YouTube.Default.GetVideoAsync(item.OriginalUrl);
                        if (video != null && !string.IsNullOrWhiteSpace(video.Uri))
                        {
                            playSrc = video.Uri;
                            item.Url = playSrc;
                        }
                    }
                    catch
                    {
                        playSrc = item.Url;
                    }
                }
                // 3. Local file on disk
                else if (!string.IsNullOrEmpty(item.Url) && File.Exists(item.Url))
                {
                    string ext = Path.GetExtension(item.Url).ToLowerInvariant();
                    byte[] bytes = await File.ReadAllBytesAsync(item.Url);
                    if (ext == ".wem")
                    {
                        bytes = await _audioConversionService.ConvertAudioToFormatAsync(bytes, ".wem", AudioExportFormat.Wav, CancellationToken.None);
                        ext = ".wav";
                    }
                    playSrc = await StageTempAudioAsync(bytes, string.IsNullOrEmpty(ext) ? ".mp3" : ext);
                }
                // 4. Direct HTTP/HTTPS stream URL
                else if (TryCreatePlaybackUri(item.Url, out Uri uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    playSrc = uri.AbsoluteUri;
                }

                if (_isClosing || requestId != _playbackRequestId) return;

                if (string.IsNullOrWhiteSpace(playSrc))
                {
                    _customMessageBoxService.ShowError("Playback Error", "The selected track does not have a valid URL or file path.", this);
                    ViewModel.CurrentTrackName = "No track selected";
                    return;
                }

                _activeItem = item;
                ViewModel.CurrentTrackName = item.Name;
                ViewModel.CurrentTime = 0;
                ViewModel.CurrentTimeText = "0:00";
                ViewModel.TotalTime = 100;
                ViewModel.TotalTimeText = "0:00";

                string jsSrc = JsonSerializer.Serialize(playSrc);
                string jsVol = ViewModel.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await _webView.CoreWebView2.ExecuteScriptAsync($"window.audioLoad && window.audioLoad({jsSrc}, {jsVol}, true);");
                ViewModel.IsPlaying = true;
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                {
                    ViewModel.IsPlaying = false;
                    _logService?.LogError(ex, $"Unable to play track '{item.Name}'.");
                    _customMessageBoxService.ShowError("Playback Error", $"Unable to play track: {ex.Message}", this);
                }
            }
        }

        private async Task<string> StageTempAudioAsync(byte[] bytes, string extension)
        {
            TryCleanupTempFile();
            Directory.CreateDirectory(_tempAudioDir);
            string fileName = $"track_{Guid.NewGuid():N}{extension}";
            string fullPath = Path.Combine(_tempAudioDir, fileName);
            await File.WriteAllBytesAsync(fullPath, bytes);
            _activeTempFile = fullPath;
            return $"https://audio.assets/{Uri.EscapeDataString(fileName)}";
        }

        private void TryCleanupTempFile()
        {
            if (string.IsNullOrEmpty(_activeTempFile)) return;
            try
            {
                if (File.Exists(_activeTempFile)) File.Delete(_activeTempFile);
            }
            catch { }
            _activeTempFile = null;
        }

        private async void SkipForward_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.Service.Playlist.Count == 0) return;
            int nextIndex = (PlaylistListBox.SelectedIndex + 1) % ViewModel.Service.Playlist.Count;
            PlaylistListBox.SelectedIndex = nextIndex;
            _activeItem = null;
            await PlayItemAsync(ViewModel.Service.Playlist[nextIndex]);
        }

        private async void SkipBackward_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.Service.Playlist.Count == 0) return;
            int prevIndex = (PlaylistListBox.SelectedIndex - 1 + ViewModel.Service.Playlist.Count) % ViewModel.Service.Playlist.Count;
            PlaylistListBox.SelectedIndex = prevIndex;
            _activeItem = null;
            await PlayItemAsync(ViewModel.Service.Playlist[prevIndex]);
        }

        private void RemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is AudioPlaylistItem item)
            {
                bool wasActive = _activeItem == item;
                if (ViewModel.RemoveTrack(item) || wasActive)
                {
                    StopPlayback();
                }
            }
        }

        private void ClearPlaylist_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Service.ClearPlaylist();
            StopPlayback();
            ViewModel.ResetToDefault();
        }

        private void StopPlayback()
        {
            _playbackRequestId++;
            _activeItem = null;
            ViewModel.IsPlaying = false;
            if (_webView?.CoreWebView2 != null)
            {
                _ = _webView.CoreWebView2.ExecuteScriptAsync("window.audioStop && window.audioStop();");
            }
            TryCleanupTempFile();
        }

        // ──────────────────────────────────────────────────────────────────────
        // Adding Tracks (YouTube URL / Direct URL / Local Files / Drag & Drop)
        // ──────────────────────────────────────────────────────────────────────

        private async void AddUrl_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new InputDialog();
            dialog.Initialize("Add URL", "Paste a YouTube URL or direct audio stream URL:", string.Empty);
            if (await dialog.ShowDialog<bool?>(this) == true && !string.IsNullOrWhiteSpace(dialog.InputText))
            {
                string url = dialog.InputText.Trim();
                try
                {
                    if (url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
                    {
                        ViewModel.CurrentTrackName = "Resolving YouTube URL...";
                        var video = await YouTube.Default.GetVideoAsync(url);
                        if (!_isClosing && video != null)
                        {
                            ViewModel.Service.AddToPlaylist(video.FullName, video.Uri, url);
                            ViewModel.CurrentTrackName = _activeItem?.Name ?? "No track selected";
                            if (_activeItem == null && ViewModel.Service.Playlist.Count == 1)
                            {
                                await PlayItemAsync(ViewModel.Service.Playlist[0]);
                            }
                        }
                    }
                    else
                    {
                        if (!TryCreatePlaybackUri(url, out _))
                        {
                            _customMessageBoxService.ShowError("Invalid URL", "Please enter a valid absolute URL or local file path.", this);
                            return;
                        }

                        string name = Path.GetFileName(url);
                        if (string.IsNullOrWhiteSpace(name)) name = url;
                        ViewModel.Service.AddToPlaylist(name, url, url);
                    }
                }
                catch (Exception ex)
                {
                    if (!_isClosing)
                    {
                        ViewModel.CurrentTrackName = _activeItem?.Name ?? "No track selected";
                        _customMessageBoxService.ShowError("Error", $"Error processing URL: {ex.Message}", this);
                    }
                }
            }
        }

        private async void AddFiles_Click(object sender, RoutedEventArgs e)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add Audio Files",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Audio Files") { Patterns = new[] { "*.mp3", "*.ogg", "*.wav", "*.flac", "*.wem", "*.m4a", "*.aac" } }
                }
            });

            AudioPlaylistItem firstAdded = null;
            foreach (var f in files)
            {
                string path = f.Path.LocalPath;
                ViewModel.Service.AddToPlaylist(Path.GetFileName(path), path, path);
                firstAdded ??= ViewModel.Service.Playlist.LastOrDefault();
            }

            if (firstAdded != null && _activeItem == null)
            {
                await PlayItemAsync(firstAdded);
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.Contains(DataFormats.Files))
            {
                e.DragEffects = DragDropEffects.Copy;
                EmptyDropZone.BorderBrush = new SolidColorBrush(Color.Parse("#3B82F6"));
            }
            else
            {
                e.DragEffects = DragDropEffects.None;
            }
        }

        private void Window_DragLeave(object sender, DragEventArgs e)
        {
            EmptyDropZone.BorderBrush = new SolidColorBrush(Color.Parse("#223047"));
        }

        private async void Window_Drop(object sender, DragEventArgs e)
        {
            EmptyDropZone.BorderBrush = new SolidColorBrush(Color.Parse("#223047"));
            var files = e.Data.GetFiles();
            if (files == null) return;

            AudioPlaylistItem firstAdded = null;
            foreach (var item in files)
            {
                string path = item.Path.LocalPath;
                if (!File.Exists(path)) continue;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (!SupportedAudioExtensions.Contains(ext)) continue;

                ViewModel.Service.AddToPlaylist(Path.GetFileName(path), path, path);
                firstAdded ??= ViewModel.Service.Playlist.LastOrDefault();
            }

            if (firstAdded != null && _activeItem == null)
            {
                await PlayItemAsync(firstAdded);
            }
        }

        // ──────────────────────────────────────────────────────────────────────
        // Playlist Hub (Save Pack & Library Menu)
        // ──────────────────────────────────────────────────────────────────────

        private async void SavePlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.Service.Playlist.Count == 0)
            {
                _customMessageBoxService.ShowError("Playlist Empty", "You cannot save an empty playlist.", this);
                return;
            }

            string initialName = ViewModel.ActivePackName == "New Playlist" ? string.Empty : ViewModel.ActivePackName;
            var dialog = new InputDialog();
            dialog.Initialize("Save Playlist", "Enter a name for this playlist pack:", initialName);

            if (await dialog.ShowDialog<bool?>(this) == true && !string.IsNullOrWhiteSpace(dialog.InputText))
            {
                string packName = dialog.InputText.Trim();
                ViewModel.Service.SavePlaylist(packName);
                ViewModel.ActivePackName = packName;
                _customMessageBoxService.ShowSuccess("Playlist Saved", $"Playlist '{packName}' saved successfully!", this);
            }
        }

        private void ShowLibrary_Click(object sender, RoutedEventArgs e)
        {
            LibraryContextMenu.Items.Clear();

            var newItem = new MenuItem
            {
                Header = "New (Clear Current)",
                Icon = new MaterialIcon { Kind = MaterialIconKind.PlusCircleOutline, Width = 14, Height = 14, Foreground = new SolidColorBrush(Color.Parse("#38BDF8")) }
            };
            newItem.Click += ClearPlaylist_Click;
            LibraryContextMenu.Items.Add(newItem);
            LibraryContextMenu.Items.Add(new Separator());

            if (!ViewModel.SavedPacks.Any())
            {
                LibraryContextMenu.Items.Add(new MenuItem { Header = "No saved playlists", IsEnabled = false });
            }
            else
            {
                foreach (var pack in ViewModel.SavedPacks)
                {
                    var packItem = new MenuItem
                    {
                        Header = $"{pack.Name} ({pack.Tracks?.Count ?? 0})",
                        Icon = new MaterialIcon { Kind = MaterialIconKind.PlaylistMusic, Width = 14, Height = 14, Foreground = new SolidColorBrush(Color.Parse("#94A3B8")) }
                    };

                    var loadItem = new MenuItem
                    {
                        Header = "Load Playlist",
                        Tag = pack,
                        Icon = new MaterialIcon { Kind = MaterialIconKind.PlayCircleOutline, Width = 14, Height = 14, Foreground = new SolidColorBrush(Color.Parse("#34D399")) }
                    };
                    loadItem.Click += LoadPlaylist_Click;

                    var deleteItem = new MenuItem
                    {
                        Header = "Delete Pack",
                        Tag = pack,
                        Icon = new MaterialIcon { Kind = MaterialIconKind.TrashCanOutline, Width = 14, Height = 14, Foreground = new SolidColorBrush(Color.Parse("#F87171")) }
                    };
                    deleteItem.Click += DeletePlaylist_Click;

                    packItem.Items.Add(loadItem);
                    packItem.Items.Add(deleteItem);
                    LibraryContextMenu.Items.Add(packItem);
                }
            }

            LibraryContextMenu.Open(LibraryButton);
        }

        private void LoadPlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.Tag is AudioPlaylistPack pack)
            {
                ViewModel.Service.LoadPlaylist(pack.Name);
                StopPlayback();
                ViewModel.ResetToDefault();
                ViewModel.ActivePackName = pack.Name;
            }
        }

        private async void DeletePlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.Tag is AudioPlaylistPack pack)
            {
                bool confirmed = await _customMessageBoxService.ShowYesNoAsync("Delete Pack", $"Are you sure you want to delete '{pack.Name}'?", this) == true;
                if (confirmed)
                {
                    bool wasActive = ViewModel.ActivePackName == pack.Name;
                    ViewModel.Service.DeletePlaylist(pack.Name);
                    LoadPacks();
                    if (wasActive)
                    {
                        ViewModel.ActivePackName = "New Playlist";
                    }
                }
            }
        }

        // ──────────────────────────────────────────────────────────────────────
        // Seek & Volume Sliders
        // ──────────────────────────────────────────────────────────────────────

        private void AudioSlider_PointerPressed(object sender, PointerPressedEventArgs e) => _isDraggingSlider = true;

        private void AudioSlider_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!_isDraggingSlider) return;
            _isDraggingSlider = false;
            SeekTo(AudioSlider.Value);
        }

        private void AudioSlider_PointerCaptureLost(object sender, PointerCaptureLostEventArgs e)
        {
            if (!_isDraggingSlider) return;
            _isDraggingSlider = false;
            SeekTo(AudioSlider.Value);
        }

        private void AudioSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_isDraggingSlider)
            {
                ViewModel.CurrentTimeText = FormatTime(TimeSpan.FromSeconds(e.NewValue));
            }
        }

        private void SeekTo(double seconds)
        {
            if (_webView?.CoreWebView2 == null) return;
            string jsSec = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _ = _webView.CoreWebView2.ExecuteScriptAsync($"window.audioSeek && window.audioSeek({jsSec});");
        }

        private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            double vol = e.NewValue;
            UpdateVolumeUi(vol);
            if (_webView?.CoreWebView2 != null)
            {
                string jsVol = vol.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _ = _webView.CoreWebView2.ExecuteScriptAsync($"window.audioSetVolume && window.audioSetVolume({jsVol});");
            }
        }

        private void MuteToggle_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.Volume > 0)
            {
                _volumeBeforeMute = ViewModel.Volume;
                ViewModel.Volume = 0;
            }
            else
            {
                ViewModel.Volume = _volumeBeforeMute > 0 ? _volumeBeforeMute : 0.5;
            }
        }

        private void UpdateVolumeUi(double volume)
        {
            if (TxtVolumePercent != null)
            {
                TxtVolumePercent.Text = $"{(int)Math.Round(volume * 100)}%";
            }
            if (VolumeIcon != null)
            {
                VolumeIcon.Kind = volume <= 0.001 ? MaterialIconKind.VolumeMute : MaterialIconKind.VolumeMedium;
            }
        }

        private static string FormatTime(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:D2}";
    }
}
