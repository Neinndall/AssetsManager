using System.Collections.Specialized;
using Avalonia;
using AssetsManager.Views;
using AssetsManager.Views.Controls;
using Xunit;

namespace AssetsManager.Tests.xUnit.Views
{
    public sealed class LogViewTests
    {
        [Theory]
        [InlineData(NotifyCollectionChangedAction.Add, 1, true, true)]
        [InlineData(NotifyCollectionChangedAction.Reset, 5, true, true)]
        [InlineData(NotifyCollectionChangedAction.Reset, 0, true, false)]
        [InlineData(NotifyCollectionChangedAction.Remove, 10, true, false)]
        [InlineData(NotifyCollectionChangedAction.Add, 1, false, false)]
        public void ShouldAutoScrollOnCollectionChangeRespectsActionCountAndVisibility(
            NotifyCollectionChangedAction action,
            int entryCount,
            bool isVisible,
            bool expected)
        {
            bool actual = LogView.ShouldAutoScrollOnCollectionChange(action, entryCount, isVisible);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ShouldScrollOnViewportOrExtentChangeTriggersOnlyOnVerticalLayoutChangeWhenPending()
        {
            Assert.True(LogView.ShouldScrollOnViewportOrExtentChange(true, true, new Vector(0, 18), default));
            Assert.True(LogView.ShouldScrollOnViewportOrExtentChange(true, true, default, new Vector(0, -10)));
            Assert.False(LogView.ShouldScrollOnViewportOrExtentChange(true, true, default, default));
            Assert.False(LogView.ShouldScrollOnViewportOrExtentChange(true, true, new Vector(20, 0), default));
            Assert.False(LogView.ShouldScrollOnViewportOrExtentChange(false, true, new Vector(0, 18), default));
            Assert.False(LogView.ShouldScrollOnViewportOrExtentChange(true, false, new Vector(0, 18), default));
        }

        [Theory]
        [InlineData(174, 135, 39)]
        [InlineData(120, 135, 0)]
        [InlineData(135, 135, 0)]
        public void ComputeBottomOffsetYClampsAtZero(double extentHeight, double viewportHeight, double expected)
        {
            Assert.Equal(expected, LogView.ComputeBottomOffsetY(extentHeight, viewportHeight));
        }

        [Fact]
        public void DraggingSplitterUpFromCollapsedExpandsLogsAndRemembersDraggedHeight()
        {
            var delta = MainWindow.ComputeLogDragDeltaState(isMinimized: true, currentHeight: 96);
            Assert.False(delta.IsMinimized);
            Assert.True(delta.ExpandedStateChanged);

            var completed = MainWindow.ComputeLogDragCompletedState(
                isMinimized: delta.IsMinimized,
                currentHeight: 240,
                lastExpandedHeight: 170);
            Assert.False(completed.IsMinimized);
            Assert.Null(completed.SnapRowHeight);
            Assert.Equal(240, completed.LastExpandedHeight);
            Assert.False(completed.ExpandedStateChanged);

            var toggled = MainWindow.ComputeLogToggleState(
                isMinimized: completed.IsMinimized,
                currentHeight: 240,
                lastExpandedHeight: completed.LastExpandedHeight);
            Assert.True(toggled.IsMinimized);
            Assert.Equal(36, toggled.RowHeight);
            Assert.Equal(240, toggled.LastExpandedHeight);
        }

        [Fact]
        public void DraggingSplitterDownToThresholdCollapsesAndPreservesPreviousExpandedHeight()
        {
            var delta = MainWindow.ComputeLogDragDeltaState(isMinimized: false, currentHeight: 40);
            Assert.True(delta.IsMinimized);
            Assert.True(delta.ExpandedStateChanged);

            var completed = MainWindow.ComputeLogDragCompletedState(
                isMinimized: delta.IsMinimized,
                currentHeight: 40,
                lastExpandedHeight: 240);
            Assert.True(completed.IsMinimized);
            Assert.Equal(36, completed.SnapRowHeight);
            Assert.Equal(240, completed.LastExpandedHeight);
            Assert.False(completed.ExpandedStateChanged);

            var reopened = MainWindow.ComputeLogToggleState(
                isMinimized: completed.IsMinimized,
                currentHeight: 36,
                lastExpandedHeight: completed.LastExpandedHeight);
            Assert.False(reopened.IsMinimized);
            Assert.Equal(240, reopened.RowHeight);
        }

        [Fact]
        public void DragCompletedExpandsWhenReleasedAboveThresholdWithoutPriorDelta()
        {
            var completed = MainWindow.ComputeLogDragCompletedState(
                isMinimized: true,
                currentHeight: 210,
                lastExpandedHeight: 170);
            Assert.False(completed.IsMinimized);
            Assert.Null(completed.SnapRowHeight);
            Assert.Equal(210, completed.LastExpandedHeight);
            Assert.True(completed.ExpandedStateChanged);
        }
    }
}
