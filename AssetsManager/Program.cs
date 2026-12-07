using Avalonia;
using System;

namespace AssetsManager
{
    internal sealed class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .With(new Win32PlatformOptions
                {
                    // Prefer Desktop OpenGL (WGL) so 3D Studio & SKN Diff shaders (#version 330+) run natively.
                    RenderingMode = new[] { Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software },
                    // RedirectionSurface presents the first frame synchronously with DWM,
                    // avoiding the Windows 11 empty-outline flash before content appears.
                    CompositionMode = new[] { Win32CompositionMode.RedirectionSurface }
                })
                .WithInterFont()
                .LogToTrace();
    }
}
