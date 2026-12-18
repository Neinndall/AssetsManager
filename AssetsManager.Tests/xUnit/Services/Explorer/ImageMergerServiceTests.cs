using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AssetsManager.Services.Explorer;
using AssetsManager.Views.Models.Dialogs;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public sealed class ImageMergerServiceTests
    {
        [Theory]
        [InlineData("icon.tex", true)]
        [InlineData("ICON.TEX", true)]
        [InlineData("texture.dds", true)]
        [InlineData("TEXTURE.DDS", true)]
        [InlineData("image.png", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsRiotTexturePathMatchesTexAndDdsCaseInsensitively(string path, bool expected)
        {
            Assert.Equal(expected, ImageMergerService.IsRiotTexturePath(path));
        }

        [Fact]
        public async Task ConcurrentRenderRequestsLeaveTheLatestPreviewReadyToExport()
        {
            var service = new ImageMergerService(null, null, null);
            var bitmap = AvaloniaTestBitmapHelpers.CreateBgra32Bitmap(4, 4, new byte[4 * 4 * 4], 4 * 4);
            bitmap.Freeze();

            service.Items.Add(new ImageMergerItem
            {
                Name = "sample.png",
                Path = "sample.png",
                Image = bitmap
            });

            var model = new ImageMergerModel(service.Items) { Columns = 1, Margin = 0 };
            const int lastColumnCount = 30;
            var tasks = Enumerable.Range(1, lastColumnCount)
                .Select(columns =>
                {
                    model.Columns = columns;
                    return service.RenderMergedImageAsync(model);
                })
                .ToArray();

            await Task.WhenAll(tasks);

            Assert.NotNull(model.PreviewImage);
            Assert.Equal(lastColumnCount * bitmap.PixelSize.Width, model.PreviewImage.PixelSize.Width);
            Assert.False(model.IsProcessing);
            Assert.True(model.CanExport);
        }

        [Fact]
        public void ImageMergerModelTracksHasItemsAndCanExportState()
        {
            var service = new ImageMergerService(null, null, null);
            var model = new ImageMergerModel(service.Items);
            Assert.False(model.HasItems);
            Assert.False(model.CanExport);

            var bitmap = AvaloniaTestBitmapHelpers.CreateBgra32Bitmap(2, 2, new byte[16], 8);
            bitmap.Freeze();

            service.Items.Add(new ImageMergerItem { Name = "a.png", Path = "a.png", Image = bitmap });
            Assert.True(model.HasItems);
            Assert.False(model.CanExport);

            model.PreviewImage = bitmap;
            Assert.True(model.CanExport);

            model.IsProcessing = true;
            Assert.False(model.CanExport);

            model.IsProcessing = false;
            Assert.True(model.CanExport);
        }
    }
}
