using System;
using System.IO;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AssetsManager.Utils;

namespace AssetsManager.Tests.Diagnostics.Viewer
{
    /// <summary>
    /// Writes the top mip of a TEX/DDS as PNG, plus its alpha channel as a grey image. A path that is not a file on disk is
    /// read from the installed WADs as a game asset path.
    /// </summary>
    internal static class TextureToPngDiagnostic
    {
        internal static void Run(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("Usage: tex-to-png <texture|game asset path> <output.png>");
                return;
            }

            using Stream stream = File.Exists(args[0]) ? File.OpenRead(args[0]) : OpenInstalled(args[0]);
            if (stream == null)
            {
                Console.WriteLine($"[Texture] {args[0]} is neither a file nor an installed asset.");
                return;
            }
            Bitmap image = TextureUtils.LoadViewerTexture(stream, Path.GetExtension(args[0]));
            Bitmap bgra = true
                ? image
                : image;

            int stride = bgra.PixelSize.Width * 4;
            byte[] pixels = new byte[stride * bgra.PixelSize.Height];
            bgra.CopyPixels(pixels, stride, 0);
            byte[] alpha = new byte[pixels.Length];
            int transparent = 0;
            for (int at = 0; at < pixels.Length; at += 4)
            {
                byte a = pixels[at + 3];
                alpha[at] = alpha[at + 1] = alpha[at + 2] = a;
                alpha[at + 3] = 255;
                if (a < 128) transparent++;
            }

            Save(bgra, args[1]);
            Save(AvaloniaTestBitmapHelpers.CreateBgra32Bitmap(bgra.PixelSize.Width, bgra.PixelSize.Height, alpha, stride),
                Path.ChangeExtension(args[1], ".alpha.png"));
            Console.WriteLine(
                $"[Texture] {bgra.PixelSize.Width}x{bgra.PixelSize.Height} source={image.Format} " +
                $"alphaBelowHalf={transparent * 100.0 / (pixels.Length / 4):0.#}%");
        }

        private static Stream OpenInstalled(string assetPath)
        {
            ulong hash = LeagueToolkit.Hashing.XxHash64Ext.Hash(assetPath.Replace('\\', '/').ToLowerInvariant());
            string final = Path.Combine(AssetsManager.Tests.Support.InstalledSkins.FindInstall(), @"Game\DATA\FINAL");
            foreach (string wadPath in Directory.GetFiles(final, "*.wad.client", SearchOption.AllDirectories))
            {
                using var wad = new LeagueToolkit.Core.Wad.WadFile(wadPath);
                if (!wad.Chunks.ContainsKey(hash)) continue;
                using var data = wad.LoadChunkDecompressed(hash);
                return new MemoryStream(data.Span.ToArray(), writable: false);
            }
            return null;
        }

        private static void Save(Bitmap bitmap, string path)
        {
            bitmap.SavePng(path);
        }
    }
}
