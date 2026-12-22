using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;
using LeagueToolkit.Core.Wad;

namespace AssetsManager.Services.Explorer
{
    internal sealed record ContentSearchProgress(int Scanned, int Total, int Matches, int Skipped, string Source);

    internal static class FileContentSearch
    {
        internal static bool Supports(FileSystemNodeModel node) =>
            node.Type is NodeType.RealFile or NodeType.VirtualFile &&
            (SupportedFileTypes.IsText(node.Name) || node.Name.EndsWith(".rst", StringComparison.OrdinalIgnoreCase));

        // One reader per scan keeps WAD tables open across adjacent entries without sharing stream positions.
        internal static async Task<(HashSet<FileSystemNodeModel> Hits, ContentSearchProgress Summary)> ScanAsync(
            IReadOnlyList<FileSystemNodeModel> nodes, string query, WadContentProvider provider,
            IProgress<ContentSearchProgress> progress, CancellationToken token)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(query);
            var files = new List<FileSystemNodeModel>();
            foreach (var node in nodes)
            {
                token.ThrowIfCancellationRequested();
                if (Supports(node)) files.Add(node);
            }

            var matches = new HashSet<FileSystemNodeModel>();
            int scanned = 0, skipped = 0;
            var timer = Stopwatch.StartNew();
            var reader = new LiteralReader(query);
            WadFile wad = null;
            string currentPath = null;
            try
            {
                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        Stream stream;
                        if (file.Type == NodeType.RealFile)
                        {
                            stream = File.OpenRead(file.VirtualPath);
                        }
                        else if (!string.IsNullOrEmpty(file.BackupChunkPath))
                        {
                            var bytes = await provider.GetVirtualFileBytesAsync(file, token).ConfigureAwait(false);
                            if (bytes == null) throw new InvalidDataException("Missing backup chunk.");
                            stream = new MemoryStream(bytes, writable: false);
                        }
                        else
                        {
                            if (wad == null || currentPath != file.SourceWadPath)
                            {
                                wad?.Dispose();
                                wad = null;
                                currentPath = file.SourceWadPath;
                                wad = new WadFile(currentPath);
                            }
                            if (!wad.Chunks.TryGetValue(file.SourceChunkPathHash, out var chunk))
                                throw new InvalidDataException("Missing WAD chunk.");
                            stream = wad.OpenChunk(chunk);
                        }
                        using (stream)
                        {
                            if (reader.Contains(stream, token)) matches.Add(file);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                    {
                        skipped++;
                    }

                    scanned++;
                    if (scanned == 1 || timer.ElapsedMilliseconds >= 100)
                    {
                        progress?.Report(new(scanned, files.Count, matches.Count, skipped,
                            Path.GetFileName(file.SourceWadPath) ?? file.Name));
                        timer.Restart();
                    }
                }
                token.ThrowIfCancellationRequested();
                var summary = new ContentSearchProgress(scanned, files.Count, matches.Count, skipped, string.Empty);
                progress?.Report(summary);
                return (matches, summary);
            }
            finally
            {
                wad?.Dispose();
            }
        }

        // A scan can read thousands of short entries. Keep the decoding buffers for the entire scan.
        private sealed class LiteralReader(string query)
        {
            private const int BlockSize = 16384;
            private readonly byte[] _bytes = new byte[BlockSize];
            private readonly char[] _chars = new char[Encoding.UTF8.GetMaxCharCount(BlockSize) + query.Length];
            private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();

            public bool Contains(Stream stream, CancellationToken token)
            {
                int count = stream.ReadAtLeast(_bytes, 4, throwOnEndOfStream: false);
                var bytes = _bytes.AsSpan(0, count);
                var decoder = GetDecoder(bytes, out int skip);
                decoder.Reset();
                int overlap = 0;
                while (count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int read = decoder.GetChars(bytes[skip..], _chars.AsSpan(overlap), flush: false);
                    var text = _chars.AsSpan(0, overlap + read);
                    if (text.Contains(query.AsSpan(), StringComparison.OrdinalIgnoreCase)) return true;
                    // A literal may straddle two decoded blocks.
                    overlap = Math.Min(query.Length - 1, text.Length);
                    text[^overlap..].CopyTo(_chars);
                    skip = 0;
                    count = stream.Read(_bytes, 0, BlockSize);
                    bytes = _bytes.AsSpan(0, count);
                }
                return false;
            }

            private Decoder GetDecoder(ReadOnlySpan<byte> prefix, out int skip)
            {
                if (prefix.StartsWith(Encoding.UTF32.Preamble)) { skip = 4; return Encoding.UTF32.GetDecoder(); }
                if (prefix.StartsWith(Encoding.Unicode.Preamble)) { skip = 2; return Encoding.Unicode.GetDecoder(); }
                if (prefix.StartsWith(Encoding.BigEndianUnicode.Preamble)) { skip = 2; return Encoding.BigEndianUnicode.GetDecoder(); }
                skip = prefix.StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
                return _utf8;
            }
        }
    }
}
