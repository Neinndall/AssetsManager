using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class HistoryViewControl : UserControl
    {
        public AppSettings AppSettings { get; set; }
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public DiffViewService DiffViewService { get; set; }
        public ComparisonHistoryService ComparisonHistoryService { get; set; }
        public IServiceProvider ServiceProvider { get; set; }

        private readonly HistoryModel _viewModel = new();
        public HistoryModel ViewModel => _viewModel;
        private int _activeTabIndex;

        public HistoryViewControl()
        {
            InitializeComponent();
            DataContext = _viewModel;

            Loaded += HistoryViewControl_Loaded;
            Unloaded += HistoryViewControl_Unloaded;
        }

        private void HistoryViewControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
                RefreshHistory();
            }
        }

        private void HistoryViewControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (AppSettings != null)
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;

            ViewModel.ComparisonsPaginator.SetFullList(null);
            ViewModel.WatcherPaginator.SetFullList(null);
            ViewModel.DifferencesPaginator.SetFullList(null);
        }

        private void OnConfigurationSaved(object sender, EventArgs e)
            => Dispatcher.UIThread.Post(RefreshHistory);

        private void RefreshHistory()
        {
            if (AppSettings == null) return;
            string filter = TxtSearch?.Text?.Trim() ?? string.Empty;
            var entries = AppSettings.DiffHistory
                .Where(e => string.IsNullOrEmpty(filter) ||
                            (e.FileName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (e.DisplayName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (e.Version?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (e.ReferenceId?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderByDescending(e => e.Timestamp);

            _viewModel.LoadHistory(entries);
            UpdateEmptyStatesAndPagination();
        }

        private void UpdateEmptyStatesAndPagination()
        {
            EmptyComparisons.IsVisible = _viewModel.ComparisonsPaginator.PagedItems.Count == 0;
            EmptyWatcher.IsVisible = _viewModel.WatcherPaginator.PagedItems.Count == 0;
            EmptyDiffs.IsVisible = _viewModel.DifferencesPaginator.PagedItems.Count == 0;

            var paginator = GetActivePaginator();
            if (paginator != null && paginator.TotalPages > 1)
            {
                PaginationBar.IsVisible = true;
                TxtPageInfo.Text = paginator.PageInfo;
                BtnPrevPage.IsEnabled = paginator.CanGoToPreviousPage;
                BtnNextPage.IsEnabled = paginator.CanGoToNextPage;
            }
            else
            {
                PaginationBar.IsVisible = false;
            }
        }

        private Views.Models.Shared.IPaginationModel GetActivePaginator()
        {
            return _activeTabIndex switch
            {
                1 => _viewModel.WatcherPaginator,
                2 => _viewModel.DifferencesPaginator,
                _ => _viewModel.ComparisonsPaginator
            };
        }

        private void SelectTab(int index)
        {
            _activeTabIndex = index;
            SetPillActive(BtnTabComparisons, index == 0);
            SetPillActive(BtnTabWatcher, index == 1);
            SetPillActive(BtnTabDiffs, index == 2);
            PanelComparisons.IsVisible = index == 0;
            PanelWatcher.IsVisible = index == 1;
            PanelDiffs.IsVisible = index == 2;
            UpdateEmptyStatesAndPagination();
        }

        private static void SetPillActive(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private void TabComparisons_Click(object sender, RoutedEventArgs e) => SelectTab(0);
        private void TabWatcher_Click(object sender, RoutedEventArgs e) => SelectTab(1);
        private void TabDiffs_Click(object sender, RoutedEventArgs e) => SelectTab(2);

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            var p = GetActivePaginator();
            if (p != null && p.CanGoToPreviousPage)
            {
                p.PreviousPage();
                UpdateEmptyStatesAndPagination();
            }
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            var p = GetActivePaginator();
            if (p != null && p.CanGoToNextPage)
            {
                p.NextPage();
                UpdateEmptyStatesAndPagination();
            }
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshHistory();

        private async void SyncBackups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var (recoveredCount, removedCount) = await ComparisonHistoryService.SyncOrphanedArchivesAsync();
                RefreshHistory();

                if (recoveredCount > 0 || removedCount > 0)
                {
                    var details = new List<string>();
                    if (recoveredCount > 0) details.Add($"{recoveredCount} imported");
                    if (removedCount > 0) details.Add($"{removedCount} removed");
                    LogService.LogSuccess($"History synchronized with disk: {string.Join(", ", details)}.");
                }
                else
                {
                    LogService.Log("History is already synchronized with local comparisons folder.");
                }
            }
            catch (Exception ex)
            {
                LogService.LogError(ex, "Error synchronizing history.");
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                CustomMessageBoxService.ShowError("Error", "Could not synchronize history.", owner);
            }
        }

        private async void ViewDiff_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not HistoryEntry selectedEntry) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;

            try
            {
                if (selectedEntry.Type == HistoryEntryType.WadArchive || selectedEntry.Type == HistoryEntryType.WadFile)
                {
                    var (data, path) = await ComparisonHistoryService.LoadComparisonAsync(selectedEntry.ReferenceId);
                    if (data != null)
                    {
                        var resultWindow = ServiceProvider.GetRequiredService<WadComparisonResultWindow>();
                        resultWindow.Initialize(data.Diffs, data.OldLolPath, data.NewLolPath, path, selectedEntry.Version);
                        resultWindow.Show(owner);
                    }
                    else
                    {
                        await CustomMessageBoxService.ShowWarningAsync(
                            "Backup Missing",
                            $"The archived data for '{selectedEntry.DisplayName ?? selectedEntry.FileName}' was not found on disk.",
                            owner);
                    }
                }
                else if (DiffViewService != null)
                {
                    await DiffViewService.ShowFileDiffAsync(selectedEntry.OldFilePath, selectedEntry.NewFilePath, owner);
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to open history entry diff.");
                await CustomMessageBoxService.ShowErrorAsync("Error", $"Could not open diff:\n{ex.Message}", owner);
            }
        }

        private async void EditName_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is HistoryEntry entry)
            {
                string currentName = !string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.DisplayName : entry.FileName;
                var inputDialog = new InputDialog();
                inputDialog.Initialize("Rename Entry", "Enter a new name for this entry:", currentName);

                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                if (owner != null && await inputDialog.ShowDialog<bool?>(owner) == true && entry.Rename(inputDialog.InputText))
                {
                    AppSettings.Save();
                    LogService.LogSuccess("Renamed successfully.");
                    RefreshHistory();
                }
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is HistoryEntry entry)
            {
                string path = ComparisonHistoryService?.GetComparisonArchivePath(entry.ReferenceId);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                }
            }
        }

        private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is HistoryEntry entry)
            {
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                string message = $"Are you sure you want to delete '{entry.DisplayName ?? entry.FileName}' from {entry.Timestamp:dd/MM/yyyy HH:mm}? This will also delete its archived files.";
                if (await CustomMessageBoxService.ShowYesNoAsync("Delete Entry", message, owner) == true)
                {
                    try
                    {
                        if (entry.Type == HistoryEntryType.WadArchive || entry.Type == HistoryEntryType.WadFile)
                        {
                            ComparisonHistoryService.DeleteComparison(entry);
                        }
                        else
                        {
                            string historyDir = Path.GetDirectoryName(entry.OldFilePath);
                            if (!string.IsNullOrEmpty(historyDir) && Directory.Exists(historyDir))
                            {
                                Directory.Delete(historyDir, true);
                            }
                            AppSettings.DiffHistory.Remove(entry);
                            AppSettings.Save();
                        }
                        RefreshHistory();
                    }
                    catch (Exception ex)
                    {
                        LogService?.LogError(ex, "Error deleting history entry.");
                        await CustomMessageBoxService.ShowErrorAsync("Error", "Could not delete the history entry.", owner);
                    }
                }
            }
        }

        private async void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (AppSettings == null || AppSettings.DiffHistory.Count == 0)
            {
                await CustomMessageBoxService.ShowInfoAsync("Information", "The history is already empty.", owner);
                return;
            }

            string message = "Are you sure you want to delete ALL history entries? This will physically delete all archived comparison files and cannot be undone.";
            if (await CustomMessageBoxService.ShowYesNoAsync("Clear All History", message, owner) == true)
            {
                try
                {
                    ComparisonHistoryService.ClearAllHistory();
                    RefreshHistory();
                    LogService?.LogSuccess("All history entries cleared.");
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Error clearing history.");
                    await CustomMessageBoxService.ShowErrorAsync("Error", "Could not clear the history.", owner);
                }
            }
        }
    }
}
