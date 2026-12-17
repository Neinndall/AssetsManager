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
        internal int UniversalPluginModifierAttack(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            string pluginPattern = null,
            IEnumerable<string> extensions = null,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (engine.RemainingUnknownCount == 0) return 0;

            var extSet = extensions != null
                ? new HashSet<string>(extensions.Select(e => e.TrimStart('.').ToLowerInvariant()), StringComparer.OrdinalIgnoreCase)
                : null;

            IEnumerable<string> paths = KnownPaths.Where(p => p.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(pluginPattern))
            {
                string prefix = pluginPattern.EndsWith("*", StringComparison.Ordinal)
                    ? $"plugins/{pluginPattern[..^1]}"
                    : $"plugins/{pluginPattern}/";
                paths = paths.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            }

            if (extSet != null)
            {
                paths = paths.Where(p => extSet.Contains(Path.GetExtension(p).TrimStart('.').ToLowerInvariant()));
            }

            var pathList = paths.ToList();
            if (pathList.Count == 0) return 0;

            var dynamicTokens = ExtractDynamicAffixes(pathList, limit: 150);

            string[] baseModifiers =
            {
                "hover", "active", "selected", "disabled", "pressed", "clicked", "focused", "default", "normal",
                "locked", "unlocked", "claimed", "completed", "current", "future", "idle",
                "small", "large", "mini", "medium", "sm", "md", "lg", "xl",
                "bg", "background", "icon", "border", "glow", "frame", "badge", "crest", "emblem",
                "tier1", "tier2", "tier3", "tier4", "tier5", "tier6", "tierone", "tiertwo", "tierthree",
                "back", "front", "left", "right", "center", "top", "bottom",
                "v2", "v3", "intro", "outro", "loop", "in", "out",
                "18x18", "12x24", "10x10", "13x13", "20x20", "24x24", "32x32", "64x64", "92x92", "112x112", "128x128", "256x256"
            };

            var modifiers = baseModifiers.Concat(dynamicTokens).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            char[] delimiters = { '-', '_' };

            int checkedCount = 0;
            const string source = "LCU universal plugin modifier attack";

            var dirGroups = pathList.GroupBy(p => PathUtils.NormalizeSeparators(Path.GetDirectoryName(p)))
                .Where(g => !string.IsNullOrEmpty(g.Key));

            foreach (var group in dirGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) break;

                string dir = group.Key;
                var basenamesWithExt = group.Select(p => (
                    BaseName: Path.GetFileNameWithoutExtension(p),
                    Ext: Path.GetExtension(p)
                )).Distinct().ToList();

                foreach (var item in basenamesWithExt)
                {
                    string baseName = item.BaseName;
                    string ext = item.Ext;

                    foreach (string mod in modifiers)
                    {
                        foreach (char d in delimiters)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            engine.Check($"{dir}/{baseName}{d}{mod}{ext}", HashGuessStrategy.WordlistVariant, source);
                            engine.Check($"{dir}/{mod}{d}{baseName}{ext}", HashGuessStrategy.WordlistVariant, source);
                            checkedCount += 2;
                            if ((checkedCount & 0x1fff) == 0)
                            {
                                progress?.Invoke(checkedCount);
                            }
                            if (engine.RemainingUnknownCount == 0) return checkedCount;
                        }
                    }
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }


        private static string ExtractPluginName(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            int nextSlash = path.IndexOf('/', 8);
            return nextSlash > 8 ? path[8..nextSlash] : path[8..];
        }


        private static IReadOnlyList<string> ExtractDynamicAffixes(IEnumerable<string> paths, int limit = 40)
        {
            var tokenFrequency = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                string baseName = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrEmpty(baseName)) continue;

                string[] tokens = baseName.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string token in tokens)
                {
                    if (token.Length >= 2 && token.Length <= 24 && !int.TryParse(token, out _))
                    {
                        tokenFrequency.TryGetValue(token, out int count);
                        tokenFrequency[token] = count + 1;
                    }
                }
            }

            return tokenFrequency
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Key)
                .Take(limit)
                .ToList();
        }


        internal int RunScopedPluginAttacks(
            HashGuessEngine engine,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (engine.RemainingUnknownCount == 0) return 0;

            int checkedCandidates = 0;

            var pluginGroups = KnownPaths
                .Where(p => p.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
                .GroupBy(ExtractPluginName)
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .ToList();

            char[] delimiters = { '-', '_' };

            var progressClock = Stopwatch.StartNew();
            void ReportThrottled(string stageName, int currentTotal, bool force = false)
            {
                if (force || progressClock.ElapsedMilliseconds >= 80)
                {
                    progress?.Report(engine.CreateProgress(stageName, currentTotal));
                    progressClock.Restart();
                }
            }

            // Extract global dynamic affixes from known LCU assets corpus (zero hardcoded words)
            var globalDynamicAffixes = ExtractDynamicAffixes(KnownPaths, limit: 500);

            foreach (var group in pluginGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) break;

                string plugin = group.Key;
                var pluginPaths = group.ToList();
                if (pluginPaths.Count == 0) continue;

                string stage = $"LCU Custom: dynamic scoped plugin {plugin}";
                ReportThrottled(stage, checkedCandidates, force: true);

                string source = $"Scoped plugin {plugin}";

                var dirGroups = pluginPaths
                    .GroupBy(p => PathUtils.NormalizeSeparators(Path.GetDirectoryName(p)))
                    .Where(g => !string.IsNullOrEmpty(g.Key))
                    .ToList();

                // Dynamically expand and mirror standard LCU directory hierarchies (/images/, /assets/, etc.)
                var expandedDirs = new HashSet<string>(dirGroups.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirGroups.Select(g => g.Key))
                {
                    if (d.Contains("/global/default/images/"))
                        expandedDirs.Add(d.Replace("/global/default/images/", "/global/default/"));
                    else if (d.Contains("/global/default/assets/"))
                        expandedDirs.Add(d.Replace("/global/default/assets/", "/global/default/"));
                    else if (d.Contains("/global/default/"))
                    {
                        expandedDirs.Add(d.Replace("/global/default/", "/global/default/images/"));
                        expandedDirs.Add(d.Replace("/global/default/", "/global/default/assets/"));
                    }
                }

                var dirs = expandedDirs.ToList();
                var basenamesWithExt = pluginPaths
                    .Select(p => (BaseName: Path.GetFileNameWithoutExtension(p), Ext: Path.GetExtension(p)))
                    .Distinct()
                    .ToList();

                // 1. Dynamic Intra-Plugin Directory Cross-Product (streaming & bounded)
                int crossBudget = 100_000;
                int crossCount = 0;
                foreach (var dir in dirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (engine.RemainingUnknownCount == 0 || crossCount >= crossBudget) break;
                    foreach (var item in basenamesWithExt)
                    {
                        engine.Check($"{dir}/{item.BaseName}{item.Ext}", HashGuessStrategy.WordlistVariant, source);
                        checkedCandidates++;
                        crossCount++;
                        if ((checkedCandidates & 0x1fff) == 0)
                            ReportThrottled(stage, checkedCandidates);
                        if (engine.RemainingUnknownCount == 0 || crossCount >= crossBudget) break;
                    }
                }

                // 2. Dynamic Affix Permutation (using dynamically harvested tokens from plugin & corpus)
                var pluginAffixes = ExtractDynamicAffixes(pluginPaths, limit: 500)
                    .Concat(globalDynamicAffixes.Take(500))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                int affixBudget = 100_000;
                int affixCount = 0;
                foreach (var dir in dirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (engine.RemainingUnknownCount == 0 || affixCount >= affixBudget) break;

                    var localItems = dirGroups.FirstOrDefault(g => g.Key == dir)?.Select(p => (BaseName: Path.GetFileNameWithoutExtension(p), Ext: Path.GetExtension(p))).Distinct().ToList()
                        ?? basenamesWithExt.Take(100).ToList();

                    foreach (var item in localItems)
                    {
                        string baseName = item.BaseName;
                        string ext = item.Ext;

                        foreach (string aff in pluginAffixes)
                        {
                            foreach (char d in delimiters)
                            {
                                engine.Check($"{dir}/{baseName}{d}{aff}{ext}", HashGuessStrategy.WordlistVariant, source);
                                engine.Check($"{dir}/{aff}{d}{baseName}{ext}", HashGuessStrategy.WordlistVariant, source);
                                checkedCandidates += 2;
                                affixCount += 2;
                                if ((checkedCandidates & 0x1fff) == 0)
                                    ReportThrottled(stage, checkedCandidates);
                                if (engine.RemainingUnknownCount == 0 || affixCount >= affixBudget) break;
                            }
                            if (engine.RemainingUnknownCount == 0 || affixCount >= affixBudget) break;
                        }
                        if (engine.RemainingUnknownCount == 0 || affixCount >= affixBudget) break;
                    }
                }

                // 3. Dynamic Numeric Sequence Extrapolation (discovers sequences and tests forward range)
                if (engine.RemainingUnknownCount > 0)
                {
                    var numberedPaths = pluginPaths.Where(p => Regex.IsMatch(Path.GetFileNameWithoutExtension(p), @"\d+")).Take(300);
                    foreach (var path in numberedPaths)
                    {
                        string dir = PathUtils.NormalizeSeparators(Path.GetDirectoryName(path));
                        string baseName = Path.GetFileNameWithoutExtension(path);
                        string ext = Path.GetExtension(path);
                        if (string.IsNullOrEmpty(dir)) continue;

                        var match = Regex.Match(baseName, @"\d+");
                        if (match.Success && int.TryParse(match.Value, out int seenNum))
                        {
                            string prefix = baseName[..match.Index];
                            string suffix = baseName[(match.Index + match.Length)..];
                            int maxRange = Math.Clamp(seenNum + 30, 20, 250);

                            for (int num = 0; num <= maxRange; num++)
                            {
                                string candidate = $"{dir}/{prefix}{num}{suffix}{ext}";
                                engine.Check(candidate, HashGuessStrategy.NumberVariant, source);
                                checkedCandidates++;
                                if ((checkedCandidates & 0x1fff) == 0)
                                    ReportThrottled(stage, checkedCandidates);
                                if (engine.RemainingUnknownCount == 0) break;
                            }
                        }
                        if (engine.RemainingUnknownCount == 0) break;
                    }
                }

                // 4. Dynamic Vocabulary Word Substitution (self-learning from plugin corpus)
                if (engine.RemainingUnknownCount > 0 && pluginPaths.Count >= 2)
                {
                    var pluginWords = HashGuessEngine.BuildWordlist(pluginPaths.Select(Path.GetFileName));
                    if (pluginWords.Count > 0)
                    {
                        int subCount1 = _SubstituteBasenameWords(
                            engine,
                            pluginPaths.Take(1000),
                            pluginWords.Take(200),
                            oldWordCount: 1,
                            newWordCount: 1,
                            cancellationToken,
                            candidateBudget: 100_000,
                            source: source,
                            progress: current => ReportThrottled(stage, checkedCandidates + current));
                        checkedCandidates += subCount1;
                    }
                }

                // 5. Dynamic UI Component & Resolution Synthesis (Figma exports, scaled sprites & resolution matrices)
                if (engine.RemainingUnknownCount > 0)
                {
                    string[] uiComponents = {
                        "icon", "frame", "border", "divider", "bg", "background", "btn", "button",
                        "mask", "overlay", "badge", "header", "footer", "panel", "card", "accent", "arrow", "chevron"
                    };

                    string[] dimensions = {
                        "18x18", "12x24", "10x10", "13x13", "20x20", "24x24", "32x32", "64x64", "92x92", "112x112", "128x128", "256x256"
                    };

                    string[] uiExts = { ".png", ".svg", ".webm", ".jpg" };

                    int uiBudget = 50_000;
                    int uiCount = 0;
                    foreach (var dir in dirs)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (engine.RemainingUnknownCount == 0 || uiCount >= uiBudget) break;

                        foreach (var comp in uiComponents)
                        {
                            foreach (var ext in uiExts)
                            {
                                foreach (var dim in dimensions)
                                {
                                    engine.Check($"{dir}/{comp}_{dim}{ext}", HashGuessStrategy.WordlistVariant, source);
                                    engine.Check($"{dir}/{comp}-{dim}{ext}", HashGuessStrategy.WordlistVariant, source);
                                    checkedCandidates += 2;
                                    uiCount += 2;
                                    if ((checkedCandidates & 0x1fff) == 0)
                                        ReportThrottled(stage, checkedCandidates);
                                    if (engine.RemainingUnknownCount == 0 || uiCount >= uiBudget) break;
                                }
                                if (engine.RemainingUnknownCount == 0 || uiCount >= uiBudget) break;
                            }
                            if (engine.RemainingUnknownCount == 0 || uiCount >= uiBudget) break;
                        }
                    }
                }
            }

            return checkedCandidates;
        }


        internal int GuessEvidenceFamilies(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            int candidateBudget = 1_000_000,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;

            const string prefix = "plugins/rcp-be-lol-game-data/global/default/v1/champion-chroma-images/";
            const string source = "LCU evidence-driven asset families";
            var directories = KnownPaths
                .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(path => PathUtils.NormalizeSeparators(Path.GetDirectoryName(path)))
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();

            int checkedCount = 0;
            foreach (string directory in directories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;

                int separator = directory.LastIndexOf('/');
                if (separator < 0 || separator + 1 >= directory.Length) continue;
                string championText = directory[(separator + 1)..];
                if (!int.TryParse(championText, out int championId)) continue;

                for (int suffix = 0; suffix <= 999; suffix++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;

                    Check(
                        engine,
                        $"{directory}/{championId}{suffix:000}.png",
                        HashGuessStrategy.LcuPattern,
                        source);
                    checkedCount++;
                    if ((checkedCount & 0x1fff) == 0) progress?.Invoke(checkedCount);
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }


        internal int GuessPluginAssetAliases(HashGuessEngine engine, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(engine);
            cancellationToken.ThrowIfCancellationRequested();
            if (engine.RemainingUnknownCount == 0) return 0;
            return CheckIter(engine, EnumeratePluginAssetAliases(cancellationToken),
                HashGuessStrategy.LcuPattern, "LCU plugin asset aliases", cancellationToken);
        }

        private IEnumerable<string> EnumeratePluginAssetAliases(CancellationToken cancellationToken)
        {
            const string prefix = "plugins/rcp-fe-lol-";
            const string scope = "/global/default/";
            foreach (string path in KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!path.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int index = path.IndexOf(scope, prefix.Length, StringComparison.Ordinal);
                if (index < 0) continue;
                string extension = Path.GetExtension(path);
                if (extension is not (".png" or ".jpg" or ".svg" or ".webm" or ".ogg")) continue;

                int fileStart = path.LastIndexOf('/') + 1;
                string name = path[fileStart..];
                // Separators in plugin and folder names are independent of the exported filename.
                if (name.Contains('-')) yield return path[..fileStart] + name.Replace('-', '_');
                if (name.Contains('_')) yield return path[..fileStart] + name.Replace('_', '-');

                if (extension == ".ogg" && path.StartsWith(prefix + "static-assets" + scope + "sounds/", StringComparison.Ordinal))
                {
                    const string marker = "-button-";
                    int start = name.IndexOf(marker, StringComparison.Ordinal);
                    const string suffix = "-click.ogg";
                    if (start >= 0 && start + marker.Length < name.Length - suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
                    {
                        string style = name[(start + marker.Length)..^suffix.Length];
                        yield return prefix + "static-assets" + scope + $"videos/{style}-button-particles.webm";
                    }
                }

                if (fileStart != index + scope.Length) continue;
                string root = path[..fileStart];
                string plugin = path[prefix.Length..index];
                switch (plugin, extension)
                {
                    case ("parties", ".webm") when name.Contains("position-", StringComparison.Ordinal):
                        yield return prefix + "clash" + scope + "assets/animations/videos/position-selector/" + name;
                        break;
                    case ("leagues", ".webm"):
                        yield return root + "videos/cherry-promotion/" + name;
                        break;
                    case ("leagues", ".ogg"):
                        yield return root + "sounds/cherry-promotion/" + name;
                        break;
                    case ("tft", ".svg"):
                        yield return root + "images/celebration-modal/" + name;
                        break;
                    case ("tft", ".png"):
                        yield return root + "images/tft-content-retier/" + name;
                        yield return root + "images/tft-loot-deprecation-modal/" + name;
                        break;
                    case ("navigation", ".png"):
                        yield return root + "tft-loot-deprecation-modal/" + name;
                        break;
                    case ("social", ".png"):
                        yield return root + "credibility-behavior-warning/" + name;
                        break;
                    case ("loot", ".svg"):
                        yield return root + "assets/loot_odds/" + name;
                        break;
                    case ("champ-select", ".png"):
                        if (name.StartsWith("position-", StringComparison.Ordinal))
                            yield return root + "images/champion-positions/" + name;
                        if (name.EndsWith("-background.png", StringComparison.Ordinal))
                            yield return root + "images/" + name[..^"-background.png".Length] + "/" + name;
                        if (name.StartsWith("class-icon-", StringComparison.Ordinal))
                            yield return prefix + "jade" + scope + "images/collections/role_" + name["class-icon-".Length..];
                        break;
                }
            }
        }

        private static readonly Regex DynamicDirLiteralRegex = new(
            @"[""'`]([a-z0-9_./-]{2,120})[""'`]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DynamicCssClassRegex = new(
            @"\.([a-z][a-z0-9_-]{2,48})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal int GuessDuplicateAssets(
            HashGuessEngine engine,
            string rootDirectory,
            CancellationToken cancellationToken,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (engine.RemainingUnknownCount == 0 || string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
                return 0;

            IReadOnlyDictionary<ulong, string> knownByHash = HashFile.Load();
            var copiesByChecksum = new Dictionary<ulong, List<string>>();
            var unresolved = new List<(ulong Hash, string Plugin, ulong Checksum)>();
            string[] wadPaths = FindWads(rootDirectory);

            foreach (string wadPath in wadPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string plugin = Path.GetFileName(Path.GetDirectoryName(wadPath));
                if (string.IsNullOrEmpty(plugin) || !plugin.StartsWith("rcp-", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using var wad = OpenWad(wadPath);
                    foreach (var (hash, chunk) in wad.Chunks)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (chunk.Compression == WadChunkCompression.Satellite || chunk.Checksum == 0 || chunk.UncompressedSize <= 0)
                            continue;

                        if (engine.UnknownHashes.Contains(hash))
                            unresolved.Add((hash, plugin.ToLowerInvariant(), chunk.Checksum));

                        if (knownByHash.TryGetValue(hash, out string knownPath))
                        {
                            if (!copiesByChecksum.TryGetValue(chunk.Checksum, out var list))
                                copiesByChecksum[chunk.Checksum] = list = new List<string>();
                            if (list.Count < 16) list.Add(knownPath);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logService?.LogDebug($"LCU duplicate assets skipped '{wadPath}': {exception.Message}");
                }
            }

            var matchedUnresolved = unresolved.Where(item => copiesByChecksum.ContainsKey(item.Checksum)).ToList();
            if (matchedUnresolved.Count == 0) return 0;

            var targetPlugins = matchedUnresolved.Select(item => item.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var knownDirsByPlugin = Corpus.GetOrCreate("lcu-dirs-by-plugin", paths =>
            {
                var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths)
                {
                    if (!path.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase)) continue;
                    string plugin = ExtractPluginName(path);
                    int lastSlash = path.LastIndexOf('/');
                    if (string.IsNullOrEmpty(plugin) || lastSlash <= 8 + plugin.Length) continue;
                    if (!map.TryGetValue(plugin, out var dirs))
                        map[plugin] = dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string dir = path[..lastSlash].ToLowerInvariant();
                    dirs.Add(dir);
                    if (dir.Contains("/global/default/images/", StringComparison.Ordinal))
                        dirs.Add(dir.Replace("/global/default/images/", "/global/default/", StringComparison.Ordinal));
                    else if (dir.Contains("/global/default/assets/", StringComparison.Ordinal))
                        dirs.Add(dir.Replace("/global/default/assets/", "/global/default/", StringComparison.Ordinal));
                    else if (dir.Contains("/global/default/", StringComparison.Ordinal))
                    {
                        dirs.Add(dir.Replace("/global/default/", "/global/default/images/", StringComparison.Ordinal));
                        dirs.Add(dir.Replace("/global/default/", "/global/default/assets/", StringComparison.Ordinal));
                    }
                }
                return map;
            });

            string[] corpusDirSegments = Corpus.GetOrCreate("lcu-fe-dir-segments", paths =>
            {
                var segments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths)
                {
                    if (!path.StartsWith("plugins/rcp-fe-", StringComparison.OrdinalIgnoreCase)) continue;
                    int scopeIndex = path.IndexOf("/global/default/", StringComparison.OrdinalIgnoreCase);
                    if (scopeIndex < 0) continue;
                    string tail = path[(scopeIndex + "/global/default/".Length)..];
                    int lastSlash = tail.LastIndexOf('/');
                    if (lastSlash <= 0) continue;
                    foreach (string segment in tail[..lastSlash].Split('/', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (segment.Length is >= 2 and <= 48 && !segment.Contains('.'))
                            segments.Add(segment.ToLowerInvariant());
                    }
                }
                return segments.ToArray();
            });

            // Harvest dynamic folder structures from JS/CSS/HTML only for plugins with checksum-matched unknowns.
            var dynamicTokensByPlugin = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var dynamicRelPathsByPlugin = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string wadPath in wadPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string plugin = Path.GetFileName(Path.GetDirectoryName(wadPath))?.ToLowerInvariant() ?? string.Empty;
                if (!targetPlugins.Contains(plugin)) continue;

                if (!dynamicTokensByPlugin.TryGetValue(plugin, out var tokens))
                    dynamicTokensByPlugin[plugin] = tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!dynamicRelPathsByPlugin.TryGetValue(plugin, out var relPaths))
                    dynamicRelPathsByPlugin[plugin] = relPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                try
                {
                    using var wad = OpenWad(wadPath);
                    foreach (var (hash, chunk) in wad.Chunks)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (chunk.Compression == WadChunkCompression.Satellite || chunk.UncompressedSize <= 0 || chunk.UncompressedSize > 10_000_000)
                            continue;
                        if (!knownByHash.TryGetValue(hash, out string knownPath)) continue;
                        if (!(knownPath.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                              knownPath.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                              knownPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (knownPath.Contains("/global/", StringComparison.OrdinalIgnoreCase) &&
                            !knownPath.Contains("/global/default/", StringComparison.OrdinalIgnoreCase))
                            continue;

                        using var owner = wad.LoadChunkDecompressed(chunk);
                        if (!TryDecodeWadText(owner.DangerousGetArray(), out string text)) continue;

                        foreach (Match match in DynamicDirLiteralRegex.Matches(text))
                        {
                            string value = match.Groups[1].Value.Trim('/').ToLowerInvariant();
                            if (value.Length < 2 || value.Length > 90) continue;
                            if (value.Contains('/'))
                            {
                                string[] parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
                                string current = string.Empty;
                                for (int i = 0; i < parts.Length; i++)
                                {
                                    if (parts[i].Contains('.')) break;
                                    current = current.Length == 0 ? parts[i] : current + "/" + parts[i];
                                    relPaths.Add(current);
                                    tokens.Add(parts[i]);
                                }
                            }
                            else if (!value.Contains('.'))
                            {
                                tokens.Add(value);
                            }
                        }

                        if (knownPath.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (Match match in DynamicCssClassRegex.Matches(text))
                            {
                                string cls = match.Groups[1].Value.ToLowerInvariant();
                                tokens.Add(cls);
                                int bem = cls.IndexOf("__", StringComparison.Ordinal);
                                if (bem > 1) tokens.Add(cls[..bem]);
                            }
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logService?.LogDebug($"LCU dynamic directory scan skipped '{wadPath}': {exception.Message}");
                }
            }

            const string source = "LCU duplicate assets";
            string[] rootSubfolders = { "", "images/", "assets/", "sounds/", "videos/", "audio/" };
            IReadOnlyList<string> wordlist = BuildWordlist();
            int checkedCount = 0;

            void TryCombined(string dir, string name)
            {
                engine.CheckCombined(dir, name, HashGuessStrategy.IdenticalContentCopy, source, 0);
                checkedCount++;
                if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
            }

            foreach (var (hash, plugin, checksum) in matchedUnresolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!engine.UnknownHashes.Contains(hash)) continue;
                var copies = copiesByChecksum[checksum];
                string baseRoot = $"plugins/{plugin}/global/default/";

                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var nameDirTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string copyPath in copies)
                {
                    int scopeIndex = copyPath.IndexOf("/global/", StringComparison.OrdinalIgnoreCase);
                    if (scopeIndex > 0)
                    {
                        Check(engine, $"plugins/{plugin}{copyPath[scopeIndex..].ToLowerInvariant()}", HashGuessStrategy.IdenticalContentCopy, source);
                        checkedCount++;
                        if (!engine.UnknownHashes.Contains(hash)) break;
                    }

                    string fileName = Path.GetFileName(copyPath).ToLowerInvariant();
                    if (string.IsNullOrEmpty(fileName)) continue;
                    names.Add(fileName);
                    if (fileName.Contains('-')) names.Add(fileName.Replace('-', '_'));
                    if (fileName.Contains('_')) names.Add(fileName.Replace('_', '-'));

                    string stem = Path.GetFileNameWithoutExtension(fileName);
                    string[] stemParts = stem.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int len = 1; len <= Math.Min(3, stemParts.Length); len++)
                    {
                        nameDirTokens.Add(string.Join('-', stemParts.Take(len)));
                        nameDirTokens.Add(string.Join('_', stemParts.Take(len)));
                    }
                }
                if (!engine.UnknownHashes.Contains(hash)) continue;

                var candidateDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    baseRoot.TrimEnd('/'),
                    baseRoot + "images",
                    baseRoot + "assets",
                    baseRoot + "sounds",
                    baseRoot + "videos"
                };

                knownDirsByPlugin.TryGetValue(plugin, out var pluginKnownDirs);
                if (pluginKnownDirs != null) candidateDirs.UnionWith(pluginKnownDirs);

                if (dynamicRelPathsByPlugin.TryGetValue(plugin, out var relPaths))
                {
                    foreach (string rel in relPaths)
                    foreach (string pre in rootSubfolders)
                        candidateDirs.Add(baseRoot + pre + rel);
                }

                var pluginTokens = new HashSet<string>(nameDirTokens, StringComparer.OrdinalIgnoreCase);
                if (dynamicTokensByPlugin.TryGetValue(plugin, out var harvestedTokens))
                    pluginTokens.UnionWith(harvestedTokens);

                foreach (string token in pluginTokens)
                {
                    foreach (string pre in rootSubfolders)
                        candidateDirs.Add(baseRoot + pre + token);
                }

                foreach (string seg in corpusDirSegments)
                {
                    candidateDirs.Add(baseRoot + seg);
                    candidateDirs.Add(baseRoot + "images/" + seg);
                    candidateDirs.Add(baseRoot + "assets/" + seg);
                }

                foreach (string dir in candidateDirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (string name in names)
                    {
                        TryCombined(dir, name);
                        if (!engine.UnknownHashes.Contains(hash)) break;
                    }
                    if (!engine.UnknownHashes.Contains(hash)) break;
                }
                if (!engine.UnknownHashes.Contains(hash) || pluginKnownDirs == null || pluginTokens.Count == 0) continue;

                // Stream 1-level child directories under shallow plugin roots without allocating a Cartesian HashSet.
                foreach (string knownDir in pluginKnownDirs)
                {
                    if (knownDir.Length <= baseRoot.Length) continue;
                    string tail = knownDir[baseRoot.Length..];
                    if (tail.Contains('/')) continue;
                    string dirWithSlash = knownDir + "/";
                    ReadOnlySpan<char> dirSpan = dirWithSlash.AsSpan();
                    foreach (string name in names)
                    {
                        string slashName = "/" + name;
                        ReadOnlySpan<char> nameSpan = slashName.AsSpan();
                        foreach (string token in pluginTokens)
                        {
                            if ((checkedCount & 0x3FFF) == 0)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                progress?.Invoke(checkedCount);
                            }
                            engine.CheckNormalizedParts(dirSpan, token.AsSpan(), nameSpan, HashGuessStrategy.IdenticalContentCopy, source);
                            checkedCount++;
                            if (!engine.UnknownHashes.Contains(hash)) break;
                        }
                        if (!engine.UnknownHashes.Contains(hash)) break;
                    }
                    if (!engine.UnknownHashes.Contains(hash)) break;
                }

                if (!engine.UnknownHashes.Contains(hash)) continue;

                // Test single-word subdirectories from the shared corpus wordlist under plugin root and images/.
                foreach (string pre in new[] { baseRoot, baseRoot + "images/" })
                {
                    ReadOnlySpan<char> preSpan = pre.AsSpan();
                    foreach (string name in names)
                    {
                        string slashName = "/" + name;
                        ReadOnlySpan<char> nameSpan = slashName.AsSpan();
                        foreach (string word in wordlist)
                        {
                            if ((checkedCount & 0x3FFF) == 0)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                progress?.Invoke(checkedCount);
                            }
                            engine.CheckNormalizedParts(preSpan, word.AsSpan(), nameSpan, HashGuessStrategy.IdenticalContentCopy, source);
                            checkedCount++;
                            if (!engine.UnknownHashes.Contains(hash)) break;
                        }
                        if (!engine.UnknownHashes.Contains(hash)) break;
                    }
                    if (!engine.UnknownHashes.Contains(hash)) break;
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        internal int RunCustomAttacks(
            HashGuessEngine engine,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IReadOnlySet<string> selectedSubMethods = null,
            string rootDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(engine);

            int checkedCandidates = 0;
            bool ShouldRun(string subId) => selectedSubMethods == null || selectedSubMethods.Contains(subId);

            var customProgressClock = Stopwatch.StartNew();
            void ReportCustomThrottled(string stageName, int currentTotal)
            {
                if (customProgressClock.ElapsedMilliseconds >= 80)
                {
                    progress?.Report(engine.CreateProgress(stageName, currentTotal));
                    customProgressClock.Restart();
                }
            }

            if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-custom-aliases"))
            {
                progress?.Report(engine.CreateProgress("LCU Custom: plugin asset aliases", checkedCandidates));
                checkedCandidates += GuessPluginAssetAliases(engine, cancellationToken);
            }

            if (engine.RemainingUnknownCount > 0 && !string.IsNullOrWhiteSpace(rootDirectory) && ShouldRun("lcu-custom-duplicates"))
            {
                string stage = "LCU Custom: duplicate assets";
                progress?.Report(engine.CreateProgress(stage, checkedCandidates));
                int progressOffset = checkedCandidates;
                checkedCandidates += GuessDuplicateAssets(
                    engine,
                    rootDirectory,
                    cancellationToken,
                    current => ReportCustomThrottled(stage, progressOffset + current));
            }

            // Phase 1: Evidence-driven stable asset families discovered from unresolved inventories.
            if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-custom-families"))
            {
                string stage = "LCU Custom: evidence-driven families";
                progress?.Report(engine.CreateProgress(stage, checkedCandidates));
                int progressOffset = checkedCandidates;
                int count = GuessEvidenceFamilies(
                    engine,
                    cancellationToken,
                    progress: current => ReportCustomThrottled(stage, progressOffset + current));
                checkedCandidates += count;
            }

            // Phase 2: High-precision Scoped Plugin Engine (Intra-directory cross-product, scoped modifiers, scoped substitutions)
            if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-custom-scoped"))
            {
                int count = RunScopedPluginAttacks(engine, progress, cancellationToken);
                checkedCandidates += count;
            }

            // Phase 3: Deep Directory Mirroring (/images/, /assets/, root)
            if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-custom-mirroring"))
            {
                string stage = "LCU Custom: Directory mirroring";
                progress?.Report(engine.CreateProgress(stage, checkedCandidates));
                int count = MirrorDirectories(
                    engine,
                    cancellationToken,
                    candidateBudget: int.MaxValue,
                    progress: current => ReportCustomThrottled(stage, checkedCandidates + current));
                checkedCandidates += count;
            }

            // Phase 4: Universal Modifier Matrix across all plugins
            if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-custom-modifiers"))
            {
                string stage = "LCU Custom: Universal modifier attack";
                progress?.Report(engine.CreateProgress(stage, checkedCandidates));
                int count = UniversalPluginModifierAttack(
                    engine,
                    cancellationToken,
                    pluginPattern: "rcp-*",
                    progress: current => ReportCustomThrottled(stage, checkedCandidates + current));
                checkedCandidates += count;
            }

            return checkedCandidates;
        }

    }
}
