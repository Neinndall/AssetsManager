using AssetsManager.Views.Controls.Monitor;
using AssetsManager.Views.Models.Monitor;
using Xunit;

namespace AssetsManager.Tests.xUnit.Views
{
    public sealed class SalesFilterTests
    {
        [Fact]
        public void IsActiveRpSkinSaleAcceptsDiscountedRpSkin()
        {
            var item = new CatalogItem
            {
                InventoryType = "CHAMPION_SKIN",
                SubInventoryType = null,
                Rp = 1350,
                Sale = new SaleInfo { Rp = 975, PercentOff = 27 }
            };

            Assert.True(ApiControl.IsActiveRpSkinSale(item));
        }

        [Fact]
        public void IsActiveRpSkinSaleExcludesBlueEssenceEmporiumZeroRpSkin()
        {
            var urfwick = new CatalogItem
            {
                InventoryType = "CHAMPION_SKIN",
                SubInventoryType = null,
                Rp = null,
                Ip = 150000,
                Sale = new SaleInfo { Rp = 0, PercentOff = 0 }
            };

            Assert.False(ApiControl.IsActiveRpSkinSale(urfwick));
        }

        [Fact]
        public void IsActiveRpSkinSaleExcludesRecolorsAndZeroPercentSales()
        {
            var chroma = new CatalogItem
            {
                InventoryType = "CHAMPION_SKIN",
                SubInventoryType = "RECOLOR",
                Rp = 290,
                Sale = new SaleInfo { Rp = 195, PercentOff = 33 }
            };

            var zeroDiscount = new CatalogItem
            {
                InventoryType = "CHAMPION_SKIN",
                Rp = 1350,
                Sale = new SaleInfo { Rp = 1350, PercentOff = 0 }
            };

            Assert.False(ApiControl.IsActiveRpSkinSale(chroma));
            Assert.False(ApiControl.IsActiveRpSkinSale(zeroDiscount));
            Assert.False(ApiControl.IsActiveRpSkinSale(null));
        }
    }
}
