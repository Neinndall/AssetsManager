using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Formatting;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Parsers;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Settings;
using AssetsManager.Views.Models.Shared;
using AssetsManager.Views.Models.Wad;
using LeagueToolkit.Hashing;
using Newtonsoft.Json;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Formatting
{
    public sealed class ExportPreferenceTests
    {
        [Fact]
        public void LegacyPreferencesStayIndependentAfterEditingSavingAndResetting()
        {
            var settings = JsonConvert.DeserializeObject<AppSettings>("""{"ImageExportFormat":"Jpeg","AudioExportFormat":"Wav"}""");
            var model = new SettingsModel { Settings = settings };
            Assert.Equal(ImageExportFormat.Original, model.SelectedSmartImageFormat.Value);
            Assert.Equal(DataExportFormat.Original, model.SelectedSmartDataFormat.Value);
            Assert.Equal(SvgExportFormat.Original, model.SelectedSmartSvgFormat.Value);
            Assert.Equal(SvgExportFormat.Original, model.SelectedAutoSvgFormat.Value);
            Assert.Null(model.SelectedAutoWemFormat.Value);
            model.SelectedSmartImageFormat = model.ImageFormatOptions.Single(o => o.Value == ImageExportFormat.Png);
            model.SelectedSmartSvgFormat = model.SvgFormatOptions.Last();
            model.SelectedSmartDataFormat = model.DataFormatOptions.Last();
            model.SelectedAutoSvgFormat = model.SvgFormatOptions.Last();
            model.SelectedAutoWemFormat = model.AudioFormatOptions.Single(o => o.Value == AudioExportFormat.Flac);

            var saved = JsonConvert.DeserializeObject<AppSettings>(JsonConvert.SerializeObject(settings));
            var manual = ExportFormats.ExplorerSmart(saved);
            var automatic = ExportFormats.AutoExtract(saved);
            Assert.Equal(AudioExportFormat.Wav, manual.AudioTarget);
            Assert.Equal(AudioExportFormat.Flac, automatic.AudioTarget);
            Assert.Equal(ImageExportFormat.Jpeg, automatic.Image);
            Assert.Equal(ImageExportFormat.Png, manual.Image);
            Assert.Equal(DataExportFormat.Json, manual.Data);
            Assert.Equal(SvgExportFormat.Png, manual.Svg);
            Assert.Equal(SvgExportFormat.Png, automatic.Svg);
            saved.ResetToDefaults();
            Assert.Equal(default(ExportFormats), ExportFormats.ExplorerSmart(saved));
            Assert.Null(saved.AudioExportFormat);
            Assert.Null(saved.AutoWemExportFormat);
            Assert.Equal(SvgExportFormat.Original, saved.AutoSvgExportFormat);
        }

        [Fact]
        public async Task SmartDefaultsPreserveAllFilesIncludingUnexpandedBanks()
        {
            using var bridge = new AssetsManagerTestBridge();
            var settings = JsonConvert.DeserializeObject<AppSettings>("{}");
            var model = new SettingsModel { Settings = settings };
            Assert.Equal("Original", model.SelectedAudioFormat.Name);
            Assert.Equal(default(ExportFormats), ExportFormats.ExplorerSmart(settings));
            var service = CreateService(bridge, settings);
            string destination = bridge.CreateDirectory("export");
            string[] names = ["voice.wem", "music.ogg", "audio.bnk", "bank.wpk", "intro.webm",
                "image.tex", "icon.dds", "vector.svg", "skin.bin", "script.js"];
            var files = names.Select(name =>
            {
                string path = Path.Combine(bridge.RootPath, name);
                File.WriteAllText(path, name);
                return new FileSystemNodeModel(path);
            }).ToList();
            int total = 0;
            service.SavingStarted += count => total = count;
            await service.SaveNodesAsync(files, destination, null, bridge.RootPath, CancellationToken.None,
                preserveFolderStructure: false);
            Assert.Equal(names.Length, total);
            foreach (string name in names)
                Assert.Equal(name, File.ReadAllText(Path.Combine(destination, name)));
        }

        [Theory]
        [InlineData("sound.WEM", true)]
        [InlineData("sound.bnk", false)]
        [InlineData("sound.WPK", false)]
        [InlineData("sound.ogg", false)]
        [InlineData("movie.webm", false)]
        [InlineData("icon.svg", false)]
        [InlineData("icon.tex", true)]
        [InlineData("icon.dds", true)]
        [InlineData("data.bin", true)]
        public void AutomaticConversionOnlyAppliesToSelectedTypes(string name, bool convert)
        {
            using var bridge = new AssetsManagerTestBridge();
            var settings = new AppSettings { VideoExportFormat = VideoExportFormat.Mp4 };
            var service = CreateService(bridge, settings);
            var diff = NewFile(name);
            Assert.Equal(WadExportMode.Original, service.GetModeFromSettings(diff));
            settings.AutoWemExportFormat = AudioExportFormat.Ogg;
            settings.ImageExportFormat = ImageExportFormat.Jpeg;
            settings.DataExportFormat = DataExportFormat.Json;
            Assert.Equal(convert ? WadExportMode.Smart : WadExportMode.Original, service.GetModeFromSettings(diff));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ComparisonUsesIndependentSvgTargetsAndPreservesBanks(bool autoPng)
        {
            using var bridge = new AssetsManagerTestBridge();
            const string svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 10"><rect width="10" height="10"/></svg>""";
            bridge.BakeWad(bridge.RootPath, "test.wad.client", ("icon.svg", svg), ("one.bnk", "bank"), ("two.wpk", "pack"));
            var service = CreateService(bridge, new AppSettings
            {
                AutoWemExportFormat = AudioExportFormat.Wav,
                SmartSvgExportFormat = autoPng ? SvgExportFormat.Original : SvgExportFormat.Png,
                AutoSvgExportFormat = autoPng ? SvgExportFormat.Png : SvgExportFormat.Original
            });
            var icon = NewFile("icon.svg");
            var results = await service.ExtractNewFilesFromComparisonAsync(
                [icon, NewFile("one.bnk"), NewFile("two.wpk"), new() { Type = ChunkDiffType.Modified }],
                bridge.RootPath, CancellationToken.None);
            Assert.Equal(3, results.Count);
            Assert.All(results, item => Assert.True(item.Success, item.ErrorMessage));
            Assert.Equal("bank", File.ReadAllText(Path.Combine(results[1].OutputPath, "one.bnk")));
            Assert.Equal("pack", File.ReadAllText(Path.Combine(results[2].OutputPath, "two.wpk")));
            var manual = Assert.Single(await service.ExtractSmartAsync([icon], null, bridge.RootPath, CancellationToken.None));
            Assert.True(manual.Success, manual.ErrorMessage);
            string pngPath = Path.Combine(autoPng ? results[0].OutputPath : manual.OutputPath, "icon.png");
            string svgPath = Path.Combine(autoPng ? manual.OutputPath : results[0].OutputPath, "icon.svg");
            Assert.Equal(svg, File.ReadAllText(svgPath));
            using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(pngPath);
            Assert.Equal((20, 10), (image.Width, image.Height));
            Assert.Equal(0, image[19, 0].A);
        }

        private static SerializableChunkDiff NewFile(string path) => new()
        {
            Type = ChunkDiffType.New, NewPath = path, NewPathHash = XxHash64Ext.Hash(path), SourceWadFile = "test.wad.client"
        };

        private static ExtractionService CreateService(AssetsManagerTestBridge bridge, AppSettings settings)
        {
            var loader = new WadNodeLoaderService(new HashResolverService(bridge.Directories, bridge.LogService), bridge.LogService);
            var provider = new WadContentProvider(bridge.LogService, loader, bridge.Directories, new SvgParser());
            var exporter = new AssetExportService(bridge.LogService, provider, loader, bridge.Directories, null, null, null, null);
            return new ExtractionService(settings, bridge.LogService, bridge.Directories, exporter);
        }
    }
}
