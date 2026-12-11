using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Material.Icons;
using AssetsManager.Services.Core;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Dialogs
{
    public enum ConverterMediaKind { Image, Audio, Video }

    public class ConverterQueueItem : INotifyPropertyChanged
    {
        private static readonly IBrush BrushPending = new SolidColorBrush(Color.Parse("#94A3B8"));
        private static readonly IBrush BrushBusy = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush BrushDone = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush BrushError = new SolidColorBrush(Color.Parse("#F87171"));

        private static readonly IBrush IconImg = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush IconAud = new SolidColorBrush(Color.Parse("#F59E0B"));
        private static readonly IBrush IconVid = new SolidColorBrush(Color.Parse("#38BDF8"));

        private string _status = "Pending";
        private string _errorMessage;

        public string FilePath { get; init; }
        public string FileName => Path.GetFileName(FilePath);
        public ConverterMediaKind MediaKind { get; init; }

        public MaterialIconKind IconKind => MediaKind switch
        {
            ConverterMediaKind.Image => MaterialIconKind.FileImageOutline,
            ConverterMediaKind.Audio => MaterialIconKind.Music,
            ConverterMediaKind.Video => MaterialIconKind.VideoOutline,
            _ => MaterialIconKind.FileOutline
        };

        public IBrush IconBrush => MediaKind switch
        {
            ConverterMediaKind.Image => IconImg,
            ConverterMediaKind.Audio => IconAud,
            ConverterMediaKind.Video => IconVid,
            _ => BrushPending
        };

        public string Status
        {
            get => _status;
            set { if (_status != value) { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusBrush)); } }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            set { if (_errorMessage != value) { _errorMessage = value; OnPropertyChanged(); } }
        }

        public IBrush StatusBrush => Status switch
        {
            "Done" => BrushDone,
            "Error" => BrushError,
            "Converting..." => BrushBusy,
            _ => BrushPending
        };

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class ConverterWindow : Window
    {
        private static readonly string[] ImageExts = { ".tex", ".dds", ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tga" };
        private static readonly string[] AudioExts = { ".wem", ".ogg", ".wav", ".mp3", ".flac" };
        private static readonly string[] VideoExts = { ".webm" };

        private readonly LogService _logService;
        private readonly AudioConversionService _audioConversionService;
        private readonly CustomMessageBoxService _messageBoxService;
        private readonly ObservableCollection<ConverterQueueItem> _items = new();

        private ImageExportFormat _imageFormat = ImageExportFormat.Png;
        private AudioExportFormat _audioFormat = AudioExportFormat.Ogg;
        private bool _isProcessing;

        public ConverterWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ConverterWindow(
            LogService logService,
            AudioConversionService audioConversionService,
            CustomMessageBoxService messageBoxService)
        {
            InitializeComponent();
            _logService = logService;
            _audioConversionService = audioConversionService;
            _messageBoxService = messageBoxService;

            FilesListControl.ItemsSource = _items;
            AddHandler(DragDrop.DropEvent, OnWindowDrop);
            AddHandler(DragDrop.DragOverEvent, OnWindowDragOver);

            UpdateUiState();
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (_isProcessing) return;
            var files = e.Data.GetFiles();
            if (files == null) return;

            foreach (var f in files)
            {
                string path = f.Path.LocalPath;
                if (File.Exists(path)) TryEnqueueFile(path);
            }
            UpdateUiState();
        }

        private void DropZone_PointerPressed(object sender, PointerPressedEventArgs e) => AddFiles_Click(sender, e);

        private async void AddFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_isProcessing) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select files to convert",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Supported Media")
                    {
                        Patterns = new[] { "*.tex", "*.dds", "*.png", "*.webp", "*.jpg", "*.tga", "*.wem", "*.ogg", "*.wav", "*.mp3", "*.flac", "*.webm" }
                    },
                    FilePickerFileTypes.All
                }
            });

            foreach (var f in files)
            {
                TryEnqueueFile(f.Path.LocalPath);
            }
            UpdateUiState();
        }

        private void TryEnqueueFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || _items.Any(i => string.Equals(i.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                return;

            string ext = Path.GetExtension(path).ToLowerInvariant();
            ConverterMediaKind? kind = ImageExts.Contains(ext) ? ConverterMediaKind.Image
                : AudioExts.Contains(ext) ? ConverterMediaKind.Audio
                : VideoExts.Contains(ext) ? ConverterMediaKind.Video
                : null;

            if (kind.HasValue)
            {
                _items.Add(new ConverterQueueItem { FilePath = path, MediaKind = kind.Value });
            }
        }

        private void RemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (_isProcessing) return;
            if (sender is Button btn && btn.Tag is ConverterQueueItem item)
            {
                _items.Remove(item);
                UpdateUiState();
            }
        }

        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            if (_isProcessing) return;
            _items.Clear();
            UpdateUiState();
        }

        private void ImageFormat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _imageFormat = tag == "Jpeg" ? ImageExportFormat.Jpeg : ImageExportFormat.Png;
                SetPill(BtnImgPng, _imageFormat == ImageExportFormat.Png);
                SetPill(BtnImgJpg, _imageFormat == ImageExportFormat.Jpeg);
            }
        }

        private void AudioFormat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _audioFormat = tag switch
                {
                    "Wav" => AudioExportFormat.Wav,
                    "Mp3" => AudioExportFormat.Mp3,
                    "Flac" => AudioExportFormat.Flac,
                    _ => AudioExportFormat.Ogg
                };
                SetPill(BtnAudOgg, _audioFormat == AudioExportFormat.Ogg);
                SetPill(BtnAudWav, _audioFormat == AudioExportFormat.Wav);
                SetPill(BtnAudMp3, _audioFormat == AudioExportFormat.Mp3);
                SetPill(BtnAudFlac, _audioFormat == AudioExportFormat.Flac);
            }
        }

        private static void SetPill(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private void UpdateUiState()
        {
            bool hasItems = _items.Count > 0;
            EmptyDropZone.IsVisible = !hasItems;
            QueuePanel.IsVisible = hasItems;
            FormatSelectorsBar.IsVisible = hasItems;

            ImageFormatGroup.IsVisible = _items.Any(i => i.MediaKind == ConverterMediaKind.Image);
            AudioFormatGroup.IsVisible = _items.Any(i => i.MediaKind == ConverterMediaKind.Audio);
            VideoFormatGroup.IsVisible = _items.Any(i => i.MediaKind == ConverterMediaKind.Video);

            TxtQueueCount.Text = _items.Count == 1 ? "1 file queued" : $"{_items.Count} files queued";
            BtnClearAll.IsEnabled = hasItems && !_isProcessing;
            BtnConvert.IsEnabled = hasItems && !_isProcessing;
            TxtConvertLabel.Text = _isProcessing ? "Processing..." : "Convert All";
        }

        private async void ConvertAll_Click(object sender, RoutedEventArgs e)
        {
            if (_items.Count == 0 || _isProcessing) return;

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Select output folder" });
            if (folders.Count == 0) return;

            string outDir = folders[0].Path.LocalPath;
            _isProcessing = true;
            UpdateUiState();

            int converted = 0;
            int failed = 0;

            try
            {
                foreach (var item in _items.ToList())
                {
                    item.Status = "Converting...";
                    item.ErrorMessage = null;
                    try
                    {
                        string ext = Path.GetExtension(item.FilePath).ToLowerInvariant();
                        if (item.MediaKind == ConverterMediaKind.Image)
                        {
                            byte[] bytes = await File.ReadAllBytesAsync(item.FilePath);
                            using var ms = new MemoryStream(bytes);
                            var bmp = TextureUtils.LoadTexture(ms, ext);
                            if (bmp == null) throw new InvalidDataException("Unsupported or corrupt texture.");
                            await TextureUtils.SaveBitmapSourceAsImageAsync(bmp, item.FileName, outDir, _imageFormat, null, CancellationToken.None);
                        }
                        else if (item.MediaKind == ConverterMediaKind.Audio)
                        {
                            byte[] bytes = await File.ReadAllBytesAsync(item.FilePath);
                            byte[] outBytes = await _audioConversionService.ConvertAudioToFormatAsync(bytes, ext, _audioFormat);
                            if (outBytes == null) throw new InvalidOperationException("Audio conversion failed.");
                            string outPath = PathUtils.GetUniqueFilePath(outDir, Path.ChangeExtension(item.FileName, _audioFormat.GetExtension()));
                            await File.WriteAllBytesAsync(outPath, outBytes);
                        }
                        else if (item.MediaKind == ConverterMediaKind.Video)
                        {
                            string outPath = PathUtils.GetUniqueFilePath(outDir, Path.ChangeExtension(item.FileName, ".mp4"));
                            await WindowsVideoTranscoder.ConvertFileAsync(item.FilePath, outPath, CancellationToken.None);
                        }

                        item.Status = "Done";
                        converted++;
                    }
                    catch (Exception ex)
                    {
                        item.Status = "Error";
                        item.ErrorMessage = ex.Message;
                        failed++;
                        _logService?.LogError(ex, $"Failed to convert '{item.FileName}'.");
                    }
                }

                if (converted > 0)
                {
                    _logService?.LogInteractiveSuccess($"Converted {converted} file(s) to {Path.GetFileName(outDir)}.", outDir, Path.GetFileName(outDir));
                }
                if (failed > 0)
                {
                    _messageBoxService?.ShowWarning("Conversion Finished", $"Converted {converted} file(s), {failed} failed. Hover over Error badges for details.", this);
                }
            }
            finally
            {
                _isProcessing = false;
                UpdateUiState();
            }
        }
    }
}
