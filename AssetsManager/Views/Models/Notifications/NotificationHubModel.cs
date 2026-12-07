using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using AssetsManager.Services.Core;

namespace AssetsManager.Views.Models.Notifications
{
    public class NotificationHubModel : INotifyPropertyChanged, IDisposable
    {
        private readonly NotificationService _notificationService;
        private bool _isOpen;
        private int _unreadCount;
        private NotificationCategory? _selectedCategory;

        public event PropertyChangedEventHandler PropertyChanged;

        public ObservableCollection<NotificationModel> Notifications => _notificationService.GetNotifications();
        public ObservableCollection<NotificationModel> FilteredNotifications { get; } = new();

        public NotificationCategory? SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (_selectedCategory != value)
                {
                    _selectedCategory = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsAllSelected));
                    OnPropertyChanged(nameof(IsSystemSelected));
                    OnPropertyChanged(nameof(IsWatcherSelected));
                    OnPropertyChanged(nameof(IsTrackerSelected));
                    OnPropertyChanged(nameof(IsUpdatesSelected));
                    OnPropertyChanged(nameof(IsNewsSelected));
                    RefreshFiltered();
                }
            }
        }

        public bool IsAllSelected => _selectedCategory == null;
        public bool IsSystemSelected => _selectedCategory == NotificationCategory.System;
        public bool IsWatcherSelected => _selectedCategory == NotificationCategory.Watcher;
        public bool IsTrackerSelected => _selectedCategory == NotificationCategory.Tracker;
        public bool IsUpdatesSelected => _selectedCategory == NotificationCategory.Updates;
        public bool IsNewsSelected => _selectedCategory == NotificationCategory.News;

        public string SelectedCategoryTitle => _selectedCategory switch
        {
            NotificationCategory.System => "SYSTEM NOTIFICATIONS",
            NotificationCategory.Watcher => "WATCHER NOTIFICATIONS",
            NotificationCategory.Tracker => "TRACKER NOTIFICATIONS",
            NotificationCategory.Updates => "UPDATE NOTIFICATIONS",
            NotificationCategory.News => "NEWS NOTIFICATIONS",
            _ => "ALL NOTIFICATIONS"
        };

        public int FilteredNotificationCount => FilteredNotifications.Count;
        public bool HasFilteredNotifications => FilteredNotifications.Count > 0;
        public bool IsEmpty => FilteredNotifications.Count == 0;

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_isOpen != value)
                {
                    _isOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        public int UnreadCount
        {
            get => _unreadCount;
            set
            {
                if (_unreadCount != value)
                {
                    _unreadCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasUnread));
                }
            }
        }

        public bool HasUnread => UnreadCount > 0;

        public int UnreadSystemCount => Notifications.Count(n => !n.IsRead && n.Category == NotificationCategory.System);
        public int UnreadWatcherCount => Notifications.Count(n => !n.IsRead && n.Category == NotificationCategory.Watcher);
        public int UnreadTrackerCount => Notifications.Count(n => !n.IsRead && n.Category == NotificationCategory.Tracker);
        public int UnreadUpdatesCount => Notifications.Count(n => !n.IsRead && n.Category == NotificationCategory.Updates);
        public int UnreadNewsCount => Notifications.Count(n => !n.IsRead && n.Category == NotificationCategory.News);

        public bool HasUnreadSystem => UnreadSystemCount > 0;
        public bool HasUnreadWatcher => UnreadWatcherCount > 0;
        public bool HasUnreadTracker => UnreadTrackerCount > 0;
        public bool HasUnreadUpdates => UnreadUpdatesCount > 0;
        public bool HasUnreadNews => UnreadNewsCount > 0;

        public int SelectedUnreadCount => _selectedCategory switch
        {
            NotificationCategory.System => UnreadSystemCount,
            NotificationCategory.Watcher => UnreadWatcherCount,
            NotificationCategory.Tracker => UnreadTrackerCount,
            NotificationCategory.Updates => UnreadUpdatesCount,
            NotificationCategory.News => UnreadNewsCount,
            _ => UnreadCount
        };

        public bool HasSelectedUnread => SelectedUnreadCount > 0;

        public NotificationHubModel(NotificationService notificationService)
        {
            _notificationService = notificationService;

            _notificationService.NotificationAdded += OnNotificationAdded;
            _notificationService.CountsChanged += UpdateCounts;

            UpdateCounts();
        }

        private void OnNotificationAdded(NotificationModel note) => UpdateCounts();

        private void UpdateCounts()
        {
            UnreadCount = Notifications.Count(n => !n.IsRead);
            OnPropertyChanged(nameof(UnreadSystemCount));
            OnPropertyChanged(nameof(UnreadWatcherCount));
            OnPropertyChanged(nameof(UnreadTrackerCount));
            OnPropertyChanged(nameof(UnreadUpdatesCount));
            OnPropertyChanged(nameof(UnreadNewsCount));
            OnPropertyChanged(nameof(HasUnreadSystem));
            OnPropertyChanged(nameof(HasUnreadWatcher));
            OnPropertyChanged(nameof(HasUnreadTracker));
            OnPropertyChanged(nameof(HasUnreadUpdates));
            OnPropertyChanged(nameof(HasUnreadNews));
            RefreshFiltered();
        }

        private void RefreshFiltered()
        {
            FilteredNotifications.Clear();
            foreach (var note in Notifications)
            {
                if (_selectedCategory == null || note.Category == _selectedCategory.Value)
                {
                    FilteredNotifications.Add(note);
                }
            }

            OnPropertyChanged(nameof(SelectedCategoryTitle));
            OnPropertyChanged(nameof(FilteredNotificationCount));
            OnPropertyChanged(nameof(HasFilteredNotifications));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(SelectedUnreadCount));
            OnPropertyChanged(nameof(HasSelectedUnread));
        }

        public void SetCategoryFilter(NotificationCategory? category) => SelectedCategory = category;
        public void TogglePanel() => IsOpen = !IsOpen;

        public void ClearSelectedCategory()
        {
            if (_selectedCategory == null)
            {
                foreach (var category in Enum.GetValues<NotificationCategory>())
                {
                    _notificationService.RemoveAllByCategory(category);
                }
            }
            else
            {
                _notificationService.RemoveAllByCategory(_selectedCategory.Value);
            }
        }

        public void MarkAsRead(NotificationModel notification) => _notificationService.MarkAsRead(notification);
        public void MarkAllRead() => _notificationService.MarkAllAsRead();
        public void RemoveNotification(NotificationModel note) => _notificationService.RemoveNotification(note);
        public void ExecuteNotificationAction(NotificationModel note) => _notificationService.ExecuteNotificationAction(note);

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public void Dispose()
        {
            if (_notificationService != null)
            {
                _notificationService.NotificationAdded -= OnNotificationAdded;
                _notificationService.CountsChanged -= UpdateCounts;
            }
            PropertyChanged = null;
        }
    }
}
