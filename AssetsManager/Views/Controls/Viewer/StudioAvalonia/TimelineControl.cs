using System;
using System.Linq;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AssetsManager.Services.Viewer.Vfx.Runtime;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class StudioControl
    {
        private bool _playheadRefreshQueued;

        private void QueuePlayheadRefresh()
        {
            if (_model?.TimelineVisible != true || _playheadRefreshQueued)
                return;
            _playheadRefreshQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _playheadRefreshQueued = false;
                if (_isActive && !_isCleanedUp) UpdatePlayheadPosition();
            }, DispatcherPriority.Background);
        }

        internal void TracksCanvasContainer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateTimelineTrackMetrics();
            UpdatePlayheadPosition();
        }

        private const double TimelineLiveColumnWidth = 40d;

        private double GetTimelineTrackWidth()
            => StudioTimelineView.TracksCanvasContainer == null
                ? 0d
                : Math.Max(0d, StudioTimelineView.TracksCanvasContainer.Bounds.Width - TimelineLiveColumnWidth);

        private void UpdateTimelineTrackMetrics()
        {
            if (_model == null || StudioTimelineView.TracksCanvasContainer == null) return;
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0) return;

            double totalDur = _model.TotalDuration > 0 ? _model.TotalDuration : 3.0;

            // Soft, refined translucent slate-blue palette matching LTK-Manager timeline reference
            IBrush[] fillPalette = new IBrush[]
            {
                new SolidColorBrush(Color.FromArgb(60, 59, 130, 246)),  // Soft Accent Blue
                new SolidColorBrush(Color.FromArgb(60, 14, 165, 233)),  // Soft Sky Blue
                new SolidColorBrush(Color.FromArgb(60, 99, 102, 241)),  // Soft Indigo
                new SolidColorBrush(Color.FromArgb(60, 45, 212, 191)),  // Soft Teal
                new SolidColorBrush(Color.FromArgb(60, 168, 85, 247))   // Soft Purple
            };
            IBrush[] borderPalette = new IBrush[]
            {
                new SolidColorBrush(Color.FromArgb(160, 59, 130, 246)),
                new SolidColorBrush(Color.FromArgb(160, 14, 165, 233)),
                new SolidColorBrush(Color.FromArgb(160, 99, 102, 241)),
                new SolidColorBrush(Color.FromArgb(160, 45, 212, 191)),
                new SolidColorBrush(Color.FromArgb(160, 168, 85, 247))
            };

            int idx = 1;
            foreach (var emitter in _model.Emitters)
            {
                emitter.IndexNumber = idx;
                emitter.TrackBrush = fillPalette[(idx - 1) % fillPalette.Length];
                emitter.TrackBorderBrush = borderPalette[(idx - 1) % borderPalette.Length];

                double delay = emitter.EmitterDef?.TimeBeforeFirstEmission ?? 0;
                VfxEmitterDefinition definition = emitter.EmitterDef;
                double partLife = definition == null ? 1.5 : GetMaximumParticleLifetime(definition);
                double duration = definition?.IsSingleParticle == true
                    ? partLife
                    : definition?.EmitterLifetime is { } emitterLife
                        ? emitterLife + partLife
                        : Math.Max(0, totalDur - delay);
                var metrics = CalculateEmitterTrackMetrics(delay, duration, totalDur, availableWidth);

                emitter.TrackMargin = new Thickness(metrics.BarLeft, 0, 0, 0);
                emitter.TrackWidth = metrics.BarWidth;

                // Yellow Keyframe Marker Dot for Emission Delay
                if (delay > 0.05)
                {
                    emitter.HasDelay = true;
                    emitter.DelayTime = delay;
                    emitter.DelayMarkerMargin = new Thickness(metrics.MarkerLeft, 0, 0, 0);
                }
                else
                {
                    emitter.HasDelay = false;
                    emitter.DelayTime = 0;
                    emitter.DelayMarkerMargin = new Thickness(0);
                }

                idx++;
            }
        }

        internal static (double BarLeft, double BarWidth, double MarkerLeft) CalculateEmitterTrackMetrics(
            double delay,
            double duration,
            double totalDuration,
            double availableWidth)
        {
            double safeTotal = Math.Max(0.001, totalDuration);
            double safeWidth = Math.Max(0, availableWidth);
            double barLeft = Math.Clamp(Math.Max(0, delay) / safeTotal * safeWidth, 0, safeWidth);
            double rawWidth = Math.Max(0, duration) / safeTotal * safeWidth;
            double remainingWidth = Math.Max(0, safeWidth - barLeft);
            double barWidth = Math.Min(Math.Max(remainingWidth > 0 ? 2 : 0, rawWidth), remainingWidth);
            double markerLeft = Math.Clamp(barLeft - 4, 0, Math.Max(0, safeWidth - 8));
            return (barLeft, barWidth, markerLeft);
        }

        private static double GetMaximumParticleLifetime(VfxEmitterDefinition emitter)
            => VfxDurationCalculator.GetMaximumParticleLifetime(emitter);

        private void UpdatePlayheadPosition()
        {
            if (_model == null || StudioTimelineView.TracksCanvasContainer == null || StudioTimelineView.PlayheadLine == null) return;
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0) return;

            double totalDur = _model.TotalDuration > 0 ? _model.TotalDuration : 3.0;
            double ratio = Math.Clamp(_model.CurrentTime / totalDur, 0.0, 1.0);
            double posX = ratio * availableWidth;
            double trackHeight = Math.Max(1d, StudioTimelineView.TracksCanvasContainer.Bounds.Height);

            StudioTimelineView.PlayheadLine.StartPoint = new Point(posX, 6);
            StudioTimelineView.PlayheadLine.EndPoint = new Point(posX, trackHeight);
            if (StudioTimelineView.PlayheadHandle != null)
                Canvas.SetLeft(StudioTimelineView.PlayheadHandle, posX - 5);

            if (StudioTimelineView.LoopBoundaryLine != null && StudioTimelineView.LoopBoundaryHandle != null &&
                StudioTimelineView.LoopStartLine != null && StudioTimelineView.LoopStartHandle != null && StudioTimelineView.LoopRangeBand != null)
            {
                (double from, double to) = ClampPreviewLoop(
                    _model.ActiveLoopStart,
                    _model.ActiveLoopDuration > 0 ? _model.ActiveLoopDuration : totalDur,
                    totalDur);
                double startPosX = from / totalDur * availableWidth;
                double endPosX = to / totalDur * availableWidth;

                StudioTimelineView.LoopStartLine.StartPoint = new Point(startPosX, 0);
                StudioTimelineView.LoopStartLine.EndPoint = new Point(startPosX, trackHeight);
                Canvas.SetLeft(StudioTimelineView.LoopStartHandle, startPosX - 7);

                StudioTimelineView.LoopBoundaryLine.StartPoint = new Point(endPosX, 0);
                StudioTimelineView.LoopBoundaryLine.EndPoint = new Point(endPosX, trackHeight);
                Canvas.SetLeft(StudioTimelineView.LoopBoundaryHandle, endPosX - 7);

                Canvas.SetLeft(StudioTimelineView.LoopRangeBand, startPosX);
                StudioTimelineView.LoopRangeBand.Width = Math.Max(0d, endPosX - startPosX);
                StudioTimelineView.LoopRangeBand.Height = trackHeight;
            }
        }

        internal static bool ShouldRestartPreview(bool enabled, double currentTime, double boundary)
            => enabled && boundary > 0 && currentTime >= boundary;

        internal static (double From, double To) ClampPreviewLoop(double from, double to, double span)
        {
            double safeSpan = double.IsFinite(span) ? Math.Max(PreviewLoopMinimumSpan, span) : PreviewLoopMinimumSpan;
            double safeTo = Math.Clamp(double.IsFinite(to) ? to : safeSpan, PreviewLoopMinimumSpan, safeSpan);
            double safeFrom = Math.Clamp(
                double.IsFinite(from) ? from : 0d,
                0d,
                Math.Max(0d, safeTo - PreviewLoopMinimumSpan));
            return (safeFrom, safeTo);
        }

        internal static double ResolvePreviewLoopRestart(double from, double to, double span)
            => ClampPreviewLoop(from, to, span).From;

        internal static double ResolveTimelineDuration(double playbackDuration)
            => double.IsFinite(playbackDuration) && playbackDuration > 0
                ? Math.Max(0.05, playbackDuration)
                : 10.0;

        private bool _isDraggingLoopStart;
        private bool _isDraggingLoopBoundary;

        internal void LoopStartHandle_PreviewMouseDown(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _isDraggingLoopStart = true;
            e.Pointer.Capture(sender as IInputElement);
            UpdateLoopStartFromMouse(e.GetPosition(StudioTimelineView.TracksCanvasContainer).X);
            e.Handled = true;
        }

        internal void LoopStartHandle_PreviewMouseMove(object sender, PointerEventArgs e)
        {
            if (_isDraggingLoopStart && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                UpdateLoopStartFromMouse(e.GetPosition(StudioTimelineView.TracksCanvasContainer).X);
                e.Handled = true;
            }
        }

        internal void LoopStartHandle_PreviewMouseUp(object sender, PointerReleasedEventArgs e)
        {
            if (!_isDraggingLoopStart) return;
            _isDraggingLoopStart = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        internal void LoopStartHandle_LostMouseCapture(object sender, PointerCaptureLostEventArgs e)
        {
            _isDraggingLoopStart = false;
        }

        internal void LoopBoundaryHandle_PreviewMouseDown(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _isDraggingLoopBoundary = true;
            e.Pointer.Capture(sender as IInputElement);
            UpdateLoopBoundaryFromMouse(e.GetPosition(StudioTimelineView.TracksCanvasContainer).X);
            e.Handled = true;
        }

        internal void LoopBoundaryHandle_PreviewMouseMove(object sender, PointerEventArgs e)
        {
            if (_isDraggingLoopBoundary && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                UpdateLoopBoundaryFromMouse(e.GetPosition(StudioTimelineView.TracksCanvasContainer).X);
                e.Handled = true;
            }
        }

        internal void LoopBoundaryHandle_PreviewMouseUp(object sender, PointerReleasedEventArgs e)
        {
            if (_isDraggingLoopBoundary)
            {
                _isDraggingLoopBoundary = false;
                e.Pointer.Capture(null);
                e.Handled = true;
            }
        }

        internal void LoopBoundaryHandle_LostMouseCapture(object sender, PointerCaptureLostEventArgs e)
        {
            _isDraggingLoopBoundary = false;
        }

        private void UpdateLoopStartFromMouse(double mouseX)
        {
            if (_model == null || StudioTimelineView.TracksCanvasContainer == null) return;
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0) return;

            double totalDur = _model.TotalDuration > 0 ? _model.TotalDuration : 3.0;
            double requested = Math.Clamp(mouseX / availableWidth, 0d, 1d) * totalDur;
            (double from, double to) = ClampPreviewLoop(
                requested,
                _model.ActiveLoopDuration > 0 ? _model.ActiveLoopDuration : totalDur,
                totalDur);

            _model.ActiveLoopStart = Math.Round(from, 3);
            _model.ActiveLoopDuration = Math.Round(to, 3);
            _model.IsPreviewLoopEnabled = true;
            SyncStandaloneRigLooping(true);
            UpdatePlayheadPosition();
        }

        private void UpdateLoopBoundaryFromMouse(double mouseX)
        {
            if (_model == null || StudioTimelineView.TracksCanvasContainer == null) return;
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0) return;

            double totalDur = _model.TotalDuration > 0 ? _model.TotalDuration : 3.0;
            double requested = Math.Clamp(mouseX / availableWidth, 0d, 1d) * totalDur;
            (double from, double to) = ClampPreviewLoop(_model.ActiveLoopStart, requested, totalDur);

            _model.ActiveLoopStart = Math.Round(from, 3);
            _model.ActiveLoopDuration = Math.Round(to, 3);
            _model.IsPreviewLoopEnabled = true;
            SyncStandaloneRigLooping(true);
            UpdatePlayheadPosition();
        }

        private bool _isTimelineDragging;

        internal void TimelineGrid_PreviewMouseDown(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _model == null || _model.TotalDuration <= 0 ||
                StudioTimelineView.TracksCanvasContainer == null) return;
            if (_isDraggingLoopStart || _isDraggingLoopBoundary) return;
            if (e.Source is Control fe &&
                (fe == StudioTimelineView.LoopStartHandle || fe == StudioTimelineView.LoopBoundaryHandle || fe == StudioTimelineView.LoopBoundaryCanvas ||
                 fe == StudioTimelineView.LoopStartLine || fe == StudioTimelineView.LoopBoundaryLine || fe == StudioTimelineView.LoopRangeBand)) return;
            double mouseX = e.GetPosition(StudioTimelineView.TracksCanvasContainer).X;
            double trackWidth = GetTimelineTrackWidth();
            if (trackWidth <= 0 || mouseX < 0 || mouseX > trackWidth) return;
            e.Pointer.Capture(sender as IInputElement);
            _isTimelineDragging = true;
            UpdateSeekFromTimeline(mouseX);
        }

        internal void TimelineGrid_PreviewMouseMove(object sender, PointerEventArgs e)
        {
            if (_isTimelineDragging && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                UpdateSeekFromTimeline(e.GetPosition(StudioTimelineView.TracksCanvasContainer).X);
            }
        }

        internal void TimelineGrid_PreviewMouseUp(object sender, PointerReleasedEventArgs e)
        {
            if (!_isTimelineDragging) return;
            _isTimelineDragging = false;
            e.Pointer.Capture(null);
        }

        internal void TimelineGrid_LostMouseCapture(object sender, PointerCaptureLostEventArgs e)
            => _isTimelineDragging = false;

        private void UpdateSeekFromTimeline(double mouseX)
        {
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0 || _model == null) return;

            double ratio = Math.Clamp(mouseX / availableWidth, 0.0, 1.0);
            double seekTime = ratio * _model.TotalDuration;

            SeekTimeline(seekTime);
        }

        private void StepPlayback(int frames)
        {
            if (_model == null || frames == 0) return;

            _vfxRenderer?.Pause();
            _model.IsPlaying = false;

            double newTime = PlaybackStepTarget(
                _model.CurrentTime,
                frames,
                _model.TotalDuration);
            SeekTimeline(newTime);
            UpdatePlayheadPosition();
        }

        private bool _isSeekingTimeline;

        /// <summary>
        /// Moves the timeline of the focused preview and its MAP Character clip. Background scene
        /// actors keep their own transport.
        /// </summary>
        private void SeekTimeline(double time)
        {
            if (_isSeekingTimeline) return;
            _isSeekingTimeline = true;
            try
            {
                _championMaterialLoopOffset = 0d;
                _model.CurrentTime = time;
                SyncMapCharacterClipTime(time);
                _vfxRenderer?.Seek(time);
                SynchronizeStudioTransport();
            }
            finally
            {
                _isSeekingTimeline = false;
            }
        }

        internal static double PlaybackStepTarget(double currentTime, int frames, double span)
        {
            const double frame = 1d / 60d;
            double target = Math.Max(0d, currentTime + frames * frame);
            return span > 0d && double.IsFinite(span)
                ? Math.Min(target, span)
                : target;
        }

        private void RunKeys_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // WASD over the viewport moves the camera (polled each frame); swallow the key so a
            // focused browser tree does not jump to items by letter.
            if (_cameraController?.IsNavigationKey(e.Key) == true)
            {
                e.Handled = true;
                return;
            }

            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            if (ShouldIgnoreRunHotkey(focused)) return;

            KeyModifiers modifiers = e.KeyModifiers;
            if ((modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) return;
            bool shift = (modifiers & KeyModifiers.Shift) != 0;

            bool handled = true;
            switch (e.Key)
            {
                case Key.Space:
                    TogglePlayback();
                    break;
                case Key.Left:
                    StepPlayback(shift ? -6 : -1);
                    break;
                case Key.Right:
                    StepPlayback(shift ? 6 : 1);
                    break;
                case Key.Home:
                    RestartPlayback();
                    break;
                case Key.F:
                    ResetCamera();
                    break;
                case Key.S when _model.IsRawSystemsMode && _model.SelectedEmitter != null:
                    ToggleEmitterSolo(_model.SelectedEmitter);
                    break;
                case Key.M when _model.IsRawSystemsMode && _model.SelectedEmitter != null:
                    ToggleEmitterMuted(_model.SelectedEmitter);
                    break;
                case Key.OemOpenBrackets:
                    SetPlaybackSpeed(PlaybackSpeedDetent(_model.Speed, -1));
                    break;
                case Key.OemCloseBrackets:
                    SetPlaybackSpeed(PlaybackSpeedDetent(_model.Speed, 1));
                    break;
                default:
                    handled = false;
                    break;
            }

            if (handled) e.Handled = true;
        }

        private static bool ShouldIgnoreRunHotkey(IInputElement focused)
            => focused is TextBox or ComboBox or Slider or Button or SelectingItemsControl or TreeView or MenuItem;

        private void RestartPlayback()
        {
            if (_model == null) return;
            bool wasPlaying = _model.IsPlaying;
            SeekTimeline(0d);
            if (wasPlaying) _vfxRenderer?.Play();
            UpdatePlayheadPosition();
        }

        internal void Ruler_PreviewMouseDown(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (StudioTimelineView.TracksCanvasContainer == null || _model == null) return;

            double mouseX = e.GetPosition(StudioTimelineView.TracksCanvasContainer).X;
            _rulerPressX = mouseX;
            _isRulerDragging = true;
            _isRulerCreatingLoop = false;
            e.Pointer.Capture(sender as IInputElement);
            e.Handled = true;
        }

        internal void Ruler_LostMouseCapture(object sender, PointerCaptureLostEventArgs e)
        {
            _isRulerDragging = false;
            _isRulerCreatingLoop = false;
        }

        internal void Ruler_PreviewMouseMove(object sender, PointerEventArgs e)
        {
            if (!_isRulerDragging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || StudioTimelineView.TracksCanvasContainer == null)
                return;

            double mouseX = e.GetPosition(StudioTimelineView.TracksCanvasContainer).X;
            if (!_isRulerCreatingLoop &&
                _model.IsPreviewLoopEnabled &&
                Math.Abs(mouseX - _rulerPressX) >= RulerLoopDragThreshold)
            {
                _isRulerCreatingLoop = true;
            }

            if (_isRulerCreatingLoop)
                UpdateLoopRangeFromRuler(_rulerPressX, mouseX);

            e.Handled = true;
        }

        internal void Ruler_PreviewMouseUp(object sender, PointerReleasedEventArgs e)
        {
            if (!_isRulerDragging || StudioTimelineView.TracksCanvasContainer == null) return;

            double mouseX = e.GetPosition(StudioTimelineView.TracksCanvasContainer).X;
            if (_isRulerCreatingLoop)
                UpdateLoopRangeFromRuler(_rulerPressX, mouseX);
            else
                UpdateSeekFromTimeline(mouseX);

            _isRulerDragging = false;
            _isRulerCreatingLoop = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        private double TimelineTimeFromX(double mouseX)
        {
            double availableWidth = GetTimelineTrackWidth();
            if (availableWidth <= 0 || _model == null) return 0d;

            double ratio = Math.Clamp(mouseX / availableWidth, 0d, 1d);
            return ratio * _model.TotalDuration;
        }

        private void UpdateLoopRangeFromRuler(double anchorX, double currentX)
        {
            if (_model == null) return;

            double totalDuration = Math.Max(PreviewLoopMinimumSpan, _model.TotalDuration);
            double from = Math.Min(TimelineTimeFromX(anchorX), TimelineTimeFromX(currentX));
            double to = Math.Max(TimelineTimeFromX(anchorX), TimelineTimeFromX(currentX));
            if (to - from < PreviewLoopMinimumSpan)
            {
                to = Math.Min(totalDuration, from + PreviewLoopMinimumSpan);
                if (to - from < PreviewLoopMinimumSpan)
                    from = Math.Max(0d, to - PreviewLoopMinimumSpan);
            }

            _model.ActiveLoopStart = Math.Round(from, 3);
            _model.ActiveLoopDuration = Math.Round(to, 3);
            _model.IsPreviewLoopEnabled = true;
            SyncStandaloneRigLooping(true);
            UpdatePlayheadPosition();
        }


        private static string GetBlendModeName(int blendMode) => VfxBlendModes.Describe(blendMode);

        private void SyncStandaloneRigLooping(bool enabled)
        {
            // Standalone Systems also use the rig lifecycle loop. Clips and Spells are
            // replayed by the common timeline loop and do not need a separate engine path.
            if (_model.IsRawSystemsMode && _vfxRenderer != null &&
                _vfxRenderer.RigSettings.IsLooping != enabled)
            {
                _vfxRenderer.RigSettings = _vfxRenderer.RigSettings with { IsLooping = enabled };
            }
        }

        private void SetPreviewLoopEnabled(bool enabled)
        {
            if (enabled)
            {
                double span = ResolveTimelineDuration(_model.TotalDuration);
                _model.ActiveLoopStart = 0d;
                _model.ActiveLoopDuration = span;
            }

            _model.IsPreviewLoopEnabled = enabled;
            SyncStandaloneRigLooping(enabled);

            UpdateTimelineTrackMetrics();
            UpdatePlayheadPosition();
        }

        private void ResetPreviewLoopRange(double duration)
        {
            double span = ResolveTimelineDuration(duration);
            _model.TotalDuration = span;
            _model.ActiveLoopStart = 0d;
            _model.ActiveLoopDuration = span;
        }

        private void UpdatePreviewLoopRangeForDuration(double duration)
        {
            double span = ResolveTimelineDuration(duration);
            _model.TotalDuration = span;
            if (!_model.IsPreviewLoopEnabled)
            {
                _model.ActiveLoopStart = 0d;
                _model.ActiveLoopDuration = span;
                return;
            }

            (double from, double to) = ClampPreviewLoop(
                _model.ActiveLoopStart,
                _model.ActiveLoopDuration > 0d ? _model.ActiveLoopDuration : span,
                span);
            _model.ActiveLoopStart = from;
            _model.ActiveLoopDuration = to;
        }
    }
}
