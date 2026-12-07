using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Silk.NET.OpenGL;

namespace AssetsManager.Utils.Viewport
{
    /// <summary>
    /// Avalonia OpenGlControlBase host backed by Silk.NET.OpenGL, providing the
    /// exact Ready / Render / Deinit lifecycle expected by 3D Studio and SKN Diff.
    /// </summary>
    public sealed class AvaloniaGlViewportControl : OpenGlControlBase
    {
        private GL _gl;
        private readonly Stopwatch _frameTimer = new();
        private TimeSpan _lastFrameTime;

        public GL Gl => _gl;
        public int CurrentFramebuffer { get; private set; }
        public int PixelWidth { get; private set; }
        public int PixelHeight { get; private set; }

        public event Action<GL> GlReady;
        public event Action<GL, int, TimeSpan> GlRender;
        public event Action<GL> GlDeinit;

        protected override void OnOpenGlInit(GlInterface gl)
        {
            base.OnOpenGlInit(gl);
            _gl = GL.GetApi(gl.GetProcAddress);
            _frameTimer.Restart();
            _lastFrameTime = TimeSpan.Zero;
            try
            {
                GlReady?.Invoke(_gl);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AvaloniaGlViewportControl] GlReady failed: {ex}");
            }
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb)
        {
            if (_gl == null) return;

            CurrentFramebuffer = fb;
            double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            PixelWidth = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
            PixelHeight = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));

            var now = _frameTimer.Elapsed;
            var delta = now - _lastFrameTime;
            _lastFrameTime = now;

            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            _gl.Viewport(0, 0, (uint)PixelWidth, (uint)PixelHeight);

            try
            {
                GlRender?.Invoke(_gl, fb, delta);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AvaloniaGlViewportControl] GlRender failed: {ex}");
            }
        }

        protected override void OnOpenGlDeinit(GlInterface gl)
        {
            if (_gl != null)
            {
                try { GlDeinit?.Invoke(_gl); } catch { }
                _gl.Dispose();
                _gl = null;
            }
            base.OnOpenGlDeinit(gl);
        }

        public void RequestRender() => RequestNextFrameRendering();
    }
}
