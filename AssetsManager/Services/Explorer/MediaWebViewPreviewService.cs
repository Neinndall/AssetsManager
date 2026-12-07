using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Controls.Shared;
using Microsoft.Web.WebView2.Core;

namespace AssetsManager.Services.Explorer
{
    public sealed class MediaWebViewPreviewService
    {
        private const string BlankDocument = "<!DOCTYPE html><html><head><meta charset='UTF-8'></head><body></body></html>";

        private readonly LogService _logService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly MediaTempFileStore _tempFileStore;
        private readonly string _audioPlayerTemplate;
        private readonly SemaphoreSlim _navigationLock = new(1, 1);
        private Task<CoreWebView2Environment> _environmentTask;
        private Task<WebView2Host> _initializationTask;
        private Grid _container;
        private WebView2Host _webView;
        private bool _isAudioPlayerLoaded;

        public MediaWebViewPreviewService(
            LogService logService,
            DirectoriesCreator directoriesCreator,
            MediaTempFileStore tempFileStore)
        {
            _logService = logService;
            _directoriesCreator = directoriesCreator;
            _tempFileStore = tempFileStore;

            Assembly assembly = Assembly.GetExecutingAssembly();
            using Stream stream = assembly.GetManifestResourceStream("AssetsManager.Resources.AudioPlayer.html")
                ?? throw new InvalidOperationException("Embedded audio player resource was not found.");
            using var reader = new StreamReader(stream);
            _audioPlayerTemplate = reader.ReadToEnd();
        }

        public void Initialize(Grid container)
        {
            if (_container != null && _container != container)
            {
                DisposePersistentWebView();
            }

            _container = container;
        }

        public async Task<bool> ShowAsync(
            byte[] data,
            string extension,
            string displayName,
            bool shouldAutoplay,
            CancellationToken cancellationToken)
        {
            if (_container == null) return false;

            string tempFilePath = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                tempFilePath = await _tempFileStore.CreateAsync(data, extension, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                bool isVideo = string.Equals(extension, ".webm", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase);
                if (!isVideo && _isAudioPlayerLoaded && _webView?.CoreWebView2 != null)
                {
                    bool swapped = await TryHotSwapAudioAsync(tempFilePath, extension, displayName, shouldAutoplay, cancellationToken);
                    if (swapped)
                    {
                        _tempFileStore.RetireActive();
                        _tempFileStore.Activate(tempFilePath);
                        tempFilePath = null;
                        _tempFileStore.RetryPending();
                        return true;
                    }
                }

                string htmlContent = BuildDocument(tempFilePath, extension, displayName);

                PrepareTransition();
                bool navigationSucceeded = await NavigateAndShowAsync(htmlContent, shouldAutoplay, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                if (navigationSucceeded)
                {
                    _isAudioPlayerLoaded = !isVideo;
                    _tempFileStore.Activate(tempFilePath);
                    tempFilePath = null;
                }

                return navigationSucceeded;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Failed to create or show media preview for extension '{extension}'.");
                DisposePersistentWebView();
                return false;
            }
            finally
            {
                _tempFileStore.DeleteOrDefer(tempFilePath);
            }
        }

        internal int DeactivateCallCount { get; private set; }

        public void Deactivate()
        {
            DeactivateCallCount++;
            _isAudioPlayerLoaded = false;
            PrepareTransition();
            if (_webView?.CoreWebView2 != null)
            {
                _webView.CoreWebView2.NavigateToString(BlankDocument);
            }
            else
            {
                _tempFileStore.RetryPending();
            }
        }

        private async Task<bool> TryHotSwapAudioAsync(
            string tempFilePath,
            string extension,
            string displayName,
            bool shouldAutoplay,
            CancellationToken cancellationToken)
        {
            bool lockAcquired = false;
            try
            {
                await _navigationLock.WaitAsync(cancellationToken);
                lockAcquired = true;

                if (_webView?.CoreWebView2 == null || !_isAudioPlayerLoaded) return false;

                string fileName = Uri.EscapeDataString(Path.GetFileName(tempFilePath));
                string fileUrl = $"https://preview.assets/{fileName}";
                string extLabel = (extension ?? string.Empty).TrimStart('.').ToUpperInvariant();
                if (string.IsNullOrEmpty(extLabel)) extLabel = "AUDIO";

                string jsUrl = System.Text.Json.JsonSerializer.Serialize(fileUrl);
                string jsName = System.Text.Json.JsonSerializer.Serialize(displayName ?? string.Empty);
                string jsExt = System.Text.Json.JsonSerializer.Serialize(extLabel);
                string jsAutoplay = shouldAutoplay ? "true" : "false";

                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (_webView?.CoreWebView2 != null)
                    {
                        _webView.IsVisible = true;
                        await _webView.CoreWebView2.ExecuteScriptAsync($"window.loadTrack && window.loadTrack({jsUrl}, {jsName}, {jsExt}, {jsAutoplay});");
                    }
                });

                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                _isAudioPlayerLoaded = false;
                return false;
            }
            finally
            {
                if (lockAcquired) _navigationLock.Release();
            }
        }

        public void ReleaseResources()
        {
            try
            {
                DisposePersistentWebView();
            }
            finally
            {
                _container = null;
            }
        }

        private async Task<bool> NavigateAndShowAsync(
            string htmlContent,
            bool shouldAutoplay,
            CancellationToken cancellationToken)
        {
            bool lockAcquired = false;
            try
            {
                await _navigationLock.WaitAsync(cancellationToken);
                lockAcquired = true;
                cancellationToken.ThrowIfCancellationRequested();

                WebView2Host webView = await GetOrCreateWebViewAsync();
                cancellationToken.ThrowIfCancellationRequested();
                if (_webView != webView || webView?.CoreWebView2 == null)
                {
                    return false;
                }
                webView.IsVisible = false;

                CoreWebView2 coreWebView = webView.CoreWebView2;
                ulong navigationId = 0;
                var navigationCompletion = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

                void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs args)
                {
                    navigationId = args.NavigationId;
                    coreWebView.NavigationStarting -= OnNavigationStarting;
                }

                void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs args)
                {
                    if (navigationId != 0 && args.NavigationId == navigationId)
                    {
                        navigationCompletion.TrySetResult(args);
                    }
                }

                coreWebView.NavigationStarting += OnNavigationStarting;
                coreWebView.NavigationCompleted += OnNavigationCompleted;
                using var cancellationRegistration = cancellationToken.Register(() =>
                    navigationCompletion.TrySetCanceled(cancellationToken));

                try
                {
                    coreWebView.Stop();
                    coreWebView.NavigateToString(htmlContent);
                    CoreWebView2NavigationCompletedEventArgs result = await navigationCompletion.Task;
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!result.IsSuccess)
                    {
                        throw new InvalidOperationException($"WebView2 navigation failed with status {result.WebErrorStatus}.");
                    }

                    _tempFileStore.RetryPending();
                    webView.IsVisible = true;

                    if (shouldAutoplay)
                    {
                        StartAutoplay(webView, cancellationToken);
                    }

                    return true;
                }
                finally
                {
                    coreWebView.NavigationStarting -= OnNavigationStarting;
                    coreWebView.NavigationCompleted -= OnNavigationCompleted;
                }
            }
            finally
            {
                if (lockAcquired)
                {
                    _navigationLock.Release();
                }
            }
        }

        private Task<WebView2Host> GetOrCreateWebViewAsync()
        {
            if (_initializationTask != null && (_initializationTask.IsFaulted || _initializationTask.IsCanceled))
            {
                _initializationTask = null;
            }
            return _initializationTask ??= InitializePersistentWebViewAsync();
        }

        private async Task<WebView2Host> InitializePersistentWebViewAsync()
        {
            if (_container == null)
            {
                throw new InvalidOperationException("WebView2 container is not initialized.");
            }

            var webView = new WebView2Host
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 9, 12, 17),
                IsVisible = false
            };

            _webView = webView;
            _container.Children.Add(webView);

            try
            {
                CoreWebView2Environment environment = await GetEnvironmentAsync();
                if (_webView != webView || _container == null)
                {
                    throw new OperationCanceledException("WebView2 was released during initialization.");
                }

                await webView.EnsureCoreWebView2Async(environment);
                if (_webView != webView || _container == null || webView.CoreWebView2 == null)
                {
                    throw new OperationCanceledException("WebView2 was released during initialization.");
                }

                webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "preview.assets",
                    _directoriesCreator.TempPreviewPath,
                    CoreWebView2HostResourceAccessKind.Allow);
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                webView.CoreWebView2.Settings.IsSwipeNavigationEnabled = false;
                webView.CoreWebView2.NavigationCompleted += PersistentWebView_NavigationCompleted;
                return webView;
            }
            catch
            {
                if (_webView == webView)
                {
                    _initializationTask = null;
                }
                throw;
            }
        }

        private async Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            _environmentTask ??= CoreWebView2Environment.CreateAsync(
                userDataFolder: _directoriesCreator.WebView2DataPath);

            try
            {
                return await _environmentTask;
            }
            catch
            {
                _environmentTask = null;
                throw;
            }
        }

        private string BuildDocument(string tempFilePath, string extension, string displayName)
        {
            string fileName = Path.GetFileName(tempFilePath);
            string fileUrl = $"https://preview.assets/{fileName}";

            if (!string.Equals(extension, ".webm", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase))
            {
                return _audioPlayerTemplate.Replace("{{DISPLAY_NAME}}", WebUtility.HtmlEncode(displayName))
                                           .Replace("{{FILE_EXTENSION}}", extension.ToUpperInvariant().TrimStart('.'))
                                           .Replace("{{FILE_URL}}", fileUrl);
            }

            string mime = string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase) ? "video/mp4" : "video/webm";
            return $@"
                    <!DOCTYPE html>
                    <html>
                    <head>
                        <meta charset='UTF-8'>
                        <style>
                            html, body {{
                                background-color: #090C11 !important;
                                margin: 0; padding: 0; height: 100vh;
                                display: flex; justify-content: center; align-items: center; overflow: hidden;
                            }}
                            video {{
                                max-width: 92%; max-height: 92%;
                                border-radius: 10px;
                                box-shadow: 0 4px 16px rgba(0,0,0,0.45);
                                background-color: #000;
                                opacity: 0;
                                transition: opacity 0.25s ease-out;
                            }}
                            video.loaded {{ opacity: 1; }}
                        </style>
                    </head>
                    <body>
                        <video id='mediaElement' controls preload='auto' muted>
                            <source src='{fileUrl}' type='{mime}'>
                        </video>
                        <script>
                            const mediaElement = document.getElementById('mediaElement');
                            window.playMedia = () => {{
                                mediaElement.play().catch(e => console.log('Play error:', e));
                            }};
                            mediaElement.addEventListener('loadeddata', () => mediaElement.classList.add('loaded'));
                            setTimeout(() => mediaElement.classList.add('loaded'), 800);
                        </script>
                    </body>
                    </html>";
        }

        private void StartAutoplay(WebView2Host webView, CancellationToken cancellationToken)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    if (!cancellationToken.IsCancellationRequested && webView.CoreWebView2 != null)
                    {
                        await webView.CoreWebView2.ExecuteScriptAsync("playMedia();");
                    }
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, "Failed to autoplay media.");
                }
            });
        }

        private void PrepareTransition()
        {
            if (_webView != null)
            {
                _webView.IsVisible = false;
                _webView.CoreWebView2?.Stop();
            }

            _tempFileStore.RetireActive();
        }

        private void PersistentWebView_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            _tempFileStore.RetryPending();
        }

        private void DisposePersistentWebView()
        {
            _isAudioPlayerLoaded = false;
            _tempFileStore.RetireActive();
            WebView2Host webView = _webView;
            _webView = null;
            _initializationTask = null;

            try
            {
                if (webView?.CoreWebView2 != null)
                {
                    webView.CoreWebView2.NavigationCompleted -= PersistentWebView_NavigationCompleted;
                    webView.CoreWebView2.Stop();
                }
            }
            finally
            {
                try
                {
                    if (webView != null)
                    {
                        if (_container?.Children.Contains(webView) == true)
                        {
                            _container.Children.Remove(webView);
                        }

                        webView.Dispose();
                    }
                }
                finally
                {
                    _tempFileStore.Release();
                }
            }
        }
    }
}
