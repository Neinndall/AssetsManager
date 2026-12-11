using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetsManager.Services.Core;
using AssetsManager.Services.Updater;
using AssetsManager.Views.Models.Dialogs;

namespace AssetsManager.Views.Dialogs
{
    public partial class CommitHistoryWindow : Window
    {
        private readonly CommitHistoryModel _viewModel = new();
        private readonly GitHubApiService _gitHubApi;
        private readonly UpdateManager _updateManager;
        private readonly LogService _logService;

        public CommitHistoryModel ViewModel => _viewModel;

        public CommitHistoryWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public CommitHistoryWindow(GitHubApiService gitHubApi, UpdateManager updateManager, LogService logService)
        {
            _gitHubApi = gitHubApi;
            _updateManager = updateManager;
            _logService = logService;

            InitializeComponent();
            DataContext = _viewModel;

            Loaded += async (_, _) => await LoadUpdatesAsync();
        }

        public void Initialize(string currentVersion)
        {
            _viewModel.CurrentVersion = currentVersion;
        }

        public async Task LoadUpdatesAsync()
        {
            _viewModel.IsLoading = true;
            try
            {
                var enrichedCommits = await _gitHubApi.GetEnrichedCommitsAsync("qa", "qa-testing", 100);
                _viewModel.Commits.ReplaceRange(enrichedCommits);

                var groups = enrichedCommits
                    .GroupBy(c => c.Commit.Author.Date.Date)
                    .OrderByDescending(g => g.Key)
                    .Select(g => new CommitGroup
                    {
                        DateHeader = $"Commits on {g.Key:MMM dd, yyyy}",
                        Commits = g.ToList()
                    })
                    .ToList();

                _viewModel.GroupedCommits.ReplaceRange(groups);

                if (_viewModel.Commits.Count > 0)
                {
                    _viewModel.StatusMessage = _gitHubApi.IsRateLimited
                        ? $"Commits loaded from cache (GitHub quota resets at {_gitHubApi.RateLimitResetTime:HH:mm})"
                        : "Commits synchronized";
                }
                else
                {
                    _viewModel.StatusMessage = _gitHubApi.IsRateLimited
                        ? $"GitHub rate limit in effect for this IP (Resets at {_gitHubApi.RateLimitResetTime:HH:mm})"
                        : "No commits found";
                }
            }
            catch (Exception ex)
            {
                _logService.LogWarning($"Failed to load commit history: {ex.Message}");
                _viewModel.StatusMessage = "Synchronization failed";
            }
            finally
            {
                _viewModel.IsLoading = false;
            }
        }

        private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadUpdatesAsync();
        }

        private async void BtnDownload_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is GitHubCommit commit)
            {
                var asset = commit.DownloadableAsset ?? commit.ParentBuildAsset;
                var sha = commit.DownloadableAsset != null ? commit.ShortSha : commit.ParentBuildSha;

                if (asset != null)
                {
                    await _updateManager.DownloadAndInstallDevelopmentBuildAsync(
                        asset.DownloadUrl,
                        asset.Size,
                        sha,
                        this);
                }
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
