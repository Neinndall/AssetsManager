using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace AssetsManager.Services.Parsers
{
    internal sealed class SvgPreviewImage : IImage
    {
        private readonly SKPicture _picture;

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

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
            if (sourceRect.Width <= 0 || sourceRect.Height <= 0 ||
                destRect.Width <= 0 || destRect.Height <= 0)
                return;

            context.Custom(new SvgDrawOperation(_picture, sourceRect, destRect));
        }

        public Bitmap ToBitmap(int maxDimension = 0) => SvgParser.Rasterize(_picture, maxDimension);

        private sealed class SvgDrawOperation(SKPicture picture, Rect sourceRect, Rect destRect) : ICustomDrawOperation
        {
            private readonly SKPicture _picture = picture;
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

            public void Dispose() { }
        }
    }
}
