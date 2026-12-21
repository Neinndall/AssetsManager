using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using AssetsManager.Services.Core;
using AssetsManager.Services.Formatting;
using AssetsManager.Services.Parsers;
using Color = Avalonia.Media.Color;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;
using Size = SixLabors.ImageSharp.Size;

namespace AssetsManager.Views.Dialogs
{
    public partial class ImageDiffWindow : Window
    {
        private enum DiffMode { SideBySide, Slider, OnionSkin, Timeline }
        private enum TimelineEffect { Wipe, Fade, Cut }

        private static readonly IBrush DarkBg = new SolidColorBrush(Color.Parse("#0A0E14"));
        private static readonly IBrush LightBg = new SolidColorBrush(Color.Parse("#DCDCDC"));
        private static readonly IBrush ActiveIconBrush = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush MutedIconBrush = new SolidColorBrush(Color.Parse("#64748B"));

        private readonly LogService _logService;
        private DiffMode _mode = DiffMode.SideBySide;
        private TimelineEffect _effect = TimelineEffect.Wipe;
        private double _zoom = 1.0;
        private double _panX;
        private double _panY;
        private bool _isPanning;
        private bool _isWipeDragging;
        private Point _lastPointerPos;

        private IImage _oldImage;
        private IImage _newImage;
        private string _currentTitle = "Image Comparison";

        private List<(string title, IImage oldImage, IImage newImage)> _batchItems;
        private int _batchIndex;

        // Timeline playback state
        private readonly DispatcherTimer _timelineTimer;
        private bool _isPlaying;
        private bool _isLooping = true;
        private bool _exportAsGif;
        private bool _suppressSlider;
        private double _timelineProgress; // 0..1
        private DateTime _lastTickUtc;
        private CancellationTokenSource _exportCts;

        [ActivatorUtilitiesConstructor]
        public ImageDiffWindow(LogService logService) : this()
        {
            _logService = logService;
        }

        public ImageDiffWindow()
        {
            InitializeComponent();
            _timelineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timelineTimer.Tick += TimelineTimer_Tick;
            KeyDown += ImageDiffWindow_KeyDown;
            Closed += (_, _) =>
            {
                _timelineTimer.Stop();
                ImgOld.Source = ImgNew.Source = OldImageOverlay.Source = NewImageOverlay.Source = null;
                if (_batchItems != null)
                {
                    foreach (var item in _batchItems)
                    {
                        (item.oldImage as SvgPreviewImage)?.Dispose();
                        (item.newImage as SvgPreviewImage)?.Dispose();
                    }
                }
                else
                {
                    (_oldImage as SvgPreviewImage)?.Dispose();
                    (_newImage as SvgPreviewImage)?.Dispose();
                }
                _exportCts?.Cancel();
                _exportCts?.Dispose();
            };
        }

        public void Initialize(string title, IImage oldImage, IImage newImage)
        {
            _batchItems = null;
            BatchFilesPanel.IsVisible = false;
            LoadPair(title, oldImage, newImage);
        }

        public void LoadBatch(List<(string title, IImage oldImage, IImage newImage)> items, int startIndex = 0)
        {
            if (items == null || items.Count == 0) return;
            _batchItems = items;
            _batchIndex = Math.Clamp(startIndex, 0, items.Count - 1);
            BatchFilesPanel.IsVisible = items.Count > 1;
            LoadCurrentBatchItem();
        }

        private void LoadCurrentBatchItem()
        {
            if (_batchItems == null || _batchItems.Count == 0) return;
            TxtBatchCounter.Text = $"{_batchIndex + 1} / {_batchItems.Count}";
            var item = _batchItems[_batchIndex];
            LoadPair(item.title, item.oldImage, item.newImage);
        }

        private void LoadPair(string title, IImage oldImage, IImage newImage)
        {
            _currentTitle = string.IsNullOrWhiteSpace(title) ? "Image Comparison" : title;
            _oldImage = oldImage;
            _newImage = newImage;

            Title = "Image Comparison";
            OldFileNameLabel.Text = _currentTitle;
            NewFileNameLabel.Text = _currentTitle;
            OverlayFileNameLabel.Text = _currentTitle;

            ImgOld.Source = oldImage;
            ImgNew.Source = newImage;
            ImgOld.IsVisible = oldImage != null;
            ImgNew.IsVisible = newImage != null;

            OldImageOverlay.Source = oldImage;
            NewImageOverlay.Source = newImage;

            var oldSize = GetImageDimensions(oldImage);
            var newSize = GetImageDimensions(newImage);
            string oldDim = oldImage != null ? $"{oldSize.Width} × {oldSize.Height}" : "None";
            string newDim = newImage != null ? $"{newSize.Width} × {newSize.Height}" : "None";
            TxtOldDim.Text = oldDim;
            TxtNewDim.Text = newDim;
            TxtStatusDims.Text = $"OLD: {oldDim}  ·  NEW: {newDim}";

            bool mismatch = oldImage != null && newImage != null && oldSize != newSize;
            OverlaySizeBadge.IsVisible = mismatch;
            if (mismatch) OverlaySizeBadgeText.Text = $"{oldDim} → {newDim}";

            ResetZoom();
            ApplyOverlayVisuals();
        }

        #region Modes & Backgrounds
        private void SetMode(DiffMode mode)
        {
            _mode = mode;
            if (mode != DiffMode.Timeline) StopTimelinePlayback(reset: false);

            SideBySidePanel.IsVisible = mode == DiffMode.SideBySide;
            OverlayPanel.IsVisible = mode != DiffMode.SideBySide;
            AdjustSection.IsVisible = mode is DiffMode.Slider or DiffMode.OnionSkin;
            TimelineBar.IsVisible = mode == DiffMode.Timeline;

            SetPill(BtnModeSideBySide, mode == DiffMode.SideBySide);
            SetPill(BtnModeSlider, mode == DiffMode.Slider);
            SetPill(BtnModeOnion, mode == DiffMode.OnionSkin);
            SetPill(BtnModeTimeline, mode == DiffMode.Timeline);

            OverlayInfoLabel.Text = mode switch
            {
                DiffMode.Slider => "Slider Overlay View",
                DiffMode.OnionSkin => "Onion Skin Transparency",
                DiffMode.Timeline => "Timeline Frame Sequence",
                _ => "Overlay Analysis"
            };

            UpdateTimecode();
            ApplyOverlayVisuals();
        }

        private void ModeSideBySide_Click(object sender, RoutedEventArgs e) => SetMode(DiffMode.SideBySide);
        private void ModeSlider_Click(object sender, RoutedEventArgs e) => SetMode(DiffMode.Slider);
        private void ModeOnion_Click(object sender, RoutedEventArgs e) => SetMode(DiffMode.OnionSkin);
        private void ModeTimeline_Click(object sender, RoutedEventArgs e) => SetMode(DiffMode.Timeline);

        private void SetBackgroundMode(IBrush brush, Button activeBtn)
        {
            OldImageBorder.Background = brush;
            NewImageBorder.Background = brush;
            OverlayImageBorder.Background = brush;
            SetPill(BtnBgDark, activeBtn == BtnBgDark);
            SetPill(BtnBgGrid, activeBtn == BtnBgGrid);
            SetPill(BtnBgLight, activeBtn == BtnBgLight);
        }

        private void BgDark_Click(object sender, RoutedEventArgs e) => SetBackgroundMode(DarkBg, BtnBgDark);
        private void BgGrid_Click(object sender, RoutedEventArgs e) => SetBackgroundMode(this.FindResource("CheckerboardBrush") as IBrush ?? DarkBg, BtnBgGrid);
        private void BgLight_Click(object sender, RoutedEventArgs e) => SetBackgroundMode(LightBg, BtnBgLight);

        private static void SetPill(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }
        #endregion

        #region Overlay Visuals (Wipe / Onion / Timeline)
        private void OverlaySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (TxtOverlayPct != null) TxtOverlayPct.Text = $"{e.NewValue:0}%";
            ApplyOverlayVisuals();
        }

        private void OverlayStage_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyOverlayVisuals();

        private void ApplyOverlayVisuals()
        {
            if (NewImageOverlay == null || OldImageOverlay == null) return;

            double w = OverlayStage.Bounds.Width;
            double h = OverlayStage.Bounds.Height;

            OldBadge.IsVisible = false;
            NewBadge.IsVisible = false;

            if (_mode == DiffMode.OnionSkin)
            {
                SliderSeparatorLine.IsVisible = false;
                NewImageOverlay.Clip = null;
                OldImageOverlay.Clip = null;
                NewImageOverlay.Opacity = OverlaySlider.Value / 100.0;
                OldImageOverlay.Opacity = 1.0;
                return;
            }

            if (_mode == DiffMode.Slider)
            {
                double t = OverlaySlider.Value / 100.0;
                ApplyWipe(t, w, h, showSeparator: true);
                return;
            }

            if (_mode == DiffMode.Timeline)
            {
                var (blend, showOld, showNew) = EvaluateTimelineState(_timelineProgress);
                OldBadge.IsVisible = showOld;
                NewBadge.IsVisible = showNew;

                if (_effect == TimelineEffect.Wipe)
                {
                    ApplyWipe(blend, w, h, showSeparator: blend > 0.001 && blend < 0.999);
                }
                else if (_effect == TimelineEffect.Fade)
                {
                    SliderSeparatorLine.IsVisible = false;
                    NewImageOverlay.Clip = null;
                    OldImageOverlay.Clip = null;
                    OldImageOverlay.Opacity = 1.0 - blend;
                    NewImageOverlay.Opacity = blend;
                }
                else // Cut
                {
                    SliderSeparatorLine.IsVisible = false;
                    NewImageOverlay.Clip = null;
                    OldImageOverlay.Clip = null;
                    bool cutToNew = blend >= 0.5;
                    OldImageOverlay.Opacity = cutToNew ? 0.0 : 1.0;
                    NewImageOverlay.Opacity = cutToNew ? 1.0 : 0.0;
                }
            }
        }

        private void ApplyWipe(double ratio, double w, double h, bool showSeparator)
        {
            ratio = Math.Clamp(ratio, 0.0, 1.0);
            OldImageOverlay.Opacity = 1.0;
            NewImageOverlay.Opacity = 1.0;

            if (w <= 1 || h <= 1)
            {
                SliderSeparatorLine.IsVisible = false;
                return;
            }

            double splitX = w * ratio;
            NewImageOverlay.Clip = new RectangleGeometry(new Rect(0, 0, splitX, h));
            OldImageOverlay.Clip = new RectangleGeometry(new Rect(splitX, 0, Math.Max(0, w - splitX), h));

            SliderSeparatorLine.IsVisible = showSeparator;
            SliderSeparatorLine.RenderTransform = new TranslateTransform(splitX, 0);
        }
        #endregion

        #region Timeline Playback & MP4 Export
        private double GetHoldSeconds()
        {
            if (TimelineDurationCombo?.SelectedItem is ComboBoxItem item && item.Tag is string s &&
                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
                return val;
            return 2.0;
        }

        private int GetCycles()
        {
            if (TimelineCyclesCombo?.SelectedItem is ComboBoxItem item && item.Tag is string s && int.TryParse(s, out int val))
                return val;
            return 1;
        }

        private bool IsRoundTrip()
            => TimelineSequenceCombo?.SelectedItem is ComboBoxItem item && string.Equals(item.Tag as string, "RoundTrip", StringComparison.OrdinalIgnoreCase);

        private double GetTotalDurationSeconds()
        {
            double hold = GetHoldSeconds();
            double singleCycle = IsRoundTrip() ? hold * 3.0 : hold * 2.0;
            return Math.Max(0.5, singleCycle * GetCycles());
        }

        private (double blend, bool showOld, bool showNew) EvaluateTimelineState(double progress)
            => EvaluateTimelineState(progress, GetCycles(), IsRoundTrip());

        internal static (double blend, bool showOld, bool showNew) EvaluateTimelineState(double progress, int cycles, bool roundTrip)
        {
            double cyclePos = (Math.Clamp(progress, 0.0, 0.999999) * cycles) % 1.0;
            if (progress >= 1.0) cyclePos = 1.0;

            const double transFrac = 0.16;

            if (!roundTrip)
            {
                // 0..0.5 OLD, transition around 0.5, 0.5..1.0 NEW
                double startT = 0.5 - transFrac * 0.5;
                double endT = 0.5 + transFrac * 0.5;
                if (cyclePos <= startT) return (0.0, true, false);
                if (cyclePos >= endT) return (1.0, false, true);
                double u = (cyclePos - startT) / (endT - startT);
                return (SmoothStep(u), true, true);
            }
            else
            {
                // OLD -> NEW -> OLD
                double t1s = 0.333 - transFrac * 0.4;
                double t1e = 0.333 + transFrac * 0.4;
                double t2s = 0.666 - transFrac * 0.4;
                double t2e = 0.666 + transFrac * 0.4;

                if (cyclePos <= t1s) return (0.0, true, false);
                if (cyclePos < t1e) return (SmoothStep((cyclePos - t1s) / (t1e - t1s)), true, true);
                if (cyclePos <= t2s) return (1.0, false, true);
                if (cyclePos < t2e) return (1.0 - SmoothStep((cyclePos - t2s) / (t2e - t2s)), true, true);
                return (0.0, true, false);
            }
        }

        private static double SmoothStep(double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        private void TimelineTimer_Tick(object sender, EventArgs e)
        {
            var now = DateTime.UtcNow;
            double dt = (now - _lastTickUtc).TotalSeconds;
            _lastTickUtc = now;

            double total = GetTotalDurationSeconds();
            _timelineProgress += dt / total;
            if (_timelineProgress >= 1.0)
            {
                if (_isLooping) _timelineProgress %= 1.0;
                else
                {
                    _timelineProgress = 1.0;
                    StopTimelinePlayback(reset: false);
                }
            }

            _suppressSlider = true;
            TimelineSlider.Value = _timelineProgress * 100.0;
            _suppressSlider = false;
            UpdateTimecode();
            ApplyOverlayVisuals();
        }

        private void TimelinePlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_isPlaying) StopTimelinePlayback(reset: false);
            else
            {
                if (_timelineProgress >= 1.0) _timelineProgress = 0;
                _isPlaying = true;
                _lastTickUtc = DateTime.UtcNow;
                TimelinePlayIcon.Kind = MaterialIconKind.Pause;
                _timelineTimer.Start();
            }
        }

        private void TimelineStop_Click(object sender, RoutedEventArgs e) => StopTimelinePlayback(reset: true);

        private void StopTimelinePlayback(bool reset)
        {
            _isPlaying = false;
            _timelineTimer.Stop();
            TimelinePlayIcon.Kind = MaterialIconKind.Play;
            if (reset)
            {
                _timelineProgress = 0;
                _suppressSlider = true;
                TimelineSlider.Value = 0;
                _suppressSlider = false;
                UpdateTimecode();
                ApplyOverlayVisuals();
            }
        }

        private void TimelineLoop_Click(object sender, RoutedEventArgs e)
        {
            _isLooping = !_isLooping;
            TimelineLoopIcon.Foreground = _isLooping ? ActiveIconBrush : MutedIconBrush;
        }

        private void TimelineSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppressSlider) return;
            _timelineProgress = Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
            UpdateTimecode();
            ApplyOverlayVisuals();
        }

        private void UpdateTimecode()
        {
            if (TimelineTimeCode == null) return;
            double total = GetTotalDurationSeconds();
            double cur = total * _timelineProgress;
            TimelineTimeCode.Text = $"{FormatTime(cur)} / {FormatTime(total)}";
        }

        private static string FormatTime(double sec)
        {
            int mins = (int)(sec / 60);
            double rem = sec - mins * 60;
            return $"{mins:00}:{rem:00.0}";
        }

        private void EffectWipe_Click(object sender, RoutedEventArgs e) => SetEffect(TimelineEffect.Wipe);
        private void EffectFade_Click(object sender, RoutedEventArgs e) => SetEffect(TimelineEffect.Fade);
        private void EffectCut_Click(object sender, RoutedEventArgs e) => SetEffect(TimelineEffect.Cut);

        private void SetEffect(TimelineEffect effect)
        {
            _effect = effect;
            SetPill(BtnEffectWipe, effect == TimelineEffect.Wipe);
            SetPill(BtnEffectFade, effect == TimelineEffect.Fade);
            SetPill(BtnEffectCut, effect == TimelineEffect.Cut);
            ApplyOverlayVisuals();
        }

        private void TimelineSetting_Changed(object sender, SelectionChangedEventArgs e)
        {
            UpdateTimecode();
            ApplyOverlayVisuals();
        }

        private void ExportFormatMp4_Click(object sender, RoutedEventArgs e)
        {
            _exportAsGif = false;
            SetPill(BtnExportFormatMp4, true);
            SetPill(BtnExportFormatGif, false);
            IconExportSequence.Kind = MaterialIconKind.MovieOpenOutline;
            TxtExportSequence.Text = "EXPORT MP4";
        }

        private void ExportFormatGif_Click(object sender, RoutedEventArgs e)
        {
            _exportAsGif = true;
            SetPill(BtnExportFormatMp4, false);
            SetPill(BtnExportFormatGif, true);
            IconExportSequence.Kind = MaterialIconKind.FileGifBox;
            TxtExportSequence.Text = "EXPORT GIF";
        }

        private int GetExportFps()
            => ExportFpsCombo?.SelectedItem is ComboBoxItem item && item.Tag is string s && int.TryParse(s, out int val) ? val : 30;

        private int GetExportTargetSize()
            => ExportSizeCombo?.SelectedItem is ComboBoxItem item && item.Tag is string s && int.TryParse(s, out int val) ? val : 1024;

        internal static (int Width, int Height, bool Limited) GetExportDimensions(
            int width, int height, int requested, bool upscale, bool hasSvg, int gifFrames)
        {
            int longest = Math.Max(width, height);
            double scale = requested > 0 && (longest > requested || upscale)
                ? (double)requested / longest : 1;
            double requestedScale = scale;
            if (hasSvg)
            {
                scale = Math.Min(scale, (double)SvgParser.MaxBitmapDimension / longest);
                // ImageSharp keeps every GIF frame in memory until encoding.
                if (gifFrames > 0)
                {
                    const long frameBudget = 512L * 1024 * 1024;
                    scale = Math.Min(scale, Math.Sqrt(frameBudget / (4d * width * height * gifFrames)));
                }
            }

            bool limited = scale < requestedScale;
            int Even(int value) => Math.Max(2, limited
                ? (int)(value * scale) & ~1
                : checked((int)Math.Round(value * scale) + 1) & ~1);
            return (Even(width), Even(height), limited);
        }

        private async void ExportMp4_Click(object sender, RoutedEventArgs e)
        {
            if (_oldImage == null && _newImage == null) return;

            bool asGif = _exportAsGif;
            string outputPath = null;
            try
            {
                int fps = GetExportFps();
                int targetLongest = GetExportTargetSize();
                bool crispUpscale = UpscaleSmallCheckBox?.IsChecked == true;
                bool showBadges = ShowBadgesCheckBox?.IsChecked != false;
                int cycles = GetCycles();
                bool roundTrip = IsRoundTrip();
                double totalSec = GetTotalDurationSeconds();
                int frameCount = Math.Max(1, (int)Math.Round(totalSec * fps));

                var oldSize = GetImageDimensions(_oldImage);
                var newSize = GetImageDimensions(_newImage);
                int srcW = Math.Max(oldSize.Width, newSize.Width);
                int srcH = Math.Max(oldSize.Height, newSize.Height);
                if (srcW < 2 || srcH < 2) return;

                bool hasSvg = _oldImage is SvgPreviewImage || _newImage is SvgPreviewImage;
                var (targetW, targetH, limited) = GetExportDimensions(
                    srcW, srcH, targetLongest, crispUpscale, hasSvg, asGif ? frameCount : 0);
                string sizeNotice = limited ? $" (reduced to {targetW} x {targetH})" : string.Empty;
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = $"Export Timeline Comparison as {(asGif ? "GIF" : "MP4")}{sizeNotice}",
                    SuggestedFileName = $"{Path.GetFileNameWithoutExtension(_currentTitle)}_comparison.{(asGif ? "gif" : "mp4")}",
                    FileTypeChoices = asGif
                        ? new[] { new FilePickerFileType("Animated GIF") { Patterns = new[] { "*.gif" } } }
                        : new[] { new FilePickerFileType("MP4 Video") { Patterns = new[] { "*.mp4" } } }
                });
                if (file == null || !IsVisible) return;

                outputPath = file.TryGetLocalPath() ?? file.Path.LocalPath;
                bool useNearest = crispUpscale && (targetW > srcW || targetH > srcH);
                int renderDimension = Math.Max(targetW, targetH);
                using var oldImg = ToBgraImage(_oldImage, renderDimension);
                using var newImg = ToBgraImage(_newImage, renderDimension);
                byte[] oldPixels = ExtractScaledBgra(oldImg, targetW, targetH, useNearest);
                byte[] newPixels = ExtractScaledBgra(newImg, targetW, targetH, useNearest);

                double badgeScale = Math.Clamp(Math.Min(targetW, targetH) / 720.0, 0.75, 2.2);
                int badgeMargin = Math.Max(10, (int)Math.Round(16 * badgeScale));
                RenderedBadge oldBadge = showBadges ? RenderCornerBadgeBgra("OLD", "#F59E0B", badgeScale) : default;
                RenderedBadge newBadge = showBadges ? RenderCornerBadgeBgra("NEW", "#34D399", badgeScale) : default;

                _exportCts?.Cancel();
                _exportCts?.Dispose();
                _exportCts = new CancellationTokenSource();
                var ct = _exportCts.Token;

                BtnExportMp4.IsEnabled = false;
                ExportProgressPanel.IsVisible = true;
                ExportProgressBar.Value = 0;
                ExportProgressText.Text = $"0 / {frameCount}";

                var effect = _effect;
                var progress = new Progress<int>(done =>
                {
                    ExportProgressBar.Value = done * 100.0 / frameCount;
                    ExportProgressText.Text = $"{done} / {frameCount}";
                });

                if (asGif)
                {
                    await Task.Run(() =>
                    {
                        using var gif = new SixLabors.ImageSharp.Image<Bgra32>(targetW, targetH);
                        gif.Metadata.GetGifMetadata().RepeatCount = 0;
                        int delayCs = Math.Max(2, (int)Math.Round(100.0 / fps));
                        byte[] frameBuf = new byte[oldPixels.Length];

                        for (int f = 0; f < frameCount; f++)
                        {
                            ct.ThrowIfCancellationRequested();
                            double p = frameCount <= 1 ? 1.0 : (double)f / (frameCount - 1);
                            var (blend, showOld, showNew) = EvaluateTimelineState(p, cycles, roundTrip);
                            CompositeFrameBgra(oldPixels, newPixels, frameBuf, targetW, targetH, effect, blend);
                            if (showBadges)
                            {
                                if (showOld) OverlayBadgeBgra(frameBuf, targetW, targetH, oldBadge.Pixels, oldBadge.Width, oldBadge.Height, badgeMargin, badgeMargin);
                                if (showNew) OverlayBadgeBgra(frameBuf, targetW, targetH, newBadge.Pixels, newBadge.Width, newBadge.Height, targetW - badgeMargin - newBadge.Width, badgeMargin);
                            }

                            using var frameImg = SixLabors.ImageSharp.Image.LoadPixelData<Bgra32>(frameBuf, targetW, targetH);
                            frameImg.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = delayCs;
                            if (f == 0)
                            {
                                gif.Frames.AddFrame(frameImg.Frames.RootFrame);
                                gif.Frames.RemoveFrame(0);
                            }
                            else
                            {
                                gif.Frames.AddFrame(frameImg.Frames.RootFrame);
                            }
                            ((IProgress<int>)progress).Report(f + 1);
                        }
                        gif.SaveAsGif(outputPath);
                    }, ct);
                }
                else
                {
                    await WindowsVideoTranscoder.EncodeBgraSequenceAsync(
                        outputPath,
                        targetW,
                        targetH,
                        fps,
                        frameCount,
                        (frameIndex, dst) =>
                        {
                            double p = frameCount <= 1 ? 1.0 : (double)frameIndex / (frameCount - 1);
                            var (blend, showOld, showNew) = EvaluateTimelineState(p, cycles, roundTrip);
                            CompositeFrameBgra(oldPixels, newPixels, dst, targetW, targetH, effect, blend);
                            if (showBadges)
                            {
                                if (showOld) OverlayBadgeBgra(dst, targetW, targetH, oldBadge.Pixels, oldBadge.Width, oldBadge.Height, badgeMargin, badgeMargin);
                                if (showNew) OverlayBadgeBgra(dst, targetW, targetH, newBadge.Pixels, newBadge.Width, newBadge.Height, targetW - badgeMargin - newBadge.Width, badgeMargin);
                            }
                        },
                        progress,
                        ct);
                }

                string formatLabel = asGif ? "GIF" : "MP4";
                string fileName = Path.GetFileName(outputPath);
                _logService?.LogInteractiveSuccess($"Exported image comparison as {formatLabel} to {fileName}", outputPath, fileName);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logService?.LogError(ex, $"Failed to export image comparison to {outputPath}.");
                System.Diagnostics.Debug.WriteLine($"Failed to export image diff animation: {ex.Message}");
            }
            finally
            {
                BtnExportMp4.IsEnabled = true;
                ExportProgressPanel.IsVisible = false;
            }
        }

        private void CancelExport_Click(object sender, RoutedEventArgs e) => _exportCts?.Cancel();

        private static PixelSize GetImageDimensions(IImage image) => image switch
        {
            Bitmap bitmap => bitmap.PixelSize,
            null => default,
            _ => new PixelSize(
                (int)Math.Min(int.MaxValue, Math.Ceiling(image.Size.Width)),
                (int)Math.Min(int.MaxValue, Math.Ceiling(image.Size.Height)))
        };

        private static SixLabors.ImageSharp.Image<Bgra32> ToBgraImage(IImage image, int renderDimension)
        {
            if (image == null) return null;
            using var rasterizedSvg = (image as SvgPreviewImage)?.ToBitmap(renderDimension);
            using var ms = new MemoryStream();
            (rasterizedSvg ?? (Bitmap)image).Save(ms);
            ms.Position = 0;
            return SixLabors.ImageSharp.Image.Load<Bgra32>(ms);
        }

        private static byte[] ExtractScaledBgra(SixLabors.ImageSharp.Image<Bgra32> src, int w, int h, bool nearest = false)
        {
            byte[] buf = new byte[checked(w * h * 4)];
            if (src == null) return buf;
            using var clone = src.Clone(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(w, h),
                Mode = ResizeMode.Pad,
                Sampler = nearest ? KnownResamplers.NearestNeighbor : KnownResamplers.Bicubic,
                PadColor = SixLabors.ImageSharp.Color.FromRgb(10, 14, 20)
            }));
            clone.CopyPixelDataTo(buf);
            return buf;
        }

        private static void CompositeFrameBgra(byte[] oldPx, byte[] newPx, Span<byte> dst, int w, int h, TimelineEffect effect, double blend)
        {
            if (effect == TimelineEffect.Cut)
            {
                (blend >= 0.5 ? newPx : oldPx).AsSpan().CopyTo(dst);
                return;
            }

            if (effect == TimelineEffect.Wipe)
            {
                int splitX = Math.Clamp((int)Math.Round(w * blend), 0, w);
                int stride = w * 4;
                int leftBytes = splitX * 4;
                int rightBytes = stride - leftBytes;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    if (leftBytes > 0) newPx.AsSpan(row, leftBytes).CopyTo(dst.Slice(row, leftBytes));
                    if (rightBytes > 0) oldPx.AsSpan(row + leftBytes, rightBytes).CopyTo(dst.Slice(row + leftBytes, rightBytes));
                }
                return;
            }

            // Fade
            int alpha = (int)Math.Round(Math.Clamp(blend, 0.0, 1.0) * 256.0);
            int inv = 256 - alpha;
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = (byte)((oldPx[i] * inv + newPx[i] * alpha) >> 8);
                dst[i + 1] = (byte)((oldPx[i + 1] * inv + newPx[i + 1] * alpha) >> 8);
                dst[i + 2] = (byte)((oldPx[i + 2] * inv + newPx[i + 2] * alpha) >> 8);
                dst[i + 3] = 255;
            }
        }

        private readonly record struct RenderedBadge(byte[] Pixels, int Width, int Height);

        private static RenderedBadge RenderCornerBadgeBgra(string label, string accentHex, double scale)
        {
            double fontSize = Math.Max(10, Math.Round(13 * scale));
            double padX = Math.Max(8, Math.Round(12 * scale));
            double padY = Math.Max(4, Math.Round(5 * scale));
            double radius = Math.Max(5, Math.Round(7 * scale));
            double borderThickness = Math.Max(1, Math.Round(1.5 * scale));

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#CC0D121B")),
                BorderBrush = new SolidColorBrush(Color.Parse(accentHex)),
                BorderThickness = new Thickness(borderThickness),
                CornerRadius = new CornerRadius(radius),
                Padding = new Thickness(padX, padY),
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = fontSize,
                    FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse(accentHex))
                }
            };

            badge.Measure(new Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
            int w = Math.Max(1, (int)Math.Ceiling(badge.DesiredSize.Width));
            int h = Math.Max(1, (int)Math.Ceiling(badge.DesiredSize.Height));
            badge.Arrange(new Rect(0, 0, w, h));

            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(badge);

            using var ms = new MemoryStream();
            rtb.Save(ms);
            ms.Position = 0;
            using var img = SixLabors.ImageSharp.Image.Load<Bgra32>(ms);
            byte[] pixels = new byte[img.Width * img.Height * 4];
            img.CopyPixelDataTo(pixels);
            return new RenderedBadge(pixels, img.Width, img.Height);
        }

        internal static void OverlayBadgeBgra(
            Span<byte> dst,
            int dstW,
            int dstH,
            byte[] badgePx,
            int badgeW,
            int badgeH,
            int dstX,
            int dstY)
        {
            if (badgePx == null || badgeW <= 0 || badgeH <= 0) return;

            int xStart = Math.Max(0, dstX);
            int yStart = Math.Max(0, dstY);
            int xEnd = Math.Min(dstW, dstX + badgeW);
            int yEnd = Math.Min(dstH, dstY + badgeH);
            if (xStart >= xEnd || yStart >= yEnd) return;

            for (int y = yStart; y < yEnd; y++)
            {
                int srcRow = (y - dstY) * badgeW * 4;
                int dstRow = y * dstW * 4;
                for (int x = xStart; x < xEnd; x++)
                {
                    int sIdx = srcRow + (x - dstX) * 4;
                    int alpha = badgePx[sIdx + 3];
                    if (alpha == 0) continue;

                    int dIdx = dstRow + x * 4;
                    if (alpha == 255)
                    {
                        dst[dIdx] = badgePx[sIdx];
                        dst[dIdx + 1] = badgePx[sIdx + 1];
                        dst[dIdx + 2] = badgePx[sIdx + 2];
                        dst[dIdx + 3] = 255;
                    }
                    else
                    {
                        int inv = 255 - alpha;
                        dst[dIdx] = (byte)((badgePx[sIdx] * alpha + dst[dIdx] * inv + 127) / 255);
                        dst[dIdx + 1] = (byte)((badgePx[sIdx + 1] * alpha + dst[dIdx + 1] * inv + 127) / 255);
                        dst[dIdx + 2] = (byte)((badgePx[sIdx + 2] * alpha + dst[dIdx + 2] * inv + 127) / 255);
                        dst[dIdx + 3] = 255;
                    }
                }
            }
        }
        #endregion

        #region Zoom, Pan & Interactive Wipe
        private void ApplyTransform()
        {
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(_zoom, _zoom));
            tg.Children.Add(new TranslateTransform(_panX, _panY));

            ImgOld.RenderTransform = tg;
            ImgNew.RenderTransform = tg;
            OverlayStage.RenderTransform = tg;
            TxtZoom.Text = $"{_zoom * 100:0}%";
        }

        private void ResetZoom()
        {
            _zoom = 1.0;
            _panX = 0;
            _panY = 0;
            ApplyTransform();
        }

        private void Viewport_PointerWheelChanged(object sender, PointerWheelEventArgs e)
        {
            double factor = e.Delta.Y > 0 ? 1.15 : 1.0 / 1.15;
            _zoom = Math.Clamp(_zoom * factor, 0.2, 12.0);
            ApplyTransform();
            e.Handled = true;
        }

        private void Viewport_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _isPanning = true;
                _lastPointerPos = e.GetPosition(this);
                e.Pointer.Capture(sender as IInputElement);
            }
        }

        private void Viewport_PointerMoved(object sender, PointerEventArgs e)
        {
            if (!_isPanning) return;
            var pos = e.GetPosition(this);
            _panX += pos.X - _lastPointerPos.X;
            _panY += pos.Y - _lastPointerPos.Y;
            _lastPointerPos = pos;
            ApplyTransform();
        }

        private void Viewport_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                if (e.Pointer.Captured == sender) e.Pointer.Capture(null);
            }
        }

        private void OverlayBorder_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            var pt = e.GetCurrentPoint(OverlayStage);
            if (_mode == DiffMode.Slider && pt.Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                _isWipeDragging = true;
                e.Pointer.Capture(sender as IInputElement);
                UpdateWipeFromPointer(e.GetPosition(OverlayStage).X);
                return;
            }
            Viewport_PointerPressed(sender, e);
        }

        private void OverlayBorder_PointerMoved(object sender, PointerEventArgs e)
        {
            if (_isWipeDragging)
            {
                UpdateWipeFromPointer(e.GetPosition(OverlayStage).X);
                return;
            }
            Viewport_PointerMoved(sender, e);
        }

        private void OverlayBorder_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (_isWipeDragging)
            {
                _isWipeDragging = false;
                if (e.Pointer.Captured == sender) e.Pointer.Capture(null);
                return;
            }
            Viewport_PointerReleased(sender, e);
        }

        private void UpdateWipeFromPointer(double x)
        {
            double w = OverlayStage.Bounds.Width;
            if (w <= 1) return;
            OverlaySlider.Value = Math.Clamp(x / w * 100.0, 0.0, 100.0);
        }

        private void Viewport_DoubleTapped(object sender, TappedEventArgs e) => ResetZoom();
        private void ZoomIn_Click(object sender, RoutedEventArgs e) { _zoom = Math.Min(12.0, _zoom * 1.25); ApplyTransform(); }
        private void ZoomOut_Click(object sender, RoutedEventArgs e) { _zoom = Math.Max(0.2, _zoom / 1.25); ApplyTransform(); }
        private void ResetZoom_Click(object sender, RoutedEventArgs e) => ResetZoom();

        private void BtnPrevFile_Click(object sender, RoutedEventArgs e)
        {
            if (_batchItems != null && _batchIndex > 0) { _batchIndex--; LoadCurrentBatchItem(); }
        }

        private void BtnNextFile_Click(object sender, RoutedEventArgs e)
        {
            if (_batchItems != null && _batchIndex < _batchItems.Count - 1) { _batchIndex++; LoadCurrentBatchItem(); }
        }

        private void ImageDiffWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && _mode == DiffMode.Timeline)
            {
                TimelinePlayPause_Click(null, null);
                e.Handled = true;
                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                if (e.Key == Key.Left) { BtnPrevFile_Click(null, null); e.Handled = true; }
                else if (e.Key == Key.Right) { BtnNextFile_Click(null, null); e.Handled = true; }
            }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (e.Key is Key.D0 or Key.NumPad0) { ResetZoom(); e.Handled = true; }
                else if (e.Key is Key.OemPlus or Key.Add) { _zoom = Math.Min(12.0, _zoom * 1.25); ApplyTransform(); e.Handled = true; }
                else if (e.Key is Key.OemMinus or Key.Subtract) { _zoom = Math.Max(0.2, _zoom / 1.25); ApplyTransform(); e.Handled = true; }
            }
        }
        #endregion
    }
}
