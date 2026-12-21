using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Monitor;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class LcuConnectionTests
{
    [Fact]
    public async Task MissingInstallationReturnsNoSession()
    {
        using var lcu = new LcuConnection(new AppSettings { LolPbeDirectory = string.Empty });
        Assert.False(await lcu.IsAvailableAsync(lcu.Selected));
        Assert.Null(await lcu.OpenAsync(lcu.Selected));
    }

    [Theory]
    [InlineData("https://127.0.0.1", X509ChainStatusFlags.UntrustedRoot, true)]
    [InlineData("https://127.0.0.1", X509ChainStatusFlags.PartialChain, true)]
    [InlineData("https://127.0.0.1", X509ChainStatusFlags.PartialChain | X509ChainStatusFlags.NotTimeValid, false)]
    [InlineData("https://example.invalid", X509ChainStatusFlags.UntrustedRoot, false)]
    [InlineData("http://127.0.0.1", X509ChainStatusFlags.UntrustedRoot, false)]
    public void OnlyLocalHttpsAllowsAnUnknownAuthority(string url, X509ChainStatusFlags flags, bool expected)
    {
        var endpoint = new Uri(url);
        var status = new[] { new X509ChainStatus { Status = flags } };
        const SslPolicyErrors errors = SslPolicyErrors.RemoteCertificateChainErrors;
        Assert.Equal(expected, LcuConnection.AcceptsLocalCertificate(endpoint, errors, status));
        Assert.False(LcuConnection.AcceptsLocalCertificate(endpoint, errors | SslPolicyErrors.RemoteCertificateNameMismatch, status));
    }

    [Fact]
    public async Task SessionsKeepTheirTargetAndRefreshOnClientRestart()
    {
        using var bridge = new AssetsManagerTestBridge();
        var settings = new AppSettings
        {
            LolLiveDirectory = bridge.CreateDirectory("LIVE"),
            LolPbeDirectory = bridge.CreateDirectory("PBE")
        };
        string livePath = Path.Combine(settings.LolLiveDirectory, "lockfile");
        File.WriteAllText(livePath, "LeagueClient:123:41001:live:https");
        var requests = new List<(HttpMethod Method, int Port, string Auth)>();
        using var lcu = new LcuConnection(settings, new AssetCatalogServiceTests.Handler(request =>
        {
            Assert.Equal("https", request.RequestUri.Scheme);
            Assert.Equal("127.0.0.1", request.RequestUri.Host);
            Assert.Equal("Basic", request.Headers.Authorization.Scheme);
            requests.Add((request.Method, request.RequestUri.Port,
                Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization.Parameter))));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }));

        settings.ApiSettings.ClientTarget = ApiClientTarget.PBE;
        Assert.Null(await lcu.OpenAsync(lcu.Selected));
        File.WriteAllText(Path.Combine(settings.LolPbeDirectory, "lockfile"), "LeagueClient:123:41002:pbe:https");
        using var pbe = await lcu.OpenAsync(lcu.Selected);
        settings.ApiSettings.ClientTarget = ApiClientTarget.LIVE;
        using (var live = await lcu.OpenAsync(lcu.Selected))
        {
            using var catalog = await live.GetAsync("/lol-store/v1/catalog");
            Assert.True(catalog.IsSuccessStatusCode);
        }
        using var response = await pbe.PutAsync("/lol-loot/v1/loot-odds/evaluateQuery", null);

        File.WriteAllText(livePath, "LeagueClient:124:41003:restarted:https");
        using var restarted = await lcu.OpenAsync(lcu.Selected);
        using var next = await restarted.GetAsync("/riotclient/region-locale");
        Assert.Equal(new[]
        {
            (HttpMethod.Get, 41001, "riot:live"),
            (HttpMethod.Put, 41002, "riot:pbe"),
            (HttpMethod.Get, 41003, "riot:restarted")
        }, requests);
    }

    [Fact]
    public async Task RequestsCannotLeaveTheSelectedEndpoint()
    {
        using var bridge = new AssetsManagerTestBridge();
        var settings = new AppSettings { LolPbeDirectory = bridge.CreateDirectory("PBE") };
        File.WriteAllText(Path.Combine(settings.LolPbeDirectory, "lockfile"), "LeagueClient:123:41002:fixture:https");
        using var lcu = new LcuConnection(settings, new AssetCatalogServiceTests.Handler(
            _ => throw new InvalidDataException("Unexpected transport call.")));
        using var client = await lcu.OpenAsync(lcu.Selected);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("https://example.invalid/"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("https://127.0.0.1:41003/"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("http://127.0.0.1:41002/"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lcu.OpenAsync(lcu.Selected, new CancellationToken(true)));
    }
}
