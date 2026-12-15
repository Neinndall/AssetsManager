using System;
using System.IO;
using System.Xml.Linq;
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

        [Fact]
        public void OffScreenPngExportTemplatesUseVectorPathsInsteadOfMaterialIcon()
        {
            string dir = AppContext.BaseDirectory;
            string xamlPath = null;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "AssetsManager", "Views", "Controls", "Monitor", "ApiControl.axaml");
                if (File.Exists(candidate)) { xamlPath = candidate; break; }
                dir = Path.GetDirectoryName(dir);
            }

            Assert.NotNull(xamlPath);
            var doc = XDocument.Load(xamlPath);
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

            foreach (string key in new[] { "SalesCardExportTemplate", "MythicCardExportTemplate", "PassCardExportTemplate" })
            {
                XElement template = null;
                foreach (var el in doc.Descendants())
                {
                    if (el.Name.LocalName == "DataTemplate" && el.Attribute(x + "Key")?.Value == key)
                    {
                        template = el;
                        break;
                    }
                }

                Assert.NotNull(template);
                Assert.DoesNotContain(template.Descendants(), d => d.Name.LocalName == "MaterialIcon");
                Assert.Contains(template.Descendants(), d => d.Name.LocalName == "Path");
            }
        }
    }
}
