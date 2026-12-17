using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Parsers;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Core.Meta;
using LeagueToolkit.Core.Meta.Properties;
using LeagueToolkit.Core.Wad;
using LeagueToolkit.Hashing;

namespace AssetsManager.Services.Hashes.Guessers.Game
{
    internal sealed partial class GameHashGuesser
    {
        private readonly ConditionalWeakTable<HashGuessEngine, ConcurrentDictionary<string, byte>> _scannedWadCharacters = new();
        private readonly ConditionalWeakTable<HashGuessEngine, ItemIconSession> _itemIcons = new();
        private readonly ConditionalWeakTable<HashGuessEngine, RegaliaMatchIndex> _regaliaMatches = new();
        private readonly ConditionalWeakTable<HashGuessEngine, GameBinLinkTemplateIndex> _linkTemplates = new();
        private readonly ConditionalWeakTable<HashGuessEngine, GameAnimationFormIndex> _animationForms = new();
        private sealed record RegaliaMatchIndex(HashSet<ulong> Targets, Dictionary<ulong, string> Paths);

        internal override void ReleaseMemory()
        {
            base.ReleaseMemory();
            _scannedWadCharacters.Clear();
            _regaliaMatches.Clear();
            _itemIcons.Clear();
            _linkTemplates.Clear();
            _animationForms.Clear();
        }

        internal override bool ShouldGrepExtension(string extension) =>
            extension is not ("dds" or "jpg" or "png" or "tga" or "ttf" or "otf" or "ogg" or "webm" or
                "anm" or "skl" or "skn" or "scb" or "sco" or "troybin" or "bnk" or "wpk" or "tex");

        internal override void GrepWad(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Count == 0) return;

            // Local wrappers for Check (CDTB check) and CheckIter (CDTB check_iter) keep
            // the current engine, source WAD/chunk and cancellation context on every call.
            // The candidate overload also preserves each candidate's strategy.
            void CheckGame(string path, HashGuessStrategy strategy = HashGuessStrategy.BinLengthPath)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.IsNullOrEmpty(path))
                    Check(engine, path, strategy, sourceWadPath, sourceChunkHash);
            }

            void CheckGameIter(IEnumerable<string> paths, HashGuessStrategy strategy = HashGuessStrategy.BinLengthPath) =>
                CheckIter(engine, paths, strategy, sourceWadPath, cancellationToken, sourceChunkHash);

            void CheckGameCandidates(IEnumerable<HashGuessCandidate> candidates) =>
                CheckIter(engine, candidates, sourceWadPath, cancellationToken, sourceChunkHash: sourceChunkHash);

            void CheckBinPath(string path)
            {
                if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
                    CheckGameCandidates(ExpandGrepFilePath(path, HashGuessStrategy.BinLengthPath));
                else CheckGame(path);
                if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    string stem = path[..^4];
                    CheckGame(stem + ".tex", HashGuessStrategy.ImageExtensionVariant);
                    CheckGame(stem + ".dds", HashGuessStrategy.ImageExtensionVariant);
                }
                else if (path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                {
                    CheckGame(path[..^4] + ".tex", HashGuessStrategy.ImageExtensionVariant);
                }
            }

            if (sourcePath.Equals("data/all_lua_files.manifest", StringComparison.OrdinalIgnoreCase))
            {
                CheckGameCandidates(ExtractLuaManifestCandidates(data, cancellationToken));
                return;
            }

            if (ImageAutoAtlas.IsAtlas(data.AsSpan()))
            {
                GuessImageAutoAtlasPaths(engine, data, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (engine.RemainingUnknownCount == 0) return;

            string extension = Path.GetExtension(sourcePath).TrimStart('.').ToLowerInvariant();
            bool isPropertyBin = FileTypeDetector.IsPropertyBin(data.AsSpan());
            if (!isPropertyBin && !ShouldGrepExtension(extension))
            {
                return; // don't grep filetypes known to not contain full paths
            }

            bool isBin = isPropertyBin || extension is "bin" or "inibin";
            if (isBin)
            {
                string text = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match match in Regex.Matches(text, @"(?:ASSETS|Common|DATA(?:_SOON)?|Characters|Shaders|Maps|Gameplay|ClientStates|Patching|Loadouts|Global|LEVELS|UX|UIAutoAtlas)[/\\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int offset = match.Index;
                    if (offset < 2) continue;
                    int length = ByteAt(data, offset - 2) | (ByteAt(data, offset - 1) << 8);
                    if (length <= 0 || offset + length > data.Count) continue;
                    string path = text.Substring(offset, length);
                    if (!IsAscii(path)) continue;
                    path = NormalizePath(path);
                    if (!seenPaths.Add(path)) continue;
                    CheckBinPath(path);
                    if (path.StartsWith("data_soon/", StringComparison.Ordinal))
                        CheckBinPath("data/" + path[10..]);

                    if (path.StartsWith("characters/", StringComparison.OrdinalIgnoreCase))
                    {
                        CheckBinPath($"assets/{path}");
                        CheckBinPath($"data/{path}");
                    }
                    else if (path.StartsWith("loadouts/tftdamageskins/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("loadouts/tftzoomskins/", StringComparison.OrdinalIgnoreCase))
                    {
                        ProbeTftLoadoutBinFamily(engine, path, sourceWadPath, sourceChunkHash);
                    }
                    else if (path.StartsWith("data/characters/pet", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("assets/characters/pet", StringComparison.OrdinalIgnoreCase))
                    {
                        ProbePetThemeCandidates(engine, path, sourceWadPath, sourceChunkHash);
                    }
                    else if (path.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("assets/shaders/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("data/shaders/", StringComparison.OrdinalIgnoreCase))
                    {
                        string shaderExtension = ShaderExtensions.FirstOrDefault(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
                        string shaderBase = shaderExtension == null ? path : path[..^shaderExtension.Length];
                        var candidateBases = path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                                             path.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
                            ? new[] { shaderBase }
                            : new[] { $"assets/{shaderBase}", $"data/{shaderBase}", $"assets/shaders/generated/{shaderBase}" };
                        foreach (string candidateBase in candidateBases)
                        {
                            CheckGameIter(
                                ShaderExtensions.Select(extensionName =>
                                    $"{candidateBase}{extensionName}"));
                            if (engine.RemainingUnknownCount == 0) break;

                            CheckGameIter(
                                ShaderExtensions.SelectMany(extensionName =>
                                    ShaderVariants.Select(variant =>
                                        $"{candidateBase}{extensionName}{variant}")));
                            if (engine.RemainingUnknownCount == 0) break;

                            CheckGameIter(
                                ShaderExtensions.SelectMany(extensionName =>
                                    ShaderVariants.SelectMany(variant =>
                                        Enumerable.Range(0, ShaderBasePermutationCount).Select(index =>
                                            $"{candidateBase}{extensionName}{variant}_{index}"))));
                            if (engine.RemainingUnknownCount == 0) break;
                        }
                    }
                    else if (path.StartsWith("maps/mapgeometry/", StringComparison.OrdinalIgnoreCase))
                    {
                        string geometryBase = path.EndsWith(".materials.bin", StringComparison.OrdinalIgnoreCase)
                            ? path[..^14] : path.EndsWith(".mapgeo", StringComparison.OrdinalIgnoreCase) ? path[..^7] : path;
                        CheckGame($"data/{geometryBase}.mapgeo");
                        CheckGame($"data/{geometryBase}.materials.bin");
                        CheckGame($"data/{geometryBase}.navregions");
                        CheckGame($"data/{geometryBase}.navsdfinfo");
                        CheckGame(NavigationTexturePath(geometryBase));
                    }
                    else if (path.StartsWith("clientstates/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("patching/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("loadouts/", StringComparison.OrdinalIgnoreCase) ||
                             path.StartsWith("maps/", StringComparison.OrdinalIgnoreCase))
                    {
                        int separator = path.LastIndexOf('/');
                        if (separator > 0)
                        {
                            string parent = path[..separator];
                            CheckGame(parent);
                            int parentSeparator = parent.LastIndexOf('/');
                            if (parentSeparator > 0) CheckGame(parent[..parentSeparator]);
                        }
                    }
                }

                GuessDottedBinPaths(engine, data, sourceWadPath, sourceChunkHash, cancellationToken);
                if (isPropertyBin)
                {
                    BinTree cachedTree = null;
                    bool binParseAttempted = false;
                    BinTree GetCachedBinTree()
                    {
                        if (!binParseAttempted)
                        {
                            binParseAttempted = true;
                            using var stream = new MemoryStream(data.Array, data.Offset, data.Count, writable: false);
                            cachedTree = new BinTree(stream);
                        }
                        return cachedTree;
                    }

                    GuessAnimationBinPaths(engine, data, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    GuessUiAssetPaths(engine, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    GuessItemIconBinLinks(engine, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    GuessRegaliaBinChunkLinks(engine, data, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    GuessSkinRoleTextures(engine, data, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    GuessSkinCharacterBinChunkLinks(engine, data, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    BinTree materialTree = GetCachedBinTree();
                    if (GameMaterialTextureIndex.HasUnresolvedContext(engine, materialTree, sourcePath, cancellationToken))
                        GetMaterialTextureIndex(cancellationToken).Guess(engine, materialTree, sourcePath,
                            sourceWadPath, sourceChunkHash, cancellationToken);
                    if (GameMaterialTextureIndex.HasUnresolvedDynamicMaterialContext(engine, materialTree, sourcePath, cancellationToken))
                        GetMaterialTextureIndex(cancellationToken).GuessDynamicMaterialOptions(engine, materialTree, sourcePath,
                            sourceWadPath, sourceChunkHash, cancellationToken);
                    GuessSiblingLinkPaths(engine, sourceWadPath, sourceChunkHash, cancellationToken, GetCachedBinTree);
                    BinTree linkTree = GetCachedBinTree();
                    if (linkTree != null)
                    {
                        if (sourcePath.StartsWith("maps/modespecificdata/", StringComparison.OrdinalIgnoreCase))
                            GuessModeUiTextures(engine, linkTree, sourcePath, seenPaths, sourceWadPath, sourceChunkHash, cancellationToken);
                        GuessUiSceneBinPath(engine, linkTree, sourceWadPath, sourceChunkHash, cancellationToken);
                        GuessBinPropertyGluedTextures(engine, linkTree, sourcePath, sourceWadPath, sourceChunkHash, cancellationToken);
                        _linkTemplates.GetValue(engine, static _ => new GameBinLinkTemplateIndex()).Guess(engine, linkTree, HashFile.Load(),
                            _resolveBinHash, _resolveBinHash64, sourceWadPath, sourceChunkHash, cancellationToken);
                        _animationForms.GetValue(engine, static _ => new GameAnimationFormIndex()).Guess(
                            engine, linkTree, sourcePath, character => GetAnimationNames(character, cancellationToken),
                            sourceWadPath, sourceChunkHash, cancellationToken);
                    }
                }

                GuessChampionSpecialBins(engine, sourceWadPath, cancellationToken);
                return;
            }

            if (extension == "preload")
            {
                string text = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
                string directory = PathUtils.NormalizeSeparators(Path.GetDirectoryName(sourcePath));

                foreach (Match match in Regex.Matches(text, @"\bName\s*=\s*(?:""([^""\r\n]+)""|'([^'\r\n]+)')"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                    if (!IsAscii(value)) continue;
                    string path = NormalizePath(value);
                    GuessNamespacedPreloadScripts(engine, path, sourceWadPath, sourceChunkHash, cancellationToken);
                    if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
                    {
                        string prefix = path[..^4];
                        CheckGame(path, HashGuessStrategy.PreloadReference);
                        CheckGame(prefix + ".luabin", HashGuessStrategy.LuaVariant);
                        CheckGame(prefix + ".luabin64", HashGuessStrategy.LuaVariant);
                    }
                    else if (path.EndsWith(".troy", StringComparison.OrdinalIgnoreCase))
                    {
                        CheckGame($"data/shared/particles/{path[..^5]}.troybin", HashGuessStrategy.PreloadReference);
                        if (path.StartsWith("data/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                            CheckGame(path[..^5] + ".troybin", HashGuessStrategy.PreloadReference);
                    }
                    else if (path.StartsWith("shaders", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (string ext in ShaderExtensions)
                        {
                            CheckGame($"assets/shaders/generated/{path}{ext}", HashGuessStrategy.PreloadReference);
                            foreach (string variant in ShaderVariants)
                            {
                                CheckGame($"assets/shaders/generated/{path}{ext}{variant}", HashGuessStrategy.PreloadReference);
                            }
                        }
                    }
                    else if (!string.IsNullOrEmpty(directory))
                    {
                        string reference = path.EndsWith(".preload", StringComparison.OrdinalIgnoreCase) ? path : path + ".preload";
                        CheckGame(ResolveGrepReference(directory, reference), HashGuessStrategy.PreloadReference);
                    }
                }
                return;
            }

            if (extension is "hls" or "hlsl" or "ps_2_0" or "ps_3_0" or "vs_2_0" or "vs_3_0" or "ps" or "vs" or "cs")
            {
                string text = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
                string directory = PathUtils.NormalizeSeparators(Path.GetDirectoryName(sourcePath));
                if (string.IsNullOrEmpty(directory)) return;
                foreach (Match match in Regex.Matches(text, @"#include ""([^""]+)"""))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string reference = match.Groups[1].Value;
                    if (!IsAscii(reference)) continue;
                    CheckGame(ResolveGrepReference(directory, reference), HashGuessStrategy.ShaderInclude);
                }
                return;
            }

            if (extension == "atlas")
            {
                string text = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
                string directory = PathUtils.NormalizeSeparators(Path.GetDirectoryName(sourcePath));
                if (string.IsNullOrEmpty(directory)) return;
                foreach (string line in text.Split('\n'))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string reference = line.Trim();
                    if (reference.Length == 0 || !IsAscii(reference)) continue;
                    CheckGame(ResolveGrepReference(directory, reference), HashGuessStrategy.AtlasReference);
                }
                return;
            }

            CheckGameCandidates(GrepFile(data, cancellationToken));
        }

        private static string ResolveGrepReference(string directory, string reference)
        {
            string path = NormalizePath(reference);
            bool rooted = path.StartsWith('/') || path.StartsWith("assets/", StringComparison.Ordinal) || path.StartsWith("data/", StringComparison.Ordinal);
            return NormalizePath(PathUtils.NormalizeVirtualPath(rooted ? path.TrimStart('/') : $"{directory}/{path}"));
        }

        /// <summary>
        /// An unresolved texture link often lives next to its own name and to files in its folder
        /// (TFT shop data carries its item name and paths under the unit's images folder). Every
        /// sibling folder is combined with every sibling identifier of the same struct.
        /// </summary>
        private void GuessSiblingLinkPaths(
            HashGuessEngine engine,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken,
            Func<BinTree> binTreeFactory)
        {
            BinTree tree;
            try
            {
                tree = binTreeFactory();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return;
            }
            if (tree == null) return;
            IReadOnlyDictionary<ulong, string> knownPaths = null;

            foreach (BinTreeObject item in tree.Objects.Values)
                VisitScope(item.Properties.Values);
            foreach (var patch in tree.DataOverrides) VisitProperty(patch.Property);

            void VisitScope(IEnumerable<BinTreeProperty> properties)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool hasUnresolvedLink = false;
                foreach (BinTreeProperty property in properties)
                    if (property is BinTreeWadChunkLink link && link.Value != 0 && engine.UnknownHashes.Contains(link.Value))
                        hasUnresolvedLink = true;
                if (hasUnresolvedLink) GuessScope(properties);

                foreach (BinTreeProperty property in properties) VisitProperty(property);
            }

            void VisitProperty(BinTreeProperty property)
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (property)
                {
                    case BinTreeStruct structure: VisitScope(structure.Properties.Values); break;
                    case BinTreeContainer container:
                        GuessContainerChannelSiblings(container);
                        foreach (var child in container.Elements) VisitProperty(child);
                        break;
                    case BinTreeOptional { Value: not null } optional: VisitProperty(optional.Value); break;
                    case BinTreeMap map:
                        foreach (var pair in map) { VisitProperty(pair.Key); VisitProperty(pair.Value); }
                        break;
                }
            }

            void GuessContainerChannelSiblings(BinTreeContainer container)
            {
                if (container.Elements.Count < 2 || engine.RemainingUnknownCount == 0) return;

                bool hasUnresolved = false;
                var resolvedTextures = new List<string>();
                foreach (BinTreeStruct element in container.Elements.OfType<BinTreeStruct>())
                {
                    foreach (BinTreeWadChunkLink link in element.Properties.Values.OfType<BinTreeWadChunkLink>())
                    {
                        if (link.Value == 0) continue;
                        if (engine.UnknownHashes.Contains(link.Value))
                            hasUnresolved = true;
                        else if ((knownPaths ??= HashFile.Load()).TryGetValue(link.Value, out string resolvedPath) &&
                                 (resolvedPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ||
                                  resolvedPath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)))
                            resolvedTextures.Add(NormalizePath(resolvedPath));
                    }
                }
                if (!hasUnresolved || resolvedTextures.Count == 0) return;

                string[] channelSuffixes =
                {
                    "_alb", "_albedo", "_diff", "_diffuse", "_color", "_basecolor",
                    "_n", "_nm", "_normal", "_mask", "_rma", "_s", "_spec", "_specular", "_emissive", "_glow"
                };
                foreach (string resolved in resolvedTextures)
                {
                    string ext = Path.GetExtension(resolved);
                    string withoutExt = resolved[..^ext.Length];
                    foreach (string channel in channelSuffixes)
                    {
                        if (!withoutExt.EndsWith(channel, StringComparison.Ordinal)) continue;
                        string stem = withoutExt[..^channel.Length];
                        foreach (string replacement in channelSuffixes)
                        {
                            if (replacement == channel) continue;
                            Check(engine, stem + replacement + ext, HashGuessStrategy.BinLinkSibling, sourceWadPath, sourceChunkHash);
                            if (engine.RemainingUnknownCount == 0) return;
                        }
                        break;
                    }
                }
            }

            void GuessScope(IEnumerable<BinTreeProperty> properties)
            {
                var folders = new HashSet<string>(StringComparer.Ordinal);
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (BinTreeProperty property in properties)
                {
                    string siblingPath = property switch
                    {
                        BinTreeString text => text.Value,
                        BinTreeWadChunkLink link when link.Value != 0 &&
                            (knownPaths ??= HashFile.Load()).TryGetValue(link.Value, out string path) => path,
                        _ => null
                    };
                    if (string.IsNullOrWhiteSpace(siblingPath)) continue;
                    string normalized = NormalizePath(siblingPath);
                    int slash = normalized.LastIndexOf('/');
                    if (slash > 0 && normalized.IndexOf('.', slash) > slash)
                    {
                        string folder = normalized[..slash];
                        folders.Add(folder);
                        // Unit art sits in the character's base images folder whatever the referencing path.
                        Match character = Regex.Match(folder, @"^assets/characters/[^/]+", RegexOptions.CultureInvariant);
                        if (character.Success) folders.Add($"{character.Value}/skins/base/images");
                    }
                    else if (property is BinTreeString && IsSiblingName(normalized))
                    {
                        names.Add(normalized);
                    }
                }

                foreach (string folder in folders)
                foreach (string name in names)
                {
                    Check(engine, $"{folder}/{name}.tex", HashGuessStrategy.BinLinkSibling, sourceWadPath, sourceChunkHash);
                    Check(engine, $"{folder}/{name}.dds", HashGuessStrategy.BinLinkSibling, sourceWadPath, sourceChunkHash);
                    if (engine.RemainingUnknownCount == 0) return;
                }
            }

            static bool IsSiblingName(string value) =>
                value.Length is >= 3 and <= 64 &&
                value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        }

        private void GuessDottedBinPaths(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken)
        {
            if (data.Array is null || data.Count < 16) return;

            try
            {
                using var stream = new MemoryStream(data.Array, data.Offset, data.Count, writable: false);
                using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
                string magic = Encoding.ASCII.GetString(reader.ReadBytes(4));
                if (magic == "PTCH")
                {
                    if (reader.ReadUInt32() != 1) return;
                    reader.ReadUInt32();
                    magic = Encoding.ASCII.GetString(reader.ReadBytes(4));
                }
                if (magic != "PROP") return;

                uint version = reader.ReadUInt32();
                if (version is not (1 or 2 or 3)) return;
                if (version >= 2)
                {
                    uint dependencyCount = reader.ReadUInt32();
                    if (dependencyCount > data.Count / sizeof(ushort)) return;
                    for (uint index = 0; index < dependencyCount; index++)
                    {
                        ushort length = reader.ReadUInt16();
                        if (length > stream.Length - stream.Position) return;
                        stream.Position += length;
                    }
                }

                uint objectCount = reader.ReadUInt32();
                if (objectCount > data.Count / 10 || (long)objectCount * sizeof(uint) > stream.Length - stream.Position)
                    return;
                stream.Position += (long)objectCount * sizeof(uint);

                string[] dottedBinTargetPrefixes =
                {
                    "loadouts/companions",
                    "loadouts/summoneremotesvfx",
                    "loadouts/summoneremotes",
                    "loadouts/tftdamageskins",
                    "loadouts/tftzoomskins"
                };

                for (uint index = 0; index < objectCount; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    long objectOffset = stream.Position;
                    uint objectSize = reader.ReadUInt32();
                    uint objectPathHash = reader.ReadUInt32();
                    long nextObjectOffset = objectOffset + sizeof(uint) + objectSize;
                    if (objectSize < 6 || nextObjectOffset < stream.Position || nextObjectOffset > stream.Length)
                        return;
                    foreach (string prefix in dottedBinTargetPrefixes)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Check(
                            engine,
                            $"{prefix}.{objectPathHash:x8}.bin",
                            HashGuessStrategy.BinEntry,
                            sourceWadPath,
                            sourceChunkHash);
                        if (engine.RemainingUnknownCount == 0) return;
                    }
                    stream.Position = nextObjectOffset;
                }
            }
            catch (Exception exception) when (exception is EndOfStreamException or IOException or ArgumentException)
            {
                _logService?.LogDebug($"GAME dotted BIN object scan skipped malformed data: {exception.Message}");
            }
        }

        // Basic Suite retains its sorted, unique candidate traversal and progress counts.
        private IReadOnlyList<string> GetDynamicLoadoutRegaliaPaths(CancellationToken cancellationToken) =>
            Corpus.GetOrCreate("dynamic-loadout-regalia-paths", _ =>
                EnumerateDynamicLoadoutRegaliaPaths(cancellationToken)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList());

        private IEnumerable<string> EnumerateDynamicLoadoutRegaliaPaths(CancellationToken cancellationToken)
        {
            IReadOnlyList<string> knownPaths = KnownPaths;
            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queueTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", "ranked_5s_", "ranked_solo_5s_", "ranked_flex_5s_", "ranked_3s_", "ranked_tft_", "arena_" };
            var tierTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var typeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", "_banner", "_crest", "_border", "_wings", "_flag", "_pedestal", "_badge" };
            var sizeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", "_512x512", "_256x256", "_1024x1024", "_128x128" };
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".tex", ".dds", ".png" };

            var regaliaRegex = new Regex(@"^(?<dir>(?:assets|data)/loadouts/regalia/[^/]+/)(?<file>[^.]+)(?<ext>\.[^.]+)$", RegexOptions.IgnoreCase);
            var trovesRegex = new Regex(@"^(?:plugins/rcp-be-lol-game-data/global/default/)?(?<dir>(?:assets|data)/ux/tft/troves_bannercontent/[^/]+/)(?<file>[^.]+)(?:\.[^./]+)?(?<ext>\.[^.]+)$", RegexOptions.IgnoreCase);

            for (int i = 0; i < knownPaths.Count; i++)
            {
                if ((i & 0x3ff) == 0) cancellationToken.ThrowIfCancellationRequested();
                string p = knownPaths[i];
                if (p.StartsWith("assets/loadouts/summoneremotes/", StringComparison.OrdinalIgnoreCase))
                    yield return Regex.Replace(p, @"_(?:inventory|glow)\.(?:tex|dds)$", "_selector.tex", RegexOptions.IgnoreCase);
                if (p.Contains("loadouts/regalia", StringComparison.OrdinalIgnoreCase))
                {
                    Match match = regaliaRegex.Match(p);
                    if (!match.Success) continue;

                    directories.Add(match.Groups["dir"].Value.ToLowerInvariant());
                    extensions.Add(match.Groups["ext"].Value.ToLowerInvariant());

                    string file = match.Groups["file"].Value.ToLowerInvariant();
                    string[] parts = file.Split('_', StringSplitOptions.RemoveEmptyEntries);
                    foreach (string part in parts)
                    {
                        if (part.Contains('x') && part.All(c => char.IsDigit(c) || c == 'x'))
                            sizeTokens.Add($"_{part}");
                        else if (part is "iron" or "bronze" or "silver" or "gold" or "platinum" or "emerald" or "diamond" or "master" or "grandmaster" or "challenger" or "unranked")
                            tierTokens.Add(part);
                    }
                }
                else if (p.Contains("troves_bannercontent", StringComparison.OrdinalIgnoreCase))
                {
                    Match match = trovesRegex.Match(p);
                    if (!match.Success) continue;

                    string dir = match.Groups["dir"].Value.ToLowerInvariant();
                    string file = match.Groups["file"].Value.ToLowerInvariant();

                    yield return $"{dir}{file}.tex";
                    yield return $"{dir}{file}.dds";
                    yield return $"{dir}{file}.png";
                }
                else if (p.Contains("loadouts/companions", StringComparison.OrdinalIgnoreCase) || p.Contains(".cutscene.bin", StringComparison.OrdinalIgnoreCase))
                {
                    string clean = p;
                    if (clean.StartsWith("plugins/rcp-be-lol-game-data/global/default/", StringComparison.OrdinalIgnoreCase))
                        clean = clean[44..];
                    if (clean.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                        clean = clean[7..];
                    if (clean.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                        clean = clean[5..];

                    yield return clean;
                    yield return $"data/{clean}";
                    yield return $"assets/{clean}";
                }
            }

            var cutscenePets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var petThemeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base", "tier1" };
            for (int i = 0; i < knownPaths.Count; i++)
            {
                if ((i & 0x3ff) == 0) cancellationToken.ThrowIfCancellationRequested();
                string p = knownPaths[i];
                if (p.StartsWith("data/characters/pet", StringComparison.OrdinalIgnoreCase) ||
                    p.StartsWith("assets/characters/pet", StringComparison.OrdinalIgnoreCase))
                {
                    int slash1 = p.IndexOf('/', 16);
                    if (slash1 > 0)
                    {
                        string pet = p[16..slash1];
                        string cleanPet = pet.StartsWith("pet", StringComparison.OrdinalIgnoreCase) ? pet[3..] : pet;
                        cutscenePets.Add(cleanPet);
                        cutscenePets.Add(pet);
                    }
                }
                if (p.Contains("/themes/", StringComparison.OrdinalIgnoreCase))
                {
                    int themeIdx = p.IndexOf("/themes/", StringComparison.OrdinalIgnoreCase);
                    int nextSlash = p.IndexOf('/', themeIdx + 8);
                    if (nextSlash > 0)
                    {
                        petThemeTokens.Add(p.Substring(themeIdx + 8, nextSlash - (themeIdx + 8)).ToLowerInvariant());
                    }
                }
            }

            foreach (string pet in cutscenePets)
            foreach (string theme in petThemeTokens)
            {
                for (int tier = 1; tier <= 3; tier++)
                {
                    yield return $"loadouts/companions/{pet}_{theme}_{theme}_tier{tier}.cutscene.bin";
                    yield return $"loadouts/companions/{pet}_{theme}_tier{tier}.cutscene.bin";
                    yield return $"data/loadouts/companions/{pet}_{theme}_{theme}_tier{tier}.cutscene.bin";
                    yield return $"assets/loadouts/companions/{pet}_{theme}_{theme}_tier{tier}.cutscene.bin";
                }
            }

            var tftLoadoutStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < knownPaths.Count; i++)
            {
                if ((i & 0x3ff) == 0) cancellationToken.ThrowIfCancellationRequested();
                string p = knownPaths[i];
                if (p.Contains("tftdamageskins", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("tftzoomskins", StringComparison.OrdinalIgnoreCase))
                {
                    int lastSlash = p.LastIndexOf('/');
                    if (lastSlash < 0) continue;
                    string filename = p[(lastSlash + 1)..];
                    int dot = filename.IndexOf('.');
                    string stem = dot > 0 ? filename[..dot] : filename;
                    stem = stem.Replace("_tier1", "", StringComparison.OrdinalIgnoreCase)
                               .Replace("_tier2", "", StringComparison.OrdinalIgnoreCase)
                               .Replace("_tier3", "", StringComparison.OrdinalIgnoreCase)
                               .Replace("_small", "", StringComparison.OrdinalIgnoreCase)
                               .Replace("boom_", "", StringComparison.OrdinalIgnoreCase);
                    if (stem.Length > 0 && !stem.All(char.IsDigit))
                        tftLoadoutStems.Add(stem.ToLowerInvariant());
                }
                else if (p.StartsWith("data/characters/petchibi", StringComparison.OrdinalIgnoreCase) &&
                         p.Contains("/animations/", StringComparison.OrdinalIgnoreCase) &&
                         p.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                {
                    int charStart = "data/characters/pet".Length;
                    int animIdx = p.IndexOf("/animations/", charStart, StringComparison.OrdinalIgnoreCase);
                    if (animIdx > charStart)
                    {
                        string chibiName = p[charStart..animIdx];
                        string theme = Path.GetFileNameWithoutExtension(p);
                        if (!string.IsNullOrEmpty(theme) &&
                            !theme.Equals("base", StringComparison.OrdinalIgnoreCase) &&
                            !theme.StartsWith("skin", StringComparison.OrdinalIgnoreCase))
                        {
                            tftLoadoutStems.Add($"{chibiName}_{theme}".ToLowerInvariant());
                        }
                    }
                }
                else if (p.StartsWith("assets/characters/petchibi", StringComparison.OrdinalIgnoreCase) &&
                         p.Contains("/hud/icon_chibi", StringComparison.OrdinalIgnoreCase))
                {
                    int iconIdx = p.LastIndexOf("/icon_", StringComparison.OrdinalIgnoreCase);
                    if (iconIdx >= 0)
                    {
                        string file = Path.GetFileNameWithoutExtension(p[(iconIdx + 6)..]);
                        string[] parts = file.Split('_', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2)
                            tftLoadoutStems.Add($"{parts[0]}_{parts[1]}".ToLowerInvariant());
                    }
                }
            }

            foreach (string stem in tftLoadoutStems)
            {
                foreach (string root in TftLoadoutRootDirs)
                {
                    foreach (string tpl in TftLoadoutBinTemplates)
                    {
                        yield return $"{root}tftdamageskins/{string.Format(CultureInfo.InvariantCulture, tpl, stem)}";
                        yield return $"{root}tftzoomskins/{string.Format(CultureInfo.InvariantCulture, tpl, stem)}";
                    }
                }
            }

            foreach (string dir in directories)
            foreach (string queue in queueTokens)
            foreach (string tier in tierTokens)
            foreach (string type in typeTokens)
            foreach (string size in sizeTokens)
            foreach (string ext in extensions)
            {
                string candidate = $"{dir}{queue}{tier}{type}{size}{ext}".ToLowerInvariant().Replace("__", "_");
                yield return candidate;
            }
        }

        private static readonly Regex SkinPathRegex = new(
            @"characters/(?<champ>[^/]+)/(?:(?:skins|themes)/(?<skin>base|(?:skin|theme)0*(?<num>\d+))|themes/(?<skin>[^/]+))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex MaterialPathRegex = new(
            @"characters/(?<champ>[^/]+)/(?<folder>skins|themes)/(?<skin>[^/]+)(?:/materials)?/(?<mat>[^/]+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
						


        private static readonly string[] TftLoadoutRootDirs = { "loadouts/", "global/loadouts/", "data/loadouts/", "assets/loadouts/" };
        private static readonly string[] TftLoadoutBinTemplates =
        {
            "{0}.vfxdefinition.bin",
            "{0}.resourcebin.bin",
            "{0}_tier1.resourcebin.bin",
            "{0}_tier2.resourcebin.bin",
            "{0}_tier3.resourcebin.bin",
            "{0}_tier1.cutscene.bin",
            "{0}_tier2.cutscene.bin",
            "{0}_tier3.cutscene.bin",
            "{0}.cutscene.bin"
        };

        private void ProbeTftLoadoutBinFamily(HashGuessEngine engine, string path, string sourceWadPath, ulong sourceChunkHash)
        {
            const string dmgPrefix = "loadouts/tftdamageskins/";
            const string zoomPrefix = "loadouts/tftzoomskins/";
            string kind;
            string rest;
            if (path.StartsWith(dmgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                kind = "tftdamageskins";
                rest = path[dmgPrefix.Length..];
            }
            else if (path.StartsWith(zoomPrefix, StringComparison.OrdinalIgnoreCase))
            {
                kind = "tftzoomskins";
                rest = path[zoomPrefix.Length..];
            }
            else
            {
                return;
            }

            int slash = rest.IndexOf('/');
            string stem = slash > 0 ? rest[..slash] : rest;
            int dot = stem.IndexOf('.');
            if (dot > 0) stem = stem[..dot];
            if (string.IsNullOrWhiteSpace(stem) || stem.All(char.IsDigit)) return;

            stem = stem.ToLowerInvariant();
            foreach (string root in TftLoadoutRootDirs)
            {
                foreach (string tpl in TftLoadoutBinTemplates)
                {
                    Check(engine, $"{root}{kind}/{string.Format(CultureInfo.InvariantCulture, tpl, stem)}", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                }
            }
        }

        private static readonly string[] CommonPetTextureParts =
        {
            "props", "prop", "eye", "eyes", "body", "weapon", "hat", "wings", "tail", "cape", "hair", "face", "outfit"
        };

        private void ProbePetThemeCandidates(HashGuessEngine engine, string path, string sourceWadPath, ulong sourceChunkHash)
        {
            if (engine.RemainingUnknownCount == 0) return;

            // 1. data/characters/pet<name>/animations/<theme>.bin -> Chibi TFT loadout BINs + pet theme textures
            const string dataPetPrefix = "data/characters/pet";
            if (path.StartsWith(dataPetPrefix, StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                int animIdx = path.IndexOf("/animations/", dataPetPrefix.Length, StringComparison.OrdinalIgnoreCase);
                if (animIdx > dataPetPrefix.Length)
                {
                    string shortName = path[dataPetPrefix.Length..animIdx].ToLowerInvariant();
                    string petName = "pet" + shortName;
                    string theme = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    if (!string.IsNullOrEmpty(theme) &&
                        !theme.Equals("base", StringComparison.OrdinalIgnoreCase) &&
                        !theme.StartsWith("skin", StringComparison.OrdinalIgnoreCase))
                    {
                        if (shortName.StartsWith("chibi", StringComparison.OrdinalIgnoreCase))
                        {
                            ProbeTftLoadoutBinFamily(engine, $"loadouts/tftdamageskins/{shortName}_{theme}", sourceWadPath, sourceChunkHash);
                        }

                        Check(engine, $"assets/characters/{petName}/themes/{theme}/{petName}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        Check(engine, $"assets/characters/{petName}/themes/{theme}/{petName}_{theme}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        Check(engine, $"assets/characters/{petName}/themes/{theme}/pet_{shortName}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        foreach (string part in CommonPetTextureParts)
                        {
                            Check(engine, $"assets/characters/{petName}/themes/{theme}/pet_{shortName}_{part}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                            Check(engine, $"assets/characters/{petName}/themes/{theme}/{petName}_{theme}_{part}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        }
                    }
                }
                return;
            }

            // 2. assets/characters/pet<name>/themes/<theme>/... -> underscore pet_<name>_<part>_<theme>_tx_cm.tex
            const string assetPetPrefix = "assets/characters/pet";
            if (path.StartsWith(assetPetPrefix, StringComparison.OrdinalIgnoreCase))
            {
                int themesIdx = path.IndexOf("/themes/", assetPetPrefix.Length, StringComparison.OrdinalIgnoreCase);
                if (themesIdx > assetPetPrefix.Length)
                {
                    string shortName = path[assetPetPrefix.Length..themesIdx].ToLowerInvariant();
                    string petName = "pet" + shortName;
                    string rest = path[(themesIdx + "/themes/".Length)..];
                    int slash = rest.IndexOf('/');
                    string theme = (slash > 0 ? rest[..slash] : rest).ToLowerInvariant();
                    if (!string.IsNullOrEmpty(theme) && !theme.Equals("base", StringComparison.OrdinalIgnoreCase))
                    {
                        Check(engine, $"assets/characters/{petName}/themes/{theme}/pet_{shortName}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        Check(engine, $"assets/characters/{petName}/themes/{theme}/{petName}_{theme}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        foreach (string part in CommonPetTextureParts)
                        {
                            Check(engine, $"assets/characters/{petName}/themes/{theme}/pet_{shortName}_{part}_{theme}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                            Check(engine, $"assets/characters/{petName}/themes/{theme}/{petName}_{theme}_{part}_tx_cm.tex", HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                        }
                    }
                }
            }
        }

        private static readonly string[] CanonicalMaterialRoles =
        {
            "", "_mask", "_scroll", "_scrollmask", "_flowmap", "_matcap",
            "_bloom", "_bloommask", "_bloom_mask", "_bloom_mask2", "_outline", "_outlinemask", "_outline_mask",
            "_corruptgradient", "_corruptgradient2", "_corruptgradient3",
            "_colormask", "_color_mask", "_screenspace_mask", "_screenspacemask",
            "_distortion", "_pattern", "_lut", "_flipbook", "_pattern01", "_pattern02", "_deformmask", "_rma"
        };

        private static readonly uint ItemDataClassHash = Fnv1a.HashLower("ItemData");
        private static readonly uint AnvilDataClassHash = Fnv1a.HashLower("AnvilData");

        private const string ItemIconRoot = "assets/items/icons2d/";
        private const string ItemAtlasRoot = ItemIconRoot + "autoatlas/";

        private sealed record GrepTextureIndex(string[] IconStems, string[] AtlasDirectories,
            Dictionary<string, string[]> LegacyTextures, Dictionary<string, HashSet<string>> SpriteVariants);

        private sealed class ItemIconSession
        {
            internal readonly HashSet<string> Stems = new(StringComparer.Ordinal);
            internal readonly HashSet<string> Directories = new(StringComparer.Ordinal);
            internal bool CheckedCatalog;
        }

        private static string ItemIconStem(string path)
        {
            string file = Path.GetFileName(path);
            int dot = file.IndexOf('.');
            return dot > 0 ? file[..dot] : file;
        }

        private static void LearnAtlasDirectory(string path, HashSet<string> directories)
        {
            if (!path.StartsWith(ItemAtlasRoot, StringComparison.Ordinal)) return;
            int slash = path.LastIndexOf('/');
            if (slash >= ItemAtlasRoot.Length) directories.Add(path[..(slash + 1)]);
        }

        private GrepTextureIndex GetGrepTextureIndex(CancellationToken cancellationToken) =>
            Corpus.GetOrCreate("game-grep-textures", paths =>
            {
                var stems = new HashSet<string>(StringComparer.Ordinal);
                var directories = new HashSet<string>(StringComparer.Ordinal);
                var legacy = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                var sprites = new List<string>();
                // HashFile already normalizes paths. Share one catalog walk across both BIN rules.
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (path.StartsWith(ItemIconRoot, StringComparison.Ordinal))
                    {
                        if (path.StartsWith(ItemAtlasRoot, StringComparison.Ordinal))
                        {
                            LearnAtlasDirectory(path, directories);
                            if (path.EndsWith(".png", StringComparison.Ordinal)) sprites.Add(path);
                        }
                        else if (path.AsSpan(ItemIconRoot.Length).Contains('/'))
                            continue;
                        string stem = ItemIconStem(path);
                        if (!string.IsNullOrWhiteSpace(stem)) stems.Add(stem);
                        continue;
                    }

                    if (!path.StartsWith("assets/characters/", StringComparison.Ordinal) ||
                        !path.EndsWith("_tx_cm.tex", StringComparison.Ordinal)) continue;
                    string[] parts = path.Split('/');
                    if (parts.Length != 6 || parts[3] != "skins") continue;
                    string owner = parts[2], file = parts[5];
                    if (!file.StartsWith(owner + "_", StringComparison.Ordinal)) continue;
                    var tail = file.AsSpan(owner.Length + 1);
                    if (tail.StartsWith("skin") || tail.StartsWith("base_") || tail.SequenceEqual("tx_cm.tex")) continue;
                    if (!legacy.TryGetValue(owner, out var files))
                        legacy[owner] = files = new(StringComparer.Ordinal);
                    files.Add(file);
                }
                return new GrepTextureIndex(stems.Order(StringComparer.Ordinal).ToArray(),
                    directories.Order(StringComparer.Ordinal).ToArray(),
                    legacy.ToDictionary(pair => pair.Key, pair => pair.Value.Order(StringComparer.Ordinal).ToArray(),
                        StringComparer.OrdinalIgnoreCase), LearnSpriteVariants(sprites, cancellationToken));
            });

        // Require independent pairs before projecting a size change into an unseen sibling folder.
        private static Dictionary<string, HashSet<string>> LearnSpriteVariants(List<string> paths, CancellationToken token)
        {
            var families = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                int slash = path.IndexOf('/', ItemAtlasRoot.Length);
                int end = path.Length - ".png".Length;
                int start = end;
                while (start > 0 && char.IsAsciiDigit(path[start - 1])) start--;
                if (slash < 0 || start == end || start <= path.LastIndexOf('/') + 1) continue;
                string family = path[..slash];
                if (!families.TryGetValue(family, out var names)) families[family] = names = new(StringComparer.Ordinal);
                string relative = path[(slash + 1)..start];
                if (!names.TryAdd(relative, path[start..end])) names[relative] = string.Empty;
            }

            var variants = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var (source, names) in families)
            foreach (var (destination, siblings) in families)
            {
                token.ThrowIfCancellationRequested();
                if (source == destination || names.Count < 2 || siblings.Count < 2) continue;
                var pairs = new Dictionary<(string From, string To), int>();
                foreach (var (name, from) in names)
                {
                    token.ThrowIfCancellationRequested();
                    if (from.Length == 0 || !siblings.TryGetValue(name, out string to) || to.Length == 0 || from == to) continue;
                    pairs[(from, to)] = pairs.GetValueOrDefault((from, to)) + 1;
                }
                foreach (var ((from, to), count) in pairs)
                {
                    if (count < 2) continue;
                    foreach (var (name, size) in names)
                    {
                        token.ThrowIfCancellationRequested();
                        if (size != from || siblings.ContainsKey(name)) continue;
                        if (!variants.TryGetValue(destination, out var files))
                            variants[destination] = files = new(StringComparer.Ordinal);
                        files.Add(name + to + ".png");
                    }
                }
            }
            return variants;
        }

        private void CheckPrefixedLegacySkinTextures(
            HashGuessEngine engine,
            string champ,
            string skin,
            HashSet<ulong> targets,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken)
        {
            if (targets.Count == 0 || engine.RemainingUnknownCount == 0) return;

            var legacyTexturesByChamp = GetGrepTextureIndex(cancellationToken).LegacyTextures;
            if (!legacyTexturesByChamp.TryGetValue(champ, out string[] legacyFiles)) return;

            string skinDirPrefix = $"assets/characters/{champ}/skins/{skin}/{champ}_{skin}_";
            foreach (string legacyFile in legacyFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (targets.Count == 0) break;
                if (engine.CheckNormalizedParts(skinDirPrefix, legacyFile, ReadOnlySpan<char>.Empty,
                    HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash, expectedHashes: targets))
                {
                    targets.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                }
            }
        }

        private void GuessItemIconBinLinks(
            HashGuessEngine engine,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken,
            Func<BinTree> binTreeFactory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (engine.RemainingUnknownCount == 0) return;

            string normSource = NormalizePath(sourcePath);
            bool maybeItemSource = normSource.Contains("items", StringComparison.OrdinalIgnoreCase) ||
                                   normSource.Contains("/map", StringComparison.OrdinalIgnoreCase);

            BinTree tree;
            try { tree = binTreeFactory(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return; }
            if (!maybeItemSource && (tree == null || !tree.Objects.Values.Any(o =>
                o.ClassHash == ItemDataClassHash || o.ClassHash == AnvilDataClassHash))) return;

            var index = GetGrepTextureIndex(cancellationToken);
            var session = _itemIcons.GetValue(engine, static _ => new ItemIconSession());
            var localStems = new HashSet<string>(StringComparer.Ordinal);
            var targets = new HashSet<ulong>();
            if (tree != null)
            {
                var known = HashFile.Load();
                foreach (var prop in tree.Objects.Values.SelectMany(o => o.Properties.Values).SelectMany(EnumerateAllProperties))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string path;
                    if (prop is BinTreeString text)
                        path = NormalizePath(text.Value);
                    else if (prop is BinTreeWadChunkLink link)
                    {
                        if (engine.UnknownHashes.Contains(link.Value)) targets.Add(link.Value);
                        if (!known.TryGetValue(link.Value, out path))
                        {
                            if (!engine.Matches.TryGetValue(link.Value, out var match)) continue;
                            path = match.Path;
                        }
                    }
                    else continue;

                    if (!path.StartsWith(ItemIconRoot, StringComparison.Ordinal)) continue;
                    LearnAtlasDirectory(path, session.Directories);
                    string stem = ItemIconStem(path);
                    if (!string.IsNullOrWhiteSpace(stem)) localStems.Add(stem);
                }
            }

            if (!session.CheckedCatalog)
                session.Directories.UnionWith(index.AtlasDirectories);
            foreach (string stem in localStems)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) return;
                if (session.Stems.Add(stem))
                    CheckItemIconVariants(engine, stem, sourceWadPath, sourceChunkHash);
                if (targets.Count > 0)
                    CheckAtlasVariants(engine, stem, session.Directories, sourceWadPath, sourceChunkHash, targets, cancellationToken);
            }

            if (session.CheckedCatalog) return;
            foreach (string stem in index.IconStems)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) return;
                if (session.Stems.Add(stem))
                    CheckItemIconVariants(engine, stem, "GAME item icon catalog", 0);
            }
            session.CheckedCatalog = true;
        }

        // Let explicit BIN links claim their WAD and chunk before trying unreferenced catalog combinations.
        internal void CompleteItemIconSearch(HashGuessEngine engine, CancellationToken cancellationToken)
        {
            if (!_itemIcons.TryGetValue(engine, out var session)) return;
            cancellationToken.ThrowIfCancellationRequested();
            foreach (string stem in session.Stems)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) break;
                CheckAtlasVariants(engine, stem, session.Directories, "GAME item icon catalog", 0, null, cancellationToken);
            }
            _itemIcons.Remove(engine);
        }

        private static void CheckItemIconVariants(HashGuessEngine engine, string stem, string source, ulong chunk)
        {
            engine.CheckNormalizedParts(ItemIconRoot, stem, "_jade.tex", HashGuessStrategy.BinEntry, source, chunk);
            CheckExtensions(stem);
            if (stem.Length > 6 && (stem.EndsWith("_small", StringComparison.Ordinal) || stem.EndsWith("_large", StringComparison.Ordinal)))
                CheckExtensions(stem.AsSpan(0, stem.Length - 6));

            void CheckExtensions(ReadOnlySpan<char> name)
            {
                engine.CheckNormalizedParts(ItemIconRoot, name, ".tex", HashGuessStrategy.ImageExtensionVariant, source, chunk);
                engine.CheckNormalizedParts(ItemIconRoot, name, ".dds", HashGuessStrategy.ImageExtensionVariant, source, chunk);
            }
        }

        private static void CheckAtlasVariants(HashGuessEngine engine, string stem, HashSet<string> directories,
            string source, ulong chunk, HashSet<ulong> targets, CancellationToken cancellationToken)
        {
            int underscore = stem.IndexOf('_');
            string compact = underscore > 0 && stem.IndexOf('_', underscore + 1) > 0
                ? stem[..(underscore + 1)] + stem[(underscore + 1)..].Replace("_", string.Empty, StringComparison.Ordinal)
                : null;
            foreach (string directory in directories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) break;
                engine.CheckNormalizedParts(directory, stem, ".tex", HashGuessStrategy.BinEntry, source, chunk, expectedHashes: targets);
                engine.CheckNormalizedParts(directory, stem, ".dds", HashGuessStrategy.BinEntry, source, chunk, expectedHashes: targets);
                if (compact != null)
                    engine.CheckNormalizedParts(directory, compact, ".tex", HashGuessStrategy.BinEntry, source, chunk, expectedHashes: targets);
            }
        }

        private void GuessRegaliaBinChunkLinks(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken,
            Func<BinTree> binTreeFactory = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Array is null || data.Count == 0) return;

            if (!sourcePath.Contains("regalia", StringComparison.OrdinalIgnoreCase) &&
                !sourcePath.Contains("loadouts", StringComparison.OrdinalIgnoreCase) &&
                !sourcePath.Contains("troves", StringComparison.OrdinalIgnoreCase) &&
                !sourcePath.Contains("companions", StringComparison.OrdinalIgnoreCase) &&
                !sourceWadPath.Contains("global", StringComparison.OrdinalIgnoreCase) &&
                !sourceWadPath.Contains("companion", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var unresolved = new HashSet<ulong>();
            try
            {
                BinTree tree = binTreeFactory != null
                    ? binTreeFactory()
                    : new BinTree(new MemoryStream(data.Array, data.Offset, data.Count, writable: false));
                if (tree == null) return;
                cancellationToken.ThrowIfCancellationRequested();
                foreach (ulong link in EnumerateChunkLinks(tree))
                {
                    if (engine.UnknownHashes.Contains(link))
                        unresolved.Add(link);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logService?.LogDebug($"GAME regalia BIN link scan skipped '{sourcePath}': {exception.Message}");
                return;
            }

            if (unresolved.Count == 0) return;

            // Cache only paths that match this run's targets, not the entire Cartesian product.
            RegaliaMatchIndex index = _regaliaMatches.GetValue(engine, _ =>
                BuildRegaliaMatchIndex(engine.UnknownHashes, cancellationToken));
            var addedTargets = unresolved.Where(hash => !index.Targets.Contains(hash)).ToHashSet();
            if (addedTargets.Count > 0)
            {
                // Atlases can introduce unknown sprite hashes after the initial target snapshot.
                RegaliaMatchIndex additional = BuildRegaliaMatchIndex(addedTargets, cancellationToken);
                index.Targets.UnionWith(additional.Targets);
                foreach (var pair in additional.Paths) index.Paths.Add(pair.Key, pair.Value);
            }
            foreach (string path in unresolved.Where(index.Paths.ContainsKey).Select(hash => index.Paths[hash])
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) return;
                Check(engine, path, HashGuessStrategy.BannerVariant, sourceWadPath, sourceChunkHash);
            }
        }

        private RegaliaMatchIndex BuildRegaliaMatchIndex(IEnumerable<ulong> targetHashes, CancellationToken cancellationToken)
        {
            var targets = targetHashes.ToHashSet();
            var paths = new Dictionary<ulong, string>();
            foreach (string path in EnumerateDynamicLoadoutRegaliaPaths(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ulong hash = XxHash64Ext.Hash(path);
                if (!targets.Contains(hash)) continue;
                // The old full index retained the first path in sorted order, even on a hash collision.
                if (!paths.TryGetValue(hash, out string previous) || StringComparer.OrdinalIgnoreCase.Compare(path, previous) < 0)
                    paths[hash] = path;
            }
            return new RegaliaMatchIndex(targets, paths);
        }

        private static void HarvestSubmeshTokens(string text, HashSet<string> smSet)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (string sm in text.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string smLow = sm.ToLowerInvariant();
                if (smLow.Length >= 1)
                {
                    smSet.Add(smLow);
                    string[] parts = smLow.Split('_', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 1)
                    {
                        for (int i = 1; i < parts.Length; i++)
                        {
                            smSet.Add(string.Join('_', parts.Take(i)));
                            smSet.Add(string.Join('_', parts.Skip(i)));
                        }
                        foreach (string part in parts)
                        {
                            if (part != "top" && part != "low" && part != "bot")
                                smSet.Add(part);
                        }
                    }
                }
            }
        }


        private static void HarvestSubmeshRoleTokens(string submeshName, HashSet<string> roles)
        {
            if (string.IsNullOrWhiteSpace(submeshName)) return;
            string clean = CleanRoleName(submeshName);
            if (string.IsNullOrEmpty(clean)) return;

            roles.Add(clean);
            if (clean.EndsWith("_vfx", StringComparison.Ordinal) && clean.Length > 4)
                roles.Add(clean[..^4]);

            // Sona Ultimate / DJ forms name submeshes "GenreN_*" while textures use "gearN_*" or "gear0N_*".
            Match genreMatch = Regex.Match(clean, @"^genre0*(?<num>\d+)(?:_(?<rest>.+))?$", RegexOptions.CultureInvariant);
            if (genreMatch.Success)
            {
                string num = genreMatch.Groups["num"].Value;
                string padded = num.Length == 1 ? "0" + num : num;
                string rest = genreMatch.Groups["rest"].Value;
                foreach (string prefix in new[] { $"gear{num}", $"gear{padded}" })
                {
                    if (string.IsNullOrEmpty(rest))
                    {
                        roles.Add(prefix);
                    }
                    else
                    {
                        roles.Add($"{prefix}_{rest}");
                        if (rest.EndsWith("_vfx", StringComparison.Ordinal) && rest.Length > 4)
                            roles.Add($"{prefix}_{rest[..^4]}");
                        else if (rest.Equals("hair", StringComparison.Ordinal))
                            roles.Add($"{prefix}_hair_vfx");
                    }
                }
            }

            string[] parts = clean.Split('_', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                roles.Add(string.Concat(parts));
                if (parts.Length >= 3)
                    roles.Add($"{parts[0]}{parts[1]}_{string.Join('_', parts.Skip(2))}");
                foreach (string part in parts)
                {
                    if (!string.IsNullOrWhiteSpace(part))
                    {
                        roles.Add(part);
                    }
                }

                for (int i = 1; i < parts.Length; i++)
                {
                    roles.Add(string.Join('_', parts.Skip(i)));
                    roles.Add(string.Join('_', parts.Take(i)));
                }
            }
        }

        private static void HarvestRoleTokens(string text, HashSet<string> descriptors, HashSet<string> samplerStems = null)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Contains('/')) return;

            string clean = text.Trim();
            if (clean.EndsWith("Texture", StringComparison.OrdinalIgnoreCase)) clean = clean[..^7];
            else if (clean.EndsWith("Tex", StringComparison.OrdinalIgnoreCase)) clean = clean[..^3];
            else if (clean.EndsWith("Map", StringComparison.OrdinalIgnoreCase)) clean = clean[..^3];
            clean = clean.TrimEnd('_');

            string low = clean.ToLowerInvariant();
            if (low.Length >= 3)
            {
                descriptors.Add("_" + low);
                descriptors.Add(low);
                samplerStems?.Add(low);

                string[] parts = low.Split('_', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1)
                {
                    string glued = string.Concat(parts);
                    descriptors.Add("_" + glued);
                    descriptors.Add(glued);
                    descriptors.Add("_" + string.Join('_', parts));
                    samplerStems?.Add(glued);
                    samplerStems?.Add(string.Join('_', parts));
                    foreach (string part in parts)
                    {
                        if (part.Length >= 3 && part != "texture")
                        {
                            descriptors.Add("_" + part);
                            samplerStems?.Add(part);
                            if (part.EndsWith("scroll", StringComparison.Ordinal))
                            {
                                descriptors.Add("_scrollmask");
                                samplerStems?.Add("scrollmask");
                            }
                        }
                    }
                }
            }
        }

        // Built compositionally (map kind x variant x extension) instead of hardcoding every
        // ending; both consumers below are per-unknown gated loops, so extra combinations
        // only cost hash comparisons and can catch future variants with zero false positives.
        private static readonly string[] TextureMapKinds =
        {
            "_cm", "_tx_cm", "_tx", "_base_tx_cm", "_tx_gm", "_tx_rm", "_cm_tx", "_d", "_tx_cm2",
            "_tx_cm_2", "_flowmap", "_tx_flowmap", "_cubemap", "_base_cubemap", "_noise",
            "_diffuse", "_mult", "_base_cm_tx", "_base_tx", ""
        };
        private static readonly string[] TextureMapExtensions = { ".tex", ".dds" };
        private static readonly string[] LegacyDdsTextureMapKinds = { "_tx_cm", "_tx", "_cm", "_d", "" };
        private static readonly string[] TextureMapSuffixes = BuildTextureMapSuffixes(includeJade: false);
        private static readonly string[] JadeTextureMapSuffixes = BuildTextureMapSuffixes(includeJade: true);

        private static string[] BuildTextureMapSuffixes(bool includeJade)
        {
            var suffixes = new List<string>();
            foreach (string kind in TextureMapKinds)
                suffixes.Add(kind + ".tex");
            foreach (string kind in LegacyDdsTextureMapKinds)
                suffixes.Add(kind + ".dds");
            if (includeJade)
            {
                foreach (string kind in TextureMapKinds)
                {
                    suffixes.Add(kind + ".project_jade.tex");
                    suffixes.Add(kind + ".project_jade.dds");
                }
            }
            return suffixes.ToArray();
        }

        private void GuessSkinCharacterBinChunkLinks(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken,
            Func<BinTree> binTreeFactory = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Array is null || data.Count == 0 || engine.RemainingUnknownCount == 0) return;

            BinTree tree;
            try
            {
                tree = binTreeFactory != null
                    ? binTreeFactory()
                    : new BinTree(new MemoryStream(data.Array, data.Offset, data.Count, writable: false));
                if (tree == null) return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logService?.LogDebug($"GAME skin character BIN link scan skipped '{sourcePath}': {exception.Message}");
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();

            void CollectChunkLinks(BinTreeProperty prop, HashSet<ulong> hashes)
            {
                switch (prop)
                {
                    case BinTreeWadChunkLink link:
                        if (link.Value != 0 && engine.UnknownHashes.Contains(link.Value))
                            hashes.Add(link.Value);
                        break;
                    case BinTreeStruct str:
                        foreach (BinTreeProperty p in str.Properties.Values)
                            CollectChunkLinks(p, hashes);
                        break;
                    case BinTreeContainer container:
                        foreach (BinTreeProperty p in container.Elements)
                            CollectChunkLinks(p, hashes);
                        break;
                    case BinTreeMap map:
                        foreach (var kv in map)
                        {
                            CollectChunkLinks(kv.Key, hashes);
                            CollectChunkLinks(kv.Value, hashes);
                        }
                        break;
                    case BinTreeOptional opt:
                        if (opt.Value != null)
                            CollectChunkLinks(opt.Value, hashes);
                        break;
                }
            }

            string ResolveMeshPath(BinTreeProperty property)
            {
                if (property is BinTreeString text) return text.Value;
                if (property is not BinTreeWadChunkLink link || link.Value == 0) return null;
                if (engine.Matches.TryGetValue(link.Value, out var match)) return match.Path;
                // Hashed mesh references still provide naming context when their paths are known.
                var knownPaths = HashFile.Load();
                return knownPaths.TryGetValue(link.Value, out string path) ? path : null;
            }

            var submeshesBySkin = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var attestedThemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var skinObjects = new List<(BinTreeObject Obj, string SimpleSkin, string Skeleton, string MainTexture, HashSet<ulong> Links)>();
            var materialObjects = new List<(string Champ, string Folder, string Skin, string RawMat, string MatTail, List<(ulong Hash, HashSet<string> Descriptors, HashSet<string> Stems)> Targets)>();
            int totalUnresolved = 0;

            var knownPathsLookup = HashFile.Load();
            void RecordAttestedContext(string knownPath)
            {
                if (string.IsNullOrEmpty(knownPath)) return;
                string norm = knownPath.Replace('\\', '/');
                Match tm = Regex.Match(norm, @"/themes/(?<theme>[^/]+)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (tm.Success)
                    attestedThemes.Add(tm.Groups["theme"].Value.ToLowerInvariant());
            }

            // Phase 1: Fast single-pass metadata harvest across all BIN objects
            foreach (BinTreeObject obj in tree.Objects.Values)
            {
                if (obj.ClassHash == 0x9b67e9f6 || obj.ClassHash == GearSkinUpgradeClassHash) // SkinCharacterDataProperties / GearSkinUpgrade
                {
                    var targetTexHashes = new HashSet<ulong>();
                    string simpleSkin = null;
                    string skeleton = null;
                    string mainTexture = null;

                    BinTreeProperty meshProp = null;
                    if (!obj.Properties.TryGetValue(0x45ff5904, out meshProp) &&
                        !obj.Properties.TryGetValue(0x5337242d, out meshProp) &&
                        obj.Properties.TryGetValue(GearDataHash, out BinTreeProperty gearProp) &&
                        gearProp is BinTreeStruct gearStruct)
                    {
                        gearStruct.Properties.TryGetValue(0x45ff5904, out meshProp);
                        if (meshProp == null) gearStruct.Properties.TryGetValue(SkinMeshPropertiesHash, out meshProp);
                    }

                    if (meshProp is BinTreeStruct meshStruct)
                    {
                        CollectChunkLinks(meshStruct, targetTexHashes);
                        if (meshStruct.Properties.TryGetValue(0xd6a00df6, out BinTreeProperty skinProp))
                        {
                            simpleSkin = ResolveMeshPath(skinProp);
                            RecordAttestedContext(simpleSkin);
                        }
                        if (meshStruct.Properties.TryGetValue(0xb14c976e, out BinTreeProperty skelProp))
                        {
                            skeleton = ResolveMeshPath(skelProp);
                            RecordAttestedContext(skeleton);
                        }
                        if (meshStruct.Properties.TryGetValue(DirectTextureHash, out BinTreeProperty mainTexProp))
                        {
                            mainTexture = ResolveMeshPath(mainTexProp);
                            RecordAttestedContext(mainTexture);
                        }

                        string refSkin = !string.IsNullOrEmpty(simpleSkin) ? simpleSkin : skeleton;
                        if (!string.IsNullOrEmpty(refSkin))
                        {
                            Match m = SkinPathRegex.Match(refSkin.Replace('\\', '/'));
                            if (m.Success)
                            {
                                if (obj.Properties.TryGetValue(Fnv1a.HashLower("championSkinName"), out var skinNameProperty) &&
                                    skinNameProperty is BinTreeString skinName && targetTexHashes.Any(engine.UnknownHashes.Contains))
                                {
                                    foreach (string candidate in EnumerateArenaPropLabelTextures(refSkin, skinName.Value))
                                    {
                                        cancellationToken.ThrowIfCancellationRequested();
                                        if (targetTexHashes.Contains(XxHash64Ext.Hash(candidate)))
                                            Check(engine, candidate, HashGuessStrategy.BinLengthPath, sourceWadPath, sourceChunkHash);
                                    }
                                }
                                string sKey = m.Groups["skin"].Value.ToLowerInvariant();
                                if (!submeshesBySkin.TryGetValue(sKey, out var smSet))
                                    submeshesBySkin[sKey] = smSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                                // Harvest submeshes from strings and override containers (submeshRenderOrder, materialOverride, etc.)
                                foreach (BinTreeProperty p in meshStruct.Properties.Values)
                                {
                                    if (p is BinTreeString sVal)
                                    {
                                        HarvestSubmeshTokens(sVal.Value, smSet);
                                    }
                                    else if (p is BinTreeContainer container)
                                    {
                                        foreach (BinTreeProperty elem in container.Elements)
                                        {
                                            if (elem is BinTreeStruct elemStruct)
                                            {
                                                foreach (BinTreeProperty ep in elemStruct.Properties.Values)
                                                {
                                                    if (ep is BinTreeString subStr)
                                                        HarvestSubmeshTokens(subStr.Value, smSet);
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    foreach (BinTreeProperty p in obj.Properties.Values)
                        CollectChunkLinks(p, targetTexHashes);

                    targetTexHashes.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));

                    if (targetTexHashes.Count > 0)
                    {
                        skinObjects.Add((obj, simpleSkin, skeleton, mainTexture, targetTexHashes));
                        totalUnresolved += targetTexHashes.Count;
                    }
                }
                else if (obj.ClassHash == 0xff9d3409) // StaticMaterialDef
                {
                    string materialName = obj.Properties.TryGetValue(0x8d39bde6, out BinTreeProperty pMat)
                        ? pMat switch
                        {
                            BinTreeString text => text.Value,
                            BinTreeHash64 name => _resolveBinHash64?.Invoke(name.Value),
                            _ => null
                        }
                        : null;
                    string objPathName = _resolveBinHash?.Invoke(obj.PathHash);
                    Match matMatch = MaterialPathRegex.Match(materialName?.Replace('\\', '/') ?? string.Empty);
                    // Modern material names are XXH3 links; the entry still identifies the same material.
                    if (!matMatch.Success)
                        matMatch = MaterialPathRegex.Match(objPathName?.Replace('\\', '/') ?? string.Empty);
                    Match fallbackSkinMatch = !matMatch.Success
                        ? SkinBinFileRegex.Match(NormalizePath(sourcePath))
                        : Match.Empty;
                    if (matMatch.Success || fallbackSkinMatch.Success)
                    {
                        var rawLinks = new HashSet<ulong>();
                        foreach (BinTreeProperty property in obj.Properties.Values)
                            CollectChunkLinks(property, rawLinks);
                        foreach (ulong rawLink in rawLinks)
                        {
                            if (knownPathsLookup.TryGetValue(rawLink, out string knownTex))
                                RecordAttestedContext(knownTex);
                            else if (engine.Matches.TryGetValue(rawLink, out var matchedTex))
                                RecordAttestedContext(matchedTex.Path);
                        }

                        var matLinks = rawLinks;
                        matLinks.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));

                        var descriptors = new HashSet<string>(CanonicalMaterialRoles, StringComparer.OrdinalIgnoreCase);
                        var stemsByTarget = new Dictionary<ulong, HashSet<string>>();
                        foreach (BinTreeContainer container in obj.Properties.Values.OfType<BinTreeContainer>())
                        foreach (BinTreeStruct sampler in container.Elements.OfType<BinTreeStruct>())
                        {
                            var samplerStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            foreach (BinTreeString value in sampler.Properties.Values.OfType<BinTreeString>())
                                HarvestRoleTokens(value.Value, descriptors, samplerStems);

                            if (sampler.Properties.TryGetValue(TexturePathHash, out BinTreeProperty pathProperty) &&
                                pathProperty is BinTreeWadChunkLink link && matLinks.Contains(link.Value))
                            {
                                if (!stemsByTarget.TryGetValue(link.Value, out HashSet<string> targetStems))
                                    stemsByTarget[link.Value] = targetStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                targetStems.UnionWith(samplerStems);
                            }
                        }

                        var targets = matLinks
                            .Select(hash => (hash, descriptors,
                                stemsByTarget.TryGetValue(hash, out HashSet<string> stems)
                                    ? stems
                                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
                            .ToList();

                        if (targets.Count > 0)
                        {
                            string mChamp;
                            string mFolder;
                            string mSkin;
                            string rawMat;
                            string matTail = string.Empty;
                            if (matMatch.Success)
                            {
                                mChamp = matMatch.Groups["champ"].Value.ToLowerInvariant();
                                mFolder = matMatch.Groups["folder"].Value.ToLowerInvariant();
                                mSkin = matMatch.Groups["skin"].Value.ToLowerInvariant();
                                rawMat = matMatch.Groups["mat"].Value.ToLowerInvariant();
                                if (rawMat.EndsWith("_inst", StringComparison.OrdinalIgnoreCase)) rawMat = rawMat[..^5];
                                if (rawMat.EndsWith("_mat", StringComparison.OrdinalIgnoreCase)) rawMat = rawMat[..^4];
                                matTail = rawMat;
                                if (rawMat.StartsWith(mChamp + "_" + mSkin + "_", StringComparison.OrdinalIgnoreCase))
                                    rawMat = rawMat[(mChamp.Length + mSkin.Length + 2)..];
                                else if (rawMat.StartsWith(mChamp + "_", StringComparison.OrdinalIgnoreCase))
                                    rawMat = rawMat[(mChamp.Length + 1)..];
                            }
                            else
                            {
                                mChamp = fallbackSkinMatch.Groups["champ"].Value.ToLowerInvariant();
                                mFolder = fallbackSkinMatch.Groups["folder"].Value.ToLowerInvariant();
                                mSkin = fallbackSkinMatch.Groups["skin"].Value.ToLowerInvariant();
                                rawMat = string.Empty;
                            }

                            materialObjects.Add((mChamp, mFolder, mSkin, rawMat, matTail, targets));
                            totalUnresolved += targets.Count;
                        }
                    }
                }
            }

            if (totalUnresolved == 0 || engine.RemainingUnknownCount == 0) return;

            // Phase 2: Resolve Modern Skin Materials (StaticMaterialDef)
            // Merge unnamed fallback materials per (champ, folder, skin) so skin submeshes are probed once per BIN.
            var mergedMaterials = new List<(string Champ, string Folder, string Skin, string RawMat, string MatTail, HashSet<ulong> Targets, HashSet<string> Descriptors, HashSet<string> SamplerStems)>();
            var fallbackIndexBySkin = new Dictionary<(string, string, string), int>();
            foreach (var (mChamp, mFolder, mSkin, rawMat, matTail, targets) in materialObjects)
            {
                if (string.IsNullOrEmpty(rawMat))
                {
                    var key = (mChamp, mFolder, mSkin);
                    if (!fallbackIndexBySkin.TryGetValue(key, out int idx))
                    {
                        idx = mergedMaterials.Count;
                        fallbackIndexBySkin[key] = idx;
                        mergedMaterials.Add((mChamp, mFolder, mSkin, string.Empty, string.Empty,
                            new HashSet<ulong>(),
                            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                            new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
                    }
                    var entry = mergedMaterials[idx];
                    foreach (var (targetHash, matDescriptors, samplerStems) in targets)
                    {
                        if (!engine.UnknownHashes.Contains(targetHash)) continue;
                        entry.Targets.Add(targetHash);
                        entry.Descriptors.UnionWith(matDescriptors);
                        entry.SamplerStems.UnionWith(samplerStems);
                    }
                }
                else
                {
                    var targetSet = new HashSet<ulong>();
                    var descriptorSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var samplerStemSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (targetHash, matDescriptors, samplerStems) in targets)
                    {
                        if (!engine.UnknownHashes.Contains(targetHash)) continue;
                        targetSet.Add(targetHash);
                        descriptorSet.UnionWith(matDescriptors);
                        samplerStemSet.UnionWith(samplerStems);
                    }
                    if (targetSet.Count > 0)
                        mergedMaterials.Add((mChamp, mFolder, mSkin, rawMat, matTail, targetSet, descriptorSet, samplerStemSet));
                }
            }

            bool sourceMentionsJade = sourcePath.Contains("jade", StringComparison.OrdinalIgnoreCase);
            var matchedPaths = new List<(ulong Hash, string Path)>();
            foreach (var (mChamp, mFolder, mSkin, rawMat, matTail, targetSet, matDescriptors, samplerStems) in mergedMaterials)
            {
                if (engine.RemainingUnknownCount == 0) break;
                targetSet.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                if (targetSet.Count == 0) continue;

                string baseDir = $"assets/characters/{mChamp}/{mFolder}/{mSkin}/";
                Check(engine, $"{baseDir}{mChamp}_{mSkin}_tx_cm.tex", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                Check(engine, $"{baseDir}{mChamp}_{mSkin}_mask_tx_cm.tex", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                Check(engine, $"{baseDir}{mChamp}_{mSkin}_matcap.tex", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                if (mFolder.Equals("skins", StringComparison.OrdinalIgnoreCase))
                    CheckPrefixedLegacySkinTextures(engine, mChamp, mSkin, targetSet, sourceWadPath, sourceChunkHash, cancellationToken);

                var materialPaths = new MaterialTexturePathMatcher($"{baseDir}{mChamp}_{mSkin}_", $"{baseDir}{mChamp}_", baseDir);

                if (matTail.StartsWith("mat_", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string desc in CanonicalMaterialRoles)
                        Check(engine, $"{baseDir}particles/{matTail}{desc}.tex", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                }

                if (attestedThemes.Count > 0)
                {
                    var themeStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrEmpty(rawMat))
                    {
                        themeStems.Add(rawMat);
                        foreach (string part in rawMat.Split('_', StringSplitOptions.RemoveEmptyEntries))
                            if (part.Length >= 3) themeStems.Add(part);
                    }
                    foreach (string theme in attestedThemes)
                    {
                        string themeDir = $"assets/characters/{mChamp}/themes/{theme}/";
                        var localThemeStems = new HashSet<string>(themeStems, StringComparer.OrdinalIgnoreCase);
                        if (submeshesBySkin.TryGetValue(theme, out var themeSms))
                            localThemeStems.UnionWith(themeSms);
                        foreach (string ts in localThemeStems)
                        foreach (string suffix in new[] { "_d.tex", "_m.tex", "_m2.tex", "_n1.tex", "_n2.tex", "_n3.tex", "_tx_cm.tex", "_mask_tx_cm.tex" })
                        {
                            Check(engine, $"{themeDir}{mChamp}_{theme}_{ts}{suffix}", HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                        }
                    }
                }

                targetSet.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                if (targetSet.Count == 0) continue;

                var baseStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(rawMat))
                {
                    baseStems.Add(rawMat);
                    string[] rawParts = rawMat.Split('_', StringSplitOptions.RemoveEmptyEntries);
                    if (rawParts.Length > 1)
                    {
                        foreach (string part in rawParts)
                        {
                            if (part.Length < 3 || part is "matcap" or "inst" or "mat" or "specular" or "fresnel") continue;
                            baseStems.Add(part);
                            if (part.EndsWith("ed", StringComparison.OrdinalIgnoreCase) && part.Length > 4)
                                baseStems.Add(part[..^2]);
                        }

                        string[] meaningful = rawParts
                            .Where(part => part.Length >= 3 && part is not ("matcap" or "inst" or "mat" or "specular" or "fresnel"))
                            .Select(part => part.EndsWith("ed", StringComparison.OrdinalIgnoreCase) && part.Length > 4 ? part[..^2] : part)
                            .ToArray();
                        if (meaningful.Length > 1)
                        {
                            baseStems.Add(string.Join("", meaningful));
                            baseStems.Add(string.Join('_', meaningful));
                        }
                    }

                    baseStems.UnionWith(samplerStems);
                    foreach (string samplerStem in samplerStems)
                    {
                        baseStems.Add(rawMat + samplerStem);
                        baseStems.Add(rawMat + "_" + samplerStem);
                        foreach (string part in rawParts)
                        {
                            if (part.Length < 3 || part is "matcap" or "inst" or "mat") continue;
                            baseStems.Add(part + samplerStem);
                            baseStems.Add(part + "_" + samplerStem);
                        }
                    }
                }
                else
                {
                    baseStems.Add("body");
                    baseStems.Add("weapon");
                    baseStems.UnionWith(samplerStems);
                    if (submeshesBySkin.TryGetValue(mSkin, out var skinSubmeshes))
                        baseStems.UnionWith(skinSubmeshes);
                }

                bool includeJade = sourceMentionsJade || mChamp.Contains("jade", StringComparison.OrdinalIgnoreCase);
                foreach (string baseStem in baseStems)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (targetSet.Count == 0) break;
                    string root = baseStem.EndsWith("_f1", StringComparison.OrdinalIgnoreCase) ? baseStem[..^3] : baseStem;
                    string[] stemVariants = string.IsNullOrEmpty(rawMat)
                        ? new[] { root, root + "_f1", root + "_f2", root + "_f3", root + "_f4" }
                        : new[] { root, root + "_f1", root + "_f2", root + "_f3", root + "_f4", root + "_f1_f2", root + "_f2_f3", root + "_empowered", root + "_reset", "empowered_" + root };
                    foreach (string stem in stemVariants)
                    {
                        if (targetSet.Count == 0) break;
                        matchedPaths.Clear();
                        if (materialPaths.TryMatchAny(stem, matDescriptors, targetSet, matchedPaths, includeJade))
                        {
                            foreach (var (matchedHash, candidate) in matchedPaths)
                            {
                                targetSet.Remove(matchedHash);
                                Check(engine, candidate, HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                            }
                        }
                    }
                }
            }

            // Phase 3: Resolve Skin Mesh Links (SkinCharacterDataProperties)
            foreach (var (obj, simpleSkin, skeleton, mainTexture, targetTexHashes) in skinObjects)
            {
                targetTexHashes.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                if (engine.RemainingUnknownCount == 0) break;
                if (targetTexHashes.Count == 0) continue;

                string refPath = !string.IsNullOrEmpty(simpleSkin) ? simpleSkin : (!string.IsNullOrEmpty(skeleton) ? skeleton : mainTexture);
                if (string.IsNullOrEmpty(refPath)) continue;

                refPath = refPath.Replace('\\', '/').ToLowerInvariant();
                int lastSlash = refPath.LastIndexOf('/');
                string dir = lastSlash >= 0 ? refPath[..(lastSlash + 1)] : "";
                if (dir.EndsWith("/rig/", StringComparison.OrdinalIgnoreCase)) dir = dir[..^4];

                string fileStem = lastSlash >= 0 ? refPath[(lastSlash + 1)..] : refPath;
                int dot = fileStem.IndexOf('.');
                if (dot >= 0) fileStem = fileStem[..dot];

                Match champMatch = SkinPathRegex.Match(dir);
                string champ = champMatch.Success ? champMatch.Groups["champ"].Value.ToLowerInvariant() : "";
                string cleanChamp = champ.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) ? champ[5..] : champ;

                var candidateDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { dir };
                if (dir.Contains("/jade_", StringComparison.OrdinalIgnoreCase))
                    candidateDirs.Add(dir.Replace("/jade_", "/", StringComparison.OrdinalIgnoreCase));
                if (dir.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                    candidateDirs.Add("data/" + dir[7..]);
                else if (dir.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                    candidateDirs.Add("assets/" + dir[5..]);
                else
                {
                    candidateDirs.Add("assets/" + dir);
                    candidateDirs.Add("data/" + dir);
                }

                // Companion models can live in TierN while their textures belong to the theme root.
                bool isThemeMesh = dir.Contains("/themes/", StringComparison.Ordinal);
                if (isThemeMesh)
                    foreach (string candidateDir in candidateDirs.ToArray())
                    {
                        Match themeDirectory = Regex.Match(candidateDir, @"/themes/[^/]+/", RegexOptions.CultureInvariant);
                        if (themeDirectory.Success) candidateDirs.Add(candidateDir[..(themeDirectory.Index + themeDirectory.Length)]);
                    }

                Match skinFolderMatch = Regex.Match(dir, @"/skins/skin0*(?<num>\d+)/", RegexOptions.IgnoreCase);
                if (skinFolderMatch.Success)
                {
                    string num = skinFolderMatch.Groups["num"].Value;
                    string skinPad = num.Length == 1 ? $"skin0{num}" : $"skin{num}";
                    string skinRaw = $"skin{num}";
                    var baseDirs = candidateDirs.ToList();
                    foreach (string bd in baseDirs)
                    {
                        candidateDirs.Add(Regex.Replace(bd, @"/skins/skin0*\d+/", $"/skins/{skinPad}/", RegexOptions.IgnoreCase));
                        candidateDirs.Add(Regex.Replace(bd, @"/skins/skin0*\d+/", $"/skins/{skinRaw}/", RegexOptions.IgnoreCase));
                    }
                }

                var candidateStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fileStem };
                var themeTextureStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (isThemeMesh)
                {
                    string stem = Regex.Replace(fileStem, @"_tier[0-9]+$", "", RegexOptions.CultureInvariant);
                    candidateStems.Add(stem);
                    themeTextureStems.Add(stem);
                }
                if (fileStem.StartsWith("jade_", StringComparison.OrdinalIgnoreCase))
                    candidateStems.Add(fileStem[5..]);
                else
                    candidateStems.Add("jade_" + fileStem);

                if (!string.IsNullOrEmpty(mainTexture))
                {
                    string normTex = mainTexture.Replace('\\', '/').ToLowerInvariant();
                    int texSlash = normTex.LastIndexOf('/');
                    if (texSlash >= 0)
                        candidateDirs.Add(normTex[..(texSlash + 1)]);
                    string texFile = texSlash >= 0 ? normTex[(texSlash + 1)..] : normTex;
                    int texDot = texFile.IndexOf('.');
                    if (texDot > 0) texFile = texFile[..texDot];
                    if (texFile.EndsWith("_tx_cm", StringComparison.Ordinal)) texFile = texFile[..^6];
                    else if (texFile.EndsWith("_tx", StringComparison.Ordinal)) texFile = texFile[..^3];
                    if (texFile.Length > 0)
                    {
                        candidateStems.Add(texFile);
                        themeTextureStems.Add(texFile);
                        int lastUnderscore = texFile.LastIndexOf('_');
                        if (lastUnderscore > 0)
                        {
                            string parentStem = texFile[..lastUnderscore];
                            candidateStems.Add(parentStem);
                            themeTextureStems.Add(parentStem);
                            int prevUnderscore = parentStem.LastIndexOf('_');
                            if (prevUnderscore > 0)
                            {
                                candidateStems.Add(parentStem[..prevUnderscore]);
                                themeTextureStems.Add(parentStem[..prevUnderscore]);
                            }
                        }
                    }
                }

                Match sourceSkinMatch = SkinBinFileRegex.Match(PathUtils.NormalizePath(sourcePath));
                if (sourceSkinMatch.Success)
                {
                    string binChamp = sourceSkinMatch.Groups["champ"].Value.ToLowerInvariant();
                    string binSkin = sourceSkinMatch.Groups["skin"].Value.ToLowerInvariant();
                    candidateDirs.Add($"assets/characters/{binChamp}/skins/{binSkin}/");
                    candidateDirs.Add($"data/characters/{binChamp}/skins/{binSkin}/");
                    candidateDirs.Add($"assets/characters/{binChamp}/skins/base/");
                    candidateDirs.Add($"data/characters/{binChamp}/skins/base/");

                    candidateStems.Add($"{binChamp}_{binSkin}");
                    candidateStems.Add($"{binChamp}_{binSkin}_body");
                    if (!string.IsNullOrEmpty(fileStem) &&
                        !fileStem.StartsWith($"{binChamp}_{binSkin}_", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add($"{binChamp}_{binSkin}_{fileStem}");
                    }
                    if (binSkin.Equals("skin0", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add($"{binChamp}_base");
                        candidateStems.Add($"{binChamp}_base_body");
                    }

                    if (binChamp.StartsWith("jade_", StringComparison.OrdinalIgnoreCase))
                    {
                        string unjaded = binChamp[5..];
                        candidateDirs.Add($"assets/characters/{unjaded}/skins/{binSkin}/");
                        candidateDirs.Add($"data/characters/{unjaded}/skins/{binSkin}/");
                        candidateDirs.Add($"assets/characters/{unjaded}/skins/base/");
                        candidateDirs.Add($"data/characters/{unjaded}/skins/base/");
                        candidateStems.Add($"{unjaded}_{binSkin}");
                        candidateStems.Add($"{unjaded}_{binSkin}_body");
                        if (binSkin.Equals("skin0", StringComparison.OrdinalIgnoreCase))
                        {
                            candidateStems.Add($"{unjaded}_base");
                            candidateStems.Add($"{unjaded}_base_body");
                        }
                    }

                    if (binChamp.EndsWith("shark", StringComparison.OrdinalIgnoreCase))
                    {
                        string sharkSeparated = binChamp.Replace("shark", "_shark");
                        candidateStems.Add($"{sharkSeparated}_{binSkin}");
                        candidateStems.Add($"{sharkSeparated}_{binSkin}_body");
                        if (binSkin.Equals("skin0", StringComparison.OrdinalIgnoreCase))
                        {
                            candidateStems.Add($"{sharkSeparated}_base");
                            candidateStems.Add($"{sharkSeparated}_base_body");
                        }
                        if (sharkSeparated.StartsWith("jade_", StringComparison.OrdinalIgnoreCase))
                        {
                            string unjadedShark = sharkSeparated[5..];
                            candidateStems.Add($"{unjadedShark}_{binSkin}");
                            candidateStems.Add($"{unjadedShark}_{binSkin}_body");
                            if (binSkin.Equals("skin0", StringComparison.OrdinalIgnoreCase))
                            {
                                candidateStems.Add($"{unjadedShark}_base");
                                candidateStems.Add($"{unjadedShark}_base_body");
                            }
                        }
                    }

                    if (submeshesBySkin.TryGetValue(binSkin, out var binSmList))
                    {
                        foreach (string sm in binSmList)
                        {
                            candidateStems.Add($"{binChamp}_{binSkin}_{sm}");
                            candidateStems.Add($"{binChamp}_{sm}");
                        }
                    }

                    CheckPrefixedLegacySkinTextures(engine, binChamp, binSkin, targetTexHashes, sourceWadPath, sourceChunkHash, cancellationToken);
                }

                var champAliases = new List<string>();
                if (!string.IsNullOrEmpty(cleanChamp))
                {
                    champAliases.Add(cleanChamp);
                    if (cleanChamp.EndsWith("shark", StringComparison.OrdinalIgnoreCase))
                        champAliases.Add(cleanChamp.Replace("shark", "_shark"));
                    if (cleanChamp == "xinzhao")
                    {
                        champAliases.Add("xenzhao");
                        champAliases.Add("xinzhaorework");
                    }
                    else if (cleanChamp == "orianna")
                    {
                        champAliases.Add("oriana");
                    }

                    foreach (string ca in champAliases)
                    {
                        candidateStems.Add(ca);
                        candidateStems.Add($"{ca}_tx");
                    }
                }

                string skinName = null;
                if (obj.Properties.TryGetValue(0x2d78c328, out BinTreeProperty nameProp) &&
                    nameProp is BinTreeString nameStr)
                {
                    skinName = nameStr.Value;
                }

                string droppedSkinPrefix = null;
                if (!string.IsNullOrEmpty(skinName))
                {
                    string cleanName = skinName.ToLowerInvariant();
                    candidateStems.Add(cleanName);
                    if (!string.IsNullOrEmpty(champ))
                    {
                        foreach (string lsStem in cleanName.StartsWith("pet", StringComparison.Ordinal)
                                     ? new[] { cleanName, cleanName[3..] }
                                     : new[] { cleanName })
                        {
                            string lsPath = $"assets/characters/{champ}/hud/loadscreen_{lsStem}.tex";
                            ulong lsHash = XxHash64Ext.Hash(lsPath);
                            if (targetTexHashes.Remove(lsHash) && engine.UnknownHashes.Contains(lsHash))
                                Check(engine, lsPath, HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                        }
                    }
                    if (isThemeMesh)
                    {
                        string stem = Regex.Replace(cleanName, @"_tier[0-9]+$", "", RegexOptions.CultureInvariant);
                        candidateStems.Add(stem);
                        themeTextureStems.Add(stem);
                    }
                    candidateStems.Add(cleanName.Replace(' ', '_'));
                    candidateStems.Add(cleanName.Replace(" ", ""));
                    string[] parts = cleanName.Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
                    var meaningfulTokens = parts.Where(p => p != "jade" && p != "classic" && p.Length >= 3).ToList();
                    foreach (string t in meaningfulTokens)
                    {
                        candidateStems.Add(t);
                        foreach (string ca in champAliases)
                        {
                            candidateStems.Add($"{ca}_{t}");
                            candidateStems.Add($"jade_{ca}_{t}");
                            candidateStems.Add($"{t}_{ca}");
                            candidateStems.Add($"{t}_jade_{ca}");
                        }
                    }
                    if (parts.Length >= 2)
                    {
                        candidateStems.Add($"{parts[0]}_{parts[^1]}");
                        candidateStems.Add($"{parts[^1]}_{parts[0]}");
                        droppedSkinPrefix = string.Join('_', parts[..^1]);
                        candidateStems.Add(droppedSkinPrefix);
                    }

                    foreach (BinTreeProperty pEffect in obj.Properties.Values.SelectMany(EnumerateAllProperties))
                    {
                        if (pEffect is BinTreeHash effectHash && pEffect.NameHash == EffectKeyHash)
                        {
                            string resolvedEffect = _resolveBinHash?.Invoke(effectHash.Value);
                            if (!string.IsNullOrWhiteSpace(resolvedEffect))
                            {
                                string cleanedEffect = Regex.Replace(resolvedEffect.Trim().ToLowerInvariant(), @"_[a-z]+$", "", RegexOptions.CultureInvariant);
                                cleanedEffect = Regex.Replace(cleanedEffect, @"\d+$", "", RegexOptions.CultureInvariant);
                                if (!string.IsNullOrWhiteSpace(cleanedEffect))
                                {
                                    candidateStems.Add(cleanedEffect);
                                    if (parts.Length > 0)
                                        candidateStems.Add($"{cleanedEffect}_{parts[^1]}");
                                }
                            }
                        }
                    }
                }

                string[] stemParts = fileStem.Split('_', StringSplitOptions.RemoveEmptyEntries);
                var stemTokens = stemParts.Where(p => p != "jade" && p != "classic" && p != "rg" && p != cleanChamp && p.Length >= 3).ToList();
                foreach (string st in stemTokens)
                {
                    candidateStems.Add(st);
                    foreach (string ca in champAliases)
                    {
                        candidateStems.Add($"{ca}_{st}");
                        candidateStems.Add($"jade_{ca}_{st}");
                        candidateStems.Add($"{st}_{ca}");
                        candidateStems.Add($"{st}_jade_{ca}");
                    }
                }

                string sKey = champMatch.Success ? champMatch.Groups["skin"].Value.ToLowerInvariant() : "";
                if (!string.IsNullOrEmpty(sKey) && submeshesBySkin.TryGetValue(sKey, out var smList))
                {
                    string unjadedFileStem = fileStem.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) && fileStem.Length > 5
                        ? fileStem[5..]
                        : null;
                    foreach (string sm in smList)
                    {
                        string trimmedSm = sm.StartsWith("mat_", StringComparison.OrdinalIgnoreCase) && sm.Length > 4
                            ? sm[4..]
                            : null;
                        foreach (string smVariant in trimmedSm != null ? new[] { sm, trimmedSm } : new[] { sm })
                        {
                            candidateStems.Add(smVariant);
                            candidateStems.Add($"{fileStem}_{smVariant}");
                            if (!string.IsNullOrEmpty(unjadedFileStem))
                                candidateStems.Add($"{unjadedFileStem}_{smVariant}");
                            if (!string.IsNullOrEmpty(droppedSkinPrefix))
                                candidateStems.Add($"{droppedSkinPrefix}_{smVariant}");
                            foreach (string stem in themeTextureStems) candidateStems.Add($"{stem}_{smVariant}");
                            if (!string.IsNullOrEmpty(cleanChamp))
                                candidateStems.Add($"{cleanChamp}_{smVariant}");
                        }
                    }
                }

                var allStems = candidateStems.ToList();
                foreach (string s in allStems)
                {
                    candidateStems.Add(s + "_base");
                    candidateStems.Add(s + "_tx");
                    candidateStems.Add(s + "_base_tx");
                    candidateStems.Add("2x_" + s);
                    candidateStems.Add("4x_" + s);
                    if (s.Contains("royalguard", StringComparison.OrdinalIgnoreCase) || s.Contains("royal_guard", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add("fiora_musketeer");
                        candidateStems.Add("fiora_musketeer_tx");
                    }
                    if (s.Contains("nightraven", StringComparison.OrdinalIgnoreCase) || s.Contains("night_raven", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add("fiora_zorro");
                        candidateStems.Add("fiora_zorro_tx");
                    }
                    if (s.Contains("hextech", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add("galio_hextech");
                        candidateStems.Add("galio_hextech_tx");
                    }
                    if (s.Contains("lumberjack", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateStems.Add("sion_lumberjack");
                        candidateStems.Add("sion_lumberjack_tx");
                    }
                }

                bool includeJade = sourceMentionsJade || dir.Contains("jade", StringComparison.OrdinalIgnoreCase);
                var skinMatcher = new MaterialTexturePathMatcher(candidateDirs.ToArray());
                foreach (string cStem in candidateStems)
                {
                    if (targetTexHashes.Count == 0 || engine.RemainingUnknownCount == 0) break;
                    matchedPaths.Clear();
                    if (skinMatcher.TryMatchDirect(cStem, targetTexHashes, matchedPaths, includeJade))
                    {
                        foreach (var (matchedHash, candidatePath) in matchedPaths)
                        {
                            if (targetTexHashes.Remove(matchedHash) && engine.UnknownHashes.Contains(matchedHash))
                                Check(engine, candidatePath, HashGuessStrategy.BinEntry, sourceWadPath, sourceChunkHash);
                        }
                    }
                }
            }
        }

        private static readonly Regex SkinBinFileRegex = new(
            @"^(?:assets|data)/characters/(?<champ>[^/]+)/(?<folder>skins|themes)/(?<skin>(?:skin|theme)\d+|base)\.bin$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly uint SkinMeshClassHash = Fnv1a.HashLower("SkinMeshDataProperties");
        private static readonly uint GearSkinUpgradeClassHash = Fnv1a.HashLower("GearSkinUpgrade");
        private static readonly uint GearDataHash = Fnv1a.HashLower("mGearData");
        private static readonly uint EffectKeyHash = Fnv1a.HashLower("effectKey");
        private static readonly uint StaticMaterialClassHash = Fnv1a.HashLower("StaticMaterialDef");
        private static readonly uint SkinMeshPropertiesHash = Fnv1a.HashLower("skinMeshProperties");
        private static readonly uint MaterialOverrideHash = Fnv1a.HashLower("materialOverride");
        private static readonly uint DirectTextureHash = Fnv1a.HashLower("texture");
        private static readonly uint SubmeshNameHash = Fnv1a.HashLower("submesh");
        private static readonly uint SamplerValuesHash = Fnv1a.HashLower("samplerValues");
        private static readonly uint TexturePathHash = Fnv1a.HashLower("texturePath");

        // One material owns this matcher; only the fixed suffix vocabulary is shared globally.
        private sealed class MaterialTexturePathMatcher
        {
            private static readonly byte[][] StandardSuffixes = TextureMapSuffixes.Select(Encoding.UTF8.GetBytes).ToArray();
            private static readonly byte[][] JadeSuffixes = JadeTextureMapSuffixes.Select(Encoding.UTF8.GetBytes).ToArray();
            private readonly byte[][] _prefixes;
            private readonly Dictionary<string, byte[]> _descriptors = new(StringComparer.Ordinal);

            internal MaterialTexturePathMatcher(params string[] prefixes) =>
                _prefixes = prefixes.Select(Encoding.UTF8.GetBytes).ToArray();

            internal bool TryMatchAny(string stem, IEnumerable<string> descriptors, HashSet<ulong> targets,
                List<(ulong Hash, string Path)> matches, bool includeJade = false)
            {
                if (targets.Count == 0) return false;
                byte[][] suffixes = includeJade ? JadeSuffixes : StandardSuffixes;
                int length = Encoding.UTF8.GetByteCount(stem);
                byte[] rented = null;
                Span<byte> encodedStem = length <= 512 ? stackalloc byte[length]
                    : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
                try
                {
                    Encoding.UTF8.GetBytes(stem, encodedStem);
                    int initialCount = matches.Count;
                    foreach (string descriptor in descriptors)
                    {
                        if (!_descriptors.TryGetValue(descriptor, out byte[] encodedDescriptor))
                            _descriptors[descriptor] = encodedDescriptor = Encoding.UTF8.GetBytes(descriptor);
                        foreach (byte[] suffix in suffixes)
                        foreach (byte[] prefix in _prefixes)
                        {
                            if (TryMatchEncoded(prefix, encodedStem, encodedDescriptor, suffix, targets, out ulong matchedHash, out string match))
                            {
                                matches.Add((matchedHash, match));
                                if (matches.Count - initialCount >= targets.Count) return true;
                            }
                        }
                    }
                    return matches.Count > initialCount;
                }
                finally { if (rented != null) ArrayPool<byte>.Shared.Return(rented); }
            }

            internal bool TryMatchDirect(string stem, HashSet<ulong> targets, List<(ulong Hash, string Path)> matches, bool includeJade = false)
            {
                if (targets.Count == 0) return false;
                byte[][] suffixes = includeJade ? JadeSuffixes : StandardSuffixes;
                int length = Encoding.UTF8.GetByteCount(stem);
                byte[] rented = null;
                Span<byte> encodedStem = length <= 512 ? stackalloc byte[length]
                    : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
                try
                {
                    Encoding.UTF8.GetBytes(stem, encodedStem);
                    int initialCount = matches.Count;
                    foreach (byte[] suffix in suffixes)
                    foreach (byte[] prefix in _prefixes)
                    {
                        if (TryMatchEncoded(prefix, encodedStem, ReadOnlySpan<byte>.Empty, suffix, targets, out ulong matchedHash, out string match))
                        {
                            matches.Add((matchedHash, match));
                            if (matches.Count - initialCount >= targets.Count) return true;
                        }
                    }
                    return matches.Count > initialCount;
                }
                finally { if (rented != null) ArrayPool<byte>.Shared.Return(rented); }
            }

            internal static bool TryHashAndMatch(string path, HashSet<ulong> targets, out ulong matchedHash)
            {
                int length = Encoding.UTF8.GetByteCount(path);
                byte[] rented = null;
                Span<byte> buffer = length <= 1024 ? stackalloc byte[length]
                    : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
                try
                {
                    Encoding.UTF8.GetBytes(path, buffer);
                    ulong hash = XxHash64.HashToUInt64(buffer);
                    if (targets.Contains(hash))
                    {
                        matchedHash = hash;
                        return true;
                    }
                    matchedHash = 0;
                    return false;
                }
                finally { if (rented != null) ArrayPool<byte>.Shared.Return(rented); }
            }

            internal static bool TryMatchParts(ReadOnlySpan<byte> p1, ReadOnlySpan<byte> p2, ReadOnlySpan<byte> p3,
                ReadOnlySpan<byte> p4, HashSet<ulong> targets, out ulong matchedHash, out string match) =>
                TryMatchEncoded(p1, p2, p3, p4, targets, out matchedHash, out match);

            private static bool TryMatchEncoded(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> stem,
                ReadOnlySpan<byte> descriptor, ReadOnlySpan<byte> suffix, HashSet<ulong> targets, out ulong matchedHash, out string match)
            {
                int length = prefix.Length + stem.Length + descriptor.Length + suffix.Length;
                byte[] rented = null;
                Span<byte> candidate = length <= 1024 ? stackalloc byte[length]
                    : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
                try
                {
                    prefix.CopyTo(candidate);
                    stem.CopyTo(candidate[prefix.Length..]);
                    descriptor.CopyTo(candidate[(prefix.Length + stem.Length)..]);
                    suffix.CopyTo(candidate[(prefix.Length + stem.Length + descriptor.Length)..]);
                    ulong hash = XxHash64.HashToUInt64(candidate);
                    if (targets.Contains(hash))
                    {
                        matchedHash = hash;
                        match = Encoding.UTF8.GetString(candidate);
                        return true;
                    }
                    matchedHash = 0;
                    match = null;
                    return false;
                }
                finally { if (rented != null) ArrayPool<byte>.Shared.Return(rented); }
            }
        }

        /// <summary>
        /// Resolves skin textures from their material context. When a skin BIN links a
        /// material sampler at an unknown hash, the owning submesh names the texture
        /// role, so stem + submesh + _tx_cm candidates are checked. Only fires on skin
        /// BINs with unknown sampler targets, keeping the cost to a few candidates each.
        /// </summary>
        internal void GuessSkinRoleTextures(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken,
            Func<BinTree> binTreeFactory = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Array is null || data.Count == 0 || engine.RemainingUnknownCount == 0) return;
            Match skin = SkinBinFileRegex.Match(NormalizePath(sourcePath));
            if (!skin.Success) return;

            string champ = skin.Groups["champ"].Value.ToLowerInvariant();
            string folder = skin.Groups["folder"].Value.ToLowerInvariant();
            string skinFile = skin.Groups["skin"].Value.ToLowerInvariant();
            string assetFolder = $"assets/characters/{champ}/{folder}/{skinFile}";

            BinTree tree;
            try
            {
                tree = binTreeFactory != null
                    ? binTreeFactory()
                    : new BinTree(new MemoryStream(data.Array, data.Offset, data.Count, writable: false));
                if (tree == null) return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logService?.LogDebug($"GAME skin role scan skipped '{sourcePath}': {exception.Message}");
                return;
            }

            var materialTargets = new Dictionary<uint, List<ulong>>();
            var samplerRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var samplerDescriptors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BinTreeObject material in tree.Objects.Values)
            {
                if (material.ClassHash != StaticMaterialClassHash ||
                    !material.Properties.TryGetValue(SamplerValuesHash, out BinTreeProperty samplersProperty) ||
                    samplersProperty is not BinTreeContainer samplers)
                    continue;

                foreach (BinTreeStruct sampler in samplers.Elements.OfType<BinTreeStruct>())
                {
                    if (sampler.Properties.TryGetValue(TexturePathHash, out BinTreeProperty pathProperty) &&
                        pathProperty is BinTreeWadChunkLink link &&
                        link.Value != 0 && engine.UnknownHashes.Contains(link.Value))
                    {
                        if (!materialTargets.TryGetValue(material.PathHash, out List<ulong> targets))
                            materialTargets[material.PathHash] = targets = new List<ulong>();
                        targets.Add(link.Value);
                        foreach (BinTreeString samplerText in sampler.Properties.Values.OfType<BinTreeString>())
                            HarvestRoleTokens(samplerText.Value, samplerDescriptors, samplerRoles);
                    }
                }
            }

            var directTargets = new HashSet<ulong>();
            var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rawSubmeshes = new HashSet<string>(StringComparer.Ordinal);
            var parentSkinRefs = new HashSet<(string Folder, string Skin)>();

            var meshRoots = tree.Objects.Values.SelectMany(obj => obj.Properties.Values)
                .Concat(tree.DataOverrides.Select(overrideData => overrideData.Property));
            foreach (BinTreeStruct mesh in meshRoots.SelectMany(root => FindProperties(root, SkinMeshPropertiesHash))
                         .OfType<BinTreeStruct>().Where(mesh => mesh.ClassHash == SkinMeshClassHash))
            {
                if (mesh.Properties.TryGetValue(DirectTextureHash, out BinTreeProperty meshTextureProp) &&
                    meshTextureProp is BinTreeWadChunkLink meshDirectLink &&
                    meshDirectLink.Value != 0 && engine.UnknownHashes.Contains(meshDirectLink.Value))
                {
                    directTargets.Add(meshDirectLink.Value);
                }

                foreach (BinTreeString hideProp in mesh.Properties.Values.OfType<BinTreeString>())
                {
                    if (hideProp.NameHash == 0 || string.IsNullOrWhiteSpace(hideProp.Value))
                        continue;
                    if (hideProp.Value.Contains('/') || hideProp.Value.Contains('\\'))
                    {
                        string normRef = NormalizePath(hideProp.Value);
                        Match parentMatch = SkinPathRegex.Match(normRef);
                        if (parentMatch.Success)
                        {
                            string pChamp = parentMatch.Groups["champ"].Value.ToLowerInvariant();
                            string pSkin = parentMatch.Groups["skin"].Value.ToLowerInvariant();
                            if (!pSkin.Equals(skinFile, StringComparison.OrdinalIgnoreCase))
                                parentSkinRefs.Add(($"assets/characters/{pChamp}/skins/{pSkin}", pSkin));
                        }
                        continue;
                    }
                    foreach (string subToken in hideProp.Value.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (subToken.StartsWith("Genre", StringComparison.OrdinalIgnoreCase))
                            HarvestSubmeshRoleTokens(subToken, roles);
                    }
                }

                if (!mesh.Properties.TryGetValue(MaterialOverrideHash, out BinTreeProperty overrideProperty) ||
                    overrideProperty is not BinTreeContainer overrides)
                    continue;

                foreach (BinTreeStruct entry in overrides.Elements.OfType<BinTreeStruct>())
                {
                    if (!entry.Properties.TryGetValue(SubmeshNameHash, out BinTreeProperty submeshProperty) ||
                        submeshProperty is not BinTreeString submesh ||
                        string.IsNullOrWhiteSpace(submesh.Value))
                        continue;

                    if (entry.Properties.TryGetValue(DirectTextureHash, out BinTreeProperty textureProperty) &&
                        textureProperty is BinTreeWadChunkLink directLink &&
                        directLink.Value != 0 && engine.UnknownHashes.Contains(directLink.Value))
                    {
                        directTargets.Add(directLink.Value);
                    }

                    rawSubmeshes.Add(submesh.Value);
                    HarvestSubmeshRoleTokens(submesh.Value, roles);
                }
            }

            if (materialTargets.Count == 0 && directTargets.Count == 0) return;

            var targetHashes = new HashSet<ulong>(directTargets);
            foreach (List<ulong> list in materialTargets.Values)
                targetHashes.UnionWith(list);
            targetHashes.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
            if (targetHashes.Count == 0) return;

            var combinedRoles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase);
            combinedRoles.UnionWith(samplerRoles);
            if (samplerRoles.Count > 0)
            {
                var partAnchors = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase) { "body", "weapon" };
                foreach (string anchor in partAnchors)
                foreach (string samplerRole in samplerRoles)
                {
                    combinedRoles.Add($"{anchor}{samplerRole}");
                    combinedRoles.Add($"{samplerRole}{anchor}");
                    combinedRoles.Add($"{anchor}_{samplerRole}");
                }
            }

            combinedRoles.RemoveWhere(string.IsNullOrWhiteSpace);
            if (combinedRoles.Count == 0 && directTargets.Count == 0) return;

            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { $"{champ}_{skinFile}" };
            string wadOwner = string.IsNullOrEmpty(sourceWadPath)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(sourceWadPath)).ToLowerInvariant();
            if (!string.IsNullOrEmpty(wadOwner) &&
                !wadOwner.Equals(champ, StringComparison.OrdinalIgnoreCase) &&
                champ.StartsWith(wadOwner, StringComparison.OrdinalIgnoreCase))
            {
                stems.Add($"{wadOwner}_{skinFile}");
            }
            if (SkinFolderStems.TryGetValue(assetFolder, out HashSet<string> folderStems))
                stems.UnionWith(folderStems);
            foreach (var (parentFolder, parentSkin) in parentSkinRefs)
            {
                if (!SkinFolderStems.TryGetValue(parentFolder, out HashSet<string> parentStems)) continue;
                foreach (string parentStem in parentStems)
                {
                    if (parentStem.Contains(parentSkin, StringComparison.OrdinalIgnoreCase))
                        stems.Add(parentStem.Replace(parentSkin, skinFile, StringComparison.OrdinalIgnoreCase));
                }
            }

            string patchDecoration = skinFile.StartsWith("skin", StringComparison.OrdinalIgnoreCase)
                ? $".skins_{champ}_{skinFile}"
                : null;
            bool includeDistortion = samplerRoles.Contains("distortion") || samplerRoles.Contains("distort");
            bool includeBloom = samplerRoles.Contains("bloom") || samplerRoles.Contains("bloom_mask") || samplerRoles.Contains("bloommask");
            bool includeIridescent = samplerRoles.Contains("iridescent") || samplerRoles.Contains("iridescenttex");
            bool includePattern = samplerRoles.Contains("pattern") || samplerRoles.Contains("pattern_01") || samplerRoles.Contains("pattern01");
            bool trimHeavyVariants = combinedRoles.Count > 300;

            var baseSuffixList = new List<byte[]>
            {
                Encoding.UTF8.GetBytes("_tx_cm.tex"),
                Encoding.UTF8.GetBytes("_tx_gm.tex"),
                Encoding.UTF8.GetBytes("_tx.tex"),
                Encoding.UTF8.GetBytes(".tex"),
                Encoding.UTF8.GetBytes("_mask.tex"),
                Encoding.UTF8.GetBytes("_mask_tx_cm.tex")
            };
            if (includeDistortion) baseSuffixList.Add(Encoding.UTF8.GetBytes("_distortion.tex"));
            if (includeBloom)
            {
                baseSuffixList.Add(Encoding.UTF8.GetBytes("_bloom_mask.tex"));
                baseSuffixList.Add(Encoding.UTF8.GetBytes("_bloom_mask2.tex"));
            }
            if (includeIridescent)
            {
                baseSuffixList.Add(Encoding.UTF8.GetBytes("_corruptgradient.tex"));
                baseSuffixList.Add(Encoding.UTF8.GetBytes("_corruptgradient2.tex"));
                baseSuffixList.Add(Encoding.UTF8.GetBytes("_corruptgradient3.tex"));
            }
            if (includePattern) baseSuffixList.Add(Encoding.UTF8.GetBytes("_pattern_tx_cm.tex"));
            byte[][] baseSuffixes = baseSuffixList.ToArray();

            var directSuffixList = new List<byte[]>
            {
                Encoding.UTF8.GetBytes("_tx_cm.dds"),
                Encoding.UTF8.GetBytes(".dds"),
                Encoding.UTF8.GetBytes("_vfx_tx_cm.tex"),
                Encoding.UTF8.GetBytes("_goldfresnelmasks.tex")
            };
            if (patchDecoration != null)
                directSuffixList.Add(Encoding.UTF8.GetBytes($"_tx_cm{patchDecoration}.tex"));
            byte[][] directSuffixes = directSuffixList.ToArray();

            byte[] txCmTex = Encoding.UTF8.GetBytes("_tx_cm.tex");
            byte[] txCmPrefix = Encoding.UTF8.GetBytes("_tx_cm_");
            byte[] txGmPrefix = Encoding.UTF8.GetBytes("_tx_gm_");
            byte[] texExt = Encoding.UTF8.GetBytes(".tex");
            byte[] twoXFolder = Encoding.UTF8.GetBytes($"{assetFolder}/2x_");
            byte[] fourXFolder = Encoding.UTF8.GetBytes($"{assetFolder}/4x_");

            void Probe(ReadOnlySpan<byte> p1, ReadOnlySpan<byte> p2, ReadOnlySpan<byte> p3, ReadOnlySpan<byte> p4)
            {
                if (targetHashes.Count > 0 &&
                    MaterialTexturePathMatcher.TryMatchParts(p1, p2, p3, p4, targetHashes, out ulong hitHash, out string hitPath))
                {
                    targetHashes.Remove(hitHash);
                    Check(engine, hitPath, HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                }
            }

            Span<byte> roleStack = stackalloc byte[256];
            Span<byte> tailStack = stackalloc byte[256];

            // Probe directly against targetHashes on the stack so non-matching candidates allocate nothing.
            foreach (string stem in stems)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (targetHashes.Count == 0 || engine.RemainingUnknownCount == 0) break;

                string lowStem = stem.ToLowerInvariant();
                byte[] stemPrefix = Encoding.UTF8.GetBytes($"{assetFolder}/{lowStem}");
                Probe(stemPrefix, "_tx_cm.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                Probe(stemPrefix, "_tx_gm.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                Probe(stemPrefix, "_mask_tx_cm.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                if (includeBloom)
                {
                    Probe(stemPrefix, "_bloom_mask.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                    Probe(stemPrefix, "_bloom_mask2.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                }
                if (includeIridescent)
                {
                    Probe(stemPrefix, "_corruptgradient.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                    Probe(stemPrefix, "_corruptgradient2.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                    Probe(stemPrefix, "_corruptgradient3.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                    if (!string.IsNullOrEmpty(wadOwner) &&
                        !wadOwner.Equals(champ, StringComparison.OrdinalIgnoreCase) &&
                        champ.StartsWith(wadOwner, StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] ownerFolderStem = Encoding.UTF8.GetBytes($"assets/characters/{wadOwner}/skins/{skinFile}/{lowStem}");
                        Probe(ownerFolderStem, "_corruptgradient.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                        Probe(ownerFolderStem, "_corruptgradient2.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                        Probe(ownerFolderStem, "_corruptgradient3.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
                    }
                }
                Probe(stemPrefix, "_goldfresnelmasks.tex"u8, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);

                byte[] stemWithUnderscore = Encoding.UTF8.GetBytes($"{assetFolder}/{lowStem}_");
                byte[] stemUnderscoreBytes = Encoding.UTF8.GetBytes($"{lowStem}_");

                foreach (string role in combinedRoles)
                {
                    if (targetHashes.Count == 0) break;
                    bool isDirectRole = !trimHeavyVariants || roles.Contains(role) || samplerRoles.Contains(role);
                    string lowRole = role.ToLowerInvariant();
                    int roleLen = Encoding.UTF8.GetByteCount(lowRole);
                    byte[] rentedRole = null;
                    Span<byte> roleBytes = roleLen <= roleStack.Length ? roleStack[..roleLen]
                        : (rentedRole = ArrayPool<byte>.Shared.Rent(roleLen)).AsSpan(0, roleLen);
                    try
                    {
                        Encoding.UTF8.GetBytes(lowRole, roleBytes);
                        foreach (byte[] suffix in baseSuffixes)
                            Probe(stemWithUnderscore, roleBytes, suffix, ReadOnlySpan<byte>.Empty);

                        if (isDirectRole && targetHashes.Count > 0)
                        {
                            foreach (byte[] suffix in directSuffixes)
                                Probe(stemWithUnderscore, roleBytes, suffix, ReadOnlySpan<byte>.Empty);
                            Probe(twoXFolder, stemUnderscoreBytes, roleBytes, txCmTex);
                            Probe(fourXFolder, stemUnderscoreBytes, roleBytes, txCmTex);
                        }

                        int lastSep = lowRole.LastIndexOf('_');
                        if (lastSep > 0 && lastSep + 1 < lowRole.Length && targetHashes.Count > 0)
                        {
                            ReadOnlySpan<byte> rolePrefixBytes = roleBytes[..lastSep];
                            ReadOnlySpan<byte> roleSuffixBytes = roleBytes[(lastSep + 1)..];
                            // Combine rolePrefix + "_tx_cm_" + roleSuffix + ".tex" via two small stack slices.
                            int tailLen = txCmPrefix.Length + roleSuffixBytes.Length + texExt.Length;
                            byte[] rentedTail = null;
                            Span<byte> tail = tailLen <= tailStack.Length ? tailStack[..tailLen]
                                : (rentedTail = ArrayPool<byte>.Shared.Rent(tailLen)).AsSpan(0, tailLen);
                            try
                            {
                                txCmPrefix.CopyTo(tail);
                                roleSuffixBytes.CopyTo(tail[txCmPrefix.Length..]);
                                texExt.CopyTo(tail[(txCmPrefix.Length + roleSuffixBytes.Length)..]);
                                Probe(stemWithUnderscore, rolePrefixBytes, tail, ReadOnlySpan<byte>.Empty);

                                txGmPrefix.CopyTo(tail);
                                Probe(stemWithUnderscore, rolePrefixBytes, tail, ReadOnlySpan<byte>.Empty);
                            }
                            finally { if (rentedTail != null) ArrayPool<byte>.Shared.Return(rentedTail); }
                        }
                    }
                    finally { if (rentedRole != null) ArrayPool<byte>.Shared.Return(rentedRole); }
                }
            }

            if (targetHashes.Count > 0 && engine.RemainingUnknownCount > 0)
            {
                ProbeSkinBinWordPairs(
                    engine, data, champ, $"{assetFolder}/{champ}_{skinFile}_",
                    rawSubmeshes, roles, samplerRoles, targetHashes, sourceWadPath, sourceChunkHash, cancellationToken);
            }
        }

        private static readonly Regex BinIdentifierRegex = new(@"[A-Za-z][A-Za-z0-9_]{2,48}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex CamelCaseTokenRegex = new(@"[A-Z]?[a-z]+|[A-Z]+(?=[A-Z][a-z]|\d|\b)|\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly byte[][] BinWordPairSuffixes =
        {
            "_tx_cm.tex"u8.ToArray(),
            "_tx.tex"u8.ToArray(),
            ".tex"u8.ToArray(),
            "_mask_tx_cm.tex"u8.ToArray(),
            "_mask.tex"u8.ToArray()
        };

        // Artists often coin two-word texture names (e.g. wavescreen, hair_bubbles, jokeglow)
        // from submesh/shader terms already present in the skin BIN.
        private void ProbeSkinBinWordPairs(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string champ,
            string pathPrefix,
            HashSet<string> rawSubmeshes,
            HashSet<string> submeshRoles,
            HashSet<string> samplerRoles,
            HashSet<ulong> targetHashes,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken)
        {
            string rawText = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
            var binWords = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in BinIdentifierRegex.Matches(rawText))
            {
                string token = match.Value;
                foreach (string part in token.Split('_', StringSplitOptions.RemoveEmptyEntries))
                {
                    AddBinWord(part, champ, binWords);
                    foreach (Match camel in CamelCaseTokenRegex.Matches(part))
                        AddBinWord(camel.Value, champ, binWords);
                }
                if (binWords.Count >= 1600) break;
            }
            if (binWords.Count == 0) return;

            var anchors = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rawSubmesh in rawSubmeshes)
            {
                foreach (string part in rawSubmesh.Split('_', StringSplitOptions.RemoveEmptyEntries))
                {
                    AddBinWord(part, champ, anchors);
                    foreach (Match camel in CamelCaseTokenRegex.Matches(part))
                        AddBinWord(camel.Value, champ, anchors);
                }
            }
            foreach (string role in submeshRoles)
                AddBinWord(role, champ, anchors);
            foreach (string role in samplerRoles)
                AddBinWord(role, champ, anchors);
            if (anchors.Count == 0) return;

            byte[] prefixBytes = Encoding.UTF8.GetBytes(pathPrefix.ToLowerInvariant());
            byte[][] anchorBytes = anchors.Take(140).Select(Encoding.UTF8.GetBytes).ToArray();
            byte[][] wordBytes = binWords.Select(Encoding.UTF8.GetBytes).ToArray();
            Span<byte> pairBuf = stackalloc byte[64];

            foreach (byte[] w1 in anchorBytes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (targetHashes.Count == 0 || engine.RemainingUnknownCount == 0) return;

                foreach (byte[] w2 in wordBytes)
                {
                    if (targetHashes.Count == 0) return;
                    int gluedLen = w1.Length + w2.Length;
                    if (gluedLen + 1 > pairBuf.Length) continue;

                    // w1 + w2
                    w1.CopyTo(pairBuf);
                    w2.CopyTo(pairBuf[w1.Length..]);
                    ProbeSuffixes(pairBuf[..gluedLen]);

                    // w1 + '_' + w2
                    pairBuf[w1.Length] = (byte)'_';
                    w2.CopyTo(pairBuf[(w1.Length + 1)..]);
                    ProbeSuffixes(pairBuf[..(gluedLen + 1)]);

                    if (targetHashes.Count == 0) return;

                    // w2 + w1
                    w2.CopyTo(pairBuf);
                    w1.CopyTo(pairBuf[w2.Length..]);
                    ProbeSuffixes(pairBuf[..gluedLen]);

                    // w2 + '_' + w1
                    pairBuf[w2.Length] = (byte)'_';
                    w1.CopyTo(pairBuf[(w2.Length + 1)..]);
                    ProbeSuffixes(pairBuf[..(gluedLen + 1)]);
                }
            }

            void ProbeSuffixes(ReadOnlySpan<byte> stem)
            {
                foreach (byte[] suffix in BinWordPairSuffixes)
                {
                    if (targetHashes.Count > 0 &&
                        MaterialTexturePathMatcher.TryMatchParts(prefixBytes, stem, suffix, ReadOnlySpan<byte>.Empty,
                            targetHashes, out ulong hitHash, out string hitPath))
                    {
                        targetHashes.Remove(hitHash);
                        Check(engine, hitPath, HashGuessStrategy.CharacterTemplate, sourceWadPath, sourceChunkHash);
                    }
                }
            }

            static void AddBinWord(string raw, string champion, HashSet<string> target)
            {
                if (raw.Length is < 2 or > 14) return;
                string low = raw.ToLowerInvariant();
                if (low == champion || low.StartsWith("skin", StringComparison.Ordinal)) return;
                for (int i = 0; i < low.Length; i++)
                {
                    if (!char.IsAsciiLetterOrDigit(low[i])) return;
                }
                target.Add(low);
            }
        }

        private IReadOnlyDictionary<string, HashSet<string>> SkinFolderStems =>
            Corpus.GetOrCreate("skin-folder-txcm-stems", BuildSkinFolderStems);

        private static Dictionary<string, HashSet<string>> BuildSkinFolderStems(IReadOnlyList<string> knownPaths)
        {
            var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in knownPaths)
            {
                if (!path.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = path.Replace('\\', '/').Split('/');
                if (parts.Length < 6 || (!parts[3].Equals("skins", StringComparison.OrdinalIgnoreCase) && !parts[3].Equals("themes", StringComparison.OrdinalIgnoreCase))) continue;
                string file = parts[^1];
                string baseName = file.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ||
                                  file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
                    ? file[..file.LastIndexOf('.')]
                    : file;
                if (!baseName.EndsWith("_tx_cm", StringComparison.OrdinalIgnoreCase)) continue;

                string folder = string.Join('/', parts[..5]);
                if (!result.TryGetValue(folder, out HashSet<string> stems))
                    result[folder] = stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                stems.Add(baseName[..^"_tx_cm".Length]);
                int roleSeparator = baseName.LastIndexOf('_', baseName.Length - "_tx_cm".Length - 1);
                if (roleSeparator > 0)
                    stems.Add(baseName[..roleSeparator]);
            }

            return result;
        }

        private static string CleanRoleName(string submesh)
        {
            var builder = new StringBuilder(submesh.Length);
            foreach (char c in submesh.TrimEnd('\0'))
                if (char.IsLetterOrDigit(c) || c == '_')
                    builder.Append(char.ToLowerInvariant(c));
            return builder.ToString().Trim('_');
        }

        private void GuessChampionSpecialBins(
            HashGuessEngine engine,
            string sourceWadPath,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(sourceWadPath) ||
                !sourceWadPath.Contains("champions", StringComparison.OrdinalIgnoreCase))
                return;

            string fileName = Path.GetFileName(sourceWadPath);
            string[] parts = fileName.Split('.');
            if (parts.Length != 3 || !parts[1].Equals("wad", StringComparison.OrdinalIgnoreCase))
                return;

            string champName = parts[0];
            if (string.IsNullOrEmpty(champName))
                return;

            ConcurrentDictionary<string, byte> scannedCharacters = _scannedWadCharacters.GetValue(
                engine,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase));
            if (!scannedCharacters.TryAdd(champName, 0)) return;

            string champ = champName.ToLowerInvariant();
            string[] aliases = champ.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) ||
                               champ.StartsWith("pet", StringComparison.OrdinalIgnoreCase)
                ? new[] { champ }
                : new[] { champ, $"jade_{champ}" };

            foreach (string alias in aliases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.RemainingUnknownCount == 0) break;

                CheckSpecialBin($"data/characters/{alias}/{alias}.bin");
                CheckSpecialBin($"data/characters/{alias}/skins/root.bin");
                CheckSpecialBin($"gameplay.hol{alias}ncvc.bin");
                CheckSpecialBin($"gameplay.{alias}comps.bin");

                string consonantStem = new string(alias.Where(c => !"aeiou_".Contains(c)).ToArray());
                if (!string.IsNullOrEmpty(consonantStem) && !consonantStem.Equals(alias, StringComparison.OrdinalIgnoreCase))
                {
                    CheckSpecialBin($"gameplay.{consonantStem}comps.bin");
                }

                for (int s = 0; s <= 350; s++)
                {
                    if (engine.RemainingUnknownCount == 0) break;
                    CheckSpecialBin($"gameplay.{alias}skin{s}viewcontroller.bin");
                }

                var dynamicSkins = GetChampionSkinNames(alias, cancellationToken);
                foreach (string skin in dynamicSkins)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (engine.RemainingUnknownCount == 0) break;

                    CheckSpecialBin($"data/characters/{alias}/skins/{skin}.bin");
                    CheckSpecialBin($"data/characters/{alias}/animations/{skin}.bin");
                }
            }

            void CheckSpecialBin(string path)
            {
                ulong hash = XxHash64Ext.Hash(path);
                if (engine.UnknownHashes.Contains(hash))
                {
                    Check(engine, path, HashGuessStrategy.BinEntry, sourceWadPath);
                }
            }
        }

        internal int GrepFile(
            HashGuessEngine engine,
            string path = null,
            byte[] data = null,
            string source = "GAME grep file")
        {
            if (!string.IsNullOrWhiteSpace(path)) data = File.ReadAllBytes(path);
            else if (data == null) throw new ArgumentException("Either path or data must be provided.");
            int checkedCandidates = 0;
            foreach (HashGuessCandidate candidate in GrepFile(data, CancellationToken.None))
            {
                Check(engine, candidate.Path, candidate.Strategy, string.IsNullOrWhiteSpace(path) ? source : path);
                checkedCandidates++;
                if (engine.RemainingUnknownCount == 0) break;
            }
            return checkedCandidates;
        }

        private void GuessNamespacedPreloadScripts(HashGuessEngine engine, string name, string sourceWadPath,
            ulong sourceChunkHash, CancellationToken cancellationToken)
        {
            if (name.Contains('/') || name.Contains('\\')) return;
            var owners = Corpus.GetOrCreate("preload-script-owners", paths =>
            {
                const string prefix = "data/characters/";
                var result = new HashSet<string>(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!path.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    int end = path.IndexOf('/', prefix.Length);
                    if (end <= prefix.Length) continue;
                    ReadOnlySpan<char> relative = path.AsSpan(end + 1);
                    bool script = relative.StartsWith("spells/", StringComparison.Ordinal) &&
                        (relative.EndsWith(".luabin64", StringComparison.Ordinal) || relative.EndsWith(".preload", StringComparison.Ordinal));
                    bool rootBin = relative.IndexOf('/') < 0 && relative.EndsWith(".bin", StringComparison.Ordinal);
                    if (script || rootBin) result.Add(path[prefix.Length..end]);
                }
                return result;
            });
            int dot = name.IndexOf('.');
            if (dot > 0 && dot == name.LastIndexOf('.') && owners.Contains(name[..dot]))
            {
                string owner = name[..dot], script = name[(dot + 1)..];
                if (!script.StartsWith(owner + "_", StringComparison.Ordinal)) script = owner + "_" + script;
                Check(owner, script);
                return;
            }
            if (dot >= 0) return;
            for (int separator = name.LastIndexOf('_'); separator > 0; separator = name.LastIndexOf('_', separator - 1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (owners.Contains(name[..separator])) Check(name[..separator], name);
            }

            void Check(string owner, string script)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string prefix = $"data/characters/{owner}/spells/";
                engine.CheckNormalizedParts(prefix, script, ".luabin64", HashGuessStrategy.PreloadReference, sourceWadPath, sourceChunkHash);
                engine.CheckNormalizedParts(prefix, script, ".preload", HashGuessStrategy.PreloadReference, sourceWadPath, sourceChunkHash);
            }
        }

        private static IEnumerable<HashGuessCandidate> ExtractLuaManifestCandidates(
            ArraySegment<byte> data,
            CancellationToken cancellationToken)
        {
            string[] luaExtensions = { "luabin64", "preload" };
            string[] luaCharacterPrefixes = { "", "spells/", "scripts/", "npcscripts", "npcscripts/" };
            string[] sharedScriptDirectories =
            {
                "data/spells", "data/spells/modules", "data/scripts", "data/shared/scripts",
                "data/shared/scripts/aicomponents", "data/shared/spells", "data/shared/npcscripts",
                "data/shared/tft/common", "data/shared/tft/items", "data/shared/tft/traits",
                "data/shared/spells/practicetool", "data/items", "data/items/spells",
                "data/items/spells/modules", "data/buildingblocks", "data/shared/gamemodes"
            };
            string[] luaCommonPaths =
            {
                "data/spells", "data/spells/modules", "data/scripts", "data/shared/scripts",
                "data/shared/scripts/aicomponents", "data/shared/spells", "data/shared/npcscripts",
                "data/shared/tft/common", "data/shared/tft/items", "data/shared/tft/traits",
                "data/shared/spells/practicetool", "data/items", "data/items/spells",
                "data/items/spells/modules", "data/buildingblocks", "data/shared/gamemodes",
                "data/shared/spells/cheat"
            };

            using var stream = new MemoryStream(data.Array, data.Offset, data.Count, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false, true), true);
            if (stream.Length < 8) yield break;

            reader.ReadBytes(4);
            uint characterCount = ReadManifestCount(reader);
            for (uint characterIndex = 0; characterIndex < characterCount; characterIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string character = ReadManifestString(reader).ToLowerInvariant();
                uint childCount = ReadManifestCount(reader);
                for (uint childIndex = 0; childIndex < childCount; childIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string name = ReadManifestString(reader).ToLowerInvariant();
                    foreach (string prefix in luaCharacterPrefixes)
                    foreach (string extension in luaExtensions)
                        yield return new HashGuessCandidate(
                            $"data/characters/{character}/{prefix}{name}.{extension}",
                            HashGuessStrategy.LuaManifest);
                }
            }

            uint sharedCount = ReadManifestCount(reader);
            var sharedNames = new List<string>((int)Math.Min(sharedCount, 100_000));
            for (uint sharedIndex = 0; sharedIndex < sharedCount; sharedIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sharedNames.Add(ReadManifestString(reader).ToLowerInvariant());
            }

            uint hashCount = ReadManifestCount(reader);
            long hashBytes = checked((long)hashCount * sizeof(ulong));
            if (hashBytes > stream.Length - stream.Position)
                throw new InvalidDataException("Lua manifest hash table exceeds the available data.");

            var hashMap = new Dictionary<ulong, uint>((int)Math.Min(hashCount, 100_000));
            for (uint i = 0; i < hashCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ulong entry = reader.ReadUInt64();
                uint dirIndex = (uint)(entry & 0x1F);
                ulong xxh3Truncated = entry >> 5;
                hashMap[xxh3Truncated] = dirIndex;
            }

            foreach (string name in sharedNames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                ulong nameHashTruncated = XxHash3.HashToUInt64(nameBytes) >> 5;
                if (hashMap.TryGetValue(nameHashTruncated, out uint dirIndex) && dirIndex < (uint)sharedScriptDirectories.Length)
                {
                    string dir = sharedScriptDirectories[dirIndex];
                    foreach (string extension in luaExtensions)
                    {
                        yield return new HashGuessCandidate($"{dir}/{name}.{extension}", HashGuessStrategy.LuaManifest);
                    }
                }
                else
                {
                    // Fallback for stripped scripts (Cheat* or Map scripts)
                    if (name.StartsWith("cheat", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (string extension in luaExtensions)
                            yield return new HashGuessCandidate($"data/shared/spells/cheat/{name}.{extension}", HashGuessStrategy.LuaManifest);
                    }
                    else
                    {
                        foreach (string prefix in luaCommonPaths)
                        foreach (string extension in luaExtensions)
                            yield return new HashGuessCandidate($"{prefix}/{name}.{extension}", HashGuessStrategy.LuaManifest);

                        for (int map = 0; map < 1500; map++)
                        foreach (string prefix in new[] { string.Empty, "mutators/" })
                            yield return new HashGuessCandidate(
                                $"levels/map{map}/scripts/{prefix}{name}.luabin64",
                                HashGuessStrategy.LuaManifest);
                    }
                }
            }
        }

        private static uint ReadManifestCount(BinaryReader reader)
        {
            const uint maximumCount = 1_000_000;
            if (reader.BaseStream.Length - reader.BaseStream.Position < sizeof(uint))
                throw new EndOfStreamException("Unexpected end of Lua manifest count.");
            uint count = reader.ReadUInt32();
            if (count > maximumCount)
                throw new InvalidDataException($"Lua manifest count {count} exceeds the safety limit.");
            return count;
        }

        private static string ReadManifestString(BinaryReader reader)
        {
            const uint maximumLength = 16_384;
            uint length = ReadManifestCount(reader);
            if (length > maximumLength || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException($"Lua manifest string length {length} is invalid.");
            byte[] bytes = reader.ReadBytes((int)length);
            return new UTF8Encoding(false, true).GetString(bytes);
        }

        internal static IEnumerable<string> EnumerateArenaPropLabelTextures(string meshPath, string skinLabel)
        {
            string path = NormalizePath(meshPath);
            string[] parts = path.Split('/');
            if (parts.Length < 6 || parts[0] != "assets" || parts[1] != "characters" || parts[2].Length <= 10 ||
                !parts[2].StartsWith("tft_", StringComparison.Ordinal) || !parts[2].EndsWith("_props", StringComparison.Ordinal)) yield break;
            string owner = parts[2][4..^6];
            if (owner.Length == 0 || string.IsNullOrWhiteSpace(skinLabel) ||
                !skinLabel.StartsWith(owner + "_", StringComparison.OrdinalIgnoreCase) ||
                skinLabel.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) yield break;
            string prefix = path[..(path.LastIndexOf('/') + 1)] + "tft_arenaskin_" + skinLabel.ToLowerInvariant();
            foreach (string suffix in new[] { "_tx", "_tx_cm" })
            foreach (string extension in TextureMapExtensions)
                yield return prefix + suffix + extension;
        }

        internal static IEnumerable<HashGuessCandidate> ExtractMapGeometryTextureCandidates(
            string text, CancellationToken cancellationToken)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int search = 0;
            while (search < text.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int start = text.IndexOf("maps/kitpieces/", search, StringComparison.OrdinalIgnoreCase);
                if (start < 0) yield break;
                search = start + "maps/kitpieces/".Length;
                if (start >= 7 && text.AsSpan(start - 7, 7).Equals("assets/", StringComparison.OrdinalIgnoreCase)) start -= 7;
                if (start < 4) continue;
                int length = text[start - 4] | text[start - 3] << 8 |
                             text[start - 2] << 16 | text[start - 1] << 24;
                if (length is <= 0 or > 512 || length > text.Length - start) continue;
                string material = text.Substring(start, length).ToLowerInvariant();
                if (material.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '/' or '.' or '-'))) continue;
                if (material.StartsWith("assets/", StringComparison.Ordinal)) material = material[7..];
                int separator = material.IndexOf("/materials/", StringComparison.Ordinal);
                if (separator < 0 || !material.EndsWith("_mat", StringComparison.Ordinal) ||
                    material.Contains("/../", StringComparison.Ordinal) || material.Contains("//", StringComparison.Ordinal)) continue;
                string stem = material[(material.LastIndexOf('/') + 1)..^4];
                if (stem.Length == 0) continue;
                string texture = "assets/" + material[..separator] + "/textures/" + stem + "_tx";
                if (!seen.Add(texture)) continue;
                yield return new(texture + ".tex", HashGuessStrategy.BinLengthPath);
                yield return new(texture + ".dds", HashGuessStrategy.BinLengthPath);
            }
        }

        private static IEnumerable<HashGuessCandidate> GrepFile(
            ArraySegment<byte> data,
            CancellationToken cancellationToken)
        {
            if (data.Array is null || data.Count == 0) yield break;

            string text = Encoding.Latin1.GetString(data.Array, data.Offset, data.Count);
            var paths = new HashSet<string>(StringComparer.Ordinal);

            if (text.StartsWith("OEGM", StringComparison.Ordinal))
                foreach (var candidate in ExtractMapGeometryTextureCandidates(text, cancellationToken))
                    yield return candidate;

            foreach (Match match in Regex.Matches(text, @"(?:ASSETS|Common|DATA|DATA_SOON|DATA_Soon|Gameplay|Global|LEVELS|Loadouts|UX|UIAutoAtlas)/[0-9a-zA-Z_. /-]+"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rawPath = match.Value;
                string path = rawPath.ToLowerInvariant().Replace("data_soon/", "data/", StringComparison.Ordinal);
                paths.Add(path);

                int pos = match.Index;
                if (pos >= 2)
                {
                    int n = ByteAt(data, pos - 2) | (ByteAt(data, pos - 1) << 8);
                    if (n == 0 && pos >= 4)
                    {
                        n = ByteAt(data, pos - 4) | (ByteAt(data, pos - 3) << 8) |
                            (ByteAt(data, pos - 2) << 16) | (ByteAt(data, pos - 1) << 24);
                    }

                    if (n > 0 && n < rawPath.Length)
                    {
                        string shortened = rawPath[..n].ToLowerInvariant().Replace("data_soon/", "data/", StringComparison.Ordinal);
                        paths.Add(shortened);
                    }
                }
            }

            var emitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (HashGuessCandidate candidate in ExpandGrepFilePath(path, HashGuessStrategy.EmbeddedPathGrep))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (emitted.Add(candidate.Path)) yield return candidate;
                }
            }
        }

        private static IEnumerable<HashGuessCandidate> ExpandGrepFilePath(string path, HashGuessStrategy strategy)
        {
            if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                string prefix = path[..^4];
                yield return new HashGuessCandidate(path, strategy);
                yield return new HashGuessCandidate(prefix + ".luabin", HashGuessStrategy.LuaVariant);
                yield return new HashGuessCandidate(prefix + ".luabin64", HashGuessStrategy.LuaVariant);
                yield return new HashGuessCandidate(prefix + ".preload", HashGuessStrategy.LuaVariant);
                yield break;
            }

            yield return new HashGuessCandidate(path, strategy);
        }

        private static bool IsAscii(string value)
        {
            foreach (char character in value)
                if (character > 0x7F) return false;
            return true;
        }

        private static byte ByteAt(ArraySegment<byte> data, int index) => data.Array[data.Offset + index];

        private IReadOnlyDictionary<string, IReadOnlyList<string>> GetChampionSkinMap(CancellationToken cancellationToken)
        {
            return Corpus.GetOrCreate("all-champion-skin-maps", knownPaths =>
            {
                var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

                for (int pathIndex = 0; pathIndex < knownPaths.Count; pathIndex++)
                {
                    if ((pathIndex & 0x3fff) == 0) cancellationToken.ThrowIfCancellationRequested();
                    string path = knownPaths[pathIndex];
                    if (!path.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase) &&
                        !path.StartsWith("data/characters/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    int skinsIdx = path.IndexOf("/skins/", StringComparison.OrdinalIgnoreCase);
                    if (skinsIdx <= 0) continue;

                    string champ = path.Substring(path.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase) ? 18 : 16, skinsIdx - (path.StartsWith("assets/characters/", StringComparison.OrdinalIgnoreCase) ? 18 : 16)).ToLowerInvariant();
                    string rel = path.Substring(skinsIdx + 7);
                    int slash = rel.IndexOf('/');
                    string skin = slash > 0 ? rel[..slash] : rel;
                    if (skin.Length is >= 3 and <= 35 && !skin.Contains('.'))
                    {
                        if (!map.TryGetValue(champ, out var set))
                        {
                            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base" };
                            map[champ] = set;
                        }
                        set.Add(skin);
                    }
                }

                return (IReadOnlyDictionary<string, IReadOnlyList<string>>)map.ToDictionary(
                    kvp => kvp.Key,
                    kvp => (IReadOnlyList<string>)kvp.Value.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(),
                    StringComparer.OrdinalIgnoreCase);
            });
        }

        private IReadOnlyList<string> GetChampionSkinNames(string character, CancellationToken cancellationToken)
        {
            var map = GetChampionSkinMap(cancellationToken);
            string baseChar = character.StartsWith("jade_", StringComparison.OrdinalIgnoreCase) ? character[5..] : character;
            
            var skins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base" };
            if (map.TryGetValue(character, out var directSkins))
            {
                for (int i = 0; i < directSkins.Count; i++) skins.Add(directSkins[i]);
            }
            if (baseChar != character && map.TryGetValue(baseChar, out var baseSkins))
            {
                for (int i = 0; i < baseSkins.Count; i++) skins.Add(baseSkins[i]);
            }

            // Add attested skin numbers + padding
            int maxAttested = 0;
            foreach (var s in skins)
            {
                if (s.StartsWith("skin", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(s[4..], out int num))
                {
                    if (num > maxAttested) maxAttested = num;
                }
            }

            int limit = Math.Max(maxAttested + 15, 85);
            if (character.Equals("sightward", StringComparison.OrdinalIgnoreCase)) limit = 500;
            for (int i = 0; i <= limit; i++)
            {
                skins.Add($"skin{i}");
                if (i <= 9) skins.Add($"skin{i:D2}");
            }

            for (int i = 300; i <= 350; i++) skins.Add($"skin{i}");

            return skins.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static IEnumerable<ulong> EnumerateChunkLinks(BinTree tree)
        {
            var roots = tree.Objects.Values.SelectMany(obj => obj.Properties.Values)
                .Concat(tree.DataOverrides.Select(ovr => ovr.Property));
            foreach (BinTreeProperty root in roots)
            {
                foreach (BinTreeProperty prop in EnumerateAllProperties(root))
                {
                    if (prop is BinTreeWadChunkLink link && link.Value != 0)
                        yield return link.Value;
                }
            }
        }

        private static IEnumerable<BinTreeProperty> EnumerateAllProperties(BinTreeProperty property)
        {
            if (property == null) yield break;
            yield return property;

            IEnumerable<BinTreeProperty> children = property switch
            {
                BinTreeStruct structure => structure.Properties.Values,
                BinTreeOptional optional when optional.Value != null => new[] { optional.Value },
                BinTreeContainer container => container.Elements,
                BinTreeMap map => map.SelectMany(pair => new[] { pair.Key, pair.Value }),
                _ => Array.Empty<BinTreeProperty>()
            };
            foreach (BinTreeProperty child in children)
            foreach (BinTreeProperty descendant in EnumerateAllProperties(child))
                yield return descendant;
        }

        private void GuessImageAutoAtlasPaths(
            HashGuessEngine engine,
            ArraySegment<byte> data,
            string sourcePath,
            string sourceWadPath,
            ulong sourceChunkHash,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Array is null || data.Count == 0) return;
            if (!ImageAutoAtlas.IsAtlas(data.AsSpan()) || !ImageAutoAtlas.TryRead(data.Array[data.Offset..(data.Offset + data.Count)], out ImageAutoAtlas atlas))
                return;

            IReadOnlyDictionary<ulong, string> knownDict = HashFile.Load();

            string atlasPath = knownDict.GetValueOrDefault(sourceChunkHash, sourcePath);
            if (atlasPath.StartsWith("clientstates/", StringComparison.OrdinalIgnoreCase) ||
                atlasPath.StartsWith("ux/", StringComparison.OrdinalIgnoreCase))
            {
                for (int index = 0; index < atlas.TextureHashes.Count; index++)
                    Check(engine, $"uiautoatlas/{atlasPath}/atlas_{index}.tex",
                        HashGuessStrategy.AtlasReference, sourceWadPath, sourceChunkHash);
            }

            // Ensure any sprite hash not in HashFile is marked unknown in engine
            var unresolvedSprites = new HashSet<ulong>();
            foreach (var sprite in atlas.Sprites)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.Matches.ContainsKey(sprite.SpriteHash)) continue;
                if (engine.UnknownHashes.Contains(sprite.SpriteHash) || !knownDict.ContainsKey(sprite.SpriteHash))
                {
                    engine.EnsureUnknown(sprite.SpriteHash);
                    unresolvedSprites.Add(sprite.SpriteHash);
                }
            }
            if (unresolvedSprites.Count == 0) return;

            var candidateDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(sourcePath) && !sourcePath.Equals(".bin", StringComparison.OrdinalIgnoreCase))
            {
                string dir = Path.GetDirectoryName(PathUtils.NormalizePath(sourcePath));
                if (!string.IsNullOrEmpty(dir))
                    candidateDirs.Add(PathUtils.NormalizeSeparators(dir));
            }

            if (candidateDirs.Count == 0 && atlas.TextureHashes.Count > 0)
            {
                var texDirIndex = GetTextureHashToDirectoryIndex();
                foreach (ulong texHash in atlas.TextureHashes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (texDirIndex.TryGetValue(texHash, out string dir))
                        candidateDirs.Add(dir);
                }
            }

            if (candidateDirs.Count == 0)
            {
                foreach (string dir in GetAllKnownAtlasDirectories())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    candidateDirs.Add(dir);
                }
            }

            foreach (var sprite in atlas.Sprites)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!knownDict.TryGetValue(sprite.SpriteHash, out string spritePath)) continue;
                string directory = PathUtils.NormalizeSeparators(Path.GetDirectoryName(spritePath));
                if (!string.IsNullOrEmpty(directory)) candidateDirs.Add(directory);
            }

            foreach (string directory in candidateDirs)
            {
                if (!directory.StartsWith(ItemAtlasRoot, StringComparison.Ordinal) ||
                    !GetGrepTextureIndex(cancellationToken).SpriteVariants.TryGetValue(directory, out var variants)) continue;
                foreach (string relative in variants)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (engine.CheckNormalizedParts(directory, "/", relative, HashGuessStrategy.AtlasReference,
                        sourceWadPath, sourceChunkHash, expectedHashes: unresolvedSprites))
                        unresolvedSprites.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                    if (unresolvedSprites.Count == 0) return;
                }
            }

            IReadOnlyList<string> candidatePatterns = GetAutoAtlasCandidatePatterns(cancellationToken);
            foreach (string baseDir in candidateDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string normalizedDirectory = PathUtils.NormalizePath(baseDir);
                foreach (string pattern in candidatePatterns)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    bool matched = engine.CheckNormalizedParts(normalizedDirectory, "/", pattern,
                        HashGuessStrategy.AtlasReference, sourceWadPath, sourceChunkHash);
                    // Misses cannot change the outstanding sprite set; rescan only after a hit.
                    if (matched) unresolvedSprites.RemoveWhere(hash => !engine.UnknownHashes.Contains(hash));
                    if (unresolvedSprites.Count == 0 || engine.RemainingUnknownCount == 0) break;
                }
                if (unresolvedSprites.Count == 0 || engine.RemainingUnknownCount == 0) break;
            }
        }

        private IReadOnlyDictionary<ulong, string> GetTextureHashToDirectoryIndex()
        {
            return Corpus.GetOrCreate("texture-hash-to-dir-index", knownPaths =>
            {
                var dict = new Dictionary<ulong, string>();
                foreach (string path in knownPaths)
                {
                    if (path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                    {
                        string norm = PathUtils.NormalizePath(path);
                        string dir = PathUtils.NormalizeSeparators(Path.GetDirectoryName(norm));
                        if (!string.IsNullOrEmpty(dir))
                            dict[XxHash64Ext.Hash(norm)] = dir;
                    }
                }
                return dict;
            });
        }

        private IReadOnlyList<string> GetAllKnownAtlasDirectories()
        {
            return Corpus.GetOrCreate("all-known-atlas-directories", knownPaths =>
            {
                var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in knownPaths)
                {
                    if (path.EndsWith("atlas_info.bin", StringComparison.OrdinalIgnoreCase))
                    {
                        string dir = Path.GetDirectoryName(PathUtils.NormalizePath(path));
                        if (!string.IsNullOrEmpty(dir))
                            dirs.Add(PathUtils.NormalizeSeparators(dir));
                    }
                }
                return dirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
            });
        }

        private IReadOnlyList<string> GetAutoAtlasCandidatePatterns(CancellationToken cancellationToken)
        {
            return Corpus.GetOrCreate("autoatlas-candidate-patterns-v5", knownPaths =>
            {
                var patterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string path in knownPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string norm = path;

                    // Extract relative filenames from any known autoatlas folders
                    int autoAtlasIdx = norm.IndexOf("/autoatlas/", StringComparison.OrdinalIgnoreCase);
                    if (autoAtlasIdx >= 0)
                    {
                        string sub = norm[(autoAtlasIdx + "/autoatlas/".Length)..];
                        int firstSlash = sub.IndexOf('/');
                        if (firstSlash >= 0 && firstSlash < sub.Length - 1)
                        {
                            string relFile = sub[(firstSlash + 1)..];
                            if (!string.IsNullOrWhiteSpace(relFile) && !relFile.StartsWith("atlas_", StringComparison.OrdinalIgnoreCase))
                                patterns.Add(relFile);
                        }
                        else
                        {
                            string fileName = Path.GetFileName(norm);
                            if (!string.IsNullOrWhiteSpace(fileName) && !fileName.StartsWith("atlas_", StringComparison.OrdinalIgnoreCase))
                                patterns.Add(fileName);
                        }
                    }
                    else if (norm.Contains("/icons2d/", StringComparison.OrdinalIgnoreCase) ||
                             (norm.Contains("/hud/", StringComparison.OrdinalIgnoreCase) &&
                              norm.Contains("_circle", StringComparison.OrdinalIgnoreCase)) ||
                             norm.StartsWith("ux/", StringComparison.OrdinalIgnoreCase) ||
                             norm.StartsWith("clientstates/", StringComparison.OrdinalIgnoreCase))
                    {
                        string fileName = Path.GetFileName(norm);
                        if (!string.IsNullOrWhiteSpace(fileName) && !fileName.StartsWith("atlas_", StringComparison.OrdinalIgnoreCase))
                        {
                            patterns.Add(fileName);
                            string stem = Path.GetFileNameWithoutExtension(fileName);
                            if (!string.IsNullOrWhiteSpace(stem) && stem.Length <= 100)
                            {
                                patterns.Add($"{stem}.png");
                                patterns.Add($"{stem}.dds");
                                patterns.Add($"{stem}.tex");
                            }
                        }
                    }
                }

                return patterns.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            });
        }

        private static string GetBasename(string path)
        {
            int separator = path.LastIndexOf('/');
            return separator >= 0 ? path[(separator + 1)..] : path;
        }

    }
}
