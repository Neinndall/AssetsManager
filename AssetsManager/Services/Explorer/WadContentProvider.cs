using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using LeagueToolkit.Core.Renderer;
using LeagueToolkit.Core.Wad;
using AssetsManager.Services.Parsers;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Wad;
using ZstdSharp;

namespace AssetsManager.Services.Explorer
{
    public class WadContentProvider
    {
        private readonly LogService _logService;
        private readonly WadNodeLoaderService _wadNodeLoaderService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly SvgParser _svgParser;

        public WadContentProvider(
            LogService logService, 
            WadNodeLoaderService wadNodeLoaderService, 
            DirectoriesCreator directoriesCreator,
            SvgParser svgParser)
        {
            _logService = logService;
            _wadNodeLoaderService = wadNodeLoaderService;
            _directoriesCreator = directoriesCreator;
            _svgParser = svgParser;
        }

        /// <summary>
        /// Searches for a specific virtual path within all WAD files in a directory using direct hash comparison.
        /// No dependency on HashResolverService.
        /// </summary>
        public async Task<FileSystemNodeModel> FindNodeByVirtualPathAsync(string virtualPath, string gameDataPath)
        {
            if (string.IsNullOrWhiteSpace(virtualPath))
            {
                return null;
            }

            string normalizedPath = PathUtils.NormalizePath(virtualPath);
            var nodes = await FindNodesByVirtualPathsAsync(new[] { normalizedPath }, gameDataPath);
            return nodes.TryGetValue(normalizedPath, out var node) ? node : null;
        }

        public async Task<IReadOnlyDictionary<string, FileSystemNodeModel>> FindNodesByVirtualPathsAsync(
            IEnumerable<string> virtualPaths,
            string gameDataPath,
            CancellationToken cancellationToken = default)
        {
            if (virtualPaths == null || string.IsNullOrWhiteSpace(gameDataPath) || !Directory.Exists(gameDataPath))
            {
                return new Dictionary<string, FileSystemNodeModel>(StringComparer.OrdinalIgnoreCase);
            }

            return await Task.Run(() =>
            {
                var requestedPaths = virtualPaths
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(PathUtils.NormalizePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var results = new Dictionary<string, FileSystemNodeModel>(StringComparer.OrdinalIgnoreCase);
                if (requestedPaths.Count == 0)
                {
                    return (IReadOnlyDictionary<string, FileSystemNodeModel>)results;
                }

                var pathsByHash = requestedPaths
                    .GroupBy(path => LeagueToolkit.Hashing.XxHash64Ext.Hash(path))
                    .ToDictionary(group => group.Key, group => group.ToList());
                var unresolvedHashes = new HashSet<ulong>(pathsByHash.Keys);
                var resolvedHashes = new List<ulong>();
                var seenWads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var wadPath in Directory.EnumerateFiles(gameDataPath, "*.wad", SearchOption.AllDirectories)
                    .Concat(Directory.EnumerateFiles(gameDataPath, "*.wad.client", SearchOption.AllDirectories)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenWads.Add(wadPath))
                    {
                        continue;
                    }

                    try
                    {
                        using var wadFile = new WadFile(wadPath);
                        resolvedHashes.Clear();

                        foreach (var hash in unresolvedHashes)
                        {
                            if (!wadFile.Chunks.TryGetValue(hash, out var chunk))
                            {
                                continue;
                            }

                            foreach (var normalizedPath in pathsByHash[hash])
                            {
                                results[normalizedPath] = new FileSystemNodeModel(Path.GetFileName(normalizedPath), false, normalizedPath, wadPath)
                                {
                                    SourceChunkPathHash = chunk.PathHash,
                                    SourceWadPath = wadPath,
                                    Type = NodeType.VirtualFile
                                };
                            }

                            resolvedHashes.Add(hash);
                        }

                        foreach (var hash in resolvedHashes)
                        {
                            unresolvedHashes.Remove(hash);
                        }

                        if (unresolvedHashes.Count == 0)
                        {
                            return (IReadOnlyDictionary<string, FileSystemNodeModel>)results;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logService.LogWarning($"Error processing WAD file {wadPath}: {ex.Message}");
                    }
                }

                return (IReadOnlyDictionary<string, FileSystemNodeModel>)results;
            }, cancellationToken);
        }

        /// <summary>
        /// Searches WAD files for a set of already-authored path hashes in one pass.
        /// This is used when a BIN stores a WadChunkLink whose original virtual path is unknown.
        /// </summary>
        public async Task<IReadOnlyDictionary<ulong, FileSystemNodeModel>> FindNodesByPathHashesAsync(
            IEnumerable<ulong> pathHashes,
            string gameDataPath,
            CancellationToken cancellationToken = default)
        {
            if (pathHashes == null || string.IsNullOrWhiteSpace(gameDataPath) || !Directory.Exists(gameDataPath))
                return new Dictionary<ulong, FileSystemNodeModel>();

            return await Task.Run(() =>
            {
                var unresolved = pathHashes
                    .Where(hash => hash != 0)
                    .Distinct()
                    .ToHashSet();
                var results = new Dictionary<ulong, FileSystemNodeModel>();
                if (unresolved.Count == 0)
                    return (IReadOnlyDictionary<ulong, FileSystemNodeModel>)results;

                var resolved = new List<ulong>();
                var seenWads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string wadPath in Directory.EnumerateFiles(gameDataPath, "*.wad", SearchOption.AllDirectories)
                    .Concat(Directory.EnumerateFiles(gameDataPath, "*.wad.client", SearchOption.AllDirectories)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenWads.Add(wadPath))
                        continue;

                    try
                    {
                        using var wadFile = new WadFile(wadPath);
                        resolved.Clear();
                        foreach (ulong hash in unresolved)
                        {
                            if (!wadFile.Chunks.TryGetValue(hash, out WadChunk chunk))
                                continue;

                            string virtualName = $"{hash:x16}";
                            results[hash] = new FileSystemNodeModel(virtualName, false, virtualName, wadPath)
                            {
                                SourceChunkPathHash = chunk.PathHash,
                                SourceWadPath = wadPath,
                                Type = NodeType.VirtualFile
                            };
                            resolved.Add(hash);
                        }

                        foreach (ulong hash in resolved)
                            unresolved.Remove(hash);
                        if (unresolved.Count == 0)
                            break;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logService.LogWarning($"Error processing WAD file {wadPath}: {ex.Message}");
                    }
                }

                return (IReadOnlyDictionary<ulong, FileSystemNodeModel>)results;
            }, cancellationToken);
        }

        private async Task<byte[]> ReadAndDecompressBackupChunkAsync(
            string chunkPath,
            WadChunkCompression? compressionType,
            int? uncompressedSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] compressedData = await File.ReadAllBytesAsync(chunkPath, cancellationToken);
            WadChunkCompression compression = compressionType ?? WadChunkCompression.None;
            if (compression == WadChunkCompression.ZstdChunked
                || (compression == WadChunkCompression.Zstd && !uncompressedSize.HasValue))
            {
                return await Task.Run(
                    () =>
                    {
                        using var decompressor = new Decompressor();
                        return decompressor.Unwrap(compressedData).ToArray();
                    },
                    cancellationToken);
            }

            int expectedSize = uncompressedSize
                ?? (compression == WadChunkCompression.None
                    ? compressedData.Length
                    : throw new InvalidDataException($"Archived {compression} chunk does not declare its uncompressed size."));

            return await Task.Run(
                () =>
                {
                    using var decompressor = new WadChunkDecompressor();
                    using var decompressedData = decompressor.Decompress(
                        compressedData,
                        compression,
                        expectedSize);
                    return decompressedData.Span.ToArray();
                },
                cancellationToken);
        }

        // Obtiene los bytes descomprimidos de un chunk guardado en el backup.
        public async Task<byte[]> GetBackupChunkBytesAsync(
            string backupRoot,
            string sourceWad,
            ulong hash,
            WadChunkCompression? compressionType,
            bool isOld,
            CancellationToken cancellationToken = default,
            ulong? uncompressedSize = null)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(backupRoot) || hash == 0) return null;

                string chunkDir = isOld ? "old" : "new";
                string chunkPath = Path.Combine(backupRoot, "wad_chunks", chunkDir, sourceWad ?? string.Empty, $"{hash:X16}.chunk");
                if (!File.Exists(chunkPath)) return null;

                int? effectiveUncompressedSize = ToInt32Size(uncompressedSize);
                return await ReadAndDecompressBackupChunkAsync(
                    chunkPath,
                    compressionType ?? WadChunkCompression.None,
                    effectiveUncompressedSize,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logService.LogError(ex,
                    $"Failed to get backup chunk bytes. Side={(isOld ? "OLD" : "NEW")}, WAD='{sourceWad}', Hash={hash:X16}, Compression={compressionType?.ToString() ?? "None"}, UncompressedSize={uncompressedSize?.ToString() ?? "unknown"}");
                return null;
            }
        }

        // Obtiene los bytes descomprimidos de un fichero virtual sin guardarlo, para usar en previsualizaciones.
        public async Task<byte[]> GetVirtualFileBytesAsync(FileSystemNodeModel fileNode, CancellationToken cancellationToken = default)
        {
            try
            {
                if (!string.IsNullOrEmpty(fileNode.BackupChunkPath))
                {
                    _logService.LogDebug($"[DATA DIRECTION] Loading from BACKUP directory: 'wad_chunks/{ (fileNode.BackupChunkPath.Contains("old") ? "old" : "new") }'");
                    bool useOld = fileNode.BackupChunkPath.Contains(Path.Combine("wad_chunks", "old"));
                    var diff = fileNode.ChunkDiff;
                    var compressionType = useOld ? diff.OldCompressionType : diff.NewCompressionType;
                    ulong? uncompressedSize = useOld ? diff.OldUncompressedSize : diff.NewUncompressedSize;
                    return await GetBackupChunkBytesAsync(
                        GetBackupRoot(fileNode.BackupChunkPath), diff.SourceWadFile,
                        useOld ? diff.OldPathHash : diff.NewPathHash, compressionType, useOld,
                        cancellationToken, uncompressedSize);
                }

                _logService.LogDebug($"[DATA DIRECTION] Loading from LOCAL installation: '{Path.GetDirectoryName(fileNode.SourceWadPath)}'");
                // MODO LIVE: Delegamos en el método unificado
                return await DecompressChunkByHashAsync(fileNode.SourceWadPath, fileNode.SourceChunkPathHash, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logService.LogError(ex, $"Failed to get bytes for virtual file: {fileNode.VirtualPath}");
                return null;
            }
        }

        // Obtiene los bytes de un lado específico (Old o New) de un diff, gestionando tanto WADs como Backups.
        public async Task<byte[]> GetDiffSideBytesAsync(
            SerializableChunkDiff diff,
            string lolPath,
            bool isOld,
            CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!string.IsNullOrEmpty(diff.BackupChunkPath))
                {
                    // MODO BACKUP: Delegamos en el método centralizado
                    string root = GetBackupRoot(diff.BackupChunkPath);
                    ulong hash = isOld ? diff.OldPathHash : diff.NewPathHash;
                    var compressionType = isOld ? diff.OldCompressionType : diff.NewCompressionType;
                    ulong? uncompressedSize = isOld ? diff.OldUncompressedSize : diff.NewUncompressedSize;

                    return await GetBackupChunkBytesAsync(
                        root, diff.SourceWadFile, hash, compressionType, isOld,
                        cancellationToken, uncompressedSize);
                }

                // MODO LIVE
                if (!string.IsNullOrEmpty(lolPath))
                {
                    string wadPath = PathUtils.ResolveWadPath(lolPath, diff.SourceWadFile);
                    ulong hash = isOld ? diff.OldPathHash : diff.NewPathHash;
                    
                    if (hash != 0)
                    {
                        return await DecompressChunkByHashAsync(wadPath, hash, cancellationToken);
                    }
                }

                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logService.LogError(ex, $"Failed to get bytes for diff: {diff.Path}");
                return null;
            }
        }

        // Obtiene los bytes de ambos lados de un diff (Old y New) de forma eficiente.
        public async Task<(string DataType, byte[] OldData, byte[] NewData, string OldPath, string NewPath)> GetFullDiffDataAsync(SerializableChunkDiff diff, string oldLolPath, string newLolPath, CancellationToken cancellationToken = default)
        {
            string extension = Path.GetExtension(diff.Path).ToLowerInvariant();
            string dataType = extension.TrimStart('.');

            var oldDataTask = GetDiffSideBytesAsync(diff, oldLolPath, true, cancellationToken);
            var newDataTask = GetDiffSideBytesAsync(diff, newLolPath, false, cancellationToken);

            await Task.WhenAll(oldDataTask, newDataTask);

            byte[] oldData = await oldDataTask;
            byte[] newData = await newDataTask;

            // Verificación de integridad básica según el tipo de cambio
            if (oldData == null && diff.Type != ChunkDiffType.New) return (null, null, null, null, null);
            if (newData == null && diff.Type != ChunkDiffType.Removed) return (null, null, null, null, null);

            return (dataType, oldData, newData, diff.OldPath, diff.NewPath);
        }

        // Obtiene los bytes de dos archivos locales para comparación.
        public async Task<(string DataType, byte[] OldData, byte[] NewData)> GetFileDiffDataAsync(string oldFilePath, string newFilePath)
        {
            string extension = Path.GetExtension(newFilePath ?? oldFilePath).ToLowerInvariant();
            string dataType = extension.TrimStart('.');

            byte[] oldData = File.Exists(oldFilePath) ? await File.ReadAllBytesAsync(oldFilePath) : null;
            byte[] newData = File.Exists(newFilePath) ? await File.ReadAllBytesAsync(newFilePath) : null;

            return (dataType, oldData, newData);
        }

        private string GetBackupRoot(string chunkPath)
        {
            if (string.IsNullOrEmpty(chunkPath)) return string.Empty;

            int index = chunkPath.IndexOf("wad_chunks", StringComparison.OrdinalIgnoreCase);
            if (index != -1) return chunkPath.Substring(0, index);

            string fallback = Path.GetDirectoryName(Path.GetDirectoryName(chunkPath));
            _logService.LogWarning($"'wad_chunks' not found in path. Using fallback root: {fallback}");
            return fallback;
        }

        // Obtiene los bytes descomprimidos de un diff (lado predominante para previsualización)
        public async Task<byte[]> GetDiffFileBytesAsync(
            SerializableChunkDiff diff,
            string oldLolPath,
            string newLolPath,
            CancellationToken cancellationToken = default)
        {
            bool useOld = (diff.Type == ChunkDiffType.Removed);
            string basePath = useOld ? oldLolPath : newLolPath;
            return await GetDiffSideBytesAsync(diff, basePath, useOld, cancellationToken);
        }

        // Genera una miniatura para un diff, integrando extracción y procesado de imagen
        public async Task<IImage> GetDiffThumbnailAsync(SerializableChunkDiff diff, string oldLolPath, string newLolPath, int maxWidth = 0, CancellationToken cancellationToken = default)
        {
            byte[] data = await GetDiffFileBytesAsync(diff, oldLolPath, newLolPath, cancellationToken);
            if (data == null) return null;

            string ext = Path.GetExtension(diff.Path).ToLowerInvariant();
            if (SupportedFileTypes.VectorImages.Contains(ext))
            {
                return await Task.Run(() => _svgParser.LoadSvg(data, maxWidth), cancellationToken);
            }

            return await Task.Run(() =>
            {
                using var ms = new MemoryStream(data);
                int? size = maxWidth > 0 ? maxWidth : null;
                return (IImage)TextureUtils.LoadTexture(ms, ext, size, size);
            }, cancellationToken);
        }

        // Orquesta la extracción de datos de audio .wem desde su contenedor (.bnk o .wpk).
        public async Task<byte[]> GetWemFileBytesAsync(FileSystemNodeModel node, CancellationToken cancellationToken = default)
        {
            if (node.Type != NodeType.WemFile) return null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] containerData;

                if (!string.IsNullOrEmpty(node.BackupChunkPath))
                {
                    _logService.LogDebug($"[DATA DIRECTION] Extracting WEM from BACKUP storage: 'wad_chunks/{ (node.BackupChunkPath.Contains("old") ? "old" : "new") }'");
                    // MODO BACKUP: Carga del contenedor desde el chunk.
                    bool useOld = node.BackupChunkPath.Contains(Path.Combine("wad_chunks", "old"));
                    var diff = node.ChunkDiff;
                    var compressionType = useOld
                        ? diff?.OldCompressionType ?? WadChunkCompression.None
                        : diff?.NewCompressionType ?? WadChunkCompression.None;
                    ulong? uncompressedSize = useOld ? diff?.OldUncompressedSize : diff?.NewUncompressedSize;
                    containerData = await GetBackupChunkBytesAsync(
                        GetBackupRoot(node.BackupChunkPath), diff?.SourceWadFile,
                        useOld ? diff?.OldPathHash ?? 0 : diff?.NewPathHash ?? 0,
                        compressionType, useOld, cancellationToken, uncompressedSize);
                }
                else
                {
                    _logService.LogDebug($"[DATA DIRECTION] Extracting WEM from LOCAL installation: '{Path.GetDirectoryName(node.SourceWadPath)}'");
                    // MODO LIVE
                    containerData = await DecompressChunkByHashAsync(node.SourceWadPath, node.SourceChunkPathHash, cancellationToken);
                }

                if (containerData == null) return null;

                if (node.AudioSource is AudioSourceType.Bnk or AudioSourceType.EventsBnk)
                {
                    if (node.WemSize == 0) return null;
                    // Retornamos el segmento directamente usando Span para evitar copias intermedias (siendo ToArray la copia final necesaria)
                    return containerData.AsSpan((int)node.WemOffset, (int)node.WemSize).ToArray();
                }
                else // Wpk
                {
                    using var wpkStream = new MemoryStream(containerData);
                    var wpk = WpkParser.Parse(wpkStream, _logService);
                    var wem = wpk.Wems.FirstOrDefault(w => w.Id == node.WemId);
                    if (wem == null) return null;
                    
                    wpkStream.Seek(wem.Offset, SeekOrigin.Begin);
                    return new BinaryReader(wpkStream).ReadBytes((int)wem.Size);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logService.LogError(ex, $"Failed to extract WEM file '{node.VirtualPath}'.");
                return null;
            }
        }

        // Encuentra un chunk en un WAD por su hash y devuelve su contenido descomprimido.
        private Task<byte[]> DecompressChunkByHashAsync(
            string wadPath,
            ulong chunkHash,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using var wadFile = new WadFile(wadPath);
                    if (!wadFile.Chunks.TryGetValue(chunkHash, out var chunk))
                    {
                        _logService.LogWarning($"Chunk with hash {chunkHash:x16} not found in {wadPath}");
                        return null;
                    }

                    using var data = wadFile.LoadChunkDecompressed(chunk);
                    return data.Span.ToArray();
                }
                catch (OperationCanceledException)
                {
                    _logService.LogWarning($"Decompression of chunk {chunkHash:x16} was cancelled.");
                    throw;
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, $"Failed to decompress WAD chunk. WAD='{wadPath}', Hash={chunkHash:X16}");
                    return null;
                }
            }, cancellationToken);
        }

        private static int? ToInt32Size(ulong? size)
        {
            if (!size.HasValue) return null;
            if (size.Value > int.MaxValue) throw new InvalidDataException($"Chunk size {size.Value} exceeds the supported in-memory limit.");
            return (int)size.Value;
        }

    }
}
