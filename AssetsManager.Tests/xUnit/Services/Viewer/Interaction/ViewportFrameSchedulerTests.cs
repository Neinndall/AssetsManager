using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Avalonia.Threading;
using AssetsManager.Services.Viewer.Interaction;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Viewer.Interaction;

public sealed class ViewportFrameSchedulerTests
{
    [Fact]
    public void AnimationFrameLoopDrivesEveryCompositorTickAndStopsCleanly()
    {
        int draws = 0;
        var animationCallbacks = new Queue<Action<TimeSpan>>();
        var posted = new ConcurrentQueue<(Action Action, DispatcherPriority Priority)>();

        using var scheduler = new ViewportFrameScheduler(
            Dispatcher.UIThread,
            invalidate: () => draws++,
            requestAnimationFrame: cb =>
            {
                animationCallbacks.Enqueue(cb);
                return true;
            },
            post: (action, priority) =>
            {
                if (priority == DispatcherPriority.Background)
                    posted.Enqueue((action, priority));
            });

        scheduler.Start();
        Assert.Single(animationCallbacks);
        Assert.Single(posted);
        Assert.True(posted.TryDequeue(out var first));
        Assert.Equal(DispatcherPriority.Background, first.Priority);
        first.Action();
        Assert.Equal(1, draws);

        // Two distinct compositor ticks at 60Hz each produce one draw and re-arm the loop.
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(16.67));
        Assert.Single(animationCallbacks);
        Assert.Single(posted);
        Assert.True(posted.TryDequeue(out var second));
        second.Action();
        Assert.Equal(2, draws);

        // Duplicate compositor timestamp is coalesced without scheduling an extra draw.
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(16.67));
        Assert.Single(animationCallbacks);
        Assert.Empty(posted);

        // Stopping prevents an in-flight compositor callback from re-arming or drawing.
        scheduler.Stop();
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(33.33));
        Assert.Empty(animationCallbacks);
        Assert.Empty(posted);
        Assert.Equal(2, draws);
    }

    [Fact]
    public void StopAndRestartBeforeInFlightAnimationFrameDoesNotDuplicateCallbacks()
    {
        int draws = 0;
        var animationCallbacks = new Queue<Action<TimeSpan>>();
        var posted = new ConcurrentQueue<Action>();

        using var scheduler = new ViewportFrameScheduler(
            Dispatcher.UIThread,
            invalidate: () => draws++,
            requestAnimationFrame: cb =>
            {
                animationCallbacks.Enqueue(cb);
                return true;
            },
            post: (action, priority) =>
            {
                if (priority == DispatcherPriority.Background)
                    posted.Enqueue(action);
            });

        scheduler.Start();
        Assert.Single(animationCallbacks);
        Assert.True(posted.TryDequeue(out var first));
        first();
        Assert.Equal(1, draws);

        scheduler.Stop();
        scheduler.Start();
        // Still only one animation-frame callback registered because the previous one is still pending.
        Assert.Single(animationCallbacks);
        Assert.True(posted.TryDequeue(out var second));
        second();
        Assert.Equal(2, draws);

        // Firing the pending callback continues the single loop cleanly.
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(16.67));
        Assert.Single(animationCallbacks);
        Assert.True(posted.TryDequeue(out var third));
        third();
        Assert.Equal(3, draws);
    }

    [Fact]
    public void PendingDrawCoalescesOverlappingCompositorTicksWithoutDroppingLoop()
    {
        int draws = 0;
        var animationCallbacks = new Queue<Action<TimeSpan>>();
        var posted = new ConcurrentQueue<Action>();

        using var scheduler = new ViewportFrameScheduler(
            Dispatcher.UIThread,
            invalidate: () => draws++,
            requestAnimationFrame: cb =>
            {
                animationCallbacks.Enqueue(cb);
                return true;
            },
            post: (action, priority) =>
            {
                if (priority == DispatcherPriority.Background)
                    posted.Enqueue(action);
            });

        scheduler.Start();
        // Leave the initial draw unexecuted while two compositor ticks arrive.
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(16.67));
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(33.33));

        Assert.Single(animationCallbacks);
        Assert.Single(posted);

        Assert.True(posted.TryDequeue(out var first));
        first();
        Assert.Equal(1, draws);

        // Next compositor tick resumes drawing immediately once the pending draw completes.
        animationCallbacks.Dequeue()(TimeSpan.FromMilliseconds(50.0));
        Assert.Single(posted);
        Assert.True(posted.TryDequeue(out var second));
        second();
        Assert.Equal(2, draws);
    }
}
