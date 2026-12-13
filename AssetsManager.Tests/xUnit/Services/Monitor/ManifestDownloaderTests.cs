using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Services.Monitor;
using AssetsManager.Views.Models.Monitor;
using Xunit;
using ZstdSharp;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class ManifestDownloaderTests
{
    [Theory]
    [InlineData("https://teamfighttactics.secure.dyn.riotcdn.net/channels/public/releases/04445F7BCBB053BD.manifest", "https://teamfighttactics.secure.dyn.riotcdn.net/channels/public/bundles")]
    [InlineData("https://lol.secure.dyn.riotcdn.net/channels/public/releases/1234567890ABCDEF.manifest", "https://lol.secure.dyn.riotcdn.net/channels/public/bundles")]
    [InlineData("https://example.com/custom.manifest", "https://lol.dyn.riotcdn.net/channels/public/bundles")]
    [InlineData(null, "https://lol.dyn.riotcdn.net/channels/public/bundles")]
    public void ResolveBundleBaseUrlDerivesProductCdnHostOrFallsBackToDefault(string manifestUrl, string expectedBaseUrl)
    {
        Assert.Equal(expectedBaseUrl, ManifestDownloader.ResolveBundleBaseUrl(manifestUrl));
    }

    [Fact]
    public async Task UnlistedSelectedLocaleKeepsCommonFilesWithoutSelectingOtherLanguages()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] bundle) = CreateManifest("localized"u8.ToArray());
        manifest.Languages.Add(new RmanLanguage { LanguageId = 1, Name = "ar_AE" });
        var localized = manifest.Files.Single();
        localized.LanguageIds.Add(1);
        manifest.Files.Add(new RmanFile
        {
            Name = "common.bin", FileSize = localized.FileSize, HashType = localized.HashType,
            ChunkIds = localized.ChunkIds.ToList()
        });
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = Path.Combine(bridge.RootPath, "client");

        Assert.Equal(1, await downloader.VerifyManifestAsync(manifest, output,
            langs: new System.Collections.Generic.List<string> { "en_US" }));
        Assert.Equal(2, await downloader.VerifyManifestAsync(manifest, output));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task LocaleSelectionIncludesSharedWindowsFilesAndOnlySelectedLocalizedFiles()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[] payload = "shared manifest chunk"u8.ToArray();
        (RmanManifest manifest, byte[] bundle) = CreateManifest(payload);
        manifest.Languages.AddRange(new[]
        {
            new RmanLanguage { LanguageId = 47, Name = "windows" },
            new RmanLanguage { LanguageId = 10, Name = "en_US" },
            new RmanLanguage { LanguageId = 13, Name = "es_ES" },
            new RmanLanguage { LanguageId = 2, Name = "macos" }
        });
        byte[][] tags = { Array.Empty<byte>(), new byte[] { 47 }, new byte[] { 10 }, new byte[] { 13 },
            new byte[] { 47, 10 }, new byte[] { 47, 13 }, new byte[] { 55 }, new byte[] { 2 } };
        RmanFile template = manifest.Files.Single();
        manifest.Files = tags.Select((ids, index) => new RmanFile
        {
            Name = $"Data/file{index}.wad.client", FileSize = template.FileSize, HashType = template.HashType,
            ChunkIds = template.ChunkIds.ToList(), LanguageIds = ids.ToList()
        }).ToList();
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = Path.Combine(bridge.RootPath, "client");
        var locales = new System.Collections.Generic.List<string> { "en_US" };

        Assert.Equal(4, await downloader.VerifyManifestAsync(manifest, output, langs: locales));
        Assert.False(Directory.Exists(output));
        Assert.Equal(0, handler.RequestCount);
        Assert.Equal(4, await downloader.DownloadManifestAsync(manifest, output, langs: locales));
        foreach (int index in new[] { 0, 1, 2, 4 })
            Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(output, manifest.Files[index].Name)));
        foreach (int index in new[] { 3, 5, 6, 7 })
            Assert.False(File.Exists(Path.Combine(output, manifest.Files[index].Name)));
        Assert.Equal(0, await downloader.VerifyManifestAsync(manifest, output, langs: locales));
        Assert.Equal(1, await downloader.VerifyManifestAsync(manifest, Path.Combine(bridge.RootPath, "filtered"),
            filter: "file1\\.wad\\.client$", langs: locales));
    }

    [Fact]
    public async Task LocaleSelectionDoesNotTreatLanguageIdOneAsAPlatform()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] bundle) = CreateManifest("localized"u8.ToArray());
        manifest.Languages.AddRange(new[]
        {
            new RmanLanguage { LanguageId = 1, Name = "ar_AE" },
            new RmanLanguage { LanguageId = 2, Name = "en_US" }
        });
        manifest.Files[0].LanguageIds.Add(1);
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = Path.Combine(bridge.RootPath, "client");

        Assert.Equal(0, await downloader.DownloadManifestAsync(manifest, output,
            langs: new System.Collections.Generic.List<string> { "en_US" }));
        Assert.False(File.Exists(Path.Combine(output, manifest.Files[0].Name)));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task MergesBoundedGapWithoutWritingGapBytesToTheTarget()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] contiguousBundle) = CreateManifest("first"u8.ToArray(), "second"u8.ToArray());
        const int gapSize = 64 * 1024;
        byte[] bundleWithGap = AddUniformBundleGaps(manifest, contiguousBundle, gapSize);

        var handler = new RangeBundleHandler(bundleWithGap);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(contiguousBundle.Length + gapSize, handler.BytesServed);
        Assert.Equal("firstsecond"u8.ToArray(), await File.ReadAllBytesAsync(Path.Combine(output, "Data", "test.wad.client")));
    }

    [Fact]
    public async Task DoesNotMergeGapAboveThePerGapLimit()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] contiguousBundle) = CreateManifest("first"u8.ToArray(), "second"u8.ToArray());
        byte[] bundleWithGap = AddUniformBundleGaps(manifest, contiguousBundle, 64 * 1024 + 1);
        var handler = new RangeBundleHandler(bundleWithGap);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(2, handler.RequestCount);
        Assert.Equal(contiguousBundle.Length, handler.BytesServed);
    }

    [Fact]
    public async Task CapsAccumulatedGapBytesToPreventUnboundedRangeChaining()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[][] payloads = Enumerable.Range(0, 6).Select(i => new[] { (byte)i }).ToArray();
        (RmanManifest manifest, byte[] contiguousBundle) = CreateManifest(payloads);
        const int gapSize = 64 * 1024;
        byte[] bundleWithGaps = AddUniformBundleGaps(manifest, contiguousBundle, gapSize);
        var handler = new RangeBundleHandler(bundleWithGaps);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(2, handler.RequestCount);
        Assert.Equal(contiguousBundle.Length + (4L * gapSize), handler.BytesServed);
        Assert.Equal(payloads.SelectMany(payload => payload), await File.ReadAllBytesAsync(Path.Combine(output, "Data", "test.wad.client")));
    }

    [Fact]
    public async Task DownloadsVerifiesAndRepairsOnlyTheCorruptedChunk()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[] first = "first manifest chunk"u8.ToArray();
        byte[] second = "second manifest chunk"u8.ToArray();
        (RmanManifest manifest, byte[] bundle) = CreateManifest(first, second);
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");
        string target = Path.Combine(output, "Data", "test.wad.client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(first.Concat(second), await File.ReadAllBytesAsync(target));

        int requestsAfterDownload = handler.RequestCount;
        Assert.Equal(0, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(requestsAfterDownload, handler.RequestCount);

        await using (var stream = new FileStream(target, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            await stream.WriteAsync(new byte[] { 0xFF });
        }
        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(requestsAfterDownload, handler.RequestCount);
        Assert.Equal(first.Concat(second), await File.ReadAllBytesAsync(target));

        await using (var stream = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            stream.Position = first.Length;
            stream.WriteByte(0xFF);
        }

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(requestsAfterDownload + 1, handler.RequestCount);
        Assert.Equal(first.Concat(second), await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task VerificationOnlyReportsCorruptionWithoutDownloadingOrWriting()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[] first = "first manifest chunk"u8.ToArray();
        byte[] second = "second manifest chunk"u8.ToArray();
        (RmanManifest manifest, byte[] bundle) = CreateManifest(first, second);
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");
        string target = Path.Combine(output, "Data", "test.wad.client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        int requestsAfterDownload = handler.RequestCount;

        await using (var stream = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            stream.Position = first.Length;
            stream.WriteByte(0xFF);
        }

        Assert.Equal(1, await downloader.VerifyManifestAsync(manifest, output));
        Assert.Equal(requestsAfterDownload, handler.RequestCount);
        Assert.Equal(0xFF, (await File.ReadAllBytesAsync(target))[first.Length]);
    }

    [Fact]
    public async Task VerificationOnlyDoesNotCreateTheTargetDirectory()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] bundle) = CreateManifest("payload"u8.ToArray());
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = Path.Combine(bridge.RootPath, "missing-client");

        Assert.Equal(1, await downloader.VerifyManifestAsync(manifest, output));
        Assert.False(Directory.Exists(output));
        Assert.Equal(0, handler.RequestCount);

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        Assert.True(Directory.Exists(output));
    }

    [Fact]
    public async Task VerifiesChunksWhenTheReusableBufferGrows()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[] first = new byte[] { 0x11 };
        byte[] second = Enumerable.Repeat((byte)0x5A, 4097).ToArray();
        (RmanManifest manifest, byte[] bundle) = CreateManifest(first, second);
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        Assert.Equal(1, await downloader.DownloadManifestAsync(manifest, output));
        int requestsAfterDownload = handler.RequestCount;

        Assert.Equal(0, await downloader.DownloadManifestAsync(manifest, output));
        Assert.Equal(requestsAfterDownload, handler.RequestCount);
        Assert.Equal(first.Concat(second), await File.ReadAllBytesAsync(Path.Combine(output, "Data", "test.wad.client")));
    }

    [Fact]
    public async Task RefusesDownloadedContentThatDoesNotMatchTheManifestHash()
    {
        using var bridge = new AssetsManagerTestBridge();
        byte[] payload = "valid compressed payload"u8.ToArray();
        (RmanManifest manifest, _) = CreateManifest(payload);
        (_, byte[] bundle) = CreateManifest("xalid compressed payload"u8.ToArray());
        manifest.Bundles[0].Chunks[0].CompressedSize = (uint)bundle.Length;
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        await Assert.ThrowsAsync<InvalidDataException>(
            () => downloader.DownloadManifestAsync(manifest, output));

        Assert.False(File.Exists(Path.Combine(output, "Data", "test.wad.client")));
    }

    [Fact]
    public async Task RejectsManifestPathsOutsideTheTargetDirectory()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, byte[] bundle) = CreateManifest("payload"u8.ToArray());
        manifest.Files[0].Name = "../escaped.wad";
        var handler = new RangeBundleHandler(bundle);
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        string output = bridge.CreateDirectory("client");

        await Assert.ThrowsAsync<InvalidDataException>(
            () => downloader.DownloadManifestAsync(manifest, output));

        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task CancellationStopsAnActiveBundleRequestWithoutCreatingTheTarget()
    {
        using var bridge = new AssetsManagerTestBridge();
        (RmanManifest manifest, _) = CreateManifest("payload"u8.ToArray());
        var handler = new BlockingBundleHandler();
        using var httpClient = new HttpClient(handler);
        using var downloader = new ManifestDownloader(httpClient, bridge.LogService, bridge.Directories, new HashService());
        using var cancellation = new CancellationTokenSource();
        string output = bridge.CreateDirectory("client");

        Task<int> download = downloader.DownloadManifestAsync(manifest, output, cancellationToken: cancellation.Token);
        await handler.Entered.Task;
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.False(File.Exists(Path.Combine(output, "Data", "test.wad.client")));
    }

    private static (RmanManifest Manifest, byte[] Bundle) CreateManifest(params byte[][] payloads)
    {
        const ulong bundleId = 0x0123456789ABCDEF;
        var manifest = new RmanManifest();
        var bundle = new RmanBundle { BundleId = bundleId };
        var file = new RmanFile
        {
            Name = "Data/test.wad.client",
            HashType = HashType.Sha256
        };
        using var bundleStream = new MemoryStream();
        using var compressor = new Compressor();
        uint bundleOffset = 0;

        foreach (byte[] payload in payloads)
        {
            byte[] compressed = compressor.Wrap(payload).ToArray();
            ulong chunkId = ComputeSha256ChunkId(payload);
            bundle.Chunks.Add(new RmanChunk
            {
                ChunkId = chunkId,
                BundleId = bundleId,
                BundleOffset = bundleOffset,
                CompressedSize = (uint)compressed.Length,
                UncompressedSize = (uint)payload.Length
            });
            file.ChunkIds.Add(chunkId);
            file.FileSize += (ulong)payload.Length;
            bundleStream.Write(compressed);
            bundleOffset += (uint)compressed.Length;
        }

        manifest.Bundles.Add(bundle);
        manifest.Files.Add(file);
        manifest.BuildChunkLookup();
        return (manifest, bundleStream.ToArray());
    }

    private static ulong ComputeSha256ChunkId(ReadOnlySpan<byte> payload)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, hash);
        return BinaryPrimitives.ReadUInt64LittleEndian(hash);
    }

    private static byte[] AddUniformBundleGaps(RmanManifest manifest, byte[] contiguousBundle, int gapSize)
    {
        RmanChunk[] chunks = manifest.Bundles[0].Chunks.ToArray();
        byte[] result = new byte[contiguousBundle.Length + (gapSize * (chunks.Length - 1))];
        for (int i = 0; i < chunks.Length; i++)
        {
            RmanChunk chunk = chunks[i];
            int originalOffset = checked((int)chunk.BundleOffset);
            int newOffset = checked(originalOffset + (gapSize * i));
            contiguousBundle.AsSpan(originalOffset, checked((int)chunk.CompressedSize)).CopyTo(result.AsSpan(newOffset));
            chunk.BundleOffset = checked((uint)newOffset);
        }

        return result;
    }

    private sealed class RangeBundleHandler(byte[] bundle) : HttpMessageHandler
    {
        private int _requestCount;
        private long _bytesServed;

        public int RequestCount => Volatile.Read(ref _requestCount);
        public long BytesServed => Interlocked.Read(ref _bytesServed);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            RangeItemHeaderValue range = Assert.Single(request.Headers.Range!.Ranges);
            int start = checked((int)range.From!.Value);
            int end = checked((int)range.To!.Value);
            byte[] content = bundle.AsSpan(start, end - start + 1).ToArray();
            Interlocked.Add(ref _bytesServed, content.Length);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(content)
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, bundle.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class BlockingBundleHandler : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The request should have been cancelled.");
        }
    }

}
