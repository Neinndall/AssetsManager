using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Controls;
using Material.Icons;

namespace AssetsManager.Services.Core
{
    public class ProgressUIManager
    {
        private readonly LogService _logService;
        private readonly IServiceProvider _serviceProvider;
        private readonly CustomMessageBoxService _customMessageBoxService;
        private readonly TaskCancellationManager _taskCancellationManager;

        private StatusBarViewModel _statusBarViewModel;
        private Window _owner;
        private ProgressDetailsWindow _progressDetailsWindow;
        private int _totalFiles;
        private readonly CancellationStatusState _cancellationStatus = new();

        public ProgressUIManager(
            LogService logService,
            IServiceProvider serviceProvider,
            CustomMessageBoxService customMessageBoxService,
            TaskCancellationManager taskCancellationManager)
        {
            _logService = logService;
            _serviceProvider = serviceProvider;
            _customMessageBoxService = customMessageBoxService;
            _taskCancellationManager = taskCancellationManager;
            _taskCancellationManager.OperationStateChanged += TaskCancellationManager_OperationStateChanged;
        }

        public void Initialize(StatusBarViewModel statusBarViewModel, Window owner)
        {
            _statusBarViewModel = statusBarViewModel;
            _owner = owner;
        }

        public void Cleanup()
        {
            if (_taskCancellationManager != null)
            {
                _taskCancellationManager.OperationStateChanged -= TaskCancellationManager_OperationStateChanged;
            }

            CloseProgressWindow();
            _statusBarViewModel = null;
            _owner = null;
        }

        private void StartOperation(string headerText, string verb, string iconKind, int totalItems, string initialStatusMsg, string windowTitle = null, string badgeText = null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _totalFiles = totalItems;
                UpdateStatusBar(initialStatusMsg, 0, totalItems);

                MaterialIconKind icon = MaterialIconKind.ProgressClock;
                if (!string.IsNullOrEmpty(iconKind) && Enum.TryParse(iconKind, out MaterialIconKind parsedIcon))
                {
                    icon = parsedIcon;
                }

                _progressDetailsWindow = new ProgressDetailsWindow(_logService, headerText, _taskCancellationManager, windowTitle, badgeText)
                {
                    HeaderIcon = icon
                };

                _progressDetailsWindow.ViewModel.OperationVerb = verb;
                _progressDetailsWindow.Closed += (_, _) => _progressDetailsWindow = null;
                _progressDetailsWindow.UpdateProgress(0, totalItems, "Initializing...", true, null, totalItems > 0 ? null : "Initializing...");
            });
        }

        private void UpdateOperation(string statusMessage, int current, int total, string currentFileDetail, bool success = true, string errorMessage = null, string customProgressText = null)
        {
            string cleanStatus = statusMessage;
            if (cleanStatus != null && cleanStatus.Contains('|'))
            {
                cleanStatus = cleanStatus.Split('|')[0].Trim();
            }

            UpdateStatusBar(cleanStatus, current, total, customProgressText);
            Dispatcher.UIThread.Post(() =>
            {
                _progressDetailsWindow?.UpdateProgress(current, total, currentFileDetail, success, errorMessage, customProgressText);
            });
        }

        private async Task FinishOperation(int completionHoldMilliseconds = 100)
        {
            bool wasCancelled = _taskCancellationManager.IsCancelling;
            if (wasCancelled)
            {
                UpdateStatusBar(_taskCancellationManager.CancellationMessage);
                await Task.Delay(CancellationStatusState.HoldMilliseconds);
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                await Task.Delay(completionHoldMilliseconds);
            }

            _taskCancellationManager.CompleteCurrentOperation();
            UpdateStatusBar("Ready");
            await Dispatcher.UIThread.InvokeAsync(CloseProgressWindow);
        }

        private void CloseProgressWindow()
        {
            if (_progressDetailsWindow != null)
            {
                _progressDetailsWindow.ViewModel.IsFinished = true;
                _progressDetailsWindow.StopTimer();
                _progressDetailsWindow.Close();
                _progressDetailsWindow = null;
            }
        }

        private void UpdateStatusBar(string message, int completed = -1, int total = -1, string customProgressText = null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_statusBarViewModel == null) return;
                if (!_cancellationStatus.Allows(message)) return;

                if (_taskCancellationManager.IsCancelling &&
                    message != _taskCancellationManager.CancellationMessage &&
                    message != "Ready")
                {
                    return;
                }

                _statusBarViewModel.StatusText = message;

                if (completed >= 0 && total > 0)
                {
                    double percentage = (double)completed / total * 100;
                    _statusBarViewModel.ProgressPercentage = $"{(int)Math.Round(percentage)}%";
                }
                else if (!string.IsNullOrWhiteSpace(customProgressText))
                {
                    _statusBarViewModel.ProgressPercentage = customProgressText;
                }
                else
                {
                    _statusBarViewModel.ProgressPercentage = null;
                }
            });
        }

        private void TaskCancellationManager_OperationStateChanged(object sender, EventArgs e)
        {
            if (_taskCancellationManager.IsCancelling)
            {
                _ = ShowCancellationAsync();
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_statusBarViewModel != null && _statusBarViewModel.StatusText == _taskCancellationManager.CancellationMessage)
                    {
                        UpdateStatusBar("Ready");
                    }
                });
            }
        }

        public void ClearStatusText() => UpdateStatusBar("");

        public async Task ShowCancellationAsync()
        {
            string message = _taskCancellationManager.IsCancelling
                ? _taskCancellationManager.CancellationMessage : CancellationStatusState.Message;
            _cancellationStatus.Begin(message);
            UpdateStatusBar(message);
            while (_cancellationStatus.IsActive)
                await Task.Delay(Math.Max(1, _cancellationStatus.RemainingMilliseconds));
            if (!_cancellationStatus.IsActive && !_taskCancellationManager.IsCancelling &&
                _statusBarViewModel?.StatusText == message)
            {
                UpdateStatusBar("Ready");
            }
        }

        public void ShowDetails()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null)
                {
                    if (!_progressDetailsWindow.IsVisible)
                    {
                        if (_owner != null) _progressDetailsWindow.Show(_owner);
                        else _progressDetailsWindow.Show();
                    }
                    _progressDetailsWindow.Activate();
                }
                else
                {
                    _logService.Log("No active process to show details for.");
                }
            });
        }

        public void OnComparisonStarted(int totalFiles)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null && _totalFiles == 0 && totalFiles > 0)
                {
                    _totalFiles = totalFiles;
                    UpdateStatusBar("Preparing WADs...", 0, totalFiles);
                    _progressDetailsWindow.UpdateProgress(0, totalFiles, "Initializing...", true, null);
                    return;
                }
                StartOperation("Comparing WADs", "Comparing", "Compare", totalFiles, "Preparing WADs...");
            });
        }

        public void OnComparisonProgressChanged(int completedFiles, string currentWadFile, bool isSuccess, string errorMessage)
            => UpdateOperation($"Comparing {currentWadFile}", completedFiles, _totalFiles, currentWadFile, isSuccess, errorMessage);

        public Task FinishComparisonAsync() => FinishOperation();

        public void OnExtractionStarted(int totalFiles)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null && _totalFiles == 0 && totalFiles > 0)
                {
                    _totalFiles = totalFiles;
                    UpdateStatusBar("Preparing Files...", 0, totalFiles);
                    _progressDetailsWindow.UpdateProgress(0, totalFiles, "Initializing...", true, null);
                    return;
                }
                StartOperation("Extracting Assets", "Extracting", "PackageDown", totalFiles, "Preparing Files...");
            });
        }

        public void OnExtractionProgressChanged(int extractedCount, int totalFiles, string message)
        {
            string detail = string.IsNullOrEmpty(message) ? "Preparing Assets..." : message;
            UpdateOperation($"Extracting {extractedCount} of {totalFiles} assets: {detail}", extractedCount, totalFiles, message);
        }

        public Task OnExtractionCompletedAsync() => FinishOperation();

        public void OnSavingStarted(int totalFiles)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null && _totalFiles == 0 && totalFiles > 0)
                {
                    _totalFiles = totalFiles;
                    UpdateStatusBar("Preparing Files...", 0, totalFiles);
                    _progressDetailsWindow.UpdateProgress(0, totalFiles, "Initializing...", true, null);
                    return;
                }
                StartOperation("Saving Assets", "Saving", "ContentSave", totalFiles, "Preparing Files...");
            });
        }

        public void OnSavingProgressChanged(int completedFiles, int totalFiles, string currentFile)
        {
            string detail = string.IsNullOrEmpty(currentFile) ? "Preparing Assets..." : currentFile;
            UpdateOperation($"Saving {completedFiles} of {totalFiles} assets: {detail}", completedFiles, totalFiles, currentFile);
        }

        public Task OnSavingCompletedAsync() => FinishOperation();

        public void OnVersionDownloadStarted(string taskName)
            => StartOperation("Versions Update", "Verifying", "Download", 0, "Preparing Manifests...");

        public void OnVersionDownloadProgressChanged(string taskName, int currentValue, int totalValue, string currentFile)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null)
                {
                    _progressDetailsWindow.ViewModel.OperationVerb = taskName;
                }
                UpdateOperation($"{taskName} {currentFile}", currentValue, totalValue, currentFile);
            });
        }

        public async Task OnVersionDownloadCompletedAsync(string taskName, bool success, string message)
        {
            bool wasCancelled = _taskCancellationManager.IsCancelling;
            await FinishOperation(200);

            if (!success && !wasCancelled)
            {
                await _customMessageBoxService.ShowErrorAsync("Error", message, _owner);
            }
        }

        public void OnBackupStarted(int totalFiles)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_progressDetailsWindow != null && _totalFiles == 0 && totalFiles > 0)
                {
                    _totalFiles = totalFiles;
                    UpdateStatusBar("Preparing Backup...", 0, totalFiles);
                    _progressDetailsWindow.UpdateProgress(0, totalFiles, "Initializing...", true, null);
                    return;
                }
                StartOperation("Creating Backup", "Backing up", "ContentSave", totalFiles, "Preparing Backup...");
            });
        }

        public void OnBackupProgressChanged(int processed, int total, string currentFile)
        {
            string detail = string.IsNullOrEmpty(currentFile) ? "Preparing Backup..." : currentFile;
            UpdateOperation($"Backing up {processed} of {total} files: {detail}", processed, total, currentFile);
        }

        public Task OnBackupCompletedAsync(bool success) => FinishOperation();

        public void OnHashGuessingStarted(string operationName, string initialStatus = null, int totalItems = 0, string initialBadge = null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                string status = !string.IsNullOrEmpty(initialStatus) ? initialStatus : $"Preparing {operationName}...";
                if (_progressDetailsWindow != null && _totalFiles == 0 && totalItems > 0)
                {
                    _totalFiles = totalItems;
                    UpdateStatusBar(status, 0, totalItems);
                    _progressDetailsWindow.UpdateProgress(0, totalItems, "Initializing...", true, null);
                    return;
                }
                StartOperation(operationName, "Scanning", "TagSearchOutline", totalItems, status, windowTitle: "Hash Guessing Lab", badgeText: initialBadge);
            });
        }

        public void OnHashGuessingProgressChanged(string statusMessage, int current, int total, string currentItemDetail, string customProgressText = null, int? foundMatches = null)
        {
            string detail = string.IsNullOrEmpty(currentItemDetail) ? "Scanning..." : currentItemDetail;
            UpdateOperation(statusMessage, current, total, detail, success: true, errorMessage: null, customProgressText: customProgressText);
            if (foundMatches.HasValue)
            {
                int found = foundMatches.Value;
                Dispatcher.UIThread.Post(() =>
                {
                    _progressDetailsWindow?.SetHeaderBadge($"{found:N0} found", isPositive: found > 0);
                });
            }
        }

        public Task OnHashGuessingCompletedAsync() => FinishOperation();
    }
}
