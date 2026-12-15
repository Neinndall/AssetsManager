using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Prevents the Windows DWM/GDI white flash before WGL presents the first frame
    /// on dark opaque windows and dialogs (including re-show after Hide).
    /// </summary>
    internal static class Win32DarkWindowHelper
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int GCLP_HBRBACKGROUND = -10;
        private const uint WM_ERASEBKGND = 0x0014;
        private const uint WM_SHOWWINDOW = 0x0018;

        // #090C11 in Win32 COLORREF (0x00BBGGRR)
        private const uint DarkBackgroundColorRef = 0x00110C09;

        private static readonly ConditionalWeakTable<Window, object> HookedWindows = new();
        private static readonly object Sentinel = new();
        private static IntPtr _darkBackgroundBrush;
        private static bool _registered;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(uint colorRef);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
        private static extern IntPtr SetClassLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetClassLongW")]
        private static extern uint SetClassLong32(IntPtr hWnd, int nIndex, uint dwNewLong);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        public static void RegisterGlobalHook()
        {
            if (_registered || !OperatingSystem.IsWindows()) return;
            _registered = true;

            _darkBackgroundBrush = CreateSolidBrush(DarkBackgroundColorRef);
            if (_darkBackgroundBrush == IntPtr.Zero) return;

            TemplatedControl.TemplateAppliedEvent.AddClassHandler<Window>(OnWindowReady, handledEventsToo: true);
            Window.WindowOpenedEvent.AddClassHandler<Window>(OnWindowReady, handledEventsToo: true);
        }

        private static void OnWindowReady(Window window, EventArgs args)
        {
            if (window == null || _darkBackgroundBrush == IntPtr.Zero || IsTransparentWindow(window))
                return;

            var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
                return;

            if (HookedWindows.TryGetValue(window, out _))
                return;

            HookedWindows.Add(window, Sentinel);

            int darkMode = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            SetClassBackgroundBrush(hwnd, _darkBackgroundBrush);
            PaintDarkBackground(hwnd);

            Win32Properties.AddWndProcHookCallback(window, WndProcHook);
        }

        private static bool IsTransparentWindow(Window window)
        {
            if (window.Background is ISolidColorBrush solid && solid.Color.A == 0)
                return true;

            if (window.TransparencyLevelHint != null)
            {
                foreach (var hint in window.TransparencyLevelHint)
                {
                    if (hint == WindowTransparencyLevel.Transparent)
                        return true;
                }
            }

            return false;
        }

        private static IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_ERASEBKGND && wParam != IntPtr.Zero && _darkBackgroundBrush != IntPtr.Zero)
            {
                if (GetClientRect(hWnd, out var rect))
                {
                    FillRect(wParam, ref rect, _darkBackgroundBrush);
                    handled = true;
                    return new IntPtr(1);
                }
            }
            else if (msg == WM_SHOWWINDOW && wParam != IntPtr.Zero && _darkBackgroundBrush != IntPtr.Zero)
            {
                PaintDarkBackground(hWnd);
            }

            return IntPtr.Zero;
        }

        private static void PaintDarkBackground(IntPtr hWnd)
        {
            IntPtr hdc = GetDC(hWnd);
            if (hdc == IntPtr.Zero) return;

            try
            {
                if (GetClientRect(hWnd, out var rect))
                {
                    FillRect(hdc, ref rect, _darkBackgroundBrush);
                }
            }
            finally
            {
                ReleaseDC(hWnd, hdc);
            }
        }

        private static void SetClassBackgroundBrush(IntPtr hWnd, IntPtr brush)
        {
            if (IntPtr.Size == 8)
                SetClassLongPtr64(hWnd, GCLP_HBRBACKGROUND, brush);
            else
                SetClassLong32(hWnd, GCLP_HBRBACKGROUND, (uint)brush.ToInt32());
        }
    }
}
