using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Core.Wad;
using LeagueToolkit.Hashing;
using AssetsManager.Services.Hashes;

namespace AssetsManager.Services.Hashes.Guessers.Lcu
{
    internal sealed partial class LcuHashGuesser
    {
        internal int GuessFromGameHashes(
            HashGuessEngine engine,
            HashGuesser gameGuesser,
            CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(gameGuesser);
            if (gameGuesser.Domain != HashGuessDomain.Game)
                throw new ArgumentException("Cross-domain LCU guessing requires a GAME guesser.", nameof(gameGuesser));
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0) return 0;

            const string basePath = "plugins/rcp-be-lol-game-data/global/default";
            const string source = "LCU from GAME hashes";
            int checkedCount = 0;

            bool CheckGamePath(string path)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return false;
                Check(engine, path, HashGuessStrategy.CrossDomainAsset, source);
                checkedCount++;
                if ((checkedCount & 0x1fff) == 0)
                {
                    progress?.Invoke(checkedCount);
                }
                return true;
            }

            foreach (string path in gameGuesser.KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;

                if (path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
                {
                    string prefix = path[..^4];
                    if (!CheckGamePath($"{basePath}/{prefix}.png")) break;
                    if (!CheckGamePath($"{basePath}/{prefix}.jpg")) break;
                }
                else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    if (!CheckGamePath($"{basePath}/{path}")) break;
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        // A missing entry can belong to a historical patch and must remain eligible.
        private Dictionary<ulong, string> LocatePendingPlugins(string rootDirectory, HashGuessEngine engine, CancellationToken cancellationToken)
        {
            var locations = new Dictionary<ulong, string>();
            if (string.IsNullOrEmpty(rootDirectory) || !Directory.Exists(rootDirectory)) return locations;
            var pending = engine.UnknownHashes.ToHashSet();
            foreach (string path in FindWads(rootDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string plugin = Path.GetFileName(Path.GetDirectoryName(path));
                if (!plugin.StartsWith("rcp-", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using var wad = OpenWad(path);
                    foreach (ulong hash in wad.Chunks.Keys)
                        if (pending.Contains(hash)) locations[hash] = plugin;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    _logService?.LogError(ex, $"Could not scope LCU Extended using '{path}'.");
                }
            }
            return locations;
        }

        internal int AddBasenameWord(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            Action<int> progress = null,
            string rootDirectory = null,
            int candidateBudget = 150_000_000)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentOutOfRangeException.ThrowIfNegative(candidateBudget);
            cancellationToken.ThrowIfCancellationRequested();
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;

            var locations = LocatePendingPlugins(rootDirectory, engine, cancellationToken);
            var active = locations.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool complete = locations.Count == engine.RemainingUnknownCount;
            var dictionary = BuildWordlist();
            if (dictionary.Count == 0) return 0;
            var words = dictionary.ToDictionary(word => word, Encoding.UTF8.GetBytes, StringComparer.Ordinal);
            var original = dictionary.Select(word => words[word]).ToArray();

            // Preserve every eligible candidate within the original ordinal budget.
            var groups = KnownPaths.GroupBy(AssetRoot, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal);
            int count = 0;
            long ordinal = 0;
            var deferred = new List<string>();
            foreach (var group in groups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool eligible = !complete || active.Contains(ExtractPluginName(group.First()));
                if (!eligible && ordinal >= candidateBudget) continue;

                var formats = BuildWordAdditionFormats(group);
                if (!eligible)
                {
                    ordinal += (long)formats.Count * words.Count;
                    continue;
                }

                foreach (string format in formats)
                {
                    if (ordinal >= candidateBudget)
                    {
                        deferred.Add(format);
                        continue;
                    }
                    if (CheckFormat(format, original, words.Count)) return count;
                    ordinal += words.Count;
                }
            }

            // Spread the unused budget across later templates, starting with common plugin terms.
            int remainingFormats = deferred.Count;
            foreach (var plugin in deferred.GroupBy(ExtractPluginName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var preferred = ExtractDynamicAffixes(plugin, words.Count).Where(words.ContainsKey);
                var ordered = preferred.Concat(dictionary).Distinct(StringComparer.Ordinal)
                    .Select(word => words[word]).ToArray();
                foreach (string format in plugin)
                {
                    int limit = (int)(((long)candidateBudget - count + remainingFormats - 1) / remainingFormats);
                    remainingFormats--;
                    if (limit > 0 && CheckFormat(format, ordered, limit)) return count;
                }
            }
            return count;

            bool CheckFormat(string format, byte[][] candidates, int limit)
            {
                int slot = format.IndexOf("{0}", StringComparison.Ordinal);
                byte[] prefix = Encoding.UTF8.GetBytes(format[..slot]);
                byte[] suffix = Encoding.UTF8.GetBytes(format[(slot + 3)..]);
                foreach (byte[] word in candidates)
                {
                    if ((count & 0x3fff) == 0) cancellationToken.ThrowIfCancellationRequested();
                    engine.CheckNormalizedUtf8Parts(prefix, word, suffix,
                        HashGuessStrategy.WordlistVariant, "LCU basename word addition");
                    if (++count == candidateBudget || engine.RemainingUnknownCount == 0 || --limit == 0) break;
                }
                progress?.Invoke(count);
                return count == candidateBudget || engine.RemainingUnknownCount == 0;
            }

            static string AssetRoot(string path)
            {
                int end = -1;
                for (int i = 0; i < 4; i++)
                {
                    end = path.IndexOf('/', end + 1);
                    if (end < 0) return string.Empty;
                }
                return path[..(end + 1)];
            }
        }

        // Dedicated, opt-in coverage for the v1 check_iter patterns used by CDTB tooling.
        // It lives under LCU Extended because its wordlist cross-product is intentionally exhaustive.
        internal long RunV1PathPatterns(
            HashGuessEngine engine,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IEnumerable<string> words = null,
            IEnumerable<string> locales = null,
            string rootDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            cancellationToken.ThrowIfCancellationRequested();
            int outsideGameData = LocatePendingPlugins(rootDirectory, engine, cancellationToken).Values
                .Count(plugin => !plugin.Equals("rcp-be-lol-game-data", StringComparison.OrdinalIgnoreCase));
            if (engine.RemainingUnknownCount == outsideGameData)
            {
                progress?.Report(engine.CreateProgress("LCU V1 Paths: no pending game-data paths"));
                return 0;
            }

            string[] lcuWordList = (words ?? BuildWordlist())
                .Where(word => !string.IsNullOrWhiteSpace(word))
                .Select(PathUtils.NormalizePath)
                .Where(word => word.Length > 0)
                .Distinct(StringComparer.Ordinal)
                // Short, composable terms produce useful v1 names early (for example augment + list),
                // while retaining the complete CDTB word corpus for exhaustive coverage.
                .OrderBy(word => word.Length)
                .ThenBy(word => word, StringComparer.Ordinal)
                .ToArray();
            // GREP already derives installed localized paths from their WAD contents.
            // V1 guessing therefore stays on the default path unless a caller explicitly opts into locales.
            string[] localeList = (locales ?? Array.Empty<string>())
                .Where(locale => !string.IsNullOrWhiteSpace(locale))
                .Where(locale => !locale.Equals("default", StringComparison.OrdinalIgnoreCase))
                .Select(locale => locale.ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            IReadOnlyDictionary<ulong, string> knownHashes = localeList.Length == 0 ? null : HashFile.Load();
            const string v1Prefix = "plugins/rcp-be-lol-game-data/global/";
            const string defaultV1Prefix = "plugins/rcp-be-lol-game-data/global/default/v1/";
            const string source = "LCU v1 path patterns";
            long checkedCandidates = 0;
            long lastReported = -1;
            var progressClock = Stopwatch.StartNew();

            void Report(string phase, bool force = false)
            {
                if (!force && progressClock.ElapsedMilliseconds < 100) return;
                if (lastReported == checkedCandidates) return;
                progress?.Report(engine.CreateProgress($"LCU V1 Paths: {phase}"));
                lastReported = checkedCandidates;
                progressClock.Restart();
            }

            bool CheckDefaultThenLocales(byte[] prefix, byte[] word, ReadOnlySpan<byte> suffix, string phase)
            {
                engine.CheckNormalizedUtf8Parts(prefix, word, suffix, HashGuessStrategy.LcuPattern, source);
                checkedCandidates++;

                if ((checkedCandidates & 0x3fff) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Report(phase);
                }

                if (localeList.Length == 0) return engine.RemainingUnknownCount > outsideGameData;

                // A localized path is only attempted after its default counterpart is known or resolved.
                string fileName = string.Concat(Encoding.UTF8.GetString(prefix.AsSpan(defaultV1Prefix.Length)),
                    Encoding.UTF8.GetString(word), Encoding.UTF8.GetString(suffix));
                string defaultPath = string.Concat(defaultV1Prefix, fileName);
                ulong defaultHash = XxHash64Ext.Hash(defaultPath);
                bool hasDefaultEvidence = engine.Matches.ContainsKey(defaultHash) || knownHashes.ContainsKey(defaultHash);
                if (!hasDefaultEvidence) return true;

                foreach (string locale in localeList)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string localizedPrefix = string.Concat(v1Prefix, locale, "/v1/");
                    engine.CheckNormalizedParts(
                        localizedPrefix.AsSpan(),
                        fileName.AsSpan(),
                        ReadOnlySpan<char>.Empty,
                        HashGuessStrategy.LcuPattern,
                        source);
                    checkedCandidates++;
                }
                Report(phase);
                return engine.RemainingUnknownCount > outsideGameData;
            }

            Report("preparing", force: true);
            byte[] plain = Encoding.UTF8.GetBytes(defaultV1Prefix);
            byte[] tft = Encoding.UTF8.GetBytes(defaultV1Prefix + "tft");
            byte[][] encodedWords = lcuWordList.Select(Encoding.UTF8.GetBytes).ToArray();
            foreach (byte[] word in encodedWords)
            {
                if (!CheckDefaultThenLocales(plain, word, ".json"u8, "single names") ||
                    !CheckDefaultThenLocales(tft, word, ".json"u8, "TFT single names") ||
                    !CheckDefaultThenLocales(tft, word, "s.json"u8, "TFT plural names"))
                {
                    Report("completed", force: true);
                    return checkedCandidates;
                }
            }

            // Encode the invariant part of each row once instead of allocating a string per pair.
            foreach (string a in lcuWordList)
            {
                byte[] first = Encoding.UTF8.GetBytes(defaultV1Prefix + a);
                byte[] firstDash = Encoding.UTF8.GetBytes(defaultV1Prefix + a + "-");
                byte[] tftFirst = Encoding.UTF8.GetBytes(defaultV1Prefix + "tft" + a);
                byte[] tftFirstDash = Encoding.UTF8.GetBytes(defaultV1Prefix + "tft" + a + "-");
                byte[] tftDashFirst = Encoding.UTF8.GetBytes(defaultV1Prefix + "tft-" + a);
                foreach (byte[] b in encodedWords)
                {
                    if (!CheckDefaultThenLocales(first, b, "s.json"u8, "word pairs") ||
                        !CheckDefaultThenLocales(first, b, "n.json"u8, "word pairs") ||
                        !CheckDefaultThenLocales(firstDash, b, "s.json"u8, "word pairs") ||
                        !CheckDefaultThenLocales(firstDash, b, ".json"u8, "word pairs") ||
                        !CheckDefaultThenLocales(first, b, ".json"u8, "word pairs") ||
                        !CheckDefaultThenLocales(first, b, default, "word pairs") ||
                        !CheckDefaultThenLocales(tftFirst, b, "s.json"u8, "TFT pairs") ||
                        !CheckDefaultThenLocales(tftFirstDash, b, "s.json"u8, "TFT pairs") ||
                        !CheckDefaultThenLocales(tftFirst, b, ".json"u8, "TFT pairs") ||
                        !CheckDefaultThenLocales(tftFirstDash, b, ".json"u8, "TFT pairs") ||
                        !CheckDefaultThenLocales(tftDashFirst, b, ".json"u8, "TFT pairs"))
                    {
                        Report("completed", force: true);
                        return checkedCandidates;
                    }
                }
            }

            Report("completed", force: true);
            return checkedCandidates;
        }

    }
}
