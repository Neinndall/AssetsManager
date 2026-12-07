using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Dialogs;
using AssetsManager.Views.Models.Explorer;
using ImagePoint = SixLabors.ImageSharp.Point;

namespace AssetsManager.Services.Explorer
{
    public class ImageMergerService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly LogService _logService;
        private readonly WadContentProvider _wadContentProvider;
        private ImageMergerWindow _activeWindow;
        private readonly object _renderLock = new();
        private CancellationTokenSource _renderCancellation;
        private int _renderGeneration;

        public ObservableRangeCollection<ImageMergerItem> Items { get; } = new();

        public ImageMergerService(IServiceProvider serviceProvider, LogService logService, WadContentProvider wadContentProvider)
        {
            _serviceProvider = serviceProvider;
            _logService = logService;
            _wadContentProvider = wadContentProvider;
        }

        public void AddItem(ImageMergerItem item)
        {
            if (item == null) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (!Items.Any(i => i.Path == item.Path))
                {
                    Items.Add(item);
                }

                ShowWindow();
            });
        }

        public async Task<bool> AddNodeAsync(FileSystemNodeModel node)
        {
            if (!(SupportedFileTypes.Images.Contains(node.Extension) || SupportedFileTypes.Textures.Contains(node.Extension)) ||
                !(node.Type == NodeType.VirtualFile || node.Type == NodeType.RealFile))
                return false;

            try
            {
                byte[] data = null;
                if (node.Type == NodeType.VirtualFile)
                    data = await _wadContentProvider.GetVirtualFileBytesAsync(node);
                else if (node.Type == NodeType.RealFile)
                    data = await File.ReadAllBytesAsync(node.VirtualPath);

                if (data == null) return false;

                Bitmap bitmap = null;
                if (SupportedFileTypes.Textures.Contains(node.Extension))
                {
                    using var stream = new MemoryStream(data);
                    bitmap = TextureUtils.LoadTexture(stream, node.Extension);
                }
                else
                {
                    using var stream = new MemoryStream(data);
                    bitmap = new Bitmap(stream);
                }

                if (bitmap != null)
                {
                    AddItem(new ImageMergerItem
                    {
                        Name = node.Name,
                        Path = node.VirtualPath ?? node.Name,
                        Image = bitmap
                    });
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Failed to add image '{node.Name}' to merger.");
            }

            return false;
        }

        public async Task AddImagesFromDialogAsync(Window owner = null)
        {
            var top = TopLevel.GetTopLevel(owner ?? _activeWindow ?? App.MainWindowInstance);
            if (top?.StorageProvider == null) return;

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add Images to Merger",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Image Files") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.tex", "*.dds" } }
                }
            });

            foreach (var file in files)
            {
                string filePath = file.Path.LocalPath;
                try
                {
                    Bitmap bitmap = null;
                    if (IsRiotTexturePath(filePath))
                    {
                        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
                        bitmap = TextureUtils.LoadTexture(stream, Path.GetExtension(filePath));
                    }
                    else
                    {
                        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
                        bitmap = new Bitmap(stream);
                    }

                    if (bitmap != null && !Items.Any(i => i.Path == filePath))
                    {
                        Items.Add(new ImageMergerItem
                        {
                            Name = Path.GetFileName(filePath),
                            Path = filePath,
                            Image = bitmap
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, $"Failed to add image to merger from file: {filePath}");
                }
            }
        }

        public async Task RenderMergedImageAsync(ImageMergerModel viewModel)
        {
            if (viewModel == null) return;

            CancellationTokenSource currentCancellation;
            CancellationTokenSource previousCancellation;
            int generation;

            lock (_renderLock)
            {
                previousCancellation = _renderCancellation;
                currentCancellation = new CancellationTokenSource();
                _renderCancellation = currentCancellation;
                generation = ++_renderGeneration;
                previousCancellation?.Cancel();
            }

            if (Items.Count == 0)
            {
                viewModel.PreviewImage = null;
                CompleteRender(viewModel, currentCancellation, generation);
                return;
            }

            viewModel.IsProcessing = true;
            try
            {
                var items = Items.ToList();
                var result = await Task.Run(
                    () => CreateMergedBitmap(items, viewModel.Columns, viewModel.Margin, currentCancellation.Token),
                    currentCancellation.Token);

                if (!currentCancellation.IsCancellationRequested && IsCurrentRender(currentCancellation, generation))
                {
                    viewModel.PreviewImage = result;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to render merged image.");
            }
            finally
            {
                CompleteRender(viewModel, currentCancellation, generation);
            }
        }

        private bool IsCurrentRender(CancellationTokenSource cancellation, int generation)
        {
            lock (_renderLock)
            {
                return ReferenceEquals(_renderCancellation, cancellation) && _renderGeneration == generation;
            }
        }

        private void CompleteRender(ImageMergerModel viewModel, CancellationTokenSource cancellation, int generation)
        {
            bool isCurrent;
            lock (_renderLock)
            {
                isCurrent = ReferenceEquals(_renderCancellation, cancellation) && _renderGeneration == generation;
                if (isCurrent) _renderCancellation = null;
                cancellation.Dispose();
            }

            if (isCurrent)
            {
                Dispatcher.UIThread.Post(() => viewModel.IsProcessing = false);
            }
        }

        internal static bool IsRiotTexturePath(string filePath)
        {
            return !string.IsNullOrEmpty(filePath) &&
                   (filePath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ||
                    filePath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase));
        }

        private static Bitmap CreateMergedBitmap(IReadOnlyList<ImageMergerItem> items, int columns, int margin, CancellationToken cancellationToken)
        {
            columns = Math.Max(1, columns);
            margin = Math.Max(0, margin);

            var validItems = items.Where(item => item.Image != null).ToList();
            if (validItems.Count == 0) return null;

            int rows = (int)Math.Ceiling((double)validItems.Count / columns);
            int maxWidth = validItems.Max(item => item.Image.PixelSize.Width);
            int maxHeight = validItems.Max(item => item.Image.PixelSize.Height);
            int totalWidth = Math.Max(1, columns * maxWidth + (columns - 1) * margin);
            int totalHeight = Math.Max(1, rows * maxHeight + (rows - 1) * margin);

            ImageExportUtils.ValidateDimensions(totalWidth, totalHeight);

            using var canvas = new Image<Bgra32>(totalWidth, totalHeight);
            for (int i = 0; i < validItems.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var ms = new MemoryStream();
                validItems[i].Image.Save(ms);
                ms.Position = 0;
                using var tile = SixLabors.ImageSharp.Image.Load<Bgra32>(ms);

                int row = i / columns;
                int col = i % columns;
                int x = col * (maxWidth + margin) + (maxWidth - tile.Width) / 2;
                int y = row * (maxHeight + margin) + (maxHeight - tile.Height) / 2;
                canvas.Mutate(ctx => ctx.DrawImage(tile, new ImagePoint(x, y), 1f));
            }

            using var outMs = new MemoryStream();
            canvas.SaveAsPng(outMs);
            outMs.Position = 0;
            return new Bitmap(outMs);
        }

        public async Task ExportImageAsync(Bitmap image, Window owner)
        {
            if (image == null) return;
            var top = TopLevel.GetTopLevel(owner ?? _activeWindow ?? App.MainWindowInstance);
            if (top?.StorageProvider == null) return;

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Merged Image",
                SuggestedFileName = "MergedImage.png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } } }
            });

            if (file == null) return;
            string path = file.Path.LocalPath;

            try
            {
                await ImageExportUtils.SaveBitmapAsPngAsync(image, path);
                var customMessageBox = _serviceProvider.GetRequiredService<CustomMessageBoxService>();
                await customMessageBox.ShowSuccessAsync("Success", "Image exported successfully!", owner);
                _logService.LogInteractiveSuccess("Image exported successfully to", path, Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                var customMessageBox = _serviceProvider.GetRequiredService<CustomMessageBoxService>();
                await customMessageBox.ShowErrorAsync("Error", $"Failed to export image: {ex.Message}", owner);
            }
        }

        public void ShowWindow()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_activeWindow != null && _activeWindow.IsVisible)
                {
                    if (_activeWindow.WindowState == WindowState.Minimized)
                        _activeWindow.WindowState = WindowState.Normal;
                    _activeWindow.Activate();
                    return;
                }

                _activeWindow = _serviceProvider.GetRequiredService<ImageMergerWindow>();
                _activeWindow.Closed += (_, _) => _activeWindow = null;
                var owner = App.MainWindowInstance;
                if (owner != null) _activeWindow.Show(owner);
                else _activeWindow.Show();
                _activeWindow.Activate();
            });
        }

        public void Clear() => Items.Clear();
    }
}
