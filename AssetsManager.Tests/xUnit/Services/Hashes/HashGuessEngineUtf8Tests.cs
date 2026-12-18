using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Hashes.Guessers;
using AssetsManager.Services.Hashes.Guessers.Game;
using AssetsManager.Views.Models.Hashes;
using LeagueToolkit.Hashing;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Hashes;

public sealed class HashGuessEngineUtf8Tests
{
    [Theory]
    [InlineData(133031)]
    [InlineData(4400000)]
    public void BatchedTextureChecksPreserveSerialOrderBudgetAndCounters(long budget)
    {
        const int width = 66001;
        var prefixes = Enumerable.Range(0, width).Select(i => Encoding.UTF8.GetBytes($"assets/{i}_")).ToArray();
        prefixes[4] = prefixes[3];
        prefixes[5] = Encoding.UTF8.GetBytes(new string('x', 640) + "\u00e9");
        var suffixes = Enumerable.Range(0, 65).Select(i => Encoding.UTF8.GetBytes($"skin{i}.tex")).ToArray();
        var expected = new[] { (3, 1), (5, 1), (width - 1, 2), (1028, 3), (11, 64) }
            .Select(pair => Encoding.UTF8.GetString(prefixes[pair.Item1]) + Encoding.UTF8.GetString(suffixes[pair.Item2]))
            .ToArray();
        int caller = Environment.CurrentManagedThreadId;
        (long Count, long Discarded, string[] Hits) Run(bool batched)
        {
            var hits = new List<string>();
            var engine = new HashGuessEngine(HashGuessDomain.Game,
                expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet(), match =>
                {
                    Assert.Equal(caller, Environment.CurrentManagedThreadId);
                    Assert.Equal("textures", match.SourceWadPath);
                    hits.Add(match.Path);
                });
            long count = 0;
            if (batched)
                count = engine.CheckUtf8Combinations(prefixes, suffixes, 1, 64, budget,
                    HashGuessStrategy.WordlistVariant, "textures", CancellationToken.None, null);
            else
                for (int row = 1; row <= 64 && engine.RemainingUnknownCount > 0 && count < budget; row++)
                foreach (byte[] prefix in prefixes)
                {
                    engine.CheckNormalizedUtf8Parts(prefix, default, suffixes[row], HashGuessStrategy.WordlistVariant, "textures");
                    if (++count == budget || engine.RemainingUnknownCount == 0) break;
                }
            Assert.Equal(engine.CheckedCandidates, count);
            return (count, engine.DiscardedCandidates, hits.ToArray());
        }
        var serial = Run(false);
        var batched = Run(true);
        Assert.Equal(Math.Min(budget, 63L * width + 12), batched.Count);
        Assert.Equal(serial.Count, batched.Count);
        Assert.Equal(serial.Discarded, batched.Discarded);
        Assert.Equal(serial.Hits, batched.Hits);
        Assert.Equal(expected.Take(budget == 133031 ? 4 : 5), batched.Hits);
    }

    [Fact]
    public void BatchedTextureChecksVisitEveryPairAcrossPrefixBoundaries()
    {
        string[] prefixes = Enumerable.Range(0, 1025).Select(i => $"assets/skin{i}/body_").ToArray();
        string[] suffixes = Enumerable.Range(0, 64).Select(i => $"pattern{i}.tex").ToArray();
        var expected = suffixes.SelectMany(suffix => prefixes.Select(prefix => prefix + suffix)).ToArray();
        var pending = expected.Select(path => XxHash64Ext.Hash(path)).ToHashSet();
        pending.Add(42);
        var actual = new List<string>();
        var engine = new HashGuessEngine(HashGuessDomain.Game, pending, match => actual.Add(match.Path));
        long count = engine.CheckUtf8Combinations(prefixes.Select(Encoding.UTF8.GetBytes).ToArray(),
            suffixes.Select(Encoding.UTF8.GetBytes).ToArray(), 0, suffixes.Length, long.MaxValue,
            HashGuessStrategy.WordlistVariant, "textures", CancellationToken.None, null);
        Assert.Equal(expected.LongLength, count);
        Assert.Equal(0L, engine.DiscardedCandidates);
        Assert.Equal(expected, actual);
        Assert.Equal(42UL, Assert.Single(engine.UnknownHashes));
    }

    [Fact]
    public void BatchedTextureChecksHonorCancellationAndKeepCompletedCounts()
    {
        using var cancel = new CancellationTokenSource();
        var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { 42 });
        var prefixes = Enumerable.Repeat("assets/"u8.ToArray(), 70000).ToArray();
        var suffixes = Enumerable.Repeat("item.tex"u8.ToArray(), 64).ToArray();
        Assert.Throws<OperationCanceledException>(() => engine.CheckUtf8Combinations(prefixes, suffixes, 0, 64,
            long.MaxValue, HashGuessStrategy.WordlistVariant, "textures", cancel.Token, _ => cancel.Cancel()));
        Assert.InRange(engine.CheckedCandidates, 1, 70000 * 64 - 1);
        Assert.Equal(engine.CheckedCandidates, engine.DiscardedCandidates);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(600)]
    public void ExtensionVariantsPreserveUtf8StemsAndLongPaths(int length)
    {
        string stem = "assets/\u00e9/" + new string('x', length);
        string target = stem + ".tex";
        var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { stem + ".dds", "other.tex" }));
        var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(target) });
        game.SubstituteExtensions(engine, CancellationToken.None);
        Assert.Equal(target, Assert.Single(engine.Matches.Values).Path);
    }

    [Fact]
    public void WordlistPreservesOrdinalTokensAndIgnoresFinalSegments()
    {
        var words = HashGuessEngine.BuildWordlist(new[] { "A//a.-_00/123/name.tex", "A/a-00_x.", "noextension", null });
        Assert.Equal(new[] { "00", "A", "a", "name", "x" }, words);
    }

    [Fact]
    public void ShaderVariantsKeepUnnumberedStagesBeforeNumberedPermutations()
    {
        var game = new GameHashGuesser(new HashFile(HashGuessDomain.Game, new[] { "Example.PS-DX11" }));
        const string target = "example.ps.dx11_0";
        var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(target) });
        Assert.Equal(7, game.GuessShaderVariants(engine, CancellationToken.None, 7));
        Assert.Empty(engine.Matches);
        Assert.Equal(8, game.GuessShaderVariants(engine, CancellationToken.None, 8));
        Assert.Equal(target, Assert.Single(engine.Matches.Values).Path);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(255)]
    [InlineData(512)]
    [InlineData(1024)]
    public void EncodedPartsPreserveHashesPathsCountersAndProvenanceAcrossBufferBoundaries(int padding)
    {
        string prefix = "assets/" + new string('x', padding) + "/\u65e5\u672c_";
        const string word = "\u00e9toile", suffix = "_\u03c0.tex";
        string path = prefix + word + suffix;
        ulong hash = XxHash64Ext.Hash(path);
        var original = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { hash, 42 });
        var encoded = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { hash, 42 });
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool before = original.CheckNormalizedParts(prefix, word, suffix, HashGuessStrategy.WordlistVariant, "test.wad", 123);
            bool after = encoded.CheckNormalizedUtf8Parts(Encoding.UTF8.GetBytes(prefix), Encoding.UTF8.GetBytes(word),
                Encoding.UTF8.GetBytes(suffix), HashGuessStrategy.WordlistVariant, "test.wad", 123);
            Assert.Equal(before, after);
        }
        Assert.Equal(original.CheckedCandidates, encoded.CheckedCandidates);
        Assert.Equal(original.DiscardedCandidates, encoded.DiscardedCandidates);
        var match = Assert.Single(encoded.Matches).Value;
        Assert.Equal(path, match.Path);
        Assert.Equal(hash, match.Hash);
        Assert.Equal("test.wad", match.SourceWadPath);
        Assert.Equal(123UL, match.SourceChunkHash);
        Assert.Contains(42UL, encoded.UnknownHashes);
    }

    [Fact]
    public void EmptyEncodedCandidateIsDiscardedEvenIfEmptyHashIsPending()
    {
        var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash("") });
        Assert.False(engine.CheckNormalizedUtf8Parts(ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty,
            ReadOnlySpan<byte>.Empty, HashGuessStrategy.WordlistVariant, "test"));
        Assert.Equal(1L, engine.CheckedCandidates);
        Assert.Equal(1L, engine.DiscardedCandidates);
        Assert.Empty(engine.Matches);
    }

    [Theory]
    [InlineData("example", false)]
    [InlineData("\u00e9toile", false)]
    [InlineData("", true)]
    public void WordSubstitutionRetainsOriginalNonAsciiAndInvalidUtf16PathSpelling(string word, bool invalidUtf16)
    {
        if (invalidUtf16) word = new string((char)0xd800, 1);
        string target = "assets/particles/" + word + ".tex";
        var engine = new HashGuessEngine(HashGuessDomain.Game, new HashSet<ulong> { XxHash64Ext.Hash(target), 42 });
        var guesser = new GameHashGuesser(new HashFile(HashGuessDomain.Game, Array.Empty<string>()));
        guesser.RunFocusedWordlistSubstitution(engine, new[] { "assets/particles/seed.tex" }, new[] { word }, CancellationToken.None);
        Assert.Equal(target, Assert.Single(engine.Matches).Value.Path);
    }
}
