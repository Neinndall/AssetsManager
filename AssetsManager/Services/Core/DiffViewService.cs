using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Audio;
using AssetsManager.Views.Models.Wad;

namespace AssetsManager.Services.Core
{
    public class DiffViewService
    {
        private static readonly JsonSerializerOptions AudioBankJsonOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true
        };

        private readonly IServiceProvider _serviceProvider;
        private readonly WadContentProvider _wadContentProvider;
        private readonly ContentFormatterService _contentFormatterService;
        private readonly CustomMessageBoxService _customMessageBoxService;
        private readonly LogService _logService;
        private readonly AudioBankLinkerService _audioBankLinkerService;

        public DiffViewService(
            IServiceProvider serviceProvider,
            WadContentProvider wadContentProvider,
            ContentFormatterService contentFormatterService,
            CustomMessageBoxService customMessageBoxService,
            LogService logService,
            AudioBankLinkerService audioBankLinkerService)
        {
            _serviceProvider = serviceProvider;
            _wadContentProvider = wadContentProvider;
            _contentFormatterService = contentFormatterService;
            _customMessageBoxService = customMessageBoxService;
            _logService = logService;
            _audioBankLinkerService = audioBankLinkerService;
        }

        private sealed class DeferredLoadingScope : IDisposable
        {
            private readonly Window _owner;
            private readonly string _title;
            private readonly System.Threading.CancellationTokenSource _delayCts = new();
            private LoadingDiffWindow _window;
            private string _lastDescription = "Acquiring binary data...";
            private double _lastProgress = 15;
            private bool _disposed;

            public DeferredLoadingScope(Window owner, string title, int delayMs = 150)
            {
                _owner = owner;
                _title = title;
                _ = ShowAfterDelayAsync(delayMs);
            }

            private async Task ShowAfterDelayAsync(int delayMs)
            {
                try
                {
                    await Task.Delay(delayMs, _delayCts.Token);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (_disposed || _delayCts.IsCancellationRequested) return;
                        _window = new LoadingDiffWindow();
                        if (!string.IsNullOrWhiteSpace(_title)) _window.SetTitleText(_title);
                        _window.UpdateStage(_lastDescription, _lastProgress);
                        if (_owner != null && _owner.IsVisible) _window.Show(_owner);
                        else _window.Show();
                    }, DispatcherPriority.Render);
                }
                catch (OperationCanceledException) { }
            }

            public void Update(string description, double progress)
            {
                _lastDescription = description;
                _lastProgress = progress;
                _window?.UpdateStage(description, progress);
            }

            public async Task CompleteAndCloseAsync()
            {
                _delayCts.Cancel();
                if (_window == null) return;

                _window.UpdateStage("Ready", 100);
                await Task.Delay(160);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_window != null)
                    {
                        try { _window.Close(); } catch { }
                        _window = null;
                    }
                });
            }

            public void CloseNow()
            {
                _delayCts.Cancel();
                if (_window != null)
                {
                    try { _window.Close(); } catch { }
                    _window = null;
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _delayCts.Cancel();
                _delayCts.Dispose();
                if (_window != null)
                {
                    var w = _window;
                    _window = null;
                    Dispatcher.UIThread.Post(() => { try { w.Close(); } catch { } });
                }
            }
        }

        public async Task ShowWadDiffAsync(SerializableChunkDiff diff, string oldPbePath, string newPbePath, Window owner, string sourceJsonPath = null)
        {
            if (diff == null) return;
            string pathForCheck = diff.NewPath ?? diff.OldPath;
            var resolvedOwner = owner ?? App.MainWindowInstance;

            if (!SupportedFileTypes.IsDiffSupported(pathForCheck))
            {
                await _customMessageBoxService.ShowInfoAsync("Information", "This file type cannot be displayed in the difference viewer.", resolvedOwner);
                return;
            }

            string ext = Path.GetExtension(pathForCheck ?? string.Empty).ToLowerInvariant();
            string fileName = Path.GetFileName(pathForCheck ?? "Differences");

            try
            {
                if (string.IsNullOrEmpty(diff.BackupChunkPath) && !string.IsNullOrEmpty(sourceJsonPath))
                {
                    string backupRoot = Path.GetDirectoryName(sourceJsonPath);
                    if (!string.IsNullOrEmpty(backupRoot))
                        diff.BackupChunkPath = WadNodeLoaderService.GetBackupChunkPath(backupRoot, diff);
                }

                using var loading = new DeferredLoadingScope(resolvedOwner, fileName);
                loading.Update("Acquiring binary data...", 20);
                byte[] oldBytes = diff.Type != ChunkDiffType.New
                    ? await _wadContentProvider.GetDiffSideBytesAsync(diff, oldPbePath, isOld: true)
                    : null;
                byte[] newBytes = diff.Type != ChunkDiffType.Removed
                    ? await _wadContentProvider.GetDiffSideBytesAsync(diff, newPbePath, isOld: false)
                    : null;

                if (ext == ".skn")
                {
                    loading.Update("Analyzing 3D mesh & vertex differences...", 55);
                    var win = await Dispatcher.UIThread.InvokeAsync(() => _serviceProvider.GetRequiredService<SknDiffWindow>());
                    loading.Update("Building 3D comparison scene...", 80);
                    await Dispatcher.UIThread.InvokeAsync(async () => await win.LoadSknDiffAsync(diff.Path, oldBytes, newBytes));
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) win.Show(resolvedOwner);
                        else win.Show();
                    });
                    return;
                }

                if (SupportedFileTypes.Textures.Contains(ext) || SupportedFileTypes.Images.Contains(ext))
                {
                    loading.Update("Decoding textures...", 55);
                    if ((oldBytes != null && ext == ".tex" && FileTypeDetector.IsEncryptedRiotTex(oldBytes)) ||
                        (newBytes != null && ext == ".tex" && FileTypeDetector.IsEncryptedRiotTex(newBytes)))
                    {
                        _logService.LogWarning($"'{fileName}' is an encrypted Riot .tex texture and cannot be decoded.");
                    }

                    Bitmap oldBmp = oldBytes != null
                        ? await Task.Run(() => { using var ms = new MemoryStream(oldBytes); return TextureUtils.LoadViewerTexture(ms, ext, _logService, $"OLD:{diff.Path}"); })
                        : null;
                    Bitmap newBmp = newBytes != null
                        ? await Task.Run(() => { using var ms = new MemoryStream(newBytes); return TextureUtils.LoadViewerTexture(ms, ext, _logService, $"NEW:{diff.Path}"); })
                        : null;

                    if (oldBytes == null && diff.Type != ChunkDiffType.New)
                        _logService.LogWarning($"Image diff OLD bytes unavailable for '{diff.Path}' (WAD: {diff.SourceWadFile}).");
                    if (newBytes == null && diff.Type != ChunkDiffType.Removed)
                        _logService.LogWarning($"Image diff NEW bytes unavailable for '{diff.Path}' (WAD: {diff.SourceWadFile}).");

                    loading.Update("Preparing image comparison...", 85);
                    var imgWin = await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var win = _serviceProvider.GetRequiredService<ImageDiffWindow>();
                        win.Initialize(fileName, oldBmp, newBmp);
                        return win;
                    });
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) imgWin.Show(resolvedOwner);
                        else imgWin.Show();
                    });
                    return;
                }

                loading.Update(ext == ".bnk" ? "Linking & parsing audio bank..." : "Formatting content...", 55);
                string oldText;
                string newText;
                if (ext == ".bnk")
                {
                    (oldText, newText) = await FormatAudioBankPairAsync(diff, oldPbePath, newPbePath, oldBytes, newBytes, sourceJsonPath, loading);
                }
                else
                {
                    (oldText, newText) = await FormatTextPairAsync(oldBytes, newBytes, ext);
                }

                if (oldText == newText)
                {
                    loading.CloseNow();
                    string emptyMsg = ext == ".bnk"
                        ? "No differences found in parsed audio bank."
                        : "No differences found. The two files are identical.";
                    await _customMessageBoxService.ShowInfoAsync("Information", emptyMsg, resolvedOwner);
                    return;
                }

                loading.Update("Computing line & word differences...", 82);
                var jsonWin = await Dispatcher.UIThread.InvokeAsync(() => _serviceProvider.GetRequiredService<JsonDiffWindow>());
                await Dispatcher.UIThread.InvokeAsync(async () => await jsonWin.InitializeAsync(diff.Path ?? "Diff Viewer", oldText, newText));
                await loading.CompleteAndCloseAsync();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (resolvedOwner != null && resolvedOwner.IsVisible) jsonWin.Show(resolvedOwner);
                    else jsonWin.Show();
                });
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Failed to open diff for {diff.Path}");
                await _customMessageBoxService.ShowErrorAsync("Diff Viewer Error", ex.Message, resolvedOwner);
            }
        }

        public async Task ShowBatchWadDiffAsync(List<SerializableChunkDiff> diffs, int startIndex, string oldPbePath, string newPbePath, Window owner, string sourceJsonPath = null)
        {
            if (diffs == null || diffs.Count == 0) return;

            if (diffs.Count == 1)
            {
                await ShowWadDiffAsync(diffs[0], oldPbePath, newPbePath, owner, sourceJsonPath);
                return;
            }

            var resolvedOwner = owner ?? App.MainWindowInstance;
            startIndex = Math.Clamp(startIndex, 0, diffs.Count - 1);

            if (diffs.Any(d => !SupportedFileTypes.IsDiffSupported(d.NewPath ?? d.OldPath)))
            {
                await _customMessageBoxService.ShowInfoAsync("Information", "One or more selected file types cannot be displayed in the difference viewer.", resolvedOwner);
                return;
            }

            bool isImageBatch = IsRasterImageDiff(diffs[startIndex].NewPath ?? diffs[startIndex].OldPath);
            if (isImageBatch)
            {
                if (!diffs.All(d => IsRasterImageDiff(d.NewPath ?? d.OldPath)))
                {
                    await _customMessageBoxService.ShowErrorAsync("Error", "Batch comparison only supports files of the same category (all Images).", resolvedOwner);
                    return;
                }
            }
            else if (diffs.Any(d => IsRasterImageDiff(d.NewPath ?? d.OldPath) || string.Equals(Path.GetExtension(d.NewPath ?? d.OldPath), ".skn", StringComparison.OrdinalIgnoreCase)))
            {
                await _customMessageBoxService.ShowErrorAsync("Error", "Batch comparison only supports files of the same category (all Text/Data).", resolvedOwner);
                return;
            }

            try
            {
                using var loading = new DeferredLoadingScope(resolvedOwner, $"Batch Comparison ({diffs.Count} files)");
                string backupRoot = !string.IsNullOrEmpty(sourceJsonPath) ? Path.GetDirectoryName(sourceJsonPath) : null;

                if (isImageBatch)
                {
                    var preparedImages = new List<(string title, Bitmap oldBmp, Bitmap newBmp)>(diffs.Count);
                    for (int i = 0; i < diffs.Count; i++)
                    {
                        var diff = diffs[i];
                        EnsureBackupChunkPath(diff, backupRoot);
                        string path = diff.NewPath ?? diff.OldPath ?? string.Empty;
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        string title = Path.GetFileName(path);

                        loading.Update($"Loading image {i + 1} of {diffs.Count}: {title}...", 10 + (80.0 * i / diffs.Count));
                        byte[] oldBytes = diff.Type != ChunkDiffType.New
                            ? await _wadContentProvider.GetDiffSideBytesAsync(diff, oldPbePath, isOld: true)
                            : null;
                        byte[] newBytes = diff.Type != ChunkDiffType.Removed
                            ? await _wadContentProvider.GetDiffSideBytesAsync(diff, newPbePath, isOld: false)
                            : null;

                        Bitmap oldBmp = oldBytes != null
                            ? await Task.Run(() => { using var ms = new MemoryStream(oldBytes); return TextureUtils.LoadViewerTexture(ms, ext, _logService, $"OLD:{diff.Path}"); })
                            : null;
                        Bitmap newBmp = newBytes != null
                            ? await Task.Run(() => { using var ms = new MemoryStream(newBytes); return TextureUtils.LoadViewerTexture(ms, ext, _logService, $"NEW:{diff.Path}"); })
                            : null;

                        preparedImages.Add((title, oldBmp, newBmp));
                    }

                    var imgWin = await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var win = _serviceProvider.GetRequiredService<ImageDiffWindow>();
                        win.LoadBatch(preparedImages, startIndex);
                        return win;
                    });
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) imgWin.Show(resolvedOwner);
                        else imgWin.Show();
                    });
                }
                else
                {
                    var preparedData = new List<(string oldText, string newText, string oldPath, string newPath)>(diffs.Count);
                    for (int i = 0; i < diffs.Count; i++)
                    {
                        var diff = diffs[i];
                        EnsureBackupChunkPath(diff, backupRoot);
                        string path = diff.NewPath ?? diff.OldPath ?? string.Empty;
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        string title = Path.GetFileName(path);

                        loading.Update($"Preparing file {i + 1} of {diffs.Count}: {title}...", 10 + (80.0 * i / diffs.Count));
                        byte[] oldBytes = diff.Type != ChunkDiffType.New
                            ? await _wadContentProvider.GetDiffSideBytesAsync(diff, oldPbePath, isOld: true)
                            : null;
                        byte[] newBytes = diff.Type != ChunkDiffType.Removed
                            ? await _wadContentProvider.GetDiffSideBytesAsync(diff, newPbePath, isOld: false)
                            : null;

                        var (oldText, newText) = ext == ".bnk"
                            ? await FormatAudioBankPairAsync(diff, oldPbePath, newPbePath, oldBytes, newBytes, sourceJsonPath, loading)
                            : await FormatTextPairAsync(oldBytes, newBytes, ext);

                        preparedData.Add((oldText, newText, diff.OldPath ?? path, diff.NewPath ?? path));
                    }

                    var jsonWin = await Dispatcher.UIThread.InvokeAsync(() => _serviceProvider.GetRequiredService<JsonDiffWindow>());
                    await Dispatcher.UIThread.InvokeAsync(async () => await jsonWin.LoadBatchAsync(preparedData, startIndex));
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) jsonWin.Show(resolvedOwner);
                        else jsonWin.Show();
                    });
                }
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to open batch diff.");
                await _customMessageBoxService.ShowErrorAsync("Diff Viewer Error", ex.Message, resolvedOwner);
            }
        }

        public async Task ShowFileDiffAsync(string oldFilePath, string newFilePath, Window owner)
        {
            var resolvedOwner = owner ?? App.MainWindowInstance;
            try
            {
                if (!File.Exists(oldFilePath) && !File.Exists(newFilePath))
                {
                    await _customMessageBoxService.ShowErrorAsync("Error", "Neither of the files to compare exist.", resolvedOwner);
                    return;
                }

                string target = !string.IsNullOrEmpty(newFilePath) ? newFilePath : oldFilePath;
                if (!SupportedFileTypes.IsDiffSupported(target))
                {
                    await _customMessageBoxService.ShowInfoAsync("Information", "This file type cannot be displayed in the difference viewer.", resolvedOwner);
                    return;
                }

                string fileName = Path.GetFileName(target ?? "Differences");
                string ext = Path.GetExtension(target ?? string.Empty).ToLowerInvariant();

                using var loading = new DeferredLoadingScope(resolvedOwner, fileName);
                if (ext == ".skn")
                {
                    loading.Update("Reading SKN files...", 25);
                    byte[] oldSkn = File.Exists(oldFilePath) ? await File.ReadAllBytesAsync(oldFilePath) : null;
                    byte[] newSkn = File.Exists(newFilePath) ? await File.ReadAllBytesAsync(newFilePath) : null;
                    loading.Update("Analyzing 3D mesh & vertex differences...", 60);
                    var sknWin = await Dispatcher.UIThread.InvokeAsync(() => _serviceProvider.GetRequiredService<SknDiffWindow>());
                    loading.Update("Building 3D comparison scene...", 82);
                    await Dispatcher.UIThread.InvokeAsync(async () => await sknWin.LoadSknDiffAsync(target, oldSkn, newSkn));
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) sknWin.Show(resolvedOwner);
                        else sknWin.Show();
                    });
                    return;
                }

                if (SupportedFileTypes.Textures.Contains(ext) || SupportedFileTypes.Images.Contains(ext))
                {
                    loading.Update("Decoding textures...", 55);
                    Bitmap oldBmp = File.Exists(oldFilePath) ? await Task.Run(() => TextureUtils.LoadTextureFromFile(oldFilePath)) : null;
                    Bitmap newBmp = File.Exists(newFilePath) ? await Task.Run(() => TextureUtils.LoadTextureFromFile(newFilePath)) : null;

                    loading.Update("Preparing image comparison...", 85);
                    var imgWin = await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var win = _serviceProvider.GetRequiredService<ImageDiffWindow>();
                        win.Initialize(fileName, oldBmp, newBmp);
                        return win;
                    });
                    await loading.CompleteAndCloseAsync();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (resolvedOwner != null && resolvedOwner.IsVisible) imgWin.Show(resolvedOwner);
                        else imgWin.Show();
                    });
                    return;
                }

                loading.Update("Formatting content...", 55);
                byte[] oldBytes = File.Exists(oldFilePath) ? await File.ReadAllBytesAsync(oldFilePath) : null;
                byte[] newBytes = File.Exists(newFilePath) ? await File.ReadAllBytesAsync(newFilePath) : null;
                var (oldText, newText) = await FormatTextPairAsync(oldBytes, newBytes, ext);

                if (oldText == newText)
                {
                    loading.CloseNow();
                    await _customMessageBoxService.ShowInfoAsync("Information", "No differences found. The two files are identical.", resolvedOwner);
                    return;
                }

                loading.Update("Computing line & word differences...", 82);
                var jsonWin = await Dispatcher.UIThread.InvokeAsync(() => _serviceProvider.GetRequiredService<JsonDiffWindow>());
                await Dispatcher.UIThread.InvokeAsync(async () => await jsonWin.InitializeAsync(target ?? "Diff Viewer", oldText, newText));
                await loading.CompleteAndCloseAsync();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (resolvedOwner != null && resolvedOwner.IsVisible) jsonWin.Show(resolvedOwner);
                    else jsonWin.Show();
                });
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to open file diff.");
                await _customMessageBoxService.ShowErrorAsync("Diff Viewer Error", ex.Message, resolvedOwner);
            }
        }

        private static bool IsRasterImageDiff(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            return SupportedFileTypes.Textures.Contains(ext) || SupportedFileTypes.Images.Contains(ext);
        }

        private static void EnsureBackupChunkPath(SerializableChunkDiff diff, string backupRoot)
        {
            if (string.IsNullOrEmpty(diff.BackupChunkPath) && !string.IsNullOrEmpty(backupRoot))
            {
                diff.BackupChunkPath = WadNodeLoaderService.GetBackupChunkPath(backupRoot, diff);
            }
        }

        private async Task<(string oldText, string newText)> FormatTextPairAsync(byte[] oldBytes, byte[] newBytes, string ext)
        {
            if (ext == ".bin" && oldBytes != null && newBytes != null)
            {
                try
                {
                    return await _contentFormatterService.GetBinDiffRitobinAsync(oldBytes, newBytes);
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, "Failed to create semantic BIN diff; falling back to full Ritobin comparison.");
                }
            }

            // Format sequentially to keep peak memory bounded on large files.
            string oldText = oldBytes != null ? await FormatBytesAsync(oldBytes, ext) : string.Empty;
            string newText = newBytes != null ? await FormatBytesAsync(newBytes, ext) : string.Empty;
            return (oldText, newText);
        }

        private async Task<(string oldJson, string newJson)> FormatAudioBankPairAsync(
            SerializableChunkDiff diff,
            string oldPbePath,
            string newPbePath,
            byte[] oldBytes,
            byte[] newBytes,
            string sourceJsonPath,
            DeferredLoadingScope loading)
        {
            if (oldBytes == null && newBytes == null)
            {
                return (string.Empty, string.Empty);
            }

            try
            {
                string backupRoot = !string.IsNullOrEmpty(sourceJsonPath) ? Path.GetDirectoryName(sourceJsonPath) : null;
                List<AudioEventNode> oldNodes, newNodes;

                if (string.IsNullOrEmpty(backupRoot))
                {
                    (oldNodes, newNodes) = await _audioBankLinkerService.ResolveLiveAudioBankDiffAsync(diff, oldPbePath, newPbePath, oldBytes, newBytes);
                }
                else
                {
                    (oldNodes, newNodes) = await _audioBankLinkerService.ResolveArchivedAudioBankDiffAsync(diff, backupRoot, oldBytes, newBytes);
                }

                loading?.Update("Serializing parsed audio hierarchy...", 72);
                string oldJson = await Task.Run(() => JsonSerializer.Serialize(oldNodes, AudioBankJsonOptions));
                string newJson = await Task.Run(() => JsonSerializer.Serialize(newNodes, AudioBankJsonOptions));
                return (oldJson, newJson);
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Error showing parsed audio bank diff; falling back to raw JSON view.");
                return await FormatTextPairAsync(oldBytes, newBytes, ".bnk");
            }
        }

        private async Task<string> FormatBytesAsync(byte[] bytes, string ext)
        {
            try
            {
                string dataType = string.IsNullOrEmpty(ext) ? "text" : ext.TrimStart('.').ToLowerInvariant();
                string formatted = await _contentFormatterService.GetFormattedStringAsync(dataType, bytes);
                if (formatted != null) return formatted;
            }
            catch { }
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
