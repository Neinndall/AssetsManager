using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AssetsManager.Services.Monitor;

internal sealed class ClientLockfile(int port, string password)
{
    public int Port { get; } = port;
    public string Password { get; } = password;
    public string BaseUrl => $"https://127.0.0.1:{Port}";

    public static async Task<ClientLockfile> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return Parse(await reader.ReadToEndAsync(cancellationToken));
    }

    internal static ClientLockfile Parse(string content)
    {
        var parts = content.Trim().Split(':', 5);
        return parts.Length == 5 && parts[4] == "https" &&
               int.TryParse(parts[2], out int port) && port is >= 1 and <= 65535 &&
               !string.IsNullOrWhiteSpace(parts[3])
            ? new ClientLockfile(port, parts[3]) : null;
    }
}
