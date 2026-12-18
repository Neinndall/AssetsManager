using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AssetsManager.Services.Hashes;
using AssetsManager.Views.Models.Hashes;

namespace AssetsManager.Services.Hashes.Guessers.Game
{
    internal sealed partial class GameHashGuesser
    {
        internal int GuessScriptFamilyAliases(HashGuessEngine engine, CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            cancellationToken.ThrowIfCancellationRequested();
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;
            var families = Corpus.GetOrCreate("character-script-families", paths =>
            {
                var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!path.StartsWith("data/characters/", StringComparison.Ordinal) ||
                        !path.EndsWith(".luabin64", StringComparison.Ordinal) && !path.EndsWith(".preload", StringComparison.Ordinal)) continue;
                    string[] parts = path.Split('/');
                    if (parts.Length != 5 || parts[3] != "spells") continue;
                    if (!owners.TryGetValue(parts[2], out var names)) owners[parts[2]] = names = new HashSet<string>(StringComparer.Ordinal);
                    names.Add(parts[4][..parts[4].LastIndexOf('.')]);
                }
                var result = new List<(string Owner, string[] Names)>();
                foreach (var group in owners.GroupBy(pair => pair.Key[(pair.Key.LastIndexOf('_') + 1)..], StringComparer.Ordinal))
                {
                    if (group.Count() < 2) continue;
                    string[] names = group.SelectMany(pair => pair.Value.Select(name =>
                            name.StartsWith(pair.Key + "_", StringComparison.Ordinal) ? name[(pair.Key.Length + 1)..] : name))
                        .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
                    foreach (var owner in group.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    {
                        // Require examples of this owner's naming convention before borrowing family names.
                        if (owner.Value.Count(name => name.StartsWith(owner.Key + "_", StringComparison.Ordinal)) >= 3)
                            result.Add((owner.Key, names));
                    }
                }
                return result;
            });
            int checkedCandidates = 0;
            string[] scriptExtensions = { ".luabin64", ".preload" };
            foreach (var (owner, names) in families)
            {
                string prefix = $"data/characters/{owner}/spells/{owner}_";
                foreach (string name in names)
                foreach (string extension in scriptExtensions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= candidateBudget || engine.RemainingUnknownCount == 0) return checkedCandidates;
                    engine.CheckNormalizedParts(prefix, name, extension, HashGuessStrategy.CharacterTemplate,
                        "GAME learned character script family");
                    if ((++checkedCandidates & 0x3fff) == 0) progress?.Invoke(checkedCandidates);
                }
            }
            progress?.Invoke(checkedCandidates);
            return checkedCandidates;
        }

        internal int GuessMapGeometrySiblings(HashGuessEngine engine, CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            cancellationToken.ThrowIfCancellationRequested();
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;

            var geometryPaths = Corpus.GetOrCreate("map-geometry-sibling-paths", paths => paths
                .Where(path => path.StartsWith("data/maps/mapgeometry/", StringComparison.Ordinal) &&
                    path.EndsWith(".mapgeo", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray());
            int checkedCandidates = 0;
            // Preserve the original region pass first, even with a limited budget.
            foreach (string geometryPath in geometryPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCandidates >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                engine.CheckPrefixSuffix(geometryPath.AsSpan(0, geometryPath.Length - ".mapgeo".Length),
                    ".navregions", HashGuessStrategy.ExtensionVariant, "GAME map geometry companion");
                if ((++checkedCandidates & 0xff) == 0) progress?.Invoke(checkedCandidates);
            }
            foreach (string geometryPath in geometryPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCandidates >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                engine.Check(NavigationTexturePath(geometryPath["data/".Length..^".mapgeo".Length]),
                    HashGuessStrategy.ExtensionVariant, "GAME map navigation texture");
                if ((++checkedCandidates & 0xff) == 0) progress?.Invoke(checkedCandidates);
            }
            progress?.Invoke(checkedCandidates);
            return checkedCandidates;
        }

        private static string NavigationTexturePath(string geometryBase) => $"assets/maps/navsdf/{geometryBase}.tex";

        internal IReadOnlyList<string> GetCharacters() =>
            Corpus.GetOrCreate("characters", values => values
                .Select(path => Regex.Match(path, @"^(?:assets/|data/)?characters/([^/.]+)(?:/|$)", RegexOptions.IgnoreCase))
                .Where(match => match.Success)
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList());

        internal IEnumerable<HashGuessCandidate> SubstituteNumbers(int maximum = 100, int? digits = null, bool inferDigits = false) =>
            GenerateNumberCandidates(maximum, int.MaxValue, digits, inferDigits, includeCommonPadding: false);

        internal int SubstituteNumbers(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            int maximum = 100,
            int? digits = null,
            Action<int> progress = null) =>
            base._SubstituteNumbers(
                engine,
                KnownPaths,
                maximum,
                digits,
                inferDigits: false,
                cancellationToken: cancellationToken,
                source: "Generated numeric variant",
                progress: progress);

        protected override bool AnchorNumberMatchesToFileName => true;

        internal int SubstituteBasicPaddedNumbers(HashGuessEngine engine, CancellationToken cancellationToken,
            int maximum = 200, Action<int> progress = null)
        {
            var unpadded = Corpus.GetOrCreate("game-basic-unpadded-number-formats",
                _ => BuildNumberFormats(KnownPaths, null).ToHashSet(StringComparer.Ordinal));
            return _SubstituteNumbers(engine, KnownPaths, maximum, digits: 2, inferDigits: false,
                cancellationToken, "Generated numeric variant", progress, unpadded);
        }

        internal int GuessLearnedPaddedNumbers(HashGuessEngine engine, CancellationToken cancellationToken,
            int maximum = 200, int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (maximum <= 0 || candidateBudget <= 0 || engine.RemainingUnknownCount == 0) return 0;
            var formats = Corpus.GetOrCreate("game-learned-padded-number-formats", paths =>
            {
                var learned = new HashSet<(string Prefix, string Suffix, int Width)>();
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int start = path.LastIndexOf('/') + 1;
                    for (int at = start; at < path.Length;)
                    {
                        if (!char.IsAsciiDigit(path[at])) { at++; continue; }
                        int end = at + 1;
                        while (end < path.Length && char.IsAsciiDigit(path[end])) end++;
                        if (end - at is >= 3 and <= 6 && path[at] == '0')
                            learned.Add((path[..at], path[end..], end - at));
                        at = end;
                    }
                }
                return learned.OrderBy(f => f.Prefix, StringComparer.Ordinal).ThenBy(f => f.Suffix, StringComparer.Ordinal)
                    .ThenBy(f => f.Width).ToArray();
            });
            var numbers = formats.Select(f => f.Width).Distinct().ToDictionary(width => width,
                width => Enumerable.Range(0, maximum).Select(value => value.ToString("D" + width, CultureInfo.InvariantCulture)).ToArray());
            int checkedCount = 0;
            foreach (var format in formats)
            foreach (string value in numbers[format.Width])
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return Finish();
                engine.CheckNormalizedParts(format.Prefix, value,
                    format.Suffix, HashGuessStrategy.NumberVariant, "GAME learned numeric padding");
                if ((++checkedCount & 0xff) == 0) progress?.Invoke(checkedCount);
            }
            if (checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
                checkedCount += SubstituteYears(engine, cancellationToken, candidateBudget - checkedCount,
                    c => progress?.Invoke(checkedCount + c));
            return Finish();
            int Finish() { progress?.Invoke(checkedCount); return checkedCount; }
        }

        private static readonly Regex PathYearRegex = new(@"(?<!\d)(20[12]\d)(?!\d)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal int SubstituteYears(HashGuessEngine engine, CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidateBudget <= 0 || engine.RemainingUnknownCount == 0) return 0;

            // Year tokens often repeat in both directory and filename (e.g. season2025eos/season2025eos_*),
            // so synchronized replacement catches new-season assets missed by single-number substitution.
            var yearPaths = Corpus.GetOrCreate("game-basic-year-paths", paths =>
            {
                var list = new List<(string Path, string[] Years)>();
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    MatchCollection matches = PathYearRegex.Matches(path);
                    if (matches.Count == 0) continue;
                    var years = new HashSet<string>(StringComparer.Ordinal);
                    foreach (Match match in matches) years.Add(match.Groups[1].Value);
                    list.Add((path, years.ToArray()));
                }
                return list.ToArray();
            });

            int checkedCount = 0;
            int[] offsets = { 1, 2, -1 };
            foreach (var (path, years) in yearPaths)
            {
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                foreach (string yearText in years)
                {
                    if (!int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out int year)) continue;
                    foreach (int delta in offsets)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) goto Done;
                        string nextYear = (year + delta).ToString(CultureInfo.InvariantCulture);
                        string candidate = path.Replace(yearText, nextYear, StringComparison.Ordinal);
                        engine.CheckNormalizedPath(candidate, HashGuessStrategy.NumberVariant, "GAME year substitution");
                        checkedCount++;
                        if (candidate.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) &&
                            checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
                        {
                            engine.CheckNormalizedParts(candidate.AsSpan(0, candidate.Length - 4), ".tex",
                                ReadOnlySpan<char>.Empty, HashGuessStrategy.NumberVariant, "GAME year substitution");
                            checkedCount++;
                        }
                        if ((checkedCount & 0xff) == 0) progress?.Invoke(checkedCount);
                    }
                }
            }

            Done:
            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        internal int CheckBasenamePrefixes(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            IEnumerable<string> prefixes = null,
            int candidateBudget = int.MaxValue,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0) return 0;

            string[] values = (prefixes ?? new[] { "2x_", "2x_sd_", "4x_", "4x_sd_", "sd_", "tft_", "common_", "base_", "sru_", "icon_" })
                .Select(prefix => prefix ?? string.Empty)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            int checkedCount = 0;
            foreach (string path in KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int separator = path.LastIndexOf('/');
                ReadOnlySpan<char> directory = separator >= 0 ? path.AsSpan(0, separator + 1) : ReadOnlySpan<char>.Empty;
                ReadOnlySpan<char> basename = separator >= 0 ? path.AsSpan(separator + 1) : path.AsSpan();

                foreach (string prefix in values)
                {
                    engine.CheckNormalizedParts(
                        directory,
                        prefix.AsSpan(),
                        basename,
                        HashGuessStrategy.PrefixVariant,
                        "GAME basename prefixes");
                    checkedCount++;
                    if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return checkedCount;
                }
            }

            return checkedCount;
        }

        internal int RemoveBasenameTokens(HashGuessEngine engine, CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;
            int checkedCount = 0;
            foreach (string path in KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!path.EndsWith(".tex", StringComparison.Ordinal) && !path.EndsWith(".dds", StringComparison.Ordinal) &&
                    !path.EndsWith(".anm", StringComparison.Ordinal)) continue;
                int start = path.LastIndexOf('/') + 1;
                int end = path.IndexOf('.', start);
                for (int tokenStart = start; tokenStart < end;)
                {
                    int separator = path.IndexOf('_', tokenStart, end - tokenStart);
                    int tokenEnd = separator < 0 ? end : separator;
                    if (tokenEnd > tokenStart && (separator >= 0 || tokenStart > start))
                    {
                        int cutStart = separator >= 0 ? tokenStart : tokenStart - 1;
                        int cutEnd = separator >= 0 ? separator + 1 : tokenEnd;
                        if (cutEnd - cutStart >= end - start) { tokenStart = tokenEnd + 1; continue; }
                        engine.CheckNormalizedParts(path.AsSpan(0, cutStart), ReadOnlySpan<char>.Empty, path.AsSpan(cutEnd),
                            HashGuessStrategy.WordlistVariant, "GAME basename token removal");
                        checkedCount++;
                        if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                        if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return checkedCount;
                    }
                    tokenStart = tokenEnd + 1;
                }
                int counter = end;
                while (counter > start && char.IsAsciiDigit(path[counter - 1])) counter--;
                if (counter < end && counter > start && char.IsAsciiLetter(path[counter - 1]))
                {
                    engine.CheckNormalizedParts(path.AsSpan(0, counter), ReadOnlySpan<char>.Empty, path.AsSpan(end),
                        HashGuessStrategy.WordlistVariant, "GAME basename token removal");
                    checkedCount++;
                    if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return checkedCount;
                }
            }
            return checkedCount;
        }

        internal int SubstituteLang(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            string source = "Generated locale variant",
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);

            string[] langs =
            {
                "ar_ae", "ar_eg", "cs_cz", "de_de", "el_gr", "en_au", "en_gb", "en_ph", "en_pl", "en_sg",
                "en_us", "es_ar", "es_es", "es_mx", "fr_fr", "hu_hu", "id_id", "it_it", "ja_jp", "ko_kr",
                "ms_my", "pl_pl", "pt_br", "ro_ro", "ru_ru", "th_th", "tr_tr", "vi_vn", "vn_vn", "zh_cn",
                "zh_my", "zh_tw"
            };
            var langsRegex = new Regex($"({string.Join("|", langs)})", RegexOptions.Compiled);

            IReadOnlyList<string> formats = Corpus.GetOrCreate("game-locale-formats", known => known
                .Where(path => langsRegex.IsMatch(path))
                .Select(path => langsRegex.Replace(path, "{}"))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList());

            int checkedCount = 0;
            foreach (string format in ProgressIterator(formats, value => value, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                int marker = format.IndexOf("{}", StringComparison.Ordinal);
                if (marker < 0) continue;
                ReadOnlySpan<char> formatPrefix = format.AsSpan(0, marker);
                ReadOnlySpan<char> formatSuffix = format.AsSpan(marker + 2);

                foreach (string lang in langs)
                {
                    engine.CheckNormalizedParts(
                        formatPrefix,
                        lang.AsSpan(),
                        formatSuffix,
                        HashGuessStrategy.LanguageVariant,
                        source);
                    checkedCount++;
                }

                if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                if (engine.RemainingUnknownCount == 0) break;
            }

            return checkedCount;
        }

        internal int GuessFromLcuHashes(
            HashGuessEngine engine,
            HashGuesser lcuGuesser,
            CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(lcuGuesser);
            if (lcuGuesser.Domain != HashGuessDomain.Lcu)
                throw new ArgumentException("GAME cross-domain guessing requires an LCU guesser.", nameof(lcuGuesser));
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0) return 0;

            const string source = "GAME from LCU hashes";
            const string pluginPrefix = "plugins/rcp-be-lol-game-data/global/default/";
            int checkedCount = 0;
            foreach (string lcuPath in lcuGuesser.KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;

                if (!lcuPath.StartsWith(pluginPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                ReadOnlySpan<char> rel = lcuPath.AsSpan(pluginPrefix.Length);
                if (!rel.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) &&
                    !rel.StartsWith("data/", StringComparison.OrdinalIgnoreCase)) continue;

                int dot = rel.LastIndexOf('.');
                if (dot <= 0) continue;

                ReadOnlySpan<char> stem = rel[..dot];
                ReadOnlySpan<char> ext = rel[(dot + 1)..];

                if (ext.Equals("png", StringComparison.OrdinalIgnoreCase) || ext.Equals("jpg", StringComparison.OrdinalIgnoreCase))
                {
                    engine.CheckNormalizedParts(stem, ReadOnlySpan<char>.Empty, ".dds".AsSpan(), HashGuessStrategy.CrossDomainGame, source);
                    checkedCount++;
                    if (checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
                    {
                        engine.CheckNormalizedParts(stem, ReadOnlySpan<char>.Empty, ".tex".AsSpan(), HashGuessStrategy.CrossDomainGame, source);
                        checkedCount++;
                    }
                    // Some GAME UI assets retain their original client image format.
                    if (checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
                    {
                        engine.CheckNormalizedParts(rel, ReadOnlySpan<char>.Empty, ReadOnlySpan<char>.Empty, HashGuessStrategy.CrossDomainGame, source);
                        checkedCount++;
                    }
                }
                else if (ext.Equals("json", StringComparison.OrdinalIgnoreCase))
                {
                    engine.CheckNormalizedParts(stem, ReadOnlySpan<char>.Empty, ".json".AsSpan(), HashGuessStrategy.CrossDomainGame, source);
                    checkedCount++;
                }

                if ((checkedCount & 0x1fff) == 0)
                {
                    progress?.Invoke(checkedCount);
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        internal int GuessCharactersFiles(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            IEnumerable<string> characters = null,
            int candidateBudget = int.MaxValue,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0) return 0;

            IReadOnlyList<string> rawCharacters = (characters ?? GetCharacters())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList();

            var characterList = new List<string>(rawCharacters);
            var characterNames = new HashSet<string>(rawCharacters, StringComparer.OrdinalIgnoreCase);
            foreach (string ch in rawCharacters)
            {
                if (!ch.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) &&
                    !ch.StartsWith("pet", StringComparison.OrdinalIgnoreCase))
                {
                    string alias = $"jade_{ch}";
                    if (characterNames.Add(alias)) characterList.Add(alias);
                }
            }

            IReadOnlyList<string> HudIcons2dBasenames = Corpus.GetOrCreate(
                "hud-icons2d-basenames",
                knownPaths => knownPaths
                    .Where(path => path.Contains("/hud/icons2d/", StringComparison.OrdinalIgnoreCase))
                    .Select(path => path[(path.LastIndexOf('/') + 1)..])
                    .Where(baseName => baseName.Contains('.'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToList());
            IReadOnlyDictionary<string, List<string>> JadeChampFiles = Corpus.GetOrCreate(
                "jade-champ-files",
                knownPaths => BuildJadeChampFiles(knownPaths));
            IReadOnlyDictionary<string, RecallContext> RecallContexts = Corpus.GetOrCreate(
                "recall-contexts",
                BuildRecallContexts);
            var borrowedJadeTextures = Corpus.GetOrCreate("jade-borrowed-body-textures", BuildJadeBorrowedBodyTextures);

            int checkedCount = 0;
            const string source = "GAME character files";
            const HashGuessStrategy strategy = HashGuessStrategy.CharacterTemplate;
            Span<char> pathBuf = stackalloc char[384];
            int w = 0;
            var emittedCharacterPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool CheckSpan(ReadOnlySpan<char> path)
            {
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return false;
                cancellationToken.ThrowIfCancellationRequested();
                engine.CheckNormalizedPath(path, strategy, source);
                checkedCount++;
                if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                return true;
            }

            int CheckCharacterPaths(IEnumerable<string> paths)
            {
                int remaining = candidateBudget == int.MaxValue ? int.MaxValue : candidateBudget - checkedCount;
                if (remaining <= 0 || engine.RemainingUnknownCount == 0) return 0;
                IEnumerable<HashGuessCandidate> candidatesToCheck = paths.Select(
                    path => new HashGuessCandidate(path, HashGuessStrategy.CharacterTemplate))
                    .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Path) && emittedCharacterPaths.Add(candidate.Path));
                if (remaining != int.MaxValue) candidatesToCheck = candidatesToCheck.Take(remaining);
                int checkedPaths = CheckIter(engine, candidatesToCheck, source, cancellationToken);
                progress?.Invoke(checkedCount + checkedPaths);
                return checkedPaths;
            }

            ReadOnlySpan<string> abilities = ["", "p", "q", "w", "e", "r"];
            ReadOnlySpan<string> numbers = ["", "1", "2", "3", "4"];
            ReadOnlySpan<string> suffixes = ["", "_passive"];
            ReadOnlySpan<string> tiers = ["starter", "signature", "premium", "base"];
            const int nskins = 400;

            foreach (string character in ProgressIterator(characterList, value => value, cancellationToken))
            {
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;

                // Root and base files
                ReadOnlySpan<string> fixedPatterns = [
                    $"data/characters/{character}/skins/root.bin",
                    $"data/characters/{character}/skins/base/{character}.skl",
                    $"data/characters/{character}/skins/base/{character}.skn",
                    $"data/characters/{character}/skins/base/{character}_tx_cm.dds",
                    $"data/characters/{character}/tiers/root.bin",
                    $"data/characters/{character}/animations/shared.bin",
                    $"data/characters/{character}/animations/root.bin",
                    $"data/characters/{character}/{character}.bin",
                    $"data/characters/{character}/{character}.ddf",
                    $"data/characters/{character}/hud/{character}_circle.dds",
                    $"data/characters/{character}/hud/{character}_square.dds",
                    $"assets/characters/{character}/animations/shared.bin",
                    $"assets/characters/{character}/animations/root.bin",
                    $"assets/characters/{character}/hud/{character}_circle.dds",
                    $"assets/characters/{character}/hud/{character}_circle.tex",
                    $"assets/characters/{character}/hud/{character}_circle_classic.tex",
                    $"assets/characters/{character}/hud/{character}_square.dds",
                    $"assets/characters/{character}/hud/{character}_square.tex",
                    $"assets/characters/{character}/hud/{character}_square_301.tex",
                    $"assets/characters/{character}/skins/base/{character}.skn",
                    $"assets/characters/{character}/skins/base/{character}.skl",
                    $"assets/characters/{character}/skins/base/{character}_base_tx_cm.tex",
                    $"assets/characters/{character}/skins/base/{character}_base_tx_gm.tex",
                    $"assets/characters/{character}/skins/base/{character}loadscreen.tex",
                    $"assets/characters/{character}/skins/base/{character}_loadscreen.tex",
                    $"assets/characters/{character}/hud/{character}_circle_tobacco.tex",
                    $"assets/characters/{character}/hud/{character}_square_tobacco.tex",
                    $"assets/characters/{character}/skins/base/{character}loadscreen_tobacco.tex",
                    $"assets/characters/{character}/skins/base/{character}_loadscreen_tobacco.tex",
                    $"assets/characters/{character}/skins/base/{character}_base_cubemap.dds",
                    $"characters/{character}"
                ];
                foreach (string fixedPath in fixedPatterns)
                {
                    if (!CheckSpan(fixedPath.AsSpan())) goto ChampionDone;
                }

                // Skins, animations, HUD icons, loadscreens and textures
                for (int skin = 0; skin < nskins; skin++)
                {
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/skins/skin{skin}.bin", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/animations/skin{skin}.bin", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/hud/{character}_circle_{skin}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/hud/{character}_square_{skin}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}loadscreen_{skin}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_loadscreen_{skin}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}loadscreen_{skin}_le.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_loadscreen_{skin}_le.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_skin{skin:D2}.skn", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_skin{skin:D2}.skl", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_skin{skin:D2}_tx_cm.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/{character}_skin{skin:D2}_tx_cm.dds", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;

                    foreach (string tier in tiers)
                    {
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin:D2}/ui/{character}_skin{skin:D2}_loadscreen_augments_border_{tier}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                    }

                    if (skin is >= 1 and <= 9)
                    {
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/skins/skin{skin:D2}.bin", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/animations/skin{skin:D2}.bin", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                        foreach (string tier in tiers)
                        {
                            if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/skins/skin{skin}/ui/{character}_skin{skin}_loadscreen_augments_border_{tier}.tex", out w) && !CheckSpan(pathBuf[..w])) goto ChampionDone;
                        }
                    }
                }

                // Ability icons
                foreach (string ability in abilities)
                {
                    foreach (string number in numbers)
                    {
                        foreach (string suffix in suffixes)
                        {
                            if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/hud/icons2d/{character}_{ability}{number}{suffix}.dds", out w))
                                if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                            if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/hud/icons2d/{character}_{ability}{number}{suffix}.tex", out w))
                                if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                        }
                    }
                }

                // Shared HUD icons
                foreach (string baseName in HudIcons2dBasenames)
                {
                    if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"assets/characters/{character}/hud/icons2d/{baseName}", out w))
                        if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                }

                // Jade character files projection
                if (!character.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) &&
                    JadeChampFiles.TryGetValue(character, out List<string> champFiles))
                {
                    foreach (string knownPath in champFiles)
                    {
                        const string assetsMarker = "assets/characters/";
                        const string dataMarker = "data/characters/";
                        string marker = knownPath.StartsWith(assetsMarker, StringComparison.OrdinalIgnoreCase) ? assetsMarker : dataMarker;
                        string subpath = knownPath[(marker.Length + character.Length)..];

                        // Candidate 1: same subpath under jade_{character} (plus .dds -> .tex for migrated Jade textures)
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"{marker}jade_{character}{subpath}", out w))
                            if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                        if (subpath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) &&
                            pathBuf.TryWrite(CultureInfo.InvariantCulture, $"{marker}jade_{character}{subpath.AsSpan(0, subpath.Length - 4)}.tex", out w))
                            if (!CheckSpan(pathBuf[..w])) goto ChampionDone;

                        const string baseAnimationsMarker = "/skins/base/animations/";
                        if (subpath.StartsWith(baseAnimationsMarker, StringComparison.OrdinalIgnoreCase))
                        {
                            ReadOnlySpan<char> animRelative = subpath.AsSpan(baseAnimationsMarker.Length);
                            if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"{marker}jade_{character}/animations/{animRelative}", out w))
                                if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                        }

                        // Child models can retain the parent character's name in their filenames.
                        int lastSlash = subpath.LastIndexOf('/');
                        if (lastSlash >= 0)
                        {
                            string folder = subpath[..(lastSlash + 1)];
                            string filename = subpath[(lastSlash + 1)..];
                            int nameSeparator = filename.IndexOf('_');
                            if (filename.StartsWith(character, StringComparison.OrdinalIgnoreCase) ||
                                (nameSeparator > 0 && character.AsSpan().StartsWith(
                                    filename.AsSpan(0, nameSeparator), StringComparison.OrdinalIgnoreCase)))
                            {
                                if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"{marker}jade_{character}{folder}jade_{filename}", out w))
                                    if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                            }
                        }
                    }
                }

                string originalCharacter = character.StartsWith("jade_", StringComparison.OrdinalIgnoreCase)
                    ? character[5..] : character;
                if (borrowedJadeTextures.TryGetValue(originalCharacter, out List<string> borrowedTextures))
                    checkedCount += CheckCharacterPaths(borrowedTextures);

                // Recall textures
                if (RecallContexts.TryGetValue(character, out RecallContext recallContext))
                {
                    checkedCount += CheckCharacterPaths(
                        recallContext.Lines.SelectMany(WalkRecallTextureLine));
                    if (recallContext.DarkFolders.Count > 0 && recallContext.Themes.Count > 0)
                    {
                        checkedCount += CheckCharacterPaths(
                            from folder in recallContext.DarkFolders
                            from theme in recallContext.Themes
                            from number in Enumerable.Range(1, 5)
                            from candidate in RecallFileCandidates(folder, $"{character}_{theme}", number)
                            select candidate);
                    }
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                }

                // Pet tiers and themes
                if (character.StartsWith("pet", StringComparison.OrdinalIgnoreCase))
                {
                    for (int tier = 0; tier < 10; tier++)
                    {
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/tiers/tier{tier}.bin", out w))
                            if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                    }

                    IReadOnlyDictionary<string, IReadOnlyList<string>> themesByPet =
                        GetDynamicPetThemeNames(cancellationToken);
                    IReadOnlyList<string> petThemes = themesByPet.TryGetValue(
                        character,
                        out IReadOnlyList<string> observedThemes)
                        ? observedThemes
                        : new[] { "base" };

                    foreach (string theme in petThemes)
                    {
                        if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/themes/{theme}/root.bin", out w))
                            if (!CheckSpan(pathBuf[..w])) goto ChampionDone;

                        for (int tier = 1; tier <= 3; tier++)
                        {
                            if (pathBuf.TryWrite(CultureInfo.InvariantCulture, $"data/characters/{character}/themes/{theme}/tier{tier}.bin", out w))
                                if (!CheckSpan(pathBuf[..w])) goto ChampionDone;
                        }
                    }
                }

            ChampionDone:
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
            }

            if (checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
                checkedCount += GuessPortraitVariants(engine, cancellationToken, characterList, candidateBudget - checkedCount,
                    count => progress?.Invoke(checkedCount + count));
            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        internal int GuessPortraitVariants(HashGuessEngine engine, CancellationToken cancellationToken,
            IEnumerable<string> characters = null, int candidateBudget = int.MaxValue, Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0 || engine.RemainingUnknownCount == 0) return 0;
            var index = Corpus.GetOrCreate("portrait-variant-context", paths =>
            {
                var skins = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
                var variants = new HashSet<(string Kind, string Variant, string Extension)>();
                var skinPattern = new Regex(@"^(?:data|assets)/characters/([^/]+)/skins/skin([0-9]+)\.bin$", RegexOptions.CultureInvariant);
                var portraitPattern = new Regex(@"/hud/[^/]+_(circle|square)_([0-9]+)_([a-z0-9_]+)\.(tex|dds)$", RegexOptions.CultureInvariant);
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (path.Contains("/hud/", StringComparison.Ordinal))
                    {
                        Match portrait = portraitPattern.Match(path);
                        if (portrait.Success) variants.Add((portrait.Groups[1].Value, portrait.Groups[3].Value, portrait.Groups[4].Value));
                    }
                    if (!path.EndsWith(".bin", StringComparison.Ordinal) || !path.Contains("/skins/skin", StringComparison.Ordinal)) continue;
                    Match skin = skinPattern.Match(path);
                    if (!skin.Success || !int.TryParse(skin.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) continue;
                    if (!skins.TryGetValue(skin.Groups[1].Value, out var numbers)) skins[skin.Groups[1].Value] = numbers = new();
                    numbers.Add(number);
                }
                return (Skins: skins.ToDictionary(pair => pair.Key, pair => pair.Value.Order().ToArray(), StringComparer.OrdinalIgnoreCase),
                    Variants: variants.OrderBy(value => value.Kind, StringComparer.Ordinal).ThenBy(value => value.Variant, StringComparer.Ordinal)
                        .ThenBy(value => value.Extension, StringComparer.Ordinal).ToArray());
            });
            int checkedCount = 0;
            Span<char> pathBuffer = stackalloc char[512];
            foreach (string value in (characters ?? GetCharacters()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
            {
                string character = value.ToLowerInvariant();
                if (!index.Skins.TryGetValue(character, out int[] skins)) continue;
                foreach (int skin in skins)
                foreach (var variant in index.Variants)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (pathBuffer.TryWrite(CultureInfo.InvariantCulture,
                        $"assets/characters/{character}/hud/{character}_{variant.Kind}_{skin}_{variant.Variant}.{variant.Extension}", out int length))
                        engine.CheckNormalizedPath(pathBuffer[..length], HashGuessStrategy.CharacterTemplate, "GAME learned portrait variants");
                    else
                        engine.Check($"assets/characters/{character}/hud/{character}_{variant.Kind}_{skin}_{variant.Variant}.{variant.Extension}",
                            HashGuessStrategy.CharacterTemplate, "GAME learned portrait variants");
                    checkedCount++;
                    if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) return checkedCount;
                }
            }
            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        private static readonly Regex CopySkinFolderRegex = new(
            @"^assets/characters/(?<owner>[^/]+)/skins/(?<skin>skin\d+|base)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CopySkinTokenRegex = new(
            @"(?<=^|_)(?:skin\d+|base)(?=_)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Reuses filenames from matching WAD checksums in source, character and container folders.
        /// </summary>
        internal int GuessIdenticalCopies(
            HashGuessEngine engine,
            string rootDirectory,
            CancellationToken cancellationToken,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (engine.RemainingUnknownCount == 0 || string.IsNullOrWhiteSpace(rootDirectory)) return 0;

            IReadOnlyDictionary<ulong, string> knownPaths = HashFile.Load();
            var copiesByChecksum = new Dictionary<ulong, List<(string Path, bool Pending)>>();
            var unresolved = new List<(ulong Hash, ulong Checksum, string Character, string Wad, int Size)>();
            var localFolders = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.Ordinal);
            string[] wadPaths = FindWads(rootDirectory);
            foreach (string wadPath in wadPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string character = Path.GetFileName(wadPath).Split('.')[0].ToLowerInvariant();
                try
                {
                    using var wad = new LeagueToolkit.Core.Wad.WadFile(wadPath);
                    Dictionary<string, HashSet<string>> wadFolders = null;
                    if (wad.Chunks.Keys.Any(engine.UnknownHashes.Contains))
                        localFolders[wadPath] = wadFolders = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var (hash, chunk) in wad.Chunks)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (chunk.Compression == LeagueToolkit.Core.Wad.WadChunkCompression.Satellite) continue;
                        bool pending = engine.UnknownHashes.Contains(hash);
                        if (pending)
                            unresolved.Add((hash, chunk.Checksum, character, wadPath, chunk.UncompressedSize));
                        if (!knownPaths.TryGetValue(hash, out string path)) continue;
                        if (!copiesByChecksum.TryGetValue(chunk.Checksum, out var copies)) copiesByChecksum[chunk.Checksum] = copies = new();
                        copies.Add((path, pending));
                        if (pending || wadFolders == null) continue;
                        int separator = path.LastIndexOf('/');
                        if (separator < 0) continue;
                        string extension = Path.GetExtension(path);
                        if (!wadFolders.TryGetValue(extension, out var folders)) wadFolders[extension] = folders = new(StringComparer.OrdinalIgnoreCase);
                        folders.Add(path[..separator].ToLowerInvariant());
                        if (!path.StartsWith("data/characters/", StringComparison.OrdinalIgnoreCase) ||
                            !path.Contains("/skins/", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) continue;
                        string skin = Path.GetFileNameWithoutExtension(path);
                        if (!skin.Equals("base", StringComparison.OrdinalIgnoreCase) &&
                            !(skin.StartsWith("skin", StringComparison.OrdinalIgnoreCase) && skin.Length > 4 && skin.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0)) continue;
                        foreach (string textureExtension in new[] { ".tex", ".dds" })
                        {
                            if (!wadFolders.TryGetValue(textureExtension, out var textureFolders)) wadFolders[textureExtension] = textureFolders = new(StringComparer.OrdinalIgnoreCase);
                            textureFolders.Add("assets/" + path[5..^4].ToLowerInvariant());
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logService?.LogDebug($"GAME identical copies skipped '{wadPath}': {exception.Message}");
                }
            }

            IReadOnlyDictionary<string, List<string>> foldersByCharacter = Corpus.GetOrCreate(
                "character-folders",
                paths => paths
                    .Where(path => path.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase))
                    .Select(path => path[..path.LastIndexOf('/')].ToLowerInvariant())
                    .Distinct(StringComparer.Ordinal)
                    .GroupBy(folder => folder.Split('/')[2], StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal));

            int checkedCount = 0;
            foreach (var (hash, checksum, character, wadPath, _) in unresolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!engine.UnknownHashes.Contains(hash) || !copiesByChecksum.TryGetValue(checksum, out var allCopies)) continue;
                var copies = allCopies.Where(copy => !copy.Pending).Take(64).Select(copy => copy.Path).ToArray();
                if (copies.Length == 0) continue;
                var names = new HashSet<string>(copies.Select(GetBasename), StringComparer.OrdinalIgnoreCase);
                var folders = new HashSet<string>(copies.Select(path => path[..Math.Max(0, path.LastIndexOf('/'))].ToLowerInvariant()), StringComparer.Ordinal);
                foreach (string owner in new[] { character, $"jade_{character}" })
                    if (foldersByCharacter.TryGetValue(owner, out List<string> ownerFolders)) folders.UnionWith(ownerFolders);
                if (localFolders.TryGetValue(wadPath, out var wadLocalFolders))
                {
                    foreach (string textureExtension in new[] { ".tex", ".dds" })
                        if (wadLocalFolders.TryGetValue(textureExtension, out var inferredFolders))
                            folders.UnionWith(inferredFolders);
                }

                foreach (string folder in folders)
                {
                    Match skinFolder = CopySkinFolderRegex.Match(folder);
                    foreach (string name in names)
                    {
                        Check(engine, $"{folder}/{name}", HashGuessStrategy.IdenticalContentCopy, "GAME identical copies");
                        checkedCount++;
                        if (skinFolder.Success)
                        {
                            string owner = skinFolder.Groups["owner"].Value;
                            string targetSkin = skinFolder.Groups["skin"].Value;
                            string cleanOwner = owner.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) ? owner[5..] : owner;

                            string rewritten = CopySkinTokenRegex.Replace(name, targetSkin);
                            if (!rewritten.Equals(name, StringComparison.OrdinalIgnoreCase))
                            {
                                Check(engine, $"{folder}/{rewritten}", HashGuessStrategy.IdenticalContentCopy, "GAME identical copies");
                                checkedCount++;
                            }

                            string[] ownerPrefixes = owner.Equals(cleanOwner, StringComparison.OrdinalIgnoreCase)
                                ? new[] { $"{cleanOwner}_{targetSkin}_" }
                                : new[] { $"{cleanOwner}_{targetSkin}_", $"{owner}_{targetSkin}_" };
                            foreach (string skinPrefix in ownerPrefixes)
                            {
                                if (name.StartsWith(skinPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                                Check(engine, $"{folder}/{skinPrefix}{name}", HashGuessStrategy.IdenticalContentCopy, "GAME identical copies");
                                checkedCount++;
                            }
                        }
                    }
                    if (!engine.UnknownHashes.Contains(hash)) break;
                }
                if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                if (engine.RemainingUnknownCount == 0) break;
            }

            // Multi-character containers have no character named after their WAD. Use their actual folders.
            // Empty BINs offer no naming evidence; the legacy pass above still handles them.
            foreach (var (hash, checksum, _, wadPath, size) in unresolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (size <= 16 || checksum == 0 || !engine.UnknownHashes.Contains(hash) ||
                    !copiesByChecksum.TryGetValue(checksum, out var copies) || !localFolders.TryGetValue(wadPath, out var wadFolders)) continue;
                var names = copies.Select(copy => GetBasename(copy.Path)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string name in names)
                {
                    if (!wadFolders.TryGetValue(Path.GetExtension(name), out var folders)) continue;
                    foreach (string folder in folders)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Check(engine, $"{folder}/{name}", HashGuessStrategy.IdenticalContentCopy, "GAME identical copies");
                        checkedCount++;
                        if ((checkedCount & 0x3FFF) == 0) progress?.Invoke(checkedCount);
                    }
                    if (!engine.UnknownHashes.Contains(hash)) break;
                }
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        internal int GuessShaderVariants(
            HashGuessEngine engine,
            CancellationToken cancellationToken,
            int candidateBudget = int.MaxValue,
            Action<int> progress = null,
            string rootDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (candidateBudget < 0) throw new ArgumentOutOfRangeException(nameof(candidateBudget));
            if (candidateBudget == 0) return 0;

            var shaderPattern = new Regex(@"^.*\.(?:[pv]s(?:_[23]_0)?|cs)(?=$|[.-])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            var shaderPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var familyVariants = new HashSet<(string Prefix, string Suffix)>();
            var directoryShaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in KnownPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Match match = shaderPattern.Match(path);
                if (!match.Success) continue;
                shaderPaths.Add(match.Value);
                if (!path.StartsWith("assets/shaders/", StringComparison.OrdinalIgnoreCase) &&
                    !path.StartsWith("data/shaders/", StringComparison.OrdinalIgnoreCase)) continue;
                int separator = match.Value.LastIndexOf('/');
                string directory = match.Value[..separator];
                string family = directory[(directory.LastIndexOf('/') + 1)..];
                // Some families add a stage whose filename is the enclosing directory name.
                foreach (string extension in ShaderExtensions)
                    directoryShaders.Add($"{directory}/{family}{extension}");

                int extDot = match.Value.LastIndexOf('.');
                if (extDot > separator)
                {
                    string fileStem = match.Value[(separator + 1)..extDot];
                    // Learn compact family prefixes and the compiled stages actually present.
                    if (fileStem.Length > family.Length && fileStem.StartsWith(family, StringComparison.OrdinalIgnoreCase) &&
                        char.IsAsciiLetter(fileStem[family.Length]) && path.Length > match.Length &&
                        (path.EndsWith("-dx11", StringComparison.OrdinalIgnoreCase) ||
                         path.EndsWith("-dx11_0", StringComparison.OrdinalIgnoreCase)))
                        familyVariants.Add(($"{directory}/{family}".ToLowerInvariant(), path[extDot..].ToLowerInvariant()));
                    foreach (string stage in new[] { "ps", "vs", "cs" })
                    {
                        directoryShaders.Add($"{directory}/{fileStem}.{stage}");
                        if (fileStem.StartsWith("ps_", StringComparison.OrdinalIgnoreCase) ||
                            fileStem.StartsWith("vs_", StringComparison.OrdinalIgnoreCase) ||
                            fileStem.StartsWith("cs_", StringComparison.OrdinalIgnoreCase))
                        {
                            directoryShaders.Add($"{directory}/{stage}_{fileStem[3..]}.{stage}");
                        }
                        if (fileStem.EndsWith("_ps", StringComparison.OrdinalIgnoreCase) ||
                            fileStem.EndsWith("_vs", StringComparison.OrdinalIgnoreCase) ||
                            fileStem.EndsWith("_cs", StringComparison.OrdinalIgnoreCase))
                        {
                            directoryShaders.Add($"{directory}/{fileStem[..^3]}_{stage}.{stage}");
                        }
                    }
                }
            }
            AddExecutableShaderReferences(shaderPaths, rootDirectory, cancellationToken);

            int checkedCount = 0;
            foreach (string path in ProgressIterator(
                         shaderPaths.OrderBy(value => value, StringComparer.Ordinal)
                             .Concat(directoryShaders.Except(shaderPaths, StringComparer.OrdinalIgnoreCase)
                                 .OrderBy(value => value, StringComparer.Ordinal)).ToList(),
                         value => value,
                         cancellationToken))
            {
                if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                foreach (string suffix in ShaderVariantSuffixes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    engine.CheckPrefixSuffix(path, suffix, HashGuessStrategy.ShaderVariant, "GAME shader variants");
                    checkedCount++;
                    if (checkedCount == candidateBudget || engine.RemainingUnknownCount == 0) break;
                }
                progress?.Invoke(checkedCount);
            }

            if (familyVariants.Count > 0 && checkedCount < candidateBudget && engine.RemainingUnknownCount > 0)
            {
                foreach (var (prefix, suffix) in familyVariants.OrderBy(v => v.Prefix, StringComparer.Ordinal)
                             .ThenBy(v => v.Suffix, StringComparer.Ordinal))
                {
                    foreach (string word in TextureStemWords(cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        engine.CheckNormalizedParts(prefix, word, suffix, HashGuessStrategy.ShaderVariant, "GAME shader family names");
                        checkedCount++;
                        if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                    }
                    progress?.Invoke(checkedCount);
                    if (checkedCount >= candidateBudget || engine.RemainingUnknownCount == 0) break;
                }
            }
            return checkedCount;
        }

        private IReadOnlyList<string> TextureStemWords(CancellationToken token) =>
            Corpus.GetOrCreate("game-texture-stem-words", paths =>
            {
                var words = new HashSet<string>(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    if (!path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) &&
                        !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = path.AsSpan(path.LastIndexOf('/') + 1);
                    var stem = name[..name.IndexOf('.')];
                    foreach (Range range in stem.SplitAny("_-"))
                    {
                        var word = stem[range];
                        if (word.Length is >= 3 and <= 24 && !word.ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"))
                            words.Add(word.ToString().ToLowerInvariant());
                    }
                }
                return words.Order(StringComparer.Ordinal).ToArray();
            });

        private void AddExecutableShaderReferences(
            ISet<string> shaderPaths,
            string rootDirectory,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory)) return;
            string gameDirectory = Directory.Exists(Path.Combine(rootDirectory, "Game"))
                ? Path.Combine(rootDirectory, "Game")
                : rootDirectory;
            string executablePath = Path.Combine(gameDirectory, "League of Legends.exe");
            if (!File.Exists(executablePath)) return;

            try
            {
                using var stream = new FileStream(
                    executablePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 64 * 1024,
                    FileOptions.SequentialScan);
                var token = new StringBuilder();
                var buffer = new byte[64 * 1024];
                bool tokenOverflowed = false;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (int index = 0; index < read; index++)
                    {
                        byte value = buffer[index];
                        if (IsShaderPathByte(value))
                        {
                            if (!tokenOverflowed)
                            {
                                token.Append((char)value);
                                if (token.Length > 512)
                                {
                                    token.Clear();
                                    tokenOverflowed = true;
                                }
                            }
                            continue;
                        }

                        if (!tokenOverflowed) AddReference(token);
                        token.Clear();
                        tokenOverflowed = false;
                    }
                }
                if (!tokenOverflowed) AddReference(token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logService?.LogDebug($"GAME shader executable scan skipped '{executablePath}': {exception.Message}");
            }

            void AddReference(StringBuilder value)
            {
                if (!IsShaderReference(value)) return;
                string path = NormalizePath(value.ToString());
                if (!path.Contains('/') || GetBasename(path).Length <= 4) return;
                shaderPaths.Add(path.StartsWith("assets/shaders/", StringComparison.OrdinalIgnoreCase)
                    ? path
                    : $"assets/shaders/hlsl/{path}");
            }
        }

        private static bool IsShaderPathByte(byte value) =>
            value is >= (byte)'0' and <= (byte)'9' or
                >= (byte)'A' and <= (byte)'Z' or
                >= (byte)'a' and <= (byte)'z' or
                (byte)'_' or (byte)'.' or (byte)'/' or (byte)'-';

        internal int GuessRegaliaAssets(

            HashGuessEngine engine,
            CancellationToken cancellationToken,
            Action<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            if (engine.RemainingUnknownCount == 0) return 0;

            var candidates = GetDynamicLoadoutRegaliaPaths(cancellationToken);
            int checkedCount = 0;
            foreach (string path in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Check(engine, path, HashGuessStrategy.BannerVariant, "Regalia matrix");
                checkedCount++;
                if ((checkedCount & 0xFFF) == 0)
                {
                    progress?.Invoke(checkedCount);
                }
                if (engine.RemainingUnknownCount == 0) break;
            }

            progress?.Invoke(checkedCount);
            return checkedCount;
        }

        private IReadOnlyDictionary<string, IReadOnlyList<string>> GetDynamicPetThemeNames(
            CancellationToken cancellationToken)
        {
            return Corpus.GetOrCreate("dynamic-pet-themes-by-character", knownPaths =>
            {
                var themesByPet = new Dictionary<string, HashSet<string>>(
                    StringComparer.OrdinalIgnoreCase);
                var petThemeRegex = new Regex(
                    @"^(?:assets|data)/characters/(?<pet>pet[^/]+)/themes/(?<theme>[^/]+)/",
                    RegexOptions.IgnoreCase | RegexOptions.Compiled);

                for (int i = 0; i < knownPaths.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string path = knownPaths[i];
                    Match match = petThemeRegex.Match(path);
                    if (!match.Success) continue;

                    string pet = match.Groups["pet"].Value.ToLowerInvariant();
                    string theme = match.Groups["theme"].Value.ToLowerInvariant();
                    if (theme.Length > 40 || theme.Contains('.')) continue;

                    if (!themesByPet.TryGetValue(pet, out HashSet<string> themes))
                        themesByPet[pet] = themes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    themes.Add(theme);
                }

                var result = new Dictionary<string, IReadOnlyList<string>>(
                    StringComparer.OrdinalIgnoreCase);
                foreach ((string pet, HashSet<string> themes) in themesByPet)
                {
                    themes.Add("base");
                    result[pet] = themes
                        .OrderBy(theme => theme, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }

                return result;
            });
        }

        private static Dictionary<string, List<string>> BuildJadeBorrowedBodyTextures(IReadOnlyList<string> knownPaths)
        {
            var directories = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var textures = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var skinPattern = new Regex(@"^assets/characters/([^/]+)/skins/(?:skin\d+|base)/", RegexOptions.CultureInvariant);
            var bodyPattern = new Regex(@"^([^/]+)_(?:skin\d+|base)_tx_cm\.(?:tex|dds)$", RegexOptions.CultureInvariant);
            foreach (string path in knownPaths)
            {
                Match skin = skinPattern.Match(path);
                if (!skin.Success) continue;
                string character = skin.Groups[1].Value;
                if (character.StartsWith("jade_", StringComparison.Ordinal))
                {
                    character = character[5..];
                    if (!directories.TryGetValue(character, out var folders)) directories[character] = folders = new();
                    folders.Add(path[..skin.Length]);
                }
                else
                {
                    string filename = path[skin.Length..];
                    Match body = bodyPattern.Match(filename);
                    if (!body.Success || body.Groups[1].Value != character) continue;
                    if (!textures.TryGetValue(character, out var names)) textures[character] = names = new();
                    names.Add(filename);
                }
            }
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var pair in directories)
            {
                if (!textures.TryGetValue(pair.Key, out var names)) continue;
                // Jade can borrow a different numbered skin while retaining the original filename.
                result[pair.Key] = pair.Value.OrderBy(value => value, StringComparer.Ordinal)
                    .SelectMany(folder => names.OrderBy(value => value, StringComparer.Ordinal).Select(name => folder + name)).ToList();
            }
            return result;
        }

        private static Dictionary<string, List<string>> BuildJadeChampFiles(IReadOnlyList<string> knownPaths)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in knownPaths)
            {
                const string assetsMarker = "assets/characters/";
                const string dataMarker = "data/characters/";
                string marker = path.StartsWith(assetsMarker, StringComparison.OrdinalIgnoreCase) ? assetsMarker
                    : path.StartsWith(dataMarker, StringComparison.OrdinalIgnoreCase) ? dataMarker
                    : null;
                if (marker == null)
                    continue;

                string rest = path[marker.Length..];
                int slash = rest.IndexOf('/');
                if (slash <= 0)
                    continue;

                string champ = rest[..slash];
                if (champ.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) ||
                    champ.StartsWith("pet", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!result.TryGetValue(champ, out List<string> files))
                    result[champ] = files = new List<string>();
                files.Add(path);
            }

            return result;
        }

        private sealed record RecallTextureLine(string Folder, string Stem, int SkinNumber, int RecallNumber, int SkinWidth);

        private sealed record RecallContext(List<RecallTextureLine> Lines, List<string> DarkFolders, List<string> Themes);

        private static Dictionary<string, RecallContext> BuildRecallContexts(IReadOnlyList<string> knownPaths)
        {
            var linePattern = new Regex(
                @"^assets/characters/(?<champ>[^/]+)/skins/(?<folder>skin(?<folderNum>\d+))/(?:(?<hd>2x_|4x_))?(?<stem>.+)_rc(?<recallNum>\d+)_tx_(?<map>cm|gm|rm)\.(?<ext>tex|dds)$",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);
            var lines = new Dictionary<string, List<RecallTextureLine>>(StringComparer.OrdinalIgnoreCase);
            var folderCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var folderChamp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var champThemes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in knownPaths)
            {
                string normalized = path.Replace('\\', '/');
                Match lineMatch = normalized.Contains("_rc", StringComparison.OrdinalIgnoreCase)
                    ? linePattern.Match(normalized)
                    : Match.Empty;
                if (lineMatch.Success &&
                    int.TryParse(lineMatch.Groups["folderNum"].Value, out int folderNum) &&
                    int.TryParse(lineMatch.Groups["recallNum"].Value, out int recallNum))
                {
                    string lineChamp = lineMatch.Groups["champ"].Value.ToLowerInvariant();
                    if (!lines.TryGetValue(lineChamp, out List<RecallTextureLine> champLines))
                        lines[lineChamp] = champLines = new List<RecallTextureLine>();
                    string lineFolder = $"assets/characters/{lineMatch.Groups["champ"].Value}/skins/{lineMatch.Groups["folder"].Value}/";
                    string stem = lineMatch.Groups["stem"].Value;
                    if (!champLines.Any(line => line.Folder.Equals(lineFolder, StringComparison.OrdinalIgnoreCase) &&
                                                line.Stem.Equals(stem, StringComparison.OrdinalIgnoreCase)))
                        champLines.Add(new RecallTextureLine(
                            lineFolder,
                            stem,
                            folderNum,
                            recallNum,
                            lineMatch.Groups["folder"].Value.Length - "skin".Length));
                }

                if (!normalized.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase))
                    continue;
                string[] parts = normalized.Split('/');
                if (parts.Length < 5 || !parts[3].Equals("skins", StringComparison.OrdinalIgnoreCase))
                    continue;
                string champ = parts[2].ToLowerInvariant();
                string folder = string.Join('/', parts[..5]) + "/";
                folderCounts[folder] = folderCounts.TryGetValue(folder, out int count) ? count + 1 : 1;
                folderChamp.TryAdd(folder, champ);

                if (parts.Length >= 7 && parts[5].Equals("animations", StringComparison.OrdinalIgnoreCase) &&
                    parts[^1].EndsWith(".anm", StringComparison.OrdinalIgnoreCase))
                {
                    // Theme words sit between the champion stem and the trailing action
                    // (jade_nami_koi_attack1 -> koi); the action itself is never a theme.
                    string[] tokens = parts[^1][..^4].ToLowerInvariant()
                        .Split('_', StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length < 3)
                        continue;
                    if (!champThemes.TryGetValue(champ, out HashSet<string> themes))
                        champThemes[champ] = themes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string token in tokens[1..^1])
                    {
                        if (token.Length < 3 || token.StartsWith("skin", StringComparison.OrdinalIgnoreCase) ||
                            token == "jade" || champ.Contains(token, StringComparison.OrdinalIgnoreCase))
                            continue;
                        themes.Add(token);
                    }
                }
            }

            foreach (HashSet<string> themes in champThemes.Values)
            {
                themes.RemoveWhere(token =>
                    BaseAnimationActions.Contains(token, StringComparer.OrdinalIgnoreCase) ||
                    (token.Length == 2 && token.All(char.IsDigit)));
            }

            var darkFolders = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var orderedThemes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach ((string champ, HashSet<string> themes) in champThemes)
            {
                if (themes.Count == 0)
                    continue;
                orderedThemes[champ] = themes.OrderBy(t => t, StringComparer.Ordinal).Take(12).ToList();
            }

            foreach ((string folder, int count) in folderCounts)
            {
                if (count > 2 || !folderChamp.TryGetValue(folder, out string champ))
                    continue;
                if (!orderedThemes.ContainsKey(champ))
                    continue;
                if (!darkFolders.TryGetValue(champ, out List<string> folders))
                    darkFolders[champ] = folders = new List<string>();
                if (folders.Count < 12)
                    folders.Add(folder);
            }

            var result = new Dictionary<string, RecallContext>(StringComparer.OrdinalIgnoreCase);
            foreach (string champ in lines.Keys
                         .Concat(darkFolders.Keys)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                lines.TryGetValue(champ, out List<RecallTextureLine> champLines);
                darkFolders.TryGetValue(champ, out List<string> champFolders);
                orderedThemes.TryGetValue(champ, out List<string> themes);
                result[champ] = new RecallContext(
                    champLines ?? new List<RecallTextureLine>(),
                    champFolders ?? new List<string>(),
                    themes ?? new List<string>());
            }

            return result;
        }

        private static IEnumerable<string> RecallFileCandidates(string folder, string stem, int recallNumber)
        {
            string recall = recallNumber.ToString("D2", CultureInfo.InvariantCulture);
            foreach (string map in new[] { "cm", "gm", "rm" })
            foreach (string extension in new[] { "tex", "dds" })
            foreach (string hd in new[] { "", "2x_", "4x_" })
                yield return $"{folder}{hd}{stem}_rc{recall}_tx_{map}.{extension}";
        }

        private static IEnumerable<string> WalkRecallTextureLine(RecallTextureLine line)
        {
            foreach (int step in new[] { 1, 2, 3, -1, -2 })
            {
                int folderNum = line.SkinNumber + step;
                int recallNum = line.RecallNumber + step;
                if (folderNum < 0 || recallNum < 1 || recallNum > 30)
                    continue;
                string folderSkin = "skin" + folderNum.ToString().PadLeft(line.SkinWidth, '0');
                string folder = Regex.Replace(
                    line.Folder,
                    @"/skins/skin\d+/",
                    $"/skins/{folderSkin}/",
                    RegexOptions.IgnoreCase);
                foreach (string candidate in RecallFileCandidates(folder, line.Stem, recallNum))
                    yield return candidate;
            }
        }
    }
}
