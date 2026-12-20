using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Services.Monitor;

public sealed class LcuConnection : IDisposable
{
    private readonly AppSettings _settings;
    private readonly HttpMessageInvoker _transport;

    public LcuConnection(AppSettings settings)
    {
        _settings = settings;
        _transport = new HttpMessageInvoker(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ServerCertificateCustomValidationCallback = (request, certificate, chain, errors) =>
                certificate != null && AcceptsLocalCertificate(request.RequestUri, errors, chain?.ChainStatus)
        });
    }

    internal static bool AcceptsLocalCertificate(Uri endpoint, SslPolicyErrors errors, X509ChainStatus[] status)
    {
        if (endpoint is not { Scheme: "https", Host: "127.0.0.1" }) return false;
        if (errors == SslPolicyErrors.None) return true;

        // The local client may omit its private CA from the chain.
        const X509ChainStatusFlags allowed = X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain;
        return errors == SslPolicyErrors.RemoteCertificateChainErrors && status is { Length: > 0 }
            && Array.TrueForAll(status, entry => (entry.Status & ~allowed) == 0);
    }

    internal LcuConnection(AppSettings settings, HttpMessageHandler handler)
    {
        _settings = settings;
        _transport = new HttpMessageInvoker(handler);
    }

    internal readonly record struct Target(string Name, string Directory);

    internal Target Selected => _settings.ApiSettings.ClientTarget == ApiClientTarget.PBE
        ? new Target("PBE", _settings.LolPbeDirectory)
        : new Target("LIVE", _settings.LolLiveDirectory);

    private static async Task<ClientLockfile> ReadAsync(Target target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(target.Directory)) return null;
        string path = Path.Combine(target.Directory, "lockfile");
        return File.Exists(path) ? await ClientLockfile.ReadAsync(path, token) : null;
    }

    internal async Task<bool> IsAvailableAsync(Target target) =>
        await ReadAsync(target, default) != null;

    internal async Task<HttpClient> OpenAsync(Target target, CancellationToken token = default)
    {
        var connection = await ReadAsync(target, token);
        if (connection == null) return null;

        var endpoint = new Uri(connection.BaseUrl);
        string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes("riot:" + connection.Password));
        return new HttpClient(new SessionHandler(_transport, endpoint, new AuthenticationHeaderValue("Basic", auth)))
        {
            BaseAddress = endpoint,
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    // Share the connection pool, but bind credentials to one client for the whole operation.
    private sealed class SessionHandler(HttpMessageInvoker transport, Uri endpoint, AuthenticationHeaderValue auth)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (!endpoint.IsBaseOf(request.RequestUri))
                throw new InvalidOperationException("LCU requests must stay on the selected client.");
            request.Headers.Authorization = auth;
            return transport.SendAsync(request, token);
        }
    }

    public void Dispose() => _transport.Dispose();
}
