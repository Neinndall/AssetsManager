using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using AssetsManager.Views.Dialogs;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Coordinates non-activating Luxury Obsidian desktop toast notifications
    /// when the application is minimized to the system tray.
    /// </summary>
    internal sealed class WindowsTrayNotifier : IDisposable
    {
        private const int SW_RESTORE = 9;
        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;
        private const uint SND_ALIAS = 0x00010000;
        private const uint SND_FILENAME = 0x00020000;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool PlaySoundW(string pszSound, IntPtr hmod, uint fdwSound);

        private TrayToastWindow _activeToast;
        private bool _disposed;

        public event Action ToastClicked;

        public void ShowToast(string title, string message)
        {
            if (_disposed || string.IsNullOrWhiteSpace(message))
                return;

            Dismiss();

            var toast = new TrayToastWindow(title, message, () =>
            {
                if (!_disposed)
                    ToastClicked?.Invoke();
            });
            toast.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeToast, toast))
                    _activeToast = null;
            };

            _activeToast = toast;
            toast.Show();
            PlayNotificationSound();
        }

        private static void PlayNotificationSound()
        {
            try
            {
                string wavPath = Registry.GetValue(
                    @"HKEY_CURRENT_USER\AppEvents\Schemes\Apps\.Default\Notification.Default\.Current",
                    string.Empty,
                    null) as string;

                if (!string.IsNullOrWhiteSpace(wavPath))
                {
                    wavPath = Environment.ExpandEnvironmentVariables(wavPath);
                }
                else
                {
                    wavPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Notify System Generic.wav");
                }

                if (File.Exists(wavPath))
                {
                    PlaySoundW(wavPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
                    return;
                }

                PlaySoundW("SystemNotification", IntPtr.Zero, SND_ALIAS | SND_ASYNC | SND_NODEFAULT);
            }
            catch { }
        }

        public void Dismiss()
        {
            if (_activeToast == null) return;
            var previous = _activeToast;
            _activeToast = null;
            try { previous.Close(); } catch { }
        }

        public static void BringToForeground(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            ShowWindow(hWnd, SW_RESTORE);
            SetForegroundWindow(hWnd);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Dismiss();
        }
    }
}
