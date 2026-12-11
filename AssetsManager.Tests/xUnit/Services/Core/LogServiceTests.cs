using AssetsManager.Services.Core;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Core
{
    public sealed class LogServiceTests
    {
        [Fact]
        public void TrySplitClickableMessageMatchesClickableTextDirectly()
        {
            bool matched = LogService.TrySplitClickableMessage(
                "Saved output to Open Folder successfully.",
                @"C:\out",
                "Open Folder",
                out string prefix,
                out string linkText,
                out string suffix);

            Assert.True(matched);
            Assert.Equal("Saved output to ", prefix);
            Assert.Equal("Open Folder", linkText);
            Assert.Equal(" successfully.", suffix);
        }

        [Fact]
        public void TrySplitClickableMessageUsesPathLengthWhenFallingBackToClickablePath()
        {
            bool matched = LogService.TrySplitClickableMessage(
                @"Saved to C:\a!",
                @"C:\a",
                "Click Here To Open Output Folder",
                out string prefix,
                out string linkText,
                out string suffix);

            Assert.True(matched);
            Assert.Equal("Saved to ", prefix);
            Assert.Equal("Click Here To Open Output Folder", linkText);
            Assert.Equal("!", suffix);
        }

        [Fact]
        public void TrySplitClickableMessageReturnsFalseWhenNeitherTextNorPathMatches()
        {
            bool matched = LogService.TrySplitClickableMessage(
                "Export finished.",
                @"C:\out",
                "Open Folder",
                out _,
                out string linkText,
                out _);

            Assert.False(matched);
            Assert.Equal("Open Folder", linkText);
        }

        [Fact]
        public void LogEntryAddsLinkMarginForAppendedAndInlineClickableLinks()
        {
            string existingDir = System.IO.Path.GetTempPath();

            var appended = new LogService.LogEntry(
                "Extraction completed of 8 assets in",
                LogService.LogLevel.Success,
                clickablePath: existingDir,
                clickableText: @"AssetsDownloaded\11122026_213128");

            Assert.Equal("Extraction completed of 8 assets in", appended.MessagePrefix);
            Assert.Equal(6, appended.LinkMargin.Left);
            Assert.Equal(0, appended.LinkMargin.Right);

            var inlineWithWord = new LogService.LogEntry(
                "Saved output to Open Folder successfully.",
                LogService.LogLevel.Success,
                clickablePath: existingDir,
                clickableText: "Open Folder");

            Assert.Equal("Saved output to", inlineWithWord.MessagePrefix);
            Assert.Equal("successfully.", inlineWithWord.MessageSuffix);
            Assert.Equal(6, inlineWithWord.LinkMargin.Left);
            Assert.Equal(6, inlineWithWord.LinkMargin.Right);

            var inlineWithPeriod = new LogService.LogEntry(
                "Exported to Open Folder.",
                LogService.LogLevel.Success,
                clickablePath: existingDir,
                clickableText: "Open Folder");

            Assert.Equal("Exported to", inlineWithPeriod.MessagePrefix);
            Assert.Equal(".", inlineWithPeriod.MessageSuffix);
            Assert.Equal(6, inlineWithPeriod.LinkMargin.Left);
            Assert.Equal(0, inlineWithPeriod.LinkMargin.Right);
        }
    }
}
