using System;
using System.Threading;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace AssetsManager.Services.Parsers
{
    internal sealed class SvgPreviewImage : IImage, IDisposable
    {
        private readonly SKPicture _picture;
        private int _references = 1;
        private bool _disposed;

        public SvgPreviewImage(SKPicture picture)
        {
            var bounds = picture.CullRect;
            Size = new Size(bounds.Width, bounds.Height);

            // The recorded picture retains the drawing after the parser disposes its SVG document.
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(bounds).DrawPicture(picture);
            _picture = recorder.EndRecording();
        }

        public Size Size { get; }

        // Avalonia can retain a draw operation after the UI has replaced the image.
        internal IDisposable Retain()
        {
            lock (_picture)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ++_references;
                return new PictureLease(this);
            }
        }

        private sealed class PictureLease(SvgPreviewImage owner) : IDisposable
        {
            private SvgPreviewImage _owner = owner;
            public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
        }

        private void Release()
        {
            lock (_picture)
            {
                if (--_references == 0) _picture.Dispose();
            }
        }

        public void Dispose()
        {
            lock (_picture)
            {
                if (_disposed) return;
                _disposed = true;
                Release();
            }
        }

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
            if (sourceRect.Width <= 0 || sourceRect.Height <= 0 ||
                destRect.Width <= 0 || destRect.Height <= 0)
                return;

            context.Custom(new SvgDrawOperation(this, sourceRect, destRect));
        }

        public Bitmap ToBitmap(int maxDimension = 0) => SvgParser.Rasterize(_picture, maxDimension);

        private sealed class SvgDrawOperation(SvgPreviewImage image, Rect sourceRect, Rect destRect) : ICustomDrawOperation
        {
            private readonly IDisposable _lease = image.Retain();
            private readonly SKPicture _picture = image._picture;
            private readonly Rect _sourceRect = sourceRect;

            public Rect Bounds { get; } = destRect;

            public void Render(ImmediateDrawingContext context)
            {
                if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature)
                    return;

                using var lease = feature.Lease();
                var canvas = lease.SkCanvas;
                var pictureBounds = _picture.CullRect;
                using var restore = new SKAutoCanvasRestore(canvas, true);
                canvas.ClipRect(new SKRect((float)Bounds.X, (float)Bounds.Y, (float)Bounds.Right, (float)Bounds.Bottom));
                canvas.Translate((float)Bounds.X, (float)Bounds.Y);
                canvas.Scale((float)(Bounds.Width / _sourceRect.Width), (float)(Bounds.Height / _sourceRect.Height));
                canvas.Translate(-pictureBounds.Left - (float)_sourceRect.X, -pictureBounds.Top - (float)_sourceRect.Y);
                canvas.DrawPicture(_picture);
            }

            public bool HitTest(Point point) => Bounds.Contains(point);

            public bool Equals(ICustomDrawOperation other) =>
                other is SvgDrawOperation operation && _picture == operation._picture &&
                _sourceRect == operation._sourceRect && Bounds == operation.Bounds;

            public void Dispose() => _lease.Dispose();
        }
    }
}
