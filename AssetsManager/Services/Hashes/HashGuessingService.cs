using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Services.Hashes.Guessers;
using AssetsManager.Services.Hashes.Guessers.Game;
using AssetsManager.Services.Hashes.Guessers.Lcu;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Core.Wad;
using LeagueToolkit.Hashing;
using LeagueToolkit.Utils;

namespace AssetsManager.Services.Hashes
{
    public class HashGuessingService
    {
        private readonly VersionService _versionService;
        private readonly HashResolverService _hashResolverService;
        private readonly HashGuessingStore _store;
        private readonly HashGuessPersistenceService _persistence;
        private readonly LogService _logService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly HashFile _gameHashFile;
        private readonly HashFile _lcuHashFile;
        private readonly HashFile _binEntriesHashFile;
        private readonly GameHashGuesser _gameGuesser;
        private readonly LcuHashGuesser _lcuGuesser;

        public HashGuessingService(
            HashResolverService hashResolverService,
            HashGuessingStore store,
            HashGuessPersistenceService persistence,
            LogService logService,
            DirectoriesCreator directoriesCreator,
            VersionService versionService = null)
        {
            _versionService = versionService;
            _hashResolverService = hashResolverService;
            _store = store;
            _persistence = persistence;
            _logService = logService;
            _directoriesCreator = directoriesCreator;
            _gameHashFile = new HashFile(HashGuessDomain.Game, Path.Combine(_directoriesCreator.HashesPath, "hashes.game.txt"));
            _lcuHashFile = new HashFile(HashGuessDomain.Lcu, Path.Combine(_directoriesCreator.HashesPath, "hashes.lcu.txt"));
            _binEntriesHashFile = new HashFile(HashGuessDomain.Game, Path.Combine(_directoriesCreator.HashesPath, "hashes.binentries.txt"));
            _gameGuesser = new GameHashGuesser(_gameHashFile, _logService, _hashResolverService.ResolveBinHashGeneral,
                _hashResolverService.ResolveBinXxh3);
            _lcuGuesser = new LcuHashGuesser(_lcuHashFile, _logService);
        }

        public async Task<int> ScanUnknownHashesAsync(
            HashGuessDomain domain,
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken)
        {
            await _hashResolverService.LoadAllHashesAsync();

            if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
                throw new DirectoryNotFoundException("The selected game directory does not exist.");

            HashGuesser guesser = CreateWadGuesser(domain);
            string[] wadPaths = guesser.FindWads(rootDirectory);
            await BuildPendingHashesAsync(domain, rootDirectory, wadPaths, cancellationToken, null, progress);
            return await _store.LoadUnknownCountAsync(domain, cancellationToken);
        }

        public async Task<HashGuessRunResult> RunEmbeddedPathGrepAsync(
            HashGuessDomain domain,
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
                throw new DirectoryNotFoundException("The selected game directory does not exist.");

            HashGuesser guesser = CreateWadGuesser(domain);
            string[] wadPaths = guesser.FindWads(rootDirectory);
            var pendingHashes = await LoadPendingHashesAsync(domain, rootDirectory, cancellationToken, null, progress, scope);
            var unknownHashes = pendingHashes;

            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch =
                    matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(domain, unknownHashes, reportMatch);
                int processedChunks = 0;
                var inferredExtensions = new Dictionary<ulong, string>();

                progress?.Report(engine.CreateProgress("Building unknown hash inventory...", 0, 0, wadPaths.Length));

                for (int wadIndex = 0; wadIndex < wadPaths.Length; wadIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string wadPath = wadPaths[wadIndex];

                    try
                    {
                        using var wad = HashGuesser.OpenWad(wadPath);
                        foreach (var chunk in wad.Chunks.Values)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            processedChunks++;

                            if (processedChunks % 100 == 0)
                            {
                                progress?.Report(engine.CreateProgress(
                                    Path.GetFileName(wadPath),
                                    processedChunks,
                                    wadIndex,
                                    wadPaths.Length));
                            }

                            // CDTB type 2 entries are redirects and contain no searchable file payload.
                            if (chunk.Compression == WadChunkCompression.Satellite) continue;

                            string resolvedChunkPath = _hashResolverService.ResolveHash(chunk.PathHash);
                            string chunkExt = Path.GetExtension(resolvedChunkPath).TrimStart('.').ToLowerInvariant();
                            bool hasResolvedExtension = chunkExt.Length > 0;
                            if (chunkExt.Length == 0 && inferredExtensions.TryGetValue(chunk.PathHash, out string cachedExtension))
                                chunkExt = cachedExtension;

                            if (_hashResolverService.IsKnownHash(chunk.PathHash) && chunkExt.Length > 0 && !guesser.ShouldGrepExtension(chunkExt))
                                continue;

                            try
                            {
                                using var dataOwner = wad.LoadChunkDecompressed(chunk);
                                ArraySegment<byte> data = dataOwner.DangerousGetArray();
                                if (chunkExt.Length == 0)
                                {
                                    chunkExt = InferChunkExtension(data, domain == HashGuessDomain.Lcu);
                                    inferredExtensions[chunk.PathHash] = chunkExt;
                                }
                                if (!hasResolvedExtension && chunkExt.Length > 0) resolvedChunkPath += "." + chunkExt;
                                guesser.GrepWad(engine, data, resolvedChunkPath, wadPath, chunk.PathHash, cancellationToken);
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                _logService.LogDebug($"Hash Lab skipped unreadable chunk {chunk.PathHash:x16} in {Path.GetFileName(wadPath)}: {ex.Message}");
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logService.LogError(ex, $"Hash Lab could not read WAD '{wadPath}'.");
                    }

                    progress?.Report(engine.CreateProgress(
                        Path.GetFileName(wadPath),
                        processedChunks,
                        wadIndex + 1,
                        wadPaths.Length));
                }

                if (guesser is GameHashGuesser game)
                    game.CompleteItemIconSearch(engine, cancellationToken);
                var resultMatches = engine.Matches.Values.OrderBy(match => match.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (resultMatches, processedChunks, engine.UnknownHashes);
            }, cancellationToken), () => engine, domain, scope: scope, cancellationToken: cancellationToken);

            var resultMatches = runResult.Item1;
            int processedChunks = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(domain, resultMatches, remainingUnknowns, scope);

            return new HashGuessRunResult
            {
                Domain = domain,
                UnknownHashesAtStart = unknownHashes.Count + resultMatches.Count,
                ScannedChunks = processedChunks,
                Matches = resultMatches
            };
        }

        internal static string InferChunkExtension(ArraySegment<byte> data, bool detectJson)
        {
            string detected = FileTypeDetector.GuessExtension(data.AsSpan());
            if (!string.IsNullOrEmpty(detected) && (detected != "json" || detectJson)) return detected;

            ReadOnlySpan<byte> bytes = data.AsSpan();
            string extension = LeagueFile.GetExtension(LeagueFile.GetFileType(bytes));
            if (extension.Length > 0 || !detectJson) return extension;

            int offset = 0;
            while (offset < bytes.Length && bytes[offset] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') offset++;
            if (offset >= bytes.Length || bytes[offset] is not ((byte)'{' or (byte)'[')) return string.Empty;
            try
            {
                using JsonDocument document = JsonDocument.Parse(
                    new ReadOnlyMemory<byte>(data.Array, data.Offset, data.Count));
                return "json";
            }
            catch (JsonException)
            {
                return string.Empty;
            }
        }

        public void ReleaseMemory()
        {
            _gameGuesser?.ReleaseMemory();
            _lcuGuesser?.ReleaseMemory();
            _binEntriesHashFile?.Invalidate();
        }

        public async Task SaveMatchesAsync(IEnumerable<HashGuessMatch> matches, CancellationToken cancellationToken)
        {
            await _persistence.PromotePathMatchesAsync(matches, cancellationToken);
            ReleaseMemory();
            await _hashResolverService.ForceReloadHashesAsync();
        }

        internal async Task PersistRunResultsAsync(
            HashGuessDomain domain,
            IReadOnlyCollection<HashGuessMatch> matches,
            IEnumerable<ulong> remainingUnknowns,
            HashGuessScope scope = HashGuessScope.All)
        {
            if (matches != null && matches.Count > 0)
            {
                await SaveMatchesAsync(matches, CancellationToken.None);
            }

            await _persistence.CommitPathRunAsync(domain, remainingUnknowns, CancellationToken.None, scope);
        }

        private async Task<T> RunWithCancellationPersistenceAsync<T>(
            Func<Task<T>> run,
            Func<HashGuessEngine> getEngine,
            HashGuessDomain domain,
            ISet<ulong> sessionResolved = null,
            HashGuessScope scope = HashGuessScope.All,
            CancellationToken cancellationToken = default)
        {
            try
            {
                T result = await run();
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException)
            {
                HashGuessEngine engine = getEngine();
                if (engine != null)
                {
                    var matches = engine.Matches.Values.ToList();
                    if (sessionResolved != null)
                    {
                        if (matches.Count > 0)
                            await SaveMatchesAsync(matches, CancellationToken.None);
                        sessionResolved.UnionWith(matches.Select(match => match.Hash));
                    }
                    else
                    {
                        await PersistRunResultsAsync(
                            domain,
                            matches,
                            engine.UnknownHashes,
                            scope);
                    }
                }
                throw;
            }
        }

        private HashGuesser CreateWadGuesser(HashGuessDomain domain)
        {
            return domain switch
            {
                HashGuessDomain.Game => _gameGuesser,
                HashGuessDomain.Lcu => _lcuGuesser,
                _ => throw new ArgumentOutOfRangeException(nameof(domain), domain, "Unsupported WAD hash domain.")
            };
        }

        public async Task<HashGuessRunResult> RunGameBasicGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Game, rootDirectory, cancellationToken, null, progress, scope);
            return await RunGameBasicMethodsGuessingAsync(
                rootDirectory,
                progress,
                cancellationToken,
                null,
                pendingHashes,
                matchProgress,
                selectedSubMethods, scope);
        }

        private async Task<HashGuessRunResult> RunGameBasicMethodsGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            ISet<ulong> sessionResolved,
            HashSet<ulong> pendingHashes,
            IProgress<HashGuessMatch> matchProgress,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var unknown = CreateSessionPending(pendingHashes, sessionResolved);
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Game, unknown, reportMatch);
                int checkedCandidates = 0;
                bool ShouldRun(string subId) => selectedSubMethods == null || selectedSubMethods.Contains(subId);

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-crossdomain"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: GAME hash cross-domain", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessFromLcuHashes(
                        engine,
                        _lcuGuesser,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: GAME hash cross-domain", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-characters"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: character files", checkedCandidates));
                    int familyOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessScriptFamilyAliases(engine, cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: script family aliases", familyOffset + count)));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessCharactersFiles(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: character files", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-regalia"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: regalia and loadout assets", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessRegaliaAssets(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: regalia and loadout assets", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-shaders"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: shader variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessShaderVariants(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: shader variants", progressOffset + count)),
                        rootDirectory: rootDirectory);
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-copies"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: identical copies", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessIdenticalCopies(
                        engine,
                        rootDirectory,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: identical copies", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-locales"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: locale variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.SubstituteLang(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: locale variants", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-extensions"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: extension substitution", checkedCandidates));
                    int geometryOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.GuessMapGeometrySiblings(engine, cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: map geometry companions", geometryOffset + count)));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.SubstituteExtensions(
                        engine,
                        cancellationToken,
                        candidateBudget: int.MaxValue,
                        source: "GAME Basic: extension substitution",
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: extension substitution", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-prefixes"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: basename prefixes", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.CheckBasenamePrefixes(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: basename prefixes", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-tokenremoval"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: basename token removal", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.RemoveBasenameTokens(engine, cancellationToken,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: basename token removal", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("game-basic-numbers"))
                {
                    progress?.Report(engine.CreateProgress("GAME Basic: numeric variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _gameGuesser.SubstituteNumbers(
                        engine,
                        cancellationToken,
                        maximum: 200,
                        progress: count => progress?.Report(engine.CreateProgress("GAME Basic: numeric variants", progressOffset + count)));

                    if (engine.RemainingUnknownCount > 0)
                    {
                        int progressOffsetPadded = checkedCandidates;
                        checkedCandidates += _gameGuesser.SubstituteBasicPaddedNumbers(
                            engine,
                            cancellationToken,
                            maximum: 200,
                            progress: count => progress?.Report(
                                engine.CreateProgress("GAME Basic: padded numeric variants", progressOffsetPadded + count)));
                    }
                    if (engine.RemainingUnknownCount > 0)
                    {
                        int learnedOffset = checkedCandidates;
                        checkedCandidates += _gameGuesser.GuessLearnedPaddedNumbers(engine, cancellationToken,
                            progress: count => progress?.Report(engine.CreateProgress("GAME Basic: learned numeric padding", learnedOffset + count)));
                    }
                }

                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Game, sessionResolved, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(
                HashGuessDomain.Game,
                matches,
                remainingUnknowns,
                scope);
            sessionResolved?.UnionWith(matches.Select(match => match.Hash));
            return new HashGuessRunResult
            {
                Domain = HashGuessDomain.Game,
                UnknownHashesAtStart = initial,
                ScannedChunks = checkedCandidates,
                Matches = matches
            };
        }

        public async Task<HashGuessRunResult> RunLcuBasicGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            return await RunLcuBasicMethodsGuessingAsync(
                progress,
                cancellationToken,
                pendingHashes,
                matchProgress,
                selectedSubMethods, scope);
        }

        private async Task<HashGuessRunResult> RunLcuBasicMethodsGuessingAsync(
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            HashSet<ulong> pendingHashes,
            IProgress<HashGuessMatch> matchProgress,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                int checkedCandidates = 0;
                bool ShouldRun(string subId) => selectedSubMethods == null || selectedSubMethods.Contains(subId);

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-extensions"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: extension variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteExtensions(
                        engine,
                        cancellationToken,
                        candidateBudget: int.MaxValue,
                        source: "LCU Basic: extension substitution",
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: extension variants", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-patterns"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: patterns", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.GuessPatterns(
                        engine,
                        cancellationToken,
                        candidateBudget: int.MaxValue,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: patterns", progressOffset + count)));
                }


                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-crossdomain"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: GAME hash cross-domain", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.GuessFromGameHashes(
                        engine,
                        _gameGuesser,
                        cancellationToken,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: GAME hash cross-domain", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-plugins"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: plugin variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstitutePlugin(
                        engine,
                        cancellationToken,
                        candidateBudget: int.MaxValue,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: plugin variants", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-numbers"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: numeric variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteNumbers(
                        engine,
                        cancellationToken,
                        maximum: 10_000,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: numeric variants", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-locales"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: region and locale variants", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteRegionLang(
                        engine,
                        cancellationToken,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: region and locale variants", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-basenames"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: basename substitution", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteBasenames(
                        engine,
                        cancellationToken,
                        candidateBudget: 10_000_000,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: basename substitution", progressOffset + count)));
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-basic-basenamewords"))
                {
                    progress?.Report(engine.CreateProgress("LCU Basic: basename word substitution", checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteBasenameWords(
                        engine,
                        cancellationToken,
                        candidateBudget: 10_000_000,
                        progress: count => progress?.Report(
                            engine.CreateProgress("LCU Basic: basename word substitution", progressOffset + count)));
                }

                var matches = engine.Matches.Values
                    .OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(
                HashGuessDomain.Lcu,
                matches,
                remainingUnknowns,
                scope);
            return new HashGuessRunResult
            {
                Domain = HashGuessDomain.Lcu,
                UnknownHashesAtStart = initial,
                ScannedChunks = checkedCandidates,
                Matches = matches
            };
        }

        public async Task<HashGuessRunResult> RunLcuExtendedGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                long checkedCandidates = 0;
                bool ShouldRun(string subId) => selectedSubMethods == null || selectedSubMethods.Contains(subId);

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-ext-wordaddition"))
                {
                    progress?.Report(engine.CreateProgress("LCU Extended: basename word addition", 0));
                    checkedCandidates += _lcuGuesser.AddBasenameWord(
                        engine,
                        cancellationToken,
                        count => progress?.Report(
                            engine.CreateProgress("LCU Extended: basename word addition", count)),
                        rootDirectory: rootDirectory);
                }

                if (engine.RemainingUnknownCount > 0 && ShouldRun("lcu-ext-v1tft"))
                {
                    progress?.Report(engine.CreateProgress("LCU Extended: V1 TFT patterns"));
                    checkedCandidates += _lcuGuesser.RunV1PathPatterns(
                        engine,
                        progress,
                        cancellationToken,
                        rootDirectory: rootDirectory);
                }

                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            long checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Lcu, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Lcu, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunLcuScopedPluginGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                int checkedCandidates = _lcuGuesser.RunScopedPluginAttacks(engine, progress, cancellationToken);
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Lcu, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Lcu, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunLcuUniversalModifierGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                string stage = "LCU: Universal modifier attack";
                progress?.Report(engine.CreateProgress(stage, 0));
                int checkedCandidates = _lcuGuesser.UniversalPluginModifierAttack(
                    engine,
                    cancellationToken,
                    pluginPattern: "rcp-*",
                    progress: current => progress?.Report(engine.CreateProgress(stage, current)));
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Lcu, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Lcu, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunLcuMediaGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                int checkedCandidates = 0;
                var mediaWords = _lcuGuesser.BuildMediaSwordlist();
                foreach (string ext in new[] { "webm", "ogg" })
                {
                    if (engine.RemainingUnknownCount == 0) break;
                    string stage = $"LCU: media {ext} substitution";
                    progress?.Report(engine.CreateProgress(stage, checkedCandidates));
                    int progressOffset = checkedCandidates;
                    checkedCandidates += _lcuGuesser.SubstituteBasenameWords(
                        engine,
                        cancellationToken,
                        plugin: "rcp-*",
                        fileExtension: ext,
                        words: mediaWords,
                        oldWordCount: 1,
                        newWordCount: 1,
                        candidateBudget: 5_000_000,
                        progress: current => progress?.Report(engine.CreateProgress(stage, progressOffset + current)));
                }
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Lcu, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Lcu, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunLcuCustomGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                int checkedCandidates = _lcuGuesser.RunCustomAttacks(engine, progress, cancellationToken, selectedSubMethods, rootDirectory);
                var matches = engine.Matches.Values
                    .OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(
                HashGuessDomain.Lcu,
                matches,
                remainingUnknowns,
                scope);
            return new HashGuessRunResult
            {
                Domain = HashGuessDomain.Lcu,
                UnknownHashesAtStart = initial,
                ScannedChunks = checkedCandidates,
                Matches = matches
            };
        }

        public async Task<HashGuessRunResult> RunLcuV1PathGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Lcu, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown, reportMatch);
                long checkedCandidates = _lcuGuesser.RunV1PathPatterns(engine, progress, cancellationToken, rootDirectory: rootDirectory);
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Lcu, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            long checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Lcu, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Lcu, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunGameExtendedGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Game, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(async () =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Game, unknown, reportMatch);
                int checkedCandidates = await _gameGuesser.RunExtendedAttacksAsync(
                    engine, rootDirectory, progress, cancellationToken, selectedSubMethods);
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Game, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Game, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Game, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunGameBannerGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Game, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Game, unknown, reportMatch);
                int checkedCandidates = _gameGuesser.GuessEsportsBanners(engine, progress, cancellationToken);
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Game, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Game, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Game, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        public async Task<HashGuessRunResult> RunGameCustomGuessingAsync(
            string rootDirectory,
            IProgress<HashGuessProgress> progress,
            CancellationToken cancellationToken,
            IProgress<HashGuessMatch> matchProgress = null,
            IReadOnlySet<string> selectedSubMethods = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            var pendingHashes = await LoadPendingHashesAsync(HashGuessDomain.Game, rootDirectory, cancellationToken, null, progress, scope);
            var unknown = pendingHashes;
            int initial = unknown.Count;
            HashGuessEngine engine = null;
            var runResult = await RunWithCancellationPersistenceAsync(() => Task.Run(() =>
            {
                Action<HashGuessMatch> reportMatch = matchProgress is null ? null : matchProgress.Report;
                engine = new HashGuessEngine(HashGuessDomain.Game, unknown, reportMatch);
                int checkedCandidates = _gameGuesser.RunCustomAttacks(engine, progress, cancellationToken, selectedSubMethods, rootDirectory);
                var matches = engine.Matches.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase).ToList();
                return (matches, checkedCandidates, engine.UnknownHashes);
            }, cancellationToken), () => engine, HashGuessDomain.Game, scope: scope, cancellationToken: cancellationToken);

            var matches = runResult.Item1;
            int checkedCandidates = runResult.Item2;
            var remainingUnknowns = runResult.Item3;
            await PersistRunResultsAsync(HashGuessDomain.Game, matches, remainingUnknowns, scope);
            return new HashGuessRunResult { Domain = HashGuessDomain.Game, UnknownHashesAtStart = initial, ScannedChunks = checkedCandidates, Matches = matches };
        }

        private async Task<HashSet<ulong>> LoadPendingHashesAsync(
            HashGuessDomain domain,
            string rootDirectory,
            CancellationToken cancellationToken,
            IReadOnlySet<ulong> sessionResolved = null,
            IProgress<HashGuessProgress> progress = null,
            HashGuessScope scope = HashGuessScope.All)
        {
            await _hashResolverService.LoadAllHashesAsync();
            // An empty selected bucket is valid; only bootstrap when no inventory has ever been saved.
            if (!_store.HasInventory(domain))
            {
                HashGuesser guesser = CreateWadGuesser(domain);
                await BuildPendingHashesAsync(domain, rootDirectory, guesser.FindWads(rootDirectory), cancellationToken,
                    sessionResolved, progress);
            }
            var unknownHashes = await _store.LoadUnknownHashesAsync(domain, cancellationToken, scope);
            unknownHashes.RemoveWhere(hash => _hashResolverService.IsKnownHash(hash));
            if (sessionResolved != null) unknownHashes.ExceptWith(sessionResolved);
            return unknownHashes;
        }

        private static HashSet<ulong> CreateSessionPending(IEnumerable<ulong> hashes, ISet<ulong> sessionResolved)
        {
            var pending = hashes.ToHashSet();
            if (sessionResolved != null)
                pending.ExceptWith(sessionResolved);
            return pending;
        }

        private async Task<HashSet<ulong>> BuildPendingHashesAsync(
            HashGuessDomain domain,
            string rootDirectory,
            IEnumerable<string> wadPaths,
            CancellationToken cancellationToken,
            IReadOnlySet<ulong> sessionResolved = null,
            IProgress<HashGuessProgress> progress = null)
        {
            HashGuesser guesser = CreateWadGuesser(domain);
            var pending = await _store.LoadUnknownHashesAsync(domain, cancellationToken);
            pending.RemoveWhere(hash => _hashResolverService.IsKnownHash(hash));
            bool unreadable = false;
            HashWadInventory wadInventory = await Task.Run(
                () => guesser.FromWads(
                    wadPaths,
                    cancellationToken,
                    (wadPath, exception) =>
                    {
                        unreadable = true;
                        _logService.LogError(exception, $"Hash Lab could not build inventory from WAD '{wadPath}'.");
                    },
                    (processedWads, totalWads, currentWad) => progress?.Report(new HashGuessProgress
                    {
                        CurrentWad = currentWad,
                        ProcessedWads = processedWads,
                        TotalWads = totalWads,
                        RemainingUnknowns = pending.Count
                    })),
                cancellationToken);
            if (unreadable)
                throw new IOException("The unknown hash inventory was not updated because some WADs could not be read.");
            if (wadInventory.WadPaths.Count == 0)
                throw new IOException("No WADs were found for the selected domain. The unknown hash inventory was not updated.");
            string version = _versionService == null ? null : await _versionService.GetGameVersionAsync(rootDirectory);
            // Without installed version metadata, a stable WAD inventory fingerprint identifies updates.
            string patch = !string.IsNullOrWhiteSpace(version) ? $"version:{version}" :
                $"wads:{wadInventory.WadPaths.Count}:{wadInventory.ChunkCount}:{wadInventory.Hashes.Count}:{wadInventory.HashXor:x16}:{wadInventory.HashSum:x16}";
            await _store.SaveScannedInventoryAsync(domain, wadInventory.Hashes, patch,
                _hashResolverService.IsKnownHash, cancellationToken);
            pending = await _store.LoadUnknownHashesAsync(domain, cancellationToken);
            if (sessionResolved != null) pending.ExceptWith(sessionResolved);
            return pending;
        }

        public Task<int> GetUnknownCountAsync(HashGuessDomain domain, CancellationToken cancellationToken,
            HashGuessScope scope = HashGuessScope.All)
        {
            return _store.LoadUnknownCountAsync(domain, cancellationToken, scope);
        }

    }
}
