using System;
using System.Threading;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Controls.Viewer;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Viewer;
using Xunit;
using Point3D = AssetsManager.Utils.Viewport.Point3D;
using Vector3D = AssetsManager.Utils.Viewport.Vector3D;

namespace AssetsManager.Tests.xUnit.Services.Viewer.Interaction;

public sealed class StudioControlsP501cTests
{
    [Fact]
    public void OrbitPerspectiveWheelZoomKeepsTargetPivotFixedAndClampsAtMinimumDistance()
    {
        var startPosition = new Point3D(0d, 100d, 300d);
        var startLook = new Vector3D(0d, -20d, -300d);
        Point3D originalTarget = startPosition + startLook;

        // Zoom in with default unbounded Orbit settings (min=0, max=Infinity).
        var (zoomedInPos, zoomedInLook) = CameraNavigation.DollyPerspective(
            startPosition,
            startLook,
            delta: 1,
            speedMultiplier: 1.0,
            minDistance: 0d,
            maxDistance: double.PositiveInfinity);

        Point3D zoomedInTarget = zoomedInPos + zoomedInLook;
        Assert.Equal(originalTarget.X, zoomedInTarget.X, 6);
        Assert.Equal(originalTarget.Y, zoomedInTarget.Y, 6);
        Assert.Equal(originalTarget.Z, zoomedInTarget.Z, 6);
        Assert.True(zoomedInLook.Length < startLook.Length);

        // Repeated zoom-in never crosses past the held target and clamps at DefaultOrbitMinDistance.
        Point3D pos = zoomedInPos;
        Vector3D look = zoomedInLook;
        for (int i = 0; i < 60; i++)
            (pos, look) = CameraNavigation.DollyPerspective(pos, look, delta: 1, speedMultiplier: 5.0, minDistance: 0d, maxDistance: double.PositiveInfinity);

        Point3D clampedTarget = pos + look;
        Assert.Equal(originalTarget.X, clampedTarget.X, 5);
        Assert.Equal(originalTarget.Y, clampedTarget.Y, 5);
        Assert.Equal(originalTarget.Z, clampedTarget.Z, 5);
        Assert.Equal(CameraNavigation.DefaultOrbitMinDistance, look.Length, 5);

        // Zooming back out preserves the same target pivot.
        var (zoomedOutPos, zoomedOutLook) = CameraNavigation.DollyPerspective(
            pos, look, delta: -1, speedMultiplier: 1.0, minDistance: 0d, maxDistance: double.PositiveInfinity);
        Point3D zoomedOutTarget = zoomedOutPos + zoomedOutLook;
        Assert.Equal(originalTarget.X, zoomedOutTarget.X, 5);
        Assert.Equal(originalTarget.Y, zoomedOutTarget.Y, 5);
        Assert.Equal(originalTarget.Z, zoomedOutTarget.Z, 5);
        Assert.True(zoomedOutLook.Length > look.Length);
    }

    [Fact]
    public void BoundedPerspectiveWheelZoomRespectsExplicitMinAndMaxDistance()
    {
        var startPos = new Point3D(0d, 100d, 500d);
        var startLook = new Vector3D(0d, 0d, -500d);

        var (minPos, minLook) = CameraNavigation.DollyPerspective(
            startPos, startLook, delta: 1, speedMultiplier: 10.0, minDistance: 250d, maxDistance: 600d);
        Assert.Equal(250d, minLook.Length, 5);
        Assert.Equal(0d, (minPos + minLook).Z, 5);

        var (maxPos, maxLook) = CameraNavigation.DollyPerspective(
            startPos, startLook, delta: -1, speedMultiplier: 10.0, minDistance: 250d, maxDistance: 600d);
        Assert.Equal(600d, maxLook.Length, 5);
        Assert.Equal(0d, (maxPos + maxLook).Z, 5);
    }

    [Fact]
    public void SharedCancellationCancelsWithoutDisposingActiveLeasesAndDisposesOnLastRelease()
    {
        var shared = new BrowseProjectControl.SharedCancellation();
        IDisposable lease1 = shared.Acquire(out CancellationToken token1);
        IDisposable lease2 = shared.Acquire(out CancellationToken token2);

        Assert.False(token1.IsCancellationRequested);
        Assert.False(shared.IsDisposed);

        shared.Cancel();
        Assert.True(token1.IsCancellationRequested);
        Assert.True(token2.IsCancellationRequested);
        Assert.False(shared.IsDisposed);

        // Acquiring after cancel returns an already-cancelled token safely.
        using (IDisposable lateLease = shared.Acquire(out CancellationToken lateToken))
            Assert.True(lateToken.IsCancellationRequested);

        lease1.Dispose();
        Assert.False(shared.IsDisposed);

        lease2.Dispose();
        Assert.True(shared.IsDisposed);
    }

    [Fact]
    public void SharedCancellationWithNoActiveLeasesDisposesImmediatelyOnCancel()
    {
        var shared = new BrowseProjectControl.SharedCancellation();
        Assert.False(shared.IsDisposed);
        shared.Cancel();
        Assert.True(shared.IsDisposed);
    }
}
