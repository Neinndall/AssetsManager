using AssetsManager.Utils;
using Newtonsoft.Json;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public class ExplorerSearchHistoryTests
    {
        [Fact]
        public void RecordSearch_UsesSavedHistoryAndKeepsFiveMostRecentQueries()
        {
            var settings = JsonConvert.DeserializeObject<AppSettings>(
                """{"SearchHistory":["banner","lux","map","skin","audio"]}""");

            Assert.True(settings.RecordSearch("  skin  "));
            Assert.True(settings.RecordSearch("*metadata"));
            Assert.False(settings.RecordSearch("*metadata"));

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
            settings.RecordSearch("assets/maps");

            Assert.False(settings.RecordSearch(query));
            Assert.Equal("assets/maps", Assert.Single(settings.SearchHistory));
        }
    }
}
