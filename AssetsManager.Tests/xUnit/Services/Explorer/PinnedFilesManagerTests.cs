using AssetsManager.Services.Explorer.Tree;
using AssetsManager.Views.Models.Explorer;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Explorer
{
    public sealed class PinnedFilesManagerTests
    {
        [Theory]
        [InlineData("event-hub.json", "companions.json")]
        [InlineData("icon.png", "ward.tex")]
        public void ReturningToPinnedFilePreservesTemporaryTab(string pinnedName, string temporaryName)
        {
            var tabs = new PinnedFilesManager();
            var first = FileNode(pinnedName);
            var second = FileNode(temporaryName);
            tabs.PinFile(first);
            var pinned = tabs.SelectedFile;
            pinned.IsPinned = true;
            tabs.PinFile(second);
            var temporary = tabs.SelectedFile;

            tabs.SelectedFile = pinned;
            tabs.PinFile(first);
            Assert.Same(first, pinned.Node);
            Assert.Same(second, temporary.Node);
            Assert.True(pinned.IsPinned);
            Assert.False(temporary.IsPinned);
            Assert.Same(pinned, Assert.Single(tabs.PinnedFiles, tab => tab.IsSelected));

            tabs.PinFile(second);
            Assert.Same(temporary, tabs.SelectedFile);
            tabs.PinFile(first);
            Assert.Same(pinned, tabs.SelectedFile);
            Assert.Same(second, temporary.Node);
            Assert.Equal(2, tabs.PinnedFiles.Count);
        }

        [Fact]
        public void NewFilesReuseOnlyTheTemporaryTabOfTheirCategory()
        {
            var tabs = new PinnedFilesManager();
            tabs.PinFile(FileNode("one.json"), true);
            var pinned = tabs.SelectedFile;
            tabs.PinFile(FileNode("art.png"));
            var image = tabs.SelectedFile;
            tabs.PinFile(FileNode("two.json"));
            var text = tabs.SelectedFile;
            var next = FileNode("three.txt");
            tabs.PinFile(next);
            Assert.Same(text, tabs.SelectedFile);
            Assert.Same(next, text.Node);
            Assert.Equal("one.json", pinned.Header);
            Assert.Equal("art.png", image.Header);
            Assert.Equal(3, tabs.PinnedFiles.Count);
        }

        [Fact]
        public void PinningAnImageKeepsTheTextTabAndAllowsAnotherTemporaryImage()
        {
            var model = new FilePreviewerModel();
            var tabs = model.PinnedFilesManager;
            var text = FileNode("event-hub.json");
            var image = FileNode("icon.png");
            Assert.False(model.AreTabsVisible);
            tabs.PinFile(text, true);
            var pinnedText = tabs.SelectedFile;
            tabs.PinFile(image);
            var pinnedImage = tabs.SelectedFile;
            tabs.PinFile(image, true);
            tabs.PinFile(FileNode("ward.tex"));
            var temporary = tabs.SelectedFile;

            Assert.True(model.AreTabsVisible);
            Assert.Equal(3, tabs.PinnedFiles.Count);
            Assert.True(pinnedImage.IsPinned);
            Assert.Same(image, pinnedImage.Node);
            Assert.False(temporary.IsPinned);
            tabs.UnpinFile(temporary);
            Assert.Same(pinnedImage, tabs.SelectedFile);
            tabs.UnpinFile(pinnedImage);
            Assert.Same(pinnedText, tabs.SelectedFile);
            tabs.UnpinFile(pinnedText);
            Assert.Null(tabs.SelectedFile);
            Assert.False(model.AreTabsVisible);
        }

        [Fact]
        public void ExplicitPinPromotesTheSameTabAndKeepsDistinctWadsSeparate()
        {
            var tabs = new PinnedFilesManager();
            var first = FileNode("same.json");
            var second = FileNode("same.json", "other.wad");
            tabs.PinFile(first);
            var original = tabs.SelectedFile;
            tabs.PinFile(first, true);
            Assert.True(original.IsPinned);
            Assert.Same(original, Assert.Single(tabs.PinnedFiles));
            tabs.PinFile(second);
            Assert.Same(second, tabs.SelectedFile.Node);
            Assert.Equal(2, tabs.PinnedFiles.Count);
            tabs.UnpinFile(tabs.SelectedFile);
            Assert.Same(original, tabs.SelectedFile);
            Assert.True(original.IsSelected);
        }

        [Fact]
        public void RevealPathStartsAtTheVisibleRootAndRejectsUnrelatedTrees()
        {
            var tree = new TreeUIManager();
            var directory = new FileSystemNodeModel("local", true, "local", null);
            var folder = new FileSystemNodeModel("v1", true, "local/v1", null) { Parent = directory };
            var file = FileNode("event-hub.json");
            file.Parent = folder;
            Assert.Equal(new[] { folder, file }, tree.FindNodePath(new[] { folder }, file));
            Assert.Equal(new[] { file }, tree.FindNodePath(new[] { file }, file));
            Assert.Null(tree.FindNodePath(new[] { FileNode("other.json") }, file));
        }

        private static FileSystemNodeModel FileNode(string name, string wad = "default-assets2.wad")
            => new(name, false, "v1/" + name, wad);
    }
}
