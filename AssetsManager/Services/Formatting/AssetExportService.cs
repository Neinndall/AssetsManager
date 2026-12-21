using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Threading;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Services.Core;
using AssetsManager.Services.Parsers;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Formatting;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Audio;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Services.Formatting
{
    /// <summary>
    /// Defines how the assets should be exported to the disk.
    /// </summary>
    public enum WadExportMode
    {
        /// <summary>
        /// Preserves the original format (raw bytes from the WAD/Chunk).
        /// </summary>
        Original,

        /// <summary>
        /// Performs smart conversions (e.g., textures to PNG, audio to MP3/OGG).
        /// </summary>
        Smart
    }

    /// <summary>
    /// Per-type target formats for a smart export (audio, texture, data, video, SVG).
    /// </summary>
    public readonly record struct ExportFormats(
        WadExportMode AudioMode,
        AudioExportFormat AudioTarget,
        ImageExportFormat Image,
        DataExportFormat Data,
        VideoExportFormat Video = VideoExportFormat.Original,
        SvgExportFormat Svg = SvgExportFormat.Original)
    {
        public static ExportFormats ExplorerSmart(AudioExportFormat? audio, VideoExportFormat video = VideoExportFormat.Original) =>
            Create(audio, ImageExportFormat.Original, DataExportFormat.Original, video, SvgExportFormat.Original);

        public static ExportFormats ExplorerSmart(AppSettings settings) =>
            Create(settings.AudioExportFormat, settings.SmartImageExportFormat, settings.SmartDataExportFormat,
                settings.VideoExportFormat, settings.SmartSvgExportFormat);

        public static ExportFormats AutoExtract(AppSettings settings) =>
            Create(settings.AutoWemExportFormat, settings.ImageExportFormat, settings.DataExportFormat,
                VideoExportFormat.Original, settings.AutoSvgExportFormat);

        private static ExportFormats Create(AudioExportFormat? audio, ImageExportFormat image,
            DataExportFormat data, VideoExportFormat video, SvgExportFormat svg) => new(
                audio.HasValue ? WadExportMode.Smart : WadExportMode.Original,
                audio.GetValueOrDefault(), image, data, video, svg);
    }

    /// <summary>
    /// Unified asset export service. EXTRACT is just EXPORT in Original mode
    /// (raw bytes, no conversion); SAVE/SMART applies per-type conversions.
    /// </summary>
    public class AssetExportService
    {
        private readonly SvgParser _svgParser;
        private readonly LogService _logService;
        private readonly WadContentProvider _wadContentProvider;
        private readonly WadNodeLoaderService _wadNodeLoaderService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly AudioBankService _audioBankService;
        private readonly AudioBankLinkerService _audioBankLinkerService;
        private readonly AudioConversionService _audioConversionService;
        private readonly ContentFormatterService _contentFormatterService;

        public AssetExportService(
            LogService logService,
            WadContentProvider wadContentProvider,
            WadNodeLoaderService wadNodeLoaderService,
            DirectoriesCreator directoriesCreator,
            AudioBankService audioBankService,
            AudioBankLinkerService audioBankLinkerService,
            AudioConversionService audioConversionService,
            ContentFormatterService contentFormatterService,
            SvgParser svgParser = null)
        {
            _svgParser = svgParser ?? new SvgParser();
            _logService = logService;
            _wadContentProvider = wadContentProvider;
            _wadNodeLoaderService = wadNodeLoaderService;
            _directoriesCreator = directoriesCreator;
            _audioBankService = audioBankService;
            _audioBankLinkerService = audioBankLinkerService;
            _audioConversionService = audioConversionService;
            _contentFormatterService = contentFormatterService;
        }

        #region Raw Export (EXTRACT)

        public async Task<int> CalculateTotalAsync(
            IEnumerable<FileSystemNodeModel> nodes,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            string currentRootPath,
            CancellationToken cancellationToken)
        {
            int count = 0;
            foreach (var node in nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (node.Type == NodeType.VirtualFile || node.Type == NodeType.RealFile || node.Type == NodeType.WemFile || node.Type == NodeType.SoundBank)
                {
                    count++;
                }
                else if (node.Type == NodeType.AudioEvent || node.Type == NodeType.VirtualDirectory || node.Type == NodeType.RealDirectory || node.Type == NodeType.WadFile)
                {
                    if ((node.Type == NodeType.VirtualDirectory || node.Type == NodeType.WadFile) &&
                        node.Children.Count == 1 && node.Children[0].Name == "Loading...")
                    {
                        var loadedChildren = await _wadNodeLoaderService.LoadChildrenAsync(node, cancellationToken);
                        node.Children.ReplaceRange(loadedChildren);
                    }
                    count += await CalculateTotalAsync(node.Children, rootNodes, currentRootPath, cancellationToken);
                }
            }
            return count;
        }

        public async Task<int> ExportNodesAsync(
            List<FileSystemNodeModel> nodes,
            string destinationPath,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            string currentRootPath,
            CancellationToken cancellationToken,
            Action<int, int, string> onProgress = null,
            Action<string> onFileSaved = null,
            bool preserveFolderStructure = true)
        {
            int totalFiles = await CalculateTotalAsync(nodes, rootNodes, currentRootPath, cancellationToken);
            onProgress?.Invoke(0, totalFiles, null);

            int processedCount = 0;
            foreach (var node in nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string nodeDestination = preserveFolderStructure
                    ? ResolveNodeDestinationDirectory(node, destinationPath)
                    : destinationPath;

                await ExportAsync(node, nodeDestination, cancellationToken,
                    (path) =>
                    {
                        processedCount++;
                        string fileName = Path.GetFileName(path);
                        onProgress?.Invoke(processedCount, totalFiles, fileName);
                        onFileSaved?.Invoke(path);
                    },
                    preserveFolderStructure);
            }

            return processedCount;
        }

        /// <summary>Raw export (EXTRACT): writes the original bytes, no conversion.</summary>
        public async Task ExportAsync(
            FileSystemNodeModel node,
            string destinationPath,
            CancellationToken cancellationToken,
            Action<string> onFileSavedCallback = null,
            bool preserveFolderStructure = true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Directory Traversal
            if (node.Type == NodeType.WadFile ||
                node.Type == NodeType.VirtualDirectory ||
                node.Type == NodeType.RealDirectory ||
                node.Type == NodeType.AudioEvent)
            {
                string currentDestinationPath;
                if (preserveFolderStructure)
                {
                    string cleanName = PathUtils.GetLogName(node.Name);
                    currentDestinationPath = Path.Combine(destinationPath, PathUtils.SanitizeName(cleanName));
                }
                else
                {
                    currentDestinationPath = destinationPath;
                }
                _directoriesCreator.CreateDirectory(currentDestinationPath);

                // Ensure children are loaded
                if (node.Children.Count == 1 && node.Children[0].Name == "Loading...")
                {
                    var loadedChildren = await _wadNodeLoaderService.LoadChildrenAsync(node, cancellationToken);
                    node.Children.ReplaceRange(loadedChildren);
                }

                foreach (var child in node.Children)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ExportAsync(child, currentDestinationPath, cancellationToken, onFileSavedCallback, preserveFolderStructure);
                }
                return;
            }

            // 2. Single Raw File Handling
            await HandleRawFileExtractionAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
        }

        private async Task HandleRawFileExtractionAsync(
            FileSystemNodeModel node,
            string destinationPath,
            CancellationToken cancellationToken,
            Action<string> onFileSavedCallback)
        {
            cancellationToken.ThrowIfCancellationRequested();

            byte[] fileBytes;
            if (node.Type == NodeType.RealFile ||
                (node.Type == NodeType.SoundBank && File.Exists(node.VirtualPath)))
                fileBytes = await File.ReadAllBytesAsync(node.VirtualPath, cancellationToken);
            else if (node.Type == NodeType.WemFile)
                fileBytes = await _wadContentProvider.GetWemFileBytesAsync(node, cancellationToken);
            else
                fileBytes = await _wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);

            if (fileBytes == null) return;

            string fileName = node.Name;
            string filePath = PathUtils.GetUniqueFilePath(destinationPath, fileName);
            await File.WriteAllBytesAsync(filePath, fileBytes, cancellationToken);
            onFileSavedCallback?.Invoke(filePath);
        }

        #endregion

        #region Smart Export (SAVE)

        public async Task<int> CalculateTotalSmartAsync(
            IEnumerable<FileSystemNodeModel> nodes,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            string currentRootPath,
            CancellationToken cancellationToken,
            WadExportMode audioMode)
        {
            if (audioMode == WadExportMode.Original)
                return await CalculateTotalAsync(nodes, rootNodes, currentRootPath, cancellationToken);

            int count = 0;
            foreach (var node in nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (node.Type == NodeType.VirtualFile || node.Type == NodeType.RealFile || node.Type == NodeType.WemFile)
                {
                    count++;
                }
                else if (node.Type == NodeType.SoundBank)
                {
                    if (!SupportedFileTypes.IsExpandableAudioBank(node.Name) || node.Children == null || node.Children.Count == 0) continue;

                    if (node.Children.Count > 1 || (node.Children.Count == 1 && node.Children[0].Name != "Loading..."))
                    {
                        count += CountSoundsInAudioTree(node.Children);
                    }
                    else
                    {
                        var linkedBank = await _audioBankLinkerService.LinkAudioBankAsync(node, rootNodes, currentRootPath);
                        if (linkedBank != null)
                        {
                            byte[] wpkData = linkedBank.WpkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.WpkNode, cancellationToken) : null;
                            byte[] audioBnkData = linkedBank.AudioBnkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.AudioBnkNode, cancellationToken) : null;
                            byte[] eventsData = linkedBank.EventsBnkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.EventsBnkNode, cancellationToken) : null;

                            List<AudioEventNode> audioTree;
                            if (linkedBank.BinData != null)
                                audioTree = _audioBankService.ParseAudioBank(wpkData, audioBnkData, eventsData, linkedBank.BinData, linkedBank.BaseName);
                            else
                                audioTree = _audioBankService.ParseGenericAudioBank(wpkData, audioBnkData, eventsData);

                            int soundsCount = 0;
                            foreach (var eventNode in audioTree)
                            {
                                if (eventNode.IsTechnicalNode) continue;
                                soundsCount += eventNode.EnumerateSounds().Count();
                            }

                            count += (soundsCount > 0) ? soundsCount : 1;
                        }
                        else count++;
                    }
                }
                else if (node.Type == NodeType.AudioEvent || node.Type == NodeType.VirtualDirectory || node.Type == NodeType.RealDirectory || node.Type == NodeType.WadFile)
                {
                    if ((node.Type == NodeType.VirtualDirectory || node.Type == NodeType.WadFile) &&
                        node.Children.Count == 1 && node.Children[0].Name == "Loading...")
                    {
                        var loadedChildren = await _wadNodeLoaderService.LoadChildrenAsync(node, cancellationToken);
                        node.Children.ReplaceRange(loadedChildren);
                    }
                    count += await CalculateTotalSmartAsync(node.Children, rootNodes, currentRootPath, cancellationToken, audioMode);
                }
            }
            return count;
        }

        private int CountSoundsInAudioTree(IEnumerable<FileSystemNodeModel> nodes)
        {
            int count = 0;
            foreach (var node in nodes)
            {
                if (node.Type == NodeType.WemFile) count++;
                else if (node.Children != null) count += CountSoundsInAudioTree(node.Children);
            }
            return count;
        }

        public async Task<int> ExportSmartNodesAsync(
            List<FileSystemNodeModel> nodes,
            string destinationPath,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            string currentRootPath,
            CancellationToken cancellationToken,
            Action<int, int, string> onProgress = null,
            Action<string> onFileSaved = null,
            ExportFormats? formats = null,
            bool preserveFolderStructure = true)
        {
            var exportFormats = formats ?? default;
            int totalFiles = await CalculateTotalSmartAsync(nodes, rootNodes, currentRootPath, cancellationToken, exportFormats.AudioMode);
            onProgress?.Invoke(0, totalFiles, null);

            int processedCount = 0;
            foreach (var node in nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string nodeDestination = preserveFolderStructure
                    ? ResolveNodeDestinationDirectory(node, destinationPath)
                    : destinationPath;

                await ExportSmartAsync(
                    node,
                    nodeDestination,
                    rootNodes,
                    currentRootPath,
                    cancellationToken,
                    (path) =>
                    {
                        processedCount++;
                        string fileName = Path.GetFileName(path);
                        onProgress?.Invoke(processedCount, totalFiles, fileName);
                        onFileSaved?.Invoke(path);
                    },
                    exportFormats,
                    preserveFolderStructure);
            }

            return processedCount;
        }

        /// <summary>
        /// Smart export (SAVE): converts per file type using the given formats.
        /// </summary>
        public async Task ExportSmartAsync(
            FileSystemNodeModel node,
            string destinationPath,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            string currentRootPath,
            CancellationToken cancellationToken,
            Action<string> onFileSavedCallback,
            ExportFormats formats,
            bool preserveFolderStructure = true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (node.Type == NodeType.WadFile || node.Type == NodeType.VirtualDirectory || node.Type == NodeType.RealDirectory)
            {
                string currentDestinationPath;
                if (preserveFolderStructure)
                {
                    string cleanName = PathUtils.GetLogName(node.Name);
                    currentDestinationPath = Path.Combine(destinationPath, PathUtils.SanitizeName(cleanName));
                }
                else
                {
                    currentDestinationPath = destinationPath;
                }
                _directoriesCreator.CreateDirectory(currentDestinationPath);

                if (node.Children.Count == 1 && node.Children[0].Name == "Loading...")
                {
                    var loadedChildren = await _wadNodeLoaderService.LoadChildrenAsync(node, cancellationToken);
                    node.Children.ReplaceRange(loadedChildren);
                }

                foreach (var child in node.Children)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ExportSmartAsync(child, currentDestinationPath, rootNodes, currentRootPath, cancellationToken, onFileSavedCallback, formats, preserveFolderStructure);
                }
                return;
            }

            if (node.Type == NodeType.AudioEvent)
            {
                if (node.IsTechnicalNode) return;
                if (formats.AudioMode == WadExportMode.Original)
                {
                    await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback, preserveFolderStructure);
                    return;
                }

                string eventPath = Path.Combine(destinationPath, PathUtils.SanitizeName(node.Name));
                _directoriesCreator.CreateDirectory(eventPath);

                async Task ExportSoundsRecursiveAsync(FileSystemNodeModel parentNode, string currentPath)
                {
                    foreach (var childNode in parentNode.Children)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (childNode.Type == NodeType.WemFile)
                        {
                            await HandleWemFileAsync(childNode, currentPath, formats.AudioTarget, cancellationToken, onFileSavedCallback);
                        }
                        else if (childNode.Type == NodeType.VirtualDirectory)
                        {
                            string subFolderPath = Path.Combine(currentPath, PathUtils.SanitizeName(childNode.Name));
                            _directoriesCreator.CreateDirectory(subFolderPath);
                            await ExportSoundsRecursiveAsync(childNode, subFolderPath);
                        }
                    }
                }

                await ExportSoundsRecursiveAsync(node, eventPath);
                return;
            }

            // Single File Smart Handling
            string extension = Path.GetExtension(node.Name).ToLowerInvariant();
            switch (extension)
            {
                case ".webm":
                    await HandleVideoFileAsync(node, destinationPath, formats.Video, cancellationToken, onFileSavedCallback);
                    break;

                case ".wpk":
                case ".bnk":
                    if (formats.AudioMode == WadExportMode.Original)
                    {
                        await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                    }
                    else if (SupportedFileTypes.IsExpandableAudioBank(node.Name) && node.Children.Count > 0)
                    {
                        await HandleAudioBankFile(node, destinationPath, rootNodes, currentRootPath, formats.AudioTarget, cancellationToken, onFileSavedCallback);
                    }
                    break;

                case ".svg" when formats.Svg == SvgExportFormat.Png:
                    var svgBytes = await ReadNodeBytesAsync(node, cancellationToken);
                    using (var bitmap = await Task.Run(() => _svgParser.LoadSvg(svgBytes), cancellationToken))
                    {
                        if (bitmap == null) throw new InvalidDataException($"Unable to render '{node.Name}' as PNG.");
                        await TextureUtils.SaveBitmapSourceAsImageAsync(bitmap, node.Name, destinationPath,
                            ImageExportFormat.Png, onFileSavedCallback, cancellationToken);
                    }
                    break;

                case ".tex":
                case ".dds":
                    await HandleTextureFile(node, destinationPath, formats.Image, cancellationToken, onFileSavedCallback);
                    break;

                case ".bin":
                case ".stringtable":
                case ".css":
                case ".troybin":
                case ".inibin":
                case ".preload":
                    await HandleDataFile(node, destinationPath, extension.TrimStart('.'), formats.Data, cancellationToken, onFileSavedCallback);
                    break;

                case ".luabin64":
                    await HandleLuaFile(node, destinationPath, formats.Data, cancellationToken, onFileSavedCallback);
                    break;

                case ".js":
                    await HandleJsFile(node, destinationPath, formats.Data, cancellationToken, onFileSavedCallback);
                    break;

                case ".wem":
                    if (formats.AudioMode == WadExportMode.Smart)
                    {
                        await HandleWemFileAsync(node, destinationPath, formats.AudioTarget, cancellationToken, onFileSavedCallback);
                    }
                    else
                    {
                        await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                    }
                    break;

                case ".ogg":
                case ".mp3":
                case ".wav":
                case ".flac":
                    if (formats.AudioMode == WadExportMode.Smart)
                    {
                        await HandleStandardAudioFileAsync(node, destinationPath, formats.AudioTarget, cancellationToken, onFileSavedCallback);
                    }
                    else
                    {
                        await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                    }
                    break;

                default:
                    // Fall back to raw export
                    await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                    break;
            }
        }

        private async Task HandleVideoFileAsync(FileSystemNodeModel node, string destinationPath, VideoExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            if (format != VideoExportFormat.Mp4)
            {
                await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                return;
            }

            var fileBytes = node.Type == NodeType.RealFile
                ? await File.ReadAllBytesAsync(node.VirtualPath, cancellationToken)
                : await _wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);
            if (fileBytes == null) throw new IOException($"Could not read video '{node.Name}'.");

            _directoriesCreator.CreateDirectory(destinationPath);
            string inputPath = Path.Combine(Path.GetTempPath(), $"AssetsManager-video-{Guid.NewGuid():N}.webm");
            string outputPath = PathUtils.GetUniqueFilePath(destinationPath, Path.ChangeExtension(node.Name, ".mp4"));
            try
            {
                await File.WriteAllBytesAsync(inputPath, fileBytes, cancellationToken);
                await WindowsVideoTranscoder.ConvertFileAsync(inputPath, outputPath, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new IOException($"Windows could not convert '{node.Name}' to MP4. The required media codec may be unavailable. Select Original in Settings to save the source WebM video. {ex.Message}", ex);
            }
            finally
            {
                try { File.Delete(inputPath); }
                catch (Exception ex) { _logService.LogWarning($"Could not remove temporary video file '{inputPath}': {ex.Message}"); }
            }
            onFileSavedCallback?.Invoke(outputPath);
        }

        internal async Task<byte[]> ReadNodeBytesAsync(FileSystemNodeModel node, CancellationToken cancellationToken)
        {
            if (node == null) return null;
            if (node.Type == NodeType.RealFile)
            {
                return !string.IsNullOrEmpty(node.VirtualPath) && File.Exists(node.VirtualPath)
                    ? await File.ReadAllBytesAsync(node.VirtualPath, cancellationToken)
                    : null;
            }

            return await _wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);
        }

        private async Task HandleTextureFile(FileSystemNodeModel node, string destinationPath, ImageExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            if (format == ImageExportFormat.Original)
            {
                await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                return;
            }

            var fileBytes = await ReadNodeBytesAsync(node, cancellationToken);
            if (fileBytes == null) return;

            using (var memoryStream = new MemoryStream(fileBytes))
            {
                using var bitmapSource = TextureUtils.LoadTexture(memoryStream, Path.GetExtension(node.Name));
                if (bitmapSource != null)
                {
                    await TextureUtils.SaveBitmapSourceAsImageAsync(bitmapSource, node.Name, destinationPath, format, onFileSavedCallback, cancellationToken);
                }
            }
        }

        private async Task HandleDataFile(FileSystemNodeModel node, string destinationPath, string type, DataExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            if (format == DataExportFormat.Original)
            {
                await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                return;
            }

            var fileBytes = await ReadNodeBytesAsync(node, cancellationToken);
            if (fileBytes == null) return;

            var formattedContent = await _contentFormatterService.GetFormattedStringAsync(type, fileBytes);
            string fileName = Path.ChangeExtension(node.Name, ".json");
            string filePath = PathUtils.GetUniqueFilePath(destinationPath, fileName);

            await File.WriteAllTextAsync(filePath, formattedContent, cancellationToken);
            onFileSavedCallback?.Invoke(filePath);
        }

        private async Task HandleJsFile(FileSystemNodeModel node, string destinationPath, DataExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            if (format == DataExportFormat.Original)
            {
                await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                return;
            }

            var fileBytes = await ReadNodeBytesAsync(node, cancellationToken);
            if (fileBytes == null) return;

            var formattedContent = await _contentFormatterService.GetFormattedStringAsync("js", fileBytes);
            string filePath = PathUtils.GetUniqueFilePath(destinationPath, node.Name);

            await File.WriteAllTextAsync(filePath, formattedContent, cancellationToken);
            onFileSavedCallback?.Invoke(filePath);
        }

        private async Task HandleLuaFile(FileSystemNodeModel node, string destinationPath, DataExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            if (format == DataExportFormat.Original)
            {
                await ExportAsync(node, destinationPath, cancellationToken, onFileSavedCallback);
                return;
            }

            var fileBytes = await ReadNodeBytesAsync(node, cancellationToken);
            if (fileBytes == null) return;

            var formattedContent = await _contentFormatterService.GetFormattedStringAsync("luabin64", fileBytes);
            string fileName = Path.ChangeExtension(node.Name, ".json");
            string filePath = PathUtils.GetUniqueFilePath(destinationPath, fileName);

            await File.WriteAllTextAsync(filePath, formattedContent, cancellationToken);
            onFileSavedCallback?.Invoke(filePath);
        }

        private async Task HandleStandardAudioFileAsync(FileSystemNodeModel node, string destinationPath, AudioExportFormat targetFormat, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            var fileBytes = await ReadNodeBytesAsync(node, cancellationToken);
            if (fileBytes == null) return;

            string currentExtension = Path.GetExtension(node.Name).ToLowerInvariant();

            if (!string.Equals(targetFormat.GetExtension(), currentExtension, StringComparison.OrdinalIgnoreCase))
            {
                byte[] convertedData = await _audioConversionService.ConvertAudioToFormatAsync(fileBytes, currentExtension, targetFormat, cancellationToken);
                if (convertedData != null)
                {
                    string extension = targetFormat.GetExtension();
                    string filePath = PathUtils.GetUniqueFilePath(destinationPath, Path.ChangeExtension(node.Name, extension));
                    await File.WriteAllBytesAsync(filePath, convertedData, cancellationToken);
                    onFileSavedCallback?.Invoke(filePath);
                    return;
                }
            }

            string fallbackPath = PathUtils.GetUniqueFilePath(destinationPath, node.Name);
            await File.WriteAllBytesAsync(fallbackPath, fileBytes, cancellationToken);
            onFileSavedCallback?.Invoke(fallbackPath);
        }

        private async Task HandleWemFileAsync(FileSystemNodeModel node, string destinationPath, AudioExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            byte[] wemData;
            if (node.Type == NodeType.WemFile)
            {
                wemData = await _wadContentProvider.GetWemFileBytesAsync(node, cancellationToken);
            }
            else if (node.Type == NodeType.RealFile)
            {
                wemData = await File.ReadAllBytesAsync(node.VirtualPath, cancellationToken);
            }
            else
            {
                wemData = await _wadContentProvider.GetVirtualFileBytesAsync(node, cancellationToken);
            }

            if (wemData == null) return;

            byte[] convertedData = await _audioConversionService.ConvertAudioToFormatAsync(wemData, ".wem", format, cancellationToken);
            if (convertedData != null)
            {
                string extension = format.GetExtension();
                string filePath = PathUtils.GetUniqueFilePath(destinationPath, Path.ChangeExtension(node.Name, extension));
                await File.WriteAllBytesAsync(filePath, convertedData, cancellationToken);
                onFileSavedCallback?.Invoke(filePath);
            }
        }

        private async Task HandleAudioBankFile(FileSystemNodeModel node, string destinationPath, ObservableRangeCollection<FileSystemNodeModel> rootNodes, string currentRootPath, AudioExportFormat format, CancellationToken cancellationToken, Action<string> onFileSavedCallback)
        {
            var linkedBank = await _audioBankLinkerService.LinkAudioBankAsync(node, rootNodes, currentRootPath);
            if (linkedBank == null) return;

            string audioBankPath = Path.Combine(destinationPath, PathUtils.SanitizeName(Path.GetFileNameWithoutExtension(node.Name)));
            _directoriesCreator.CreateDirectory(audioBankPath);

            var eventsData = linkedBank.EventsBnkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.EventsBnkNode, cancellationToken) : null;
            byte[] wpkData = linkedBank.WpkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.WpkNode, cancellationToken) : null;
            byte[] audioBnkFileData = linkedBank.AudioBnkNode != null ? await _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.AudioBnkNode, cancellationToken) : null;

            List<AudioEventNode> audioTree;
            if (linkedBank.BinData != null)
                audioTree = _audioBankService.ParseAudioBank(wpkData, audioBnkFileData, eventsData, linkedBank.BinData, linkedBank.BaseName);
            else
                audioTree = _audioBankService.ParseGenericAudioBank(wpkData, audioBnkFileData, eventsData);

            async Task ExportSoundNodeAsync(WemFileNode soundNode, string eventPath)
            {
                byte[] source = soundNode.Source switch
                {
                    AudioSourceType.Wpk => wpkData,
                    AudioSourceType.EventsBnk => eventsData,
                    _ => audioBnkFileData
                };
                byte[] wemData = source == null ? null : source.AsSpan((int)soundNode.Offset, (int)soundNode.Size).ToArray();

                if (wemData != null)
                {
                    byte[] convertedData = await _audioConversionService.ConvertAudioToFormatAsync(wemData, ".wem", format, cancellationToken);
                    if (convertedData != null)
                    {
                        string extension = format.GetExtension();
                        string filePath = PathUtils.GetUniqueFilePath(eventPath, Path.ChangeExtension(soundNode.Name, extension));
                        await File.WriteAllBytesAsync(filePath, convertedData, cancellationToken);
                        onFileSavedCallback?.Invoke(filePath);
                    }
                }
            }

            foreach (var eventNode in audioTree)
            {
                if (eventNode.IsTechnicalNode) continue;

                string eventPath = Path.Combine(audioBankPath, PathUtils.SanitizeName(eventNode.Name));
                _directoriesCreator.CreateDirectory(eventPath);

                // Export root-level sounds
                foreach (var soundNode in eventNode.Sounds)
                {
                    await ExportSoundNodeAsync(soundNode, eventPath);
                }

                var families = new Stack<(AudioContainerNode Family, string ParentPath)>();
                for (int i = eventNode.Containers.Count - 1; i >= 0; i--)
                    families.Push((eventNode.Containers[i], eventPath));
                while (families.TryPop(out var family))
                {
                    string containerPath = Path.Combine(family.ParentPath, PathUtils.SanitizeName(family.Family.Name));
                    _directoriesCreator.CreateDirectory(containerPath);
                    foreach (var soundNode in family.Family.Sounds)
                    {
                        await ExportSoundNodeAsync(soundNode, containerPath);
                    }
                    for (int i = family.Family.Containers.Count - 1; i >= 0; i--)
                        families.Push((family.Family.Containers[i], containerPath));
                }
            }
        }

        #endregion

        #region Hierarchy and Destination Resolution

        /// <summary>
        /// Detects whether the node belongs to a WAD container and returns the container WAD name
        /// and the relative path of the node within the WAD (omitting UI grouping folders).
        /// </summary>
        public (string WadContainerName, string RelativePathInWad)? GetWadHierarchy(FileSystemNodeModel node)
        {
            if (node == null) return null;

            if (node.Type == NodeType.WadFile)
            {
                string wadName = PathUtils.SanitizeName(PathUtils.GetLogName(node.Name));
                return (wadName, string.Empty);
            }

            FileSystemNodeModel wadAncestor = null;
            var segments = new List<string>();

            for (var cur = node; cur != null; cur = cur.Parent)
            {
                if (cur.Type == NodeType.WadFile)
                {
                    wadAncestor = cur;
                    break;
                }

                if (!cur.IsGroupingFolder)
                {
                    segments.Add(cur.Name);
                }
            }

            string containerWadName = null;
            if (wadAncestor != null)
            {
                containerWadName = PathUtils.SanitizeName(PathUtils.GetLogName(wadAncestor.Name));
            }
            else if (!string.IsNullOrEmpty(node.SourceWadPath))
            {
                containerWadName = PathUtils.SanitizeName(PathUtils.GetLogName(Path.GetFileName(node.SourceWadPath)));
            }

            if (string.IsNullOrEmpty(containerWadName))
            {
                return null;
            }

            string relPath;
            if (wadAncestor != null && segments.Count > 0)
            {
                segments.Reverse();
                relPath = string.Join("/", segments);
            }
            else if (!string.IsNullOrEmpty(node.VirtualPath))
            {
                relPath = node.VirtualPath.Replace('\\', '/').TrimStart('/');
                int firstSlash = relPath.IndexOf('/');
                if (firstSlash > 0)
                {
                    string firstPart = relPath.Substring(0, firstSlash);
                    if (firstPart is "New" or "Modified" or "Renamed" or "Removed" or "Dependency")
                    {
                        relPath = relPath.Substring(firstSlash + 1);
                    }
                }
            }
            else
            {
                relPath = node.Name;
            }

            return (containerWadName, relPath);
        }

        /// <summary>
        /// Resolves the parent destination directory where this node should be exported or saved,
        /// ensuring that WAD containers and their virtual relative paths are preserved on disk.
        /// </summary>
        public string ResolveNodeDestinationDirectory(FileSystemNodeModel node, string baseDestinationPath)
        {
            var wadInfo = GetWadHierarchy(node);
            if (wadInfo == null)
            {
                return baseDestinationPath;
            }

            var (wadContainerName, relPath) = wadInfo.Value;
            if (string.IsNullOrEmpty(relPath))
            {
                return baseDestinationPath;
            }

            string normalizedRelPath = relPath.Replace('/', Path.DirectorySeparatorChar);
            string parentRelPath = Path.GetDirectoryName(normalizedRelPath);
            string resolvedDir;
            if (string.IsNullOrEmpty(parentRelPath))
            {
                resolvedDir = Path.Combine(baseDestinationPath, wadContainerName);
            }
            else
            {
                resolvedDir = Path.Combine(baseDestinationPath, wadContainerName, parentRelPath);
            }

            _directoriesCreator.CreateDirectory(resolvedDir);
            return resolvedDir;
        }

        /// <summary>
        /// Gets the expected on-disk target path for a node after extraction/save, useful for logging
        /// and opening the folder directly in the system file explorer.
        /// </summary>
        public string GetNodeTargetPath(FileSystemNodeModel node, string baseDestinationPath)
        {
            var wadInfo = GetWadHierarchy(node);
            if (wadInfo == null)
            {
                string cleanName = PathUtils.GetLogName(node.Name);
                return Path.Combine(baseDestinationPath, PathUtils.SanitizeName(cleanName));
            }

            var (wadContainerName, relPath) = wadInfo.Value;
            if (string.IsNullOrEmpty(relPath))
            {
                return Path.Combine(baseDestinationPath, wadContainerName);
            }

            return Path.Combine(baseDestinationPath, wadContainerName, relPath.Replace('/', Path.DirectorySeparatorChar));
        }

        #endregion
    }
}
