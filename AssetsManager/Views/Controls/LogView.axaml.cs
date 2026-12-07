using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using Material.Icons;

namespace AssetsManager.Views.Controls
{
    public partial class LogView : UserControl
    {
        private LogService _logService;
        private NotificationService _notificationService;
        private MainWindow _parentWindow;

        public LogView()
        {
            InitializeComponent();
        }

        public void Initialize(LogService logService, NotificationService notificationService, MainWindow parentWindow)
        {
            _logService = logService;
            _notificationService = notificationService;
            _parentWindow = parentWindow;

            LogItemsControl.ItemsSource = _logService.Entries;
            _logService.Entries.CollectionChanged += OnEntriesChanged;
            _notificationService.CountsChanged += UpdateUnreadBadge;

            UpdateCount();
            UpdateUnreadBadge();
        }

        public void SetExpanded(bool expanded)
        {
            LogScrollViewer.IsVisible = expanded;
            ToggleChevronIcon.Kind = expanded ? MaterialIconKind.ChevronDown : MaterialIconKind.ChevronUp;
        }

        private void UpdateUnreadBadge()
        {
            Dispatcher.UIThread.Post(() =>
            {
                int unread = _notificationService?.UnreadCount ?? 0;
                UnreadBadgeBorder.IsVisible = unread > 0;
                UnreadBadgeText.Text = unread > 99 ? "99+" : unread.ToString();
            });
        }

        private void OnEntriesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                UpdateCount();
                if (_logService.Entries.Count > 0 && LogScrollViewer.IsVisible)
                {
                    LogScrollViewer.ScrollToEnd();
                }
            });
        }

        private void UpdateCount()
        {
            LogCountText.Text = (_logService?.Entries.Count ?? 0).ToString();
        }

        private void ToggleLog_Click(object sender, RoutedEventArgs e) => _parentWindow?.ToggleLogConsole();
        private void NotificationButton_Click(object sender, RoutedEventArgs e) => _parentWindow?.OpenNotificationHub();
        private void ClearStatusBar_Click(object sender, RoutedEventArgs e) => _parentWindow?.ClearStatusBar();
        private void ClearLogs_Click(object sender, RoutedEventArgs e) => _logService?.ClearLog();

        private void LogLink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string path)
            {
                _logService?.OpenClickablePath(path);
            }
        }
    }
}
