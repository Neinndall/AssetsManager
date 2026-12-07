using System;
using Avalonia.Media;
using Material.Icons;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Resolves color-coded Material icons for Explorer tree nodes, favorites, pinned tabs, and grid items.
    /// </summary>
    public static class NodeIconResolver
    {
        private static readonly IBrush FolderGold = new SolidColorBrush(Color.Parse("#E8B84B"));
        private static readonly IBrush WadGold = new SolidColorBrush(Color.Parse("#E8C468"));
        private static readonly IBrush ImageEmerald = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush AudioViolet = new SolidColorBrush(Color.Parse("#A78BFA"));
        private static readonly IBrush VideoRose = new SolidColorBrush(Color.Parse("#FB7185"));
        private static readonly IBrush MeshCyan = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush CodeAmber = new SolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush TextBlue = new SolidColorBrush(Color.Parse("#60A5FA"));
        private static readonly IBrush MutedSlate = new SolidColorBrush(Color.Parse("#94A3B8"));

        public static (MaterialIconKind Kind, IBrush Color) Resolve(FileSystemNodeModel node)
        {
            if (node == null) return (MaterialIconKind.FileOutline, MutedSlate);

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
