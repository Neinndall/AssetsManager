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
        private bool _pendingScrollToEnd;

        public LogView()
        {
            InitializeComponent();
            LogScrollViewer.PropertyChanged += OnLogScrollViewerPropertyChanged;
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
            if (expanded && (_logService?.Entries.Count ?? 0) > 0)
            {
                _pendingScrollToEnd = true;
                Dispatcher.UIThread.Post(ScrollToEndIfPending, DispatcherPriority.Loaded);
            }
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
            void Handle()
            {
                UpdateCount();
                if (_logService.Entries.Count > 0 && LogScrollViewer.IsVisible)
                {
                    _pendingScrollToEnd = true;
                }
            }

            if (Dispatcher.UIThread.CheckAccess()) Handle();
            else Dispatcher.UIThread.Post(Handle);
        }

        private void OnLogScrollViewerPropertyChanged(object sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ScrollViewer.ExtentProperty)
            {
                ScrollToEndIfPending();
            }
        }

        private void ScrollToEndIfPending()
        {
            if (!_pendingScrollToEnd || !LogScrollViewer.IsVisible) return;
            _pendingScrollToEnd = false;
            LogScrollViewer.ScrollToEnd();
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
