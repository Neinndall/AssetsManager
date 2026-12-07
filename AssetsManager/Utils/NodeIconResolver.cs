using System;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Material.Icons;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Resolves color-coded Material icons and semantic diff-status brushes for Explorer tree nodes, favorites, pinned tabs, and grid items.
    /// </summary>
    public static class NodeIconResolver
    {
        private static readonly IBrush FolderGold = new ImmutableSolidColorBrush(Color.Parse("#E8B84B"));
        private static readonly IBrush WadGold = new ImmutableSolidColorBrush(Color.Parse("#E8C468"));
        private static readonly IBrush ImageEmerald = new ImmutableSolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush AudioViolet = new ImmutableSolidColorBrush(Color.Parse("#A78BFA"));
        private static readonly IBrush VideoRose = new ImmutableSolidColorBrush(Color.Parse("#FB7185"));
        private static readonly IBrush MeshCyan = new ImmutableSolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush CodeAmber = new ImmutableSolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush TextBlue = new ImmutableSolidColorBrush(Color.Parse("#60A5FA"));
        private static readonly IBrush MutedSlate = new ImmutableSolidColorBrush(Color.Parse("#94A3B8"));
        private static readonly IBrush DefaultText = new ImmutableSolidColorBrush(Color.Parse("#E2E8F0"));

        // Semantic DiffStatus brushes (thread-safe ImmutableSolidColorBrush)
        private static readonly IBrush StatusNewFg = new ImmutableSolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush StatusModifiedFg = new ImmutableSolidColorBrush(Color.Parse("#60A5FA"));
        private static readonly IBrush StatusRemovedFg = new ImmutableSolidColorBrush(Color.Parse("#F87171"));
        private static readonly IBrush StatusRenamedFg = new ImmutableSolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush StatusDependencyFg = new ImmutableSolidColorBrush(Color.Parse("#2DD4BF"));

        private static readonly IBrush StatusNewBg = new ImmutableSolidColorBrush(Color.Parse("#2234D399"));
        private static readonly IBrush StatusModifiedBg = new ImmutableSolidColorBrush(Color.Parse("#2260A5FA"));
        private static readonly IBrush StatusRemovedBg = new ImmutableSolidColorBrush(Color.Parse("#22F87171"));
        private static readonly IBrush StatusRenamedBg = new ImmutableSolidColorBrush(Color.Parse("#22FBBF24"));
        private static readonly IBrush StatusDependencyBg = new ImmutableSolidColorBrush(Color.Parse("#222DD4BF"));

        public static (MaterialIconKind Kind, IBrush Color) Resolve(FileSystemNodeModel node)
        {
            if (node == null) return (MaterialIconKind.FileOutline, MutedSlate);

            if (node.IsGroupingFolder)
            {
                var folderKind = node.IsExpanded ? MaterialIconKind.FolderOpen : MaterialIconKind.Folder;
                return (folderKind, ResolveStatusForeground(node.Status, FolderGold));
            }

            return node.Type switch
            {
                NodeType.RealDirectory or NodeType.VirtualDirectory =>
                    (node.IsExpanded ? MaterialIconKind.FolderOpen : MaterialIconKind.Folder, FolderGold),
                NodeType.WadFile => (MaterialIconKind.PackageVariantClosed, WadGold),
                NodeType.SoundBank => (MaterialIconKind.MusicBoxMultipleOutline, AudioViolet),
                NodeType.AudioEvent => (MaterialIconKind.VolumeHigh, AudioViolet),
                NodeType.WemFile => (MaterialIconKind.MusicNote, AudioViolet),
                _ => ResolveByExtension(node.Extension)
            };
        }

        public static IBrush ResolveNodeNameBrush(FileSystemNodeModel node)
        {
            if (node == null || node.Status == DiffStatus.Unchanged) return DefaultText;
            return ResolveStatusForeground(node.Status, DefaultText);
        }

        public static IBrush ResolveStatusForeground(DiffStatus status, IBrush fallback = null) => status switch
        {
            DiffStatus.New => StatusNewFg,
            DiffStatus.Modified => StatusModifiedFg,
            DiffStatus.Removed => StatusRemovedFg,
            DiffStatus.Renamed => StatusRenamedFg,
            DiffStatus.Dependency => StatusDependencyFg,
            _ => fallback ?? DefaultText
        };

        public static IBrush ResolveStatusBadgeBackground(DiffStatus status) => status switch
        {
            DiffStatus.New => StatusNewBg,
            DiffStatus.Modified => StatusModifiedBg,
            DiffStatus.Removed => StatusRemovedBg,
            DiffStatus.Renamed => StatusRenamedBg,
            DiffStatus.Dependency => StatusDependencyBg,
            _ => Brushes.Transparent
        };

        public static string ResolveStatusBadgeText(DiffStatus status) => status switch
        {
            DiffStatus.New => "NEW",
            DiffStatus.Modified => "MOD",
            DiffStatus.Removed => "DEL",
            DiffStatus.Renamed => "REN",
            DiffStatus.Dependency => "DEP",
            _ => string.Empty
        };

        public static (MaterialIconKind Kind, IBrush Color) ResolveByExtension(string extension)
        {
            string ext = (extension ?? string.Empty).ToLowerInvariant();
            return ext switch
            {
                ".tex" or ".dds" or ".png" or ".jpg" or ".jpeg" or ".tga" or ".bmp" or ".webp" =>
                    (MaterialIconKind.ImageOutline, ImageEmerald),
                ".svg" =>
                    (MaterialIconKind.VectorSquare, ImageEmerald),
                ".wem" or ".ogg" or ".wav" or ".mp3" or ".flac" =>
                    (MaterialIconKind.MusicNote, AudioViolet),
                ".bnk" or ".wpk" =>
                    (MaterialIconKind.MusicBoxMultipleOutline, AudioViolet),
                ".webm" or ".mp4" =>
                    (MaterialIconKind.MovieOutline, VideoRose),
                ".skn" or ".skl" or ".anm" or ".scb" or ".sco" or ".mapgeo" or ".wgeo" or ".mproj" =>
                    (MaterialIconKind.CubeOutline, MeshCyan),
                ".bin" or ".troybin" or ".inibin" =>
                    (MaterialIconKind.CodeBraces, CodeAmber),
                ".json" =>
                    (MaterialIconKind.CodeJson, CodeAmber),
                ".js" or ".ts" or ".css" or ".html" or ".xml" or ".lua" or ".luabin64" =>
                    (MaterialIconKind.FileCodeOutline, TextBlue),
                ".stringtable" or ".preload" or ".txt" or ".cfg" or ".ini" or ".md" =>
                    (MaterialIconKind.FileDocumentOutline, TextBlue),
                ".wad" or ".client" =>
                    (MaterialIconKind.PackageVariantClosed, WadGold),
                _ => (MaterialIconKind.FileOutline, MutedSlate)
            };
        }
    }
}
