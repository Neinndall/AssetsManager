using System;
using Avalonia.Threading;

namespace AssetsManager.Services.Viewer.Interaction
{
    /// <summary>Requests viewport frames on the UI thread while visible, pausing cleanly when hidden or disposed.</summary>
    internal sealed class ViewportFrameScheduler : IDisposable
    {
        private readonly Action _invalidate;
        private readonly DispatcherTimer _timer;
        private bool _running;
        private bool _disposed;

        internal ViewportFrameScheduler(Dispatcher dispatcher, Action invalidate)
            : this(invalidate)
        {
        }

        internal ViewportFrameScheduler(Action invalidate)
        {
            _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Background, OnTick);
        }

        internal void Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running) return;
            _running = true;
            _timer.Start();
            _invalidate();
        }

        internal void Stop()
        {
            if (_disposed) return;
            _running = false;
            _timer.Stop();
        }

        internal void RequestFrame(TimeSpan renderingTime)
        {
            if (_running && !_disposed) _invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_running && !_disposed) _invalidate();
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
        }
    }
}
