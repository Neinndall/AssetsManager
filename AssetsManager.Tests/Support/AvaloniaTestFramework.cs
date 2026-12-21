using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("AssetsManager.Tests.Support.AvaloniaTestFramework", "AssetsManager.Tests")]

namespace AssetsManager.Tests.Support
{
    public sealed class AvaloniaTestFramework : XunitTestFramework
    {
        private static readonly Lazy<Task> Startup = new(StartDispatcher);

        public AvaloniaTestFramework(IMessageSink messageSink) : base(messageSink)
        {
            Startup.Value.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }

        private static Task StartDispatcher()
        {
            // xUnit workers can await UI updates, so the dispatcher needs its own running message loop.
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    AvaloniaTestBitmapHelpers.ConfigureAvalonia();
                    Dispatcher.UIThread.Post(() => ready.SetResult());
                    Dispatcher.UIThread.MainLoop(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    if (!ready.TrySetException(ex)) throw;
                }
            }) { IsBackground = true, Name = "Avalonia test UI" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return ready.Task;
        }
    }
}
