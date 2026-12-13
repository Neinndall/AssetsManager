using System.Collections.Specialized;
using Avalonia;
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
    }
}
