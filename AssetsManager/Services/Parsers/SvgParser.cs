using System;
using System.IO;
using System.Xml;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Svg;
using Svg.Skia;

namespace AssetsManager.Services.Parsers
{
    public class SvgParser
    {
        private const int MaxBitmapDimension = 4096;

        static SvgParser()
        {
            // Previews render the asset's bytes in isolation from the local filesystem and network.
            SvgDocument.ResolveExternalImages = ExternalType.None;
            SvgDocument.ResolveExternalElements = ExternalType.None;
            SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
        }

        public Bitmap LoadSvg(byte[] data, int maxDimension = 0)
        {
            if (data == null || data.Length == 0) return null;

            using var stream = new MemoryStream(data, writable: false);
            using var svg = new SKSvg();
            SKPicture picture;
            try
            {
                picture = svg.Load(stream);
            }
            catch (XmlException)
            {
                return null;
            }

            if (picture == null) return null;

            var bounds = picture.CullRect;
            if (!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) ||
                bounds.Width <= 0 || bounds.Height <= 0)
                return null;

            int limit = maxDimension > 0 ? Math.Min(maxDimension, MaxBitmapDimension) : MaxBitmapDimension;
            float scale = Math.Min(1f, limit / Math.Max(bounds.Width, bounds.Height));
            int width = Math.Clamp((int)MathF.Ceiling(bounds.Width * scale), 1, limit);
            int height = Math.Clamp((int)MathF.Ceiling(bounds.Height * scale), 1, limit);
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var pixels = new SKBitmap(info);
            using (var canvas = new SKCanvas(pixels))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Scale(scale);
                canvas.Translate(-bounds.Left, -bounds.Top);
                canvas.DrawPicture(picture);
            }

            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.GetPixels(),
                new PixelSize(width, height), new Vector(96, 96), pixels.RowBytes);
        }
    }
}
