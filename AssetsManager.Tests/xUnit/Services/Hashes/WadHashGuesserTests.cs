using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Hashes.Guessers;
using AssetsManager.Services.Hashes.Guessers.Game;
using AssetsManager.Services.Hashes.Guessers.Lcu;
using AssetsManager.Services.Parsers;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Core.Meta;
using LeagueToolkit.Core.Meta.Properties;
using LeagueToolkit.Core.Wad;
using LeagueToolkit.Hashing;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Hashes
{
    public sealed class WadHashGuesserTests
    {
        [Fact]
        public async Task PersistedInventoryCanBeReusedWithoutScanningWads()
        {
            string root = Path.Combine(Path.GetTempPath(), $"assetsmanager-hash-{Guid.NewGuid():N}");
            try
            {
                var store = new HashGuessingStore(new DirectoriesCreator(root));
                var pending = new HashSet<ulong> { 1, 2 };
                await store.SaveUnknownHashesAsync(HashGuessDomain.Lcu, pending, CancellationToken.None);

                var pendingHashes = await store.LoadUnknownHashesAsync(HashGuessDomain.Lcu, CancellationToken.None);

                Assert.Equal(pending, pendingHashes);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task HashMergeWritesCdtbCompatibleLfWithoutBom()
        {
            string path = Path.GetTempFileName();
            try
            {
                await File.WriteAllTextAsync(path,
                    "0000000000000001 assets/a.bin\r\n0000000000000003 assets/c.bin\r\n");
                var incoming = new Dictionary<ulong, string>
                {
                    [2] = "assets/b.bin"
                };

                await HashGuessingStore.MergeHashFileAsync(path, incoming, CancellationToken.None);

                byte[] bytes = await File.ReadAllBytesAsync(path);
                string content = Encoding.UTF8.GetString(bytes);
                Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
                Assert.DoesNotContain('\r', content);
                Assert.Equal(
                    "0000000000000001 assets/a.bin\n0000000000000002 assets/b.bin\n0000000000000003 assets/c.bin\n",
                    content);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void GuessersOwnTheirDomainAndWadPattern()
        {
            var game = new GameHashGuesser();
            var lcu = new LcuHashGuesser(Array.Empty<string>(), null);

            Assert.Equal(HashGuessDomain.Game, game.Domain);
            Assert.Equal("*.wad.client", game.WadPattern);
            Assert.Equal(HashGuessDomain.Lcu, lcu.Domain);
            Assert.Equal("*.wad", lcu.WadPattern);
        }

        [Fact]
        public void CorpusCollectionsAreReusedWithinTheSameRevision()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/ahri.bin",
                "assets/characters/lux/lux.bin"
            }));

            Assert.Same(game.KnownPaths, game.KnownPaths);
            Assert.Same(game.DirectoryList(), game.DirectoryList());
            Assert.Same(game.BuildWordlist(), game.BuildWordlist());
        }

        [Fact]
        public void GeneralWordlistMatchesPythonTokenAndNumericFiltering()
        {
            IReadOnlyList<string> words = HashGuessEngine.BuildWordlist(new[]
            {
                "assets/123/scene.json",
                "assets/maps/1234",
                "assets/foo_42-bar.data"
            });

            Assert.Contains("assets", words);
            Assert.Contains("foo", words);
            Assert.Contains("42", words);
            Assert.Contains("bar", words);
            Assert.DoesNotContain("123", words);
            Assert.DoesNotContain("1234", words);
            Assert.DoesNotContain("json", words);
            Assert.DoesNotContain("data", words);
        }

        [Fact]
        public void GrepDoesNotReadPooledArrayPaddingOutsideTheOwnedSegment()
        {
            const string hiddenPath = "assets/characters/ahri/hidden.bin";
            byte[] prefix = Encoding.ASCII.GetBytes("no paths here");
            byte[] padding = Encoding.ASCII.GetBytes(hiddenPath);
            byte[] pooledArray = prefix.Concat(padding).ToArray();
            var engine = CreateEngine(HashGuessDomain.Game, hiddenPath);
            var game = new GameHashGuesser();

            game.GrepWad(engine, new ArraySegment<byte>(pooledArray, 0, prefix.Length), "test.txt", "test.wad.client", 1);

            Assert.Equal(1, engine.RemainingUnknownCount);
        }

        [Theory]
        [InlineData("bin", true)]
        [InlineData("inibin", true)]
        [InlineData("json", true)]
        [InlineData("manifest", true)]
        [InlineData("dds", false)]
        [InlineData("tex", false)]
        [InlineData("anm", false)]
        [InlineData("skn", false)]
        [InlineData("wpk", false)]
        [InlineData("bnk", false)]
        public void GameGuesserDistinguishesGreppableExtensions(string extension, bool expected)
        {
            var game = new GameHashGuesser();
            Assert.Equal(expected, game.ShouldGrepExtension(extension));
        }

        [Theory]
        [InlineData("json", true)]
        [InlineData("js", true)]
        [InlineData("html", true)]
        [InlineData("png", false)]
        [InlineData("ogg", false)]
        [InlineData("mp3", false)]
        [InlineData("webm", false)]
        public void LcuGuesserDistinguishesGreppableExtensions(string extension, bool expected)
        {
            var lcu = new LcuHashGuesser(Array.Empty<string>(), null);
            Assert.Equal(expected, lcu.ShouldGrepExtension(extension));
        }

        [Fact]
        public void EngineTelemetryCountsCheckedAndDiscardedCandidates()
        {
            const string expected = "assets/test.bin";
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            engine.Check("assets/missing.bin", HashGuessStrategy.EmbeddedPathGrep);
            engine.Check(expected, HashGuessStrategy.EmbeddedPathGrep);
            HashGuessProgress progress = engine.CreateProgress("test");

            Assert.Equal(2, progress.CheckedCandidates);
            Assert.Equal(1, progress.DiscardedCandidates);
            Assert.Equal(1, progress.FoundMatches);
            Assert.True(progress.CandidatesPerSecond > 0);
            Assert.True(progress.ManagedMemoryBytes > 0);
        }

        [Fact]
        public void CheckBasenamesKeepsDefaultPluginVariantBehavior()
        {
            const string expected = "plugins/rcp-fe-test/global/default/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/images/existing.json" },
                null);

            int checkedCount = guesser.CheckBasenames(engine, new[] { "icon.png" });

            Assert.True(checkedCount > 0);
            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.PluginVariant, engine.Matches.Values.Single().Strategy);
        }

        [Fact]
        public void CheckBasenamesFastPathMatchesRegularUtf8Hashing()
        {
            const string expected = "plugins/rcp-fe-test/global/default/imágenes/icono-é.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/imágenes/existing.json" },
                null);

            guesser.CheckBasenames(engine, new[] { "icono-é.png" });

            AssertResolved(engine, expected);
        }

        [Fact]
        public void ComposedPathHashingMatchesRegularUtf8HashingWithoutLengthLimits()
        {
            string[] relativePaths = { "imágenes/icono-é.js", new string('a', 1_100) + ".json" };
            foreach (string relativePath in relativePaths)
            {
                const string directory = "plugins/rcp-fe-test/global/default";
                string expected = directory + "/" + relativePath;
                var engine = CreateEngine(HashGuessDomain.Lcu, expected);

                Assert.True(engine.CheckCombined(
                    directory,
                    relativePath,
                    HashGuessStrategy.LcuRelativeBasename,
                    "test.wad",
                    1));
                AssertResolved(engine, expected);
            }
        }

        [Fact]
        public void WadGrepDoesNotRunWideNumberedShaderAttack()
        {
            const string lowVariantStart = "assets/shaders/generated/shaders/test.ps_2_0.dx11_0";
            const string lowVariantEnd = "assets/shaders/generated/shaders/test.ps_2_0.dx11_31";
            const string numberedShader = "assets/shaders/generated/shaders/test.ps_2_0.dx11_100";
            const string embeddedPath = "Shaders/test";
            var game = new GameHashGuesser();
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>
            {
                XxHash64Ext.Hash(lowVariantStart),
                XxHash64Ext.Hash(lowVariantEnd),
                XxHash64Ext.Hash(numberedShader)
            });
            byte[] pathBytes = Encoding.ASCII.GetBytes(embeddedPath);
            byte[] data = new byte[pathBytes.Length + sizeof(ushort)];
            data[0] = (byte)pathBytes.Length;
            data[1] = (byte)(pathBytes.Length >> 8);
            pathBytes.CopyTo(data, sizeof(ushort));

            game.GrepWad(engine, data, "data/test.bin", "test.wad.client", 1);

            Assert.Contains(engine.Matches.Values, match => match.Path == lowVariantStart);
            Assert.Contains(engine.Matches.Values, match => match.Path == lowVariantEnd);
            Assert.DoesNotContain(engine.Matches.Values, match => match.Path == numberedShader);
            Assert.Equal(1, engine.RemainingUnknownCount);
            Assert.Equal(4_873, engine.CheckedCandidates);
        }

        [Fact]
        public void WadGrepHonorsCancellationBeforeParsing()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var game = new GameHashGuesser();
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>());

            Assert.Throws<OperationCanceledException>(() => game.GrepWad(
                engine,
                new ArraySegment<byte>(Encoding.ASCII.GetBytes("Shaders/test")),
                "data/test.bin",
                "test.wad.client",
                1,
                cancellation.Token));
        }

        [Fact]
        public void GameWadGrepHonorsCancellationBetweenEmbeddedPathCandidates()
        {
            const string expected = "characters/test/test.bin";
            using var cancellation = new CancellationTokenSource();
            var game = new GameHashGuesser();
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new HashSet<ulong>
                {
                    XxHash64Ext.Hash(expected),
                    XxHash64Ext.Hash("assets/characters/test/test.bin")
                },
                _ => cancellation.Cancel());
            byte[] pathBytes = Encoding.ASCII.GetBytes("Characters/Test/Test.bin");
            byte[] data = new byte[pathBytes.Length + sizeof(ushort)];
            data[0] = (byte)pathBytes.Length;
            data[1] = (byte)(pathBytes.Length >> 8);
            pathBytes.CopyTo(data, sizeof(ushort));

            Assert.Throws<OperationCanceledException>(() => game.GrepWad(
                engine,
                data,
                "data/test.bin",
                "test.wad.client",
                1,
                cancellation.Token));

            Assert.Single(engine.Matches);
            Assert.Equal(expected, engine.Matches.Values.Single().Path);
        }

        [Fact]
        public void GameAnimationBinGrepHonorsCancellationDuringNameResolution()
        {
            const string expected = "assets/characters/seraphine/skins/skin69/animations/spell1.anm";
            using var cancellation = new CancellationTokenSource();
            var game = new GameHashGuesser(
                new HashFile(HashGuessDomain.Game, Array.Empty<string>()),
                null,
                _ =>
                {
                    cancellation.Cancel();
                    return null;
                });
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            Assert.Throws<OperationCanceledException>(() => game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("spell1", XxHash64Ext.Hash(expected))),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                1,
                cancellation.Token));
        }

        [Fact]
        public void StandaloneShaderGuessKeepsHundredStepPermutationCoverage()
        {
            const string shaderBase = "assets/shaders/generated/shaders/test.ps";
            string[] expected = { shaderBase + ".dx11_100", shaderBase + ".dx11_20000" };
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { shaderBase }));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            game.GuessShaderVariants(engine, CancellationToken.None);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(expected, path => Assert.Contains(engine.Matches.Values, match => match.Path == path));
        }

        [Fact]
        public void LcuGrepResolvesEndpointRelativeJsonInKnownGameDataLocales()
        {
            const string root = "plugins/rcp-be-lol-game-data/global/";
            var guesser = new LcuHashGuesser(new[] { root + "es_es/v1/items.json", root + "es_mx/v1/items.json" }, null);
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, new HashSet<ulong>
            {
                0x19c52b9c7b5602ec, 0xeb0cfd342c1938a2, 0xeb5cd7333895c31b
            });

            guesser.GrepWad(engine, Encoding.UTF8.GetBytes("client.get('assets/v1/lolcatalogmetadata.json');"),
                "plugins/rcp-fe-lol-store/global/default/store.js", "assets.wad", 1);

            Assert.Equal(0, engine.RemainingUnknownCount);
            foreach (string locale in new[] { "default", "es_es", "es_mx" })
                Assert.Contains(engine.Matches.Values, match => match.Path == root + locale + "/v1/lolcatalogmetadata.json");
        }

        [Fact]
        public void LcuGrepCombinesRelativeBasenamesWithKnownDirectories()
        {
            const string expected = "plugins/rcp-fe-test/global/default/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/existing.json" },
                null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("const icon = \"images/icon.png\";"),
                "plugins/rcp-fe-test/global/default/init.js",
                "test.wad",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuGrepPreservesGlobalBasenameExpansionWhenContextualPathExists()
        {
            const string expected = "plugins/rcp-fe-test/global/default/feature/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/feature/existing.json" },
                null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("const icon = \"images/icon.png\";"),
                "plugins/rcp-fe-test/global/default/components/init.js",
                "test.wad",
                0x6666);

            AssertResolved(engine, expected);
            HashGuessMatch match = engine.Matches.Values.Single();
            Assert.Equal(HashGuessStrategy.LcuRelativeBasename, match.Strategy);
            Assert.Equal("test.wad", match.SourceWadPath);
            Assert.Equal(0x6666UL, match.SourceChunkHash);
        }

        [Fact]
        public void LcuGrepResolvesQuotedRelativePathAgainstSourceDirectory()
        {
            const string expected = "plugins/rcp-fe-test/global/default/components/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("const icon = \"images/icon.png\";"),
                "plugins/rcp-fe-test/global/default/components/init.js",
                "test.wad",
                0x1111);

            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.LcuEmbeddedPath, engine.Matches.Values.Single().Strategy);
            Assert.Equal(0x1111UL, engine.Matches.Values.Single().SourceChunkHash);
        }

        [Fact]
        public void LcuGrepResolvesPluginRootAssetReferences()
        {
            const string expected = "plugins/rcp-fe-test/global/default/assets/icon.svg";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("<img src=\"/assets/icon.svg\">"),
                "plugins/rcp-fe-test/global/default/components/template.html",
                "test.wad",
                0x2222);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuGrepRelativeBasenameFallbackPreservesSourceProvenance()
        {
            const string expected = "plugins/rcp-fe-test/global/default/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/images/existing.json" },
                null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("\"icon.png\""),
                "init.js",
                "test.wad",
                0x3333);

            AssertResolved(engine, expected);
            HashGuessMatch match = engine.Matches.Values.Single();
            Assert.Equal(HashGuessStrategy.LcuRelativeBasename, match.Strategy);
            Assert.Equal(0x3333UL, match.SourceChunkHash);
        }

        [Fact]
        public void LcuGrepDerivesSpriteSourceFilenamesFromCssSelectors()
        {
            const string expected = "plugins/rcp-fe-lol-store/global/default/storefront/addon/public/img/sprite-source/btn-gifting-hover.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[]
                {
                    "plugins/rcp-fe-lol-store/global/default/storefront/addon/public/img/sprite-source/existing.png",
                    "plugins/rcp-fe-other/global/default/sprite-source/btn-gifting-hover.png"
                },
                null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes(".btn-gifting-hover,.btn-gifting:hover{background-position:0 -713px}"),
                "plugins/rcp-fe-lol-store/global/default/rcp-fe-lol-store.js",
                "store.wad",
                0x4444);

            AssertResolved(engine, expected);
            HashGuessMatch match = engine.Matches.Values.Single();
            Assert.Equal(HashGuessStrategy.LcuPattern, match.Strategy);
            Assert.Equal(0x4444UL, match.SourceChunkHash);
        }

        [Fact]
        public void LcuGrepExpandsDynamicCardFrameTemplatesFromCatalogTiers()
        {
            const string knownTier = "plugins/rcp-fe-lol-static-assets/global/default/images/sanctum/card-frame-tier2.svg";
            const string expected = "plugins/rcp-fe-lol-static-assets/global/default/videos/sanctum/card-frame-tier2-hover.webm";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(new[] { knownTier }, null);
            const string source = "const getCardVideoAssetByTier=(e,t)=>`/fe/lol-static-assets/videos/sanctum/card-frame-tier${e}-${t}.webm`;const hover=getCardVideoAssetByTier(e,\"hover\");";

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes(source),
                "plugins/rcp-fe-lol-loot/global/default/rcp-fe-lol-loot.js",
                "loot.wad",
                0x5555);

            AssertResolved(engine, expected);
            HashGuessMatch match = engine.Matches.Values.Single();
            Assert.Equal(HashGuessStrategy.LcuPattern, match.Strategy);
            Assert.Equal(0x5555UL, match.SourceChunkHash);
        }

        [Fact]
        public void LcuLootTranslationGrepAddsHextechImagePaths()
        {
            const string expected = "plugins/rcp-be-lol-game-data/global/default/v1/hextech-images/item.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("{\"item\":{}}"),
                "plugins/rcp-fe-lol-loot/global/default/trans.json",
                "loot.wad",
                2);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuPluginDescriptionGrepAddsCommonPluginPaths()
        {
            const string expected = "plugins/rcp-fe-test/global/default/init.js";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("{\"pluginDependencies\":[],\"name\":\"rcp-fe-test\"}"),
                "plugins/rcp-fe-test/global/default/description.json",
                "test.wad",
                3);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuChampionSummaryGrepAddsChampionAndSplashMetadata()
        {
            const string champion = "plugins/rcp-be-lol-game-data/global/default/v1/champions/123.json";
            const string splash = "plugins/rcp-be-lol-game-data/global/default/v1/champion-splashes/123/metadata.json";
            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                new[] { champion, splash }.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("[{\"id\":123}]"),
                "plugins/rcp-be-lol-game-data/global/default/v1/champion-summary.json",
                "game.wad",
                4);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(
                new[] { champion, splash }.OrderBy(path => path),
                engine.Matches.Values.Select(match => match.Path).OrderBy(path => path));
        }

        [Fact]
        public void LcuRecommendedItemsGrepAddsGameDataPaths()
        {
            const string expected = "plugins/rcp-be-lol-game-data/global/default/data/items/1001.json";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("{\"recommendedItemDefaults\":[\"/data/items/1001.json\"]}"),
                "plugins/rcp-be-lol-game-data/global/default/v1/items.json",
                "game.wad",
                5);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuGrepCoversFrontendDataAndGameDataAssetReferences()
        {
            const string frontend = "plugins/rcp-fe-test/global/default/init.js";
            const string data = "plugins/rcp-be-lol-game-data/global/default/data/items/1001.json";
            const string asset = "plugins/rcp-be-lol-game-data/global/default/data/characters/ahri/ahri.json";
            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                new[] { frontend, data, asset }.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("fe/test/init.js /DATA/items/1001.json lol-game-data/assets/data/characters/ahri/ahri.json"),
                "init.js",
                "game.wad",
                6);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(
                new[] { asset, data, frontend },
                engine.Matches.Values.Select(match => match.Path).OrderBy(path => path));
        }

        [Fact]
        public void LcuGrepCoversTemplateFileNameAndSourceMapBasenames()
        {
            const string directory = "plugins/rcp-fe-test/global/default";
            const string template = directory + "/abc/template.html";
            const string fileName = directory + "/icon.png";
            const string sourceMap = directory + "/map.js";
            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                new[] { template, fileName, sourceMap }.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            var guesser = new LcuHashGuesser(new[] { directory + "/existing.json" }, null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("<template id=\"app-template-abc\"></template> \"icon.png\" sourceMappingURL=map.js.map"),
                directory + "/init.js",
                "test.wad",
                7);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(
                new[] { fileName, sourceMap, template }.OrderBy(path => path),
                engine.Matches.Values.Select(match => match.Path).OrderBy(path => path));
        }

        [Fact]
        public void LcuGrepHonorsCancellationInsideRelativeBasenameExpansion()
        {
            const string expected = "plugins/rcp-fe-test/global/default/aaa/icon.png";
            using var cancellation = new CancellationTokenSource();
            var guesser = new LcuHashGuesser(new[]
            {
                "plugins/rcp-fe-test/global/default/aaa/existing.json",
                "plugins/rcp-fe-test/global/default/zzz/existing.json"
            }, null);
            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                new HashSet<ulong>
                {
                    XxHash64Ext.Hash(expected),
                    XxHash64Ext.Hash("plugins/rcp-fe-test/global/default/never/icon.png")
                },
                _ => cancellation.Cancel());

            Assert.Throws<OperationCanceledException>(() => guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("\"icon.png\""),
                "init.js",
                "test.wad",
                8,
                cancellation.Token));

            Assert.Single(engine.Matches);
            Assert.Equal(expected, engine.Matches.Values.Single().Path);
        }

        [Fact]
        public void LcuSplashGrepUsesCdtbNameAndFileCartesianProduct()
        {
            const string expected = "plugins/rcp-fe-lol-splash/global/default/splash-assets/one/common.webm";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);
            const string json = "{\"musicVolume\":1,\"files\":{\"intro\":\"music-splash-one.webm\",\"shared\":\"common.webm\"}}";

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes(json),
                "plugins/rcp-fe-lol-splash/global/default/config.json",
                "test.wad",
                2);

            AssertResolved(engine, expected);
        }

        [Theory]
        [InlineData("Characters/Ahri/Spells/Test.lua")]
        [InlineData("characters/ahri/spells/test.lua")]
        [InlineData("cHaRaCtErS/Ahri/Spells/Test.lua")]
        public void GameBinGrepExpandsCharacterAndLuaPaths(string source)
        {
            const string expected = "assets/characters/ahri/spells/test.lua";
            byte[] path = Encoding.ASCII.GetBytes(source);
            byte[] data = new byte[path.Length + 2];
            data[0] = (byte)(path.Length & 0xff);
            data[1] = (byte)(path.Length >> 8);
            path.CopyTo(data, 2);
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            var guesser = new GameHashGuesser();

            guesser.GrepWad(engine, data, "data/test.bin", "test.wad.client", 3);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameBinGrepNamesUnresolvedLinkFromSiblingFolderAndName()
        {
            const string expected = "assets/characters/tft18_krug/skins/base/images/da_krug18.tex";
            ulong targetHash = XxHash64Ext.Hash(expected);
            var tree = new BinTree(
                new[]
                {
                    new BinTreeObject(0x22222222, Fnv1a.HashLower("TftShopData"), new BinTreeProperty[]
                    {
                        new BinTreeString(Fnv1a.HashLower("mName"), "DA_Krug18"),
                        new BinTreeString(Fnv1a.HashLower("mIconPath"), "ASSETS/Characters/TFT18_Krug/HUD/TFT18_Krug_Square.tex"),
                        new BinTreeWadChunkLink(Fnv1a.HashLower("PcSplashPath"), targetHash)
                    })
                },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), "data/maps/shipping/map22/map22.bin", "Map22.wad.client", 1);

            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.BinLinkSibling, Assert.Single(engine.Matches).Value.Strategy);
        }

        [Fact]
        public void GameBinGrepResolvesDottedBinsFromObjectPaths()
        {
            const string expected = "loadouts/tftdamageskins.79a3aef6.bin";
            var tree = new BinTree(
                new[]
                {
                    new BinTreeObject(
                        0x11111111,
                        Fnv1a.HashLower("TftDamageSkinCeremony"),
                        new BinTreeProperty[] { new BinTreeString(Fnv1a.HashLower("effectKey"), "test") }),
                    new BinTreeObject(0x79a3aef6, Fnv1a.HashLower("VfxSystemDefinitionData"), Array.Empty<BinTreeProperty>())
                },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "loadouts/tftdamageskins.00000000.bin"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "ac3005bb6bb022eb.bin",
                "Global.wad.client",
                0xac3005bb6bb022eb);

            AssertResolved(engine, expected);
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(HashGuessStrategy.BinEntry, match.Strategy);
            Assert.Equal("Global.wad.client", match.SourceWadPath);
            Assert.Equal(0xac3005bb6bb022ebUL, match.SourceChunkHash);
        }

        [Fact]
        public void GameAnimationBinLinksResolveContextualAnmPath()
        {
            const string expected = "assets/characters/seraphine/skins/skin69/animations/joke_start.anm";
            ulong targetHash = XxHash64Ext.Hash(expected);
            var animationResource = new BinTreeStruct(
                Fnv1a.HashLower("mAnimationResourceData"),
                Fnv1a.HashLower("AnimationResourceData"),
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), targetHash)
                });
            var clip = new BinTreeStruct(
                0,
                Fnv1a.HashLower("AtomicClipData"),
                new BinTreeProperty[] { animationResource });
            var map = new BinTreeMap(
                Fnv1a.HashLower("mClipDataMap"),
                BinPropertyType.Hash,
                BinPropertyType.Struct,
                new[]
                {
                    new KeyValuePair<BinTreeProperty, BinTreeProperty>(
                        new BinTreeHash(0, Fnv1a.HashLower("JokeStart")),
                        clip)
                });
            var tree = new BinTree(
                new[]
                {
                    new BinTreeObject(0x12345678, Fnv1a.HashLower("AnimationGraphData"), new BinTreeProperty[] { map })
                },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/seraphine/skins/skin10/animations/joke_start.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                0x1234UL);

            AssertResolved(engine, expected);
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(HashGuessStrategy.AnimationBinLink, match.Strategy);
            Assert.Equal("Seraphine.wad.client", match.SourceWadPath);
            Assert.Equal(0x1234UL, match.SourceChunkHash);
        }

        [Theory]
        [InlineData("bin")]
        [InlineData("inibin")]
        public void GameAnimationBinLinksRecoverAnimationOnAnotherKnownSkin(string extension)
        {
            const string expected = "assets/characters/fiora/skins/skin30/animations/idle.anm";
            var game = new GameHashGuesser();
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("idle", XxHash64Ext.Hash(expected))),
                $"data/characters/fiora/skins/root.{extension}",
                "Fiora.wad.client",
                0x999aUL);

            AssertResolved(engine, expected);
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(HashGuessStrategy.BinEntry, match.Strategy);
            Assert.Equal("Fiora.wad.client", match.SourceWadPath);
            Assert.Equal(0x999aUL, match.SourceChunkHash);
        }

        [Fact]
        public void GameAnimationBinLinksResolveCompanionThemeLayout()
        {
            const string clipName = "petdoughcat_sushi_dance_loop";
            const string expected = "assets/characters/petdoughcat/themes/sushi/animations/petdoughcat_sushi_dance_loop.anm";
            var game = new GameHashGuesser(
                new HashFile(HashGuessDomain.Game, Array.Empty<string>()),
                null,
                hash => hash == Fnv1a.HashLower(clipName) ? clipName : null);
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin(clipName, XxHash64Ext.Hash(expected))),
                "data/characters/petdoughcat/animations/sushi.bin",
                "TFTMap22.wad.client",
                0x999cUL);

            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.AnimationBinLink, Assert.Single(engine.Matches).Value.Strategy);
        }

        [Fact]
        public void GameAnimationBinLinksPrioritizeAdjacentSkinWithGlobalAction()
        {
            const string expected = "assets/characters/tristana/skins/skin80/animations/transform_to_run_fast.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/yasuo/skins/skin01/animations/transform_to_run_fast.anm",
                "assets/characters/tristana/skins/skin80/tristana_skin80_tx_cm.tex"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("unresolved_clip_name", XxHash64Ext.Hash(expected))),
                "data/characters/tristana/animations/skin79.bin",
                "Tristana.wad.client",
                0x999dUL);

            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.BinEntry, Assert.Single(engine.Matches).Value.Strategy);
        }

        [Fact]
        public void GameAnimationBinLinksFindClipPathOutsideClipDataMap()
        {
            const string expected = "assets/characters/fiora/skins/skin30/animations/idle.anm";
            var clip = new BinTreeStruct(
                Fnv1a.HashLower("AnimationClip"),
                Fnv1a.HashLower("AnimationClip"),
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), XxHash64Ext.Hash(expected))
                });
            var tree = new BinTree(
                new[] { new BinTreeObject(1, Fnv1a.HashLower("AnimationClip"), new BinTreeProperty[] { clip }) },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser();
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/fiora/skins/root.inibin",
                "Fiora.wad.client",
                0x999bUL);

            AssertResolved(engine, expected);
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(HashGuessStrategy.BinEntry, match.Strategy);
            Assert.Equal(0x999bUL, match.SourceChunkHash);
        }

        [Fact]
        public void GameAnimationBinLinksUseClipNameHashesAndNumericVariants()
        {
            const string happy = "assets/characters/seraphine/skins/skin69/animations/joke_happy.anm";
            const string sad = "assets/characters/seraphine/skins/skin69/animations/joke_sad.anm";
            const string passive = "assets/characters/seraphine/skins/skin69/animations/passive_attack_-180.anm";
            var entries = new[]
            {
                CreateClip("joke_happy", happy),
                CreateClip("joke_sad", sad),
                CreateClip("passive_attack_left", passive)
            };
            var map = new BinTreeMap(
                Fnv1a.HashLower("mClipDataMap"),
                BinPropertyType.Hash,
                BinPropertyType.Struct,
                entries);
            var tree = new BinTree(
                new[]
                {
                    new BinTreeObject(0x12345678, Fnv1a.HashLower("AnimationGraphData"), new BinTreeProperty[] { map })
                },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var resolvedNames = new Dictionary<uint, string>
            {
                [Fnv1a.HashLower("joke_happy")] = "joke_happy",
                [Fnv1a.HashLower("joke_sad")] = "joke_sad"
            };
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/seraphine/skins/skin10/animations/joke_start.anm",
                "assets/characters/seraphine/skins/skin10/animations/passive_attack_-90.anm",
                "assets/shared/happy/file.bin",
                "assets/shared/sad/file.bin"
            }), null, hash => resolvedNames.GetValueOrDefault(hash));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new[] { happy, sad, passive }.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                0x5678UL);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(new[] { happy, sad, passive }, engine.Matches.Values.Select(match => match.Path).OrderBy(path => path));
            Assert.All(engine.Matches.Values, match => Assert.Equal(HashGuessStrategy.AnimationBinLink, match.Strategy));

            static KeyValuePair<BinTreeProperty, BinTreeProperty> CreateClip(string name, string path)
            {
                var resource = new BinTreeStruct(
                    Fnv1a.HashLower("mAnimationResourceData"),
                    Fnv1a.HashLower("AnimationResourceData"),
                    new BinTreeProperty[]
                    {
                        new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), XxHash64Ext.Hash(path))
                    });
                var clip = new BinTreeStruct(
                    0,
                    Fnv1a.HashLower("AtomicClipData"),
                    new BinTreeProperty[] { resource });
                return new KeyValuePair<BinTreeProperty, BinTreeProperty>(
                    new BinTreeHash(0, Fnv1a.HashLower(name)),
                    clip);
            }
        }

        [Fact]
        public void GameAnimationBinLinksFindNestedDataPathFromResolvedClipHash()
        {
            const string expected = "data/characters/seraphine/skins/skin69/animations/seraphine_skin69_spell1.anm";
            var resource = new BinTreeStruct(
                0,
                Fnv1a.HashLower("AnimationResourceData"),
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), XxHash64Ext.Hash(expected))
                });
            var clip = new BinTreeStruct(0, Fnv1a.HashLower("AtomicClipData"), new[] { resource });
            var map = new BinTreeMap(
                Fnv1a.HashLower("mClipDataMap"),
                BinPropertyType.Hash,
                BinPropertyType.Struct,
                new[]
                {
                    new KeyValuePair<BinTreeProperty, BinTreeProperty>(
                        new BinTreeHash(0, Fnv1a.HashLower("spell1")),
                        clip)
                });
            var wrapper = new BinTreeStruct(0, Fnv1a.HashLower("Wrapper"), new BinTreeProperty[] { map });
            var tree = new BinTree(
                new[] { new BinTreeObject(1, Fnv1a.HashLower("Container"), new BinTreeProperty[] { wrapper }) },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()), null, hash =>
                hash == Fnv1a.HashLower("spell1") ? "spell1" : null);
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameAnimationBinLinksKeepLegacyStringPaths()
        {
            const string expected = "assets/characters/seraphine/skins/skin69/animations/spell1.anm";
            var resource = new BinTreeStruct(
                0,
                Fnv1a.HashLower("AnimationResourceData"),
                new BinTreeProperty[] { new BinTreeString(Fnv1a.HashLower("mAnimationFilePath"), expected) });
            var clip = new BinTreeStruct(0, Fnv1a.HashLower("AtomicClipData"), new[] { resource });
            var map = new BinTreeMap(
                Fnv1a.HashLower("mClipDataMap"),
                BinPropertyType.Hash,
                BinPropertyType.Struct,
                new[]
                {
                    new KeyValuePair<BinTreeProperty, BinTreeProperty>(new BinTreeHash(0, Fnv1a.HashLower("spell1")), clip)
                });
            var tree = new BinTree(
                new[] { new BinTreeObject(1, Fnv1a.HashLower("AnimationGraphData"), new BinTreeProperty[] { map }) },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameAnimationBinLinksReuseContextualPrefixes()
        {
            const string expected = "assets/characters/seraphine/skins/skin69/animations/p_spell1_to_idle.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/seraphine/skins/skin10/animations/spell1_to_idle.anm",
                "assets/characters/seraphine/skins/skin10/animations/p_spell1_to_run.anm",
                "assets/characters/seraphine/skins/skin10/animations/spell1_to_run.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("p_spell1_to_idle", XxHash64Ext.Hash(expected))),
                "data/characters/seraphine/animations/skin69.bin",
                "Seraphine.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void AnimationContainersPrioritizeBaseRightAfterSource()
        {
            string[] ordered = GameHashGuesser
                .OrderAnimationContainers("skin0", new[] { "skin24", "base", "skin01", "skin58", "themes" })
                .ToArray();

            Assert.Equal("base", ordered[0]);
            Assert.Equal(new[] { "base", "skin01", "skin24", "skin58", "themes" }, ordered);
        }

        [Fact]
        public void AnimationContainersKeepNumericProximityWithoutSourceNumber()
        {
            string[] ordered = GameHashGuesser
                .OrderAnimationContainers("starnemesis", new[] { "skin24", "base", "skin01" })
                .ToArray();

            Assert.Equal("base", ordered[0]);
        }

        [Fact]
        public void NormalizationPreservesLongRiotCandidates()
        {
            string candidate = "assets/" + new string('a', 600) + ".bin";

            Assert.Equal(candidate, PathUtils.NormalizePath(candidate));
        }

        [Fact]
        public void CommonWadTextDecoderMatchesUtf8SigAndRejectsInvalidUtf8()
        {
            byte[] text = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("café")).ToArray();

            Assert.True(HashGuesser.TryDecodeWadText(text, out string decoded));
            Assert.Equal("café", decoded);
            Assert.False(HashGuesser.TryDecodeWadText(new byte[] { 0xff, 0xfe }, out _));
        }

        [Fact]
        public void LcuGrepSkipsTheWholeChunkWhenUtf8IsInvalid()
        {
            const string hiddenPath = "plugins/rcp-fe-test/global/default/hidden.js";
            byte[] path = Encoding.ASCII.GetBytes(hiddenPath);
            byte[] data = new byte[path.Length + 1];
            data[0] = 0xFF;
            path.CopyTo(data, 1);
            var engine = CreateEngine(HashGuessDomain.Lcu, hiddenPath);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);

            guesser.GrepWad(engine, data, "init.js", "test.wad", 1);

            Assert.Equal(1, engine.RemainingUnknownCount);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void LcuMalformedJsonContinuesGeneralGrepWithoutAConfiguredLogger()
        {
            const string expected = "plugins/rcp-fe-test/global/default/hidden.js";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);
            byte[] data = Encoding.UTF8.GetBytes("{\"broken\":,\"path\":\"plugins/rcp-fe-test/global/default/hidden.js\"}");

            guesser.GrepWad(engine, data, "broken.json", "test.wad", 1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameFallbackMatchesCdtbNonOverlappingRanges()
        {
            const string nestedPath = "data/nested.bin";
            var engine = CreateEngine(HashGuessDomain.Game, nestedPath);
            var guesser = new GameHashGuesser();

            guesser.GrepFile(engine, data: Encoding.ASCII.GetBytes("ASSETS/root/DATA/nested.bin"));

            Assert.Equal(1, engine.RemainingUnknownCount);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void GameImageAutoAtlasResolvesEmbeddedSpritesAndIconPaths()
        {
            const string expected1 = "assets/items/icons2d/autoatlas/largeicons/1001_class_t1_bootsofspeed.png";
            const string expected2 = "assets/items/icons2d/autoatlas/largeicons/1040_obsidianedge.png";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/items/icons2d/1001_class_t1_bootsofspeed.png",
                "assets/items/icons2d/1040_obsidianedge.dds"
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>
            {
                XxHash64Ext.Hash(expected1),
                XxHash64Ext.Hash(expected2)
            });

            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            writer.Write(new byte[] { 0x49, 0x4D, 0x41, 0x41 }); // IMAA
            writer.Write((uint)2); // version 2
            writer.Write((ulong)0x1111); // tex0
            writer.Write((ulong)0x2222); // tex1
            writer.Write((uint)2); // count = 2
            writer.Write(XxHash64Ext.Hash(expected1));
            writer.Write(0.1f); writer.Write(0.1f); writer.Write(0.2f); writer.Write(0.2f);
            writer.Write((uint)0);
            writer.Write(XxHash64Ext.Hash(expected2));
            writer.Write(0.3f); writer.Write(0.3f); writer.Write(0.4f); writer.Write(0.4f);
            writer.Write((uint)0);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(ms.ToArray()),
                "assets/items/icons2d/autoatlas/largeicons/atlas_info.bin",
                "Global.wad.client",
                0xabcdef1234567890);

            Assert.Equal(2, engine.Matches.Count);
            Assert.Equal(expected1, engine.Matches[XxHash64Ext.Hash(expected1)].Path);
            Assert.Equal(expected2, engine.Matches[XxHash64Ext.Hash(expected2)].Path);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameImageAutoAtlasResolvesSmallIconsAndDynamicVariants()
        {
            const string expected1 = "assets/items/icons2d/autoatlas/smallicons/2003_healthpotion_64px.milkshake_env.dds";
            const string expected2 = "assets/items/icons2d/autoatlas/smallicons/strawberry/9308_riven_weapon.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/items/icons2d/2003_healthpotion_64px.milkshake_env.dds",
                "assets/items/icons2d/autoatlas/smallicons/strawberry/9308_riven_weapon.tex"
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>
            {
                XxHash64Ext.Hash(expected1),
                XxHash64Ext.Hash(expected2)
            });

            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            writer.Write(new byte[] { 0x49, 0x4D, 0x41, 0x41 }); // IMAA
            writer.Write((uint)2); // version 2
            writer.Write((ulong)0x1111); // tex0
            writer.Write((ulong)0x2222); // tex1
            writer.Write((uint)2); // count = 2
            writer.Write(XxHash64Ext.Hash(expected1));
            writer.Write(0.1f); writer.Write(0.1f); writer.Write(0.2f); writer.Write(0.2f);
            writer.Write((uint)0);
            writer.Write(XxHash64Ext.Hash(expected2));
            writer.Write(0.3f); writer.Write(0.3f); writer.Write(0.4f); writer.Write(0.4f);
            writer.Write((uint)0);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(ms.ToArray()),
                "assets/items/icons2d/autoatlas/smallicons/atlas_info.bin",
                "Global.wad.client",
                0xabcdef1234567890);

            Assert.Equal(2, engine.Matches.Count);
            Assert.Equal(expected1, engine.Matches[XxHash64Ext.Hash(expected1)].Path);
            Assert.Equal(expected2, engine.Matches[XxHash64Ext.Hash(expected2)].Path);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GameImageAutoAtlasResolvesUiTexturesAndHudNamesBesideKnownSprites(bool spriteUnknown)
        {
            const ulong texture0 = 0x084d469a6a6025a0;
            const ulong texture1 = 0xbc84284dd2f565a7;
            const ulong sprite = 0xecf2967b525df574;
            const string spritePath = "assets/ux/narrativebarks/cherry/senna_circle_0.png";
            const string knownSpritePath = "assets/ux/narrativebarks/cherry/portrait_elise_34.png";
            const string atlasPath = "clientstates/gameplay/ux/lol/kiwi/modesobjectives";
            ulong atlasHash = XxHash64Ext.Hash(atlasPath);
            var known = new List<string> { knownSpritePath, "assets/characters/senna/hud/senna_circle_0.dds", atlasPath };
            if (!spriteUnknown) known.Add(spritePath);
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, known));
            var pending = new HashSet<ulong> { texture0, texture1 };
            if (spriteUnknown) pending.Add(sprite);
            var engine = new HashGuessEngine(HashGuessDomain.Game, pending);

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                writer.Write("IMAA"u8);
                writer.Write(2u);
                writer.Write(texture0);
                writer.Write(texture1);
                writer.Write(2u);
                foreach (ulong hash in new[] { XxHash64Ext.Hash(knownSpritePath), sprite })
                {
                    writer.Write(hash);
                    writer.Write(0f); writer.Write(0f); writer.Write(1f); writer.Write(1f);
                    writer.Write(0u);
                }
            }

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()),
                atlasPath + ".bin", "UI.wad.client", atlasHash);

            const string prefix = "uiautoatlas/clientstates/gameplay/ux/lol/kiwi/modesobjectives/";
            Assert.Equal(prefix + "atlas_0.tex", engine.Matches[texture0].Path);
            Assert.Equal(prefix + "atlas_1.tex", engine.Matches[texture1].Path);
            if (spriteUnknown) Assert.Equal(spritePath, engine.Matches[sprite].Path);
            Assert.Equal(spriteUnknown ? 3 : 2, engine.Matches.Count);
            Assert.Empty(engine.UnknownHashes);
            Assert.All(engine.Matches.Values, match =>
            {
                Assert.Equal("UI.wad.client", match.SourceWadPath);
                Assert.Equal(atlasHash, match.SourceChunkHash);
            });
        }


        [Fact]
        public void TestFromWadsExtractsSmallIconsSprites()
        {
            string globalWad = @"C:\Riot Games\League of Legends (PBE)\Game\DATA\FINAL\Global.wad.client";
            if (!File.Exists(globalWad))
                globalWad = @"C:\Riot Games\League of Legends\Game\DATA\FINAL\Global.wad.client";
            if (!File.Exists(globalWad)) return;

            var guesser = new GameHashGuesser();
            var inventory = guesser.FromWads(new[] { globalWad }, CancellationToken.None);

            // Sprite hash 0x00676bcb6e800d01 from PBE smallicons atlas_info.bin
            ulong spriteHash1 = 0x00676bcb6e800d01;
            Assert.True(inventory.Hashes.Contains(spriteHash1), "FromWads failed to include sprite 0x00676bcb6e800d01 from PBE smallicons");
            Assert.True(inventory.Hashes.Count > 400, $"Expected > 400 hashes in inventory, got {inventory.Hashes.Count}");
        }

        [Theory]
        [InlineData("assets/items/icons2d/autoatlas/largeicons/atlas_info.bin")]
        [InlineData("ux/fonts/css/stylesheet")]
        public void GameFromWadsExtractsImageAutoAtlasSprites(string atlasPath)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string wadPath = Path.Combine(directory, "Global.wad.client");
            ulong spriteHash1 = 0x1234567890abcdef;
            ulong spriteHash2 = 0xfedcba0987654321;

            using var ms = new MemoryStream();
            using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(new byte[] { 0x49, 0x4D, 0x41, 0x41 }); // IMAA
                writer.Write((uint)2); // version
                writer.Write((ulong)0x1111); // tex0
                writer.Write((ulong)0x2222); // tex1
                writer.Write((uint)2); // count
                writer.Write(spriteHash1);
                writer.Write(0.1f); writer.Write(0.1f); writer.Write(0.2f); writer.Write(0.2f);
                writer.Write((uint)0);
                writer.Write(spriteHash2);
                writer.Write(0.3f); writer.Write(0.3f); writer.Write(0.4f); writer.Write(0.4f);
                writer.Write((uint)0);
            }
            byte[] imaaData = ms.ToArray();

            var entries = new[]
            {
                new WadBakeEntry(
                    atlasPath,
                    () => new MemoryStream(imaaData),
                    WadChunkCompression.None)
            };
            WadBuilder.Bake(entries, wadPath, new WadBakeSettings());

            try
            {
                var guesser = new GameHashGuesser();
                var inventory = guesser.FromWads(new[] { wadPath }, CancellationToken.None);

                Assert.Contains(spriteHash1, inventory.Hashes);
                Assert.Contains(spriteHash2, inventory.Hashes);
                Assert.Contains(XxHash64Ext.Hash(atlasPath), inventory.Hashes);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void LcuFromWadsExtractsChunksDirectlyWithoutAtlasOverhead()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string wadPath = Path.Combine(directory, "rcp-fe-lol-test.wad");

            const string path1 = "plugins/rcp-fe-lol-test/global/default/app.js";
            const string path2 = "plugins/rcp-fe-lol-test/global/default/manifest.json";
            var entries = new[]
            {
                new WadBakeEntry(path1, () => new MemoryStream(Encoding.UTF8.GetBytes("console.log('hi');")), WadChunkCompression.None),
                new WadBakeEntry(path2, () => new MemoryStream(Encoding.UTF8.GetBytes("{\"name\":\"test\"}")), WadChunkCompression.None)
            };
            WadBuilder.Bake(entries, wadPath, new WadBakeSettings());

            try
            {
                var guesser = new LcuHashGuesser(Array.Empty<string>(), null);
                var inventory = guesser.FromWads(new[] { wadPath }, CancellationToken.None);

                Assert.Equal(2, inventory.Hashes.Count);
                Assert.Contains(XxHash64Ext.Hash(path1), inventory.Hashes);
                Assert.Contains(XxHash64Ext.Hash(path2), inventory.Hashes);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void LcuMirrorDirectoriesDiscoversMirroredPaths()
        {
            const string knownPath = "plugins/rcp-fe-lol-static-assets/global/default/images/aram-wardrobe/open-lock.png";
            const string expectedTarget = "plugins/rcp-fe-lol-static-assets/global/default/aram-wardrobe/open-lock.png";
            ulong targetHash = XxHash64Ext.Hash(expectedTarget);

            var guesser = new LcuHashGuesser(new[] { knownPath }, null);
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, new HashSet<ulong> { targetHash });

            int checkedCount = guesser.MirrorDirectories(engine, CancellationToken.None);

            Assert.True(checkedCount > 0);
            Assert.True(engine.Matches.ContainsKey(targetHash));
            Assert.Equal(expectedTarget, engine.Matches[targetHash].Path);
        }

        [Fact]
        public void LcuGuessPatternsDiscoversSanctumAndTrackerPaths()
        {
            const string sanctumTarget = "plugins/rcp-fe-lol-static-assets/global/default/sanctum/card-frame-tier1-back.svg";
            const string trackerTarget = "plugins/rcp-fe-lol-static-assets/global/default/reward-tracker/current-left.svg";
            ulong sanctumHash = XxHash64Ext.Hash(sanctumTarget);
            ulong trackerHash = XxHash64Ext.Hash(trackerTarget);

            var guesser = new LcuHashGuesser(Array.Empty<string>(), null);
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, new HashSet<ulong> { sanctumHash, trackerHash });

            guesser.GuessPatterns(engine, CancellationToken.None);

            Assert.True(engine.Matches.ContainsKey(sanctumHash));
            Assert.Equal(sanctumTarget, engine.Matches[sanctumHash].Path);
            Assert.True(engine.Matches.ContainsKey(trackerHash));
            Assert.Equal(trackerTarget, engine.Matches[trackerHash].Path);
        }

        [Fact]
        public void LcuBuildMediaSwordlistExtractsTokensFromWebmAndOggPaths()
        {
            var paths = new[]
            {
                "plugins/rcp-fe-lol-static-assets/global/default/videos/ranked/tier-promotion-to-gold.webm",
                "plugins/rcp-fe-lol-static-assets/global/default/sounds/honor/sfx-honor-vote-outro.ogg",
                "plugins/rcp-fe-lol-static-assets/global/default/images/icon.png"
            };

            var guesser = new LcuHashGuesser(paths, null);
            var words = guesser.BuildMediaSwordlist();

            Assert.Contains("tier", words);
            Assert.Contains("promotion", words);
            Assert.Contains("gold", words);
            Assert.Contains("honor", words);
            Assert.Contains("outro", words);
            Assert.DoesNotContain("icon", words);
        }

        [Fact]
        public void LcuEvidenceFamiliesDiscoverChampionChromaNumericPaths()
        {
            const string known = "plugins/rcp-be-lol-game-data/global/default/v1/champion-chroma-images/60028/60028302.png";
            const string expected = "plugins/rcp-be-lol-game-data/global/default/v1/champion-chroma-images/60028/60028303.png";
            var guesser = new LcuHashGuesser(new[] { known }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);

            int checkedCount = guesser.GuessEvidenceFamilies(engine, CancellationToken.None);

            Assert.True(checkedCount > 0);
            AssertResolved(engine, expected);
            Assert.Equal(HashGuessStrategy.LcuPattern, engine.Matches.Values.Single().Strategy);
        }

        [Fact]
        public void LcuUniversalPluginModifierAttackDiscoversModifierVariants()
        {
            const string basePath = "plugins/rcp-fe-lol-store/global/default/images/button.png";
            const string expectedTarget = "plugins/rcp-fe-lol-store/global/default/images/button-hover.png";
            ulong targetHash = LeagueToolkit.Hashing.XxHash64Ext.Hash(expectedTarget);

            var guesser = new LcuHashGuesser(new[] { basePath }, null);
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, new HashSet<ulong> { targetHash });

            int checkedCount = guesser.UniversalPluginModifierAttack(engine, CancellationToken.None);

            Assert.True(checkedCount > 0);
            Assert.True(engine.Matches.ContainsKey(targetHash));
            Assert.Equal(expectedTarget, engine.Matches[targetHash].Path);
        }

        [Fact]
        public void LcuRunScopedPluginAttacksDiscoversIntraPluginAssets()
        {
            var known = new[]
            {
                "plugins/rcp-fe-lol-store/global/default/storefront/addon/public/img/silvershields.svg",
                "plugins/rcp-fe-lol-store/global/default/storefront/addon/public/img/sprite-source/lcu-sale.png",
                "plugins/rcp-fe-lol-loot/global/default/assets/loot_item_icons/chest_10.png"
            };

            const string expectedTarget = "plugins/rcp-fe-lol-store/global/default/storefront/addon/public/img/sprite-source/silvershields.svg";
            ulong targetHash = LeagueToolkit.Hashing.XxHash64Ext.Hash(expectedTarget);

            var guesser = new LcuHashGuesser(known, null);
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, new HashSet<ulong> { targetHash });

            int checkedCount = guesser.RunScopedPluginAttacks(engine, null, CancellationToken.None);

            Assert.True(checkedCount > 0);
            Assert.True(engine.Matches.ContainsKey(targetHash));
            Assert.Equal(expectedTarget, engine.Matches[targetHash].Path);
        }

        [Fact]
        public void GameFallbackRequiresContentAfterThePrefixLikeCdtbRegex()
        {
            const string barePrefix = "assets/";
            var engine = CreateEngine(HashGuessDomain.Game, barePrefix);
            var guesser = new GameHashGuesser();

            guesser.GrepFile(engine, data: Encoding.ASCII.GetBytes("ASSETS/\0"));

            Assert.Equal(1, engine.RemainingUnknownCount);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void GameBinGrepRejectsNonAsciiPathsLikeCdtb()
        {
            const string replacementPath = "assets/test?.bin";
            byte[] path = Encoding.ASCII.GetBytes("ASSETS/test?.bin");
            path[11] = 0xFF;
            byte[] data = new byte[path.Length + 2];
            data[0] = (byte)path.Length;
            path.CopyTo(data, 2);
            var engine = CreateEngine(HashGuessDomain.Game, replacementPath);
            var guesser = new GameHashGuesser();

            guesser.GrepWad(engine, data, "data/test.bin", "test.wad.client", 1);

            Assert.Equal(1, engine.RemainingUnknownCount);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void GamePreloadUsesCdtbExclusiveBranchingForTroyReferences()
        {
            const string rawTroy = "particles/test.troy";
            const string expected = "data/shared/particles/particles/test.troybin";
            byte[] data = Encoding.ASCII.GetBytes("Name=\"particles/test.troy\"");
            var expectedEngine = CreateEngine(HashGuessDomain.Game, expected);
            var rawEngine = CreateEngine(HashGuessDomain.Game, rawTroy);
            var guesser = new GameHashGuesser();

            guesser.GrepWad(expectedEngine, data, "data/shared/test.preload", "test.wad.client", 1);
            guesser.GrepWad(rawEngine, data, "data/shared/test.preload", "test.wad.client", 1);

            AssertResolved(expectedEngine, expected);
            Assert.Equal(1, rawEngine.RemainingUnknownCount);
            Assert.Empty(rawEngine.Matches);
        }

        [Fact]
        public void GameUsesTextureTokensForObservedShaderFamiliesAndDatedBanners()
        {
            string year = DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            const string shader = "assets/shaders/hlsl/fx/fx";
            const string banner = "assets/esports/sponsoredbanners/secret/orbit_";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                shader + "glow.ps-dx11", shader + "glow.ps-dx11_0",
                banner + year + "_logo.tex", "assets/ux/card_halftone.png", "assets/props/blue_trophy_large.tex"
            }));
            var shaders = CreateEngine(HashGuessDomain.Game, shader + "halftone.ps-dx11", shader + "halftone.ps-dx11_0");
            Assert.Equal(game.GuessShaderVariants(shaders, CancellationToken.None), shaders.CheckedCandidates);
            Assert.Empty(shaders.UnknownHashes);
            var banners = CreateEngine(HashGuessDomain.Game, banner + year + "_trophy.tex");
            Assert.Equal(game.GuessEsportsBanners(banners, null, CancellationToken.None), banners.CheckedCandidates);
            Assert.Empty(banners.UnknownHashes);
        }

        [Fact]
        public void TestShaderStep500IsMatched()
        {
            const string expected = "assets/shaders/generated/shaders/skinnedmesh/hkg_outline.ps-dx11_500";
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            var guesser = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/shaders/generated/shaders/skinnedmesh/hkg_outline.ps" }));

            guesser.GuessShaderVariants(engine, CancellationToken.None);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GamePreloadAddsOnlyTheContextualPreloadForOrdinaryNames()
        {
            const string rawName = "logic/test";
            const string expected = "data/shared/logic/test.preload";
            byte[] data = Encoding.ASCII.GetBytes("Name=\"logic/test\"");
            var expectedEngine = CreateEngine(HashGuessDomain.Game, expected);
            var rawEngine = CreateEngine(HashGuessDomain.Game, rawName);
            var guesser = new GameHashGuesser();

            guesser.GrepWad(expectedEngine, data, "data/shared/test.preload", "test.wad.client", 1);
            guesser.GrepWad(rawEngine, data, "data/shared/test.preload", "test.wad.client", 1);

            AssertResolved(expectedEngine, expected);
            Assert.Equal(1, rawEngine.RemainingUnknownCount);
            Assert.Empty(rawEngine.Matches);
        }

        [Fact]
        public void HashFileCachesAndAutomaticallyReloadsChangedKnownPaths()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "0000000000000001 Assets/Test.bin\n");
                var hashFile = new HashFile(HashGuessDomain.Game, path);

                Assert.Equal("assets/test.bin", Assert.Single(hashFile.Load()).Value);
                File.WriteAllText(path, "0000000000000002 Assets/Changed.bin\n");
                Assert.Equal("assets/changed.bin", Assert.Single(hashFile.Load()).Value);
                Assert.Equal("assets/changed.bin", Assert.Single(hashFile.Load(force: true)).Value);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void SpecializedGuessersOwnCharacterAndCrossDomainStrategies()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/hud/ahri_square.dds"
            }));
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/assets/characters/ahri/hud/ahri_square.png"
            }), null);

            const string expectedCharacter = "data/characters/ahri/skins/base/ahri.skn";
            var characterEngine = CreateEngine(HashGuessDomain.Game, expectedCharacter);
            int checkedCharacters = game.GuessCharactersFiles(characterEngine, CancellationToken.None);
            AssertResolved(characterEngine, expectedCharacter);
            Assert.True(checkedCharacters > 0);

            const string expectedCharacterTexture = "assets/characters/ahri/hud/ahri_square.dds";
            var textureEngine = CreateEngine(HashGuessDomain.Game, expectedCharacterTexture);
            game.GuessCharactersFiles(textureEngine, CancellationToken.None);
            AssertResolved(textureEngine, expectedCharacterTexture);
            const string expectedCrossDomain = "plugins/rcp-be-lol-game-data/global/default/assets/characters/ahri/hud/ahri_square.png";
            var crossDomainEngine = CreateEngine(HashGuessDomain.Lcu, expectedCrossDomain);
            int checkedCrossDomain = lcu.GuessFromGameHashes(crossDomainEngine, game, CancellationToken.None);
            AssertResolved(crossDomainEngine, expectedCrossDomain);
            Assert.True(checkedCrossDomain > 0);
            var gameCrossDomainEngine = CreateEngine(HashGuessDomain.Game, expectedCharacterTexture);
            int checkedGameCrossDomain = game.GuessFromLcuHashes(gameCrossDomainEngine, lcu, CancellationToken.None);
            AssertResolved(gameCrossDomainEngine, expectedCharacterTexture);
            Assert.True(checkedGameCrossDomain > 0);
        }

        [Fact]
        public void CrossDomainBasicCandidatesContainEveryCdtbRule()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/game/source.dds",
                "assets/game/texture.tex",
                "data/game/config.json",
                "assets/game/already.png"
            }));
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/assets/client/icon.png",
                "plugins/rcp-be-lol-game-data/global/default/data/client/config.json",
                "plugins/rcp-be-lol-game-data/global/default/assets/client/already.dds"
            }), null);

            const string sourcePng = "plugins/rcp-be-lol-game-data/global/default/assets/game/source.png";
            const string sourceJpg = "plugins/rcp-be-lol-game-data/global/default/assets/game/source.jpg";
            const string config = "plugins/rcp-be-lol-game-data/global/default/data/game/config.json";
            const string webp = "plugins/rcp-be-lol-game-data/global/default/assets/game/source.webp";
            const string texture = "plugins/rcp-be-lol-game-data/global/default/assets/game/texture";
            var lcuEngine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                new[] { sourcePng, sourceJpg, config, webp, texture + ".png", texture + ".jpg" }.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            int lcuCheckedCandidates = lcu.GuessFromGameHashes(lcuEngine, game, CancellationToken.None);
            Assert.Equal(1, lcuEngine.RemainingUnknownCount);
            Assert.Contains(lcuEngine.Matches.Values, match => match.Path == sourcePng);
            Assert.Contains(lcuEngine.Matches.Values, match => match.Path == sourceJpg);
            Assert.Contains(lcuEngine.Matches.Values, match => match.Path == config);
            Assert.DoesNotContain(lcuEngine.Matches.Values, match => match.Path == webp);
            Assert.Equal(5, lcuCheckedCandidates);

            string[] expectedGameCandidates = { "assets/client/icon.dds", "assets/client/icon.tex", "assets/client/icon.png", "data/client/config.json" };
            var gameEngine = new HashGuessEngine(
                HashGuessDomain.Game,
                expectedGameCandidates
                    .Append("assets/client/already.dds")
                    .Select(path => XxHash64Ext.Hash(path))
                    .ToHashSet());
            int gameCheckedCandidates = game.GuessFromLcuHashes(gameEngine, lcu, CancellationToken.None);
            Assert.Equal(1, gameEngine.RemainingUnknownCount);
            Assert.Equal(4, gameCheckedCandidates);
            Assert.All(expectedGameCandidates, expected =>
                Assert.Contains(gameEngine.Matches.Values, match => match.Path == expected));
            Assert.DoesNotContain(gameEngine.Matches.Values, match => match.Path == "assets/client/already.dds");
        }

        [Theory]
        [InlineData("PROP", true, "bin")]
        [InlineData("PreLoad", true, "preload")]
        [InlineData("  {\"value\":1}", true, "json")]
        [InlineData("  {\"value\":1}", false, "")]
        public void UnknownChunkExtensionsAreInferredWithoutAnotherWadRead(string content, bool detectJson, string expected)
        {
            byte[] data = Encoding.UTF8.GetBytes(content);

            string extension = HashGuessingService.InferChunkExtension(data, detectJson);

            Assert.Equal(expected, extension);
        }

        [Fact]
        public void GameCrossDomainPhaseDoesNotRepeatOtherBasicAttacks()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/game/source.dds" }));
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/assets/client/icon.png"
            }), null);
            var engine = CreateEngine(HashGuessDomain.Game, "assets/unrelated.bin");

            int checkedCandidates = game.GuessFromLcuHashes(engine, lcu, CancellationToken.None);

            Assert.Equal(3, checkedCandidates);
        }

        [Theory]
        [InlineData("png", 2, false)]
        [InlineData("png", 3, true)]
        [InlineData("jpg", 2, false)]
        [InlineData("jpg", 3, true)]
        public void GameCrossDomainOriginalImageRespectsCandidateBudget(string extension, int budget, bool resolves)
        {
            string image = $"assets/ux/icons/new_icon.{extension}";
            var game = new GameHashGuesser();
            var lcu = new LcuHashGuesser(new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/" + image
            }, null);
            var engine = CreateEngine(HashGuessDomain.Game, image);

            int attempts = game.GuessFromLcuHashes(engine, lcu, CancellationToken.None, budget);

            Assert.Equal(budget, attempts);
            Assert.Equal((long)attempts, engine.CheckedCandidates);
            Assert.Equal(resolves, engine.Matches.ContainsKey(XxHash64Ext.Hash(image)));
            Assert.All(engine.Matches.Values, match => Assert.Equal(HashGuessStrategy.CrossDomainGame, match.Strategy));
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        public void GameCrossDomainTexGuessRespectsCandidateBudget(int budget, bool resolves)
        {
            const string texture = "assets/ux/kiwi/augments/icons/mercysstrike_small.tex";
            var game = new GameHashGuesser();
            var lcu = new LcuHashGuesser(new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/assets/ux/kiwi/augments/icons/mercysstrike_small.png"
            }, null);
            var engine = CreateEngine(HashGuessDomain.Game, texture);

            int attempts = game.GuessFromLcuHashes(engine, lcu, CancellationToken.None, budget);

            Assert.Equal(budget, attempts);
            Assert.Equal((long)attempts, engine.CheckedCandidates);
            Assert.Equal(resolves, engine.Matches.ContainsKey(XxHash64Ext.Hash(texture)));
        }

        [Fact]
        public void CommonNumberAndExtensionStrategiesRemainAvailableToBothDomains()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon1.dds",
                "assets/test/icon2.png"
            }));

            Assert.Contains(game.SubstituteNumbers(3), candidate => candidate.Path == "assets/test/icon2.dds");
            var extensionEngine = CreateEngine(HashGuessDomain.Game, "assets/test/icon1.png");
            int checkedExtensions = game.SubstituteExtensions(extensionEngine, CancellationToken.None);
            AssertResolved(extensionEngine, "assets/test/icon1.png");
            Assert.True(checkedExtensions > 0);
        }

        [Fact]
        public void CommonDirectoryAndBasenameSubstitutionMatchesCdtbBehavior()
        {
            const string expected = "assets/ui/icon.png";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/ui/existing.json",
                "other/icon.png"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            Assert.Contains("assets", game.DirectoryList());
            Assert.Contains("assets/ui", game.DirectoryList());
            int lastProgress = 0;
            int checkedCandidates = game.SubstituteBasenames(
                engine,
                CancellationToken.None,
                progress: count => lastProgress = count);

            AssertResolved(engine, expected);
            Assert.Equal(checkedCandidates, lastProgress);
        }

        [Theory]
        [InlineData(1, 2, "assets/ui/old_icon.png", "assets/ui/red_blue_icon.png")]
        [InlineData(2, 1, "assets/ui/old-value_icon.png", "assets/ui/new_icon.png")]
        public void GenericBasenameWordSubstitutionSupportsArbitraryOldAndNewCounts(
            int oldWordCount,
            int newWordCount,
            string knownPath,
            string expected)
        {
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { knownPath }));

            game._SubstituteBasenameWords(
                engine,
                new[] { knownPath },
                new[] { "red", "blue", "new" },
                oldWordCount,
                newWordCount,
                CancellationToken.None);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void BannerGuessUsesAttestedCompoundVocabulary()
        {
            const string expected = "assets/esports/sponsoredbanners/secret/lpl_li-ning.tex";
            const string outsideBanner = "assets/characters/outsider/outsider_special.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/esports/sponsoredbanners/secret/lpl_2024.tex",
                "assets/esports/sponsoredbanners/secret/lpl_li_ning.tex",
                "assets/esports/sponsoredbanners/secret/lec_blue.tex",
                outsideBanner
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>
            {
                XxHash64Ext.Hash(expected),
                XxHash64Ext.Hash(outsideBanner)
            });

            int checkedCandidates = game.GuessEsportsBanners(engine, null, CancellationToken.None);

            Assert.True(checkedCandidates > 0);
            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Contains(XxHash64Ext.Hash(outsideBanner), engine.UnknownHashes);
            Assert.Equal(HashGuessStrategy.BannerVariant, Assert.Single(engine.Matches).Value.Strategy);
        }

        [Fact]
        public void BannerVocabularyKeepsYearsShortTokensAndRelativeDirectoryWords()
        {
            var words = GameHashGuesser.BuildEsportsBannerWordlist(new[]
            {
                @"ASSETS\Esports\SponsoredBanners\Region\2026\r_1_sponsor-brand.tex",
                "assets/esports/sponsoredbanners/region/2026/r_1_sponsor-brand.dds",
                "assets/characters/outsider/forbidden_word.tex"
            });
            Assert.Equal(new[] { "1", "2025", "2026", "25", "26", "brand", "esports", "ewc", "first", "fst", "hepsiburada", "kitkat", "lcp", "lol", "lta", "msi", "portuguesa", "r", "region", "sponsor", "stand", "tsl", "v1", "v2", "v3" },
                words.Order(StringComparer.Ordinal));
            Assert.Equal(words.Count, words.Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void BannerGuessCombinesObservedEventsWithNumberedAndSingularSponsors()
        {
            const string root = "assets/esports/sponsoredbanners/future/";
            string year = DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                root + "orbit.tex", root + "second_moons.tex", root + "third_nebula.tex"
            }));
            string numbered = root + "orbit_nebula7.tex";
            string singular = root + $"orbit_{year}_moon.tex";
            var engine = CreateEngine(HashGuessDomain.Game, numbered, singular);
            int checks = game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal(checks, engine.CheckedCandidates);
            Assert.Empty(engine.UnknownHashes);
            Assert.All(engine.Matches.Values, match =>
            {
                Assert.Equal(HashGuessStrategy.BannerVariant, match.Strategy);
                Assert.Equal("GAME Banner: sponsor suffixes", match.SourceWadPath);
            });
        }

        [Fact]
        public void BannerGuessDerivesShortCodesOnEitherSideOfTheYear()
        {
            string year = DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            const string root = "assets/esports/sponsoredbanners/future/orbit_";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                root + year + "_sun.tex", root + year + "_moon.tex",
                root + "bqyyz.tex", root + "akjxx.tex"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, root + year + "_bqyz.tex", root + "akjx_" + year + ".tex");
            Assert.Equal(game.GuessEsportsBanners(engine, null, CancellationToken.None), engine.CheckedCandidates);
            Assert.Empty(engine.UnknownHashes);
            Assert.All(engine.Matches.Values, match => Assert.Equal("GAME Banner: short sponsor codes", match.SourceWadPath));
        }

        [Fact]
        public void BannerEventBudgetPreservesThePreviousVocabularyCoverage()
        {
            const string root = "assets/esports/sponsoredbanners/";
            const string expected = root + "kitkat_aaa.tex";
            var paths = Enumerable.Range(0, 7500)
                .Select(i => root + $"team_brand{i:D5}_logo.tex")
                .Prepend(root + "rarezone_aaa.tex").ToArray();
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, paths));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GuessEsportsBanners(engine, null, CancellationToken.None);

            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Empty(engine.UnknownHashes);
        }

        [Theory]
        [InlineData("fst_acme.tex")]
        [InlineData("ewc_acme_26.tex")]
        [InlineData("lcp_acme_v3.tex")]
        public void BannerEventPatternsKeepTheirPrefixesAndVersions(string name)
        {
            const string root = "assets/esports/sponsoredbanners/";
            string expected = root + name;
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { root + "legacy_acme_2024.tex" }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GuessEsportsBanners(engine, null, CancellationToken.None);

            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Empty(engine.UnknownHashes);
        }

        [Theory]
        [InlineData("portuguesa")]
        [InlineData("msi")]
        [InlineData("2026")]
        [InlineData("hepsiburada")]
        [InlineData("kitkat")]
        [InlineData("tsl")]
        public void BannerFallbackVocabularyWorksWithoutKnownExamples(string word)
        {
            const string root = "assets/esports/sponsoredbanners/secret/";
            string expected = root + "lpl_" + word + ".tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { root + "lpl.tex" }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(expected), 42 });
            game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Equal(HashGuessStrategy.BannerVariant, Assert.Single(engine.Matches).Value.Strategy);
        }

        [Theory]
        [InlineData("r/seed.tex", "r")]
        [InlineData("archive/2026.tex", "2026")]
        public void BannerInsertionUsesShortAndNumericVocabulary(string evidence, string token)
        {
            const string root = "assets/esports/sponsoredbanners/";
            string expected = root + "secret/lpl_" + token + ".tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                root + evidence, root + "secret/lpl.tex"
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(expected), 42 });
            int count = game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Equal(count, engine.CheckedCandidates);
            Assert.Contains(42UL, engine.UnknownHashes);
        }

        [Theory]
        [InlineData("old_label_name")]
        [InlineData("old_label_name_extra")]
        public void BannerBuildListCanReplaceLongNamesWithAnAttestedCompound(string oldName)
        {
            const string root = "assets/esports/sponsoredbanners/secret/";
            const string expected = root + "lec_new_brand.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                root + "lec_" + oldName + ".tex", root + "new_brand.tex"
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(expected), 42 });
            int count = game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
            Assert.Equal(count, engine.CheckedCandidates);
        }

        [Fact]
        public void BannerInsertionDoesNotTruncateRareWordsAfterTheFirstNinetySix()
        {
            const string root = "assets/esports/sponsoredbanners/";
            const string expected = root + "secret/alpha_zzzz.tex";
            var paths = Enumerable.Range(0, 100).Select(index => root + "words/popular" + index + ".tex")
                .Concat(new[] { root + "words/zzzz.tex", root + "secret/alpha.tex" });
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, paths));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(expected), 42 });
            game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal(expected, Assert.Single(engine.Matches).Value.Path);
        }

        [Fact]
        public void BannerBuildListPreservesCompleteNamesAcrossKnownBannerDirectories()
        {
            const string expected = "assets/esports/sponsoredbanners/secret/sponsor_long_special_name_2026.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/esports/sponsoredbanners/sponsor_long_special_name_2026.tex",
                "assets/esports/sponsoredbanners/secret/other.tex"
            }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(expected), 42 });
            game.GuessEsportsBanners(engine, null, CancellationToken.None);
            Assert.Equal("GAME Banner: whole filenames build-list", Assert.Single(engine.Matches).Value.SourceWadPath);
        }

        [Fact]
        public void CommonCheckHelpersAndWordAdditionPreserveCdtbCoverage()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/known.bin" }));
            const string direct = "assets/direct.bin";
            const string many = "assets/many.bin";
            const string text = "assets/text.bin";
            const string xdbg = "assets/xdbg.bin";
            const string inserted = "assets/ui/new-icon.png";

            var directEngine = CreateEngine(HashGuessDomain.Game, direct);
            Assert.True(game.Check(directEngine, direct, HashGuessStrategy.WordlistVariant));
            AssertResolved(directEngine, direct);

            Assert.True(game.IsKnown(new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>()), "assets/known.bin", HashGuessStrategy.WordlistVariant));

            var manyEngine = CreateEngine(HashGuessDomain.Game, many);
            game.CheckIter(manyEngine, new[] { "assets/missing.bin", many }, HashGuessStrategy.WordlistVariant);
            AssertResolved(manyEngine, many);

            var textEngine = CreateEngine(HashGuessDomain.Game, text);
            game.CheckTextList(textEngine, $"assets/missing.bin\n{text}", HashGuessStrategy.WordlistVariant);
            AssertResolved(textEngine, text);

            string xdbgFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(xdbgFile, $"ignored\nhash: \"{xdbg}\"\n");
                var xdbgEngine = CreateEngine(HashGuessDomain.Game, xdbg);
                game.CheckXdbgHashes(xdbgEngine, xdbgFile);
                AssertResolved(xdbgEngine, xdbg);
            }
            finally
            {
                File.Delete(xdbgFile);
            }

            var insertionEngine = CreateEngine(HashGuessDomain.Game, inserted);
            game._AddBasenameWord(
                insertionEngine,
                new[] { "assets/ui/icon.png" },
                new[] { "new" },
                CancellationToken.None);
            AssertResolved(insertionEngine, inserted);
        }

        [Fact]
        public void CheckIterNormalizesWadPathsBeforeHashing()
        {
            const string exactPath = "assets/UI/MixedCase.bin";
            const string canonicalPath = "assets/ui/mixedcase.bin";
            var engine = CreateEngine(HashGuessDomain.Game, canonicalPath);
            var game = new GameHashGuesser();

            game.CheckIter(engine, new[] { exactPath }, HashGuessStrategy.WordlistVariant);

            AssertResolved(engine, canonicalPath);
        }

        [Fact]
        public void CheckIterNormalizesBackslashesAndPreservesDataSoonIdentity()
        {
            const string inputPath = @"DATA_SOON\Characters\Annie\Annie.bin";
            const string canonicalPath = "data_soon/characters/annie/annie.bin";
            var engine = CreateEngine(HashGuessDomain.Game, canonicalPath);
            var game = new GameHashGuesser();

            game.CheckIter(engine, new[] { inputPath }, HashGuessStrategy.WordlistVariant);

            AssertResolved(engine, canonicalPath);
        }

        [Fact]
        public void NumberSubstitutionSupportsExactCdtbPaddingModes()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon12.dds"
            }));

            var fixedWidth = game.GenerateNumberCandidates(3, digits: 2, includeCommonPadding: false).ToList();
            var unpadded = game.GenerateNumberCandidates(3, includeCommonPadding: false).ToList();

            Assert.Contains(fixedWidth, candidate => candidate.Path == "assets/test/icon02.dds");
            Assert.DoesNotContain(fixedWidth, candidate => candidate.Path == "assets/test/icon002.dds");
            Assert.Contains(unpadded, candidate => candidate.Path == "assets/test/icon2.dds");
            Assert.DoesNotContain(unpadded, candidate => candidate.Path == "assets/test/icon02.dds");
        }

        [Fact]
        public void GameSubstituteNumbersChecksFileNameVariantsThroughCommonCore()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon12.dds"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, "assets/test/icon2.dds");

            int checkedCandidates = game.SubstituteNumbers(engine, CancellationToken.None);

            AssertResolved(engine, "assets/test/icon2.dds");
            Assert.True(checkedCandidates > 0);
        }

        [Fact]
        public void GameBasicNumbersIncludeUnpaddedAndD2CdtbPasses()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon12.dds"
            }));

            var engine = CreateEngine(HashGuessDomain.Game, "assets/test/icon2.dds", "assets/test/icon02.dds", "assets/test/icon002.dds");
            game.SubstituteNumbers(engine, CancellationToken.None, maximum: 3);
            game.SubstituteBasicPaddedNumbers(engine, CancellationToken.None, maximum: 3);
            Assert.Equal("assets/test/icon2.dds", engine.Matches[XxHash64Ext.Hash("assets/test/icon2.dds")].Path);
            Assert.Equal("assets/test/icon02.dds", engine.Matches[XxHash64Ext.Hash("assets/test/icon02.dds")].Path);
            Assert.Contains(XxHash64Ext.Hash("assets/test/icon002.dds"), engine.UnknownHashes);
        }

        [Fact]
        public void GameBasicNumbersDoNotRepeatEquivalentTwoDigitCandidates()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon12.dds"
            }));

            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { 42 });
            int unpadded = game.SubstituteNumbers(engine, CancellationToken.None, maximum: 100);
            int padded = game.SubstituteBasicPaddedNumbers(engine, CancellationToken.None, maximum: 100);
            Assert.Equal(110, unpadded + padded);
            Assert.Equal(110L, engine.CheckedCandidates);
        }

        [Fact]
        public void LcuSpecificPluginAndLanguageStrategiesStayInLcuGuesser()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-one/global/en_us/assets/icon.png",
                "plugins/rcp-fe-two/global/default/assets/other.png"
            }), null);

            const string expectedPlugin = "plugins/rcp-fe-two/global/en_us/assets/icon.png";
            var pluginEngine = CreateEngine(HashGuessDomain.Lcu, expectedPlugin);
            int checkedPlugins = lcu.SubstitutePlugin(pluginEngine, CancellationToken.None);
            AssertResolved(pluginEngine, expectedPlugin);
            Assert.True(checkedPlugins > 0);
            const string expectedPbe = "plugins/rcp-fe-one/pbe/default/assets/icon.png";
            var pbeEngine = CreateEngine(HashGuessDomain.Lcu, expectedPbe);
            int checkedPbe = lcu.SubstituteRegionLang(pbeEngine, CancellationToken.None);
            AssertResolved(pbeEngine, expectedPbe);
            Assert.True(checkedPbe > 0);

            const string expectedGlobal = "plugins/rcp-fe-one/global/default/assets/icon.png";
            var globalEngine = CreateEngine(HashGuessDomain.Lcu, expectedGlobal);
            int checkedGlobal = lcu.SubstituteRegionLang(globalEngine, CancellationToken.None);
            AssertResolved(globalEngine, expectedGlobal);
            Assert.True(checkedGlobal > 0);
            const string expectedPattern = "plugins/rcp-fe-lol-perks/global/default/images/construct/8000/environment.jpg";
            var patternEngine = CreateEngine(HashGuessDomain.Lcu, expectedPattern);
            int checkedPatterns = lcu.GuessPatterns(patternEngine, CancellationToken.None);
            AssertResolved(patternEngine, expectedPattern);
            Assert.True(checkedPatterns > 0);
        }

        [Fact]
        public void LcuExtensionSubstitutionUsesEveryKnownPathLikeCdtb()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "root/source.one",
                "plugins/rcp-fe-test/global/default/asset.two"
            }), null);

            const string expected = "root/source.two";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);

            int checkedCandidates = lcu.SubstituteExtensions(engine, CancellationToken.None);

            AssertResolved(engine, expected);
            Assert.True(checkedCandidates > 0);
        }

        [Fact]
        public void GameBasenamePrefixesAreDeduplicatedLikeCdtbSet()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/ui/icon.png" }));

            const string expected = "assets/ui/2x_icon.png";
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            int checkedCandidates = game.CheckBasenamePrefixes(
                engine,
                CancellationToken.None,
                new[] { "2x_", "2x_" });

            AssertResolved(engine, expected);
            Assert.Equal(1, checkedCandidates);
        }

        [Fact]
        public void GameBasenamePrefixesPreserveCoverageAcrossPrefixCollisions()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/ui/icon.png",
                "assets/ui/sd_icon.png"
            }));

            const string expected = "assets/ui/2x_sd_sd_icon.png";
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            int checkedCandidates = game.CheckBasenamePrefixes(
                engine,
                CancellationToken.None,
                new[] { "2x_", "2x_sd_" });

            AssertResolved(engine, expected);
            Assert.Equal(4, checkedCandidates);
        }

        [Fact]
        public void GameBasenamePrefixesHonorBudgetAfterOrdinalDeduplication()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/ui/icon.png",
                "assets/ui/sd_icon.png"
            }));

            const string expected = "assets/ui/2x_sd_icon.png";
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            int checkedCandidates = game.CheckBasenamePrefixes(
                engine,
                CancellationToken.None,
                new[] { "2x_", "2x_sd_" },
                candidateBudget: 2);

            AssertResolved(engine, expected);
            Assert.Equal(2, checkedCandidates);
        }

        [Theory]
        [InlineData("large_alpha_beta.tex", "alpha_beta.tex")]
        [InlineData("alpha_large_beta.dds", "alpha_beta.dds")]
        [InlineData("alpha_beta_large.tex", "alpha_beta.tex")]
        [InlineData("alpha_beta_large.patch_2026.tex", "alpha_beta.patch_2026.tex")]
        [InlineData("alpha_large_beta.anm", "alpha_beta.anm")]
        public void GameBasenameVariantsRemoveOneTokenWithoutChangingFoldersOrDecorations(string source, string target)
        {
            const string folder = "assets/characters/example_name/skins/skin7/";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { folder + source }));
            var engine = CreateEngine(HashGuessDomain.Game, folder + target, "assets/characters/example/skins/skin7/" + target);
            game.RemoveBasenameTokens(engine, CancellationToken.None);
            Assert.Equal(folder + target, Assert.Single(engine.Matches).Value.Path);
        }

        [Fact]
        public void GameBasenameTokenRemovalKeepsSingleTokenFilenamesAndHonorsBudget()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/ui/alpha_beta.tex", "assets/ui/solo.tex" }));
            var engine = CreateEngine(HashGuessDomain.Game, "assets/ui/beta.tex", "assets/ui/alpha.tex", "assets/ui/.tex");
            Assert.Equal(1, game.RemoveBasenameTokens(engine, CancellationToken.None, candidateBudget: 1));
            Assert.Equal("assets/ui/beta.tex", Assert.Single(engine.Matches).Value.Path);
            Assert.Single(engine.Matches);
            Assert.Throws<OperationCanceledException>(() => game.RemoveBasenameTokens(engine, new CancellationToken(true)));
        }

        [Theory]
        [InlineData("solo.tex")]
        [InlineData("_solo.tex")]
        [InlineData("solo_.tex")]
        public void GameBasenameTokenRemovalDoesNotProduceAnEmptyFilename(string filename)
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/ui/" + filename }));
            var engine = CreateEngine(HashGuessDomain.Game, "assets/ui/.tex");
            game.RemoveBasenameTokens(engine, CancellationToken.None);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void GameBasenamePrefixesDoNotRemoveTokens()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/ui/alpha_large_beta.tex" }));
            var engine = CreateEngine(HashGuessDomain.Game, "assets/ui/alpha_beta.tex");
            game.CheckBasenamePrefixes(engine, CancellationToken.None);
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void LcuBuildWordlistUsesFullFilteredPaths()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-lol-home/global/default/navigation/play-button.png",
                "plugins/rcp-be-lol-game-data/global/default/data/characters/ahri/hidden-secret.png",
                "plugins/test/0123456789abcdef0123456789abcdef.json"
            }), null);

            IReadOnlyList<string> words = lcu.BuildWordlist();

            Assert.Contains("navigation", words);
            Assert.Contains("home", words);
            Assert.DoesNotContain("hidden", words);
            Assert.DoesNotContain("secret", words);
            Assert.DoesNotContain("0123456789abcdef0123456789abcdef", words);
        }

        [Fact]
        public void LcuSpecializedWordlistsUseExpectedBasenameFilters()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-lol-home/global/default/menu/main.json",
                "plugins/rcp-fe-lol-home/global/default/menu/home.svg",
                "plugins/rcp-fe-lol-static-assets/global/default/navigation/play.svg",
                "plugins/rcp-fe-lol-static-assets/global/default/navigation/play.png",
                "plugins/rcp-fe-lol-other/global/default/images/logo.svg",
                "plugins/rcp-fe-lol-other/global/default/images/logo.jpg",
                "plugins/rcp-be-other/global/default/menu/other.json"
            }), null);

            IReadOnlyList<string> swordlist = lcu.BuildSwordlist();
            IReadOnlyList<string> sswordlist = lcu.BuildSswordlist();
            IReadOnlyList<string> pngJpgSwordlist = lcu.BuildPngJpgSwordlist();

            Assert.Contains("main", swordlist);
            Assert.DoesNotContain("home", swordlist);
            Assert.DoesNotContain("play", swordlist);
            Assert.DoesNotContain("other", swordlist);

            Assert.Contains("home", sswordlist);
            Assert.Contains("play", sswordlist);
            Assert.Contains("logo", sswordlist);
            Assert.DoesNotContain("main", sswordlist);

            Assert.Contains("play", pngJpgSwordlist);
            Assert.Contains("logo", pngJpgSwordlist);
            Assert.DoesNotContain("main", pngJpgSwordlist);

            Assert.Same(swordlist, lcu.BuildSwordlist());
            Assert.Same(sswordlist, lcu.BuildSswordlist());
            Assert.Same(pngJpgSwordlist, lcu.BuildPngJpgSwordlist());
        }

        [Fact]
        public void LcuCustomRunsScopedPluginAttacks()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-lol-home/global/default/navigation/old-icon.svg",
                "plugins/rcp-fe-lol-home/global/default/navigation/new-icon.svg",
                "plugins/rcp-fe-lol-other/global/default/navigation/old-icon.svg",
                "plugins/rcp-fe-lol-other/global/default/navigation/new-icon.svg"
            }), null);
            string[] expectedPaths =
            {
                "plugins/rcp-fe-lol-home/global/default/navigation/old-icon-new.svg",
                "plugins/rcp-fe-lol-home/global/default/navigation/new-icon-old.svg",
                "plugins/rcp-fe-lol-other/global/default/navigation/old-icon-new.svg",
                "plugins/rcp-fe-lol-other/global/default/navigation/new-icon-old.svg"
            };
            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                expectedPaths.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            int checkedCandidates = lcu.RunCustomAttacks(engine, null, CancellationToken.None);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(expectedPaths, expected =>
                Assert.Contains(engine.Matches.Values, match => match.Path == expected));
            Assert.True(checkedCandidates > 0);
        }

        [Fact]
        public void LcuExplicitCdtbMethodsUseFullWordlistAndExactNumbers()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-one/global/default/navigation/old-icon1.png",
                "plugins/rcp-fe-two/global/default/other.json"
            }), null);
            const string substituted = "plugins/rcp-fe-one/global/default/navigation/new-icon1.png";
            var substitutionEngine = CreateEngine(HashGuessDomain.Lcu, substituted);

            lcu.SubstituteBasenameWords(
                substitutionEngine,
                CancellationToken.None,
                plugin: "rcp-fe-one",
                fileExtension: ".png",
                words: new[] { "new" });

            AssertResolved(substitutionEngine, substituted);
            const string expectedNumber = "plugins/rcp-fe-one/global/default/navigation/old-icon2.png";
            var numberEngine = CreateEngine(HashGuessDomain.Lcu, expectedNumber);
            int checkedNumbers = lcu.SubstituteNumbers(numberEngine, CancellationToken.None, maximum: 3);
            AssertResolved(numberEngine, expectedNumber);
            Assert.True(checkedNumbers > 0);

            const string paddedNumber = "plugins/rcp-fe-one/global/default/navigation/old-icon002.png";
            var paddedNumberEngine = CreateEngine(HashGuessDomain.Lcu, paddedNumber);
            lcu.SubstituteNumbers(paddedNumberEngine, CancellationToken.None, maximum: 3);
            Assert.Equal(1, paddedNumberEngine.RemainingUnknownCount);
            const string expectedPlugin = "plugins/rcp-fe-two/global/default/navigation/old-icon1.png";
            var pluginEngine = CreateEngine(HashGuessDomain.Lcu, expectedPlugin);
            int checkedPlugins = lcu.SubstitutePlugin(pluginEngine, CancellationToken.None);
            AssertResolved(pluginEngine, expectedPlugin);
            Assert.True(checkedPlugins > 0);

            const string inserted = "plugins/rcp-fe-one/global/default/navigation/navigation-old-icon1.png";
            var insertionEngine = CreateEngine(HashGuessDomain.Lcu, inserted);
            lcu.AddBasenameWord(insertionEngine, CancellationToken.None);
            AssertResolved(insertionEngine, inserted);
        }

        [Fact]
        public void LcuNumberSubstitutionStaysAnchoredToFileNames()
        {
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[]
            {
                "plugins/rcp-fe-one/global/default/skin1/old-icon1.png"
            }), null);

            const string expectedFileName = "plugins/rcp-fe-one/global/default/skin1/old-icon2.png";
            var fileNameEngine = CreateEngine(HashGuessDomain.Lcu, expectedFileName);
            int checkedNumbers = lcu.SubstituteNumbers(fileNameEngine, CancellationToken.None, maximum: 20);
            AssertResolved(fileNameEngine, expectedFileName);
            Assert.True(checkedNumbers > 0);

            const string expectedDirectory = "plugins/rcp-fe-one/global/default/skin2/old-icon1.png";
            var directoryEngine = CreateEngine(HashGuessDomain.Lcu, expectedDirectory);
            lcu.SubstituteNumbers(directoryEngine, CancellationToken.None, maximum: 20);
            Assert.Equal(1, directoryEngine.RemainingUnknownCount);
        }

        [Fact]
        public void LcuV1PathPatternsResolveLocalizedWordPairJson()
        {
            const string defaultPath = "plugins/rcp-be-lol-game-data/global/default/v1/augment-lists.json";
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, new[] { defaultPath }), null);
            const string expected = "plugins/rcp-be-lol-game-data/global/de_de/v1/augment-lists.json";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);

            lcu.RunV1PathPatterns(
                engine,
                progress: null,
                cancellationToken: CancellationToken.None,
                words: new[] { "augment", "list" },
                locales: new[] { "de_de" });

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuBasicFindsSanctumVideosWithoutScriptOrKnownImages()
        {
            const string expected = "plugins/rcp-fe-lol-static-assets/global/default/videos/sanctum/card-frame-tier2-hover.webm";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            new LcuHashGuesser(Array.Empty<string>(), null).GuessPatterns(engine, CancellationToken.None);
            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuV1SkipsOtherPluginsAndRetainsHistoricalTargets()
        {
            string root = Directory.CreateTempSubdirectory().FullName;
            try
            {
                const string other = "plugins/rcp-fe-test/global/default/icon.png";
                const string historical = "plugins/rcp-be-lol-game-data/global/default/v1/tftalpha.json";
                string folder = Directory.CreateDirectory(Path.Combine(root, "Plugins", "rcp-fe-test")).FullName;
                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(other, () => new MemoryStream(new byte[16]), WadChunkCompression.None)
                }, Path.Combine(folder, "assets.wad"), new WadBakeSettings());

                var guesser = new LcuHashGuesser(Array.Empty<string>(), null);
                var engine = CreateEngine(HashGuessDomain.Lcu, other);
                string[] words = { "alpha", "beta" };
                Assert.Equal(0L, guesser.RunV1PathPatterns(engine, null, CancellationToken.None, words, rootDirectory: root));
                engine.EnsureUnknown(XxHash64Ext.Hash(historical));
                Assert.Equal(5L, guesser.RunV1PathPatterns(engine, null, CancellationToken.None, words, rootDirectory: root));
                Assert.Equal(historical, Assert.Single(engine.Matches).Value.Path);
                Assert.Equal(XxHash64Ext.Hash(other), Assert.Single(engine.UnknownHashes));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void LcuBasicDerivesJadeCrestsFromRankDivisions()
        {
            const string root = "plugins/rcp-fe-lol-jade/global/default/images/ranked/";
            var guesser = new LcuHashGuesser(new[] { root + "wood-iv.png", root + "legend-i.png" }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, root + "ranked-mini-crests/wood.svg",
                root + "ranked-mini-crests/legend.png", root + "ranked-mini-crests/unranked.png");
            guesser.GuessPatterns(engine, CancellationToken.None);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void LcuAdditionPreservesOriginalCandidatesAndBudgetWithoutInventory()
        {
            string[] paths =
            {
                "plugins/rcp-fe-test/global/default/images/banner-icon.png",
                "plugins/rcp-fe-test/global/default/images/gold.png",
                "plugins/rcp-fe-test/global/es_es/status_old.json"
            };
            var guesser = new LcuHashGuesser(paths, null);
            var expected = HashGuesser.BuildWordAdditionFormats(paths)
                .SelectMany(format => guesser.BuildWordlist().Select(word => format.Replace("{0}", word)))
                .ToArray();
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            int budget = expected.Length - 1;
            Assert.Equal(budget, guesser.AddBasenameWord(engine, CancellationToken.None, candidateBudget: budget));
            Assert.Equal(expected.Take(budget).Distinct().Order(), engine.Matches.Values.Select(match => match.Path).Order());
        }

        [Fact]
        public void LcuAdditionSpendsSkippedPluginBudgetOnLateFormats()
        {
            string root = Directory.CreateTempSubdirectory().FullName;
            try
            {
                const string plugin = "plugins/rcp-fe-test/global/default/";
                const string target = plugin + "zebra-gold.png";
                string folder = Directory.CreateDirectory(Path.Combine(root, "Plugins", "rcp-fe-test")).FullName;
                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(target, () => new MemoryStream(new byte[16]), WadChunkCompression.None)
                }, Path.Combine(folder, "assets.wad"), new WadBakeSettings());
                var guesser = new LcuHashGuesser(new[]
                {
                    "plugins/rcp-be-lol-game-data/global/default/v1/first.json",
                    plugin + "gold.png", plugin + "gold-icon.png", plugin + "zebra.png"
                }, null);
                var engine = CreateEngine(HashGuessDomain.Lcu, target);
                int count = guesser.AddBasenameWord(engine, CancellationToken.None, rootDirectory: root, candidateBudget: 32);
                Assert.InRange(count, 1, 32);
                AssertResolved(engine, target);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Theory]
        [InlineData("parties/current-player-position-fx-intro.webm", "clash/assets/animations/videos/position-selector/current-player-position-fx-intro.webm")]
        [InlineData("leagues/bronze_celebration.webm", "leagues/videos/cherry-promotion/bronze_celebration.webm")]
        [InlineData("leagues/sfx-promotion-arena-gold.ogg", "leagues/sounds/cherry-promotion/sfx-promotion-arena-gold.ogg")]
        [InlineData("tft/tier_moon.svg", "tft/images/celebration-modal/tier_moon.svg")]
        [InlineData("tft/content-retier-modal-background.png", "tft/images/tft-content-retier/content-retier-modal-background.png")]
        [InlineData("navigation/emerald-rank-modal.png", "navigation/tft-loot-deprecation-modal/emerald-rank-modal.png")]
        [InlineData("social/title-flair.png", "social/credibility-behavior-warning/title-flair.png")]
        [InlineData("loot/bad_luck_protection_dice.svg", "loot/assets/loot_odds/bad_luck_protection_dice.svg")]
        [InlineData("champ-select/class-icon-mage.png", "jade/images/collections/role_mage.png")]
        [InlineData("champ-select/position-top.png", "champ-select/images/champion-positions/position-top.png")]
        [InlineData("champ-select/difficult-plate-background.png", "champ-select/images/difficult-plate/difficult-plate-background.png")]
        [InlineData("static-assets/videos/find-match-button-active.webm", "static-assets/videos/find_match_button_active.webm")]
        [InlineData("static-assets/sounds/sfx-uikit-button-gold-click.ogg", "static-assets/videos/gold-button-particles.webm")]
        public void LcuCustomResolvesPluginAssetAliases(string known, string target)
        {
            static string Expand(string path) => "plugins/rcp-fe-lol-" + path.Insert(path.IndexOf('/'), "/global/default");
            var guesser = new LcuHashGuesser(new[] { Expand(known) }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, Expand(target));
            guesser.RunCustomAttacks(engine, null, CancellationToken.None, new HashSet<string> { "lcu-custom-aliases" });
            AssertResolved(engine, Expand(target));
        }

        [Fact]
        public void LcuPluginAliasesRespectSelectionAndCancellation()
        {
            const string root = "plugins/rcp-fe-lol-champ-select/global/default/";
            var guesser = new LcuHashGuesser(new[] { root + "position-top.png" }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, root + "images/champion-positions/position-top.png");
            Assert.Equal(0, guesser.RunCustomAttacks(engine, null, CancellationToken.None, new HashSet<string>()));
            Assert.Throws<OperationCanceledException>(() => guesser.GuessPluginAssetAliases(engine, new CancellationToken(true)));
            Assert.Empty(engine.Matches);
        }

        [Fact]
        public void LcuGrepVerifiesLottieCompositionBeforeResolvingImages()
        {
            const string root = "plugins/rcp-fe-lol-clash/global/default/assets/animations/lottie/roster/";
            const string json = root + "opponentfound/opponentfound.json";
            const string image = root + "opponentfound/images/whiteflash.png";
            var guesser = new LcuHashGuesser(new[] { root + "animatedstroke/data.json" }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, json, image);
            byte[] data = Encoding.UTF8.GetBytes("""{"nm":"opponentFound","layers":[],"assets":[{"u":"images/","p":"whiteFlash.png"},{"p":"data:image/png;base64,abc"},{}]}""");
            guesser.GrepWad(engine, data, "unknown.json", "assets.wad", 123);
            Assert.Empty(engine.Matches);
            guesser.GrepWad(engine, data, "unknown.json", "assets.wad", 0x957a3bbbe05d3e32);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void LcuGrepHandlesLottieActionSuffixAndKnownFolder()
        {
            const string root = "plugins/rcp-fe-test/global/default/lottie/";
            const string json = root + "shine_activate/shine.json";
            const string image = root + "shine_activate/images/star.png";
            var guesser = new LcuHashGuesser(new[] { root + "other/data.json" }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, json, image);
            byte[] data = Encoding.UTF8.GetBytes("""{"nm":"shine_activate","layers":[],"assets":[]}""");
            guesser.GrepWad(engine, data, "unknown.json", "assets.wad", XxHash64Ext.Hash(json));
            Assert.Equal(json, Assert.Single(engine.Matches).Value.Path);
            data = Encoding.UTF8.GetBytes("""{"nm":"other","layers":[],"assets":[{"u":"images/","p":"star.png"}]}""");
            guesser.GrepWad(engine, data, json, "assets.wad", XxHash64Ext.Hash(json));
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void LcuGrepExpandsDynamicFeTemplatesAndShoppefrontAssets()
        {
            const string rewardsClassic = "plugins/rcp-fe-lol-static-assets/global/default/images/rewards_programs_classic_launch.svg";
            const string rewardsPcbMirror = "plugins/rcp-fe-lol-static-assets/global/default/rewards_programs_pcb.svg";
            const string mythicBg = "plugins/rcp-fe-lol-static-assets/global/default/images/shoppefront/assets/mythic_shop/background.jpg";
            const string mythicHelp = "plugins/rcp-fe-lol-static-assets/global/default/shoppefront/assets/mythic_shop/mythic_shop_help_row1.png";
            const string habaneroBg = "plugins/rcp-fe-lol-static-assets/global/default/images/shoppefront/assets/habanero/background.jpg";

            var guesser = new LcuHashGuesser(new[]
            {
                "plugins/rcp-fe-lol-static-assets/global/default/images/shoppefront/assets/default/unlock.svg"
            }, null);
            var engine = CreateEngine(HashGuessDomain.Lcu, rewardsClassic, rewardsPcbMirror, mythicBg, mythicHelp, habaneroBg);

            byte[] navJs = Encoding.UTF8.GetBytes(
                "const o=[\"classic_launch\"];const a=o.includes(i)?i:\"pcb\";const s=`/fe/lol-static-assets/images/rewards_programs_${a}.svg`;");
            guesser.GrepWad(engine, navJs, "plugins/rcp-fe-lol-navigation/global/default/rcp-fe-lol-navigation.js", "assets.wad", 1);

            byte[] lootJs = Encoding.UTF8.GetBytes(
                "[\"helper\",[\"shoppefront-container\"],null,[[\"shoppefrontId\"],[\"MYTHIC_SHOP\"]]],[\"get\",[\"routes\",\"HABANERO\"]]");
            guesser.GrepWad(engine, lootJs, "plugins/rcp-fe-lol-loot/global/default/rcp-fe-lol-loot.js", "assets.wad", 2);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(5, engine.Matches.Count);
        }

        [Fact]
        public void LcuCustomGuessDuplicateAssetsResolvesDynamicAndCorpusFolders()
        {
            const string root = "plugins/rcp-fe-lol-navigation/global/default/";
            const string knownJs = root + "rcp-fe-lol-navigation.js";
            const string knownErrorRoot = root + "ac-error-screen-full-error.png";
            const string knownGiftRoot = root + "celebration-gift-chest.png";
            const string knownActivityMarker = root + "activity-center/header.png";
            const string knownCorpusGiftingMarker = "plugins/rcp-fe-lol-store/global/default/gifting/other.png";

            const string expectedDynamic = root + "activity-center/ac-error-screen/ac-error-screen-full-error.png";
            const string expectedCorpus = root + "gifting/celebration-gift-chest.png";

            string tempDir = Path.Combine(Path.GetTempPath(), $"assetsmanager-lcu-dup-{Guid.NewGuid():N}");
            string pluginDir = Path.Combine(tempDir, "Plugins", "rcp-fe-lol-navigation");
            Directory.CreateDirectory(pluginDir);
            try
            {
                byte[] jsBytes = Encoding.UTF8.GetBytes("const c=\"ac-error-screen\";");
                byte[] errorPayload = Encoding.UTF8.GetBytes("identical-error-screen-png-bytes");
                byte[] giftPayload = Encoding.UTF8.GetBytes("identical-gift-chest-png-bytes");

                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(knownJs, () => new MemoryStream(jsBytes), WadChunkCompression.None),
                    new WadBakeEntry(knownErrorRoot, () => new MemoryStream(errorPayload), WadChunkCompression.None),
                    new WadBakeEntry(knownGiftRoot, () => new MemoryStream(giftPayload), WadChunkCompression.None),
                    new WadBakeEntry(expectedDynamic, () => new MemoryStream(errorPayload), WadChunkCompression.None),
                    new WadBakeEntry(expectedCorpus, () => new MemoryStream(giftPayload), WadChunkCompression.None)
                }, Path.Combine(pluginDir, "assets.wad"), new WadBakeSettings());

                var guesser = new LcuHashGuesser(new[]
                {
                    knownJs, knownErrorRoot, knownGiftRoot, knownActivityMarker, knownCorpusGiftingMarker
                }, null);
                var engine = CreateEngine(HashGuessDomain.Lcu, expectedDynamic, expectedCorpus);

                Assert.Equal(0, guesser.RunCustomAttacks(engine, null, CancellationToken.None, new HashSet<string>(), tempDir));
                Assert.Throws<OperationCanceledException>(() => guesser.GuessDuplicateAssets(engine, tempDir, new CancellationToken(true)));

                guesser.RunCustomAttacks(engine, null, CancellationToken.None, new HashSet<string> { "lcu-custom-duplicates" }, tempDir);

                Assert.Equal(0, engine.RemainingUnknownCount);
                Assert.Contains(engine.Matches.Values, m => m.Path == expectedDynamic && m.Strategy == HashGuessStrategy.IdenticalContentCopy);
                Assert.Contains(engine.Matches.Values, m => m.Path == expectedCorpus && m.Strategy == HashGuessStrategy.IdenticalContentCopy);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void LcuV1WithoutLocalesResolvesOnlyTheDefaultPath()
        {
            string[] paths =
            {
                "plugins/rcp-be-lol-game-data/global/default/v1/augment-lists.json",
                "plugins/rcp-be-lol-game-data/global/en_us/v1/augment-lists.json",
                "plugins/rcp-be-lol-game-data/global/es_es/v1/augment-lists.json",
                "plugins/rcp-be-lol-game-data/global/es_mx/v1/augment-lists.json"
            };
            var unknown = paths.Select(path => XxHash64Ext.Hash(path)).ToHashSet();
            var engine = new HashGuessEngine(HashGuessDomain.Lcu, unknown);
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, Array.Empty<string>()), null);

            lcu.RunV1PathPatterns(
                engine,
                progress: null,
                cancellationToken: CancellationToken.None,
                words: new[] { "augment", "list" });

            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(paths[0], match.Path);
            Assert.Equal(3, engine.RemainingUnknownCount);
        }

        [Fact]
        public void LcuV1UniquePatternsMatchOriginalCdtbCandidateSet()
        {
            string[] words = { "alpha", "beta", "gamma", "delta", "epsilon" };
            const string prefix = "plugins/rcp-be-lol-game-data/global/default/v1/";
            var expected = new HashSet<string>(StringComparer.Ordinal);

            foreach (string a in words)
            {
                foreach (string b in words)
                {
                    expected.Add(prefix + $"tft{b}{a}s.json");
                    expected.Add(prefix + $"tft{b}-{a}s.json");
                    expected.Add(prefix + $"tft{a}-{b}s.json");
                    expected.Add(prefix + $"tft{a}{b}s.json");
                    expected.Add(prefix + $"tft{b}{a}.json");
                    expected.Add(prefix + $"tft{b}-{a}.json");
                    expected.Add(prefix + $"tft{a}-{b}.json");
                    expected.Add(prefix + $"tft{a}.json");
                    expected.Add(prefix + $"tft{b}.json");
                    expected.Add(prefix + $"tft{a}s.json");
                    expected.Add(prefix + $"tft{b}s.json");
                    expected.Add(prefix + $"tft-{a}{b}.json");
                    expected.Add(prefix + $"{b}{a}s.json");
                    expected.Add(prefix + $"{a}{b}n.json");
                    expected.Add(prefix + $"{b}-{a}s.json");
                    expected.Add(prefix + $"{a}-{b}s.json");
                    expected.Add(prefix + $"{b}{a}.json");
                    expected.Add(prefix + $"{b}-{a}.json");
                    expected.Add(prefix + $"{a}-{b}.json");
                    expected.Add(prefix + $"{a}{b}.json");
                    expected.Add(prefix + $"{a}{b}");
                }
                expected.Add(prefix + $"{a}.json");
            }

            var engine = new HashGuessEngine(
                HashGuessDomain.Lcu,
                expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            var lcu = new LcuHashGuesser(new HashFile(HashGuessDomain.Lcu, Array.Empty<string>()), null);

            long checkedCandidates = lcu.RunV1PathPatterns(
                engine,
                progress: null,
                cancellationToken: CancellationToken.None,
                words: words);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(expected.Count, engine.Matches.Count);
            Assert.Equal(3L * words.Length + 11L * words.Length * words.Length, checkedCandidates);
            Assert.Equal(expected.Count, checkedCandidates);
        }

        [Fact]
        public void GameExplicitCdtbMethodsCoverTerminalCharactersPrefixesAndShaders()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "characters/ahri",
                "assets/ui/icon.png",
                "assets/shaders/test.ps.dx11",
                "assets/shaders/test.ps-dx11"
            }));

            Assert.Contains("ahri", game.GetCharacters());
            Assert.Contains("shaders", game.BuildWordlist());
            var prefixEngine = CreateEngine(HashGuessDomain.Game, "assets/ui/2x_icon.png");
            game.CheckBasenamePrefixes(prefixEngine, CancellationToken.None);
            AssertResolved(prefixEngine, "assets/ui/2x_icon.png");

            var characterEngine = CreateEngine(HashGuessDomain.Game, "data/characters/lux/skins/base/lux.skn");
            game.GuessCharactersFiles(characterEngine, CancellationToken.None, new[] { "lux" });
            AssertResolved(characterEngine, "data/characters/lux/skins/base/lux.skn");

            string[] shaderTargets =
            {
                "assets/shaders/test.ps.metal_19900",
                "assets/shaders/test.ps-dx11",
                "assets/shaders/test.ps-metal_19900"
            };
            var shaderEngine = new HashGuessEngine(
                HashGuessDomain.Game,
                shaderTargets.Select(path => XxHash64Ext.Hash(path)).ToHashSet());
            game.GuessShaderVariants(shaderEngine, CancellationToken.None);
            Assert.Equal(0, shaderEngine.RemainingUnknownCount);
            Assert.All(shaderTargets, expected =>
                Assert.Contains(shaderEngine.Matches.Values, match => match.Path == expected));
        }

        [Fact]
        public void GameShaderVariantsDiscoverUnseededHlslFamiliesFromExecutableReferences()
        {
            string root = Path.Combine(Path.GetTempPath(), $"assetsmanager-shaders-{Guid.NewGuid():N}");
            string gameDirectory = Path.Combine(root, "Game");
            Directory.CreateDirectory(gameDirectory);
            try
            {
                File.WriteAllBytes(
                    Path.Combine(gameDirectory, "League of Legends.exe"),
                    Encoding.ASCII.GetBytes("ignored\0UI/LineGraph.ps\0UI/LineGraph.vs\0s.ps\0"));
                string[] expected =
                {
                    "assets/shaders/hlsl/ui/linegraph.ps-dx11",
                    "assets/shaders/hlsl/ui/linegraph.ps-dx11_0",
                    "assets/shaders/hlsl/ui/linegraph.ps-metal",
                    "assets/shaders/hlsl/ui/linegraph.ps-metal_0",
                    "assets/shaders/hlsl/ui/linegraph.ps.dx11",
                    "assets/shaders/hlsl/ui/linegraph.ps.dx11_0",
                    "assets/shaders/hlsl/ui/linegraph.ps.glsl",
                    "assets/shaders/hlsl/ui/linegraph.ps.glsl_0",
                    "assets/shaders/hlsl/ui/linegraph.ps.metal",
                    "assets/shaders/hlsl/ui/linegraph.ps.metal_0",
                    "assets/shaders/hlsl/ui/linegraph.vs-dx11",
                    "assets/shaders/hlsl/ui/linegraph.vs-dx11_0",
                    "assets/shaders/hlsl/ui/linegraph.vs-metal",
                    "assets/shaders/hlsl/ui/linegraph.vs-metal_0",
                    "assets/shaders/hlsl/ui/linegraph.vs.dx11",
                    "assets/shaders/hlsl/ui/linegraph.vs.dx11_0",
                    "assets/shaders/hlsl/ui/linegraph.vs.glsl",
                    "assets/shaders/hlsl/ui/linegraph.vs.glsl_0",
                    "assets/shaders/hlsl/ui/linegraph.vs.metal",
                    "assets/shaders/hlsl/ui/linegraph.vs.metal_0"
                };
                var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
                var engine = new HashGuessEngine(
                    HashGuessDomain.Game,
                    expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

                game.GuessShaderVariants(engine, CancellationToken.None, rootDirectory: root);

                Assert.Equal(0, engine.RemainingUnknownCount);
                Assert.All(expected, path => Assert.Contains(engine.Matches.Values, match => match.Path == path));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void GameCharacterTemplatesMatchCdtbCoverage()
        {
            var game = new GameHashGuesser();
            string[] targets =
            {
                "data/characters/lux/skins/root.bin",
                "data/characters/lux/skins/skin0.bin",
                "data/characters/lux/skins/skin199.bin",
                "data/characters/lux/skins/skin399.bin",
                "data/characters/lux/animations/skin0.bin",
                "data/characters/lux/animations/skin199.bin",
                "data/characters/lux/animations/skin399.bin",
                "assets/characters/lux/hud/lux_circle_classic.tex",
                "assets/characters/lux/hud/lux_circle.tex",
                "assets/characters/lux/hud/icons2d/lux_p1_passive.dds",
                "assets/characters/lux/hud/lux_square.tex",
                "assets/characters/lux/hud/lux_circle_399.tex",
                "assets/characters/lux/skins/base/lux_base_tx_cm.tex",
                "assets/characters/lux/skins/base/luxloadscreen.tex",
                "assets/characters/lux/skins/skin399/luxloadscreen_399_le.tex",
                "assets/characters/lux/skins/skin399/lux_skin399_tx_cm.tex"
            };
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                targets.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            int checkedCandidates = game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "lux" });

            Assert.True(checkedCandidates > 0);
            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(targets, expected =>
                Assert.Contains(engine.Matches.Values, match => match.Path == expected));
        }

        [Fact]
        public void GamePetCharacterTemplatesMatchCdtbCoverage()
        {
            var game = new GameHashGuesser();
            string[] targets =
            {
                "data/characters/pet_tft/tiers/tier0.bin",
                "data/characters/pet_tft/tiers/tier9.bin"
            };
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                targets.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "pet_tft" });

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(targets, expected =>
                Assert.Contains(engine.Matches.Values, match => match.Path == expected));
        }

        [Fact]
        public void GamePetThemeCandidatesStayScopedToObservedDataFormats()
        {
            const string observedDoughcatTheme =
                "assets/characters/petdoughcat/themes/sushi/petdoughcat_sushi_tx_cm.tex";
            const string observedOtherPetTheme =
                "assets/characters/petstyletwoleblanc/themes/coven/petstyletwoleblanc_coven_tx_cm.tex";
            string[] expected =
            {
                "data/characters/petdoughcat/themes/sushi/root.bin",
                "data/characters/petdoughcat/themes/sushi/tier1.bin",
                "data/characters/petdoughcat/themes/sushi/tier2.bin",
                "data/characters/petdoughcat/themes/sushi/tier3.bin"
            };
            string[] rejected =
            {
                "data/characters/petdoughcat/themes/sushi/tier0.bin",
                "assets/characters/petdoughcat/themes/sushi/root.bin",
                "assets/characters/petdoughcat/themes/sushi/tier1.bin",
                "data/characters/petdoughcat/themes/coven/root.bin"
            };
            var game = new GameHashGuesser(new HashFile(
                HashGuessDomain.Game,
                new[] { observedDoughcatTheme, observedOtherPetTheme }));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                expected.Concat(rejected).Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "petdoughcat" });

            Assert.All(expected, path =>
                Assert.Contains(engine.Matches.Values, match => match.Path == path));
            Assert.All(rejected, path =>
                Assert.Contains(XxHash64Ext.Hash(path), engine.UnknownHashes));
        }

        [Fact]
        public void GameBaseGlossMapTwinMatchesColorMap()
        {
            const string expected = "assets/characters/lux/skins/base/lux_base_tx_gm.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/lux/skins/base/lux_base_tx_cm.tex"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "lux" });

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameRecallTextureLinesWalkForwardAndBackward()
        {
            var game = new GameHashGuesser(new HashFile(
                HashGuessDomain.Game,
                new[]
                {
                    "assets/characters/tristana/skins/skin09/tristana_skin06_rc03_tx_cm.tex"
                }));
            string[] expected =
            {
                "assets/characters/tristana/skins/skin10/tristana_skin06_rc04_tx_cm.tex",
                "assets/characters/tristana/skins/skin08/tristana_skin06_rc02_tx_gm.dds"
            };
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "tristana" });

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(expected, path =>
                Assert.Contains(engine.Matches.Values, match => match.Path == path));
        }

        [Fact]
        public void GameThemeRecallsSweepDarkSkinFolders()
        {
            var game = new GameHashGuesser(new HashFile(
                HashGuessDomain.Game,
                new[]
                {
                    "assets/characters/jade_nami/skins/skin01/animations/jade_nami_koi_attack1.anm",
                    "assets/characters/jade_nami/skins/skin05/chromapreview.tex"
                }));
            const string expected = "assets/characters/jade_nami/skins/skin05/jade_nami_koi_rc02_tx_cm.tex";
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "jade_nami" });

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == expected);
        }

        [Fact]
        public void GameSharedIconBasenamesTransferAcrossChampionFolders()
        {
            var game = new GameHashGuesser(new HashFile(
                HashGuessDomain.Game,
                new[]
                {
                    "assets/characters/fizz/hud/icons2d/trailblazer_poro_icon.dds",
                    "assets/characters/janna/hud/icons2d/janna_tailwind.dds"
                }));
            string[] expected =
            {
                "assets/characters/jade_fizz/hud/icons2d/trailblazer_poro_icon.dds",
                "assets/characters/jade_nami/hud/icons2d/janna_tailwind.dds"
            };
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "fizz", "nami" });

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(expected, path =>
                Assert.Contains(engine.Matches.Values, match => match.Path == path));
        }

        [Fact]
        public void GameJadeProjectionResolvesFullChampionHierarchyAndTobacco()
        {
            var game = new GameHashGuesser(new HashFile(
                HashGuessDomain.Game,
                new[]
                {
                    "assets/characters/fizz/skins/skin16/fizz_skin16_angelteemo_tx_cm.tex",
                    "assets/characters/nautilus/hud/icons2d/nautilus_staggeringblow.dds",
                    "assets/characters/nami/skins/skin02/particles/common_smoke_clouds_2x2.tex"
                }));
            string[] expected =
            {
                "assets/characters/jade_fizz/skins/skin16/jade_fizz_skin16_angelteemo_tx_cm.tex",
                "assets/characters/jade_nautilus/hud/icons2d/jade_nautilus_staggeringblow.dds",
                "assets/characters/jade_nami/skins/skin02/particles/common_smoke_clouds_2x2.tex",
                "assets/characters/jade_graves/hud/jade_graves_circle_tobacco.tex",
                "assets/characters/jade_graves/skins/base/jade_gravesloadscreen_tobacco.tex",
                "assets/characters/jade_nami/skins/base/jade_nami_base_cubemap.dds"
            };
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet());

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { "fizz", "nautilus", "nami", "graves" });

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(expected, path =>
                Assert.Contains(engine.Matches.Values, match => match.Path == path));
        }

        [Theory]
        [InlineData("elisespider", "skin05", "elise_skin05_spider_tx_cm.tex", 0x09f805146f223492UL)]
        [InlineData("elisespider", "skin03", "elise_skin03_spiders_tx_cm.tex", 0x18fae15e6d220fa6UL)]
        [InlineData("elisespiderling", "skin05", "elise_skin05_spiderling_tx_cm.tex", 0x19e1ce01a1f92515UL)]
        [InlineData("testchild", "skin02", "test_skin02_tx_cm.tex", 0UL)]
        public void GameJadeProjectionResolvesChildModelsUsingParentFilenames(
            string character, string skin, string filename, ulong expectedHash)
        {
            string source = $"assets/characters/{character}/skins/{skin}/{filename}";
            string expected = $"assets/characters/jade_{character}/skins/{skin}/jade_{filename}";
            ulong target = expectedHash == 0 ? XxHash64Ext.Hash(expected) : expectedHash;
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { source }));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { target });

            game.GuessCharactersFiles(engine, CancellationToken.None, new[] { character });

            Assert.Equal(expected, Assert.Single(engine.Matches.Values).Path);
            Assert.Empty(engine.UnknownHashes);
        }

        [Theory]
        [InlineData("assets/shaders/generated/shaders/test.ps_2_0-dx11")]
        [InlineData("assets/shaders/generated/shaders/test.ps_2_0-dx11_0")]
        [InlineData("assets/shaders/generated/shaders/test.ps_2_0-metal")]
        [InlineData("assets/shaders/generated/shaders/test.ps_2_0-metal_0")]
        public void WadGrepCoversHyphenatedShaderVariants(string expected)
        {
            var game = new GameHashGuesser();
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            byte[] path = Encoding.ASCII.GetBytes("Shaders/test");
            byte[] data = new byte[path.Length + 2];
            data[0] = (byte)path.Length;
            data[1] = (byte)(path.Length >> 8);
            path.CopyTo(data, 2);

            game.GrepWad(engine, data, "data/test.bin", "test.wad.client", 1);

            AssertResolved(engine, expected);
        }

        [Theory]
        [InlineData("data/characters/ahri/spells/orb.luabin64")]
        [InlineData("data/characters/ahri/npcscripts/orb.preload")]
        [InlineData("data/shared/scripts/aicomponents/sharedlogic.preload")]
        [InlineData("levels/map999/scripts/mutators/sharedlogic.luabin64")]
        public void GameGrepParsesBinaryLuaManifest(string expected)
        {
            byte[] data;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Encoding.ASCII.GetBytes("LUAF"));
                writer.Write(1u);
                WriteManifestString(writer, "Ahri");
                writer.Write(1u);
                WriteManifestString(writer, "Orb");
                writer.Write(1u);
                WriteManifestString(writer, "SharedLogic");
                writer.Write(1u);
                writer.Write(0x0123456789abcdefUL);
                writer.Flush();
                data = stream.ToArray();
            }
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            var guesser = new GameHashGuesser();

            guesser.GrepWad(engine, data, "data/all_lua_files.manifest", "scripts.wad.client", 1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuJsonUsesCdtbBranchPrecedenceAndContinuesGeneralGrepAfterPluginMetadata()
        {
            const string expected = "plugins/rcp-fe-test/global/default/images/icon.png";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/existing.json" },
                null);
            const string json = "{\"pluginDependencies\":[],\"name\":\"rcp-fe-test\",\"musicVolume\":1,\"files\":{},\"asset\":\"images/icon.png\"}";

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes(json),
                "plugins/rcp-fe-test/global/default/description.json",
                "test.wad",
                2);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void LcuGrepCombinesPluginPrefixedBasenamesWithKnownDirectories()
        {
            const string expected = "plugins/rcp-fe-test/global/default/plugins/nested/file.js";
            var engine = CreateEngine(HashGuessDomain.Lcu, expected);
            var guesser = new LcuHashGuesser(
                new[] { "plugins/rcp-fe-test/global/default/existing.json" },
                null);

            guesser.GrepWad(
                engine,
                Encoding.UTF8.GetBytes("const file = \"plugins/nested/file.js\";"),
                "plugins/rcp-fe-test/global/default/init.js",
                "test.wad",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameExplicitWordMethodsUseDirectoryWords()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/navigation/old-icon.png"
            }));
            const string substituted = "assets/navigation/navigation-icon.png";
            const string inserted = "assets/navigation/navigation-old-icon.png";
            var substitutionEngine = CreateEngine(HashGuessDomain.Game, substituted);
            var insertionEngine = CreateEngine(HashGuessDomain.Game, inserted);

            game.SubstituteBasenameWords(substitutionEngine, CancellationToken.None);
            game.AddBasenameWord(insertionEngine, CancellationToken.None);

            AssertResolved(substitutionEngine, substituted);
            AssertResolved(insertionEngine, inserted);
        }

        [Fact]
        public void GameGrepFileUsesByteOffsetsAndSupportsFileOrData()
        {
            const string shortened = "ASSETS/test.lua";
            const string expected = "assets/test.luabin64";
            byte[] full = Encoding.ASCII.GetBytes(shortened + "trail");
            byte[] utf8Prefix = Encoding.UTF8.GetBytes("é");
            byte[] data = new byte[utf8Prefix.Length + 2 + full.Length];
            utf8Prefix.CopyTo(data, 0);
            data[utf8Prefix.Length] = (byte)shortened.Length;
            data[utf8Prefix.Length + 1] = 0;
            full.CopyTo(data, utf8Prefix.Length + 2);
            var game = new GameHashGuesser();
            var dataEngine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepFile(dataEngine, data: data);
            AssertResolved(dataEngine, expected);

            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(file, data);
                var fileEngine = CreateEngine(HashGuessDomain.Game, expected);
                game.GrepFile(fileEngine, path: file);
                AssertResolved(fileEngine, expected);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void FromWadsFiltersArchivesByGuesserDomain()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string lcuPath = Path.Combine(directory, "plugins.wad");
            string gamePath = Path.Combine(directory, "assets.wad.client");
            File.WriteAllBytes(lcuPath, Array.Empty<byte>());
            File.WriteAllBytes(gamePath, Array.Empty<byte>());
            try
            {
                var game = new GameHashGuesser();
                var lcu = new LcuHashGuesser(Array.Empty<string>(), null);

                HashWadInventory gameInventory = game.FromWads(new[] { lcuPath, gamePath }, CancellationToken.None);
                HashWadInventory lcuInventory = lcu.FromWads(new[] { lcuPath, gamePath }, CancellationToken.None);

                Assert.Equal(gamePath, Assert.Single(gameInventory.WadPaths));
                Assert.Equal(lcuPath, Assert.Single(lcuInventory.WadPaths));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void GameSpecificSuffixAndCharacterSubstitutionStayInGameGuesser()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/hud/ahri_circle.en_us.dds",
                "assets/characters/lux/hud/lux_circle.dds"
            }));

            Assert.Contains(game.SubstituteCharacter(), candidate =>
                candidate.Path == "assets/characters/lux/hud/lux_circle.en_us.dds");
            Assert.Contains(game.SubstituteSuffixes(), candidate =>
                candidate.Path == "assets/characters/ahri/hud/ahri_circle.dds");
        }

        [Fact]
        public void GameSuffixSubstitutionKeepsDistinctKnownSuffixes()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/test/icon.en_us.dds",
                "assets/test/icon.fr_fr.dds"
            }));

            var candidates = game.SubstituteSuffixes().Select(candidate => candidate.Path).ToHashSet(StringComparer.Ordinal);

            Assert.Contains("assets/test/icon.en_us.dds", candidates);
            Assert.Contains("assets/test/icon.fr_fr.dds", candidates);
        }

        [Fact]
        public async System.Threading.Tasks.Task GameSkinNumberLanguageAndLocalGroupMethodsMatchCdtb()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/skins/skin1/foo_skin2.en_us.dds",
                "assets/characters/ahri/skins/skin2/other.dds"
            }));

            Assert.Contains(game.SubstituteSkinNumbers(), candidate =>
                candidate.Path == "assets/characters/ahri/skins/skin1/foo_skin2.en_us.dds");
            const string expectedLocale = "assets/characters/ahri/skins/skin1/foo_skin2.fr_fr.dds";
            var languageEngine = CreateEngine(HashGuessDomain.Game, expectedLocale);
            game.SubstituteLang(languageEngine, CancellationToken.None);
            AssertResolved(languageEngine, expectedLocale);

            const string expectedGroup = "data/ahri_skins_skin0_skins_skin1.bin";
            var engine = CreateEngine(HashGuessDomain.Game, expectedGroup);
            await game.GuessSkinGroupsBin(engine, CancellationToken.None);
            AssertResolved(engine, expectedGroup);
        }

        [Fact]
        public async System.Threading.Tasks.Task GameChromaGroupsPreferInstalledSkinsJsonWadChunk()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string wadPath = Path.Combine(directory, "lol-game-data.wad");
            const string json = "{\"103000\":{\"id\":103000,\"loadScreenPath\":\"/lol-game-data/assets/assets/characters/ahri/skins/skin0/ahri_loadscreen.jpg\",\"chromas\":[{\"id\":103001}]}}";
            var entries = new[]
            {
                new WadBakeEntry(
                    RiotCatalogDefinitions.SkinsJsonPath,
                    () => new MemoryStream(Encoding.UTF8.GetBytes(json)),
                    WadChunkCompression.None)
            };
            WadBuilder.Bake(entries, wadPath, new WadBakeSettings());
            const string expected = "data/ahri_skins_skin0_skins_skin1.bin";

            try
            {
                var game = new GameHashGuesser();
                var engine = CreateEngine(HashGuessDomain.Game, expected);

                await game.GuessSkinGroupsBinUsingChromas(engine, directory, CancellationToken.None);

                AssertResolved(engine, expected);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void GameSkinNumberSubstitutionUsesCombinationsInsteadOfPermutations()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "data/characters/annie/skins/skin1/annie_skin1.skn",
                "data/characters/annie/skins/skin2/annie_skin2.skn",
                "data/characters/annie/skins/skin3/annie_skin3.skn"
            }));

            var candidates = game.SubstituteSkinNumbers()
                .Select(candidate => candidate.Path)
                .Where(path => path.EndsWith(".skn", StringComparison.Ordinal))
                .ToList();

            Assert.Equal(3, candidates.Count);
            Assert.Equal(candidates.Count, candidates.Distinct(StringComparer.Ordinal).Count());
            Assert.Contains("data/characters/annie/skins/skin1/annie_skin2.skn", candidates);
            Assert.Contains("data/characters/annie/skins/skin1/annie_skin3.skn", candidates);
            Assert.Contains("data/characters/annie/skins/skin2/annie_skin3.skn", candidates);
            Assert.DoesNotContain("data/characters/annie/skins/skin3/annie_skin1.skn", candidates);
        }

        [Fact]
        public async System.Threading.Tasks.Task GameChromaGroupsSkipCharactersUnknownToCorpus()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string wadPath = Path.Combine(directory, "lol-game-data.wad");
            const string json = "{\"103000\":{\"id\":103000,\"loadScreenPath\":\"/lol-game-data/assets/assets/characters/ahri/skins/skin0/ahri_loadscreen.jpg\",\"chromas\":[{\"id\":103001}]},\"570000\":{\"id\":570000,\"loadScreenPath\":\"/lol-game-data/assets/assets/characters/teemo/skins/skin5/teemo_loadscreen.jpg\"}}";
            var entries = new[]
            {
                new WadBakeEntry(
                    RiotCatalogDefinitions.SkinsJsonPath,
                    () => new MemoryStream(Encoding.UTF8.GetBytes(json)),
                    WadChunkCompression.None)
            };
            WadBuilder.Bake(entries, wadPath, new WadBakeSettings());
            const string expectedAhri = "data/ahri_skins_skin0_skins_skin1.bin";
            const string unknownTeemo = "data/teemo_skins_skin5.bin";

            try
            {
                var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "assets/characters/ahri/hud/ahri_circle.dds" }));
                var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong>
                {
                    XxHash64Ext.Hash(expectedAhri),
                    XxHash64Ext.Hash(unknownTeemo)
                });
                Assert.Equal(2, engine.RemainingUnknownCount);

                await game.GuessSkinGroupsBinUsingChromas(engine, directory, CancellationToken.None);

                Assert.Equal(1, engine.RemainingUnknownCount);
                Assert.Contains(engine.Matches.Values, match => match.Path == expectedAhri);
                Assert.DoesNotContain(engine.Matches.Values, match => match.Path == unknownTeemo);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void GameBasenameWordSubstitutionKeepsRareWordCoverage()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/hud/ahri_circle.dds",
                "assets/characters/lux/hud/lux_square.dds"
            }));
            const string expected = "assets/characters/ahri/hud/ahri_square.dds";
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.SubstituteBasenameWords(engine, CancellationToken.None);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameWordAdditionUsesDeterministicGameLists()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "data/spells/ahri.bin",
                "data/spells/lux.bin"
            }));
            const string expected = "data/spells/ahri_lux.bin";
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            int checkedCandidates = game.AddBasenameWord(engine, CancellationToken.None);

            AssertResolved(engine, expected);
            Assert.True(checkedCandidates > 0);
        }


        [Fact]
        public void HashFileLoadsUnknownExportsWithoutOwningPersistence()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "sample.unknown.txt"), "00000000000000aa\n00000000000000bb\n");
                HashSet<ulong> hashes = HashGuesser.UnknownFromExport(directory);

                Assert.Contains(0xaaUL, hashes);
                Assert.Contains(0xbbUL, hashes);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static HashGuessEngine CreateEngine(HashGuessDomain domain, params string[] expected)
        {
            return new HashGuessEngine(domain, expected.Select(s => XxHash64Ext.Hash(s)).ToHashSet());
        }

        private static void WriteManifestString(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            writer.Write((uint)bytes.Length);
            writer.Write(bytes);
        }

        private static void AssertResolved(HashGuessEngine engine, string expected)
        {
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(expected, match.Path);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Theory]
        [InlineData("idle03a.anm")]
        [InlineData("idle03b.anm")]
        [InlineData("idle05.anm")]
        public void GameAnimationBinExpandsPaddedNumberAndLetterVariants(string filename)
        {
            string expected = "assets/characters/example/skins/skin03/animations/" + filename;
            var guesser = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/example/skins/skin03/animations/idle_01.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            guesser.GrepWad(engine, CreateAnimationBin("unresolved_action", XxHash64Ext.Hash(expected)),
                "data/characters/example/animations/skin3.bin", "example.wad.client", 123);
            AssertResolved(engine, expected);
        }

        [Theory]
        [InlineData("glow")]
        [InlineData("inventory")]
        public void GameRegaliaDerivesEmoteSelectors(string variant)
        {
            const string stem = "assets/loadouts/summoneremotes/events/example/123_example";
            const string expected = stem + "_selector.tex";
            var guesser = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { stem + "_" + variant + ".tex" }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            guesser.GuessRegaliaAssets(engine, CancellationToken.None);
            AssertResolved(engine, expected);
        }

        private static byte[] CreateAnimationBin(string clipName, ulong pathHash)
        {
            var resource = new BinTreeStruct(
                0,
                Fnv1a.HashLower("AnimationResourceData"),
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), pathHash)
                });
            var clip = new BinTreeStruct(0, Fnv1a.HashLower("AtomicClipData"), new[] { resource });
            var map = new BinTreeMap(
                Fnv1a.HashLower("mClipDataMap"),
                BinPropertyType.Hash,
                BinPropertyType.Struct,
                new[]
                {
                    new KeyValuePair<BinTreeProperty, BinTreeProperty>(
                        new BinTreeHash(0, Fnv1a.HashLower(clipName)),
                        clip)
                });
            var tree = new BinTree(
                new[] { new BinTreeObject(1, Fnv1a.HashLower("AnimationGraphData"), new BinTreeProperty[] { map }) },
                Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);
            return stream.ToArray();
        }

        [Fact]
        public void GameAnimationBinLinksReachBaseContainerWithFallbackActions()
        {
            const string expected = "assets/characters/jade_graves/skins/base/animations/jade_graves_attack1.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/jade_graves/skins/skin35/animations/jade_graves_dance.anm",
                "assets/characters/jade_graves/skins/skin35/animations/jade_graves_death.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("channel_wndup", XxHash64Ext.Hash(expected))),
                "data/characters/jade_graves/animations/skin35.bin",
                "Graves.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameMaterialGlossMapTwinMatchesColorMap()
        {
            const string expected = "assets/characters/test/skins/skin1/test_skin1_lower_tx_gm.tex";
            var sampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Diffuse_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(expected))
                });
            var material = new BinTreeObject(
                "Characters/Test/Skins/Skin1/Materials/Test_Skin1_Lower",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Test/Skins/Skin1/Materials/Test_Skin1_Lower"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { sampler })
                });
            var tree = new BinTree(new[] { material }, Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/test/skins/skin1.bin",
                "Test.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameMaterialMultiplierMapTwinMatchesColorMap()
        {
            const string expected = "assets/characters/test/skins/skin1/test_skin1_lower_mult.tex";
            var sampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Diffuse_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(expected))
                });
            var material = new BinTreeObject(
                "Characters/Test/Skins/Skin1/Materials/Test_Skin1_Lower",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Test/Skins/Skin1/Materials/Test_Skin1_Lower"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { sampler })
                });
            var tree = new BinTree(new[] { material }, Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, expected);
            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/test/skins/skin1.bin",
                "Test.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameDynamicBinSamplerAndMaterialExtractionResolvesModernRoles()
        {
            const string iridescentPath = "assets/characters/janna/skins/skin70/janna_skin70_iridescent_tx_cm.tex";
            const string bodymaskPath = "assets/characters/janna/skins/skin69/janna_skin69_bodymask_tx_cm.tex";

            var sampler1 = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "iridescentTex"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(iridescentPath))
                });
            var material1 = new BinTreeObject(
                "Characters/Janna/Skins/Skin70/Materials/Wings",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Janna/Skins/Skin70/Materials/Wings"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { sampler1 })
                });

            var sampler2 = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Mask"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(bodymaskPath))
                });
            var material2 = new BinTreeObject(
                "Characters/Janna/Skins/Skin69/Materials/Specular_Body_Fresnel_Masked_inst",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Janna/Skins/Skin69/Materials/Specular_Body_Fresnel_Masked_inst"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { sampler2 })
                });

            var tree = new BinTree(new[] { material1, material2 }, Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new HashSet<ulong> { XxHash64Ext.Hash(iridescentPath), XxHash64Ext.Hash(bodymaskPath) });

            game.GrepWad(
                engine,
                new ArraySegment<byte>(stream.ToArray()),
                "data/characters/janna/skins/skin70.bin",
                "Janna.wad.client",
                1);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == iridescentPath);
            Assert.Contains(engine.Matches.Values, match => match.Path == bodymaskPath);
        }

        [Fact]
        public void GameGrepWadResolvesThemeSubmeshTexturesAndPropsUlt()
        {
            const string themeTexture = "assets/characters/petchibijhin/themes/theme1/petchibijhin_theme1_piano_tx_cm.tex";
            const string propsUltTexture = "assets/characters/jade_nautilus/skins/skin09/jade_nautilus_skin09_props_tx_cm_ult.tex";
            ulong themeHash = XxHash64Ext.Hash(themeTexture);
            ulong propsUltHash = XxHash64Ext.Hash(propsUltTexture);

            // 1. PetChibiJhin in theme1.bin with submesh "piano"
            var petSampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Diffuse_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), themeHash)
                });
            var petMaterial = new BinTreeObject(
                "Characters/PetChibiJhin/Themes/Theme1/Materials/PetChibiJhin_Theme1_Piano",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { petSampler })
                });
            var petOverride = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("submesh"), "piano"),
                    new BinTreeObjectLink(Fnv1a.HashLower("Material"), Fnv1a.HashLower("Characters/PetChibiJhin/Themes/Theme1/Materials/PetChibiJhin_Theme1_Piano"))
                });
            var petMesh = new BinTreeStruct(
                Fnv1a.HashLower("skinMeshProperties"),
                Fnv1a.HashLower("SkinMeshDataProperties"),
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("materialOverride"),
                        BinPropertyType.Embedded,
                        new[] { petOverride })
                });
            var petSkin = new BinTreeObject(
                "Characters/PetChibiJhin/Themes/Theme1",
                "SkinCharacterDataProperties",
                new BinTreeProperty[] { petMesh });
            var petTree = new BinTree(new[] { petSkin, petMaterial }, Array.Empty<string>());
            using var petStream = new MemoryStream();
            petTree.Write(petStream);

            // 2. Jade Nautilus in skin09.bin with submesh "props_ult"
            var nautSampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Diffuse_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), propsUltHash)
                });
            var nautMaterial = new BinTreeObject(
                "Characters/Jade_Nautilus/Skins/Skin09/Materials/Jade_Nautilus_Skin09_Props",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { nautSampler })
                });
            var nautOverride = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("submesh"), "props_ult"),
                    new BinTreeObjectLink(Fnv1a.HashLower("Material"), Fnv1a.HashLower("Characters/Jade_Nautilus/Skins/Skin09/Materials/Jade_Nautilus_Skin09_Props"))
                });
            var nautMesh = new BinTreeStruct(
                Fnv1a.HashLower("skinMeshProperties"),
                Fnv1a.HashLower("SkinMeshDataProperties"),
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("materialOverride"),
                        BinPropertyType.Embedded,
                        new[] { nautOverride })
                });
            var nautSkin = new BinTreeObject(
                "Characters/Jade_Nautilus/Skins/Skin09",
                "SkinCharacterDataProperties",
                new BinTreeProperty[] { nautMesh });
            var nautTree = new BinTree(new[] { nautSkin, nautMaterial }, Array.Empty<string>());
            using var nautStream = new MemoryStream();
            nautTree.Write(nautStream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new HashSet<ulong> { themeHash, propsUltHash });

            game.GrepWad(
                engine,
                new ArraySegment<byte>(petStream.ToArray()),
                "data/characters/petchibijhin/themes/theme1.bin",
                "Companions.wad.client",
                1);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(nautStream.ToArray()),
                "data/characters/jade_nautilus/skins/skin09.bin",
                "Nautilus.wad.client",
                2);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == themeTexture);
            Assert.Contains(engine.Matches.Values, match => match.Path == propsUltTexture);
        }

        [Fact]
        public void GameGrepWadResolvesModernSkinMaterialWithoutMaterialsSubfolderAndCompoundMask()
        {
            const string eyesTexture = "assets/characters/urgot/skins/skin41/urgot_skin41_eyeseffect_tx_cm.tex";
            const string bodyMaskTexture = "assets/characters/urgot/skins/skin41/urgot_skin41_bodymask_tx_cm.tex";
            ulong eyesHash = XxHash64Ext.Hash(eyesTexture);
            ulong bodyMaskHash = XxHash64Ext.Hash(bodyMaskTexture);

            var eyesSampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Diffuse_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), eyesHash)
                });
            var eyesMaterial = new BinTreeObject(
                "Characters/Urgot/Skins/Skin41/Urgot_Skin41_EyesEffect",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Urgot/Skins/Skin41/Urgot_Skin41_EyesEffect"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { eyesSampler })
                });

            var bodySampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "Mask"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), bodyMaskHash)
                });
            var bodyMaterial = new BinTreeObject(
                "Characters/Urgot/Skins/Skin41/Urgot_Skin41_Body",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(0x8d39bde6, "Characters/Urgot/Skins/Skin41/Urgot_Skin41_Body"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { bodySampler })
                });

            var tree = new BinTree(new[] { eyesMaterial, bodyMaterial }, Array.Empty<string>());
            using var ms = new MemoryStream();
            tree.Write(ms);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new HashSet<ulong> { eyesHash, bodyMaskHash });

            game.GrepWad(
                engine,
                new ArraySegment<byte>(ms.ToArray()),
                "data/characters/urgot/skins/skin41.bin",
                "DATA/FINAL/Champions/Urgot.wad.client",
                1);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == eyesTexture);
            Assert.Contains(engine.Matches.Values, match => match.Path == bodyMaskTexture);
        }

        [Fact]
        public void GameGrepWadResolvesChromaBodyMeshLinks()
        {
            const string sharkBodyTexture = "assets/characters/jade_fizzshark/skins/skin20/jade_fizzshark_skin20_body_tx_cm.tex";
            ulong sharkBodyHash = XxHash64Ext.Hash(sharkBodyTexture);

            // Jade FizzShark skin20 referencing skin16 mesh but target texture is skin20 body
            var sharkMesh = new BinTreeStruct(
                Fnv1a.HashLower("skinMeshProperties"),
                Fnv1a.HashLower("SkinMeshDataProperties"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("skeleton"), "ASSETS/Characters/Jade_FizzShark/skins/Skin16/Jade_FizzShark_Skin16.skl"),
                    new BinTreeString(Fnv1a.HashLower("simpleSkin"), "ASSETS/Characters/Jade_FizzShark/skins/Skin16/Jade_FizzShark_Skin16.skn"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), sharkBodyHash)
                });
            var sharkSkin = new BinTreeObject(
                "Characters/Jade_FizzShark/Skins/Skin20",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("name"), "Jade_FizzSharkSkin20"),
                    sharkMesh
                });
            var sharkTree = new BinTree(new[] { sharkSkin }, Array.Empty<string>());
            using var sharkMs = new MemoryStream();
            sharkTree.Write(sharkMs);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = new HashGuessEngine(
                HashGuessDomain.Game,
                new HashSet<ulong> { sharkBodyHash });

            game.GrepWad(
                engine,
                new ArraySegment<byte>(sharkMs.ToArray()),
                "data/characters/jade_fizzshark/skins/skin20.bin",
                "DATA/FINAL/Champions/Fizz.wad.client",
                2);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == sharkBodyTexture);
        }

        [Fact]
        public void GameTextureBuildListResolvesCrossSkinVariantTexture()
        {
            const string angelTexture = "assets/characters/jade_fizz/skins/skin23/jade_fizz_skin23_angelteemo_tx_cm.tex";
            ulong angelHash = XxHash64Ext.Hash(angelTexture);

            var knownPaths = new[]
            {
                "assets/characters/fizz/skins/skin16/fizz_skin16_angelteemo_tx_cm.tex",
                "assets/characters/fizz/skins/skin17/fizz_skin17_angelteemo_tx_cm.tex",
                "assets/characters/jade_fizz/skins/skin23/jade_fizz_skin23_tx_cm.tex"
            };

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, knownPaths));
            var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { angelHash });

            game.SubstituteTextureBuildListWords(engine, CancellationToken.None);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == angelTexture);
        }

        [Fact]
        public void GameNumberSubstitutionOnlyChangesNumbersInFileNames()
        {
            string knownPath = "assets/maps/map11/scene.dds";
            string targetPath = "assets/maps/map12/scene.dds";

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { knownPath }));
            var candidates = game.SubstituteNumbers(maximum: 20).ToList();

            Assert.DoesNotContain(candidates, candidate => candidate.Path == targetPath);
        }

        [Fact]
        public void GameSkinNumberCandidatesRespectBudget()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "data/characters/annie/skins/skin1/annie_skin1.skn",
                "data/characters/annie/skins/skin2/annie_skin2.skn",
                "data/characters/annie/skins/skin3/annie_skin3.skn"
            }));

            Assert.Equal(3, game.GenerateSkinNumberCandidates(3).Count());
        }

        [Fact]
        public void GameCharacterSubstitutionCandidatesRespectBudget()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/hud/ahri_circle.dds",
                "assets/characters/lux/hud/lux_square.dds"
            }));

            Assert.Equal(3, game.GenerateCharacterSubstitutionCandidates(3).Count());
        }

        [Fact]
        public void GameWordAttacksRespectCandidateBudget()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "data/spells/ahri_test.bin",
                "data/items/boot_1.bin"
            }));
            var neverMatching = new HashSet<ulong> { 1UL, 2UL, 3UL, 4UL };

            var substitutionEngine = new HashGuessEngine(HashGuessDomain.Game, neverMatching.ToHashSet());
            game.SubstituteBasenameWords(substitutionEngine, CancellationToken.None, candidateBudget: 3);
            Assert.Equal(3, substitutionEngine.CheckedCandidates);


            var additionEngine = new HashGuessEngine(HashGuessDomain.Game, neverMatching.ToHashSet());
            game.AddBasenameWord(additionEngine, CancellationToken.None, candidateBudget: 3);
            Assert.Equal(3, additionEngine.CheckedCandidates);
        }

        [Fact]
        public async System.Threading.Tasks.Task GameSkinGroupsBinLocalGeneratesGroupsBeyondEightSkins()
        {
            var corpus = new[] { "assets/characters/test/skins/skin0/a.dds" }
                .Concat(Enumerable.Range(1, 9).Select(skin => $"assets/characters/test/skins/skin{skin}/a.dds"))
                .ToArray();
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, corpus));
            const string tooDeep = "data/test_skins_skin0_skins_skin1_skins_skin2_skins_skin3_skins_skin4_skins_skin5_skins_skin6_skins_skin7_skins_skin8.bin";
            const string withinCap = "data/test_skins_skin0_skins_skin1_skins_skin2_skins_skin3_skins_skin4_skins_skin5_skins_skin6_skins_skin7.bin";

            var deepEngine = CreateEngine(HashGuessDomain.Game, tooDeep);
            await game.GuessSkinGroupsBin(deepEngine, CancellationToken.None);
            AssertResolved(deepEngine, tooDeep);

            var capEngine = CreateEngine(HashGuessDomain.Game, withinCap);
            await game.GuessSkinGroupsBin(capEngine, CancellationToken.None);
            AssertResolved(capEngine, withinCap);
        }

        [Fact]
        public void GameCharacterFilesResolvesSkinFilesAndPetTiers()
        {
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/skins/skin0/ahri.dds",
                "assets/characters/petdssquid/tiers/root.bin"
            }));

            const string skinPath = "data/characters/ahri/skins/skin5.bin";
            var skinEngine = CreateEngine(HashGuessDomain.Game, skinPath);
            game.GuessCharactersFiles(skinEngine, CancellationToken.None);
            AssertResolved(skinEngine, skinPath);

            const string petTierPath = "data/characters/petdssquid/tiers/tier2.bin";
            var petEngine = CreateEngine(HashGuessDomain.Game, petTierPath);
            game.GuessCharactersFiles(petEngine, CancellationToken.None);
            AssertResolved(petEngine, petTierPath);
        }

        [Fact]
        public void GameAnimationBinLinksUseDynamicCorpusAffixes()
        {
            const string expected = "assets/characters/evelynn/skins/skin01/animations/evelynn_recallin_respawn_idle_hookup.anm";
            var resolvedNames = new Dictionary<uint, string>
            {
                [Fnv1a.HashLower("respawn_idle")] = "respawn_idle"
            };
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/ahri/skins/skin0/animations/ahri_recallin_intro.anm",
                "assets/characters/akali/skins/skin0/animations/akali_run_hookup.anm"
            }), null, hash => resolvedNames.GetValueOrDefault(hash));
            var engine = CreateEngine(HashGuessDomain.Game, expected);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(CreateAnimationBin("respawn_idle", XxHash64Ext.Hash(expected))),
                "data/characters/evelynn/animations/skin1.bin",
                "Evelynn.wad.client",
                1);

            AssertResolved(engine, expected);
        }

        [Fact]
        public void GameSpecialSkinBinPathsResolvesJadeAndSkin300Series()
        {
            const string jadeBin = "data/characters/jade_xinzhao/skins/skin303.bin";
            var game = new GameHashGuesser();
            var engine = CreateEngine(HashGuessDomain.Game, jadeBin);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")),
                "data/test.bin",
                "Champions/XinZhao.wad.client",
                1);

            AssertResolved(engine, jadeBin);
        }

        [Fact]
        public void GameSpecialSkinBinPathCacheIsScopedToEachEngineRun()
        {
            var game = new GameHashGuesser();
            const string firstExpected = "gameplay.ahricomps.bin";
            var firstEngine = CreateEngine(HashGuessDomain.Game, firstExpected);

            game.GrepWad(
                firstEngine,
                new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")),
                "data/test.bin",
                "Champions/Ahri.wad.client",
                1);
            AssertResolved(firstEngine, firstExpected);

            const string secondExpected = "data/characters/ahri/skins/root.bin";
            var secondEngine = CreateEngine(HashGuessDomain.Game, secondExpected);

            game.GrepWad(
                secondEngine,
                new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")),
                "data/test.bin",
                "Champions/Ahri.wad.client",
                2);

            AssertResolved(secondEngine, secondExpected);
        }

        [Fact]
        public void GameSpecialSkinBinPathsIgnoresNonChampionWads()
        {
            var game = new GameHashGuesser();
            var engine = CreateEngine(HashGuessDomain.Game, "data/characters/data/skins/root.bin", "data/characters/global/skins/root.bin", "data/characters/ahri/skins/skin01.bin");

            game.GrepWad(engine, new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")), "data/test.bin", "DATA/FINAL/Global.wad.client", 1);
            game.GrepWad(engine, new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")), "data/test.bin", "DATA/FINAL/Maps/Shipping/Map11.wad.client", 2);
            game.GrepWad(engine, new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")), "data/test.bin", "DATA/FINAL/Data.wad.client", 3);
            game.GrepWad(engine, new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")), "data/test.bin", "Plugins/Bootstrap.windows.wad.client", 4);
            game.GrepWad(engine, new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")), "data/test.bin", "Champions/Ahri.es_ES.wad.client", 5);

            Assert.Empty(engine.Matches);
            Assert.Equal(3, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameCustomAttacksResolvesAnimationBuildListSubMethod()
        {
            const string expectedAnim = "assets/characters/tristana/skins/skin80/animations/signature_move.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/tristana/skins/skin80/animations/idle.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedAnim);

            game.RunCustomAttacks(
                engine,
                null,
                CancellationToken.None,
                new HashSet<string> { "game-custom-animations" });

            AssertResolved(engine, expectedAnim);
        }

        [Fact]
        public void GameGrepWadResolvesTristanaHallOfLegendsSkin80Bin()
        {
            const string expectedBin = "data/characters/tristana/skins/skin80.bin";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/tristana/skins/skin01/tristana_skin01_tx_cm.tex"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedBin);

            game.GrepWad(
                engine,
                new ArraySegment<byte>(Encoding.ASCII.GetBytes("PROP")),
                "data/test.bin",
                "Champions/Tristana.wad.client",
                1);

            Assert.Contains(engine.Matches.Values, m => m.Path == expectedBin);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameCustomAttacksResolvesTristanaSkin80AnimationLearnedFromAnotherChampionCorpus()
        {
            const string expectedAnim = "assets/characters/tristana/skins/skin80/animations/run_homeguard_to_run_fast.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/yasuo/skins/skin01/animations/run_homeguard_to_run_fast.anm",
                "assets/characters/tristana/skins/skin80/animations/idle.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedAnim);

            game.RunCustomAttacks(
                engine,
                null,
                CancellationToken.None,
                new HashSet<string> { "game-custom-animations" });

            AssertResolved(engine, expectedAnim);
            HashGuessMatch match = Assert.Single(engine.Matches).Value;
            Assert.Equal(HashGuessStrategy.WordlistVariant, match.Strategy);
            Assert.Equal("GAME Custom: animation actions build-list", match.SourceWadPath);
        }

        [Fact]
        public void GameCustomAnimationBuildListPrioritizesRelatedAttackActionsAcrossAllPaths()
        {
            const string run = "assets/characters/tristana/skins/skin80/animations/attack_crit_to_run.anm";
            const string runFast = "assets/characters/tristana/skins/skin80/animations/attack_crit_to_run_fast.anm";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/aatrox/skins/base/animations/idle.anm",
                "assets/characters/milio/skins/base/animations/attack_crit.anm",
                "assets/characters/tristana/skins/skin80/animations/attack2_to_run.anm",
                "assets/characters/tristana/skins/skin80/animations/attack2_to_run_fast.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, run, runFast);

            long checkedCandidates = game.SubstituteAnimationBuildListWords(
                engine,
                CancellationToken.None,
                candidateBudget: 10_000);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(new[] { run, runFast }.OrderBy(path => path), engine.Matches.Values.Select(match => match.Path).OrderBy(path => path));
            Assert.InRange(checkedCandidates, 1, 10_000);
        }

        [Fact]
        public void GameIdenticalCopiesRewritesSkinNumbersAndPrependsCharacterSkinPrefix()
        {
            const string knownSwapSource = "assets/characters/brand/skins/skin53/xinzhaorework_skin47_arm_tx_cm.tex";
            const string knownPrefixSource = "assets/characters/soraka/skins/skin37/gold_rma.tex";
            const string knownTargetFolderBin = "data/characters/soraka/skins/skin72.bin";
            const string knownNamiFolderMarker = "assets/characters/nami/skins/skin70/nami_skin70_tx_cm.tex";
            const string expectedRewritten = "assets/characters/nami/skins/skin70/xinzhaorework_skin70_arm_tx_cm.tex";
            const string expectedPrefixed = "assets/characters/soraka/skins/skin72/soraka_skin72_gold_rma.tex";

            string directory = Path.Combine(Path.GetTempPath(), $"assetsmanager-copies-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                byte[] swapBytes = Encoding.UTF8.GetBytes("identical-arm-texture-payload");
                byte[] goldBytes = Encoding.UTF8.GetBytes("identical-gold-rma-payload");
                byte[] binBytes = Encoding.ASCII.GetBytes("PROP");

                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(knownSwapSource, () => new MemoryStream(swapBytes), WadChunkCompression.None),
                    new WadBakeEntry(knownPrefixSource, () => new MemoryStream(goldBytes), WadChunkCompression.None)
                }, Path.Combine(directory, "Source.wad.client"), new WadBakeSettings());

                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(knownNamiFolderMarker, () => new MemoryStream(binBytes), WadChunkCompression.None),
                    new WadBakeEntry(expectedRewritten, () => new MemoryStream(swapBytes), WadChunkCompression.None)
                }, Path.Combine(directory, "Nami.wad.client"), new WadBakeSettings());

                WadBuilder.Bake(new[]
                {
                    new WadBakeEntry(knownTargetFolderBin, () => new MemoryStream(binBytes), WadChunkCompression.None),
                    new WadBakeEntry(expectedPrefixed, () => new MemoryStream(goldBytes), WadChunkCompression.None)
                }, Path.Combine(directory, "Soraka.wad.client"), new WadBakeSettings());

                var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
                {
                    knownSwapSource, knownPrefixSource, knownTargetFolderBin, knownNamiFolderMarker
                }));
                var engine = CreateEngine(HashGuessDomain.Game, expectedRewritten, expectedPrefixed);

                game.GuessIdenticalCopies(engine, directory, CancellationToken.None);

                Assert.Equal(0, engine.RemainingUnknownCount);
                Assert.Equal(2, engine.Matches.Count);
                Assert.Contains(engine.Matches.Values, match => match.Path == expectedRewritten);
                Assert.Contains(engine.Matches.Values, match => match.Path == expectedPrefixed);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void GameGrepWadResolvesHashedMaterialsAndGluedSubmeshRoles()
        {
            const string bloomExpected = "assets/characters/nami/skins/skin69/nami_skin69_bodybloommask_tx_cm.tex";
            const string gluedSubmeshExpected = "assets/characters/sona/skins/skin77/sona_skin77_genre3hair_vfx_tx_cm.tex";

            var bloomSampler = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("StaticMaterialShaderSamplerDef"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("textureName"), "BloomMask_Texture"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(bloomExpected))
                });
            var hashedMaterial = new BinTreeObject(
                0xdeadbeef,
                Fnv1a.HashLower("StaticMaterialDef"),
                new BinTreeProperty[]
                {
                    new BinTreeHash64(0x8d39bde6, 0x1234567890abcdef),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("samplerValues"),
                        BinPropertyType.Embedded,
                        new[] { bloomSampler })
                });
            var namiTree = new BinTree(new[] { hashedMaterial }, Array.Empty<string>());
            using var namiStream = new MemoryStream();
            namiTree.Write(namiStream);

            var submeshOverride = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("submesh"), "Genre3_Hair_Vfx"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), XxHash64Ext.Hash(gluedSubmeshExpected))
                });
            var sonaMesh = new BinTreeStruct(
                Fnv1a.HashLower("skinMeshProperties"),
                Fnv1a.HashLower("SkinMeshDataProperties"),
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("materialOverride"),
                        BinPropertyType.Embedded,
                        new[] { submeshOverride })
                });
            var sonaSkin = new BinTreeObject(
                "Characters/Sona/Skins/Skin77",
                "SkinCharacterDataProperties",
                new BinTreeProperty[] { sonaMesh });
            var sonaTree = new BinTree(new[] { sonaSkin }, Array.Empty<string>());
            using var sonaStream = new MemoryStream();
            sonaTree.Write(sonaStream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, bloomExpected, gluedSubmeshExpected);

            game.GrepWad(engine, new ArraySegment<byte>(namiStream.ToArray()), "data/characters/nami/skins/skin69.bin", "Nami.wad.client", 1);
            game.GrepWad(engine, new ArraySegment<byte>(sonaStream.ToArray()), "data/characters/sona/skins/skin77.bin", "Sona.wad.client", 2);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(2, engine.Matches.Count);
            Assert.Contains(engine.Matches.Values, match => match.Path == bloomExpected);
            Assert.Contains(engine.Matches.Values, match => match.Path == gluedSubmeshExpected);
        }

        [Fact]
        public void GameGrepWadResolvesPngToTexLiteralAndContainerChannelSiblings()
        {
            const string knownNormal = "assets/maps/terrainpaint/paintlayers/mantis/visualspike/mantis_visualspike_voidtendrils_ac_n.tex";
            const string expectedAlbedo = "assets/maps/terrainpaint/paintlayers/mantis/visualspike/mantis_visualspike_voidtendrils_ac_alb.tex";
            const string expectedBannerTex = "assets/esports/sponsoredbanners/secret/loio_redbull.tex";

            var tex1 = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("ShaderTexture"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("name"), "VoidNormal"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("defaultTexturePath"), XxHash64Ext.Hash(knownNormal))
                });
            var tex2 = new BinTreeEmbedded(
                0,
                Fnv1a.HashLower("ShaderTexture"),
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("name"), "VoidAlb"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("defaultTexturePath"), XxHash64Ext.Hash(expectedAlbedo))
                });
            var customShader = new BinTreeObject(
                "Shaders/StaticMesh/Mantis_Env_Baked_PBR",
                "CustomShaderDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("DefaultBannerTexturePath"), "ASSETS/Esports/SponsoredBanners/Secret/Loio_Redbull.png"),
                    new BinTreeUnorderedContainer(
                        Fnv1a.HashLower("textures"),
                        BinPropertyType.Embedded,
                        new[] { tex1, tex2 })
                });
            var tree = new BinTree(new[] { customShader }, Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { knownNormal }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedAlbedo, expectedBannerTex);

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), "data/shaders/shaders.bin", "Shaders.wad.client", 1);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Equal(2, engine.Matches.Count);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedAlbedo);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedBannerTex);
        }

        [Fact]
        public void GameCharacterFilesAndBannersAndAnimationBinResolveNewPatterns()
        {
            const string jadeAnim = "assets/characters/jade_quinnvalor/animations/quinnvalor_run_in.anm";
            const string loioBanner = "assets/esports/sponsoredbanners/secret/loio_redbull.tex";
            const string singleWordAnim = "assets/characters/sona/skins/skin77/animations/genre1_dance.anm";

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/quinnvalor/skins/base/animations/quinnvalor_run_in.anm",
                "assets/esports/sponsoredbanners/secret/lck_redbull.tex",
                "assets/characters/sona/skins/skin77/animations/genre1_recall.anm",
                "assets/characters/sona/skins/skin77/animations/dance.anm"
            }));

            var jadeEngine = CreateEngine(HashGuessDomain.Game, jadeAnim);
            game.GuessCharactersFiles(jadeEngine, CancellationToken.None, characters: new[] { "quinnvalor" });
            AssertResolved(jadeEngine, jadeAnim);

            var bannerEngine = CreateEngine(HashGuessDomain.Game, loioBanner);
            game.GuessEsportsBanners(bannerEngine, null, CancellationToken.None);
            AssertResolved(bannerEngine, loioBanner);

            var animEngine = CreateEngine(HashGuessDomain.Game, singleWordAnim);
            long animChecks = game.SubstituteReferencedAnimationSuffixes(
                animEngine,
                new HashSet<(string Character, string Container)> { ("sona", "skin77") },
                CancellationToken.None);
            Assert.True(animChecks > 0);
            AssertResolved(animEngine, singleWordAnim);
        }

        [Fact]
        public void GameGrepWadResolvesItemJadeAndAutoatlasTexVariants()
        {
            const string knownBase = "assets/items/icons2d/3032_innervating_locket.dds";
            const string knownAtlas = "assets/items/icons2d/autoatlas/largeicons/2052_poro_snack_discoball.png";
            const string expectedJade = "assets/items/icons2d/3032_innervating_locket_jade.tex";
            const string expectedDisco = "assets/items/icons2d/2052_poro_snack_discoball.tex";

            var anvilObj = new BinTreeObject(
                "Anvil/447104",
                "AnvilData",
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("AugmentSmallIconPath"), XxHash64Ext.Hash(expectedJade))
                });
            var tree = new BinTree(new[] { anvilObj }, Array.Empty<string>());
            using var stream = new MemoryStream();
            tree.Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { knownBase, knownAtlas }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedJade, expectedDisco);

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), "data/maps/shipping/map30/map30.bin", "Map30.wad.client", 1);

            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedJade);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedDisco);
        }

        [Fact]
        public void GameGrepWadResolvesAnimationSoundEventsStancesAndTransitions()
        {
            const string expectedToDash = "assets/characters/akali/skins/skin102/animations/spell3_jump_todash.anm";
            const string expectedInCombat = "assets/characters/akali/skins/skin102/animations/run_fast_to_run_fast_incombat.anm";
            const string expectedTigerRun = "assets/characters/jade_udyr/skins/base/animations/tiger_run.anm";
            const string expectedJokeA = "assets/characters/janna/skins/skin67/animations/joke_a.anm";
            const string expectedJokeB = "assets/characters/janna/skins/skin67/animations/joke_b.anm";

            BinTreeObject BuildAnimGraph(string entryPath, params (string Key, string TargetPath, string SoundEvent)[] entries)
            {
                var mapEntries = new List<KeyValuePair<BinTreeProperty, BinTreeProperty>>();
                foreach (var (key, target, sound) in entries)
                {
                    var animRes = new BinTreeEmbedded(
                        Fnv1a.HashLower("mAnimationResourceData"),
                        Fnv1a.HashLower("AnimationResourceData"),
                        new BinTreeProperty[]
                        {
                            new BinTreeWadChunkLink(Fnv1a.HashLower("mAnimationFilePath"), XxHash64Ext.Hash(target))
                        });
                    var clipProps = new List<BinTreeProperty> { animRes };
                    if (!string.IsNullOrEmpty(sound))
                    {
                        var soundEvt = new BinTreeEmbedded(
                            0,
                            Fnv1a.HashLower("SoundEventData"),
                            new BinTreeProperty[] { new BinTreeString(Fnv1a.HashLower("mSoundName"), sound) });
                        clipProps.Add(new BinTreeMap(
                            Fnv1a.HashLower("mEventDataMap"),
                            BinPropertyType.Hash,
                            BinPropertyType.Embedded,
                            new[]
                            {
                                new KeyValuePair<BinTreeProperty, BinTreeProperty>(new BinTreeHash(0, Fnv1a.HashLower("Audio")), soundEvt)
                            }));
                    }

                    mapEntries.Add(new KeyValuePair<BinTreeProperty, BinTreeProperty>(
                        new BinTreeHash(0, Fnv1a.HashLower(key)),
                        new BinTreeEmbedded(0, Fnv1a.HashLower("AtomicClipData"), clipProps)));
                }

                return new BinTreeObject(
                    entryPath,
                    "AnimationGraphData",
                    new BinTreeProperty[]
                    {
                        new BinTreeMap(Fnv1a.HashLower("mClipDataMap"), BinPropertyType.Hash, BinPropertyType.Embedded, mapEntries)
                    });
            }

            byte[] WriteTree(BinTreeObject obj)
            {
                var tree = new BinTree(new[] { obj }, Array.Empty<string>());
                using var ms = new MemoryStream();
                tree.Write(ms);
                return ms.ToArray();
            }

            var akaliBytes = WriteTree(BuildAnimGraph(
                "Characters/Akali/Animations/Skin102",
                ("Spell3_Jump_to_Dash", expectedToDash, null),
                ("run_fast_to_run_fast_incombat", expectedInCombat, null)));
            var udyrBytes = WriteTree(BuildAnimGraph(
                "Characters/Jade_Udyr/Animations/Skin0",
                ("Spell1_Run", expectedTigerRun, null)));
            var jannaBytes = WriteTree(BuildAnimGraph(
                "Characters/Janna/Animations/Skin67",
                ("UnmappedJokeClipA", expectedJokeA, "Play_sfx_JannaSkin67_Joke3DA_buffactivate"),
                ("UnmappedJokeClipB", expectedJokeB, null)));

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/characters/akali/skins/base/animations/akali_base_run_fast.anm",
                "assets/characters/akali/skins/base/animations/spell3_jump_to_dash.anm",
                "assets/characters/jade_udyr/skins/base/animations/idle1.anm",
                "assets/characters/janna/skins/skin67/animations/idle1.anm"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedToDash, expectedInCombat, expectedTigerRun, expectedJokeA, expectedJokeB);

            game.GrepWad(engine, new ArraySegment<byte>(akaliBytes), "data/characters/akali/animations/skin102.bin", "Akali.wad.client", 1);
            game.GrepWad(engine, new ArraySegment<byte>(udyrBytes), "data/characters/jade_udyr/animations/skin0.bin", "Udyr.wad.client", 2);
            game.GrepWad(engine, new ArraySegment<byte>(jannaBytes), "data/characters/janna/skins/skin67.bin", "Janna.wad.client", 3);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedToDash);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedInCombat);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedTigerRun);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedJokeA);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedJokeB);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameGrepWadResolvesGearUpgradeCompoundSamplerParticleAndTftTextures()
        {
            const string gearDistortion = "assets/characters/sona/skins/skin77/sona_skin77_gear02_hair_distortion.tex";
            const string compoundScreenSpace = "assets/characters/tristana/skins/skin80/tristana_skin80_tassel_screenspace_mask_tx_cm.tex";
            const string particleMask = "assets/characters/petchibijinx/skins/skin4/particles/mat_chibijinx_skin4_radialblur_cracks_mask.tex";
            const string tftPaddedOuterwear = "assets/characters/tft_sushiconveyorbelt_props/skins/skin04/tft_sushiconveyorbelt_outerwear_tx.tex";

            byte[] WriteTree(params BinTreeObject[] objs)
            {
                var tree = new BinTree(objs, Array.Empty<string>());
                using var ms = new MemoryStream();
                tree.Write(ms);
                return ms.ToArray();
            }

            var sonaMat = new BinTreeObject(
                "Characters/Sona/Skins/Skin77/Materials/HairMat",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(Fnv1a.HashLower("samplerValues"), BinPropertyType.Embedded, new[]
                    {
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "Distortion_Texture"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(gearDistortion))
                        })
                    })
                });
            var sonaGear = new BinTreeObject(
                "Characters/Sona/Skins/Skin77/Gear2",
                "GearSkinUpgrade",
                new BinTreeProperty[]
                {
                    new BinTreeEmbedded(Fnv1a.HashLower("mGearData"), Fnv1a.HashLower("GearData"), new BinTreeProperty[]
                    {
                        new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                        {
                            new BinTreeUnorderedContainer(Fnv1a.HashLower("materialOverride"), BinPropertyType.Embedded, new[]
                            {
                                new BinTreeEmbedded(0, Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"), new BinTreeProperty[]
                                {
                                    new BinTreeString(Fnv1a.HashLower("submesh"), "Genre2_Hair_VFX"),
                                    new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), XxHash64Ext.Hash(gearDistortion))
                                })
                            })
                        })
                    })
                });

            var tristanaMat = new BinTreeObject(
                "Characters/Tristana/Skins/Skin80/Materials/Tassel_MAT_inst",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("name"), "Characters/Tristana/Skins/Skin80/Materials/Tassel_MAT_inst"),
                    new BinTreeUnorderedContainer(Fnv1a.HashLower("samplerValues"), BinPropertyType.Embedded, new[]
                    {
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "Pattern_Mask"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(compoundScreenSpace))
                        }),
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "ScreenSpace_Texture"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash("assets/shared/materials/blank.tex"))
                        })
                    })
                });

            var jinxMat = new BinTreeObject(
                "Characters/PetChibiJinx/Skins/Skin4/Materials/Mat_ChibiJinx_Skin4_RadialBlur_Cracks",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("name"), "Characters/PetChibiJinx/Skins/Skin4/Materials/Mat_ChibiJinx_Skin4_RadialBlur_Cracks"),
                    new BinTreeUnorderedContainer(Fnv1a.HashLower("samplerValues"), BinPropertyType.Embedded, new[]
                    {
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "Mask"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(particleMask))
                        })
                    })
                });

            var tftSkin = new BinTreeObject(
                "Characters/TFT_SushiConveyorBelt_Props/Skins/Skin4",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("championSkinName"), "TFT_SushiConveyorBelt_Chief"),
                    new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                    {
                        new BinTreeString(Fnv1a.HashLower("simpleSkin"), "ASSETS/Characters/TFT_SushiConveyorBelt_Props/Skins/Skin04/TFT_SushiConveyorBelt_Props_Skin04.skn"),
                        new BinTreeUnorderedContainer(Fnv1a.HashLower("materialOverride"), BinPropertyType.Embedded, new[]
                        {
                            new BinTreeEmbedded(0, Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"), new BinTreeProperty[]
                            {
                                new BinTreeString(Fnv1a.HashLower("submesh"), "Outerwear_A"),
                                new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), XxHash64Ext.Hash(tftPaddedOuterwear))
                            })
                        })
                    })
                });

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, gearDistortion, compoundScreenSpace, particleMask, tftPaddedOuterwear);

            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(sonaMat, sonaGear)), "data/characters/sona/skins/skin77.bin", "Sona.wad.client", 1);
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(tristanaMat)), "data/characters/tristana/skins/skin80.bin", "Tristana.wad.client", 2);
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(jinxMat)), "data/characters/petchibijinx/skins/skin4.bin", "Companions.wad.client", 3);
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(tftSkin)), "data/characters/tft_sushiconveyorbelt_props/skins/skin4.bin", "Map22.wad.client", 4);

            Assert.Contains(engine.Matches.Values, match => match.Path == gearDistortion);
            Assert.Contains(engine.Matches.Values, match => match.Path == compoundScreenSpace);
            Assert.Contains(engine.Matches.Values, match => match.Path == particleMask);
            Assert.Contains(engine.Matches.Values, match => match.Path == tftPaddedOuterwear);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameBasicSuiteSubstitutesSynchronizedYearsAndJadeDdsToTex()
        {
            const string expectedBorder = "assets/rewards/ranked/season2026eos/season2026eos_victorious_border_gold.tex";
            const string expectedBanner = "assets/loadouts/summonerbanners/flags/worlds2026/flag_worlds2026_1_tx.tex";
            const string expectedJadeTex = "assets/characters/jade_volibear/skins/skin01/volibear_king_tx_cm.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/rewards/ranked/season2025eos/season2025eos_victorious_border_gold.tex",
                "assets/loadouts/summonerbanners/flags/worlds2025/flag_worlds2025_1_tx.tex",
                "assets/characters/volibear/skins/skin01/volibear_king_tx_cm.dds"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedBorder, expectedBanner, expectedJadeTex);

            game.GuessLearnedPaddedNumbers(engine, CancellationToken.None);
            game.GuessCharactersFiles(engine, CancellationToken.None);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedBorder);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedBanner);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedJadeTex);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameGrepWadResolvesMatPrefixedSubmeshesAndBannerMultiwordSponsors()
        {
            const string expectedUdyr = "assets/characters/jade_udyr/skins/skin02/udyr_primal_turtle_tx_cm.tex";
            const string expectedBanner = "assets/esports/sponsoredbanners/secret/msi_lol_esports_2026.tex";
            var udyrSkin = new BinTreeObject(
                "Characters/Jade_Udyr/Skins/Skin2",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                    {
                        new BinTreeString(Fnv1a.HashLower("simpleSkin"), "ASSETS/Characters/Jade_Udyr/Skins/Skin02/Jade_Udyr_Primal.skn"),
                        new BinTreeUnorderedContainer(Fnv1a.HashLower("materialOverride"), BinPropertyType.Embedded, new[]
                        {
                            new BinTreeEmbedded(0, Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"), new BinTreeProperty[]
                            {
                                new BinTreeString(Fnv1a.HashLower("submesh"), "Mat_Turtle"),
                                new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), XxHash64Ext.Hash(expectedUdyr))
                            })
                        })
                    })
                });

            using var stream = new MemoryStream();
            new BinTree(new[] { udyrSkin }, Array.Empty<string>()).Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                "assets/esports/sponsoredbanners/secret/msi_2025_lolesports.tex"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedUdyr, expectedBanner);

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), "data/characters/jade_udyr/skins/skin2.bin", "Udyr.wad.client", 1);
            game.GuessEsportsBanners(engine, null, CancellationToken.None);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedUdyr);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedBanner);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameGrepWadResolvesCompoundSkinTexturesFromBinIdentifierWordPairs()
        {
            const string expectedWaveScreen = "assets/characters/yasuo/skins/skin97/yasuo_skin97_wavescreen_tx_cm.tex";
            const string expectedHairBubbles = "assets/characters/zoe/skins/skin46/zoe_skin46_hair_bubbles_tx_cm.tex";

            var yasuoMat = new BinTreeObject(
                "Characters/Yasuo/Skins/Skin97/Materials/OpaqueMat",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(Fnv1a.HashLower("samplerValues"), BinPropertyType.Embedded, new[]
                    {
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "Diffuse_Texture"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(expectedWaveScreen))
                        })
                    }),
                    new BinTreeString(Fnv1a.HashLower("paramName"), "Anim_Wave_Dir")
                });
            var yasuoSkin = new BinTreeObject(
                "Characters/Yasuo/Skins/Skin97",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                    {
                        new BinTreeUnorderedContainer(Fnv1a.HashLower("materialOverride"), BinPropertyType.Embedded, new[]
                        {
                            new BinTreeEmbedded(0, Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"), new BinTreeProperty[]
                            {
                                new BinTreeString(Fnv1a.HashLower("submesh"), "ScreenSheath")
                            })
                        })
                    })
                });

            var zoeMat = new BinTreeObject(
                "Characters/Zoe/Skins/Skin46/Materials/HairMat",
                "StaticMaterialDef",
                new BinTreeProperty[]
                {
                    new BinTreeUnorderedContainer(Fnv1a.HashLower("samplerValues"), BinPropertyType.Embedded, new[]
                    {
                        new BinTreeEmbedded(0, Fnv1a.HashLower("StaticMaterialShaderSamplerDef"), new BinTreeProperty[]
                        {
                            new BinTreeString(Fnv1a.HashLower("TextureName"), "Pattern_01"),
                            new BinTreeWadChunkLink(Fnv1a.HashLower("texturePath"), XxHash64Ext.Hash(expectedHairBubbles))
                        })
                    }),
                    new BinTreeString(Fnv1a.HashLower("paramName"), "BubblesIntensity")
                });
            var zoeSkin = new BinTreeObject(
                "Characters/Zoe/Skins/Skin46",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                    {
                        new BinTreeUnorderedContainer(Fnv1a.HashLower("materialOverride"), BinPropertyType.Embedded, new[]
                        {
                            new BinTreeEmbedded(0, Fnv1a.HashLower("SkinMeshDataProperties_MaterialOverride"), new BinTreeProperty[]
                            {
                                new BinTreeString(Fnv1a.HashLower("submesh"), "Hair")
                            })
                        })
                    })
                });

            byte[] WriteTree(params BinTreeObject[] objects)
            {
                using var stream = new MemoryStream();
                new BinTree(objects, Array.Empty<string>()).Write(stream);
                return stream.ToArray();
            }

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
            var engine = CreateEngine(HashGuessDomain.Game, expectedWaveScreen, expectedHairBubbles);

            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(yasuoMat, yasuoSkin)), "data/characters/yasuo/skins/skin97.bin", "Yasuo.wad.client", 1);
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(zoeMat, zoeSkin)), "data/characters/zoe/skins/skin46.bin", "Zoe.wad.client", 2);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedWaveScreen);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedHairBubbles);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }

        [Fact]
        public void GameGrepWadProjectsAnvilItemIconsToAutoAtlasAndLaterMapBins()
        {
            const string knownSmallIcon = "assets/items/icons2d/9503_fatetaker.tex";
            const string knownAtlasDirSample = "assets/items/icons2d/autoatlas/xlborderedicons/7108_runecarver.tex";
            const string expectedXlBordered = "assets/items/icons2d/autoatlas/xlborderedicons/9503_fatetaker.tex";
            const string expectedCrown = "assets/items/icons2d/autoatlas/xlborderedicons/3150_crown_of_spring.tex";

            Assert.Equal(0x5fc10fd6dae13e44UL, XxHash64Ext.Hash(expectedXlBordered));
            Assert.Equal(0xfe2f3f67ed3cf236UL, XxHash64Ext.Hash(expectedCrown));

            var map11Empty = new BinTreeObject("Maps/Shipping/Map11", "MapPlaceableContainer", Array.Empty<BinTreeProperty>());
            var anvilObj1 = new BinTreeObject(
                "Maps/Shipping/Map30/Anvil1",
                "AnvilData",
                new BinTreeProperty[]
                {
                    new BinTreeWadChunkLink(Fnv1a.HashLower("AugmentSmallIconPath"), XxHash64Ext.Hash(knownSmallIcon)),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("AugmentLargeIconPath"), XxHash64Ext.Hash(expectedXlBordered))
                });
            var anvilObj2 = new BinTreeObject(
                "Maps/Shipping/Map30/Anvil2",
                "AnvilData",
                new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("AugmentSmallIconPath"), "assets/items/icons2d/3150_crown_of_spring.tex"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("AugmentLargeIconPath"), XxHash64Ext.Hash(expectedCrown))
                });

            byte[] WriteTree(params BinTreeObject[] objects)
            {
                using var stream = new MemoryStream();
                new BinTree(objects, Array.Empty<string>()).Write(stream);
                return stream.ToArray();
            }

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                knownSmallIcon,
                knownAtlasDirSample
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedXlBordered, expectedCrown);

            // Scanning an earlier map BIN must not prevent a later map BIN from projecting its own item icon stems.
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(map11Empty)), "data/maps/shipping/map11/map11.bin", "Map11.wad.client", 1);
            Assert.Empty(engine.Matches);
            game.GrepWad(engine, new ArraySegment<byte>(WriteTree(anvilObj1, anvilObj2)), "data/maps/shipping/map30/map30.bin", "Map30.wad.client", 2);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedXlBordered);
            Assert.Contains(engine.Matches.Values, match => match.Path == expectedCrown);
            Assert.Equal(0, engine.RemainingUnknownCount);
            Assert.All(engine.Matches.Values, match =>
            {
                Assert.Equal("Map30.wad.client", match.SourceWadPath);
                Assert.Equal(2UL, match.SourceChunkHash);
            });
        }

        [Fact]
        public void GameGrepLearnsAtlasFoldersFromBinStringsForOneSessionOnly()
        {
            const string directory = "assets/items/icons2d/autoatlas/future/season/";
            const string compact = directory + "42_newitem.tex";
            const string fallback = directory + "99_spare.dds";
            const string absent = "assets/items/icons2d/autoatlas/xlborderedicons/99_spare.tex";
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game,
                new[] { "assets/items/icons2d/99_spare.tex" }));

            void Scan(HashGuessEngine engine, string sample)
            {
                var obj = new BinTreeObject("Map/Anvil", "AnvilData", new BinTreeProperty[]
                {
                    new BinTreeString(Fnv1a.HashLower("sample"), sample),
                    new BinTreeString(Fnv1a.HashLower("small"), "assets/items/icons2d/42_new_item.tex"),
                    new BinTreeWadChunkLink(Fnv1a.HashLower("large"), XxHash64Ext.Hash(compact))
                });
                using var stream = new MemoryStream();
                new BinTree(new[] { obj }, Array.Empty<string>()).Write(stream);
                game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), "data/maps/map.bin", "Map.wad.client", 7);
            }

            var first = CreateEngine(HashGuessDomain.Game, compact, fallback, absent);
            Scan(first, directory + "other.png");
            Assert.Equal(compact, Assert.Single(first.Matches.Values).Path);
            Assert.Throws<OperationCanceledException>(() => game.CompleteItemIconSearch(first, new CancellationToken(true)));
            game.CompleteItemIconSearch(first, CancellationToken.None);
            Assert.Equal(0UL, first.Matches[XxHash64Ext.Hash(fallback)].SourceChunkHash);
            Assert.Equal(XxHash64Ext.Hash(absent), Assert.Single(first.UnknownHashes));
            long attempts = first.CheckedCandidates;
            game.CompleteItemIconSearch(first, CancellationToken.None);
            Assert.Equal(attempts, first.CheckedCandidates);

            var second = CreateEngine(HashGuessDomain.Game, compact, fallback, absent);
            Scan(second, "assets/items/icons2d/other.png");
            game.CompleteItemIconSearch(second, CancellationToken.None);
            Assert.Empty(second.Matches);
        }

        [Theory]
        [InlineData("largeicons", "88", "smallicons", "44", 0xc5209d5d30813c3fUL)]
        [InlineData("smallicons", "44", "largeicons", "88", 0x86d45d776ef2f108UL)]
        [InlineData("original", "32", "alternate", "128", 0x39867718c61f73aeUL)]
        public void GameAtlasLearnsSiblingSizesWithoutTheDestinationSubfolder(
            string from, string original, string to, string size, ulong target)
        {
            const string root = "assets/items/icons2d/autoatlas/";
            string expected = $"{root}{to}/kiwi/aram_ultimatehydra_{size}.png";
            Assert.Equal(target, XxHash64Ext.Hash(expected));
            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[]
            {
                $"{root}{from}/first{original}.png", $"{root}{to}/first{size}.png",
                $"{root}{from}/second{original}.png", $"{root}{to}/second{size}.png",
                $"{root}{from}/kiwi/aram_ultimatehydra_{original}.png",
                $"{root}{from}/other/unrelated{original}.png"
            }));
            var engine = CreateEngine(HashGuessDomain.Game, expected, $"{root}{to}/other/unrelated{size}.png");
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write("IMAA"u8);
            writer.Write(1u);
            writer.Write(1UL);
            writer.Write(1u);
            writer.Write(target);
            writer.Write(0f); writer.Write(0f); writer.Write(1f); writer.Write(1f);
            writer.Write(0u);
            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), $"{root}{to}/atlas_info.bin", "Global.wad.client", 17);
            var match = Assert.Single(engine.Matches.Values);
            Assert.Equal(expected, match.Path);
            Assert.Equal(17UL, match.SourceChunkHash);
            Assert.Single(engine.UnknownHashes);
        }

        [Theory]
        [InlineData("janna", "skin75", 0x570b47de3c957c55UL)]
        [InlineData("jarvaniv", "skin57", 0x3b25d015ddba0e70UL)]
        public void GameGrepWadProjectsPrefixedLegacySkinTexturesForRemakeSkins(string owner, string skin, ulong expectedHash)
        {
            string knownLegacyTexture = $"assets/characters/{owner}/skins/skin04/{owner}_warhero_tx_cm.tex";
            string expectedRemakeTexture = $"assets/characters/{owner}/skins/{skin}/{owner}_{skin}_{owner}_warhero_tx_cm.tex";
            Assert.Equal(expectedHash, XxHash64Ext.Hash(expectedRemakeTexture));

            var skinObj = new BinTreeObject(
                $"Characters/{owner}/Skins/{skin}",
                "SkinCharacterDataProperties",
                new BinTreeProperty[]
                {
                    new BinTreeEmbedded(Fnv1a.HashLower("skinMeshProperties"), Fnv1a.HashLower("SkinMeshDataProperties"), new BinTreeProperty[]
                    {
                        new BinTreeString(Fnv1a.HashLower("simpleSkin"), $"assets/characters/{owner}/skins/{skin}/{owner}_{skin}.skn"),
                        new BinTreeWadChunkLink(Fnv1a.HashLower("texture"), XxHash64Ext.Hash(expectedRemakeTexture))
                    })
                });

            using var stream = new MemoryStream();
            new BinTree(new[] { skinObj }, Array.Empty<string>()).Write(stream);

            var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { knownLegacyTexture }));
            var engine = CreateEngine(HashGuessDomain.Game, expectedRemakeTexture);

            game.GrepWad(engine, new ArraySegment<byte>(stream.ToArray()), $"data/characters/{owner}/skins/{skin}.bin", $"{owner}.wad.client", 1);

            Assert.Contains(engine.Matches.Values, match => match.Path == expectedRemakeTexture);
            Assert.Equal(0, engine.RemainingUnknownCount);
        }
    }
}
