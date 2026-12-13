using AssetsManager.Utils;
using AssetsManager.Views.Controls.Explorer;
using Newtonsoft.Json;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public class ExplorerSearchHistoryTests
    {
        [Fact]
        public void AddSearchToHistory_UsesSavedHistoryAndKeepsFiveMostRecentQueries()
        {
            var settings = JsonConvert.DeserializeObject<AppSettings>(
                """{"SearchHistory":["banner","lux","map","skin","audio"]}""");

            Assert.True(FileExplorerControl.AddSearchToHistory(settings, "  skin  "));
            Assert.True(FileExplorerControl.AddSearchToHistory(settings, "*metadata"));
            Assert.False(FileExplorerControl.AddSearchToHistory(settings, "*METADATA"));

            var restored = JsonConvert.DeserializeObject<AppSettings>(JsonConvert.SerializeObject(settings));
            Assert.Equal(new[] { "*metadata", "skin", "banner", "lux", "map" }, restored.SearchHistory);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void ClearingFilter_DoesNotChangeHistory(string query)
        {
            var settings = new AppSettings();
            FileExplorerControl.AddSearchToHistory(settings, "assets/maps");

            Assert.False(FileExplorerControl.AddSearchToHistory(settings, query));
            Assert.Equal("assets/maps", Assert.Single(settings.SearchHistory));
        }
    }
}
