using Microsoft.Extensions.DependencyInjection;
using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AssetsManager.Services.Core;
using AssetsManager.Views.Models.Notifications;

namespace AssetsManager.Views.Dialogs
{
    public partial class NotificationHubWindow : Window
    {
        private readonly NotificationService _notificationService;
        private readonly Button[] _filterButtons;

        public NotificationHubModel ViewModel => DataContext as NotificationHubModel;

        public NotificationHubWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public NotificationHubWindow(NotificationService notificationService)
        {
            _notificationService = notificationService;

            InitializeComponent();
            DataContext = new NotificationHubModel(notificationService);

            _filterButtons = new[]
            {
                BtnFilterAll,
                BtnFilterSystem,
                BtnFilterWatcher,
                BtnFilterTracker,
                BtnFilterUpdates,
                BtnFilterNews
            };
        }

        private void SetActiveFilter(Button active, NotificationCategory? category)
        {
            foreach (var btn in _filterButtons)
            {
                if (btn == active)
                {
                    if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
                }
                else
                {
                    btn.Classes.Remove("active");
                }
            }

            ViewModel?.SetCategoryFilter(category);
        }

        private void MarkAllRead_Click(object sender, RoutedEventArgs e) => ViewModel?.MarkAllRead();
        private void Clear_Click(object sender, RoutedEventArgs e) => ViewModel?.ClearSelectedCategory();
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void MarkNotificationRead_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is NotificationModel note)
            {
                ViewModel?.MarkAsRead(note);
            }
        }

        private void NotificationCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.Source is Avalonia.Visual v && (v is Button || v.FindAncestorOfType<Button>() != null)) return;
            if (sender is Control ctl && ctl.DataContext is NotificationModel note && note.IsUnread)
            {
                ViewModel?.MarkAsRead(note);
            }
        }

        private void RemoveNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is NotificationModel note)
            {
                ViewModel?.RemoveNotification(note);
            }
        }

        private void NotificationAction_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is NotificationModel note)
            {
                var vm = ViewModel;
                Close();
                vm?.ExecuteNotificationAction(note);
            }
        }

        private void FilterAll_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterAll, null);
        private void FilterSystem_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterSystem, NotificationCategory.System);
        private void FilterWatcher_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterWatcher, NotificationCategory.Watcher);
        private void FilterTracker_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterTracker, NotificationCategory.Tracker);
        private void FilterUpdates_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterUpdates, NotificationCategory.Updates);
        private void FilterNews_Click(object sender, RoutedEventArgs e) => SetActiveFilter(BtnFilterNews, NotificationCategory.News);

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            ViewModel?.Dispose();
        }
    }
}
