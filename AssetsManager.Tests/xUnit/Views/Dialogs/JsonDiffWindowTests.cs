using System.Collections.Generic;
using Avalonia.Media;
using AvaloniaEdit.Rendering;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Dialogs.Controls;
using DiffPlex.DiffBuilder.Model;
using Xunit;

namespace AssetsManager.Tests.xUnit.Views.Dialogs
{
    public sealed class JsonDiffWindowTests
    {
        [Fact]
        public void LargeFileDiffComputesFirstDiffLineInsightsAndMergedMinimapSpans()
        {
            const int totalLines = 150_000;
            var model = new SideBySideDiffModel();
            model.OldText.Lines.Capacity = totalLines;
            model.NewText.Lines.Capacity = totalLines;

            for (int i = 0; i < totalLines; i++)
            {
                if (i is >= 120_000 and < 120_005)
                {
                    model.OldText.Lines.Add(new DiffPiece("old", ChangeType.Modified, i + 1));
                    model.NewText.Lines.Add(new DiffPiece("new", ChangeType.Modified, i + 1));
                }
                else if (i is >= 149_499 and < 149_520)
                {
                    model.OldText.Lines.Add(new DiffPiece(null, ChangeType.Imaginary, null));
                    model.NewText.Lines.Add(new DiffPiece("added", ChangeType.Inserted, i + 1));
                }
                else
                {
                    model.OldText.Lines.Add(new DiffPiece("same", ChangeType.Unchanged, i + 1));
                    model.NewText.Lines.Add(new DiffPiece("same", ChangeType.Unchanged, i + 1));
                }
            }

            var diffLines = JsonDiffWindow.ComputeDiffLines(model, null, isInitialComparison: false);
            Assert.Equal([120_001, 149_500], diffLines);

            var target = JsonDiffWindow.ResolveRestoreTarget(explicitLine: null, percentage: null, diffLines);
            Assert.Equal(120_001, target.Line);
            Assert.Null(target.Percentage);

            var counts = JsonDiffWindow.ComputeInsightCounts(model);
            Assert.Equal((21, 0, 5), counts);

            var oldSpans = DiffMinimapControl.BuildSpans(model.OldText.Lines);
            var newSpans = DiffMinimapControl.BuildSpans(model.NewText.Lines);
            Assert.Single(oldSpans);
            Assert.Equal(new DiffMinimapControl.MinimapSpan(120_000, 5, ChangeType.Modified), oldSpans[0]);
            Assert.Equal(2, newSpans.Count);
            Assert.Equal(new DiffMinimapControl.MinimapSpan(120_000, 5, ChangeType.Modified), newSpans[0]);
            Assert.Equal(new DiffMinimapControl.MinimapSpan(149_499, 21, ChangeType.Inserted), newSpans[1]);
        }

        [Fact]
        public void ResolveRestoreTargetRespectsPriorityExplicitLineThenPercentageThenFirstDiff()
        {
            int[] diffs = [42, 108];

            Assert.Equal((77, (double?)null), JsonDiffWindow.ResolveRestoreTarget(77, 0.5, diffs));
            Assert.Equal(((int?)null, 0.5), JsonDiffWindow.ResolveRestoreTarget(null, 0.5, diffs));
            Assert.Equal((42, (double?)null), JsonDiffWindow.ResolveRestoreTarget(null, null, diffs));
            Assert.Equal(((int?)null, (double?)null), JsonDiffWindow.ResolveRestoreTarget(null, null, []));
        }

        [Fact]
        public void ReplaceDiffBackgroundRendererPreservesBuiltInRenderersAndInsertsDiffFirst()
        {
            var builtInCurrentLine = new DummyRenderer();
            var firstDiff = new AvaloniaDiffBackgroundRenderer(new SideBySideDiffModel(), isWordLevel: true, isOldEditor: false);
            var secondDiff = new AvaloniaDiffBackgroundRenderer(new SideBySideDiffModel(), isWordLevel: false, isOldEditor: false);

            var list = new List<IBackgroundRenderer> { builtInCurrentLine };

            JsonDiffWindow.ReplaceDiffBackgroundRenderer(list, firstDiff);
            Assert.Equal(2, list.Count);
            Assert.Same(firstDiff, list[0]);
            Assert.Same(builtInCurrentLine, list[1]);

            JsonDiffWindow.ReplaceDiffBackgroundRenderer(list, secondDiff);
            Assert.Equal(2, list.Count);
            Assert.Same(secondDiff, list[0]);
            Assert.Same(builtInCurrentLine, list[1]);

            JsonDiffWindow.ReplaceDiffBackgroundRenderer(list, null);
            Assert.Single(list);
            Assert.Same(builtInCurrentLine, list[0]);
        }

        [Fact]
        public void ComputeDiffLinesSkipsInitialComparisonAndSupportsUnifiedMode()
        {
            var unified = new List<DiffPiece>
            {
                new("a", ChangeType.Unchanged, 1),
                new("b", ChangeType.Deleted, 2),
                new("c", ChangeType.Deleted, 3),
                new("d", ChangeType.Inserted, 4),
                new("e", ChangeType.Unchanged, 5)
            };

            Assert.Empty(JsonDiffWindow.ComputeDiffLines(null, unified, isInitialComparison: true));
            Assert.Equal([2, 4], JsonDiffWindow.ComputeDiffLines(null, unified, isInitialComparison: false));
        }

        [Theory]
        [InlineData(0, "View Differences")]
        [InlineData(1, "View Differences")]
        [InlineData(2, "View Selected Differences")]
        [InlineData(10, "View Selected Differences")]
        public void WadComparisonContextMenuSwitchesHeaderForMultiSelection(int count, string expected)
        {
            Assert.Equal(expected, WadComparisonResultWindow.ResolveViewDifferencesHeader(count));
        }

        private sealed class DummyRenderer : IBackgroundRenderer
        {
            public KnownLayer Layer => KnownLayer.Background;
            public void Draw(TextView textView, DrawingContext drawingContext) { }
        }
    }
}
