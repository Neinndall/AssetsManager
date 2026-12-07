using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace AssetsManager.Views.Controls.Shared
{
    /// <summary>
    /// Lightweight Avalonia NativeControlHost wrapping Microsoft.Web.WebView2.Core
    /// on Windows so WaveSurfer.js (AudioPlayer.html) and WebM/MP4 previews run natively.
    /// </summary>
    public sealed class WebView2Host : NativeControlHost, IDisposable
    {
        private IntPtr _hwnd;
        private CoreWebView2Controller _controller;
        private TaskCompletionSource<IntPtr> _hwndReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _disposed;

        public CoreWebView2 CoreWebView2 => _controller?.CoreWebView2;

        public Color DefaultBackgroundColor { get; set; } = Color.FromArgb(255, 9, 12, 17);

        public WebView2Host()
        {
            PropertyChanged += OnHostPropertyChanged;
            LayoutUpdated += (_, _) => UpdateBounds();
        }

        private void OnHostPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsVisibleProperty && _controller != null)
            {
                _controller.IsVisible = IsVisible;
            }
            else if (e.Property == BoundsProperty)
            {
                UpdateBounds();
            }
        }

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            const int WS_CHILD = 0x40000000;
            const int WS_VISIBLE = 0x10000000;
            const int WS_CLIPCHILDREN = 0x02000000;

            _hwnd = CreateWindowEx(
                0,
                "STATIC",
                string.Empty,
                WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
                0, 0, 100, 100,
                parent.Handle,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);

            _hwndReady.TrySetResult(_hwnd);
            return new PlatformHandle(_hwnd, "HWND");
        }

        protected override void DestroyNativeControlCore(IPlatformHandle control)
        {
            DisposeController();
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            base.DestroyNativeControlCore(control);
        }

        public async Task<CoreWebView2> EnsureCoreWebView2Async(CoreWebView2Environment environment)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WebView2Host));
            if (_controller?.CoreWebView2 != null) return _controller.CoreWebView2;

            IntPtr hwnd = _hwnd != IntPtr.Zero ? _hwnd : await _hwndReady.Task;
            if (_disposed || hwnd == IntPtr.Zero)
                throw new OperationCanceledException("WebView2Host was disposed before handle creation.");

            var controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
            if (_disposed || _hwnd == IntPtr.Zero)
            {
                controller.Close();
                throw new OperationCanceledException("WebView2Host was disposed during controller creation.");
            }

            _controller = controller;
            try { _controller.DefaultBackgroundColor = DefaultBackgroundColor; } catch { }
            _controller.IsVisible = IsVisible;
            UpdateBounds();
            return _controller.CoreWebView2;
        }

        private void UpdateBounds()
        {
            if (_controller == null || _hwnd == IntPtr.Zero) return;
            double scale = (VisualRoot as TopLevel)?.RenderScaling ?? 1.0;
            int w = Math.Max(1, (int)Math.Ceiling(Bounds.Width * scale));
            int h = Math.Max(1, (int)Math.Ceiling(Bounds.Height * scale));
            _controller.Bounds = new Rectangle(0, 0, w, h);
        }

        private void DisposeController()
        {
            if (_controller != null)
            {
                try { _controller.Close(); } catch { }
                _controller = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _hwndReady.TrySetCanceled();
            DisposeController();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(
            int dwExStyle,
            string lpClassName,
            string lpWindowName,
            int dwStyle,
            int x, int y, int nWidth, int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hWnd);
    }
}
