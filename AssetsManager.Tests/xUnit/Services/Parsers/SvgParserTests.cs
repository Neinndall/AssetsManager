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
    }
}
