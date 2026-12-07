using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Controls;
using Material.Icons;

namespace AssetsManager.Views.Controls
{
    public partial class StatusBarView : UserControl
    {
        private ProgressUIManager _progressUIManager;
        private TaskCancellationManager _taskCancellationManager;

        public StatusBarViewModel ViewModel { get; } = new();

        private static readonly IBrush BrushReady = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush BrushBusy = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush BrushCancelling = new SolidColorBrush(Color.Parse("#F59E0B"));
        private static readonly IBrush BrushMuted = new SolidColorBrush(Color.Parse("#94A3B8"));

        public StatusBarView()
        {
            InitializeComponent();
            DataContext = ViewModel;
            ViewModel.StatusText = "";
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        public void Initialize(ProgressUIManager progressUIManager, TaskCancellationManager taskCancellationManager, MainWindow parentWindow)
        {
            _progressUIManager = progressUIManager;
            _taskCancellationManager = taskCancellationManager;
            _taskCancellationManager.OperationStateChanged += OnOperationStateChanged;
            RefreshVisuals();
        }

        public void ClearStatusBar()
        {
            ViewModel.StatusText = "";
            ViewModel.ProgressPercentage = null;
            RefreshVisuals();
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(StatusBarViewModel.StatusText) ||
                e.PropertyName == nameof(StatusBarViewModel.ProgressPercentage))
            {
                Dispatcher.UIThread.Post(RefreshVisuals);
            }
        }

        private void OnOperationStateChanged(object sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(RefreshVisuals);
        }

        private void RefreshVisuals()
        {
            string status = ViewModel.StatusText ?? string.Empty;
            bool hasProgress = !string.IsNullOrWhiteSpace(ViewModel.ProgressPercentage);
            bool isBusy = hasProgress || (_taskCancellationManager?.IsOperationRunning ?? false);
            bool isCancelling = (_taskCancellationManager?.IsCancelling ?? false) ||
                                status.Contains("Cancel", StringComparison.OrdinalIgnoreCase);

            // Auto-hide completely when idle with empty status (matching original WPF behavior)
            bool shouldShow = !string.IsNullOrWhiteSpace(status) || isBusy;
            MainStatusBarBorder.IsVisible = shouldShow;
            if (!shouldShow) return;

            string displayText = isCancelling
                ? (!string.IsNullOrWhiteSpace(_taskCancellationManager?.CancellationMessage)
                    ? _taskCancellationManager.CancellationMessage
                    : (string.IsNullOrWhiteSpace(status) ? "Cancelling task..." : status))
                : status;

            StatusTextBlock.Text = displayText;
            ProgressSummaryButton.IsVisible = hasProgress && !isCancelling;
            ProgressSummaryText.Text = ViewModel.ProgressPercentage ?? "";
            CancelTaskButton.IsVisible = isBusy && !isCancelling;

            if (isCancelling)
            {
                StatusIcon.Kind = MaterialIconKind.AlertCircleOutline;
                StatusIcon.Foreground = BrushCancelling;
                StatusTextBlock.Foreground = BrushCancelling;
            }
            else if (isBusy)
            {
                StatusIcon.Kind = MaterialIconKind.ProgressClock;
                StatusIcon.Foreground = BrushBusy;
                StatusTextBlock.Foreground = BrushMuted;
            }
            else if (string.Equals(status, "Ready", StringComparison.OrdinalIgnoreCase))
            {
                StatusIcon.Kind = MaterialIconKind.CheckCircleOutline;
                StatusIcon.Foreground = BrushReady;
                StatusTextBlock.Foreground = BrushMuted;
            }
            else
            {
                StatusIcon.Kind = MaterialIconKind.InformationOutline;
                StatusIcon.Foreground = BrushBusy;
                StatusTextBlock.Foreground = BrushMuted;
            }
        }

        private void ProgressSummary_Click(object sender, RoutedEventArgs e) => _progressUIManager?.ShowDetails();
        private void CancelTask_Click(object sender, RoutedEventArgs e) => _taskCancellationManager?.CancelCurrentOperation();
    }
}
