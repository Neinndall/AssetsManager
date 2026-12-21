using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Input;
using AssetsManager.Services.Core;
using AssetsManager.Services.Monitor;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;
using AssetsManager.Views.Models.Shared;

namespace AssetsManager.Views.Models.Versions
{
    public class TargetInstallationOption
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Path { get; set; }
        public bool IsMain { get; set; }
        public bool IsPbe { get; set; }
        public string Version { get; set; }
        public DateTime? CreationDate { get; set; }

        public string TargetSummary => $"Target: {DisplayName} ({(IsMain ? "MAIN" : "BACKUP")})";

        public override string ToString() => DisplayName;
    }

    public enum ManageVersionsTab
    {
        LeagueClient,
        GameClient,
        TftPbe
    }

    public class ManageVersions : INotifyPropertyChanged
    {
        private readonly VersionService _versionService;
        private readonly LogService _logService;
        private readonly AppSettings _appSettings;
        private readonly Action<AppSettings> _saveSettings;
        private readonly List<LocaleOption> _allCatalogLocales = new();
        private bool _suppressLocalePersistence;
        private string _localeSearchText = string.Empty;
        private string _lastPreferredLocale;
        private readonly Dictionary<ManageVersionsTab, VersionFileInfo> _selectionAnchors = new();

        public List<VersionFileInfo> AllLeagueClientVersions { get; private set; }
        public List<VersionFileInfo> AllLoLGameClientVersions { get; private set; }
        public List<VersionFileInfo> AllTftPbeVersions { get; private set; }

        public event PropertyChangedEventHandler PropertyChanged;

        public PaginationModel<VersionFileInfo> LeagueClientPaginator { get; }
        public PaginationModel<VersionFileInfo> LoLGameClientPaginator { get; }
        public PaginationModel<VersionFileInfo> TftPbePaginator { get; }

        public string TftPbeDirectorySummary => !string.IsNullOrWhiteSpace(_appSettings?.TftPbeDirectory)
            ? $"Target: {_appSettings.TftPbeDirectory}"
            : "Target: Not configured (Settings > Default Paths > TFT PBE Directory)";

        private IPaginationModel _paginator;
        public IPaginationModel Paginator
        {
            get => _paginator;
            private set
            {
                _paginator = value;
                OnPropertyChanged();
            }
        }

        private LocaleOption _preferredLocaleOption;
        public LocaleOption PreferredLocaleOption
        {
            get => _preferredLocaleOption;
            private set
            {
                if (_preferredLocaleOption != value)
                {
                    _preferredLocaleOption = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(PreferredLocaleToolTip));
                }
            }
        }

        public string PreferredLocaleToolTip => PreferredLocaleOption != null
            ? $"{PreferredLocaleOption.DisplayName} — Preferred locale (Settings)"
            : "Preferred locale (Settings)";

        public ObservableCollection<LocaleOption> AvailableLocales { get; set; }
        public ObservableCollection<LocaleOption> ManualLocales { get; } = new();
        public ObservableCollection<LocaleOption> FilteredCatalogLocales { get; } = new();

        public bool HasManualLocales => ManualLocales.Count > 0;
        public bool IsOnlyPreferredSelected => PreferredLocaleOption?.IsSelected == true && ManualLocales.All(l => !l.IsSelected);
        public bool CanTogglePreferredOnly => HasManualLocales || PreferredLocaleOption?.IsSelected != true;
        public bool ShowAllLocalesAction => IsOnlyPreferredSelected && HasManualLocales;
        public string PreferredToggleLabel => ShowAllLocalesAction
            ? $"All Saved ({ManualLocales.Count + 1})"
            : "Only Preferred";
        public string PreferredToggleToolTip => ShowAllLocalesAction
            ? "Select your preferred locale and all saved manual locales"
            : "Select only your preferred locale without removing saved manual locales";
        public ObservableCollection<ManifestDateOption> ManifestDateOptions { get; }
        public ObservableCollection<TargetInstallationOption> TargetInstallations { get; } = new();
        public ObservableCollection<TargetInstallationOption> TftTargetInstallations { get; } = new();

        public string LocaleSearchText
        {
            get => _localeSearchText;
            set
            {
                string next = value ?? string.Empty;
                if (_localeSearchText != next)
                {
                    _localeSearchText = next;
                    OnPropertyChanged();
                    RefreshFilteredCatalogLocales();
                }
            }
        }

        private ManifestDateOption _selectedManifestDate;
        public ManifestDateOption SelectedManifestDate
        {
            get => _selectedManifestDate;
            set
            {
                if (_selectedManifestDate != value)
                {
                    _selectedManifestDate = value;
                    OnPropertyChanged();
                }
            }
        }

        private TargetInstallationOption _selectedTargetInstallation;
        public TargetInstallationOption SelectedTargetInstallation
        {
            get => _selectedTargetInstallation;
            set
            {
                if (_selectedTargetInstallation != value)
                {
                    _selectedTargetInstallation = value;
                    OnPropertyChanged();
                }
            }
        }

        private TargetInstallationOption _selectedTftTargetInstallation;
        public TargetInstallationOption SelectedTftTargetInstallation
        {
            get => _selectedTftTargetInstallation;
            set
            {
                if (_selectedTftTargetInstallation != value)
                {
                    _selectedTftTargetInstallation = value;
                    OnPropertyChanged();
                }
            }
        }

        public ManageVersions(VersionService versionService, LogService logService, AppSettings appSettings = null, Action<AppSettings> saveSettings = null)
        {
            _versionService = versionService;
            _logService = logService;
            _appSettings = appSettings;
            _saveSettings = saveSettings ?? AppSettings.SaveSettings;

            AllLeagueClientVersions = new List<VersionFileInfo>();
            AllLoLGameClientVersions = new List<VersionFileInfo>();
            AllTftPbeVersions = new List<VersionFileInfo>();

            LeagueClientPaginator = new PaginationModel<VersionFileInfo>();
            LoLGameClientPaginator = new PaginationModel<VersionFileInfo>();
            TftPbePaginator = new PaginationModel<VersionFileInfo>();

            _paginator = LeagueClientPaginator;

            DateTime today = DateTime.Today;
            DateTime yesterday = today.AddDays(-1);
            ManifestDateOptions = new ObservableCollection<ManifestDateOption>
            {
                new ManifestDateOption(null, "All"),
                new ManifestDateOption(today, $"Today - {today:dd/MM/yyyy}"),
                new ManifestDateOption(yesterday, $"Yesterday - {yesterday:dd/MM/yyyy}")
            };
            SelectedManifestDate = ManifestDateOptions[0];

            AvailableLocales = new ObservableCollection<LocaleOption>();
            InitializeLocales();
        }

        private void InitializeLocales()
        {
            _suppressLocalePersistence = true;
            try
            {
                _allCatalogLocales.Clear();
                AvailableLocales.Clear();
                ManualLocales.Clear();

                string settingsPreferredLocale = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
                _lastPreferredLocale = settingsPreferredLocale;

                var savedManualCodes = (_appSettings?.DownloadLocales ?? Array.Empty<string>())
                    .Select(LocaleOption.NormalizeCode)
                    .Where(code => !string.IsNullOrEmpty(code) && !string.Equals(code, settingsPreferredLocale, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var manualSet = new HashSet<string>(savedManualCodes, StringComparer.OrdinalIgnoreCase);
                var catalogLookup = new Dictionary<string, LocaleOption>(StringComparer.OrdinalIgnoreCase);

                void RegisterCatalogCode(string rawCode, string displayName = null)
                {
                    string normalized = LocaleOption.NormalizeCode(rawCode);
                    if (string.IsNullOrEmpty(normalized) || catalogLookup.ContainsKey(normalized)) return;

                    bool isPreferred = string.Equals(normalized, settingsPreferredLocale, StringComparison.OrdinalIgnoreCase);
                    bool isPinned = isPreferred || manualSet.Contains(normalized);
                    var option = new LocaleOption
                    {
                        Code = normalized,
                        DisplayName = displayName ?? LocaleOption.GetDisplayName(normalized),
                        IsPreferred = isPreferred,
                        IsPinned = isPinned,
                        IsSelected = isPinned
                    };
                    option.PropertyChanged += LocaleOption_PropertyChanged;
                    catalogLookup[normalized] = option;
                    _allCatalogLocales.Add(option);
                }

                foreach (var (code, displayName) in LocaleOption.BuiltInCatalog)
                {
                    RegisterCatalogCode(code, displayName);
                }

                if (_appSettings?.DiscoveredManifestLocales != null)
                {
                    foreach (var code in _appSettings.DiscoveredManifestLocales)
                    {
                        RegisterCatalogCode(code);
                    }
                }

                RegisterCatalogCode(settingsPreferredLocale);
                PreferredLocaleOption = catalogLookup[settingsPreferredLocale];
                PreferredLocaleOption.IsPreferred = true;
                PreferredLocaleOption.IsPinned = true;
                PreferredLocaleOption.IsSelected = true;

                foreach (var code in savedManualCodes)
                {
                    RegisterCatalogCode(code);
                    if (catalogLookup.TryGetValue(code, out var option))
                    {
                        ManualLocales.Add(option);
                    }
                }

                RebuildAvailableLocales();
                RefreshFilteredCatalogLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }
        }

        private void LocaleOption_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_suppressLocalePersistence || sender is not LocaleOption option) return;

            if (e.PropertyName == nameof(LocaleOption.IsPinned))
            {
                if (option.IsPreferred)
                {
                    if (!option.IsPinned)
                    {
                        _suppressLocalePersistence = true;
                        try
                        {
                            option.IsPinned = true;
                        }
                        finally
                        {
                            _suppressLocalePersistence = false;
                        }
                    }
                    return;
                }

                _suppressLocalePersistence = true;
                try
                {
                    if (option.IsPinned)
                    {
                        if (!ManualLocales.Contains(option))
                        {
                            ManualLocales.Add(option);
                        }
                        option.IsSelected = true;
                    }
                    else
                    {
                        ManualLocales.Remove(option);
                        option.IsSelected = false;
                    }

                    RebuildAvailableLocales();
                }
                finally
                {
                    _suppressLocalePersistence = false;
                }

                SaveLocalePreferences();
            }
            else if (e.PropertyName == nameof(LocaleOption.IsSelected))
            {
                NotifyLocaleQuickActionsChanged();
            }
        }

        public void SyncPreferredLocale()
        {
            string nextPreferred = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
            if (string.Equals(_lastPreferredLocale, nextPreferred, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _lastPreferredLocale = nextPreferred;

            _suppressLocalePersistence = true;
            try
            {
                if (PreferredLocaleOption != null)
                {
                    PreferredLocaleOption.IsPreferred = false;
                    PreferredLocaleOption.IsPinned = false;
                    PreferredLocaleOption.IsSelected = false;
                }

                var target = EnsureCatalogLocale(nextPreferred);
                ManualLocales.Remove(target);

                foreach (var manual in ManualLocales)
                {
                    manual.IsSelected = false;
                }

                target.IsPreferred = true;
                target.IsPinned = true;
                target.IsSelected = true;
                PreferredLocaleOption = target;

                RebuildAvailableLocales();
                RefreshFilteredCatalogLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }

            SaveLocalePreferences();
        }

        public void SelectOnlyPreferredLocale()
        {
            string preferred = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
            _lastPreferredLocale = preferred;

            _suppressLocalePersistence = true;
            try
            {
                var target = PreferredLocaleOption ?? EnsureCatalogLocale(preferred);
                target.IsPreferred = true;
                target.IsPinned = true;
                target.IsSelected = true;
                PreferredLocaleOption = target;

                foreach (var manual in ManualLocales)
                {
                    manual.IsSelected = false;
                }

                RebuildAvailableLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }
        }

        public void SelectAllPinnedLocales()
        {
            _suppressLocalePersistence = true;
            try
            {
                if (PreferredLocaleOption != null)
                {
                    PreferredLocaleOption.IsSelected = true;
                }

                foreach (var manual in ManualLocales)
                {
                    manual.IsSelected = true;
                }
            }
            finally
            {
                _suppressLocalePersistence = false;
            }

            NotifyLocaleQuickActionsChanged();
        }

        public void TogglePreferredOnlyMode()
        {
            if (ShowAllLocalesAction)
            {
                SelectAllPinnedLocales();
            }
            else
            {
                SelectOnlyPreferredLocale();
            }
        }

        public void ClearLocales()
        {
            string preferred = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
            _lastPreferredLocale = preferred;

            _suppressLocalePersistence = true;
            try
            {
                var target = PreferredLocaleOption ?? EnsureCatalogLocale(preferred);

                foreach (var locale in _allCatalogLocales)
                {
                    bool isTarget = ReferenceEquals(locale, target);
                    locale.IsPreferred = isTarget;
                    locale.IsPinned = isTarget;
                    locale.IsSelected = isTarget;
                }

                PreferredLocaleOption = target;
                ManualLocales.Clear();
                RebuildAvailableLocales();
                RefreshFilteredCatalogLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }

            SaveLocalePreferences();
        }

        private void RebuildAvailableLocales()
        {
            AvailableLocales.Clear();
            if (PreferredLocaleOption != null)
            {
                AvailableLocales.Add(PreferredLocaleOption);
            }

            foreach (var manual in ManualLocales)
            {
                if (!ReferenceEquals(manual, PreferredLocaleOption))
                {
                    AvailableLocales.Add(manual);
                }
            }

            NotifyLocaleQuickActionsChanged();
        }

        private void NotifyLocaleQuickActionsChanged()
        {
            OnPropertyChanged(nameof(HasManualLocales));
            OnPropertyChanged(nameof(IsOnlyPreferredSelected));
            OnPropertyChanged(nameof(CanTogglePreferredOnly));
            OnPropertyChanged(nameof(ShowAllLocalesAction));
            OnPropertyChanged(nameof(PreferredToggleLabel));
            OnPropertyChanged(nameof(PreferredToggleToolTip));
        }

        private LocaleOption EnsureCatalogLocale(string normalizedCode)
        {
            var existing = _allCatalogLocales.FirstOrDefault(l => string.Equals(l.Code, normalizedCode, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                return existing;
            }

            var created = new LocaleOption
            {
                Code = normalizedCode,
                DisplayName = LocaleOption.GetDisplayName(normalizedCode)
            };
            created.PropertyChanged += LocaleOption_PropertyChanged;
            _allCatalogLocales.Add(created);
            return created;
        }

        public void MergeDiscoveredLocales(IEnumerable<string> localeCodes)
        {
            if (localeCodes == null) return;

            var existing = new HashSet<string>(_allCatalogLocales.Select(l => l.Code), StringComparer.OrdinalIgnoreCase);
            bool addedAny = false;

            foreach (var raw in localeCodes)
            {
                string normalized = LocaleOption.NormalizeCode(raw);
                if (string.IsNullOrEmpty(normalized) || !existing.Add(normalized)) continue;

                var option = new LocaleOption
                {
                    Code = normalized,
                    DisplayName = LocaleOption.GetDisplayName(normalized),
                    IsPinned = false,
                    IsSelected = false
                };
                option.PropertyChanged += LocaleOption_PropertyChanged;
                _allCatalogLocales.Add(option);
                addedAny = true;
            }

            if (addedAny)
            {
                RefreshFilteredCatalogLocales();
                SaveLocalePreferences();
            }
        }

        public void ResetLocaleSearch()
        {
            _localeSearchText = string.Empty;
            OnPropertyChanged(nameof(LocaleSearchText));
            RefreshFilteredCatalogLocales();
        }

        private void RefreshFilteredCatalogLocales()
        {
            string query = _localeSearchText?.Trim() ?? string.Empty;
            var matches = _allCatalogLocales
                .Where(l => !l.IsPreferred && (string.IsNullOrEmpty(query)
                    || l.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || l.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(l => l.IsPinned)
                .ThenBy(l => l.Code, StringComparer.OrdinalIgnoreCase)
                .ToList();

            FilteredCatalogLocales.Clear();
            foreach (var item in matches)
            {
                FilteredCatalogLocales.Add(item);
            }
        }

        private void SaveLocalePreferences()
        {
            if (_appSettings == null) return;

            var builtInCodes = new HashSet<string>(LocaleOption.BuiltInCatalog.Select(c => c.Code), StringComparer.OrdinalIgnoreCase);

            _appSettings.DownloadLocales = new SafeList<string>(ManualLocales.Select(l => l.Code));
            _appSettings.DiscoveredManifestLocales = new SafeList<string>(
                _allCatalogLocales.Where(l => !builtInCodes.Contains(l.Code)).Select(l => l.Code));

            _saveSettings?.Invoke(_appSettings);
        }

        public void SetActiveTab(bool isGame)
        {
            SetActiveTab(isGame ? ManageVersionsTab.GameClient : ManageVersionsTab.LeagueClient);
        }

        public void SetActiveTab(ManageVersionsTab tab)
        {
            Paginator = tab switch
            {
                ManageVersionsTab.GameClient => LoLGameClientPaginator,
                ManageVersionsTab.TftPbe => TftPbePaginator,
                _ => LeagueClientPaginator
            };
        }

        public void RefreshTftTargetDisplay()
        {
            OnPropertyChanged(nameof(TftPbeDirectorySummary));
        }

        internal void SelectVersion(IList<VersionFileInfo> visibleVersions, VersionFileInfo version,
            ManageVersionsTab tab, KeyModifiers modifiers)
        {
            if (version == null) return;
            int target = visibleVersions.IndexOf(version);
            if (target < 0) return;

            bool additive = modifiers.HasFlag(KeyModifiers.Control);
            bool range = modifiers.HasFlag(KeyModifiers.Shift);
            bool wasSelected = version.IsSelected;
            if (!additive)
            {
                foreach (var file in AllLeagueClientVersions.Concat(AllLoLGameClientVersions).Concat(AllTftPbeVersions))
                    file.IsSelected = false;
            }

            if (range && _selectionAnchors.TryGetValue(tab, out var anchor))
            {
                int start = visibleVersions.IndexOf(anchor);
                if (start >= 0)
                {
                    for (int i = Math.Min(start, target); i <= Math.Max(start, target); i++)
                        visibleVersions[i].IsSelected = true;
                    return;
                }
            }

            version.IsSelected = range || !wasSelected;
            _selectionAnchors[tab] = version;
        }

        public async Task LoadVersionFilesAsync()
        {
            if (_versionService != null)
            {
                var allFiles = await _versionService.GetVersionFilesAsync();
                var preparedLists = await Task.Run(() =>
                {
                    var sortedFiles = allFiles
                        .OrderByDescending(f => FormatUtils.ParseDate(f.Date, "dd/MM/yyyy HH:mm:ss"))
                        .ThenBy(f => f.FileName)
                        .ToList();

                    return (
                        LeagueClient: sortedFiles.Where(f => f.Category == "league-client").ToList(),
                        GameClient: sortedFiles.Where(f => f.Category == "lol-game-client").ToList(),
                        TftPbe: sortedFiles.Where(f => f.Category == "tft-pbe").ToList());
                });

                _selectionAnchors.Clear();
                AllLeagueClientVersions = preparedLists.LeagueClient;
                AllLoLGameClientVersions = preparedLists.GameClient;
                AllTftPbeVersions = preparedLists.TftPbe;

                LeagueClientPaginator.SetFullList(AllLeagueClientVersions);
                LoLGameClientPaginator.SetFullList(AllLoLGameClientVersions);
                TftPbePaginator.SetFullList(AllTftPbeVersions);
            }
        }

        public void MarkNewFiles(ISet<string> knownFileNames)
        {
            var allFiles = AllLeagueClientVersions
                .Concat(AllLoLGameClientVersions)
                .Concat(AllTftPbeVersions);
            foreach (var file in allFiles)
            {
                file.IsNew = !knownFileNames.Contains(file.FileName);
            }
        }

        public async Task LoadTargetInstallationsAsync(BackupManager backupManager, AppSettings appSettings)
        {
            var previousSelectedPath = SelectedTargetInstallation?.Path;
            var preferredClient = appSettings?.PreferredClient ?? PreferredClient.PBE;
            var newInstallations = new List<TargetInstallationOption>();

            if (appSettings != null)
            {
                if (preferredClient == PreferredClient.PBE && !string.IsNullOrWhiteSpace(appSettings.LolPbeDirectory) && System.IO.Directory.Exists(appSettings.LolPbeDirectory))
                {
                    string pbeVer = _versionService != null ? await _versionService.GetGameVersionAsync(appSettings.LolPbeDirectory) : null;
                    DateTime? lastWriteTime = System.IO.Directory.GetLastWriteTime(appSettings.LolPbeDirectory);

                    newInstallations.Add(new TargetInstallationOption
                    {
                        Name = "League of Legends PBE",
                        DisplayName = "League of Legends PBE",
                        Path = appSettings.LolPbeDirectory,
                        IsMain = true,
                        IsPbe = true,
                        Version = !string.IsNullOrEmpty(pbeVer) ? $"v{pbeVer}" : "Active PBE",
                        CreationDate = lastWriteTime
                    });
                }
                else if (preferredClient == PreferredClient.LIVE && !string.IsNullOrWhiteSpace(appSettings.LolLiveDirectory) && System.IO.Directory.Exists(appSettings.LolLiveDirectory))
                {
                    string liveVer = _versionService != null ? await _versionService.GetGameVersionAsync(appSettings.LolLiveDirectory) : null;
                    DateTime? lastWriteTime = System.IO.Directory.GetLastWriteTime(appSettings.LolLiveDirectory);

                    newInstallations.Add(new TargetInstallationOption
                    {
                        Name = "League of Legends LIVE",
                        DisplayName = "League of Legends LIVE",
                        Path = appSettings.LolLiveDirectory,
                        IsMain = true,
                        IsPbe = false,
                        Version = !string.IsNullOrEmpty(liveVer) ? $"v{liveVer}" : "Active LIVE",
                        CreationDate = lastWriteTime
                    });
                }
            }

            if (backupManager != null)
            {
                try
                {
                    var backups = await backupManager.GetBackupsAsync(includeStorageMetrics: false, client: preferredClient);
                    foreach (var backup in backups)
                    {
                        if (backup.IsMainClient) continue;

                        newInstallations.Add(new TargetInstallationOption
                        {
                            Name = backup.Name,
                            DisplayName = backup.DisplayName,
                            Path = backup.Path,
                            IsMain = false,
                            IsPbe = backup.IsPbe,
                            Version = !string.IsNullOrEmpty(backup.Version) ? $"v{backup.Version}" : "Backup",
                            CreationDate = backup.CreationDate
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logService?.LogError(ex, "Failed to load backup installations for version management dropdown.");
                }
            }

            TargetInstallations.Clear();
            foreach (var item in newInstallations)
            {
                TargetInstallations.Add(item);
            }

            if (TargetInstallations.Count > 0)
            {
                SelectedTargetInstallation = TargetInstallations.FirstOrDefault(t => t.Path != null && t.Path.Equals(previousSelectedPath, StringComparison.OrdinalIgnoreCase))
                                           ?? TargetInstallations.FirstOrDefault(t => t.IsMain)
                                           ?? TargetInstallations.FirstOrDefault();
            }
            else
            {
                SelectedTargetInstallation = null;
            }

            TftTargetInstallations.Clear();
            if (!string.IsNullOrWhiteSpace(appSettings?.TftPbeDirectory))
            {
                DateTime? tftLastWriteTime = System.IO.Directory.Exists(appSettings.TftPbeDirectory)
                    ? System.IO.Directory.GetLastWriteTime(appSettings.TftPbeDirectory)
                    : null;

                var tftOption = new TargetInstallationOption
                {
                    Name = "Teamfight Tactics PBE",
                    DisplayName = "Teamfight Tactics PBE",
                    Path = appSettings.TftPbeDirectory,
                    IsMain = true,
                    IsPbe = true,
                    Version = "Active PBE",
                    CreationDate = tftLastWriteTime
                };
                TftTargetInstallations.Add(tftOption);
                SelectedTftTargetInstallation = tftOption;
            }
            else
            {
                SelectedTftTargetInstallation = null;
            }
        }

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
