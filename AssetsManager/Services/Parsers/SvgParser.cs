using Avalonia.Media;

namespace AssetsManager.Services.Parsers
{
    public class SvgParser
    {
        /// <summary>
        /// Converts SVG bytes into an Avalonia IImage (full Skia SVG renderer wired in Phase 6).
        /// </summary>
        public IImage LoadSvg(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            return null;
        }
    }
}
