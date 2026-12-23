using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Services.Viewer.Parsing;
using AssetsManager.Services.Viewer.Vfx.Parsing;
using AssetsManager.Views.Models.Viewer;
using LeagueToolkit.Core.Meta;
using LeagueToolkit.Core.Wad;
using LeagueToolkit.Core.Meta.Properties;
using LeagueToolkit.Hashing;
using LeagueToolkit.Utils.Exceptions;

namespace AssetsManager.Services.Viewer.Loading;

/// <summary>Classifies extracted BINs by their object types, including files retaining WAD hash names.</summary>
internal static class StudioProjectCatalog
{
    internal sealed record BrowserCatalog(
        IReadOnlyList<StudioSkinItem> Entries,
        IReadOnlyList<StudioBrowserFolder> Roots,
        IReadOnlyList<MapSceneSource> MapSources,
        IReadOnlyList<MapVariantData> MapVariants);

    private sealed record SpellDiscovery(
        string Character,
        string Name,
        string ObjectPath,
        uint PathHash,
        string BinPath,
        VfxSpellPreview Preview);

    private sealed record MapDeclaration(
        uint ClassHash,
        IReadOnlyList<MapVariantData> Variants);

    private sealed record ScanResult(
        IReadOnlyList<StudioSkinItem> Entries,
        IReadOnlyList<SpellDiscovery> Spells,
        IReadOnlyList<MapVariantData> MapVariants);

    internal static IReadOnlyList<StudioSkinItem> Scan(string root, CancellationToken cancellationToken, LogService log = null)
        => ScanCore(root, cancellationToken, null, log).Entries;

    internal static BrowserCatalog ScanBrowser(
        string root,
        CancellationToken cancellationToken,
        Func<uint, string> resolveBinEntry,
        LogService log = null)
    {
        ScanResult scan = ScanCore(root, cancellationToken, resolveBinEntry, log);
        IReadOnlyList<MapSceneSource> mapSources = DiscoverMapSources(root, cancellationToken);
        IReadOnlyList<StudioBrowserFolder> roots = BuildBrowserTree(root, scan.Entries, scan.Spells, mapSources);
        return new BrowserCatalog(scan.Entries, roots, mapSources, scan.MapVariants);
    }

    internal static bool IsMapWadFileName(string nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
            return false;

        string name = Path.GetFileName(nameOrPath.Trim());
        string stem;
        if (name.EndsWith(".wad.client", StringComparison.OrdinalIgnoreCase))
            stem = name[..^".wad.client".Length];
        else if (name.EndsWith(".wad", StringComparison.OrdinalIgnoreCase))
            stem = name[..^".wad".Length];
        else
            return false;

        return stem.StartsWith("map", StringComparison.OrdinalIgnoreCase)
            && stem.Length > 3
            && char.IsDigit(stem[3])
            && !stem.Contains('.');
    }

    internal static BrowserCatalog ScanMapWad(
        string wadPath,
        CancellationToken cancellationToken,
        Func<ulong, string> resolveGamePath,
        LogService log = null)
    {
        string fullWadPath = Path.GetFullPath(wadPath);
        IReadOnlyList<MapSceneSource> mapSources = Array.Empty<MapSceneSource>();
        IReadOnlyList<MapVariantData> mapVariants = Array.Empty<MapVariantData>();

        if (File.Exists(fullWadPath))
        {
            try
            {
                using var wad = new WadFile(fullWadPath);
                mapSources = InstallationMapCatalog.DiscoverFromWad(
                    wad,
                    fullWadPath,
                    fullWadPath,
                    resolveGamePath,
                    cancellationToken);
                mapVariants = DiscoverMapVariantsFromWad(
                    wad,
                    fullWadPath,
                    resolveGamePath,
                    cancellationToken,
                    log);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                log?.LogWarning($"Unable to inspect MAP WAD '{fullWadPath}': {ex.Message}");
            }
        }

        IReadOnlyList<StudioBrowserFolder> roots = BuildBrowserTree(
            fullWadPath,
            Array.Empty<StudioSkinItem>(),
            Array.Empty<SpellDiscovery>(),
            mapSources);
        return new BrowserCatalog(Array.Empty<StudioSkinItem>(), roots, mapSources, mapVariants);
    }

    private static IReadOnlyList<MapVariantData> DiscoverMapVariantsFromWad(
        WadFile wad,
        string wadPath,
        Func<ulong, string> resolveGamePath,
        CancellationToken cancellationToken,
        LogService log)
    {
        string wadName = Path.GetFileName(wadPath) ?? string.Empty;
        string rootStem = wadName.EndsWith(".wad.client", StringComparison.OrdinalIgnoreCase)
            ? wadName[..^".wad.client".Length]
            : wadName.EndsWith(".wad", StringComparison.OrdinalIgnoreCase)
                ? wadName[..^".wad".Length]
                : Path.GetFileNameWithoutExtension(wadName);
        string conventionalBin = $"data/maps/shipping/{rootStem.ToLowerInvariant()}/{rootStem.ToLowerInvariant()}.bin";
        ulong conventionalHash = XxHash64Ext.Hash(conventionalBin);

        var mapDeclarations = new List<MapDeclaration>();
        var mapVariantParser = new MapVariantParser();

        foreach (KeyValuePair<ulong, WadChunk> entry in wad.Chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string resolved = entry.Key == conventionalHash
                ? conventionalBin
                : resolveGamePath?.Invoke(entry.Key);
            if (string.IsNullOrWhiteSpace(resolved))
                continue;

            string normalized = PathUtils.ToVirtualPath(resolved)?.TrimStart('/');
            if (string.IsNullOrWhiteSpace(normalized) ||
                !normalized.StartsWith("data/maps/", StringComparison.OrdinalIgnoreCase) ||
                !normalized.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith(".materials.bin", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                using var owner = wad.LoadChunkDecompressed(entry.Value);
                using var stream = new MemoryStream(owner.Span.ToArray(), writable: false);
                var tree = new BinTree(stream);
                foreach (BinTreeObject mapObject in tree.Objects.Values.Where(item =>
                             item.ClassHash == MapVariantParser.MapClass ||
                             item.ClassHash == MapVariantParser.MapSkinClass ||
                             item.ClassHash == MapVariantParser.MapContainerClass))
                {
                    IReadOnlyList<MapVariantData> variants = mapVariantParser.Parse(tree, mapObject.PathHash);
                    if (variants.Count > 0)
                        mapDeclarations.Add(new MapDeclaration(mapObject.ClassHash, variants));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or EndOfStreamException)
            {
                log?.LogWarning($"Studio skipped unreadable MAP WAD BIN '{normalized}' in '{wadName}': {ex.Message}");
            }
        }

        return SelectMapVariants(mapDeclarations, rootStem);
    }

    private static IReadOnlyList<MapVariantData> SelectMapVariants(
        IReadOnlyList<MapDeclaration> mapDeclarations,
        string rootStem)
    {
        if (mapDeclarations == null || mapDeclarations.Count == 0)
            return Array.Empty<MapVariantData>();

        int MapDeclarationScore(MapDeclaration declaration)
        {
            int score = declaration.ClassHash == MapVariantParser.MapClass
                ? 0
                : declaration.ClassHash == MapVariantParser.MapSkinClass ? 100 : 200;
            MapVariantData opening = MapVariantData.Opening(declaration.Variants);
            string logical = opening?.Map?.Value?.Replace('\\', '/').ToLowerInvariant() ?? string.Empty;
            if (!string.IsNullOrEmpty(rootStem) &&
                logical.Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Any(segment => segment.Equals(rootStem, StringComparison.OrdinalIgnoreCase)))
            {
                score -= 50;
            }
            return score;
        }

        return mapDeclarations
            .OrderBy(MapDeclarationScore)
            .ThenBy(declaration => MapVariantData.Opening(declaration.Variants)?.Map?.Value, StringComparer.OrdinalIgnoreCase)
            .Select(declaration => declaration.Variants)
            .FirstOrDefault() ?? Array.Empty<MapVariantData>();
    }

    private static ScanResult ScanCore(
        string root,
        CancellationToken cancellationToken,
        Func<uint, string> resolveBinEntry,
        LogService log)
    {
        var skins = new List<StudioSkinItem>();
        var effects = new List<StudioSkinItem>();
        var spells = new List<SpellDiscovery>();
        var mapDeclarations = new List<MapDeclaration>();
        var mapVariantParser = new MapVariantParser();
        uint systemClass = Fnv1a.HashLower("VfxSystemDefinitionData");
        uint spellClass = Fnv1a.HashLower("SpellObject");
        Dictionary<(string Character, int Index), string> skinKinds = DiscoverSkinKinds(root, cancellationToken);

        foreach (string path in Directory.EnumerateFiles(root, "*.bin", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.OpenRead(path);
                var tree = new BinTree(stream);
                bool skin = tree.Objects.Values.Any(item =>
                    CharacterSkinSchema.IsSkin(item.ClassHash) && HasPreviewableSkin(item));
                bool system = tree.Objects.Values.Any(item => item.ClassHash == systemClass);

                foreach (BinTreeObject mapObject in tree.Objects.Values.Where(item =>
                             item.ClassHash == MapVariantParser.MapClass ||
                             item.ClassHash == MapVariantParser.MapSkinClass ||
                             item.ClassHash == MapVariantParser.MapContainerClass))
                {
                    IReadOnlyList<MapVariantData> variants = mapVariantParser.Parse(tree, mapObject.PathHash);
                    if (variants.Count > 0)
                        mapDeclarations.Add(new MapDeclaration(mapObject.ClassHash, variants));
                }

                if (resolveBinEntry != null)
                {
                    foreach (BinTreeObject spell in tree.Objects.Values.Where(item => item.ClassHash == spellClass))
                    {
                        string objectPath = resolveBinEntry(spell.PathHash);
                        if (!TryParseSpellPath(objectPath, out string character, out string spellName)) continue;
                        spells.Add(new SpellDiscovery(
                            character,
                            spellName,
                            objectPath,
                            spell.PathHash,
                            Path.GetFullPath(path),
                            VfxSpellPreviewReader.Read(spell)));
                    }
                }

                if (!skin && !system) continue;
                string stem = Path.GetFileNameWithoutExtension(path);
                int index = stem.StartsWith("skin", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(stem.AsSpan(4), out int id) ? id : int.MaxValue;
                string[] segments = Split(path);
                int characterAt = IndexOf(segments, "characters");
                string kindLabel = null;
                if (skin && characterAt >= 0 && characterAt + 2 < segments.Length
                    && segments[characterAt + 2].Equals("skins", StringComparison.OrdinalIgnoreCase))
                {
                    skinKinds.TryGetValue((segments[characterAt + 1].ToLowerInvariant(), index), out kindLabel);
                }
                var entry = new StudioSkinItem
                {
                    ResourceRoot = Path.GetFullPath(root),
                    DisplayName = Path.GetRelativePath(root, path),
                    BinPath = Path.GetFullPath(path),
                    SkinIndex = index,
                    KindLabel = kindLabel
                };
                (skin ? skins : effects).Add(entry);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
                or InvalidPropertyTypeException or InvalidFileVersionException or InvalidFileSignatureException or NotSupportedException)
            {
                log?.LogWarning($"Unable to classify project BIN '{path}': {ex.Message}");
            }
        }

        string rootName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string rootStem = rootName;
        if (rootStem.EndsWith(".wad.client", StringComparison.OrdinalIgnoreCase))
            rootStem = rootStem[..^11];
        else if (rootStem.EndsWith(".wad", StringComparison.OrdinalIgnoreCase))
            rootStem = rootStem[..^4];
        rootStem = rootStem.Trim().ToLowerInvariant();

        int CalculateScore(StudioSkinItem item)
        {
            string normalized = item.DisplayName.Replace('\\', '/').ToLowerInvariant();
            int score = 100;

            if (!string.IsNullOrEmpty(rootStem))
            {
                if (normalized.Contains($"/characters/{rootStem}/skins/") ||
                    normalized.StartsWith($"data/characters/{rootStem}/skins/") ||
                    normalized.StartsWith($"assets/characters/{rootStem}/skins/"))
                {
                    score = 0;
                }
                else if (normalized.Contains($"/{rootStem}/skins/"))
                {
                    score = 10;
                }
            }

            if (normalized.Contains("faerie") || normalized.Contains("critter") ||
                normalized.Contains("pet") || normalized.Contains("turret") ||
                normalized.Contains("trap") || normalized.Contains("dummy") ||
                normalized.Contains("clone") || normalized.Contains("projectile") ||
                normalized.Contains("minion") || normalized.Contains("companion"))
            {
                score += 500;
            }

            return score;
        }

        StudioSkinItem[] entries = (skins.Count > 0 ? skins : effects)
            .OrderBy(CalculateScore)
            .ThenBy(item => item.SkinIndex)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        IReadOnlyList<MapVariantData> selectedVariants = SelectMapVariants(mapDeclarations, rootStem);

        return new ScanResult(entries, spells.ToArray(), selectedVariants);
    }

    private static Dictionary<(string Character, int Index), string> DiscoverSkinKinds(
        string root,
        CancellationToken cancellationToken)
    {
        var kinds = new Dictionary<(string Character, int Index), string>();
        IEnumerable<string> skinRoots = Directory.EnumerateDirectories(root, "skins", SearchOption.AllDirectories);
        if (Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Equals("skins", StringComparison.OrdinalIgnoreCase))
        {
            skinRoots = skinRoots.Prepend(root);
        }

        foreach (string skinRoot in skinRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo character = Directory.GetParent(skinRoot);
            if (character?.Parent?.Name.Equals("characters", StringComparison.OrdinalIgnoreCase) != true) continue;

            foreach (string directory in Directory.EnumerateDirectories(skinRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = Path.GetFileName(directory);
                int index;
                if (name.Equals("base", StringComparison.OrdinalIgnoreCase)) index = 0;
                else if (!name.StartsWith("skin", StringComparison.OrdinalIgnoreCase)
                    || !int.TryParse(name.AsSpan(4), out index)) continue;

                // A chroma can reference another skin's mesh; classify its own folder, as Chroma Library does.
                string kind = Directory.EnumerateFiles(directory, "*.skn").Any() ? "Skin"
                    : Directory.EnumerateFiles(directory, "*.tex").Any() ? "Chroma" : null;
                if (kind != null) kinds[(character.Name.ToLowerInvariant(), index)] = kind;
            }
        }
        return kinds;
    }

    private static IReadOnlyList<MapSceneSource> DiscoverMapSources(
        string root,
        CancellationToken cancellationToken)
    {
        var sources = new Dictionary<string, MapSceneSource>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(root, "*.mapgeo", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!MapPath.TryFromGeometryFile(path, out MapPath map))
                continue;

            sources[map.Value] = new MapSceneSource(
                map,
                Path.GetFullPath(path),
                Path.GetFullPath(root));
        }

        return sources.Values
            .OrderBy(source => source.Map.Value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool HasPreviewableSkin(BinTreeObject skin)
    {
        uint meshPropertiesHash = Fnv1a.HashLower("skinMeshProperties");
        uint simpleSkinHash = Fnv1a.HashLower("simpleSkin");
        if (!skin.Properties.TryGetValue(meshPropertiesHash, out BinTreeProperty meshProperty) ||
            meshProperty is not BinTreeStruct meshProperties ||
            !meshProperties.Properties.TryGetValue(simpleSkinHash, out BinTreeProperty asset))
        {
            return false;
        }

        if (asset is BinTreeOptional optional)
            asset = optional.Value;

        // LTK's SkinViewport refuses a preview when no mesh asset is authored. Keep those
        // root/base declarations out of 3D Studio's selectable Skins instead of loading an empty skin.
        return asset switch
        {
            BinTreeString text => !string.IsNullOrWhiteSpace(text.Value),
            BinTreeWadChunkLink link => link.Value != 0,
            BinTreeU64 value => value.Value != 0,
            BinTreeHash hash => hash.Value != 0,
            BinTreeObjectLink link => link.Value != 0,
            BinTreeU32 value => value.Value != 0,
            _ => false
        };
    }

    private static IReadOnlyList<StudioBrowserFolder> BuildBrowserTree(
        string root,
        IReadOnlyList<StudioSkinItem> entries,
        IReadOnlyList<SpellDiscovery> spellDiscoveries,
        IReadOnlyList<MapSceneSource> mapSources)
    {
        string rootName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var mapRoot = new StudioBrowserFolder("MapGeometry", StudioBrowserFolderKind.Root)
        {
            IsExpanded = true
        };
        foreach (MapSceneSource source in mapSources ?? Array.Empty<MapSceneSource>())
        {
            string title = Path.GetFileName(source.SelectedGeometryPath)
                ?? Path.GetFileName(source.Map?.GeometryVirtualPath);
            mapRoot.Children.Add(new MapBrowserNode(
                string.IsNullOrWhiteSpace(title) ? source.Map.Value : title,
                MapBrowserNodeKind.MapFile,
                source.Map.Value,
                source));
        }

        var charactersRoot = new StudioBrowserFolder("Characters", StudioBrowserFolderKind.Root)
        {
            IsExpanded = true
        };
        var characters = new Dictionary<string, StudioBrowserFolder>(StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<(string Character, string Group), StudioBrowserFolder>();

        StudioBrowserFolder Character(string rawName)
        {
            string key = string.IsNullOrWhiteSpace(rawName) ? "Other" : rawName;
            if (characters.TryGetValue(key, out StudioBrowserFolder held)) return held;
            string kind = IsCompanion(key, rootName) ? "Companion" : "Character";
            held = new StudioBrowserFolder(PrettyCharacterName(key), StudioBrowserFolderKind.Character, kind);
            characters[key] = held;
            return held;
        }

        StudioBrowserFolder Group(string character, string title)
        {
            var key = (character.ToLowerInvariant(), title);
            if (groups.TryGetValue(key, out StudioBrowserFolder held)) return held;
            held = new StudioBrowserFolder(title, StudioBrowserFolderKind.Group);
            groups[key] = held;
            Character(character).Children.Add(held);
            return held;
        }

        foreach (StudioSkinItem entry in entries)
        {
            string[] segments = Split(entry.DisplayName);
            int characterAt = IndexOf(segments, "characters");
            string character = characterAt >= 0 && characterAt + 1 < segments.Length
                ? segments[characterAt + 1]
                : "Other";
            int areaAt = characterAt >= 0 ? characterAt + 2 : -1;
            string area = areaAt >= 0 && areaAt < segments.Length
                ? segments[areaAt].ToLowerInvariant()
                : string.Empty;
            entry.OwnerName = PrettyCharacterName(character);

            switch (area)
            {
                case "skins":
                    entry.BrowserTitle = SkinTitle(entry);
                    Group(character, "Skins").Children.Add(entry);
                    break;
                case "themes":
                    // Theme BINs are support/resource layers for the authored skins, not separate
                    // preview choices. Keep them in the catalog so skin resolution can consume
                    // their data, but do not duplicate the same model under a visible Themes tree.
                    break;
                case "animations":
                    entry.BrowserTitle = PrettySegment(Path.GetFileNameWithoutExtension(entry.BinPath));
                    Group(character, "Animation Data").Children.Add(entry);
                    break;
                case "spells":
                    entry.BrowserTitle = RelativeTitle(segments, areaAt + 1, entry.BinPath);
                    Group(character, "Spell Data").Children.Add(entry);
                    break;
                default:
                    entry.BrowserTitle = RelativeTitle(segments, Math.Max(0, areaAt), entry.BinPath);
                    Group(character, "VFX Data").Children.Add(entry);
                    break;
            }
        }

        foreach (IGrouping<string, SpellDiscovery> owner in spellDiscoveries
                     .GroupBy(spell => spell.Character, StringComparer.OrdinalIgnoreCase))
        {
            var skinsKey = (owner.Key.ToLowerInvariant(), "Skins");
            if (!groups.TryGetValue(skinsKey, out StudioBrowserFolder skinsFolder)) continue;

            var discovered = owner
                .GroupBy(spell => spell.PathHash)
                .Select(group =>
                {
                    SpellDiscovery[] declarations = group.ToArray();
                    SpellDiscovery first = declarations[0];
                    VfxSpellAvailability availability = declarations.Length == 1
                        ? VfxSpellPreviewReader.AvailabilityOf(first.Preview, includeImpact: true)
                        : VfxSpellAvailability.Ambiguous;
                    return (First: first, Count: declarations.Length, Availability: availability);
                })
                .OrderBy(item => item.First.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (StudioSkinItem skin in skinsFolder.Children.OfType<StudioSkinItem>())
            {
                var nestedGroups = new Dictionary<string, StudioBrowserFolder>(StringComparer.OrdinalIgnoreCase);
                foreach (var found in discovered)
                {
                    SpellDiscovery spell = found.First;
                    string displayName = spell.Name;
                    ICollection<object> target = skin.SpellItems;
                    int slash = spell.Name.IndexOf('/');
                    if (slash > 0 && slash + 1 < spell.Name.Length)
                    {
                        string groupName = spell.Name[..slash];
                        if (!nestedGroups.TryGetValue(groupName, out StudioBrowserFolder groupFolder))
                        {
                            groupFolder = new StudioBrowserFolder(groupName, StudioBrowserFolderKind.Group);
                            nestedGroups[groupName] = groupFolder;
                            skin.SpellItems.Add(groupFolder);
                        }
                        target = groupFolder.Children;
                        displayName = spell.Name[(slash + 1)..];
                    }

                    target.Add(new StudioSpellBrowserItem
                    {
                        Owner = skin,
                        Name = displayName,
                        ObjectPath = spell.ObjectPath,
                        PathHash = spell.PathHash,
                        BinPath = spell.BinPath,
                        DeclarationCount = found.Count,
                        Preview = spell.Preview,
                        Availability = found.Availability,
                        UnplayableReason = VfxSpellPreviewReader.UnplayableReasonOf(spell.Preview)
                    });
                }

                if (skin.SpellItems.Count > 0 &&
                    !skin.Sections.Any(section => section.Kind == StudioBrowserSectionKind.Spells))
                {
                    skin.Sections.Add(new StudioBrowserSection(skin, "Spells", StudioBrowserSectionKind.Spells));
                }
            }
        }

        foreach (StudioBrowserFolder character in characters.Values.OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase))
        {
            SortCharacterGroups(character);
            charactersRoot.Children.Add(character);
        }

        var roots = new List<StudioBrowserFolder>(2);
        if (mapRoot.Children.Count > 0)
            roots.Add(mapRoot);
        if (charactersRoot.Children.Count > 0)
            roots.Add(charactersRoot);
        return roots;
    }

    private static void SortCharacterGroups(StudioBrowserFolder character)
    {
        static int Rank(string title) => title switch
        {
            "Skins" => 0,
            "Animation Data" => 1,
            "Spell Data" => 2,
            _ => 3
        };

        object[] ordered = character.Children
            .OrderBy(item => item is StudioBrowserFolder folder ? Rank(folder.Title) : int.MaxValue)
            .ThenBy(item => item is StudioBrowserFolder folder ? folder.Title : string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        character.Children.Clear();
        foreach (object item in ordered) character.Children.Add(item);
    }

    private static bool TryParseSpellPath(string objectPath, out string character, out string spellName)
    {
        character = null;
        spellName = null;
        if (string.IsNullOrWhiteSpace(objectPath)) return false;
        string[] segments = Split(objectPath);
        if (segments.Length < 4 ||
            !segments[0].Equals("Characters", StringComparison.OrdinalIgnoreCase) ||
            !segments[2].Equals("Spells", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        character = segments[1];
        spellName = string.Join('/', segments.Skip(3));
        return !string.IsNullOrWhiteSpace(character) && !string.IsNullOrWhiteSpace(spellName);
    }

    private static string[] Split(string path)
        => (path ?? string.Empty).Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static int IndexOf(IReadOnlyList<string> segments, string wanted)
    {
        for (int index = 0; index < segments.Count; index++)
            if (segments[index].Equals(wanted, StringComparison.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static string SkinTitle(StudioSkinItem entry)
        => entry.SkinIndex != int.MaxValue
            ? $"Skin {entry.SkinIndex}"
            : PrettySegment(Path.GetFileNameWithoutExtension(entry.BinPath));

    private static string RelativeTitle(string[] segments, int start, string fallbackPath)
    {
        if (start >= 0 && start < segments.Length)
        {
            string[] held = segments.Skip(start).ToArray();
            held[^1] = Path.GetFileNameWithoutExtension(held[^1]);
            return string.Join(" / ", held.Select(PrettySegment));
        }
        return PrettySegment(Path.GetFileNameWithoutExtension(fallbackPath));
    }

    private static bool IsCompanion(string character, string rootName)
        => character.StartsWith("PetChibi", StringComparison.OrdinalIgnoreCase) ||
           rootName.Contains("companion", StringComparison.OrdinalIgnoreCase);

    private static string PrettyCharacterName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Other";
        if (value.StartsWith("petchibi", StringComparison.OrdinalIgnoreCase) && value.Length > 8)
            return "PetChibi" + UpperFirst(value[8..]);
        return UpperFirst(value);
    }

    private static string PrettySegment(string value)
        => string.IsNullOrWhiteSpace(value) ? "Other" : UpperFirst(value.Replace('_', ' '));

    private static string UpperFirst(string value)
        => string.IsNullOrEmpty(value)
            ? value
            : char.ToUpperInvariant(value[0]) + value[1..];
}
