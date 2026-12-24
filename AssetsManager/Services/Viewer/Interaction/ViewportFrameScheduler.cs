using System;
using System.Diagnostics;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AssetsManager.Services.Viewer.Interaction
{
    /// <summary>
    /// Requests viewport frames on the UI thread in sync with the host TopLevel's compositor
    /// animation frames, deferring draws behind queued input while promoting overdue frames so
    /// sustained mouse or keyboard input cannot starve rendering.
    /// </summary>
    internal sealed class ViewportFrameScheduler : IDisposable
    {
        private static readonly TimeSpan FallbackFrameInterval = TimeSpan.FromMilliseconds(16);
        private static readonly TimeSpan MaximumInputDeferral = TimeSpan.FromMilliseconds(8);

        private readonly Dispatcher _dispatcher;
        private readonly Action<Action, DispatcherPriority> _post;
        private readonly Action _invalidate;
        private readonly Func<Action<TimeSpan>, bool> _requestAnimationFrame;
        private readonly Action<TimeSpan> _onAnimationFrame;
        private readonly Action _drawBackground;
        private readonly Action _promoteOverdue;
        private readonly Action _retryAttach;
        private readonly Timer _fallbackTimer;
        private readonly Timer _deadlineTimer;
        private TimeSpan? _lastRenderingTime;
        private long _requestStarted;
        private int _animationFramePending;
        private int _pending;
        private int _promotionQueued;
        private volatile bool _running;
        private volatile bool _disposed;

        internal ViewportFrameScheduler(Visual host, Action invalidate)
            : this(
                Dispatcher.UIThread,
                invalidate,
                CreateTopLevelFrameRequester(host))
        {
        }

        internal ViewportFrameScheduler(
            Dispatcher dispatcher,
            Action invalidate,
            Func<Action<TimeSpan>, bool> requestAnimationFrame = null,
            Action<Action, DispatcherPriority> post = null)
        {
            _dispatcher = dispatcher ?? Dispatcher.UIThread;
            _post = post ?? ((action, priority) => _dispatcher.Post(action, priority));
            _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
            _requestAnimationFrame = requestAnimationFrame;
            _onAnimationFrame = OnAnimationFrame;
            _drawBackground = DrawFromBackground;
            _promoteOverdue = PromoteOverdueFrame;
            _retryAttach = RetryAttachOnUiThread;
            _fallbackTimer = new Timer(_ => OnFallbackElapsed(), null, Timeout.Infinite, Timeout.Infinite);
            _deadlineTimer = new Timer(_ => QueuePromotion(), null, Timeout.Infinite, Timeout.Infinite);
        }

        internal ViewportFrameScheduler(Action invalidate)
            : this(Dispatcher.UIThread, invalidate)
        {
        }

        internal void Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running) return;
            _running = true;
            RequestFrame(TimeSpan.Zero);
            ScheduleNextAnimationFrame();
        }

        internal void Stop()
        {
            if (_disposed) return;
            _running = false;
            _fallbackTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _deadlineTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Interlocked.Exchange(ref _pending, 0);
            Interlocked.Exchange(ref _promotionQueued, 0);
            _lastRenderingTime = null;
        }

        internal void RequestFrame(TimeSpan renderingTime)
        {
            if (!_running || _disposed || _lastRenderingTime == renderingTime) return;
            _lastRenderingTime = renderingTime;
            ScheduleDraw();
        }

        private static Func<Action<TimeSpan>, bool> CreateTopLevelFrameRequester(Visual host)
        {
            ArgumentNullException.ThrowIfNull(host);
            return callback =>
            {
                TopLevel topLevel = TopLevel.GetTopLevel(host);
                if (topLevel == null) return false;
                topLevel.RequestAnimationFrame(callback);
                return true;
            };
        }

        private void ScheduleNextAnimationFrame()
        {
            if (!_running || _disposed) return;
            if (_requestAnimationFrame != null)
            {
                if (Interlocked.CompareExchange(ref _animationFramePending, 1, 0) != 0)
                    return;

                bool scheduled = false;
                try
                {
                    scheduled = _requestAnimationFrame(_onAnimationFrame);
                }
                catch
                {
                    scheduled = false;
                }

                if (scheduled)
                {
                    _fallbackTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    return;
                }

                Interlocked.Exchange(ref _animationFramePending, 0);
            }

            // Control is not attached to a TopLevel yet; retry until compositor VSync is available.
            if (_running && !_disposed)
                _fallbackTimer.Change(FallbackFrameInterval, Timeout.InfiniteTimeSpan);
        }

        private void OnAnimationFrame(TimeSpan renderingTime)
        {
            Interlocked.Exchange(ref _animationFramePending, 0);
            if (!_running || _disposed) return;

            ScheduleNextAnimationFrame();
            RequestFrame(renderingTime);
        }

        private void OnFallbackElapsed()
        {
            if (!_running || _disposed) return;
            try
            {
                _post(_retryAttach, DispatcherPriority.Background);
            }
            catch
            {
            }
        }

        private void RetryAttachOnUiThread()
        {
            if (!_running || _disposed) return;
            ScheduleNextAnimationFrame();
            if (Volatile.Read(ref _animationFramePending) == 0)
                ScheduleDraw();
        }

        private void ScheduleDraw()
        {
            if (!_running || _disposed) return;
            if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0) return;

            Volatile.Write(ref _requestStarted, Stopwatch.GetTimestamp());
            try
            {
                _post(_drawBackground, DispatcherPriority.Background);
                if (!_disposed && _running)
                    _deadlineTimer.Change(MaximumInputDeferral, Timeout.InfiniteTimeSpan);
            }
            catch
            {
                Interlocked.Exchange(ref _pending, 0);
            }
        }

        private void QueuePromotion()
        {
            if (!_running || _disposed || Volatile.Read(ref _pending) == 0) return;
            if (Interlocked.Exchange(ref _promotionQueued, 1) != 0) return;

            try
            {
                _post(_promoteOverdue, DispatcherPriority.Render);
            }
            catch
            {
                Interlocked.Exchange(ref _promotionQueued, 0);
            }
        }

        private void PromoteOverdueFrame()
        {
            Interlocked.Exchange(ref _promotionQueued, 0);
            if (!_running || _disposed || Volatile.Read(ref _pending) == 0) return;

            TimeSpan elapsed = Stopwatch.GetElapsedTime(Volatile.Read(ref _requestStarted));
            if (elapsed >= MaximumInputDeferral)
            {
                ExecuteDraw();
            }
            else if (!_disposed && _running)
            {
                int remainingMs = Math.Max(1, (int)Math.Ceiling((MaximumInputDeferral - elapsed).TotalMilliseconds));
                _deadlineTimer.Change(remainingMs, Timeout.Infinite);
            }
        }

        private void DrawFromBackground()
        {
            if (!_running || _disposed || Volatile.Read(ref _pending) == 0) return;
            ExecuteDraw();
        }

        private void ExecuteDraw()
        {
            if (Interlocked.Exchange(ref _pending, 0) == 0) return;
            if (!_running || _disposed) return;

            _deadlineTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _invalidate();
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            _fallbackTimer.Dispose();
            _deadlineTimer.Dispose();
        }
    }
}
