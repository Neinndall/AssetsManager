using Microsoft.Extensions.DependencyInjection;
using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Dialogs;
using Material.Icons;

namespace AssetsManager.Views.Dialogs
{
    public partial class ProgressDetailsWindow : Window
    {
        private static readonly IBrush NeutralBadgeBackground = new SolidColorBrush(Color.Parse("#131B29"));
        private static readonly IBrush NeutralBadgeBorder = new SolidColorBrush(Color.Parse("#243044"));
        private static readonly IBrush NeutralBadgeForeground = new SolidColorBrush(Color.Parse("#94A3B8"));
        private static readonly IBrush PositiveBadgeBackground = new SolidColorBrush(Color.Parse("#0D281E"));
        private static readonly IBrush PositiveBadgeBorder = new SolidColorBrush(Color.Parse("#1D5A43"));
        private static readonly IBrush PositiveBadgeForeground = new SolidColorBrush(Color.Parse("#34D399"));

        private readonly LogService _logService;
        private readonly TaskCancellationManager _taskCancellationManager;
        private readonly DispatcherTimer _timer;
        private DateTime _startTime;
        private int _completedFiles;
        private int _totalFiles;

        public ProgressDetailsModel ViewModel { get; }

        public MaterialIconKind HeaderIcon
        {
            get => HeaderIconControl.Kind;
            set => HeaderIconControl.Kind = value;
        }

        public void SetHeaderBadge(string text, bool isPositive = false)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                HeaderBadge.IsVisible = false;
                return;
            }

            HeaderBadgeText.Text = text.Trim();
            HeaderBadge.Background = isPositive ? PositiveBadgeBackground : NeutralBadgeBackground;
            HeaderBadge.BorderBrush = isPositive ? PositiveBadgeBorder : NeutralBadgeBorder;
            HeaderBadgeText.Foreground = isPositive ? PositiveBadgeForeground : NeutralBadgeForeground;
            HeaderBadge.IsVisible = true;
        }

        public ProgressDetailsWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ProgressDetailsWindow(
            LogService logService,
            string headerTitle,
            TaskCancellationManager taskCancellationManager,
            string windowTitle = null,
            string badgeText = null)
        {
            InitializeComponent();
            _logService = logService;
            _taskCancellationManager = taskCancellationManager;
            _startTime = DateTime.Now;

            ViewModel = new ProgressDetailsModel();
            DataContext = ViewModel;

            Title = !string.IsNullOrWhiteSpace(windowTitle) ? windowTitle : "Operation Progress";
            HeaderTitleText.Text = headerTitle;
            SetHeaderBadge(badgeText);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += Timer_Tick;
            _timer.Start();

            Closing += ProgressDetailsWindow_Closing;
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            if (_totalFiles > 0)
            {
                UpdateEstimatedTime(_completedFiles, _totalFiles);
            }
            else
            {
                TimeSpan elapsed = DateTime.Now - _startTime;
                ViewModel.EstimatedTimeText = $"Elapsed time: {FormatDuration(elapsed)}";
            }
        }

        public void UpdateProgress(int completedFiles, int totalFiles, string currentFileName, bool isSuccess, string errorMessage, string customProgressText = null)
        {
            int previousCompleted = _completedFiles;
            int previousTotal = _totalFiles;
            string previousVerb = ViewModel.OperationVerb;

            _completedFiles = completedFiles;
            _totalFiles = totalFiles;

            string verb = ViewModel.OperationVerb;

            if (!string.IsNullOrEmpty(currentFileName) && currentFileName.Contains(" of ") && currentFileName.Contains(": "))
            {
                var mainParts = currentFileName.Split(new[] { ": " }, 2, StringSplitOptions.None);
                if (mainParts.Length == 2)
                {
                    var countParts = mainParts[0].Split(new[] { " " }, StringSplitOptions.RemoveEmptyEntries);
                    int startIdx = 0;
                    if (countParts.Length > 0 && !char.IsDigit(countParts[0][0]))
                    {
                        startIdx = 1;
                        verb = countParts[0];
                        ViewModel.OperationVerb = verb;
                    }

                    ViewModel.ItemProgressText = countParts.Length >= startIdx + 3
                        ? $"{countParts[startIdx]} of {countParts[startIdx + 2]}"
                        : mainParts[0];

                    ViewModel.CurrentFileName = mainParts[1];
                }
                else
                {
                    ViewModel.ItemProgressText = "0 / 0";
                    ViewModel.CurrentFileName = currentFileName;
                }
            }
            else if (totalFiles > 0)
            {
                ViewModel.ItemProgressText = $"{completedFiles} of {totalFiles}";
                ViewModel.CurrentFileName = string.IsNullOrEmpty(currentFileName) ? "Initializing..." : currentFileName;
            }
            else
            {
                ViewModel.ItemProgressText = !string.IsNullOrWhiteSpace(customProgressText)
                    ? customProgressText
                    : (completedFiles > 0 ? $"{completedFiles:N0} checked" : "Scanning...");
                ViewModel.CurrentFileName = string.IsNullOrEmpty(currentFileName) ? "Scanning candidates..." : currentFileName;
            }

            string fileSpecificProgress = null;
            string cleanFileName = ViewModel.CurrentFileName;
            if (cleanFileName != null && cleanFileName.Contains('|'))
            {
                var pipeParts = cleanFileName.Split('|');
                ViewModel.CurrentFileName = pipeParts[0].Trim();
                if (pipeParts.Length > 1) fileSpecificProgress = pipeParts[1].Trim();
            }

            ViewModel.ShowChunks = verb == "Comparing" || verb == "Updating";
            if (ViewModel.ShowChunks)
            {
                ViewModel.SubProgressText = !string.IsNullOrEmpty(fileSpecificProgress)
                    ? $"Chunks: {fileSpecificProgress.Replace("/", " of ")} ({completedFiles}/{totalFiles})"
                    : $"Chunks: {completedFiles} of {totalFiles}";
            }

            if (IsNewProgressPhase(previousCompleted, previousTotal, previousVerb, completedFiles, totalFiles, verb))
            {
                _startTime = DateTime.Now;
            }

            if (totalFiles > 0)
            {
                ViewModel.IsIndeterminate = false;
                ViewModel.ProgressValue = (double)completedFiles / totalFiles * 100;

                if (completedFiles >= totalFiles)
                {
                    _timer.Stop();
                    ViewModel.EstimatedTimeText = "Estimated time remaining: 00:00:00";
                    ViewModel.ProgressValue = 100;
                }
                else
                {
                    if (!_timer.IsEnabled) _timer.Start();
                    UpdateEstimatedTime(completedFiles, totalFiles);
                }
            }
            else
            {
                if (!_timer.IsEnabled) _timer.Start();
                ViewModel.IsIndeterminate = true;
                ViewModel.ProgressValue = 0;
                TimeSpan elapsed = DateTime.Now - _startTime;
                ViewModel.EstimatedTimeText = $"Elapsed time: {FormatDuration(elapsed)}";
            }
        }

        private void UpdateEstimatedTime(int completedFiles, int totalFiles)
        {
            if (completedFiles == 0 || totalFiles == 0)
            {
                ViewModel.EstimatedTimeText = "Estimated time: Calculating...";
                return;
            }

            TimeSpan elapsed = DateTime.Now - _startTime;
            double progress = (double)completedFiles / totalFiles;

            if (progress > 0)
            {
                TimeSpan estimatedTotalTime = TimeSpan.FromSeconds(elapsed.TotalSeconds / progress);
                TimeSpan estimatedRemainingTime = estimatedTotalTime - elapsed;
                ViewModel.EstimatedTimeText = $"Estimated time remaining: {FormatDuration(estimatedRemainingTime)}";
            }
            else
            {
                ViewModel.EstimatedTimeText = "Estimated time: Calculating...";
            }
        }

        internal static bool IsNewProgressPhase(
            int previousCompleted,
            int previousTotal,
            string previousVerb,
            int completedFiles,
            int totalFiles,
            string currentVerb)
        {
            if (!string.IsNullOrEmpty(previousVerb) &&
                !string.IsNullOrEmpty(currentVerb) &&
                !string.Equals(previousVerb, currentVerb, StringComparison.Ordinal))
            {
                return true;
            }

            if (previousCompleted > 0 && completedFiles < previousCompleted)
                return true;

            return previousTotal > 0 &&
                   previousCompleted >= previousTotal &&
                   totalFiles > 0 &&
                   completedFiles < totalFiles;
        }

        internal static string FormatDuration(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero) return "00:00:00";
            int totalHours = (int)Math.Floor(duration.TotalHours);
            return $"{totalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}";
        }

        public void StopTimer()
        {
            _timer.Stop();
            _timer.Tick -= Timer_Tick;
        }

        private void ProgressDetailsWindow_Closing(object sender, WindowClosingEventArgs e)
        {
            if (!ViewModel.IsFinished)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            StopTimer();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _taskCancellationManager.CancelCurrentOperation();
            CancelButton.IsEnabled = false;
        }
    }
}
