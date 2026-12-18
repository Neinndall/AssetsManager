using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Hashes;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;

namespace AssetsManager.Services.Hashes.Guessers.Game
{
    internal sealed partial class GameHashGuesser
    {
        private const int EsportsBannerSingleCandidateBudget = 2_000_000;
        private const int EsportsBannerEventCandidateBudget = 4_000_000;
        private const int EsportsBannerCompoundCandidateBudget = 10_000_000;
        private const int EsportsBannerDoubleCandidateBudget = 2_000_000;
        private const int EsportsBannerInsertionCandidateBudget = 750_000;
        private const int EsportsBannerDoubleWordLimit = 96;
        private const int EsportsBannerSponsorCandidateBudget = 600_000;
        private const string EsportsBannerPathPrefix = "assets/esports/sponsoredbanners/";
        private const string EsportsSecretBannerDir = "assets/esports/sponsoredbanners/secret/";
        private static readonly string[] EsportsBannerFallbackWords =
            {
                "portuguesa", "msi", "2025", "2026", "25", "26", "hepsiburada", "kitkat", "tsl",
                "fst", "first", "stand", "lol", "esports", "ewc", "lta", "lcp", "v1", "v2", "v3"
            };
        private static readonly string[] EsportsBannerEventPrefixes =
        {
            "fst", "first_stand", "firststand", "loio", "msi", "worlds",
            "ewc", "lck", "lec", "lcs", "lta", "lcp", "cblol", "pcs", "vcs", "ljl", "lla",
            "lpl", "lfl", "les", "nlc", "tcl", "tsl", "ebl", "hll", "hm", "pg", "al", "lrn", "lrs",
            "lit", "nacl", "lplol", "rol", "cd", "lco", "gll", "sl", "ul", "pl", "lp", "es", "em",
            "primeleague", "riftlegends", "roadoflegends", "greeklegends", "arabianleague", "emeamasters",
            "hitpointmasters", "superliga", "emea_masters", "arabian_league", "greek_legends", "rift_legends",
            "road_of_legends", "hitpoint_masters"
        };
        private static readonly string[] EsportsBannerBaseVersionSuffixes =
        {
            "v1", "v2", "v3", "01", "02", "1", "2", "3", "alt", "alt2", "blue", "red", "black", "white", "neutral"
        };
        private static readonly string[] EsportsBannerVariantTailTokens =
        {
            "alt", "alt2", "v1", "v2", "v3", "1", "2", "3", "01", "02",
            "blue", "red", "black", "white", "neutral", "dark", "light",
            "winter", "spring", "summer", "split1", "split2", "split3", "lockin", "playoffs", "finals"
        };

        private static string[] BuildDynamicYearTokens(IReadOnlyList<string> paths, out string[] shortYearTokens)
        {
            int currentYear = DateTime.UtcNow.Year;
            int maxYear = currentYear + 1;
            foreach (string path in paths)
            {
                string stem = GetBasename(path);
                foreach (string token in stem.Split(new[] { '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.Length == 4 && int.TryParse(token, out int parsed) && parsed is >= 2020 and <= 2099)
                    {
                        if (parsed + 1 > maxYear) maxYear = parsed + 1;
                    }
                }
            }

            var fullYears = new List<string>();
            var twoDigitYears = new List<string>();
            for (int year = currentYear - 1; year <= maxYear; year++)
            {
                fullYears.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
                twoDigitYears.Add((year % 100).ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
            }

            shortYearTokens = twoDigitYears.ToArray();
            return fullYears.ToArray();
        }

        internal static IReadOnlyList<string> BuildEsportsBannerWordlist(IEnumerable<string> paths)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string value in paths)
            {
                string path = PathUtils.NormalizePath(value);
                if (!path.StartsWith(EsportsBannerPathPrefix, StringComparison.Ordinal)) continue;
                string relative = path[EsportsBannerPathPrefix.Length..];
                int extension = relative.LastIndexOf('.');
                if (extension > relative.LastIndexOf('/')) relative = relative[..extension];
                foreach (string word in relative.Split(new[] { '/', '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (word.Length is < 1 or > 32 || !word.All(char.IsLetterOrDigit)) continue;
                    counts[word] = counts.GetValueOrDefault(word) + 1;
                }
            }
            foreach (string word in EsportsBannerFallbackWords) counts.TryAdd(word, 0);
            return counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key).ToArray();
        }

        internal int GuessEsportsBanners(
            HashGuessEngine engine,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (engine.RemainingUnknownCount == 0) return 0;
            IReadOnlyList<string> paths = Corpus.GetOrCreate(
                "esports-banner-paths",
                values => values
                    .Where(path => path.StartsWith(EsportsBannerPathPrefix, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList());
            IReadOnlyList<string> wordlist = Corpus.GetOrCreate(
                "esports-banner-wordlist",
                _ => BuildEsportsBannerWordlist(paths));
            IReadOnlyList<string> compoundWords = Corpus.GetOrCreate(
                "esports-banner-compound-wordlist",
                _ =>
                {
                    var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (string path in paths)
                    {
                        string basename = GetBasename(path);
                        int extension = basename.LastIndexOf('.');
                        string stem = extension > 0 ? basename[..extension] : basename;
                        string[] tokens = stem
                            .Split(new[] { '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries)
                            .Where(IsBannerToken)
                            .ToArray();

                        for (int length = 2; length <= 4; length++)
                        for (int index = 0; index + length <= tokens.Length; index++)
                        {
                            var words = tokens.Skip(index).Take(length);
                            AddWord(string.Join('_', words));
                            AddWord(string.Join('-', words));
                            AddWord(string.Concat(words));
                        }
                    }

                    return counts
                        .OrderByDescending(pair => pair.Value)
                        .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(pair => pair.Key.ToLowerInvariant())
                        .ToList();

                    void AddWord(string value)
                    {
                        if (!IsCompound(value)) return;
                        counts.TryGetValue(value, out int current);
                        counts[value] = current + 1;
                    }

                    bool IsCompound(string value) =>
                        !string.IsNullOrWhiteSpace(value) &&
                        value.Length <= 48 &&
                        value.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries).All(IsBannerToken);

                    bool IsBannerToken(string value) =>
                        value.Length >= 1 &&
                        value.Length <= 32 &&
                        value.All(char.IsLetterOrDigit);
                });
            IReadOnlyList<string> doubleWords = Corpus.GetOrCreate(
                "esports-banner-double-words",
                _ => compoundWords
                    .SelectMany(word => word.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries))
                    .Concat(wordlist)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(EsportsBannerDoubleWordLimit)
                    .ToList());

            return RunBannerBasenameAttack(
                engine,
                paths,
                wordlist,
                compoundWords,
                doubleWords,
                progress,
                cancellationToken);
        }

        // Keep sponsor variants outside the event budget so they cannot displace existing patterns.
        private static int GuessSponsorVariants(HashGuessEngine engine, IReadOnlyList<string> paths,
            IReadOnlyList<string> events, IReadOnlyList<string> words, string[] years, int offset,
            IProgress<HashGuessProgress> progress, CancellationToken token)
        {
            if (engine.RemainingUnknownCount == 0) return 0;
            const string stage = "GAME Banner: sponsor suffixes";
            progress?.Report(engine.CreateProgress(stage, offset));
            var sponsors = words.Where(word => word.Length >= 3 && word.All(char.IsAsciiLetter)).ToArray();
            var singulars = sponsors.Where(word => word.Length > 3 && word.EndsWith('s') &&
                !word.EndsWith("ss", StringComparison.Ordinal)).Select(word => word[..^1]).ToArray();
            var directories = paths
                .GroupBy(path => path[..(path.LastIndexOf('/') + 1)], StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.Key)
                .ToArray();
            string[] suffixes = Enumerable.Range(0, 10).Select(digit => $"{digit}.tex").ToArray();
            int count = 0;
            foreach (string league in events)
            foreach (string directory in directories)
            {
                token.ThrowIfCancellationRequested();
                string prefix = directory + league + "_";
                foreach (string year in years)
                {
                    string dated = prefix + year + "_";
                    foreach (string sponsor in singulars)
                        if (CheckSponsor(dated, sponsor, ".tex")) return count;
                }
                foreach (string sponsor in sponsors)
                for (int digit = 0; digit <= 9; digit++)
                    if (CheckSponsor(prefix, sponsor, suffixes[digit])) return count;
            }
            return count;

            bool CheckSponsor(string prefix, string sponsor, string suffix)
            {
                token.ThrowIfCancellationRequested();
                engine.CheckNormalizedParts(prefix, sponsor, suffix, HashGuessStrategy.BannerVariant, stage);
                if ((++count & 0x3fff) == 0) progress?.Report(engine.CreateProgress(stage, offset + count));
                return count >= EsportsBannerSponsorCandidateBudget || engine.RemainingUnknownCount == 0;
            }
        }

        private int GuessDatedBannerNames(HashGuessEngine engine, IReadOnlyList<string> paths,
            string[] years, int offset, IProgress<HashGuessProgress> progress, CancellationToken token)
        {
            // Derive both event_year_name and event_name_year from observed filenames.
            var templates = new Dictionary<(string Prefix, string Suffix), int>();
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (!path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = path[..^4].ToLowerInvariant();
                int start = stem.LastIndexOf('/') + 1;
                foreach (string year in years)
                {
                    int marker = stem.IndexOf("_" + year, start, StringComparison.Ordinal);
                    if (marker <= start) continue;
                    int end = marker + year.Length + 1;
                    if (end < stem.Length && stem[end] != '_') continue;
                    string league = stem[..marker];
                    int previous = stem.LastIndexOf('_', marker - 1);
                    if (end == stem.Length && previous > start)
                        Add(stem[..(previous + 1)], stem[marker..] + ".tex");
                    Add(league + "_" + year + "_", ".tex");
                    Add(league + "_", "_" + year + ".tex");
                }
            }
            if (templates.Count == 0) return 0;
            var ordered = templates.OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key.Prefix, StringComparer.Ordinal)
                .ThenBy(pair => pair.Key.Suffix, StringComparer.Ordinal).ToArray();
            int count = 0;
            const string stage = "GAME Banner: dated texture names";
            progress?.Report(engine.CreateProgress(stage, offset));
            foreach (string word in TextureStemWords(token))
            {
                token.ThrowIfCancellationRequested();
                foreach (var template in ordered)
                {
                    engine.CheckNormalizedParts(template.Key.Prefix, word, template.Key.Suffix, HashGuessStrategy.BannerVariant, stage);
                    count++;
                    if (count >= EsportsBannerSponsorCandidateBudget || engine.RemainingUnknownCount == 0) break;
                }
                if (engine.RemainingUnknownCount == 0) return count;
                if (count >= EsportsBannerSponsorCandidateBudget) break;
            }

            // Reuse the letters of existing short names, allowing repeated letters and abbreviations.
            const string codes = "GAME Banner: short sponsor codes";
            progress?.Report(engine.CreateProgress(codes, offset + count));
            var alphabets = paths.SelectMany(path => GetBasename(path).Split('_', '-', '.'))
                .Where(word => word.Length is >= 4 and <= 6 && word.All(char.IsAsciiLetter))
                .Select(word => new string(word.ToLowerInvariant().Distinct().Order().ToArray()))
                .Distinct(StringComparer.Ordinal).OrderBy(letters => letters.Length);
            int remaining = EsportsBannerSponsorCandidateBudget;
            Span<char> code = stackalloc char[4];
            foreach (string letters in alphabets)
            {
                token.ThrowIfCancellationRequested();
                foreach (char a in letters)
                foreach (char b in letters)
                foreach (char c in letters)
                foreach (char last in letters)
                {
                    code[0] = a;
                    code[1] = b;
                    code[2] = c;
                    code[3] = last;
                    foreach (var template in ordered)
                    {
                        if (template.Value < 2) break;
                        engine.CheckNormalizedParts(template.Key.Prefix, code, template.Key.Suffix, HashGuessStrategy.BannerVariant, codes);
                        count++;
                        if (--remaining == 0 || engine.RemainingUnknownCount == 0) return count;
                    }
                }
            }
            return count;

            void Add(string prefix, string suffix)
            {
                var key = (prefix, suffix);
                templates[key] = templates.GetValueOrDefault(key) + 1;
            }
        }

        private int RunBannerBasenameAttack(
            HashGuessEngine engine,
            IReadOnlyList<string> paths,
            IReadOnlyList<string> wordlist,
            IReadOnlyList<string> compoundWords,
            IReadOnlyList<string> doubleWords,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken)
        {
            if (paths.Count == 0 || engine.RemainingUnknownCount == 0) return 0;

            int checkedCandidates = 0;
            const string buildListStage = "GAME Banner: whole filenames build-list";
            progress?.Report(engine.CreateProgress(buildListStage, checkedCandidates));
            string[] names = paths.Select(GetBasename).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            foreach (string directory in paths.Select(path => path[..(path.LastIndexOf('/') + 1)])
                         .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                if (checkedCandidates >= EsportsBannerSingleCandidateBudget || engine.RemainingUnknownCount == 0) break;
                foreach (string name in names)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= EsportsBannerSingleCandidateBudget || engine.RemainingUnknownCount == 0) break;
                    engine.CheckPrefixSuffix(directory, name, HashGuessStrategy.BannerVariant, buildListStage);
                    checkedCandidates++;
                }
            }
            int buildListCount = checkedCandidates;
            int eventCandidateLimit = checkedCandidates + EsportsBannerEventCandidateBudget;
            const string eventStage = "GAME Banner: event and version patterns";
            progress?.Report(engine.CreateProgress(eventStage, checkedCandidates));
            string[] yearTokens = BuildDynamicYearTokens(paths, out string[] shortYearTokens);
            string[] versionSuffixes = yearTokens
                .Concat(shortYearTokens)
                .Concat(EsportsBannerBaseVersionSuffixes)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            var prioritizedEventPrefixes = new HashSet<string>(EsportsBannerEventPrefixes, StringComparer.Ordinal);
            foreach (string shortYear in shortYearTokens)
            {
                prioritizedEventPrefixes.Add($"fst{shortYear}");
                prioritizedEventPrefixes.Add($"worlds{shortYear}");
                prioritizedEventPrefixes.Add($"msi{shortYear}");
            }
            var eventPrefixes = new List<string>(prioritizedEventPrefixes);
            var seenEventPrefixes = new HashSet<string>(prioritizedEventPrefixes, StringComparer.Ordinal);
            var secondaryEventPrefixes = new List<string>();
            void AddEventPrefix(string value, bool primary)
            {
                if (string.IsNullOrEmpty(value) || !seenEventPrefixes.Add(value)) return;
                if (primary) eventPrefixes.Add(value);
                else secondaryEventPrefixes.Add(value);
            }

            var middleStems = new HashSet<string>(StringComparer.Ordinal)
            {
                "lol_esports", "lolesports", "riot_games", "riotgames", "secret_lab", "secretlab"
            };
            foreach (string word in wordlist)
            {
                middleStems.Add(word);
            }
            foreach (string name in names)
            {
                int dot = name.LastIndexOf('.');
                string stem = dot > 0 ? name[..dot] : name;
                string[] parts = stem.Split('_', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && parts[0].Length is >= 2 and <= 24 && !parts[0].All(char.IsDigit))
                {
                    AddEventPrefix(parts[0], primary: true);
                }
                if (parts.Length >= 2)
                {
                    if (!parts[0].All(char.IsDigit) && !parts[1].All(char.IsDigit) && parts[0].Length + parts[1].Length <= 24)
                    {
                        AddEventPrefix($"{parts[0]}_{parts[1]}", primary: false);
                        AddEventPrefix(string.Concat(parts[0], parts[1]), primary: false);
                    }
                    middleStems.Add(string.Join('_', parts[1..]));
                    if (parts.Length >= 3)
                    {
                        middleStems.Add(string.Join('_', parts[1..^1]));
                        if (parts[1].Length == 4 && parts[1].StartsWith("20", StringComparison.Ordinal))
                        {
                            middleStems.Add(string.Join('_', parts[2..]));
                        }
                    }
                }
            }
            eventPrefixes.AddRange(secondaryEventPrefixes);

            // Pass 1: {league}_{year}.tex and {league}_{year}_{tail}.tex across all discovered event prefixes
            foreach (string eventPrefix in eventPrefixes)
            {
                if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                foreach (string year in yearTokens)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                    string yearPrefix = $"{EsportsSecretBannerDir}{eventPrefix}_{year}";
                    engine.CheckNormalizedParts(yearPrefix, "", ".tex", HashGuessStrategy.BannerVariant, eventStage);
                    checkedCandidates++;
                    string yearUnderscore = $"{yearPrefix}_";
                    foreach (string tail in EsportsBannerVariantTailTokens)
                    {
                        if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(yearUnderscore, tail, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates++;
                    }
                }
            }

            // Pass 2: {league}_{year}_{word}.tex and {league}_{word}_{year}.tex across primary event prefixes x wordlist+compounds
            var secretWords = wordlist
                .Concat(compoundWords.Take(250))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            int pass2Limit = Math.Min(eventCandidateLimit, checkedCandidates + 1_500_000);
            foreach (string eventPrefix in eventPrefixes)
            {
                if (checkedCandidates >= pass2Limit || engine.RemainingUnknownCount == 0) break;
                foreach (string year in yearTokens)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= pass2Limit || engine.RemainingUnknownCount == 0) break;
                    string yearUnderscore = $"{EsportsSecretBannerDir}{eventPrefix}_{year}_";
                    string eventUnderscore = $"{EsportsSecretBannerDir}{eventPrefix}_";
                    string yearSuffix = $"_{year}.tex";
                    foreach (string word in secretWords)
                    {
                        if (checkedCandidates >= pass2Limit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(yearUnderscore, word, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates++;
                        if (checkedCandidates >= pass2Limit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(eventUnderscore, word, yearSuffix, HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates++;
                    }
                }
            }

            // Pass 3a: {year}_{league}[_{word}].tex and {league}[_]{yy}[_{word}].tex across ALL prioritized event prefixes
            int pass3aLimit = Math.Min(eventCandidateLimit, checkedCandidates + 1_000_000);
            var tailTargetWords = wordlist
                .Concat(compoundWords.Take(120))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (string eventPrefix in prioritizedEventPrefixes)
            {
                if (checkedCandidates >= pass3aLimit || engine.RemainingUnknownCount == 0) break;
                foreach (string year in yearTokens)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= pass3aLimit || engine.RemainingUnknownCount == 0) break;
                    string yearFirst = $"{EsportsSecretBannerDir}{year}_{eventPrefix}";
                    engine.CheckNormalizedParts(yearFirst, "", ".tex", HashGuessStrategy.BannerVariant, eventStage);
                    checkedCandidates++;
                    string yearFirstUnderscore = $"{yearFirst}_";
                    foreach (string word in tailTargetWords)
                    {
                        if (checkedCandidates >= pass3aLimit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(yearFirstUnderscore, word, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates++;
                    }
                }
                foreach (string shortYear in shortYearTokens)
                {
                    if (checkedCandidates >= pass3aLimit || engine.RemainingUnknownCount == 0) break;
                    string attached = $"{EsportsSecretBannerDir}{eventPrefix}{shortYear}";
                    string spaced = $"{EsportsSecretBannerDir}{eventPrefix}_{shortYear}";
                    engine.CheckNormalizedParts(attached, "", ".tex", HashGuessStrategy.BannerVariant, eventStage);
                    engine.CheckNormalizedParts(spaced, "", ".tex", HashGuessStrategy.BannerVariant, eventStage);
                    checkedCandidates += 2;
                    string attachedUnderscore = $"{attached}_";
                    string spacedUnderscore = $"{spaced}_";
                    foreach (string word in wordlist)
                    {
                        if (checkedCandidates >= pass3aLimit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(attachedUnderscore, word, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        engine.CheckNormalizedParts(spacedUnderscore, word, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates += 2;
                    }
                }
            }

            // Pass 3b: {league}_{year}_{tail}_{word}.tex and {league}_{year}_{word}_{tail}.tex (loop tail outer so 'alt' hits all leagues first)
            int pass3bLimit = Math.Min(eventCandidateLimit, checkedCandidates + 1_500_000);
            foreach (string tail in EsportsBannerVariantTailTokens)
            {
                if (checkedCandidates >= pass3bLimit || engine.RemainingUnknownCount == 0) break;
                foreach (string eventPrefix in prioritizedEventPrefixes)
                {
                    if (checkedCandidates >= pass3bLimit || engine.RemainingUnknownCount == 0) break;
                    foreach (string year in yearTokens)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (checkedCandidates >= pass3bLimit || engine.RemainingUnknownCount == 0) break;
                        string withTail = $"{EsportsSecretBannerDir}{eventPrefix}_{year}_{tail}_";
                        string yearUnderscore = $"{EsportsSecretBannerDir}{eventPrefix}_{year}_";
                        string tailSuffix = $"_{tail}.tex";
                        foreach (string word in tailTargetWords)
                        {
                            if (checkedCandidates >= pass3bLimit || engine.RemainingUnknownCount == 0) break;
                            engine.CheckNormalizedParts(withTail, word, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                            checkedCandidates++;
                            if (checkedCandidates >= pass3bLimit || engine.RemainingUnknownCount == 0) break;
                            engine.CheckNormalizedParts(yearUnderscore, word, tailSuffix, HashGuessStrategy.BannerVariant, eventStage);
                            checkedCandidates++;
                        }
                    }
                }
            }

            foreach (string directory in paths.Select(path => path[..(path.LastIndexOf('/') + 1)])
                         .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                foreach (string eventPrefix in prioritizedEventPrefixes)
                foreach (string middle in middleStems)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                    string prefix = $"{directory}{eventPrefix}_{middle}_";
                    engine.CheckNormalizedParts(prefix.AsSpan(0, prefix.Length - 1), "", ".tex", HashGuessStrategy.BannerVariant, eventStage);
                    checkedCandidates++;
                    foreach (string version in versionSuffixes)
                    {
                        if (checkedCandidates >= eventCandidateLimit || engine.RemainingUnknownCount == 0) break;
                        engine.CheckNormalizedParts(prefix, version, ".tex", HashGuessStrategy.BannerVariant, eventStage);
                        checkedCandidates++;
                    }
                }
            }
            checkedCandidates += GuessSponsorVariants(engine, paths, eventPrefixes, wordlist, yearTokens,
                checkedCandidates, progress, cancellationToken);
            if (engine.RemainingUnknownCount > 0)
                checkedCandidates += GuessDatedBannerNames(engine, paths, yearTokens, checkedCandidates, progress, cancellationToken);
            int compoundBudget = EsportsBannerCompoundCandidateBudget;
            var passes = new[]
            {
                (Words: wordlist, OldCount: 1, NewCount: 1, Budget: EsportsBannerSingleCandidateBudget - buildListCount, Source: "GAME Banner: vocabulary"),
                (Words: compoundWords, OldCount: 2, NewCount: 1, Budget: EsportsBannerCompoundCandidateBudget, Source: "GAME Banner: compound names"),
                (Words: compoundWords, OldCount: 3, NewCount: 1, Budget: EsportsBannerCompoundCandidateBudget, Source: "GAME Banner: three-word names"),
                (Words: compoundWords, OldCount: 4, NewCount: 1, Budget: EsportsBannerCompoundCandidateBudget, Source: "GAME Banner: four-word names"),
                (Words: compoundWords, OldCount: 1, NewCount: 1, Budget: EsportsBannerCompoundCandidateBudget, Source: "GAME Banner: compound variants"),
                (Words: doubleWords, OldCount: 2, NewCount: 2, Budget: EsportsBannerDoubleCandidateBudget, Source: "GAME Banner: double-word variants")
            };
            foreach (var pass in passes)
            {
                if (engine.RemainingUnknownCount == 0) return checkedCandidates;
                int progressOffset = checkedCandidates;
                progress?.Report(engine.CreateProgress(pass.Source, progressOffset));
                bool compoundPass = pass.OldCount >= 2 && pass.NewCount == 1;
                int count = _SubstituteBasenameWords(
                    engine,
                    paths,
                    pass.Words,
                    pass.OldCount,
                    pass.NewCount,
                    cancellationToken,
                    compoundPass ? compoundBudget : pass.Budget,
                    pass.Source,
                    count => progress?.Report(engine.CreateProgress(pass.Source, progressOffset + count)),
                    HashGuessStrategy.BannerVariant);
                checkedCandidates += count;
                if (compoundPass) compoundBudget -= count;
            }
            if (engine.RemainingUnknownCount == 0) return checkedCandidates;

            int insertionProgressOffset = checkedCandidates;
            const string insertionStage = "GAME Banner: basename insertion";
            progress?.Report(engine.CreateProgress(insertionStage, insertionProgressOffset));
            checkedCandidates += _AddBasenameWord(
                engine,
                paths,
                wordlist,
                cancellationToken,
                EsportsBannerInsertionCandidateBudget,
                insertionStage,
                count => progress?.Report(engine.CreateProgress(insertionStage, insertionProgressOffset + count)),
                HashGuessStrategy.BannerVariant);
            return checkedCandidates;
        }


    }
}
