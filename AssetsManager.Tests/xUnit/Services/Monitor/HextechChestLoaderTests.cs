using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Monitor;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;
using AssetsManager.Views.Models.Settings;
using LeagueToolkit.Core.Wad;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor
{
    public sealed class HextechChestLoaderTests
    {
        [Fact]
        public async Task SavedMaterialWithoutArtworkUsesTheLocalRecipe()
        {
            using var bridge = new AssetsManagerTestBridge();
            var wad = new WadContentProvider(bridge.LogService, null, bridge.Directories, null);
            var loader = new HextechChestLoader(wad, bridge.LogService);
            var cache = bridge.CreateDirectory("snapshot");
            var install = bridge.CreateDirectory("LIVE");
            var plugins = Directory.CreateDirectory(Path.Combine(install, "Plugins", "rcp-be-lol-game-data"));
            const string loot = """
                {"LootItems":[],"LootRecipes":[
                  {"description":"1 Key","imagePath":"/lol-game-data/assets/key.png","outputs":[{"lootId":"MATERIAL_key"}]}
                ]}
                """;
            WadBuilder.Bake(
                [new WadBakeEntry(RiotCatalogDefinitions.LootJsonPath, () => new MemoryStream(Encoding.UTF8.GetBytes(loot)), WadChunkCompression.None)],
                Path.Combine(plugins.FullName, "default-assets.wad"), new WadBakeSettings());

            var key = new HextechReward("MATERIAL_key", "Hextech Key", "Material", null, null, null);
            var snapshot = new HextechChestModel("LIVE", install, [new HextechDropBranch("Key", 1, "key", [])],
                new Dictionary<string, HextechReward[]> { ["key"] = [key] }, 0, false);
            await HextechChestLoader.WriteSnapshotAsync(cache, snapshot, default);
            var result = await loader.LoadSnapshotAsync(cache, "LIVE", install, default);
            Assert.Equal("plugins/rcp-be-lol-game-data/global/default/key.png", Assert.Single(result.GetRewards(null)).ArtworkPath);
        }

        [Fact]
        public void SingleUnitRecipesFillMissingArtworkWithoutReplacingLootItems()
        {
            using var json = JsonDocument.Parse("""
                {
                  "LootItems": [
                    {"id":"CHEST_generic","image":"/lol-game-data/assets/chest.png"},
                    {"id":"MATERIAL_key_fragment","name":"Fragment","image":""}
                  ],
                  "LootRecipes": [
                    {"description":"3 Keys","imagePath":"pack.png","outputs":[{"lootId":"MATERIAL_key"}]},
                    {"description":"Camp Capsule","imagePath":"capsule.png","outputs":[{"lootId":"MATERIAL_key"}]},
                    {"description":"1 Bundle","imagePath":"bundle.png","outputs":[{"lootId":"MATERIAL_key"},{"lootId":"CHEST_generic"}]},
                    {"description":"1 Key Fragment","imagePath":"/lol-game-data/assets/fragment.png","outputs":[{"lootId":"MATERIAL_key_fragment"}]},
                    {"description":"1 Key","imagePath":"/lol-game-data/assets/Key.png","outputs":[{"lootId":"MATERIAL_key"}]},
                    {"description":"1 Chest","imagePath":"offer.png","outputs":[{"lootId":"CHEST_generic"}]}
                  ]
                }
                """);
            var artwork = new Dictionary<string, HextechChestLoader.RewardArtwork>(StringComparer.OrdinalIgnoreCase);
            HextechChestLoader.IndexArtwork(json.RootElement, RiotCatalogDefinitions.LootCatalog, "", artwork);

            const string root = "plugins/rcp-be-lol-game-data/global/default/";
            Assert.Equal(root + "key.png", artwork["MATERIAL_key"].Path);
            Assert.Equal(root + "chest.png", artwork["CHEST_generic"].Path);
            Assert.Equal(root + "fragment.png", artwork["MATERIAL_key_fragment"].Path);
            Assert.Equal("Fragment", artwork["MATERIAL_key_fragment"].Name);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FetchReusesQueriesAndKeepsNamedRewardsAndBranchOdds(bool useRecipeFallback)
        {
            using var handler = new LootHandler(useRecipeFallback);
            using var client = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:2999") };
            var artwork = new Dictionary<string, HextechChestLoader.RewardArtwork>
            {
                ["CHAMPION_SKIN_202005"] = new("kLegendary", "splash.jpg", "Dark Cosmic Jhin"),
                ["WARD_SKIN_32"] = new("kNoRarity", "ward.png", "Ward")
            };

            var chest = await HextechChestLoader.FetchHextechChestAsync(client, "LIVE", "live", artwork, CancellationToken.None);

            Assert.Equal(useRecipeFallback ? 4 : 2, handler.Requests.Count);
            Assert.Equal(0, chest.UnavailableQueries);
            Assert.True(chest.HasPityRules);
            Assert.Equal(0.0004m, chest.Groups[1].Children[0].DropRate);
            Assert.Equal("Skin shards & Ultimate skins", chest.Groups[0].Children[0].DisplayName);
            var main = chest.GetRewards(chest.Groups[0]);
            Assert.Contains(main, reward => reward is
                { Kind: "Skin shard", Rarity: "Legendary", ArtworkPath: "splash.jpg", Name: "Dark Cosmic Jhin", LocalizedName: "Jhin oscuridad cósmica" });
            Assert.Contains(main, reward => reward is { Kind: "Ward skin shard", Rarity: null, ArtworkPath: "ward.png" });
            Assert.Equal("Orange Essence", Assert.Single(chest.GetRewards(chest.Groups[1])).Name);
            Assert.Equal(3, chest.GetRewards(null).Length);
        }

        [Fact]
        public async Task SnapshotKeepsTheLastCompleteResultForTheMatchingInstallation()
        {
            string directory = Path.Combine(Path.GetTempPath(), $"assetsmanager-hextech-{Guid.NewGuid():N}");
            using var handler = new LootHandler(useRecipeFallback: false);
            using var client = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:2999") };
            var chest = await HextechChestLoader.FetchHextechChestAsync(client, "LIVE", "live", new Dictionary<string, HextechChestLoader.RewardArtwork>(), CancellationToken.None);
            try
            {
                await HextechChestLoader.WriteSnapshotAsync(directory, chest, CancellationToken.None);
                await HextechChestLoader.WriteSnapshotAsync(directory, chest with
                {
                    UnavailableQueries = 1,
                    FetchedAt = chest.FetchedAt.AddHours(1)
                }, CancellationToken.None);
                await HextechChestLoader.WriteSnapshotAsync(directory, chest with { ClientTarget = "PBE", InstallDirectory = "pbe" }, CancellationToken.None);

                var live = await HextechChestLoader.ReadSnapshotAsync(directory, "LIVE", "live", CancellationToken.None);
                var pbe = await HextechChestLoader.ReadSnapshotAsync(directory, "PBE", "pbe", CancellationToken.None);
                Assert.NotNull(live);
                Assert.NotNull(pbe);
                Assert.Equal(chest.FetchedAt, live.FetchedAt);
                Assert.Equal(chest.GetRewards(null), live.GetRewards(null));
                Assert.Equal("PBE", pbe.ClientTarget);
                Assert.Null(await HextechChestLoader.ReadSnapshotAsync(directory, "LIVE", "other", CancellationToken.None));
                Assert.Equal(2, Directory.GetFiles(directory).Length);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task RiotApiFetchesChestLocallyAndKeepsTheSnapshotWhenClientCloses()
        {
            using var bridge = new AssetsManagerTestBridge();
            var settings = new AppSettings { LolLiveDirectory = bridge.CreateDirectory("LIVE") };
            settings.ApiSettings.ClientTarget = ApiClientTarget.LIVE;
            string lockfile = Path.Combine(settings.LolLiveDirectory, "lockfile");
            File.WriteAllText(lockfile, "LeagueClient:123:41001:fixture:https");
            var handler = new LootHandler(false);
            using var lcu = new LcuConnection(settings, handler);
            using var remote = new HttpClient(new AssetCatalogServiceTests.Handler(
                _ => throw new InvalidOperationException("Chest requests must stay local.")));
            var wad = new WadContentProvider(bridge.LogService, null, bridge.Directories, null);
            var api = new RiotApiService(settings, remote, bridge.LogService, bridge.Directories, wad, lcu);

            Assert.True(await api.ReadLockfileAsync());
            var chest = await api.GetHextechChestAsync(default);
            Assert.Equal("LIVE", chest.ClientTarget);
            Assert.Equal(3, chest.GetRewards(null).Length);
            Assert.Equal(2, handler.Requests.Count);

            File.Delete(lockfile);
            Assert.False(await api.ReadLockfileAsync(false));
            await Assert.ThrowsAsync<InvalidOperationException>(() => api.GetHextechChestAsync(default));
            var saved = await api.ReadHextechChestSnapshotAsync("LIVE", settings.LolLiveDirectory, default);
            Assert.Equal(chest.GetRewards(null), saved.GetRewards(null));
            Assert.Equal(2, handler.Requests.Count);
        }

        private sealed class LootHandler(bool useRecipeFallback) : HttpMessageHandler
        {
            public List<string> Requests { get; } = new();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string path = request.RequestUri.AbsolutePath;
                Requests.Add(path);
                switch (path)
                {
                    case "/lol-loot/v1/loot-odds/CHEST_generic_OPEN" when useRecipeFallback:
                        return new HttpResponseMessage(HttpStatusCode.NotFound);
                    case "/lol-loot/v1/recipes/initial-item/CHEST_generic":
                        return Json(HttpStatusCode.OK, """[{"recipeName":"CHEST_new_OPEN"}]""");
                    case "/lol-loot/v1/loot-odds/CHEST_generic_OPEN":
                    case "/lol-loot/v1/loot-odds/CHEST_new_OPEN":
                        return Json(HttpStatusCode.OK, """
                            {"guaranteedToContain":[
                                {"label":"Fragmento de aspecto","dropRate":0.5,"query":"type == SKIN","lootId":"LOOTTABLE_chest_generic_1"},
                                {"label":"Repeated query","dropRate":0.25,"query":"type == SKIN"}],
                             "chanceToContain":[{"label":"Essence","dropRate":0.0004,"query":"lootName == 'CURRENCY_cosmetic'"}],
                             "hasPityRules":true}
                            """);
                    case "/lol-loot/v1/loot-odds/evaluateQuery":
                        Assert.Equal(HttpMethod.Put, request.Method);
                        using (var payload = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)))
                            Assert.Equal("type == SKIN", payload.RootElement.GetProperty("query").GetString());
                        return Json(HttpStatusCode.Created, """
                            [{"lootName":"CHAMPION_SKIN_RENTAL_202005","localizedName":"Jhin oscuridad cósmica"},
                             {"lootName":"WARD_SKIN_RENTAL_32","localizedName":"Ward"}]
                            """);
                    default:
                        throw new InvalidOperationException(path);
                }
            }

            private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}
