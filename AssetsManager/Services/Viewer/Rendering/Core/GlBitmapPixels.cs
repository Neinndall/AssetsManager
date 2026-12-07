using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AssetsManager.Services.Viewer.Rendering.Core
{
    /// <summary>Tightly packed BGRA8 pixels of a decoded bitmap, ready for a GL upload.</summary>
    internal static class GlBitmapPixels
    {
        internal static (int Width, int Height, byte[] Pixels) ToBgra32(Bitmap source)
        {
            ArgumentNullException.ThrowIfNull(source);

            int width = source.PixelSize.Width;
            int height = source.PixelSize.Height;
            int stride = checked(width * 4);
            byte[] pixels = new byte[checked(height * stride)];

            if (source is WriteableBitmap wb && wb.Format == PixelFormat.Bgra8888)
            {
                using var fb = wb.Lock();
                if (fb.RowBytes == stride)
                {
                    Marshal.Copy(fb.Address, pixels, 0, pixels.Length);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(fb.Address, y * fb.RowBytes), pixels, y * stride, stride);
                    }
                }
                return (width, height, pixels);
            }

            using var ms = new MemoryStream();
            source.Save(ms);
            ms.Position = 0;
            using var image = Image.Load<Bgra32>(ms);
            image.CopyPixelDataTo(pixels);
            return (image.Width, image.Height, pixels);
        }
    }
}
