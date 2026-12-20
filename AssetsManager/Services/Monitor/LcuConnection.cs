using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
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
    private readonly X509Certificate2 _root;

    public LcuConnection(AppSettings settings)
    {
        _settings = settings;
        using var stream = typeof(LcuConnection).Assembly.GetManifestResourceStream("AssetsManager.riotgames.pem");
        using var reader = new StreamReader(stream);
        _root = X509Certificate2.CreateFromPem(reader.ReadToEnd());
        _transport = new HttpMessageInvoker(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate == null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0)
                    return false;

                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(_root);
                chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
                chain.ChainPolicy.DisableCertificateDownloads = true;
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                return chain.Build(certificate);
            }
        });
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

    public void Dispose()
    {
        _transport.Dispose();
        _root?.Dispose();
    }
}
