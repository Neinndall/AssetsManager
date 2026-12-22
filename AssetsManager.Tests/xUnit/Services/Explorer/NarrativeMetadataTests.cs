using System.IO;
using System.Threading.Tasks;
using AssetsManager.Services.Explorer;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;
using Xunit;
using Catalog = AssetsManager.Utils.RiotCatalogDefinitions;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public sealed class NarrativeMetadataTests
    {
        private const string Finishers = "assets/loadouts/nexusfinishers/aspectsfinisher/";
        private const string Prefix = "plugins/rcp-be-lol-game-data/global/default/";

        [Theory]
        [InlineData("v1/profile-icons/1.jpg", "Summoner Icon", "Icon reward")]
        [InlineData("assets/loadouts/summoneremotes/2.png", "Happy Emote", "Emote reward")]
        [InlineData("content/src/leagueclient/wardskinimages/3.png", "Cactus Ward", "Ward reward")]
        [InlineData("assets/loot/companions/umbra/4.tex", "Chaos Umbra", "Loot reward")]
        [InlineData(Finishers + "icon.png", "Twilight Surge", "Mythic Shop")]
        [InlineData(Finishers + "splash.png", "Twilight Surge", "Mythic Shop")]
        public async Task PreviewAndMetadataSearchUseTheSameOfficialText(string path, string title, string description)
        {
            using var bridge = new AssetsManagerTestBridge();
            var wad = BakeCatalogs(bridge, bridge.RootPath);
            var image = new FileSystemNodeModel(Path.GetFileName(path), false, Prefix + path, wad);
            var service = CreateService(bridge);
            var search = new WadSearchBoxService(service, bridge.LogService);
            await service.PreloadMetadataAsync(image);
            Assert.True(search.MatchesMetadata(image, new[] { title.ToUpperInvariant(), description.ToLowerInvariant() }));
            Assert.False(search.MatchesMetadata(image, new[] { title, "absent" }));

            var details = await CreateService(bridge).GetMetadataAsync(image);
            Assert.NotNull(details);
            Assert.Equal(title, details.Title);
            Assert.Equal(description, details.Description);
        }

        [Fact]
        public async Task CatalogsFromPluginsResolveLootInGameWhenGameIsFirst()
        {
            using var bridge = new AssetsManagerTestBridge();
            var game = new FileSystemNodeModel(bridge.CreateDirectory("Game"));
            var plugins = new FileSystemNodeModel(bridge.CreateDirectory("Plugins"));
            var data = new FileSystemNodeModel(Directory.CreateDirectory(Path.Combine(plugins.VirtualPath, "rcp-be-lol-game-data")).FullName);
            plugins.Children.Add(data);
            var wad = new FileSystemNodeModel(BakeCatalogs(bridge, data.VirtualPath));
            data.Children.Add(wad);
            var catalogRoot = new FileSystemNodeModel("plugins", true, "plugins", wad.VirtualPath);
            wad.Children.Add(catalogRoot);
            var gameWad = bridge.BakeWad(game.VirtualPath, "Global.wad.client", ("assets/loot/companions/umbra/4.tex", "test"));
            var image = new FileSystemNodeModel("4.tex", false, "assets/loot/companions/umbra/4.tex", gameWad);
            game.Children.Add(image);

            var service = CreateService(bridge);
            await service.PreloadMetadataAsync(new[] { game, plugins }, new[] { game, image, plugins, data, wad, catalogRoot });
            var search = new WadSearchBoxService(service, bridge.LogService);
            Assert.True(search.MatchesMetadata(image, new[] { "umbra", "loot" }));
        }

        [Theory]
        [InlineData("icon.webm")]
        [InlineData("unlisted.png")]
        public async Task FinishersOnlyMatchCatalogImages(string file)
        {
            using var bridge = new AssetsManagerTestBridge();
            var wad = BakeCatalogs(bridge, bridge.RootPath);
            var node = new FileSystemNodeModel(file, false, Prefix + Finishers + file, wad);
            var service = CreateService(bridge);
            await service.PreloadMetadataAsync(node);
            Assert.Null(await service.GetMetadataAsync(node));
        }

        private static NarrativeMetadataService CreateService(AssetsManagerTestBridge bridge)
            => new(bridge.LogService, new WadContentProvider(bridge.LogService, null, bridge.Directories, null),
                new AppSettings { LolLiveDirectory = "", LolPbeDirectory = "" });

        private static string BakeCatalogs(AssetsManagerTestBridge bridge, string directory) =>
            bridge.BakeWad(directory, "default-assets.wad",
                (Catalog.IconsJsonPath, """[{"title":"Summoner Icon","imagePath":"/v1/profile-icons/1.jpg","descriptions":[{"region":"riot","description":"Icon reward"}]}]"""),
                (Catalog.EmotesJsonPath, """[{"name":"Happy Emote","inventoryIcon":"/SummonerEmotes/2.png","description":"Emote reward"}]"""),
                (Catalog.WardsJsonPath, """[{"name":"Cactus Ward","wardImagePath":"/WardSkinImages/3.png","regionalDescriptions":[{"region":"riot","description":"Ward reward"}]}]"""),
                (Catalog.LootJsonPath, """{"LootItems":[{"name":"Chaos Umbra","image":"/Loot/Companions/Umbra/4.png","description":"Loot reward"}]}"""),
                (Catalog.NexusFinishersJsonPath, """
                    [{"name":"Loadouts/NexusFinishers/AspectsFinisher","translatedName":"Twilight Surge","translatedDescription":"Mythic Shop",
                      "iconPath":"/lol-game-data/assets/ASSETS/Loadouts/NexusFinishers/AspectsFinisher/Icon.png",
                      "splashPath":"/lol-game-data/assets/ASSETS/Loadouts/NexusFinishers/AspectsFinisher/Splash.png"}]
                    """));
    }
}
