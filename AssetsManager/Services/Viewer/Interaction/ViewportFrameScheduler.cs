using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Threading;

namespace AssetsManager.Services.Viewer.Interaction
{
    /// <summary>
    /// Requests viewport frames on the UI thread after queued input, promoting overdue frames so
    /// sustained mouse or keyboard input cannot starve rendering, and avoiding extra timer waits
    /// after heavy frames.
    /// </summary>
    internal sealed class ViewportFrameScheduler : IDisposable
    {
        private static readonly TimeSpan TargetFrameInterval = TimeSpan.FromMilliseconds(16);
        private static readonly TimeSpan MaximumInputDeferral = TimeSpan.FromMilliseconds(8);

        private readonly Dispatcher _dispatcher;
        private readonly Action _invalidate;
        private readonly Action _drawBackground;
        private readonly Action _promoteOverdue;
        private readonly Timer _paceTimer;
        private readonly Timer _deadlineTimer;
        private long _requestStarted;
        private int _pending;
        private int _promotionQueued;
        private volatile bool _running;
        private volatile bool _disposed;

        internal ViewportFrameScheduler(Dispatcher dispatcher, Action invalidate)
        {
            _dispatcher = dispatcher ?? Dispatcher.UIThread;
            _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
            _drawBackground = DrawFromBackground;
            _promoteOverdue = PromoteOverdueFrame;
            _paceTimer = new Timer(_ => OnPaceElapsed(), null, Timeout.Infinite, Timeout.Infinite);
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
            ScheduleNextFrame();
        }

        internal void Stop()
        {
            if (_disposed) return;
            _running = false;
            _paceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _deadlineTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Interlocked.Exchange(ref _pending, 0);
            Interlocked.Exchange(ref _promotionQueued, 0);
        }

        internal void RequestFrame(TimeSpan renderingTime)
        {
            if (_running && !_disposed)
                ScheduleNextFrame();
        }

        private void OnPaceElapsed()
        {
            if (_running && !_disposed)
                ScheduleNextFrame();
        }

        private void ScheduleNextFrame()
        {
            if (!_running || _disposed) return;
            if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0) return;

            Volatile.Write(ref _requestStarted, Stopwatch.GetTimestamp());
            try
            {
                _dispatcher.Post(_drawBackground, DispatcherPriority.Background);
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
                _dispatcher.Post(_promoteOverdue, DispatcherPriority.Render);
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
            long now = Stopwatch.GetTimestamp();
            _invalidate();

            if (_running && !_disposed)
            {
                double elapsedMs = Stopwatch.GetElapsedTime(now).TotalMilliseconds;
                int delayMs = Math.Max(1, (int)Math.Ceiling(TargetFrameInterval.TotalMilliseconds - elapsedMs));
                _paceTimer.Change(delayMs, Timeout.Infinite);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            _paceTimer.Dispose();
            _deadlineTimer.Dispose();
        }
    }
}
