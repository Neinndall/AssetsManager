using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AssetsManager.Services.Monitor;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Views.Models.Versions;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor
{
    public sealed class VersionServiceTests
    {
        [Theory]
        [InlineData("tr-TR")]
        [InlineData("es-ES")]
        public async Task ManifestsSortNewestFirstRegardlessOfDateSeparator(string culture)
        {
            using var bridge = new AssetsManagerTestBridge();
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                foreach (string category in new[] { "league-client", "lol-game-client", "tft-pbe" })
                {
                    Directory.CreateDirectory(Path.Combine(bridge.Directories.VersionsPath, category));
                    foreach (int day in new[] { 8, 15 })
                    {
                        string path = Path.Combine(bridge.Directories.VersionsPath, category, $"17.1.{day:D2}.txt");
                        File.WriteAllText(path, "manifest");
                        File.SetCreationTime(path, new DateTime(2026, 12, day, 12, 0, 0));
                    }
                }

                var service = new VersionService(bridge.LogService, null, bridge.Directories, null, null, null);
                var model = new ManageVersions(service, bridge.LogService);
                await model.LoadVersionFilesAsync();
                foreach (var page in new[] { model.LeagueClientPaginator, model.LoLGameClientPaginator, model.TftPbePaginator })
                    Assert.Equal("17.1.15.txt", page.PagedItems.First().FileName);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        public async Task DeleteVersionFilesDeletesOnlyMatchingCategoryWhenFilenamesCollide()
        {
            using var bridge = new AssetsManagerTestBridge();
            string leagueDir = Path.Combine(bridge.Directories.VersionsPath, "PBE1", "windows", "league-client");
            string gameDir = Path.Combine(bridge.Directories.VersionsPath, "PBE1", "windows", "lol-game-client");
            Directory.CreateDirectory(leagueDir);
            Directory.CreateDirectory(gameDir);

            string leagueFile = Path.Combine(leagueDir, "26.15.1.txt");
            string gameFile = Path.Combine(gameDir, "26.15.1.txt");
            File.WriteAllText(leagueFile, "league-manifest");
            File.WriteAllText(gameFile, "game-manifest");

            var service = new VersionService(bridge.LogService, null, bridge.Directories, null, null, null);
            var loaded = await service.GetVersionFilesAsync();
            var gameEntry = loaded.Single(f => f.Category == "lol-game-client");

            Assert.Equal(gameFile, gameEntry.FilePath);

            bool deleted = service.DeleteVersionFiles(new[] { gameEntry });

            Assert.True(deleted);
            Assert.False(File.Exists(gameFile));
            Assert.True(File.Exists(leagueFile));

            // Also verify fallback by Category when FilePath is not populated
            File.WriteAllText(gameFile, "game-manifest-2");
            bool deletedByCategory = service.DeleteVersionFiles(new[]
            {
                new VersionFileInfo { FileName = "26.15.1.txt", Category = "lol-game-client" }
            });

            Assert.True(deletedByCategory);
            Assert.False(File.Exists(gameFile));
            Assert.True(File.Exists(leagueFile));
        }

        [Fact]
        public async Task GetVersionFilesLoadsTftPbeCategoryIndependently()
        {
            using var bridge = new AssetsManagerTestBridge();
            string tftDir = Path.Combine(bridge.Directories.VersionsPath, "PBE1", "windows", "tft-pbe");
            Directory.CreateDirectory(tftDir);

            string tftFile = Path.Combine(tftDir, "rls-19.2.0.6133309.Set19.Shipping.pbe.txt");
            string manifestUrl = "https://teamfighttactics.secure.dyn.riotcdn.net/channels/public/releases/04445F7BCBB053BD.manifest";
            File.WriteAllText(tftFile, manifestUrl);

            var service = new VersionService(bridge.LogService, null, bridge.Directories, null, null, null);
            var loaded = await service.GetVersionFilesAsync();
            var tftEntry = Assert.Single(loaded, f => f.Category == "tft-pbe");

            Assert.Equal("rls-19.2.0.6133309.Set19.Shipping.pbe.txt", tftEntry.FileName);
            Assert.Equal(manifestUrl, tftEntry.Content);
            Assert.Equal(tftFile, tftEntry.FilePath);
        }
    }
}
