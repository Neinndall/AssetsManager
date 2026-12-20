using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Wad;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Core
{
    public sealed class DiffViewServiceTests
    {
        private sealed class RecordingMessageBoxService : CustomMessageBoxService
        {
            public List<(string Kind, string Title, string Message)> Calls { get; } = new();

            public RecordingMessageBoxService() : base(serviceProvider: null) { }

            public override Task ShowInfoAsync(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Info)
            {
                Calls.Add(("Info", title, message));
                return Task.CompletedTask;
            }

            public override Task ShowErrorAsync(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Error)
            {
                Calls.Add(("Error", title, message));
                return Task.CompletedTask;
            }
        }

        private static (DiffViewService Service, RecordingMessageBoxService Messages) CreateService()
        {
            var messages = new RecordingMessageBoxService();
            var service = new DiffViewService(
                serviceProvider: null,
                wadContentProvider: null,
                contentFormatterService: null,
                customMessageBoxService: messages,
                logService: null,
                audioBankLinkerService: null,
                svgParser: null);
            return (service, messages);
        }

        [Theory]
        [InlineData("data/champ.bin", true)]
        [InlineData("plugins/rcp-fe/manifest.json", true)]
        [InlineData("assets/audio/ahri_events.bnk", true)]
        [InlineData("assets/characters/ahri/ahri.skn", true)]
        [InlineData("assets/ui/icon.dds", true)]
        [InlineData("assets/ui/icon.tex", true)]
        [InlineData("assets/ui/icon.png", true)]
        [InlineData("assets/ui/icon.svg", true)]
        [InlineData("scripts/test.luabin64", true)]
        [InlineData("data/en_us.stringtable", true)]
        [InlineData("assets/video/intro.webm", false)]
        [InlineData("assets/replays/demo.rec", false)]
        [InlineData("assets/audio/12345.wem", false)]
        [InlineData("assets/audio/ahri_audio.wpk", false)]
        [InlineData("assets/characters/ahri/idle.anm", false)]
        [InlineData("assets/characters/ahri/ahri.skl", false)]
        [InlineData("levels/map11/scene.mapgeo", false)]
        public void IsDiffSupportedMatchesExpectedExtensions(string path, bool expected)
        {
            Assert.Equal(expected, SupportedFileTypes.IsDiffSupported(path));
        }

        [Theory]
        [InlineData("assets/video/intro.webm")]
        [InlineData("assets/replays/demo.rec")]
        [InlineData("assets/audio/12345.wem")]
        [InlineData("assets/characters/ahri/idle.anm")]
        public async Task ShowWadDiffAsyncBlocksUnsupportedFileTypes(string unsupportedPath)
        {
            var (service, messages) = CreateService();
            var diff = new SerializableChunkDiff { NewPath = unsupportedPath, Type = ChunkDiffType.Modified };

            await service.ShowWadDiffAsync(diff, "old", "new", owner: null);

            var call = Assert.Single(messages.Calls);
            Assert.Equal("Info", call.Kind);
            Assert.Equal("This file type cannot be displayed in the difference viewer.", call.Message);
        }

        [Fact]
        public async Task ShowFileDiffAsyncReportsErrorWhenNeitherFileExists()
        {
            var (service, messages) = CreateService();
            string missingA = Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.json");
            string missingB = Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.json");

            await service.ShowFileDiffAsync(missingA, missingB, owner: null);

            var call = Assert.Single(messages.Calls);
            Assert.Equal("Error", call.Kind);
            Assert.Equal("Neither of the files to compare exist.", call.Message);
        }

        [Fact]
        public async Task ShowFileDiffAsyncBlocksUnsupportedFileType()
        {
            var (service, messages) = CreateService();
            string tempFile = Path.Combine(Path.GetTempPath(), $"unsupported_{Guid.NewGuid():N}.webm");
            await File.WriteAllBytesAsync(tempFile, new byte[] { 0x1A, 0x45, 0xDF, 0xA3 });
            try
            {
                await service.ShowFileDiffAsync(tempFile, tempFile, owner: null);

                var call = Assert.Single(messages.Calls);
                Assert.Equal("Info", call.Kind);
                Assert.Equal("This file type cannot be displayed in the difference viewer.", call.Message);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public async Task ShowBatchWadDiffAsyncBlocksUnsupportedFileInSelection()
        {
            var (service, messages) = CreateService();
            var diffs = new List<SerializableChunkDiff>
            {
                new() { NewPath = "data/a.json", Type = ChunkDiffType.Modified },
                new() { NewPath = "video/b.webm", Type = ChunkDiffType.Modified }
            };

            await service.ShowBatchWadDiffAsync(diffs, 0, "old", "new", owner: null);

            var call = Assert.Single(messages.Calls);
            Assert.Equal("Info", call.Kind);
            Assert.Contains("cannot be displayed", call.Message);
        }

        [Fact]
        public async Task ShowBatchWadDiffAsyncRejectsMixedImageAndTextCategories()
        {
            var (service, messages) = CreateService();
            var imageFirst = new List<SerializableChunkDiff>
            {
                new() { NewPath = "ui/icon.dds", Type = ChunkDiffType.Modified },
                new() { NewPath = "data/a.json", Type = ChunkDiffType.Modified }
            };

            await service.ShowBatchWadDiffAsync(imageFirst, 0, "old", "new", owner: null);
            Assert.Equal(("Error", "Error", "Batch comparison only supports files of the same category (all Images)."), Assert.Single(messages.Calls));

            messages.Calls.Clear();
            var textFirst = new List<SerializableChunkDiff>
            {
                new() { NewPath = "data/a.json", Type = ChunkDiffType.Modified },
                new() { NewPath = "ui/icon.dds", Type = ChunkDiffType.Modified }
            };

            await service.ShowBatchWadDiffAsync(textFirst, 0, "old", "new", owner: null);
            Assert.Equal(("Error", "Error", "Batch comparison only supports files of the same category (all Text/Data)."), Assert.Single(messages.Calls));
        }
    }
}
