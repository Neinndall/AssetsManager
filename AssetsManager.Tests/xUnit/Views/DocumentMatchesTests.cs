using AssetsManager.Views.Controls.Shared;
using AvaloniaEdit.Document;
using Xunit;

namespace AssetsManager.Tests.xUnit.Views
{
    public sealed class DocumentMatchesTests
    {
        [Fact]
        public void PreviousCannotReuseTheReportedOffsetAfterLoadingAShorterFile()
        {
            var document = new TextDocument("find" + new string('x', 664400) + "find");
            var matches = new DocumentMatches();
            matches.Update(document, "find", false);
            Assert.Equal(0, matches.Move(document, 0, previous: false)?.Offset);
            Assert.Equal(664404, matches.Move(document, 0, previous: true)?.Offset);

            document.Text = new string('a', 149752);
            Assert.Null(matches.Move(document, 0, previous: true));
            matches.Update(document, "find", false);
            Assert.Equal(0, matches.Count);
            Assert.Equal(0, matches.Position);
            Assert.Null(matches.Move(document, 0, previous: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SameLengthReplacementInvalidatesPositions(bool replaceDocument)
        {
            var document = new TextDocument("one two");
            var matches = new DocumentMatches();
            matches.Update(document, "one", false);
            if (replaceDocument) document = new TextDocument("two one");
            else document.Text = "two one";

            Assert.Null(matches.Move(document, 0, previous: false));
            matches.Update(document, "one", false);
            Assert.Equal(0, matches.Position);
            Assert.Equal(4, matches.Move(document, 0, previous: false)?.Offset);
        }

        [Fact]
        public void NavigationStartsAtCaretAndWrapsBothWays()
        {
            var document = new TextDocument("hit HIT hit");
            var matches = new DocumentMatches();
            matches.Update(document, "hit", false);
            Assert.Equal(4, matches.Move(document, 2, previous: false)?.Offset);
            matches.Update(document, "hit", false);
            Assert.Equal(8, matches.Move(document, 4, previous: false)?.Offset);
            Assert.Equal(0, matches.Move(document, 8, previous: false)?.Offset);
            Assert.Equal(8, matches.Move(document, 0, previous: true)?.Offset);

            matches.Update(document, "hit", true);
            Assert.Equal(2, matches.Count);
            Assert.Equal(0, matches.Move(document, 6, previous: true)?.Offset);
            matches.Update(document, "", false);
            Assert.Equal(0, matches.Count);
        }

        [Fact]
        public void ClearingOrDetachingReleasesThePreviousResults()
        {
            var matches = new DocumentMatches();
            var document = new TextDocument(new string('x', 6000));
            matches.Update(document, "x", false);
            Assert.Equal(5000, matches.Count);
            matches.Clear();
            Assert.Null(matches.Move(document, 0, previous: true));
            matches.Update(document, "x", false);
            matches.Update(null, "x", false);
            Assert.Equal(0, matches.Count);
        }
    }
}
