using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class StudioTimelineControl : UserControl
    {
        internal StudioControl Owner { get; set; }

        public StudioTimelineControl()
        {
            InitializeComponent();
            TimelineRulerGrid.AddHandler(InputElement.PointerPressedEvent, Ruler_PointerPressed, RoutingStrategies.Tunnel);
            TimelineRulerGrid.AddHandler(InputElement.PointerMovedEvent, Ruler_PointerMoved, RoutingStrategies.Tunnel);
            TimelineRulerGrid.AddHandler(InputElement.PointerReleasedEvent, Ruler_PointerReleased, RoutingStrategies.Tunnel);
            TimelineRulerGrid.PointerCaptureLost += Ruler_PointerCaptureLost;

            TimelineInteractiveGrid.AddHandler(InputElement.PointerPressedEvent, TimelineGrid_PointerPressed, RoutingStrategies.Tunnel);
            TimelineInteractiveGrid.AddHandler(InputElement.PointerMovedEvent, TimelineGrid_PointerMoved, RoutingStrategies.Tunnel);
            TimelineInteractiveGrid.AddHandler(InputElement.PointerReleasedEvent, TimelineGrid_PointerReleased, RoutingStrategies.Tunnel);
            TimelineInteractiveGrid.PointerCaptureLost += TimelineGrid_PointerCaptureLost;

            LoopStartHandle.AddHandler(InputElement.PointerPressedEvent, LoopStartHandle_PointerPressed, RoutingStrategies.Tunnel);
            LoopStartHandle.AddHandler(InputElement.PointerMovedEvent, LoopStartHandle_PointerMoved, RoutingStrategies.Tunnel);
            LoopStartHandle.AddHandler(InputElement.PointerReleasedEvent, LoopStartHandle_PointerReleased, RoutingStrategies.Tunnel);
            LoopStartHandle.PointerCaptureLost += LoopStartHandle_PointerCaptureLost;

            LoopBoundaryHandle.AddHandler(InputElement.PointerPressedEvent, LoopBoundaryHandle_PointerPressed, RoutingStrategies.Tunnel);
            LoopBoundaryHandle.AddHandler(InputElement.PointerMovedEvent, LoopBoundaryHandle_PointerMoved, RoutingStrategies.Tunnel);
            LoopBoundaryHandle.AddHandler(InputElement.PointerReleasedEvent, LoopBoundaryHandle_PointerReleased, RoutingStrategies.Tunnel);
            LoopBoundaryHandle.PointerCaptureLost += LoopBoundaryHandle_PointerCaptureLost;
        }

        private void ChancePinButton_Click(object sender, RoutedEventArgs e) => Owner?.ChancePinButton_Click(sender, e);
        private void ChancePinPopup_Closed(object sender, EventArgs e) => Owner?.ChancePinPopup_Closed(sender, e);
        private void ChancePinSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => Owner?.ChancePinSlider_ValueChanged(sender, e);
        private void ChancePinToggle_Click(object sender, RoutedEventArgs e) => Owner?.ChancePinToggle_Click(sender, e);
        private void ClearEmitterFilter_Click(object sender, RoutedEventArgs e) => Owner?.ClearEmitterFilter_Click(sender, e);
        private void EmitterFilter_TextChanged(object sender, TextChangedEventArgs e) => Owner?.EmitterFilter_TextChanged(sender, e);
        private void EmitterLane_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.EmitterLane_MouseLeftButtonDown(sender, e);
        private void EmitterMute_Click(object sender, RoutedEventArgs e) => Owner?.EmitterMute_Click(sender, e);
        private void EmitterSolo_Click(object sender, RoutedEventArgs e) => Owner?.EmitterSolo_Click(sender, e);
        private void LoopBoundaryHandle_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.LoopBoundaryHandle_PreviewMouseDown(sender, e);
        private void LoopBoundaryHandle_PointerMoved(object sender, PointerEventArgs e) => Owner?.LoopBoundaryHandle_PreviewMouseMove(sender, e);
        private void LoopBoundaryHandle_PointerReleased(object sender, PointerReleasedEventArgs e) => Owner?.LoopBoundaryHandle_PreviewMouseUp(sender, e);
        private void LoopBoundaryHandle_PointerCaptureLost(object sender, PointerCaptureLostEventArgs e) => Owner?.LoopBoundaryHandle_LostMouseCapture(sender, e);
        private void LoopStartHandle_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.LoopStartHandle_PreviewMouseDown(sender, e);
        private void LoopStartHandle_PointerMoved(object sender, PointerEventArgs e) => Owner?.LoopStartHandle_PreviewMouseMove(sender, e);
        private void LoopStartHandle_PointerReleased(object sender, PointerReleasedEventArgs e) => Owner?.LoopStartHandle_PreviewMouseUp(sender, e);
        private void LoopStartHandle_PointerCaptureLost(object sender, PointerCaptureLostEventArgs e) => Owner?.LoopStartHandle_LostMouseCapture(sender, e);
        private void PlayPauseToggle_Click(object sender, RoutedEventArgs e) => Owner?.PlayPauseToggle_Click(sender, e);
        private void Ruler_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.Ruler_PreviewMouseDown(sender, e);
        private void Ruler_PointerMoved(object sender, PointerEventArgs e) => Owner?.Ruler_PreviewMouseMove(sender, e);
        private void Ruler_PointerReleased(object sender, PointerReleasedEventArgs e) => Owner?.Ruler_PreviewMouseUp(sender, e);
        private void Ruler_PointerCaptureLost(object sender, PointerCaptureLostEventArgs e) => Owner?.Ruler_LostMouseCapture(sender, e);
        private void Speed_SelectionChanged(object sender, SelectionChangedEventArgs e) => Owner?.Speed_SelectionChanged(sender, e);
        private void StepBack_Click(object sender, RoutedEventArgs e) => Owner?.StepBack_Click(sender, e);
        private void StepForward_Click(object sender, RoutedEventArgs e) => Owner?.StepForward_Click(sender, e);
        private void TimeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => Owner?.TimeSlider_ValueChanged(sender, e);
        private void TimelineGrid_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.TimelineGrid_PreviewMouseDown(sender, e);
        private void TimelineGrid_PointerMoved(object sender, PointerEventArgs e) => Owner?.TimelineGrid_PreviewMouseMove(sender, e);
        private void TimelineGrid_PointerReleased(object sender, PointerReleasedEventArgs e) => Owner?.TimelineGrid_PreviewMouseUp(sender, e);
        private void TimelineGrid_PointerCaptureLost(object sender, PointerCaptureLostEventArgs e) => Owner?.TimelineGrid_LostMouseCapture(sender, e);
        private void TimelineLoopToggleButton_Click(object sender, RoutedEventArgs e) => Owner?.TimelineLoopToggleButton_Click(sender, e);
        private void TimelineOptionsButton_Click(object sender, RoutedEventArgs e) => Owner?.TimelineOptionsButton_Click(sender, e);
        private void TimelineOptionsPopup_Closed(object sender, EventArgs e) => Owner?.TimelineOptionsPopup_Closed(sender, e);
        private void ToggleMuteAll_Click(object sender, RoutedEventArgs e) => Owner?.ToggleMuteAll_Click(sender, e);
        private void ToggleSoloAll_Click(object sender, RoutedEventArgs e) => Owner?.ToggleSoloAll_Click(sender, e);
        private void TracksCanvasContainer_SizeChanged(object sender, SizeChangedEventArgs e) => Owner?.TracksCanvasContainer_SizeChanged(sender, e);
    }
}
