using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Material.Icons;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Views.Models.Monitor;
using AssetsManager.Views.Models.Shared;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class HextechChestsControl : UserControl
    {
        private const string AllTypes = "All reward types";
        private const string InitialStatus = "Fetch the chest to browse its rewards and drop odds.";
        private readonly PaginationModel<HextechReward> _pagination = new() { PageSize = 18 };
        private HextechChestModel _chest;
        private HextechReward[] _allRewards = Array.Empty<HextechReward>();
        private HextechReward[] _selectedRewards = Array.Empty<HextechReward>();
        private CancellationTokenSource _fetchCancellation;
        private CancellationTokenSource _artworkCancellation;
        private CancellationTokenSource _snapshotCancellation;
        private RewardCard[] _cards = Array.Empty<RewardCard>();
        private bool _updatingFilters;
        private string _clientTarget;
        private string _installDirectory;
        private bool _offlineCacheEnabled = true;
        private bool _chestFromSnapshot;

        internal RiotApiService RiotApiService { get; set; }
        internal LogService LogService { get; set; }
        private bool IsFetching => _fetchCancellation != null;
        public IPaginationModel Pagination => _pagination;

        public HextechChestsControl()
        {
            InitializeComponent();
            Unloaded += (_, _) =>
            {
                _fetchCancellation?.Cancel();
                _artworkCancellation?.Cancel();
                _snapshotCancellation?.Cancel();
                ClearCards();
            };
            Loaded += (_, _) =>
            {
                if (_chest != null) UpdatePage();
            };
        }

        internal void RefreshClientTarget()
        {
            string target = RiotApiService?.GetEffectiveClientType();
            string directory = RiotApiService?.GetEffectiveGameDirectory();
            if (target == _clientTarget && string.Equals(directory, _installDirectory, StringComparison.OrdinalIgnoreCase))
                return;

            _clientTarget = target;
            _installDirectory = directory;
            _fetchCancellation?.Cancel();
            _snapshotCancellation?.Cancel();
            ClearChest();
        }

        private void ClearChest()
        {
            _artworkCancellation?.Cancel();
            _chest = null;
            _selectedRewards = _allRewards = Array.Empty<HextechReward>();
            _chestFromSnapshot = false;
            _pagination.SetFullList(Array.Empty<HextechReward>());
            MainRolls.ItemsSource = null;
            BonusRolls.ItemsSource = null;
            ClearCards();
            ChestResults.IsVisible = false;
            ClientBadge.IsVisible = false;
            FetchStatus.Text = InitialStatus;
        }

        internal Task RefreshCacheAsync(bool enabled, bool isActive)
        {
            RefreshClientTarget();
            if (_offlineCacheEnabled != enabled)
            {
                _snapshotCancellation?.Cancel();
                if (!enabled && _chestFromSnapshot) ClearChest();
                _offlineCacheEnabled = enabled;
            }

            UpdateSnapshotAction();
            return enabled && isActive ? LoadSnapshotAsync(manually: false) : Task.CompletedTask;
        }

        private async void LoadSavedChest_Click(object sender, RoutedEventArgs e) => await LoadSnapshotAsync(manually: true);

        private async Task LoadSnapshotAsync(bool manually)
        {
            if (_chest != null || IsFetching || _snapshotCancellation is { IsCancellationRequested: false } ||
                string.IsNullOrEmpty(_installDirectory) || RiotApiService == null)
                return;

            using var request = new CancellationTokenSource();
            _snapshotCancellation = request;
            LoadSavedChest.IsEnabled = false;
            try
            {
                var snapshot = await RiotApiService.ReadHextechChestSnapshotAsync(_clientTarget, _installDirectory, request.Token);
                if (request.IsCancellationRequested || !IsLoaded) return;
                if (snapshot != null)
                    PresentChest(snapshot, fromSnapshot: true);
                else if (manually)
                    FetchStatus.Text = "No saved chest was found for this installation. Fetch the chest to refresh it.";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                LogService?.LogError(ex, "Failed to read the saved Hextech Chest snapshot.");
                if (manually && !request.IsCancellationRequested)
                    FetchStatus.Text = "The saved chest could not be read. Fetch the chest to refresh it.";
            }
            finally
            {
                if (ReferenceEquals(_snapshotCancellation, request))
                {
                    _snapshotCancellation = null;
                    LoadSavedChest.IsEnabled = true;
                    UpdateSnapshotAction();
                }
            }
        }

        private void UpdateSnapshotAction() =>
            LoadSavedChest.IsVisible = !_offlineCacheEnabled && _chest == null && !IsFetching &&
                !string.IsNullOrEmpty(_installDirectory) && _clientTarget != null &&
                RiotApiService?.HasHextechChestSnapshot(_clientTarget) == true;

        internal async Task FetchAsync()
        {
            if (_fetchCancellation != null || RiotApiService == null) return;

            RefreshClientTarget();
            _snapshotCancellation?.Cancel();
            using var request = new CancellationTokenSource();
            _fetchCancellation = request;
            UpdateSnapshotAction();
            FetchStatus.Text = $"Loading drop probabilities and rewards from {_clientTarget}…";
            try
            {
                var result = await RiotApiService.GetHextechChestAsync(request.Token);
                RefreshClientTarget();
                request.Token.ThrowIfCancellationRequested();
                PresentChest(result, fromSnapshot: false);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                if (FetchStatus.Text.StartsWith("Loading", StringComparison.Ordinal))
                    FetchStatus.Text = _chest == null ? InitialStatus : StatusFor(_chest, _chestFromSnapshot);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to fetch Hextech Chest data.");
                FetchStatus.Text = ex switch
                {
                    InvalidOperationException => ex.Message,
                    HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } =>
                        $"Sign in to the {_clientTarget} client and try again.",
                    _ => $"Unable to fetch chest data from {_clientTarget}. Check the client connection and retry."
                };
            }
            finally
            {
                _fetchCancellation = null;
                UpdateSnapshotAction();
            }
        }

        private void PresentChest(HextechChestModel result, bool fromSnapshot)
        {
            _chest = result;
            _allRewards = result.GetRewards(null);
            _chestFromSnapshot = fromSnapshot;
            _updatingFilters = true;
            try
            {
                var mainRolls = result.Groups.Where(group => group.Label == "Main rewards")
                    .SelectMany(group => group.Children)
                    .SelectMany(roll => roll.DropRate == 1m && roll.Children is { Length: > 0 }
                        ? roll.Children : new[] { roll })
                    .Select(roll => new OddsRow(roll)).ToArray();
                var bonusRolls = result.Groups.Where(group => group.Label == "Bonus drops")
                    .SelectMany(group => group.Children).Select(roll => new OddsRow(roll)).ToArray();
                MainRolls.ItemsSource = mainRolls;
                BonusRolls.ItemsSource = bonusRolls;
                MainRollHeading.IsVisible = MainRolls.IsVisible = mainRolls.Length > 0;
                BonusRollHeading.IsVisible = BonusRolls.IsVisible = bonusRolls.Length > 0;
                RollGroupDivider.IsVisible = MainRolls.IsVisible && BonusRolls.IsVisible;
                MainRolls.SelectedItem = null;
                BonusRolls.SelectedItem = null;
                RewardSearch.Text = string.Empty;
                RewardKind.ItemsSource = _allRewards.Select(reward => reward.Kind)
                    .Distinct(StringComparer.Ordinal).OrderBy(kind => kind).Prepend(AllTypes).ToArray();
                RewardKind.SelectedIndex = 0;
            }
            finally
            {
                _updatingFilters = false;
            }

            OddsNote.IsVisible = result.HasPityRules;
            ClientBadgeText.Text = result.ClientTarget;
            ClientBadge.IsVisible = true;
            FetchStatus.Text = StatusFor(result, fromSnapshot);
            ChestResults.IsVisible = true;
            UpdateRollSelection();
            ApplyFilters();
        }

        private string StatusFor(HextechChestModel chest, bool fromSnapshot)
        {
            if (fromSnapshot)
                return $"Saved snapshot · {chest.FetchedAt.ToLocalTime():g} · {_allRewards.Length:N0} possible rewards";
            return chest.UnavailableQueries == 0
                ? $"{_allRewards.Length:N0} possible rewards across the main and bonus rolls."
                : $"{chest.UnavailableQueries} reward lists were unavailable. The drop odds are available.";
        }

        private void Roll_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingFilters || _chest == null) return;

            var list = (ListBox)sender;
            if (list.SelectedItem != null)
            {
                _updatingFilters = true;
                try
                {
                    if (list == MainRolls) BonusRolls.SelectedItem = null;
                    else MainRolls.SelectedItem = null;
                }
                finally
                {
                    _updatingFilters = false;
                }
            }

            UpdateRollSelection();
            ApplyFilters();
        }

        private void RewardSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();
        private void RewardKind_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();

        private OddsRow SelectedRoll => MainRolls.SelectedItem as OddsRow ?? BonusRolls.SelectedItem as OddsRow;

        private void ShowAll_Click(object sender, RoutedEventArgs e)
        {
            MainRolls.SelectedItem = null;
            BonusRolls.SelectedItem = null;
        }

        private void ClearRewardFilters_Click(object sender, RoutedEventArgs e)
        {
            RewardSearch.Text = string.Empty;
            RewardKind.SelectedIndex = 0;
        }

        private void UpdateRollSelection()
        {
            var branch = SelectedRoll?.Branch;
            _selectedRewards = branch == null ? _allRewards : _chest.GetRewards(branch);
            AllRewardsButton.Classes.Set("active", branch == null);
            RollDetails.IsExpanded = false;
            RollDetails.IsVisible = branch?.Children is { Length: > 0 };
            RollDetailRows.ItemsSource = RollDetails.IsVisible ? DescribeChildren(branch).ToArray() : null;
        }

        private static IEnumerable<RollDetail> DescribeChildren(HextechDropBranch parent)
        {
            foreach (var child in parent.Children ?? Array.Empty<HextechDropBranch>())
            {
                string name = child.Quantity > 1 ? $"{child.DisplayName} ×{child.Quantity}" : child.DisplayName;
                yield return new RollDetail(name, parent.DisplayName, child.OddsText);
                foreach (var nested in DescribeChildren(child))
                    yield return nested;
            }
        }

        private void ApplyFilters()
        {
            if (_chest == null || _updatingFilters) return;

            var branch = SelectedRoll?.Branch;
            string search = RewardSearch.Text?.Trim() ?? string.Empty;
            string kind = RewardKind.SelectedItem as string ?? AllTypes;
            var rewards = _selectedRewards.Where(reward =>
                (kind == AllTypes || kind == reward.Kind) &&
                (search.Length == 0 || Matches(reward.Name, search) || Matches(reward.LocalizedName, search) || Matches(reward.LootName, search) ||
                 Matches(reward.Rarity, search) || Matches(reward.Kind, search)));
            _pagination.SetFullList(rewards, preservePage: false);
            int count = _pagination.FullList.Count;
            RewardHeading.Text = branch?.DisplayName ?? "All rewards";
            RewardSummary.Text = count == 1 ? "1 reward" : $"{count:N0} rewards";
            NoRewards.IsVisible = count == 0;
            ClearRewardFilters.IsVisible = search.Length > 0 || kind != AllTypes;
            UpdatePage();
        }

        private static bool Matches(string value, string search) => value != null &&
            CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        internal void ChangePage(bool next)
        {
            if (next) _pagination.NextPage();
            else _pagination.PreviousPage();
            UpdatePage();
        }

        private void UpdatePage()
        {
            _artworkCancellation?.Cancel();
            ClearCards();
            _cards = _pagination.PagedItems.Select(reward => new RewardCard(reward, null)).ToArray();
            RewardCards.ItemsSource = _cards;
            RewardScroll.Offset = default;
            if (_chest != null && _cards.Any(card => card.Reward.ArtworkPath != null))
                _ = LoadArtworkAsync(_chest.InstallDirectory, _cards);
        }

        private async Task LoadArtworkAsync(string directory, RewardCard[] cards)
        {
            using var request = new CancellationTokenSource();
            _artworkCancellation = request;
            try
            {
                await Task.Delay(150, request.Token);
                var bytes = await RiotApiService.ReadHextechArtworkAsync(directory,
                    cards.Select(card => card.Reward.ArtworkPath), request.Token);
                var images = await Task.Run(() => cards.Select(card =>
                {
                    string path = card.Reward.ArtworkPath;
                    if (path == null || !bytes.TryGetValue(path, out var data)) return card;
                    try
                    {
                        using var stream = new MemoryStream(data);
                        return new RewardCard(card.Reward, Bitmap.DecodeToWidth(stream, 336));
                    }
                    catch (Exception ex)
                    {
                        LogService?.LogDebug($"Hextech artwork could not be decoded: {ex.Message}");
                        return card;
                    }
                }).ToArray());

                if (request.IsCancellationRequested)
                {
                    foreach (var card in images) card.Artwork?.Dispose();
                    return;
                }

                _cards = images;
                RewardCards.ItemsSource = _cards;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to load local Hextech Chest artwork.");
            }
            finally
            {
                if (ReferenceEquals(_artworkCancellation, request)) _artworkCancellation = null;
            }
        }

        private void ClearCards()
        {
            RewardCards.ItemsSource = null;
            foreach (var card in _cards) card.Artwork?.Dispose();
            _cards = Array.Empty<RewardCard>();
        }

        private sealed record RewardCard(HextechReward Reward, Bitmap Artwork)
        {
            public string Name => Reward.Name;
            public string Details => string.IsNullOrEmpty(Reward.Rarity) ? Reward.Kind : $"{Reward.Kind} · {Reward.Rarity}";
            public bool HasArtwork => Artwork != null;
            public bool IsPortraitArtwork => HasArtwork && Reward.Kind is "Skin shard" or "Permanent skin";
            public bool IsIconArtwork => HasArtwork && !IsPortraitArtwork;
            public MaterialIconKind Icon => GetRewardIcon(Reward.Kind);
        }

        private sealed record OddsRow(HextechDropBranch Branch)
        {
            public string Name => Branch.DisplayName;
            public string Odds => Branch.OddsText;
            public MaterialIconKind Icon => GetRewardIcon(Name);
        }

        private sealed record RollDetail(string Name, string Parent, string Odds);

        private static MaterialIconKind GetRewardIcon(string name)
        {
            if (name.Contains("Mythic", StringComparison.OrdinalIgnoreCase)) return MaterialIconKind.DiamondStone;
            if (name.Contains("Ward", StringComparison.OrdinalIgnoreCase)) return MaterialIconKind.EyeOutline;
            if (name.Contains("Champion", StringComparison.OrdinalIgnoreCase)) return MaterialIconKind.AccountOutline;
            if (name.Contains("Emote", StringComparison.OrdinalIgnoreCase)) return MaterialIconKind.EmoticonOutline;
            if (name.Contains("skin", StringComparison.OrdinalIgnoreCase) || name.Contains("icon", StringComparison.OrdinalIgnoreCase))
                return MaterialIconKind.ImageOutline;
            return MaterialIconKind.TreasureChest;
        }
    }
}
