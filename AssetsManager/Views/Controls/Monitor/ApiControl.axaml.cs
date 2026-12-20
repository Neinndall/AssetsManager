using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Views.Controls.Monitor
{
    public partial class ApiControl : UserControl
    {
        public RiotApiService RiotApiService { get; set; }
        public AppSettings AppSettings { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public LogService LogService { get; set; }
        public DirectoriesCreator DirectoriesCreator { get; set; }
        public AssetCatalogService CatalogService { get; set; }
        public AssetDownloader AssetDownloader { get; set; }

        private readonly ApiModel _viewModel = new();
        private readonly DispatcherTimer _lcuConnectionTimer = new() { Interval = TimeSpan.FromSeconds(2) };
        private Task _cachedDataLoadTask;
        private bool _isSyncingBrowserSelection;
        private bool _isPollingLcu;
        private bool _salesLoadedFromCache;
        private bool _mythicLoadedFromCache;
        private bool _passesLoadedFromCache;
        private int _activeApiTab;

        public ApiModel ViewModel => _viewModel;

        public ApiControl()
        {
            InitializeComponent();
            DataContext = _viewModel;
            HextechChests.Pagination.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(HextechChests.Pagination.TotalPages))
                    UpdateHextechPaginationVisibility();
            };

            Loaded += ApiControl_Loaded;
            Unloaded += ApiControl_Unloaded;

            PassListControl.AddHandler(DragDrop.DragOverEvent, RewardImage_DragOver);
            PassListControl.AddHandler(DragDrop.DropEvent, RewardImage_Drop);
        }

        private async void ApiControl_Loaded(object sender, RoutedEventArgs e)
        {
            HextechChests.RiotApiService = RiotApiService;
            HextechChests.LogService = LogService;
            await RefreshHextechCacheAsync();
            CdnCatalogControl.CatalogService = CatalogService;
            CdnCatalogControl.AssetDownloader = AssetDownloader;
            CdnCatalogControl.AppSettings = AppSettings;
            CdnCatalogControl.LogService = LogService;
            CdnCatalogControl.CustomMessageBoxService = CustomMessageBoxService;

            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;

            _lcuConnectionTimer.Tick -= LcuConnectionTimer_Tick;
            _lcuConnectionTimer.Tick += LcuConnectionTimer_Tick;

            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
                AppSettings.ConfigurationSaved += OnConfigurationSaved;
            }

            UpdateAuthenticationStatus();
            if (RiotApiService != null)
            {
                bool connected = await RiotApiService.ReadLockfileAsync(false);
                UpdateConnectionStatus(connected);
                if (connected) _lcuConnectionTimer.Start();
            }

            await EnsureCachedDataLoadedAsync();
            UpdateApiStates();
        }

        private void ApiControl_Unloaded(object sender, RoutedEventArgs e)
        {
            _lcuConnectionTimer.Stop();
            _lcuConnectionTimer.Tick -= LcuConnectionTimer_Tick;
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;

            if (AppSettings != null)
            {
                AppSettings.ConfigurationSaved -= OnConfigurationSaved;
            }
        }

        private Task EnsureCachedDataLoadedAsync()
        {
            if (AppSettings?.ApiSettings?.OfflineCachePersistence == false || DirectoriesCreator == null)
            {
                return Task.CompletedTask;
            }
            return _cachedDataLoadTask ??= LoadCachedDataOnceAsync();
        }

        private async Task LoadCachedDataOnceAsync()
        {
            await Task.WhenAll(
                LoadSalesCacheAsync(),
                LoadMythicShopCacheAsync(),
                LoadPassRewardsCacheAsync(),
                LoadAvailablePassesAsync()
            );
            await Dispatcher.UIThread.InvokeAsync(UpdateApiStates);
        }

        private async void OnConfigurationSaved(object sender, EventArgs e)
        {
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await RefreshHextechCacheAsync();
                UpdateAuthenticationStatus();

                if (RiotApiService != null)
                {
                    RiotApiService.InvalidateMetadata();
                    bool connected = await RiotApiService.ReadLockfileAsync(false);
                    UpdateConnectionStatus(connected);
                    if (connected) _lcuConnectionTimer.Start();
                }

                if (AppSettings?.ApiSettings?.OfflineCachePersistence == false)
                {
                    _cachedDataLoadTask = null;
                    if (_salesLoadedFromCache)
                    {
                        ViewModel.SetFullSalesCatalog(Enumerable.Empty<CatalogItem>());
                        _salesLoadedFromCache = false;
                    }
                    if (_mythicLoadedFromCache)
                    {
                        ViewModel.MythicShopCategories.Clear();
                        _mythicLoadedFromCache = false;
                    }
                    if (_passesLoadedFromCache)
                    {
                        ViewModel.PassRewards.Clear();
                        _passesLoadedFromCache = false;
                    }
                }
                else
                {
                    await EnsureCachedDataLoadedAsync();
                }

                UpdateApiStates();

                if (ViewModel.Paginator.FullList.Count > 0)
                {
                    _ = ExtractSkinImagesInBackgroundAsync(ViewModel.Paginator.FullList, "sales");
                }

                if (ViewModel.MythicShopCategories.Count > 0)
                {
                    var allMythic = ViewModel.MythicShopCategories.SelectMany(c => c.Items).ToList();
                    if (allMythic.Count > 0)
                    {
                        _ = ExtractSkinImagesInBackgroundAsync(allMythic, "mythic");
                    }
                }
            });
        }

        internal static bool IsActiveRpSkinSale(CatalogItem item)
        {
            return item != null
                && item.InventoryType == "CHAMPION_SKIN"
                && item.SubInventoryType != "RECOLOR"
                && item.Sale != null
                && item.Sale.Rp > 0
                && item.Sale.PercentOff > 0;
        }

        private async Task LoadSalesCacheAsync()
        {
            string filePath = Path.Combine(DirectoriesCreator.ApiCachePath, "sales.json");
            if (!File.Exists(filePath)) return;

            try
            {
                string json = await File.ReadAllTextAsync(filePath);
                var catalog = await Task.Run(() => JsonSerializer.Deserialize<SalesCatalog>(json));
                if (catalog?.Catalog != null)
                {
                    var salesItems = catalog.Catalog
                        .Where(IsActiveRpSkinSale)
                        .ToList();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        ViewModel.SetFullSalesCatalog(salesItems);
                        _salesLoadedFromCache = true;
                        UpdateApiStates();
                    });
                    _ = ExtractSkinImagesInBackgroundAsync(salesItems, "sales");
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to load sales cache."); }
        }

        private async Task LoadMythicShopCacheAsync()
        {
            string filePath = Path.Combine(DirectoriesCreator.ApiCachePath, "mythic_shop.json");
            if (!File.Exists(filePath)) return;

            try
            {
                string json = await File.ReadAllTextAsync(filePath);
                var response = await Task.Run(() => JsonSerializer.Deserialize<MythicShopResponse>(json));
                if (response != null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        ProcessMythicShopData(response);
                        _mythicLoadedFromCache = true;
                    });
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to load mythic shop cache."); }
        }

        private async Task LoadPassRewardsCacheAsync()
        {
            string progPath = Path.Combine(DirectoriesCreator.ApiCachePath, "pass_progression.json");
            string rewardsPath = Path.Combine(DirectoriesCreator.ApiCachePath, "pass_rewards.json");
            if (!File.Exists(progPath) || !File.Exists(rewardsPath)) return;

            try
            {
                var progJson = await File.ReadAllTextAsync(progPath);
                var rewardsJson = await File.ReadAllTextAsync(rewardsPath);
                var prog = await Task.Run(() => JsonSerializer.Deserialize<ProgressionResponse>(progJson));
                var rewards = await Task.Run(() => JsonSerializer.Deserialize<RewardsResponse>(rewardsJson));
                if (prog != null && rewards != null)
                {
                    await ProcessPassRewardsDataAsync(prog, rewards);
                    _passesLoadedFromCache = true;
                }
            }
            catch (Exception ex) { LogService?.LogError(ex, "Failed to load pass rewards cache."); }
        }

        private async Task LoadAvailablePassesAsync(string passToSelect = null)
        {
            if (DirectoriesCreator == null) return;

            var passNames = await Task.Run(() =>
            {
                if (!Directory.Exists(DirectoriesCreator.ApiCachePath)) return new List<string>();
                var files = Directory.GetFiles(DirectoriesCreator.ApiCachePath, "*_progression.json");
                return files
                    .Select(f => PathUtils.CleanPassName(Path.GetFileName(f).Replace("_progression.json", ""), forUI: true))
                    .Distinct()
                    .ToList();
            });

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                string targetSelection = passToSelect ?? ViewModel.SelectedPass;
                _isSyncingBrowserSelection = true;
                try
                {
                    ViewModel.AvailablePasses.Clear();
                    foreach (var name in passNames) ViewModel.AvailablePasses.Add(name);

                    if (!string.IsNullOrEmpty(targetSelection) && ViewModel.AvailablePasses.Contains(targetSelection))
                    {
                        ViewModel.SelectedPass = targetSelection;
                    }
                }
                finally
                {
                    _isSyncingBrowserSelection = false;
                }
            });
        }

        private string FindPassNameByTrackId(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId) || DirectoriesCreator == null || !Directory.Exists(DirectoriesCreator.ApiCachePath))
                return null;

            try
            {
                var files = Directory.GetFiles(DirectoriesCreator.ApiCachePath, "*_progression.json");
                foreach (var file in files)
                {
                    var json = File.ReadAllText(file);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("id", out var idProp) &&
                        string.Equals(idProp.GetString(), trackId.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        string baseName = Path.GetFileName(file).Replace("_progression.json", "");
                        return PathUtils.CleanPassName(baseName, forUI: true);
                    }
                }
            }
            catch { /* Ignore malformed cache files */ }

            return null;
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ApiModel.ManualPassId) || _isSyncingBrowserSelection) return;

            string currentId = ViewModel.ManualPassId?.Trim();
            if (string.IsNullOrEmpty(currentId))
            {
                _isSyncingBrowserSelection = true;
                try { ViewModel.SelectedPass = null; }
                finally { _isSyncingBrowserSelection = false; }
                return;
            }

            string matchingPass = FindPassNameByTrackId(currentId);
            if (!string.IsNullOrEmpty(matchingPass) && ViewModel.AvailablePasses.Contains(matchingPass))
            {
                if (ViewModel.SelectedPass != matchingPass)
                    ViewModel.SelectedPass = matchingPass;
            }
            else if (ViewModel.SelectedPass != null)
            {
                _isSyncingBrowserSelection = true;
                try { ViewModel.SelectedPass = null; }
                finally { _isSyncingBrowserSelection = false; }
            }
        }

        private async void LcuConnectionTimer_Tick(object sender, EventArgs e)
        {
            if (RiotApiService == null || _isPollingLcu) return;
            _isPollingLcu = true;
            try
            {
                bool connected = await RiotApiService.ReadLockfileAsync(false);
                if (connected != ViewModel.IsConnected)
                {
                    UpdateConnectionStatus(connected);
                }
                if (!connected) _lcuConnectionTimer.Stop();
            }
            finally { _isPollingLcu = false; }
        }

        private void UpdateConnectionStatus(bool connected)
        {
            ViewModel.IsConnected = connected;
            ViewModel.StatusText = connected ? $"Connected ({RiotApiService?.GetEffectiveClientType()})" : "Disconnected";
            ViewModel.StatusColor = new SolidColorBrush(Color.Parse(connected ? "#34D399" : "#F87171"));
            ViewModel.ButtonContent = connected ? "Reconnect" : "Connect";
            if (!connected && AppSettings?.ApiSettings != null)
            {
                AppSettings.ApiSettings.Token = new TokenInfo();
                UpdateAuthenticationStatus();
            }
        }

        private void UpdateAuthenticationStatus()
        {
            bool hasToken = AppSettings?.ApiSettings?.Token != null
                && !string.IsNullOrEmpty(AppSettings.ApiSettings.Token.Jwt)
                && AppSettings.ApiSettings.Token.Expiration > DateTime.UtcNow;
            ViewModel.IsAuthenticated = hasToken;
            ViewModel.AuthenticationStatusText = hasToken ? "Authenticated" : "Not Authenticated";
            ViewModel.AuthenticationStatusColor = new SolidColorBrush(Color.Parse(hasToken ? "#34D399" : "#F59E0B"));
            ViewModel.AuthButtonContent = hasToken ? "Refresh Token" : "Authenticate";
            ViewModel.Update(AppSettings);
        }

        private async void ConnectLcu_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                if (AppSettings?.ApiSettings != null)
                {
                    AppSettings.ApiSettings.Token = new TokenInfo();
                    UpdateAuthenticationStatus();
                }

                bool connected = await RiotApiService.ReadLockfileAsync(true);
                UpdateConnectionStatus(connected);
                if (connected)
                {
                    _lcuConnectionTimer.Stop();
                    _lcuConnectionTimer.Start();
                }
                else
                {
                    _lcuConnectionTimer.Stop();
                }
            }
            finally { ViewModel.IsBusy = false; }
        }

        private async void Authenticate_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            ViewModel.IsBusy = true;
            try
            {
                await RiotApiService.AuthenticateForUiDisplayAsync();
                UpdateAuthenticationStatus();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "API authentication failed.");
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                CustomMessageBoxService?.ShowError("Authentication", ex.Message, owner);
            }
            finally { ViewModel.IsBusy = false; }
        }

        private async void FetchSales_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            LogService?.Log("Starting sales fetch process...");
            ViewModel.IsBusy = true;
            try
            {
                var catalog = await RiotApiService.GetSalesCatalogAsync();
                UpdateAuthenticationStatus();

                if (catalog?.Catalog != null)
                {
                    var salesOnly = catalog.Catalog
                        .Where(IsActiveRpSkinSale)
                        .ToList();

                    ViewModel.SetFullSalesCatalog(salesOnly);
                    _salesLoadedFromCache = false;
                    UpdateApiStates();

                    if (salesOnly.Count > 0)
                    {
                        LogService?.LogSuccess($"Loaded {salesOnly.Count} active skin sales.");
                        _ = ExtractSkinImagesInBackgroundAsync(salesOnly, "sales");
                    }
                    else
                    {
                        LogService?.LogWarning("Sales data was retrieved, but it contains no active skin sales (common on PBE).");
                    }
                }
                else
                {
                    var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                    CustomMessageBoxService?.ShowError("Sales Catalog", "Could not retrieve sales data.", owner);
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to fetch store sales.");
            }
            finally { ViewModel.IsBusy = false; }
        }

        private async void FetchMythicShop_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            LogService?.Log("Starting Mythic Shop fetch process...");
            ViewModel.IsBusy = true;
            try
            {
                var response = await RiotApiService.GetMythicShopResponseAsync();
                UpdateAuthenticationStatus();

                if (response != null)
                {
                    ProcessMythicShopData(response);
                    _mythicLoadedFromCache = false;
                }
                else
                {
                    var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                    CustomMessageBoxService?.ShowError("Mythic Shop", "Could not retrieve Mythic Shop data.", owner);
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to fetch Mythic Shop.");
            }
            finally { ViewModel.IsBusy = false; }
        }

        private void ProcessMythicShopData(MythicShopResponse mythicShopResponse)
        {
            if (mythicShopResponse?.Data == null)
            {
                LogService?.LogWarning("Mythic Shop data is null or invalid.");
                return;
            }

            var categories = MythicShopParser.Parse(mythicShopResponse);
            ViewModel.MythicShopCategories.ReplaceRange(categories);
            UpdateApiStates();

            var allItems = categories.SelectMany(c => c.Items).ToList();
            LogService?.LogSuccess($"Loaded {categories.Count} Mythic Shop categories ({allItems.Count} items).");
            if (allItems.Count > 0)
            {
                _ = ExtractSkinImagesInBackgroundAsync(allItems, "mythic");
            }
        }

        private async Task ExtractSkinImagesInBackgroundAsync<T>(IEnumerable<T> items, string subDir)
        {
            if (RiotApiService == null) return;
            var snapshot = items.ToList();

            await Task.Run(async () =>
            {
                foreach (var item in snapshot)
                {
                    try
                    {
                        string name = item switch
                        {
                            CatalogItem c => c.Name,
                            MythicShopModel m => m.Name,
                            _ => null
                        };
                        string contentId = item is MythicShopModel mythicItem ? mythicItem.ItemId : null;
                        int? skinId = item is CatalogItem catalogItem && catalogItem.ItemId > 0 ? catalogItem.ItemId : null;
                        if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(contentId) && !skinId.HasValue) continue;

                        var assetPath = await RiotApiService.GetMythicAssetPathAsync(name, contentId, skinId);
                        string resolvedName = !string.IsNullOrEmpty(contentId) && name != null && name.Contains('_')
                            ? RiotApiService.TryGetDisplayNameByContentId(contentId)
                            : null;

                        string localPath = !string.IsNullOrEmpty(assetPath)
                            ? await RiotApiService.ExtractMythicIconAsync(assetPath, subDir)
                            : null;

                        if (string.IsNullOrEmpty(localPath) && string.IsNullOrEmpty(resolvedName)) continue;

                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (item is CatalogItem c && !string.IsNullOrEmpty(localPath)) c.ImagePath = localPath;
                            else if (item is MythicShopModel m)
                            {
                                if (!string.IsNullOrEmpty(resolvedName)) m.Name = resolvedName;
                                if (!string.IsNullOrEmpty(localPath)) m.ImagePath = localPath;
                            }
                        });
                    }
                    catch { /* Silent skip for individual items */ }
                }
            });
        }

        private async void PickHubPass_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null || sender is not Control anchor) return;

            BtnPickHubPass.IsEnabled = false;
            try
            {
                var passes = await RiotApiService.GetEventHubPassesAsync();
                var utcNow = DateTimeOffset.UtcNow;
                string currentId = ViewModel.ManualPassId?.Trim();

                var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
                var contentStack = new StackPanel { Spacing = 0 };

                // Header
                var headerGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Margin = new Thickness(8, 4, 8, 6)
                };
                var headerTitle = new TextBlock
                {
                    Text = "EVENT-HUB PASSES",
                    FontSize = 10,
                    FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse("#64748B")),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(headerTitle, 0);
                headerGrid.Children.Add(headerTitle);

                var countBadge = new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#111827")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#1E293B")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 1),
                    Child = new TextBlock
                    {
                        Text = passes.Count.ToString(),
                        FontSize = 10,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#94A3B8"))
                    }
                };
                Grid.SetColumn(countBadge, 1);
                headerGrid.Children.Add(countBadge);
                contentStack.Children.Add(headerGrid);

                contentStack.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.Parse("#1C2433")),
                    Margin = new Thickness(4, 0, 4, 4)
                });

                if (passes.Count == 0)
                {
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = "No passes found in event-hub.json",
                        FontSize = 11.5,
                        Foreground = new SolidColorBrush(Color.Parse("#64748B")),
                        Margin = new Thickness(10, 10)
                    });
                }
                else
                {
                    var listStack = new StackPanel { Spacing = 2 };

                    foreach (var pass in passes)
                    {
                        string displayName = PathUtils.CleanPassName(pass.Name, forUI: true);
                        if (string.IsNullOrWhiteSpace(displayName)) displayName = pass.Name;

                        bool isSelected = !string.IsNullOrEmpty(currentId)
                            && string.Equals(pass.Id, currentId, StringComparison.OrdinalIgnoreCase);

                        string status = pass.GetStatusLabel(utcNow);
                        (string bg, string border, string fg) = status switch
                        {
                            "Active" => ("#0D2820", "#1A4D3E", "#34D399"),
                            "Upcoming" => ("#0F2744", "#1E4D8C", "#38BDF8"),
                            _ => ("#111622", "#1E293B", "#64748B")
                        };

                        var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                        var nameText = new TextBlock
                        {
                            Text = displayName,
                            FontSize = 12,
                            FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Medium,
                            Foreground = new SolidColorBrush(Color.Parse(isSelected ? "#38BDF8" : "#F1F5F9")),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 10, 0)
                        };
                        Grid.SetColumn(nameText, 0);
                        rowGrid.Children.Add(nameText);

                        var statusPill = new Border
                        {
                            Background = new SolidColorBrush(Color.Parse(bg)),
                            BorderBrush = new SolidColorBrush(Color.Parse(border)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(5),
                            Padding = new Thickness(6, 1.5),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = status,
                                FontSize = 9.5,
                                FontWeight = FontWeight.Bold,
                                Foreground = new SolidColorBrush(Color.Parse(fg))
                            }
                        };
                        Grid.SetColumn(statusPill, 1);
                        rowGrid.Children.Add(statusPill);

                        var itemButton = new Button
                        {
                            Classes = { "ghost" },
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            Padding = new Thickness(8, 7),
                            CornerRadius = new CornerRadius(7),
                            Content = rowGrid
                        };
                        if (isSelected)
                        {
                            itemButton.Background = new SolidColorBrush(Color.Parse("#0D1929"));
                        }

                        ToolTip.SetTip(itemButton, pass.Id);
                        var selectedPass = pass;
                        var selectedLabel = displayName;
                        itemButton.Click += (_, _) =>
                        {
                            flyout.Hide();
                            ViewModel.ManualPassId = selectedPass.Id;
                            LogService?.Log($"Selected pass from event-hub.json: {selectedLabel} ({selectedPass.Id})");
                        };
                        listStack.Children.Add(itemButton);
                    }

                    contentStack.Children.Add(new ScrollViewer
                    {
                        MaxHeight = 280,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = listStack
                    });

                    if (!string.IsNullOrEmpty(currentId))
                    {
                        contentStack.Children.Add(new Border
                        {
                            Height = 1,
                            Background = new SolidColorBrush(Color.Parse("#1C2433")),
                            Margin = new Thickness(4, 4, 4, 4)
                        });

                        var clearButton = new Button
                        {
                            Classes = { "ghost" },
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Center,
                            Padding = new Thickness(8, 6),
                            CornerRadius = new CornerRadius(7),
                            Content = new TextBlock
                            {
                                Text = "Clear (Auto-discover active pass)",
                                FontSize = 11,
                                FontWeight = FontWeight.Medium,
                                Foreground = new SolidColorBrush(Color.Parse("#94A3B8"))
                            }
                        };
                        clearButton.Click += (_, _) =>
                        {
                            flyout.Hide();
                            ViewModel.ManualPassId = string.Empty;
                        };
                        contentStack.Children.Add(clearButton);
                    }
                }

                flyout.Content = new Border
                {
                    Width = 296,
                    Background = new SolidColorBrush(Color.Parse("#0E131D")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#1C2433")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(6),
                    BoxShadow = BoxShadows.Parse("0 10 28 0 #99000000"),
                    Child = contentStack
                };

                flyout.ShowAt(anchor);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to load passes from event-hub.json.");
            }
            finally
            {
                BtnPickHubPass.IsEnabled = !ViewModel.IsBusy;
            }
        }

        private async void FetchPass_Click(object sender, RoutedEventArgs e)
        {
            if (RiotApiService == null) return;
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            ViewModel.IsBusy = true;

            try
            {
                string eventId = ViewModel.ManualPassId?.Trim();
                string eventName = null;

                if (string.IsNullOrEmpty(eventId))
                {
                    var active = await RiotApiService.GetActivePassGroupIdAsync();
                    eventId = active.Id;
                    eventName = active.Name;

                    if (string.IsNullOrEmpty(eventId))
                    {
                        CustomMessageBoxService?.ShowError("Event Passes", "Could not find an active pass event ID.", owner);
                        return;
                    }
                }
                else
                {
                    eventName = await RiotApiService.GetPassNameFromHubAsync(eventId);
                }

                LogService?.Log("Starting pass rewards fetch process...");
                var (progressionJson, statusCode) = await RiotApiService.GetPassRewardsProgressionAsync(eventId, eventName);
                UpdateAuthenticationStatus();

                if (string.IsNullOrEmpty(progressionJson))
                {
                    if (statusCode != HttpStatusCode.NotFound)
                    {
                        string detail = statusCode.HasValue ? $"Server returned status: {statusCode.Value}" : "The server response was empty or unreachable.";
                        CustomMessageBoxService?.ShowError("Event Passes", $"Could not retrieve pass progression.\n\n{detail}", owner);
                    }
                    return;
                }

                string rewardsJson = await RiotApiService.GetPassRewardsRewardsAsync();
                if (string.IsNullOrEmpty(rewardsJson))
                {
                    CustomMessageBoxService?.ShowError("Event Passes", "Could not retrieve pass rewards catalog from the server.", owner);
                    return;
                }

                var progression = await Task.Run(() => JsonSerializer.Deserialize<ProgressionResponse>(progressionJson));
                var rewardsResponse = await Task.Run(() => JsonSerializer.Deserialize<RewardsResponse>(rewardsJson));

                if (progression != null && rewardsResponse != null)
                {
                    await ProcessPassRewardsDataAsync(progression, rewardsResponse);
                    _passesLoadedFromCache = false;

                    string passToSelect = FindPassNameByTrackId(progression.Id)
                        ?? (!string.IsNullOrEmpty(eventName)
                            ? PathUtils.CleanPassName(eventName, forUI: true)
                            : PathUtils.CleanPassName(progression.Name, forUI: true));

                    await LoadAvailablePassesAsync(passToSelect);
                    LogService?.LogSuccess($"Loaded {ViewModel.PassRewards.Count} Event Pass rewards.");
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to fetch Event Pass.");
                CustomMessageBoxService?.ShowError("Event Passes", ex.Message, owner);
            }
            finally
            {
                ViewModel.IsBusy = false;
                UpdateAuthenticationStatus();
            }
        }

        private async void PassBrowser_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingBrowserSelection) return;
            if (ViewModel.SelectedPass == null || DirectoriesCreator == null) return;

            string cleanName = PathUtils.CleanPassName(ViewModel.SelectedPass.Replace(" ", "_"));
            string progPath = Path.Combine(DirectoriesCreator.ApiCachePath, $"{cleanName}_progression.json");
            if (!File.Exists(progPath)) return;

            try
            {
                var progJson = await File.ReadAllTextAsync(progPath);
                var prog = await Task.Run(() => JsonSerializer.Deserialize<ProgressionResponse>(progJson));

                if (prog != null && !string.IsNullOrEmpty(prog.Id))
                {
                    _isSyncingBrowserSelection = true;
                    try { ViewModel.ManualPassId = prog.Id; }
                    finally { _isSyncingBrowserSelection = false; }
                }

                string rewardsPath = Path.Combine(DirectoriesCreator.ApiCachePath, "pass_rewards.json");
                if (File.Exists(rewardsPath))
                {
                    var rewardsJson = await File.ReadAllTextAsync(rewardsPath);
                    var rewards = await Task.Run(() => JsonSerializer.Deserialize<RewardsResponse>(rewardsJson));
                    if (prog != null && rewards != null)
                    {
                        await ProcessPassRewardsDataAsync(prog, rewards);
                        _passesLoadedFromCache = true;
                        LogService?.LogSuccess($"Loaded cached pass: {ViewModel.SelectedPass}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to load pass from browser selection.");
            }
        }

        private async Task ProcessPassRewardsDataAsync(ProgressionResponse progression, RewardsResponse rewardsResponse)
        {
            if (progression?.Milestones == null || rewardsResponse?.Data == null) return;

            var rewardGroupsMap = rewardsResponse.Data.ToDictionary(g => g.Id, g => g);
            var passRewards = new List<PassRewardModel>();
            var processedKeys = new HashSet<string>();
            var rewardUrlMap = new List<(PassRewardModel Model, string Url)>();

            foreach (var milestone in progression.Milestones)
            {
                if (milestone.Properties == null || !milestone.Properties.TryGetValue("REWARD_GROUP_ID", out var rewardGroupIdObj))
                    continue;

                string rewardGroupId = rewardGroupIdObj.ToString();
                string translatedLevel = TranslateMilestoneName(milestone.Name);
                string key = $"{translatedLevel}-{rewardGroupId}";
                if (processedKeys.Contains(key)) continue;

                if (rewardGroupsMap.TryGetValue(rewardGroupId, out var rewardGroup) && rewardGroup.Rewards != null)
                {
                    foreach (var reward in rewardGroup.Rewards)
                    {
                        if (reward.Media == null || string.IsNullOrEmpty(reward.Media.IconUrl))
                            continue;

                        string title = reward.Localizations?.Title ?? string.Empty;
                        string details = reward.Localizations?.Details ?? string.Empty;
                        string rawUrl = reward.Media.IconUrl;
                        string initialIconPath = null;

                        if (DirectoriesCreator != null && !string.IsNullOrEmpty(rawUrl))
                        {
                            string cached = Path.Combine(DirectoriesCreator.ApiCacheRewardsPath, Path.GetFileName(rawUrl));
                            if (File.Exists(cached)) initialIconPath = cached;
                        }

                        string transformedTitle = TransformTitle(title, reward.Quantity);
                        var model = new PassRewardModel
                        {
                            Level = translatedLevel,
                            Title = transformedTitle,
                            OriginalTitle = transformedTitle,
                            Details = details,
                            IconUrl = initialIconPath,
                            OriginalIconUrl = initialIconPath,
                            Quantity = reward.Quantity,
                            IsFree = milestone.Name.Contains("_Free", StringComparison.OrdinalIgnoreCase)
                                  || !milestone.Name.Contains("_Pass", StringComparison.OrdinalIgnoreCase)
                        };

                        passRewards.Add(model);
                        if (!string.IsNullOrEmpty(rawUrl))
                        {
                            rewardUrlMap.Add((model, rawUrl));
                        }

                        processedKeys.Add(key);
                        break;
                    }
                }
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ViewModel.PassRewards.ReplaceRange(passRewards);
                UpdateApiStates();
            });

            var urlsToExtract = rewardUrlMap
                .Where(x => x.Model.IconUrl == null)
                .Select(x => x.Url)
                .Distinct()
                .ToList();

            if (urlsToExtract.Count == 0 || RiotApiService == null) return;

            _ = Task.Run(async () =>
            {
                try
                {
                    await RiotApiService.ExtractRewardIconsBatchAsync(urlsToExtract, async (originalUrl, localPath) =>
                    {
                        var targets = rewardUrlMap.Where(x => x.Url == originalUrl).Select(x => x.Model).ToList();
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            foreach (var target in targets)
                            {
                                target.IconUrl = localPath;
                                if (string.IsNullOrEmpty(target.OriginalIconUrl))
                                    target.OriginalIconUrl = localPath;
                            }
                        });
                    });
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Failed to background extract rewards icons.");
                }
            });
        }

        private static string TranslateMilestoneName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;

            var miniEventMatch = Regex.Match(name, @"^(\d{4})\s+Season\s+(\d+)\s+(.+)\s+Milestone\s+(\d+)", RegexOptions.IgnoreCase);
            if (miniEventMatch.Success)
            {
                string year = miniEventMatch.Groups[1].Value.Substring(2);
                string season = miniEventMatch.Groups[2].Value;
                string eventName = miniEventMatch.Groups[3].Value.Trim();
                string milestone = miniEventMatch.Groups[4].Value;
                return $"{eventName} Milestone {milestone} - S{year}-S{season}";
            }

            if (name.Contains("Milestone", StringComparison.OrdinalIgnoreCase))
            {
                int index = name.IndexOf("Milestone", StringComparison.OrdinalIgnoreCase);
                string levelPart = name.Substring(index + "Milestone".Length).Trim();
                var match = Regex.Match(levelPart, @"^(\d+)");
                if (match.Success)
                {
                    string levelNumber = match.Groups[1].Value.TrimStart('0');
                    if (string.IsNullOrEmpty(levelNumber)) levelNumber = "0";
                    return $"Level {levelNumber}";
                }
            }

            return name;
        }

        internal static string TransformTitle(string title, long quantity)
        {
            if (string.IsNullOrEmpty(title)) return title;

            var match = Regex.Match(title, @"rewards_title_Reward_(\w+)_(\d+)");
            if (match.Success && match.Groups[1].Value.Equals("BE", StringComparison.OrdinalIgnoreCase))
            {
                return $"{match.Groups[2].Value} Blue Essence";
            }

            return title;
        }

        #region Pass Rewards In-Place Editing

        private async void ChangeRewardImage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not PassRewardModel model) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var startLocation = await top.StorageProvider.TryGetStartLocationAsync(
                DirectoriesCreator?.AssetsDownloadedPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Select Reward Image for {model.Level}",
                AllowMultiple = false,
                SuggestedStartLocation = startLocation,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Image Files") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } }
                }
            });

            if (files.Count > 0)
            {
                string path = files[0].TryGetLocalPath() ?? files[0].Path.LocalPath;
                if (!string.IsNullOrEmpty(path)) model.IconUrl = path;
            }
        }

        private void RevertReward_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not PassRewardModel model) return;
            if (!string.IsNullOrEmpty(model.OriginalTitle)) model.Title = model.OriginalTitle;
            if (!string.IsNullOrEmpty(model.OriginalIconUrl)) model.IconUrl = model.OriginalIconUrl;
        }

        private void RewardTitle_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
                e.Handled = true;
            }
        }

        private void RewardImage_DragOver(object sender, DragEventArgs e)
        {
            e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void RewardImage_Drop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetFiles();
            if (files == null) return;

            var model = FindRewardModel(e.Source as Visual);
            if (model == null) return;

            foreach (var file in files)
            {
                string path = file.TryGetLocalPath() ?? file.Path.LocalPath;
                if (string.IsNullOrEmpty(path)) continue;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".png" or ".jpg" or ".jpeg")
                {
                    model.IconUrl = path;
                    e.Handled = true;
                    break;
                }
            }
        }

        private static PassRewardModel FindRewardModel(Visual visual)
        {
            while (visual != null)
            {
                if (visual is StyledElement se && se.DataContext is PassRewardModel model)
                    return model;
                visual = visual.GetVisualParent();
            }
            return null;
        }

        #endregion

        #region Tab Switching & CDN Actions

        private void SelectApiTab(int index)
        {
            _activeApiTab = index;
            SetPillActive(BtnTabSales, index == 0);
            SetPillActive(BtnTabMythic, index == 1);
            SetPillActive(BtnTabPasses, index == 2);
            SetPillActive(BtnTabCdn, index == 3);
            SetPillActive(BtnTabHextech, index == 4);

            PassConfigCard.IsVisible = index == 2;
            ActionsSales.IsVisible = index == 0;
            ActionsMythic.IsVisible = index == 1;
            ActionsPasses.IsVisible = index == 2;
            ActionsCdn.IsVisible = index == 3;
            ActionsHextech.IsVisible = index == 4;

            PanelSales.IsVisible = index == 0;
            PanelMythic.IsVisible = index == 1;
            PanelPasses.IsVisible = index == 2;
            PanelCdn.IsVisible = index == 3;
            HextechChests.IsVisible = index == 4;
            UpdateHextechPaginationVisibility();
            UpdateApiStates();
        }

        private async void FetchHextech_Click(object sender, RoutedEventArgs e)
        {
            if (HextechChests.IsFetching)
            {
                HextechChests.CancelFetch();
                return;
            }

            var fetch = HextechChests.FetchAsync();
            UpdateHextechFetchAction();
            try
            {
                await fetch;
            }
            finally
            {
                UpdateHextechFetchAction();
            }
        }

        private void UpdateHextechFetchAction()
        {
            bool fetching = HextechChests.IsFetching;
            HextechFetchIcon.Kind = fetching ? MaterialIconKind.Close : MaterialIconKind.Refresh;
            HextechFetchTitle.Text = fetching ? "Cancel Fetch" : "Fetch Chest";
            HextechFetchSubtitle.Text = fetching ? "Loading chest data" : "Get drop odds";
        }

        private void UpdateHextechPaginationVisibility() =>
            HextechPaginationBar.IsVisible = _activeApiTab == 4 && HextechChests.Pagination.TotalPages > 1;

        private Task RefreshHextechCacheAsync() =>
            HextechChests.RefreshCacheAsync(AppSettings?.ApiSettings?.OfflineCachePersistence != false, _activeApiTab == 4);

        private void HextechPrevPage_Click(object sender, RoutedEventArgs e) => HextechChests.ChangePage(next: false);
        private void HextechNextPage_Click(object sender, RoutedEventArgs e) => HextechChests.ChangePage(next: true);

        private async void CdnSync_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.SynchronizeAsync();
        }

        private async void CdnScan_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.VerifyAsync();
        }

        private async void CdnDownload_Click(object sender, RoutedEventArgs e)
        {
            if (CdnCatalogControl != null) await CdnCatalogControl.DownloadCurrentPageAsync();
        }

        #endregion

        #region Full Multi-Column Off-Screen PNG Export

        private async void ExportSalesPng_Click(object sender, RoutedEventArgs e)
            => await HandleExportRequestAsync("store_sales.png", ViewModel.Paginator.FullList, "SalesCardExportTemplate", 4, 270);

        private async void ExportMythicPng_Click(object sender, RoutedEventArgs e)
            => await HandleExportRequestAsync("mythic_shop.png", ViewModel.MythicShopCategories, "MythicCardExportTemplate", 5, 225);

        private async void ExportPassPng_Click(object sender, RoutedEventArgs e)
            => await HandleExportRequestAsync("pass_rewards.png", ViewModel.PassRewards, "PassCardExportTemplate", 6, 185);

        private async Task HandleExportRequestAsync(string defaultFileName, IEnumerable items, string templateKey, int columns, double cardWidth)
        {
            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            var itemList = items?.Cast<object>().ToList();
            if (itemList == null || itemList.Count == 0)
            {
                CustomMessageBoxService?.ShowInfo("Export PNG", "Load data first before exporting an image.", owner);
                return;
            }

            if (!this.TryFindResource(templateKey, out var res) || res is not IDataTemplate template)
            {
                CustomMessageBoxService?.ShowError("Export PNG", $"Export template '{templateKey}' was not found.", owner);
                return;
            }

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            var startLocation = await top.StorageProvider.TryGetStartLocationAsync(DirectoriesCreator?.AssetsDownloadedPath);

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export API View as PNG",
                SuggestedFileName = defaultFileName,
                SuggestedStartLocation = startLocation,
                FileTypeChoices = new[] { new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } } }
            });
            if (file == null) return;

            try
            {
                string localPath = file.TryGetLocalPath() ?? file.Path.LocalPath;
                await ExportGridToPngAsync(itemList, template, columns, cardWidth, localPath);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to export {defaultFileName} to PNG.");
                CustomMessageBoxService?.ShowError("Export PNG", ex.Message, owner);
            }
        }

        private async Task ExportGridToPngAsync(List<object> items, IDataTemplate template, int columns, double cardWidth, string filePath)
        {
            double exportWidth = Math.Max(1200, columns * cardWidth + 40);
            var rootPanel = new StackPanel
            {
                Background = new SolidColorBrush(Color.Parse("#0B0F17")),
                Orientation = Orientation.Vertical,
                Width = exportWidth,
                Margin = new Thickness(0)
            };

            if (items.FirstOrDefault() is MythicShopCategory)
            {
                foreach (MythicShopCategory category in items)
                {
                    var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                    headerGrid.Children.Add(new Border
                    {
                        Width = 3,
                        Height = 16,
                        Background = new SolidColorBrush(Color.Parse("#A78BFA")),
                        CornerRadius = new CornerRadius(2),
                        Margin = new Thickness(0, 0, 10, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    var titleText = new TextBlock
                    {
                        Text = category.CategoryName,
                        FontSize = 14,
                        FontWeight = FontWeight.Bold,
                        Foreground = new SolidColorBrush(Color.Parse("#F1F5F9")),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(titleText, 1);
                    headerGrid.Children.Add(titleText);

                    var countPill = new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#1B1836")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#342E6B")),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(8, 2),
                        Child = new TextBlock
                        {
                            Text = $"{category.Items.Count} items",
                            FontSize = 10.5,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = new SolidColorBrush(Color.Parse("#C4B5FD"))
                        }
                    };
                    Grid.SetColumn(countPill, 2);
                    headerGrid.Children.Add(countPill);

                    rootPanel.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#0E131D")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#1C2433")),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(14, 8),
                        Margin = new Thickness(20, 18, 20, 8),
                        Child = headerGrid
                    });

                    rootPanel.Children.Add(BuildMaterializedUniformGrid(category.Items, template, columns));
                }
            }
            else
            {
                rootPanel.Children.Add(new Border { Height = 16 });
                rootPanel.Children.Add(BuildMaterializedUniformGrid(items, template, columns));
            }

            rootPanel.Children.Add(new Border { Height = 20 });

            rootPanel.Measure(new Size(exportWidth, double.PositiveInfinity));
            rootPanel.Arrange(new Rect(0, 0, exportWidth, rootPanel.DesiredSize.Height));
            rootPanel.UpdateLayout();

            await ImageExportUtils.SaveAsPngAsync(rootPanel, filePath, LogService);
        }

        // Materializes cards directly into a UniformGrid so off-screen RenderTargetBitmap renders every item reliably.
        private static UniformGrid BuildMaterializedUniformGrid(IEnumerable items, IDataTemplate template, int columns)
        {
            var grid = new UniformGrid
            {
                Columns = columns,
                Margin = new Thickness(14, 0, 14, 0)
            };

            foreach (var item in items)
            {
                var control = template.Build(item);
                if (control != null)
                {
                    control.DataContext = item;
                    grid.Children.Add(control);
                }
            }

            return grid;
        }

        #endregion

        private static void SetPillActive(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private void TabSales_Click(object sender, RoutedEventArgs e) => SelectApiTab(0);
        private void TabMythic_Click(object sender, RoutedEventArgs e) => SelectApiTab(1);
        private void TabPasses_Click(object sender, RoutedEventArgs e) => SelectApiTab(2);
        private void TabCdn_Click(object sender, RoutedEventArgs e) => SelectApiTab(3);
        private async void TabHextech_Click(object sender, RoutedEventArgs e)
        {
            SelectApiTab(4);
            await RefreshHextechCacheAsync();
        }

        private async void LoadCachedSales_Click(object sender, RoutedEventArgs e)
        {
            if (DirectoriesCreator == null) return;
            await LoadSalesCacheAsync();
            UpdateApiStates();
        }

        private async void LoadCachedMythic_Click(object sender, RoutedEventArgs e)
        {
            if (DirectoriesCreator == null) return;
            await LoadMythicShopCacheAsync();
            UpdateApiStates();
        }

        private async void LoadCachedPasses_Click(object sender, RoutedEventArgs e)
        {
            if (DirectoriesCreator == null) return;
            await LoadAvailablePassesAsync();
            await LoadPassRewardsCacheAsync();
            if (ViewModel.PassRewards.Count == 0 && ViewModel.AvailablePasses.Count > 0)
            {
                ViewModel.SelectedPass = ViewModel.AvailablePasses[0];
            }
            UpdateApiStates();
        }

        private void UpdateApiStates()
        {
            EmptySalesState.IsVisible = ViewModel.SalesCatalog.Count == 0;
            EmptyMythicState.IsVisible = ViewModel.MythicShopCategories.Count == 0;
            EmptyPassState.IsVisible = ViewModel.PassRewards.Count == 0;

            bool cacheDisabled = AppSettings?.ApiSettings?.OfflineCachePersistence == false;
            string cacheDir = DirectoriesCreator?.ApiCachePath;

            if (EmptySalesState.IsVisible)
            {
                bool hasSalesCache = cacheDisabled && !string.IsNullOrEmpty(cacheDir) && File.Exists(Path.Combine(cacheDir, "sales.json"));
                TxtEmptySalesTitle.Text = hasSalesCache ? "Offline cache is disabled" : "No store sales loaded";
                TxtEmptySalesSubtitle.Text = hasSalesCache
                    ? "Cached store sales are available on disk. Click Fetch Sales for live data or load the saved snapshot."
                    : "Connect to the League client and click Fetch Sales above to load active offers.";
                BtnLoadCachedSales.IsVisible = hasSalesCache;
            }

            if (EmptyMythicState.IsVisible)
            {
                bool hasMythicCache = cacheDisabled && !string.IsNullOrEmpty(cacheDir) && File.Exists(Path.Combine(cacheDir, "mythic_shop.json"));
                TxtEmptyMythicTitle.Text = hasMythicCache ? "Offline cache is disabled" : "No Mythic Shop rotation loaded";
                TxtEmptyMythicSubtitle.Text = hasMythicCache
                    ? "Cached Mythic Shop data is available on disk. Click Fetch Mythic for live data or load the saved snapshot."
                    : "Click Fetch Mythic above to inspect current Mythic Essence offerings.";
                BtnLoadCachedMythic.IsVisible = hasMythicCache;
            }

            if (EmptyPassState.IsVisible)
            {
                bool hasPassCache = cacheDisabled && !string.IsNullOrEmpty(cacheDir)
                    && File.Exists(Path.Combine(cacheDir, "pass_rewards.json"))
                    && (File.Exists(Path.Combine(cacheDir, "pass_progression.json"))
                        || (Directory.Exists(cacheDir) && Directory.EnumerateFiles(cacheDir, "*_progression.json").Any()));
                TxtEmptyPassTitle.Text = hasPassCache ? "Offline cache is disabled" : "No event pass rewards loaded";
                TxtEmptyPassSubtitle.Text = hasPassCache
                    ? "Cached Event Pass rewards are available on disk. Click Fetch Pass for live data or load the saved snapshot."
                    : "Select a cached pass or click Fetch Pass above to inspect battle pass progression.";
                BtnLoadCachedPasses.IsVisible = hasPassCache;
            }

            if (_activeApiTab == 0 && ViewModel.Paginator.TotalPages > 1)
            {
                SalesPaginationBar.IsVisible = true;
                TxtSalesPageInfo.Text = ViewModel.Paginator.PageInfo;
                BtnSalesPrev.IsEnabled = ViewModel.Paginator.CanGoToPreviousPage;
                BtnSalesNext.IsEnabled = ViewModel.Paginator.CanGoToNextPage;
            }
            else
            {
                SalesPaginationBar.IsVisible = false;
            }
        }

        private void SalesPrevPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.PreviousPage();
            UpdateApiStates();
        }

        private void SalesNextPage_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Paginator.NextPage();
            UpdateApiStates();
        }
    }
}
