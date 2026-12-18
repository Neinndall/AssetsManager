using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Monitor;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class BackupsControl : UserControl
    {
        public BackupManager BackupManager { get; set; }
        public LogService LogService { get; set; }
        public AppSettings AppSettings { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public TaskCancellationManager TaskCancellationManager { get; set; }
        public IServiceProvider ServiceProvider { get; set; }

        private readonly BackupsControlModel _viewModel = new();
        private readonly List<BackupModel> _loadedBackups = new();
        private CancellationTokenSource _loadCancellation;
        public BackupsControlModel ViewModel => _viewModel;

        public BackupsControl()
        {
            InitializeComponent();
            DataContext = _viewModel;

            Loaded += BackupsControl_Loaded;
            Unloaded += BackupsControl_Unloaded;
        }

        private async void BackupsControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
                ApplyPreferredClientFilter();
            }

            if (BackupManager != null)
            {
                BackupManager.BackupsChanged -= OnBackupsChanged;
                BackupManager.BackupsChanged += OnBackupsChanged;
            }

            await LoadBackupsAsync();
        }

        private void BackupsControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null) AppSettings.ConfigurationSaved -= OnConfigurationSaved;
            if (BackupManager != null) BackupManager.BackupsChanged -= OnBackupsChanged;

            _loadCancellation?.Cancel();
            _loadCancellation?.Dispose();
            _loadCancellation = null;
        }

        private void OnBackupsChanged()
        {
            Dispatcher.UIThread.Post(async () =>
            {
                if (IsLoaded && !ViewModel.IsBusy)
                    await LoadBackupsAsync();
            });
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                ApplyPreferredClientFilter();
                await LoadBackupsAsync();
            });
        }

        private async Task LoadBackupsAsync(bool allowWhileBusy = false)
        {
            if (BackupManager == null || (ViewModel.IsBusy && !allowWhileBusy)) return;
            try
            {
                _loadCancellation?.Cancel();
                _loadCancellation?.Dispose();
                _loadCancellation = new CancellationTokenSource();
                var token = _loadCancellation.Token;

                var backups = await BackupManager.GetBackupsAsync(token);
                token.ThrowIfCancellationRequested();
                if (!IsLoaded) return;

                _loadedBackups.Clear();
                _loadedBackups.AddRange(backups);
                ApplyFilterAndSort();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Error loading backups.");
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadBackupsAsync();

        private void FilterOrSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilterAndSort();
        }

        private void ApplyFilterAndSort()
        {
            string filter = (EnvironmentFilter?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ALL";
            string sort = (SortSelector?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "NEWEST";
            PreferredClient? client = filter switch
            {
                "PBE" => PreferredClient.PBE,
                "LIVE" => PreferredClient.LIVE,
                _ => null
            };

            IEnumerable<BackupModel> query = BackupManager.FilterByClient(_loadedBackups, client);
            query = sort switch
            {
                "OLDEST" => query.OrderBy(b => b.CreationDate),
                "LARGEST" => query.OrderByDescending(b => b.Size),
                "SMALLEST" => query.OrderBy(b => b.Size),
                _ => query.OrderByDescending(b => b.CreationDate)
            };

            var filtered = query.ToList();
            ViewModel.AllBackups.ReplaceRange(filtered);

            var snapshots = filtered.Where(b => !b.IsMainClient).ToList();
            ViewModel.TotalBackupsCount = snapshots.Count;
            ViewModel.TotalStorageSize = FormatUtils.FormatSize(snapshots.Sum(b => b.Size));
            ViewModel.ActiveClientEnvironment = filter;
            EmptyBackupsState.IsVisible = filtered.Count == 0;
        }

        private void ApplyPreferredClientFilter()
        {
            string preferred = AppSettings.PreferredClient == PreferredClient.PBE ? "PBE" : "LIVE";
            var match = EnvironmentFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag?.ToString(), preferred, StringComparison.Ordinal));
            if (match != null) EnvironmentFilter.SelectedItem = match;
        }

        private async void CreateBackup_Click(object sender, RoutedEventArgs e)
        {
            var selectedBackup = ViewModel.AllBackups.FirstOrDefault(b => b.IsSelected);
            if (selectedBackup == null || selectedBackup.IsMainClient)
            {
                await RunBackupOperationAsync(selectedBackup, BackupAction.None);
                return;
            }

            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var actionDialog = ServiceProvider.GetRequiredService<BackupActionDialog>();
            if (owner != null && await actionDialog.ShowDialog<bool?>(owner) == true)
            {
                await RunBackupOperationAsync(selectedBackup, actionDialog.SelectedAction);
            }
        }

        private async Task RunBackupOperationAsync(BackupModel selectedBackup, BackupAction action)
        {
            if (ViewModel.IsBusy) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;

            string sourcePath, destinationPath, oldBackupPathToDelete = null, clientName;
            bool isCloning = false;

            if (action == BackupAction.Overwrite && selectedBackup?.CanModify == true)
            {
                sourcePath = selectedBackup.IsPbe ? AppSettings.LolPbeDirectory : AppSettings.LolLiveDirectory;
                oldBackupPathToDelete = selectedBackup.Path;
                clientName = selectedBackup.IsPbe ? "PBE" : "LIVE";
                destinationPath = CreateUniqueDestinationPath(GetBackupBasePath(selectedBackup.Path));
            }
            else if (action == BackupAction.Clone && selectedBackup?.CanModify == true)
            {
                sourcePath = selectedBackup.Path;
                isCloning = true;
                clientName = selectedBackup.IsPbe ? "PBE" : "LIVE";
                destinationPath = CreateUniqueDestinationPath(GetBackupBasePath(selectedBackup.Path));
            }
            else
            {
                bool usePbe = selectedBackup?.IsMainClient == true ? selectedBackup.IsPbe : AppSettings.PreferredClient != PreferredClient.LIVE;
                sourcePath = usePbe ? AppSettings.LolPbeDirectory : AppSettings.LolLiveDirectory;
                clientName = usePbe ? "PBE" : "LIVE";
                destinationPath = CreateUniqueDestinationPath(sourcePath?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            if (string.IsNullOrEmpty(sourcePath) || !Directory.Exists(sourcePath))
            {
                await CustomMessageBoxService.ShowWarningAsync("Warning", $"Source directory ({clientName}) is not configured or missing.", owner);
                return;
            }

            (long TotalBytes, int FileCount, long AvailableBytes) estimate;
            try
            {
                var est = await BackupManager.GetStorageEstimateAsync(sourcePath, destinationPath, System.Threading.CancellationToken.None);
                estimate = (est.TotalBytes, est.FileCount, est.AvailableBytes);
            }
            catch (Exception ex)
            {
                LogService.LogError(ex, "Error estimating backup storage");
                await CustomMessageBoxService.ShowErrorAsync("Error", $"Could not estimate backup storage: {ex.Message}", owner);
                return;
            }

            string operation = action == BackupAction.Overwrite ? "Refresh" : isCloning ? "Clone" : "Create";
            string spaceMessage = $"{operation} {clientName} snapshot?\n\nRequired: {FormatUtils.FormatSize(estimate.TotalBytes)} ({estimate.FileCount:N0} files)\nAvailable: {FormatUtils.FormatSize(estimate.AvailableBytes)}";

            if (estimate.TotalBytes > estimate.AvailableBytes)
            {
                await CustomMessageBoxService.ShowErrorAsync("Insufficient Storage", spaceMessage, owner);
                return;
            }

            if (await CustomMessageBoxService.ShowYesNoAsync("Backup Storage", spaceMessage, owner) != true)
                return;

            BeginOperation();
            try
            {
                var ct = TaskCancellationManager.PrepareNewOperation();
                if (isCloning)
                    await BackupManager.CloneBackupAsync(sourcePath, destinationPath, ct);
                else
                    await BackupManager.CreateBackupAsync(sourcePath, destinationPath, ct, !string.IsNullOrEmpty(oldBackupPathToDelete) ? "Overwriting backup..." : "Creating backup...");

                if (!ct.IsCancellationRequested)
                {
                    if (!string.IsNullOrEmpty(oldBackupPathToDelete) && destinationPath != oldBackupPathToDelete)
                    {
                        if (!await Task.Run(() => BackupManager.DeleteBackup(oldBackupPathToDelete, false)))
                            LogService.LogWarning($"Could not remove old backup '{Path.GetFileName(oldBackupPathToDelete)}' after overwrite.");
                    }

                    LogService.LogSuccess("Backup completed successfully.");
                    await CustomMessageBoxService.ShowInfoAsync("Backup", $"Operation completed successfully as:\n{Path.GetFileName(destinationPath)}", owner);
                }
            }
            catch (OperationCanceledException) { LogService.LogWarning("Backup operation was cancelled."); }
            catch (Exception ex)
            {
                LogService.LogError(ex, "Error in backup operation");
                await CustomMessageBoxService.ShowErrorAsync("Error", $"An unexpected error occurred: {ex.Message}", owner);
            }
            finally
            {
                TaskCancellationManager?.CompleteCurrentOperation();
                await FinishOperationAsync();
            }
        }

        private async void DeleteSelectedBackups_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.IsBusy) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var selectedBackups = ViewModel.AllBackups.Where(b => b.IsSelected && b.CanModify).ToList();

            if (!selectedBackups.Any())
            {
                await CustomMessageBoxService.ShowWarningAsync("Protected Selection", "Select one or more BACKUP snapshots. MAIN installations cannot be deleted.", owner);
                return;
            }

            if (await CustomMessageBoxService.ShowYesNoAsync("Delete Backup", $"Delete {selectedBackups.Count} selected backup(s)? This action is irreversible.", owner) != true)
                return;

            BeginOperation();
            try
            {
                int deleted = await Task.Run(() => selectedBackups.Count(b => BackupManager.DeleteBackup(b.Path)));
                if (deleted > 0) await CustomMessageBoxService.ShowInfoAsync("Success", $"Successfully deleted {deleted} backup(s).", owner);
                else await CustomMessageBoxService.ShowErrorAsync("Error", "Could not delete the selected backups.", owner);
            }
            finally { await FinishOperationAsync(); }
        }

        private void BeginOperation()
        {
            ViewModel.IsBusy = true;
            _loadCancellation?.Cancel();
        }

        private async Task FinishOperationAsync()
        {
            try
            {
                if (IsLoaded) await LoadBackupsAsync(allowWhileBusy: true);
            }
            finally
            {
                ViewModel.IsBusy = false;
            }
        }

        private void BackupCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.Source is Visual v && (v is Button || v.FindAncestorOfType<Button>() != null)) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (sender is Control ctl && ctl.DataContext is BackupModel backup)
            {
                bool multiSelect = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                if (!multiSelect)
                {
                    bool wasSelected = backup.IsSelected;
                    foreach (var item in ViewModel.AllBackups) item.IsSelected = false;
                    backup.IsSelected = !wasSelected;
                }
                else
                {
                    backup.IsSelected = !backup.IsSelected;
                }
            }
        }

        private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is BackupModel backup && Directory.Exists(backup.Path))
                Process.Start(new ProcessStartInfo { FileName = backup.Path, UseShellExecute = true });
        }

        private static string GetBackupBasePath(string path)
        {
            string basePath = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int marker = basePath.LastIndexOf("_old_", StringComparison.OrdinalIgnoreCase);
            return marker > 0 ? basePath[..marker] : basePath;
        }

        private static string CreateUniqueDestinationPath(string basePath)
        {
            string candidate = $"{basePath}_old_{DateTime.Now:yyyyMMdd_HHmmss}";
            string unique = candidate;
            for (int suffix = 2; Directory.Exists(unique); suffix++)
                unique = $"{candidate}_{suffix}";
            return unique;
        }
    }
}
