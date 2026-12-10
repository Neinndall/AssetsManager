using Microsoft.Extensions.DependencyInjection;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AssetsManager.Views.Dialogs
{
    public partial class TrayToastWindow : Window
    {
        private readonly Action _onActivated;
        private readonly DispatcherTimer _autoCloseTimer;
        private bool _activated;

        public TrayToastWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public TrayToastWindow(string title, string message, Action onActivated)
        {
            InitializeComponent();

            _onActivated = onActivated;
            TxtTitle.Text = string.IsNullOrWhiteSpace(title) ? "AssetsManager" : title;
            TxtMessage.Text = message ?? string.Empty;

            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _autoCloseTimer.Tick += (_, _) =>
            {
                _autoCloseTimer.Stop();
                Close();
            };

            Opened += TrayToastWindow_Opened;
            Closed += (_, _) => _autoCloseTimer.Stop();
        }

        private void TrayToastWindow_Opened(object sender, EventArgs e)
        {
            PositionBottomRight();
            _autoCloseTimer.Start();
        }

        private void PositionBottomRight()
        {
            var screen = Screens?.Primary;
            if (screen == null) return;

            var area = screen.WorkingArea;
            double scale = screen.Scaling > 0 ? screen.Scaling : 1.0;

            double widthPx = (Bounds.Width > 0 ? Bounds.Width : Width) * scale;
            double heightPx = (Bounds.Height > 0 ? Bounds.Height : 112) * scale;
            int marginPx = (int)Math.Round(14 * scale);

            int x = area.Right - (int)Math.Ceiling(widthPx) - marginPx;
            int y = area.Bottom - (int)Math.Ceiling(heightPx) - marginPx;
            Position = new PixelPoint(x, y);
        }

        private void ToastCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (_activated) return;
            _activated = true;
            _autoCloseTimer.Stop();
            Close();
            _onActivated?.Invoke();
        }

        private void ToastCard_PointerEntered(object sender, PointerEventArgs e)
        {
            _autoCloseTimer.Stop();
        }

        private void ToastCard_PointerExited(object sender, PointerEventArgs e)
        {
            if (!_activated) _autoCloseTimer.Start();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _activated = true;
            _autoCloseTimer.Stop();
            Close();
        }
    }
}
