using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Explorer;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Models.Explorer;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public sealed class ContentSearchTests
    {
        [Fact]
        public async Task ScopeIncludesOnlyMatchingDescendantsAndResetRestoresTree()
        {
            using var bridge = new AssetsManagerTestBridge();
            var plugins = new FileSystemNodeModel(bridge.CreateDirectory("Plugins"));
            var game = new FileSystemNodeModel(bridge.CreateDirectory("Game"));
            const string text = "Worlds 2026";
            var hit = Write(plugins, "pass.json", text);
            var miss = Write(plugins, "Worlds 2026.txt", "worlds and 2026");
            var outside = Write(game, "strings.rst", text);
            var roots = new ObservableRangeCollection<FileSystemNodeModel> { plugins, game };
            var search = new WadSearchBoxService(null, bridge.LogService);
            search.RebuildIndex(roots);

            var result = await search.SearchContentsAsync(roots, plugins, "worlds 2026", null, null, default);
            Assert.Equal(2, result.Total);
            Assert.Equal(1, result.Matches);
            Assert.True(plugins.IsVisible);
            Assert.Same(hit, Assert.Single(plugins.VisibleChildren));
            Assert.False(miss.IsVisible);
            Assert.False(game.IsVisible);
            Assert.False(outside.IsVisible);
            Assert.False(hit.HasMatch);

            result = await search.SearchContentsAsync(roots, null, text, null, null, default);
            Assert.Equal(2, result.Matches);
            Assert.True(outside.IsVisible);
            await search.PerformSearchAsync("", roots);
            Assert.True(miss.IsVisible);
            Assert.Equal(2, plugins.VisibleChildren.Count);
        }

        [Fact]
        public async Task ReadsLiteralTextAcrossBlocksAndCountsUnreadableFiles()
        {
            using var bridge = new AssetsManagerTestBridge();
            var root = new FileSystemNodeModel(bridge.RootPath);
            var hit = Write(root, "events.xml", new string('x', 8190) + "*PÁSÉ/2026", Encoding.Unicode);
            Write(root, "pass.png", "*pásé/2026");
            var missing = Write(root, "gone.txt", "test");
            File.Delete(missing.VirtualPath);
            var (matches, summary) = await FileContentSearch.ScanAsync(root.Children, "*pásé/2026", null, null, default);
            Assert.Same(hit, Assert.Single(matches));
            Assert.Equal(2, summary.Total);
            Assert.Equal(1, summary.Skipped);
        }

        [Fact]
        public async Task ReusedBuffersPreserveSplitUtf8AndDoNotJoinSeparateFiles()
        {
            using var bridge = new AssetsManagerTestBridge();
            var root = new FileSystemNodeModel(bridge.RootPath);
            var utf8 = new UTF8Encoding(false);
            Write(root, "first.txt", "worlds ", utf8);
            Write(root, "second.txt", "évent", utf8);
            var hit = Write(root, "third.txt", new string('x', 16376) + "worlds évent", utf8);
            var (matches, summary) = await FileContentSearch.ScanAsync(root.Children, "worlds évent", null, null, default);
            Assert.Same(hit, Assert.Single(matches));
            Assert.Equal(0, summary.Skipped);
        }

        [Fact]
        public async Task SearchesEmbeddedStringsInMultipleWadEntries()
        {
            using var bridge = new AssetsManagerTestBridge();
            string wad = bridge.BakeWad(bridge.RootPath, "data.wad",
                ("assets/pass.bin", "PROP\0Worlds 2026\0"), ("assets/text.stringtable", "RST\0worlds 2026"),
                ("assets/config.json", "{}"));
            var provider = new WadContentProvider(bridge.LogService, null, bridge.Directories, null);
            var nodes = await provider.FindNodesByVirtualPathsAsync(
                new[] { "assets/pass.bin", "assets/text.stringtable", "assets/config.json" }, bridge.RootPath);
            var (matches, result) = await FileContentSearch.ScanAsync(
                new System.Collections.Generic.List<FileSystemNodeModel>(nodes.Values), "worlds 2026", provider, null, default);
            Assert.Equal(3, result.Scanned);
            Assert.Equal(2, matches.Count);
            Assert.Equal(0, result.Skipped);
            using var exclusive = File.Open(wad, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        [Fact]
        public async Task EmptyResultsHideAncestorsAndCanBeCleared()
        {
            using var bridge = new AssetsManagerTestBridge();
            var root = new FileSystemNodeModel(bridge.RootPath);
            var file = Write(root, "events.json", "{}");
            var roots = new ObservableRangeCollection<FileSystemNodeModel> { root };
            var search = new WadSearchBoxService(null, bridge.LogService);
            var result = await search.SearchContentsAsync(roots, null, "absent", null, null, default);
            Assert.Equal(0, result.Matches);
            Assert.False(root.IsVisible);
            Assert.Empty(root.VisibleChildren);
            await search.PerformSearchAsync("", roots);
            Assert.True(root.IsVisible);
            Assert.Same(file, Assert.Single(root.VisibleChildren));
        }

        private sealed class CancelAfterFirstFile(CancellationTokenSource source) : IProgress<ContentSearchProgress>
        {
            public void Report(ContentSearchProgress progress)
            {
                if (progress.Scanned == 1) source.Cancel();
            }
        }

        [Fact]
        public async Task CancellingDuringScanDoesNotPublishPartialMatches()
        {
            using var bridge = new AssetsManagerTestBridge();
            using var source = new CancellationTokenSource();
            var root = new FileSystemNodeModel(bridge.RootPath);
            Write(root, "pass.json", "worlds");
            var other = Write(root, "another.json", "unrelated");
            var search = new WadSearchBoxService(null, bridge.LogService);
            var roots = new ObservableRangeCollection<FileSystemNodeModel> { root };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                search.SearchContentsAsync(roots, null, "worlds", null, new CancelAfterFirstFile(source), source.Token));
            Assert.True(source.IsCancellationRequested);
            Assert.True(other.IsVisible);
            Assert.Equal(2, root.VisibleChildren.Count);
        }

        [Fact]
        public async Task CancelledSearchDoesNotApplyAFilter()
        {
            using var bridge = new AssetsManagerTestBridge();
            var root = new FileSystemNodeModel(bridge.RootPath);
            var file = Write(root, "example.json", "{}");
            var roots = new ObservableRangeCollection<FileSystemNodeModel> { root };
            var search = new WadSearchBoxService(null, bridge.LogService);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                search.SearchContentsAsync(roots, null, "absent", null, null, new CancellationToken(true)));
            Assert.True(file.IsVisible);
        }

        private static FileSystemNodeModel Write(FileSystemNodeModel folder, string name, string text, Encoding encoding = null)
        {
            string path = Path.Combine(folder.VirtualPath, name);
            File.WriteAllText(path, text, encoding ?? Encoding.UTF8);
            var file = new FileSystemNodeModel(path) { Parent = folder };
            folder.Children.Add(file);
            return file;
        }
    }
}
