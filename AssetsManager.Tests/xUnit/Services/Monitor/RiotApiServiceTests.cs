using System;
using System.Text.Json;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
using AssetsManager.Services.Monitor;
using AssetsManager.Services.Explorer;
using AssetsManager.Views.Models.Monitor;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class RiotApiServiceTests
{
    [Theory]
    [InlineData("rewards", "pbe", "https://pbe-red.lol.sgp.pvp.net")]
    [InlineData("rewards", "euw", "https://euw-red.lol.sgp.pvp.net")]
    [InlineData("sales", "euw", "https://euw-red.lol.sgp.pvp.net")]
    [InlineData("mythic_shop", "pbe", "https://pbe-red.lol.sgp.pvp.net")]
    public void UsesDynamicLeagueRegionForCatalogHosts(string endpoint, string region, string expected)
    {
        Assert.Equal(expected, Endpoints.GetRemoteBaseUrl(endpoint, region));
    }

    [Theory]
    [InlineData("pbe", "https://pbe.pp.sgp.pvp.net")]
    [InlineData("euw", "https://euc1-red.pp.sgp.pvp.net")]
    public async Task ReadsProgressionHostFromClientConfiguration(string region, string configuredUrl)
    {
        using var bridge = new AssetsManagerTestBridge();
        using var fixture = new ApiFixture(bridge, new ConfigHandler(JsonSerializer.Serialize(configuredUrl + "/")));
        var service = fixture.Service;
        Assert.Equal(configuredUrl, await service.ResolveRemoteBaseUrlAsync("progression", region));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("unavailable")]
    [InlineData("\"https://untrusted.example\"")]
    [InlineData("\"http://euc1-red.pp.sgp.pvp.net\"")]
    public async Task DoesNotGuessProgressionHostWhenClientConfigurationIsUnavailableOrInvalid(string body)
    {
        using var bridge = new AssetsManagerTestBridge();
        using var fixture = new ApiFixture(bridge, new ConfigHandler(body));
        var service = fixture.Service;
        Assert.Null(await service.ResolveRemoteBaseUrlAsync("progression", "euw"));
        Assert.Null(await service.ResolveRemoteBaseUrlAsync("progression", "pbe"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task DoesNotGuessProgressionHostWhenConfigurationRequestFails(HttpStatusCode status)
    {
        using var bridge = new AssetsManagerTestBridge();
        using var fixture = new ApiFixture(bridge, new ConfigHandler("null", status: status));
        var service = fixture.Service;
        Assert.Null(await service.ResolveRemoteBaseUrlAsync("progression", "euw"));
    }

    [Fact]
    public async Task RewardsKeepsLeagueHostWithoutRequestingPlayerPlatformConfiguration()
    {
        using var bridge = new AssetsManagerTestBridge();
        using var fixture = new ApiFixture(bridge, new ConfigHandler("null", allowRequest: false));
        var service = fixture.Service;
        Assert.Equal("https://euw-red.lol.sgp.pvp.net", await service.ResolveRemoteBaseUrlAsync("rewards", "euw"));
    }

    [Theory]
    [InlineData("2026-09-30T19:15:00Z", "current")]
    [InlineData("2026-10-07T18:00:00Z", "worlds")]
    [InlineData("2027-02-01T00:00:00Z", null)]
    public void SelectsOnlyPassesWhoseStartAndEndDatesIncludeNow(string now, string expectedId)
    {
        using var hub = JsonDocument.Parse("""
            [
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Expired","startDate":"2026-06-10T18:00:00Z","endDate":"2026-07-29T06:59:00Z","rewardTrack":{"trackConfig":{"id":"expired"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Current","startDate":"2026-07-29T18:00:00Z","endDate":"2026-10-07T06:59:00Z","rewardTrack":{"trackConfig":{"id":"current"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Worlds","startDate":"2026-10-07T20:00:00+02:00","endDate":"2027-01-07T07:59:00Z","rewardTrack":{"trackConfig":{"id":"worlds"}}}}
            ]
            """);
        var pass = RiotApiService.FindActivePass(hub.RootElement, DateTimeOffset.Parse(now));
        Assert.Equal(expectedId, pass.Id);
    }

    [Fact]
    public void ParseEventHubPassesListsAllSeasonPassesNewestFirstWithStatusLabels()
    {
        using var hub = JsonDocument.Parse("""
            [
              {"event":{"eventHubType":"kOtherEvent","localizedName":"Ignore","rewardTrack":{"trackConfig":{"id":"other"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Expired","startDate":"2026-06-10T18:00:00Z","endDate":"2026-07-29T06:59:00Z","rewardTrack":{"trackConfig":{"id":"expired"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Current","startDate":"2026-07-29T18:00:00Z","endDate":"2026-10-07T06:59:00Z","rewardTrack":{"trackConfig":{"id":"current"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Current Duplicate","startDate":"2026-07-29T18:00:00Z","endDate":"2026-10-07T06:59:00Z","rewardTrack":{"trackConfig":{"id":"current"}}}},
              {"event":{"eventHubType":"kSeasonPass","localizedName":"Worlds","startDate":"2026-10-07T20:00:00+02:00","endDate":"2027-01-07T07:59:00Z","rewardTrack":{"trackConfig":{"id":"worlds"}}}}
            ]
            """);

        var passes = RiotApiService.ParseEventHubPasses(hub.RootElement);
        Assert.Equal(3, passes.Count);
        Assert.Equal(["worlds", "current", "expired"], [passes[0].Id, passes[1].Id, passes[2].Id]);

        var now = DateTimeOffset.Parse("2026-09-30T19:15:00Z");
        Assert.Equal("Upcoming", passes[0].GetStatusLabel(now));
        Assert.Equal("Active", passes[1].GetStatusLabel(now));
        Assert.Equal("Ended", passes[2].GetStatusLabel(now));
    }

    [Fact]
    public void ResolvesSkinAssetPathWithWhitespaceOrSkinId()
    {
        using var bridge = new AssetsManagerTestBridge();
        using var fixture = new ApiFixture(bridge, new ConfigHandler("null", allowRequest: false));
        var service = fixture.Service;

        using var skinsDoc = JsonDocument.Parse("""
            {
              "30035": {
                "id": 30035,
                "name": "Arcana Karthus",
                "splashPath": "/lol-game-data/assets/ASSETS/Characters/Karthus/Skins/Skin35/Images/karthus_splash_centered_35.jpg"
              }
            }
            """);
        service.IndexCatalogJson(skinsDoc.RootElement, RiotCatalogDefinitions.SkinCatalog);

        const string expectedPath = "/lol-game-data/assets/ASSETS/Characters/Karthus/Skins/Skin35/Images/karthus_splash_centered_35.jpg";
        Assert.Equal(expectedPath, service.ResolveMetadataAssetPath(" Arcana Karthus"));
        Assert.Equal(expectedPath, service.ResolveMetadataAssetPath("Arcana Karthus "));
        Assert.Equal(expectedPath, service.ResolveMetadataAssetPath("Unmatched Store Name", skinId: 30035));
        Assert.Equal("Arcana Karthus", PathUtils.CleanRiotName(" Arcana Karthus "));
    }

    [Theory]
    [InlineData("mythic")]
    [InlineData("sales")]
    public async Task CachedPreviewsDistinguishSkinFoldersWithTheSameFilename(string folder)
    {
        using var bridge = new AssetsManagerTestBridge();
        string plugin = bridge.CreateDirectory(Path.Combine("Plugins", "rcp-be-lol-game-data"));
        const string filename = "ChromaPreview.ChromaAssetMigration.png";
        const string first = "/lol-game-data/assets/ASSETS/Characters/Mordekaiser/Skins/Skin41/" + filename;
        const string second = "/lol-game-data/assets/ASSETS/Characters/Sivir/Skins/Skin26/" + filename;
        string wad = bridge.BakeWad(plugin, "global.wad",
            (PathUtils.NormalizeRiotIconPath(first), "Nomad"),
            (PathUtils.NormalizeRiotIconPath(second), "Merc"));
        string cache = Directory.CreateDirectory(Path.Combine(bridge.Directories.ApiCachePath, folder)).FullName;
        File.WriteAllText(Path.Combine(cache, filename), "stale preview");

        var settings = new AppSettings { LolLiveDirectory = bridge.RootPath, LolPbeDirectory = bridge.RootPath };
        using var lcu = new LcuConnection(settings);
        var provider = new WadContentProvider(bridge.LogService, null, bridge.Directories, null);
        var service = new RiotApiService(settings, null, bridge.LogService, bridge.Directories, provider, lcu);
        string a = await service.ExtractMythicIconAsync(first, folder);
        string b = await service.ExtractMythicIconAsync(second, folder);
        Assert.NotEqual(a, b);
        Assert.Equal(".png", Path.GetExtension(a));
        Assert.Equal("Nomad", File.ReadAllText(a));
        Assert.Equal("Merc", File.ReadAllText(b));

        File.Delete(wad);
        Assert.Equal(a, await service.ExtractMythicIconAsync(first.ToUpperInvariant(), folder));
        Assert.Equal(b, await service.ExtractMythicIconAsync(second, folder));
    }

    [Fact]
    public void CatalogItemDeserializesItemIdAndTrimsName()
    {
        var item = JsonSerializer.Deserialize<CatalogItem>("""
            {
              "itemId": 30035,
              "inventoryType": "CHAMPION_SKIN",
              "name": " Arcana Karthus"
            }
            """);

        Assert.NotNull(item);
        Assert.Equal(30035, item.ItemId);
        Assert.Equal("Arcana Karthus", item.Name);
    }

    private sealed class ApiFixture : IDisposable
    {
        private readonly LcuConnection _lcu;
        private readonly HttpClient _remote = new(new ConfigHandler("null", allowRequest: false));
        public RiotApiService Service { get; }

        public ApiFixture(AssetsManagerTestBridge bridge, HttpMessageHandler handler)
        {
            var settings = new AppSettings { LolPbeDirectory = bridge.CreateDirectory("PBE") };
            File.WriteAllText(Path.Combine(settings.LolPbeDirectory, "lockfile"), "LeagueClient:123:12345:fixture:https");
            _lcu = new LcuConnection(settings, handler);
            Service = new RiotApiService(settings, _remote, bridge.LogService, bridge.Directories, null, _lcu);
        }

        public void Dispose()
        {
            _lcu.Dispose();
            _remote.Dispose();
        }
    }

    private sealed class ConfigHandler(string body, bool allowRequest = true, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.True(allowRequest);
            Assert.Equal("127.0.0.1", request.RequestUri!.Host);
            Assert.Equal("/client-config/v2/config/lol.client_settings.player_platform_edge.url", request.RequestUri.AbsolutePath);
            Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
