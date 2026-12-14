using System;
using System.Collections.Specialized;
using Avalonia;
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
        private bool _scrollDispatchQueued;

        public LogView()
        {
            InitializeComponent();
            LogScrollViewer.ScrollChanged += OnLogScrollViewerScrollChanged;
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
            if (_logService.Entries.Count > 0 && LogScrollViewer.IsVisible)
            {
                RequestScrollToEnd();
            }
        }

        public void SetExpanded(bool expanded)
        {
            LogScrollViewer.IsVisible = expanded;
            ToggleChevronIcon.Kind = expanded ? MaterialIconKind.ChevronDown : MaterialIconKind.ChevronUp;
            if (expanded && (_logService?.Entries.Count ?? 0) > 0)
            {
                RequestScrollToEnd();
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
                int count = _logService?.Entries.Count ?? 0;
                if (count == 0)
                {
                    _pendingScrollToEnd = false;
                    return;
                }

                if (ShouldAutoScrollOnCollectionChange(e.Action, count, LogScrollViewer.IsVisible))
                {
                    RequestScrollToEnd();
                }
            }

            if (Dispatcher.UIThread.CheckAccess()) Handle();
            else Dispatcher.UIThread.Post(Handle);
        }

        private void RequestScrollToEnd()
        {
            _pendingScrollToEnd = true;
            if (_scrollDispatchQueued) return;

            // Defer final scroll until after layout, ScrollBarMaximum sync, and render complete.
            _scrollDispatchQueued = true;
            Dispatcher.UIThread.Post(PerformDeferredScrollToEnd, DispatcherPriority.Background);
        }

        private void OnLogScrollViewerScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (ShouldScrollOnViewportOrExtentChange(_pendingScrollToEnd, LogScrollViewer.IsVisible, e.ExtentDelta, e.ViewportDelta))
            {
                ScrollToBottom();
            }
        }

        private void PerformDeferredScrollToEnd()
        {
            _scrollDispatchQueued = false;
            if (!_pendingScrollToEnd || !LogScrollViewer.IsVisible) return;

            ScrollToBottom();
            _pendingScrollToEnd = false;
        }

        private void ScrollToBottom()
        {
            double maxY = ComputeBottomOffsetY(LogScrollViewer.Extent.Height, LogScrollViewer.Viewport.Height);
            LogScrollViewer.Offset = new Vector(0, maxY);
        }

        internal static bool ShouldAutoScrollOnCollectionChange(
            NotifyCollectionChangedAction action,
            int entryCount,
            bool isScrollViewerVisible)
        {
            return entryCount > 0 &&
                   isScrollViewerVisible &&
                   (action == NotifyCollectionChangedAction.Add ||
                    action == NotifyCollectionChangedAction.Reset);
        }

        internal static bool ShouldScrollOnViewportOrExtentChange(
            bool pendingScrollToEnd,
            bool isScrollViewerVisible,
            Vector extentDelta,
            Vector viewportDelta)
        {
            return pendingScrollToEnd &&
                   isScrollViewerVisible &&
                   (extentDelta.Y != 0 || viewportDelta.Y != 0);
        }

        internal static double ComputeBottomOffsetY(double extentHeight, double viewportHeight)
            => Math.Max(0, extentHeight - viewportHeight);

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
