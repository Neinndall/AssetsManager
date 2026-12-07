using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Material.Icons;

namespace AssetsManager.Views.Models.Notifications
{
    public enum NotificationType
    {
        Info,
        Success,
        Warning,
        Error
    }

    public enum NotificationCategory
    {
        System,
        Watcher,
        Tracker,
        Updates,
        News
    }

    public class NotificationModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private bool _isRead;
        private double _progressPercentage;
        private string _progressText;
        private bool _hasProgress;
        private bool _isIndeterminate;

        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Title { get; set; }
        public string Message { get; set; }
        public NotificationType Type { get; set; }
        public NotificationCategory Category { get; set; } = NotificationCategory.System;
        public DateTime Timestamp { get; set; }

        /// <summary>
        /// For NEWS notifications: the article URL this notification refers to, so
        /// dismissing or opening it can mark the article as seen in the news seen-state
        /// cache. Serialized so it survives app restarts (the click action itself is
        /// not persisted).
        /// </summary>
        public string NewsArticleUrl { get; set; }

        /// <summary>
        /// Publish date of the news article referenced by <see cref="NewsArticleUrl"/>.
        /// </summary>
        public DateTime? NewsPublishedAt { get; set; }

        public bool ShowArticleDate => Category == NotificationCategory.News && NewsPublishedAt.HasValue;

        public DateTime ArticleTimestamp => ShowArticleDate ? NewsPublishedAt.Value : Timestamp;

        [JsonIgnore]
        public string ActionText { get; set; }

        [JsonIgnore]
        public Action OnClickAction { get; set; }

        private static readonly IBrush UnreadCardBg = new ImmutableSolidColorBrush(Color.Parse("#131C2B"));
        private static readonly IBrush ReadCardBg = new ImmutableSolidColorBrush(Color.Parse("#0D121A"));
        private static readonly IBrush UnreadCardBorder = new ImmutableSolidColorBrush(Color.Parse("#2B4A6F"));
        private static readonly IBrush ReadCardBorder = new ImmutableSolidColorBrush(Color.Parse("#1C2433"));
        private static readonly IBrush UnreadTitleFg = new ImmutableSolidColorBrush(Color.Parse("#F8FAFC"));
        private static readonly IBrush ReadTitleFg = new ImmutableSolidColorBrush(Color.Parse("#94A3B8"));
        private static readonly IBrush UnreadIconBg = new ImmutableSolidColorBrush(Color.Parse("#1F38BDF8"));
        private static readonly IBrush ReadIconBg = new ImmutableSolidColorBrush(Color.Parse("#141B26"));
        private static readonly IBrush UnreadIconFg = new ImmutableSolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush ReadIconFg = new ImmutableSolidColorBrush(Color.Parse("#64748B"));

        public bool IsRead
        {
            get => _isRead;
            set
            {
                if (_isRead != value)
                {
                    _isRead = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsUnread));
                    OnPropertyChanged(nameof(CardOpacity));
                    OnPropertyChanged(nameof(CardBackground));
                    OnPropertyChanged(nameof(CardBorderBrush));
                    OnPropertyChanged(nameof(TitleForeground));
                    OnPropertyChanged(nameof(CategoryIconBackground));
                    OnPropertyChanged(nameof(CategoryIconForeground));
                }
            }
        }

        [JsonIgnore]
        public bool IsUnread => !_isRead;

        [JsonIgnore]
        public double CardOpacity => _isRead ? 0.62 : 1.0;

        [JsonIgnore]
        public IBrush CardBackground => _isRead ? ReadCardBg : UnreadCardBg;

        [JsonIgnore]
        public IBrush CardBorderBrush => _isRead ? ReadCardBorder : UnreadCardBorder;

        [JsonIgnore]
        public IBrush TitleForeground => _isRead ? ReadTitleFg : UnreadTitleFg;

        [JsonIgnore]
        public MaterialIconKind CategoryIconKind => Category switch
        {
            NotificationCategory.Updates => MaterialIconKind.CloudDownloadOutline,
            NotificationCategory.Watcher => MaterialIconKind.EyeOutline,
            NotificationCategory.Tracker => MaterialIconKind.Radar,
            NotificationCategory.News => MaterialIconKind.NewspaperVariantOutline,
            _ => Type switch
            {
                NotificationType.Success => MaterialIconKind.CheckCircleOutline,
                NotificationType.Warning => MaterialIconKind.AlertOutline,
                NotificationType.Error => MaterialIconKind.AlertCircleOutline,
                _ => MaterialIconKind.BellOutline
            }
        };

        [JsonIgnore]
        public IBrush CategoryIconBackground => _isRead ? ReadIconBg : UnreadIconBg;

        [JsonIgnore]
        public IBrush CategoryIconForeground => _isRead ? ReadIconFg : UnreadIconFg;

        public bool HasProgress
        {
            get => _hasProgress;
            set
            {
                if (_hasProgress != value)
                {
                    _hasProgress = value;
                    OnPropertyChanged();
                }
            }
        }

        public double ProgressPercentage
        {
            get => _progressPercentage;
            set
            {
                if (Math.Abs(_progressPercentage - value) > 0.01)
                {
                    _progressPercentage = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ProgressText
        {
            get => _progressText;
            set
            {
                if (_progressText != value)
                {
                    _progressText = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsIndeterminate
        {
            get => _isIndeterminate;
            set
            {
                if (_isIndeterminate != value)
                {
                    _isIndeterminate = value;
                    OnPropertyChanged();
                }
            }
        }

        public NotificationModel()
        {
            Timestamp = DateTime.Now;
            IsRead = false;
        }

        public NotificationModel(string title, string message, NotificationType type, NotificationCategory category = NotificationCategory.System)
        {
            Title = title;
            Message = message;
            Type = type;
            Category = category;
            Timestamp = DateTime.Now;
            IsRead = false;
        }

        public void ExecuteAction()
        {
            OnClickAction?.Invoke();
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
