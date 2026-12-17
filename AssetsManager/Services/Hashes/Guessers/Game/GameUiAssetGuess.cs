using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Core.Meta;
using LeagueToolkit.Core.Meta.Properties;
using LeagueToolkit.Hashing;

namespace AssetsManager.Services.Hashes.Guessers.Game;

internal sealed partial class GameHashGuesser
{
    private void GuessUiSceneBinPath(HashGuessEngine engine, BinTree tree, string wad, ulong chunk,
        CancellationToken cancellationToken)
    {
        if (!engine.UnknownHashes.Contains(chunk)) return;
        string[] prefixes = null;
        var checkedRoots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var obj in tree.Objects.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = obj.Properties.GetValueOrDefault(Fnv1a.HashLower("name")) switch
            {
                BinTreeString text => text.Value,
                BinTreeHash hash => _resolveBinHash?.Invoke(hash.Value),
                _ => null
            };
            name ??= _resolveBinHash?.Invoke(obj.PathHash);
            name = name?.Replace('\\', '/').Trim('/').ToLowerInvariant();
            if (string.IsNullOrEmpty(name)) continue;

            // Root entry paths often mirror their owning .bin path or its parent directory, with or without data/.
            if (name.Contains('/'))
            {
                string current = name;
                for (int depth = 0; depth < 3 && current.Length > 0; depth++)
                {
                    if (checkedRoots.Add(current))
                    {
                        if (engine.CheckNormalizedParts(current, ".bin", "", HashGuessStrategy.BinEntry,
                            wad, chunk, expectedHash: chunk)) return;
                        if (!current.StartsWith("data/", StringComparison.Ordinal) &&
                            engine.CheckNormalizedParts("data/", current, ".bin", HashGuessStrategy.BinEntry,
                                wad, chunk, expectedHash: chunk)) return;
                    }
                    int parentSlash = current.LastIndexOf('/');
                    if (parentSlash <= 0) break;
                    current = current[..parentSlash];
                }
            }

            if (!name.StartsWith("clientstates/", StringComparison.Ordinal)) continue;
            string leaf = name[(name.LastIndexOf('/') + 1)..];
            if (leaf.Length < 3 || !leaf.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) continue;
            prefixes ??= Corpus.GetOrCreate("ui-scene-bin-namespaces", paths => paths
                .Where(path => !path.Contains('/') && Regex.IsMatch(path, @"^[a-z0-9_-]+\.[a-z0-9_.-]+\.bin$",
                    RegexOptions.CultureInvariant))
                .Select(path => path[..(path.IndexOf('.') + 1)]).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal).ToArray());
            foreach (string prefix in prefixes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (engine.CheckNormalizedParts(prefix, leaf, ".bin", HashGuessStrategy.BinEntry,
                    wad, chunk, expectedHash: chunk)) return;
            }
        }
    }

    private static void GuessModeUiTextures(HashGuessEngine engine, BinTree tree, string sourcePath,
        IEnumerable<string> paths, string wad, ulong chunk, CancellationToken token)
    {
        if (engine.RemainingUnknownCount == 0 ||
            !sourcePath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) return;
        string mode = GetBasename(sourcePath)[..^4].ToLowerInvariant();
        if (mode.Length == 0) return;
        string labelPrefix = mode + "_";
        var entries = new List<(uint Type, uint Field, ulong Target, string[] Labels)>();
        var pendingFields = new HashSet<(uint Type, uint Field)>();
        foreach (var obj in tree.Objects.Values)
        {
            token.ThrowIfCancellationRequested();
            foreach (var link in obj.Properties.Values.OfType<BinTreeWadChunkLink>())
            {
                if (engine.UnknownHashes.Contains(link.Value)) pendingFields.Add((obj.ClassHash, link.NameHash));
            }
        }
        if (pendingFields.Count == 0) return;

        // A mode may introduce a UI folder before the catalog contains any paths under it.
        // Related textures in the same BIN carry the role immediately before the theme name.
        var roles = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (!path.EndsWith(".tex", StringComparison.Ordinal)) continue;
            string file = GetBasename(path);
            if (!file.StartsWith(labelPrefix, StringComparison.Ordinal)) continue;
            string[] parts = file[..^4].Split('_');
            for (int i = 1; i + 1 < parts.Length; i++)
            {
                string role = parts[i];
                if (role.Length is < 3 or > 32 || !role.All(char.IsAsciiLetter)) continue;
                if (!roles.TryGetValue(parts[i + 1], out var set))
                    roles[parts[i + 1]] = set = new(StringComparer.Ordinal);
                set.Add(role);
            }
        }
        if (roles.Count == 0) return;

        foreach (var obj in tree.Objects.Values)
        {
            token.ThrowIfCancellationRequested();
            foreach (var link in obj.Properties.Values.OfType<BinTreeWadChunkLink>())
            {
                if (!pendingFields.Contains((obj.ClassHash, link.NameHash))) continue;
                foreach (var prop in obj.Properties.Values.SelectMany(EnumerateAllProperties))
                {
                    token.ThrowIfCancellationRequested();
                    if (prop is not BinTreeString text || text.Value.Length > 128 ||
                        !text.Value.StartsWith(labelPrefix, StringComparison.OrdinalIgnoreCase) ||
                        !text.Value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) continue;
                    entries.Add((obj.ClassHash, link.NameHash, link.Value,
                        text.Value[labelPrefix.Length..].ToLowerInvariant().Split('_')));
                }
            }
        }

        var templates = new HashSet<(uint Type, uint Field, int Position, string Prefix)>();
        var tested = new HashSet<(ulong, string, string)>();
        foreach (var entry in entries)
        for (int i = 0; i < entry.Labels.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            string label = entry.Labels[i];
            if (!roles.TryGetValue(label, out var names)) continue;
            foreach (string role in names)
            {
                string prefix = $"assets/ux/{mode}/{role}/{role}_";
                if (!tested.Add((entry.Target, prefix, label))) continue;
                bool confirmed = engine.UnknownHashes.Contains(entry.Target)
                    ? engine.CheckNormalizedParts(prefix, label, ".tex", HashGuessStrategy.BinEntry,
                        wad, chunk, expectedHash: entry.Target)
                    : XxHash64Ext.Hash(prefix + label + ".tex") == entry.Target;
                if (confirmed) templates.Add((entry.Type, entry.Field, i, prefix));
            }
        }

        // Permit spelling and version differences only after an exact sibling proves the template.
        tested.Clear();
        foreach (var entry in entries)
        foreach (var template in templates)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Type != template.Type || entry.Field != template.Field ||
                template.Position >= entry.Labels.Length || !engine.UnknownHashes.Contains(entry.Target)) continue;
            string label = entry.Labels[template.Position];
            if (label.Length is < 2 or > 40 || !tested.Add((entry.Target, template.Prefix, label))) continue;
            CheckModeLabelVariants(engine, template.Prefix, label, entry.Target, wad, chunk, token);
        }
    }

    private static void CheckModeLabelVariants(HashGuessEngine engine, string prefix, string label, ulong target,
        string wad, ulong chunk, CancellationToken token)
    {
        if (engine.CheckNormalizedParts(prefix, label, ".tex", HashGuessStrategy.BinEntry,
            wad, chunk, expectedHash: target)) return;
        Span<char> buffer = stackalloc char[label.Length + 1];
        label.AsSpan().CopyTo(buffer);
        for (int i = label.Length; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            bool append = i == label.Length;
            foreach (char c in append ? "0123456789" : "abcdefghijklmnopqrstuvwxyz")
            {
                if (!append && c == label[i]) continue;
                buffer[i] = c;
                if (engine.CheckNormalizedParts(prefix, append ? buffer : buffer[..^1], ".tex",
                    HashGuessStrategy.BinEntry, wad, chunk, expectedHash: target)) return;
            }
            if (!append) buffer[i] = label[i];
        }
    }

    private void GuessUiAssetPaths(HashGuessEngine engine, string sourcePath, string wad, ulong chunk,
        CancellationToken cancellationToken, Func<BinTree> treeFactory)
    {
        if (!sourcePath.Contains("narrativebarks", StringComparison.OrdinalIgnoreCase) &&
            !sourcePath.Contains("pingradial", StringComparison.OrdinalIgnoreCase)) return;
        Match mode = Regex.Match(sourcePath.Replace('\\', '/'),
            @"^clientstates/gameplay/ux/lol/([^/]+)/([^/]+)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!mode.Success) return;
        string modeName = mode.Groups[1].Value.ToLowerInvariant();
        bool portraits = mode.Groups[2].Value.EndsWith("narrativebarks", StringComparison.OrdinalIgnoreCase);
        if (!portraits && !mode.Groups[2].Value.Equals(modeName + "pingradial", StringComparison.OrdinalIgnoreCase)) return;
        string prefix = portraits ? $"assets/ux/narrativebarks/{modeName}/portrait_" : $"assets/ux/{modeName}/hud/{modeName}_ping_";
        const string labelPrefix = "championsplash_";
        string[] themes = null;
        foreach (var obj in treeFactory().Objects.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (obj.ClassHash != Fnv1a.HashLower("UiElementIconData") ||
                obj.Properties.GetValueOrDefault(Fnv1a.HashLower("TextureData")) is not BinTreeStruct texture ||
                texture.Properties.GetValueOrDefault(Fnv1a.HashLower("TextureName")) is not BinTreeWadChunkLink link ||
                !engine.UnknownHashes.Contains(link.Value)) continue;

            string name = obj.Properties.GetValueOrDefault(Fnv1a.HashLower("name")) switch
            {
                BinTreeString text => text.Value,
                BinTreeHash hash => _resolveBinHash?.Invoke(hash.Value),
                _ => null
            };
            name ??= _resolveBinHash?.Invoke(obj.PathHash);
            string label = GetBasename(name?.Replace('\\', '/') ?? "").ToLowerInvariant();
            if (!portraits)
            {
                string file = label switch
                {
                    "background" => "wheel_default.png",
                    "center_bg" => "wheel_center_default.png",
                    _ => null
                };
                Match segment = Regex.Match(label, @"^([1-8])[nesw]+_buttonhover$", RegexOptions.CultureInvariant);
                if (segment.Success) file = $"wheel_highlight_0{segment.Groups[1].Value}.png";
                if (file != null)
                    engine.CheckNormalizedParts(prefix, file, "", HashGuessStrategy.AtlasReference,
                        wad, chunk, expectedHash: link.Value);
                continue;
            }
            int separator = label.LastIndexOf('_');
            if (!label.StartsWith(labelPrefix, StringComparison.Ordinal) || separator <= labelPrefix.Length) continue;
            string character = label[(separator + 1)..], declaredTheme = label[labelPrefix.Length..separator];
            if (character.Length == 0 || !character.All(char.IsAsciiLetterOrDigit)) continue;

            // Display labels can retain a longer champion name than its asset directory.
            var aliases = GetCharacters().Where(value => value.Length >= 3 && character.StartsWith(value, StringComparison.Ordinal))
                .Append(character).Distinct(StringComparer.Ordinal);
            foreach (string alias in aliases)
            {
                string suffix = $"_{alias}.png";
                if (engine.CheckNormalizedParts(prefix, declaredTheme, suffix, HashGuessStrategy.AtlasReference,
                    wad, chunk, expectedHash: link.Value)) break;
                // Worlds display labels also cover cosplay art, which uses a separate theme name.
                if (declaredTheme == "worlds" && engine.CheckNormalizedParts(prefix, "cosplayer", suffix,
                    HashGuessStrategy.AtlasReference, wad, chunk, expectedHash: link.Value)) break;

                // Theme labels can differ from the art names; derive alternatives from existing filenames.
                themes ??= Corpus.GetOrCreate("ui-portrait-theme-prefixes", paths =>
                    HashGuessEngine.BuildBasenameWordlist(paths, 2, 48)
                        .Where(word => char.IsAsciiLetter(word[0]) && word.All(char.IsAsciiLetterOrDigit))
                        .SelectMany(word => Enumerable.Range(2, Math.Min(word.Length, 32) - 1).Reverse().Select(length => word[..length]))
                        .Distinct(StringComparer.Ordinal).ToArray());
                foreach (string theme in themes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (engine.CheckNormalizedParts(prefix, theme, suffix, HashGuessStrategy.AtlasReference,
                        wad, chunk, expectedHash: link.Value)) break;
                }
                if (!engine.UnknownHashes.Contains(link.Value)) break;
            }
        }
    }
}
