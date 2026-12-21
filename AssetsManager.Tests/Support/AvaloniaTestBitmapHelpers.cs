global using Avalonia.Media.Imaging;
global using AssetsManager.Tests.Support;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AssetsManager.Services.Viewer.Rendering.Core;

namespace Avalonia.Media.Imaging
{
    internal static class AvaloniaTestBitmapExtensions
    {
        public static void CopyPixels(this Bitmap bitmap, byte[] destination, int stride, int offset)
        {
            var (w, h, pixels) = GlBitmapPixels.ToBgra32(bitmap);
            int srcStride = w * 4;
            if (stride == srcStride && offset == 0)
            {
                Buffer.BlockCopy(pixels, 0, destination, 0, Math.Min(pixels.Length, destination.Length));
                return;
            }
            for (int y = 0; y < h; y++)
            {
                int dstOff = offset + y * stride;
                int count = Math.Min(srcStride, Math.Max(0, destination.Length - dstOff));
                if (count > 0) Buffer.BlockCopy(pixels, y * srcStride, destination, dstOff, count);
            }
        }

        public static void CopyPixels(this Bitmap bitmap, PixelRect rect, byte[] destination, int stride, int offset)
        {
            var (w, _, pixels) = GlBitmapPixels.ToBgra32(bitmap);
            int srcStride = w * 4;
            for (int y = 0; y < rect.Height; y++)
            {
                int srcOff = (rect.Y + y) * srcStride + rect.X * 4;
                int dstOff = offset + y * stride;
                int count = Math.Min(rect.Width * 4, Math.Max(0, destination.Length - dstOff));
                if (count > 0 && srcOff >= 0 && srcOff + count <= pixels.Length)
                    Buffer.BlockCopy(pixels, srcOff, destination, dstOff, count);
            }
        }

        public static void Freeze(this Bitmap bitmap) { }
    }
}

namespace AssetsManager.Tests.Support
{
    internal static class AvaloniaTestBitmapHelpers
    {
        [ModuleInitializer]
        internal static void InitializeAvaloniaForTests()
        {
            if (Assembly.GetEntryAssembly() == typeof(AvaloniaTestBitmapHelpers).Assembly)
            {
                ConfigureAvalonia();
            }
        }

        internal static void ConfigureAvalonia() =>
            AppBuilder.Configure<Application>()
                .UsePlatformDetect()
                .SetupWithoutStarting();

        public static WriteableBitmap CreateBgra32Bitmap(int width, int height, byte[] bgraPixels, int stride = 0)
        {
            if (stride <= 0) stride = width * 4;
            var wb = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var fb = wb.Lock();
            int copyBytes = Math.Min(bgraPixels.Length, fb.RowBytes * height);
            if (stride == fb.RowBytes)
            {
                Marshal.Copy(bgraPixels, 0, fb.Address, copyBytes);
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(bgraPixels, y * stride, IntPtr.Add(fb.Address, y * fb.RowBytes), Math.Min(stride, fb.RowBytes));
                }
            }
            return wb;
        }

        public static byte[] ReadBgra32Pixels(this Bitmap bitmap)
            => GlBitmapPixels.ToBgra32(bitmap).Pixels;

        public static void SavePng(this Bitmap bitmap, string path)
        {
            using var fs = File.Create(path);
            bitmap.Save(fs);
        }
    }
}
