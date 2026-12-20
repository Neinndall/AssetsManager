using System.Text;
using System.Threading.Tasks;
using Avalonia;
using AssetsManager.Services.Parsers;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Parsers
{
    public sealed class SvgParserTests
    {
        [Theory]
        [InlineData(0, 40, 20)]
        [InlineData(10, 10, 5)]
        [InlineData(80, 80, 40)]
        public async Task LoadSvgRendersViewBoxAndPreservesTransparency(int maxDimension, int width, int height)
        {
            const string markup = """
                <svg xmlns="http://www.w3.org/2000/svg" viewBox="10 20 40 20">
                  <rect x="10" y="20" width="20" height="20" fill="#ff0000"/>
                </svg>
                """;
            var parser = new SvgParser();

            using var bitmap = await Task.Run(() => parser.LoadSvg(Encoding.UTF8.GetBytes(markup), maxDimension));

            Assert.NotNull(bitmap);
            Assert.Equal(new PixelSize(width, height), bitmap.PixelSize);
            byte[] pixels = bitmap.ReadBgra32Pixels();
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[..4]);
            Assert.Equal((byte)0, pixels[(width - 1) * 4 + 3]);
        }

        [Theory]
        [InlineData("")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect")]
        public void LoadSvgRejectsInvalidInput(string markup)
        {
            Assert.Null(new SvgParser().LoadSvg(Encoding.UTF8.GetBytes(markup)));
        }

        [Fact]
        public void LoadSvgRendersText()
        {
            const string markup = """
                <svg xmlns="http://www.w3.org/2000/svg" width="64" height="32">
                  <text x="4" y="24" font-size="20" font-family="Arial" fill="#ffffff">SVG</text>
                </svg>
                """;

            using var bitmap = new SvgParser().LoadSvg(Encoding.UTF8.GetBytes(markup));

            Assert.NotNull(bitmap);
            Assert.Contains(bitmap.ReadBgra32Pixels(), channel => channel > 0);
        }

        [Fact]
        public void ExportCanFinishAfterPreviewIsReplaced()
        {
            using var image = new SvgParser().LoadSvgPreview(Encoding.UTF8.GetBytes(
                """<svg xmlns="http://www.w3.org/2000/svg" width="32" height="16"><rect width="32" height="16"/></svg>"""));
            using var lease = image.Retain();
            image.Dispose();
            using var bitmap = image.ToBitmap();
            Assert.Equal(new PixelSize(32, 16), bitmap.PixelSize);
            Assert.Throws<System.ObjectDisposedException>(() => image.Retain());
        }

        [Theory]
        [InlineData(160)]
        [InlineData(640)]
        public void SvgPreviewDrawsSharpEdgesWhenEnlargingSmallIcons(int size)
        {
            const string markup = """
                <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                  <rect x="7.25" width="8.75" height="16" fill="red"/>
                </svg>
                """;
            using var image = new SvgParser().LoadSvgPreview(Encoding.UTF8.GetBytes(markup));
            Assert.NotNull(image);

            using var target = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            using (var context = target.CreateDrawingContext())
                image.Draw(context, new Rect(image.Size), new Rect(0, 0, size, size));

            byte[] pixels = target.ReadBgra32Pixels();
            int row = size / 2 * size * 4;
            int edge = (int)(7.25 * size / 16);
            Assert.Equal((byte)0, pixels[row + (edge - 2) * 4 + 3]);
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[(row + (edge + 1) * 4)..][..4]);
        }
    }
}
