using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;
using Xunit;

namespace AssetsManager.Tests.xUnit.Utils
{
    public sealed class AppSettingsResetTests
    {
        [Fact]
        public void ResetToDefaultsClearsAllGameDirectories()
        {
            var settings = AppSettings.GetDefaultSettings();
            settings.LolPbeDirectory = @"C:\Games\PBE";
            settings.LolLiveDirectory = @"C:\Games\LIVE";
            settings.TftPbeDirectory = @"C:\Games\TFT";

            settings.ResetToDefaults();

            Assert.Null(settings.LolPbeDirectory);
            Assert.Null(settings.LolLiveDirectory);
            Assert.Null(settings.TftPbeDirectory);
        }

        [Fact]
        public void ResetToDefaultsRestoresDataExportFormatAndAssetTrackerFrequency()
        {
            var settings = AppSettings.GetDefaultSettings();
            var defaultDataFormat = settings.DataExportFormat;
            var defaultFrequency = settings.AssetTrackerFrequency;

            settings.DataExportFormat = defaultDataFormat == DataExportFormat.Json
                ? DataExportFormat.Original
                : DataExportFormat.Json;
            settings.AssetTrackerFrequency = 5;

            settings.ResetToDefaults();

            Assert.Equal(defaultDataFormat, settings.DataExportFormat);
            Assert.Equal(defaultFrequency, settings.AssetTrackerFrequency);
            Assert.Equal(60, settings.AssetTrackerFrequency);
        }
    }
}
