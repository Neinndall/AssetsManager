using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Core;
using AssetsManager.Services.Explorer;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Services.Monitor
{
    internal sealed class HextechChestLoader(HttpClient httpClient, WadContentProvider wadContentProvider, LogService logService)
    {
        private const string HextechChestLootId = "CHEST_generic";
        private const string HextechChestRecipe = "CHEST_generic_OPEN";
        private const string LootOddsPath = "/lol-loot/v1/loot-odds/";
        private const string RiotRootCertificateUrl = "https://static.developer.riotgames.com/docs/lol/riotgames.pem";
        private static readonly Regex NamedRewardQuery = new(
            """\A\s*lootName\s*==\s*(?<quote>['"])(?<id>[a-zA-Z0-9_]+)\k<quote>\s*\z""",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly JsonSerializerOptions SnapshotJsonOptions = new() { IgnoreReadOnlyProperties = true };
        private string _riotRootCertificatePem;

        private sealed record ChestRecipe(string RecipeName);
        private sealed record ChestOdds(HextechDropBranch[] GuaranteedToContain, HextechDropBranch[] ChanceToContain, bool HasPityRules);
        private sealed record LootQuery(string Query);
        private sealed record LootMatch(string LootName, string LocalizedName);
        internal sealed record RewardArtwork(string Rarity, string Path, string Name);

        public async Task<HextechChestModel> LoadAsync(string directory, string clientTarget, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new InvalidOperationException($"Configure the {clientTarget} installation in Settings.");

            var lockfilePath = Path.Combine(directory, "lockfile");
            if (!File.Exists(lockfilePath))
                throw new InvalidOperationException($"Open the {clientTarget} client and sign in first.");

            string[] connection;
            using (var stream = new FileStream(lockfilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
                connection = (await reader.ReadToEndAsync(cancellationToken)).Trim().Split(':', 5);

            if (connection.Length != 5 || connection[4] != "https" ||
                !int.TryParse(connection[2], out int port) || port is < 1 or > 65535 ||
                string.IsNullOrEmpty(connection[3]))
                throw new InvalidOperationException($"The {clientTarget} client connection is unavailable.");

            _riotRootCertificatePem ??= await httpClient.GetStringAsync(RiotRootCertificateUrl, cancellationToken);
            using var root = X509Certificate2.CreateFromPem(_riotRootCertificatePem);
            using var client = CreateHextechClient(root, port, connection[3]);
            var artwork = await LoadHextechArtworkCatalogAsync(directory, cancellationToken);
            return await FetchHextechChestAsync(client, clientTarget, directory, artwork, cancellationToken);
        }

        private static HttpClient CreateHextechClient(X509Certificate2 root, int port, string password)
        {
            var handler = new HttpClientHandler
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
                    chain.ChainPolicy.CustomTrustStore.Add(root);
                    chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
                    chain.ChainPolicy.DisableCertificateDownloads = true;
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    return chain.Build(certificate);
                }
            };
            var client = new HttpClient(handler)
            {
                BaseAddress = new Uri($"https://127.0.0.1:{port}"),
                Timeout = TimeSpan.FromSeconds(15)
            };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"riot:{password}")));
            return client;
        }

        internal static async Task<HextechChestModel> FetchHextechChestAsync(
            HttpClient client, string target, string directory, IReadOnlyDictionary<string, RewardArtwork> artwork,
            CancellationToken cancellationToken)
        {
            ChestOdds odds;
            try
            {
                odds = await client.GetFromJsonAsync<ChestOdds>(LootOddsPath + HextechChestRecipe, cancellationToken);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                var recipes = await client.GetFromJsonAsync<ChestRecipe[]>(
                    $"/lol-loot/v1/recipes/initial-item/{HextechChestLootId}", cancellationToken);
                string recipe = recipes?.Select(item => item.RecipeName).FirstOrDefault(name =>
                    name?.EndsWith("_OPEN", StringComparison.OrdinalIgnoreCase) == true);
                if (recipe == null || string.Equals(recipe, HextechChestRecipe, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Hextech Chest odds are unavailable. Check that you are signed in to {target}.");

                odds = await client.GetFromJsonAsync<ChestOdds>(LootOddsPath + Uri.EscapeDataString(recipe), cancellationToken);
            }

            var groups = new[]
            {
                new HextechDropBranch("Main rewards", null, null, odds?.GuaranteedToContain),
                new HextechDropBranch("Bonus drops", null, null, odds?.ChanceToContain)
            }.Where(group => group.Children is { Length: > 0 }).ToArray();

            if (groups.Length == 0)
                throw new InvalidDataException("The client did not return any Hextech Chest odds.");

            var rewardsByQuery = new Dictionary<string, HextechReward[]>(StringComparer.Ordinal);
            int unavailableQueries = 0;
            foreach (var leaf in groups.SelectMany(group => group.RewardLeaves()).DistinctBy(leaf => leaf.Query, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var namedReward = NamedRewardQuery.Match(leaf.Query);
                if (namedReward.Success)
                {
                    rewardsByQuery.Add(leaf.Query, new[] { CreateHextechReward(
                        new LootMatch(namedReward.Groups["id"].Value, leaf.Label), artwork) });
                    continue;
                }

                using var response = await client.PutAsJsonAsync(LootOddsPath + "evaluateQuery", new LootQuery(leaf.Query), cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    unavailableQueries++;
                    continue;
                }

                var matches = await response.Content.ReadFromJsonAsync<LootMatch[]>(cancellationToken);
                rewardsByQuery.Add(leaf.Query, (matches ?? Array.Empty<LootMatch>())
                    .Where(match => !string.IsNullOrWhiteSpace(match?.LootName))
                    .Select(match => CreateHextechReward(match, artwork))
                    .ToArray());
            }

            return new HextechChestModel(target, directory, groups, rewardsByQuery, unavailableQueries, odds.HasPityRules,
                DateTimeOffset.UtcNow);
        }

        internal static string GetSnapshotPath(string cacheDirectory, string clientTarget) =>
            Path.Combine(cacheDirectory, clientTarget == "PBE" ? "hextech_chest_pbe.json" : "hextech_chest_live.json");

        internal static async Task<HextechChestModel> ReadSnapshotAsync(
            string cacheDirectory, string clientTarget, string installDirectory, CancellationToken cancellationToken)
        {
            string path = GetSnapshotPath(cacheDirectory, clientTarget);
            if (!File.Exists(path)) return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var snapshot = await JsonSerializer.DeserializeAsync<HextechChestModel>(stream, SnapshotJsonOptions, cancellationToken);
            return snapshot is { Groups.Length: > 0, RewardsByQuery: not null, UnavailableQueries: 0 } &&
                   string.Equals(snapshot.ClientTarget, clientTarget, StringComparison.Ordinal) &&
                   string.Equals(snapshot.InstallDirectory, installDirectory, StringComparison.OrdinalIgnoreCase)
                ? snapshot : null;
        }

        internal static async Task WriteSnapshotAsync(
            string cacheDirectory, HextechChestModel snapshot, CancellationToken cancellationToken)
        {
            if (snapshot.UnavailableQueries != 0 || snapshot.RewardsByQuery.Count == 0) return;

            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(cacheDirectory);
            string path = GetSnapshotPath(cacheDirectory, snapshot.ClientTarget);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await JsonSerializer.SerializeAsync(stream, snapshot, SnapshotJsonOptions, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static HextechReward CreateHextechReward(LootMatch match, IReadOnlyDictionary<string, RewardArtwork> artwork)
        {
            string lootName = match.LootName;
            string metadataKey = lootName.Replace("_RENTAL_", "_", StringComparison.OrdinalIgnoreCase);
            artwork.TryGetValue(metadataKey, out var metadata);
            string kind = lootName.ToUpperInvariant() switch
            {
                string id when id.StartsWith("CHAMPION_SKIN_RENTAL_") => "Skin shard",
                string id when id.StartsWith("CHAMPION_SKIN_") => "Permanent skin",
                string id when id.StartsWith("CHAMPION_RENTAL_") => "Champion shard",
                string id when id.StartsWith("WARD_SKIN_RENTAL_") => "Ward skin shard",
                string id when id.StartsWith("WARD_SKIN_") => "Ward skin",
                string id when id.StartsWith("SUMMONER_ICON_") => "Summoner icon",
                string id when id.StartsWith("EMOTE_") => "Emote",
                string id when id.StartsWith("CURRENCY_") => "Essence",
                string id when id.StartsWith("CHEST_") => "Chest",
                string id when id.StartsWith("MATERIAL_") => "Material",
                _ => "Loot"
            };
            return new HextechReward(lootName, GetRewardName(lootName, kind, metadata?.Name),
                kind, GetDisplayRarity(metadata?.Rarity), metadata?.Path, match.LocalizedName);
        }

        private static string GetDisplayRarity(string rarity)
        {
            if (rarity is { Length: > 1 } && rarity[0] == 'k' && char.IsUpper(rarity[1]))
                rarity = rarity[1..];

            return string.Equals(rarity, "Default", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rarity, "NoRarity", StringComparison.OrdinalIgnoreCase) ? null : rarity;
        }

        private static string GetRewardName(string lootName, string kind, string catalogName)
        {
            switch (lootName.ToUpperInvariant())
            {
                case "CHEST_GENERIC": return "Hextech Chest";
                case "MATERIAL_KEY": return "Hextech Key";
                case "CURRENCY_MYTHIC": return "Mythic Essence";
                case "CURRENCY_COSMETIC": return "Orange Essence";
            }

            if (!string.IsNullOrWhiteSpace(catalogName) && !catalogName.Contains('_'))
                return catalogName;

            string itemId = lootName[(lootName.LastIndexOf('_') + 1)..];
            return int.TryParse(itemId, out _) ? $"{kind} #{itemId}" : lootName;
        }

        private async Task<Dictionary<string, RewardArtwork>> LoadHextechArtworkCatalogAsync(
            string directory, CancellationToken cancellationToken)
        {
            var catalogs = new[]
            {
                (RiotCatalogDefinitions.SkinCatalog, "CHAMPION_SKIN_"),
                (RiotCatalogDefinitions.EmoteCatalog, "EMOTE_"),
                (RiotCatalogDefinitions.WardCatalog, "WARD_SKIN_"),
                (RiotCatalogDefinitions.IconCatalog, "SUMMONER_ICON_"),
                (new RiotCatalogDefinitions.CatalogInfo
                {
                    Path = "plugins/rcp-be-lol-game-data/global/default/v1/champion-summary.json",
                    NameKey = "name",
                    PathKey = "squarePortraitPath"
                }, "CHAMPION_"),
                (RiotCatalogDefinitions.LootCatalog, "")
            };
            var nodes = await wadContentProvider.FindNodesByVirtualPathsAsync(
                catalogs.Select(entry => entry.Item1.Path), GetGameDataPluginsPath(directory), cancellationToken);
            var artwork = new Dictionary<string, RewardArtwork>(StringComparer.OrdinalIgnoreCase);
            foreach (var (catalog, prefix) in catalogs)
            {
                if (!nodes.TryGetValue(catalog.Path, out var node)) continue;
                byte[] bytes = await wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);
                if (bytes == null) continue;

                try
                {
                    using var json = JsonDocument.Parse(bytes);
                    var root = json.RootElement;
                    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("LootItems", out var items))
                        root = items;

                    IEnumerable<JsonElement> entries = root.ValueKind switch
                    {
                        JsonValueKind.Array => root.EnumerateArray(),
                        JsonValueKind.Object => root.EnumerateObject().Select(property => property.Value),
                        _ => Array.Empty<JsonElement>()
                    };
                    foreach (var entry in entries)
                    {
                        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var id)) continue;
                        string path = ReadString(entry, catalog.PathKey) ?? ReadString(entry, "image");
                        artwork.TryAdd(prefix + id.ToString(), new RewardArtwork(ReadString(entry, "rarity"),
                            string.IsNullOrWhiteSpace(path) ? null : PathUtils.NormalizeRiotIconPath(path),
                            ReadString(entry, "name") ?? ReadString(entry, catalog.NameKey)));
                    }
                }
                catch (JsonException ex)
                {
                    logService.LogError(ex, $"Failed to read the Hextech artwork catalog '{catalog.Path}'.");
                }
            }

            return artwork;
        }

        private static string ReadString(JsonElement entry, string property) =>
            entry.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        public async Task<IReadOnlyDictionary<string, byte[]>> ReadArtworkAsync(
            string directory, IEnumerable<string> paths, CancellationToken cancellationToken)
        {
            var nodes = await wadContentProvider.FindNodesByVirtualPathsAsync(paths,
                GetGameDataPluginsPath(directory), cancellationToken);
            var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, node) in nodes)
            {
                byte[] bytes = await wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);
                if (bytes is { Length: > 0 }) images.Add(path, bytes);
            }
            return images;
        }

        private static string GetGameDataPluginsPath(string directory) =>
            Path.Combine(directory, "Plugins", "rcp-be-lol-game-data");
    }
}
