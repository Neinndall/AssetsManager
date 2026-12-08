using System;
using System.IO;
using AssetsManager.Views.Controls.Explorer;
using Xunit;

namespace AssetsManager.Tests.xUnit.Views
{
    public sealed class FileExplorerExportTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ResolveConfiguredExtractionDirectory_ReturnsNull_WhenEmptyOrWhitespace(string value)
        {
            Assert.Null(FileExplorerControl.ResolveConfiguredExtractionDirectory(value));
        }

        [Fact]
        public void ResolveConfiguredExtractionDirectory_ReturnsNull_WhenDirectoryDoesNotExist()
        {
            string missingPath = Path.Combine(Path.GetTempPath(), $"AssetsManager_Missing_{Guid.NewGuid():N}");
            Assert.Null(FileExplorerControl.ResolveConfiguredExtractionDirectory(missingPath));
        }

        [Fact]
        public void ResolveConfiguredExtractionDirectory_ReturnsTrimmedPath_WhenDirectoryExists()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"AssetsManager_Export_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string result = FileExplorerControl.ResolveConfiguredExtractionDirectory($"  {tempDir}  ");
                Assert.Equal(tempDir, result);
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
