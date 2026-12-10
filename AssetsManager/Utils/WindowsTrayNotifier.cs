using System;
using System.IO;
using System.Runtime.InteropServices;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Displays native Windows tray balloon/toast notifications via Shell_NotifyIconW
    /// without external dependencies or colliding with Avalonia's TrayIcon HWND.
    /// </summary>
    internal sealed class WindowsTrayNotifier : IDisposable
    {
        public const uint WM_TRAY_BALLOON = 0x8041; // WM_APP + 0x41
        public const int NIN_BALLOONHIDE = 0x0403;
        public const int NIN_BALLOONTIMEOUT = 0x0404;
        public const int NIN_BALLOONUSERCLICK = 0x0405;

        private const uint NIM_ADD = 0x00000000;
        private const uint NIM_MODIFY = 0x00000001;
        private const uint NIM_DELETE = 0x00000002;
        private const uint NIF_MESSAGE = 0x00000001;
        private const uint NIF_ICON = 0x00000002;
        private const uint NIF_TIP = 0x00000004;
        private const uint NIF_INFO = 0x00000010;
        private const uint NIIF_INFO = 0x00000001;
        private const uint NIIF_USER = 0x00000004;
        private const uint NotifyIconId = 0x414D;

        private IntPtr _ownerHwnd;
        private IntPtr _appIconHandle;
        private bool _iconAdded;
        private bool _disposed;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATAW
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ExtractAssociatedIconW(IntPtr hInst, string lpIconPath, ref ushort lpiIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public void ShowBalloon(IntPtr ownerHwnd, string title, string message)
        {
            if (_disposed || ownerHwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(message))
                return;

            _ownerHwnd = ownerHwnd;
            EnsureAppIcon();

            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = ownerHwnd,
                uID = NotifyIconId,
                uFlags = NIF_MESSAGE | NIF_TIP | NIF_INFO | (_appIconHandle != IntPtr.Zero ? NIF_ICON : 0u),
                uCallbackMessage = WM_TRAY_BALLOON,
                hIcon = _appIconHandle,
                hBalloonIcon = _appIconHandle,
                szTip = "AssetsManager",
                szInfoTitle = Truncate(string.IsNullOrWhiteSpace(title) ? "AssetsManager" : title, 63),
                szInfo = Truncate(message, 255),
                dwInfoFlags = _appIconHandle != IntPtr.Zero ? NIIF_USER : NIIF_INFO
            };

            if (!_iconAdded)
            {
                _iconAdded = Shell_NotifyIconW(NIM_ADD, ref data);
            }
            else
            {
                Shell_NotifyIconW(NIM_MODIFY, ref data);
            }
        }

        public void Remove()
        {
            if (!_iconAdded || _ownerHwnd == IntPtr.Zero) return;

            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _ownerHwnd,
                uID = NotifyIconId
            };
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _iconAdded = false;
        }

        private void EnsureAppIcon()
        {
            if (_appIconHandle != IntPtr.Zero) return;
            try
            {
                string exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    ushort index = 0;
                    _appIconHandle = ExtractAssociatedIconW(IntPtr.Zero, exePath, ref index);
                }
            }
            catch
            {
                _appIconHandle = IntPtr.Zero;
            }
        }

        private static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : text.Substring(0, maxLength - 1) + "…";

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Remove();
            if (_appIconHandle != IntPtr.Zero)
            {
                DestroyIcon(_appIconHandle);
                _appIconHandle = IntPtr.Zero;
            }
        }
    }
}
