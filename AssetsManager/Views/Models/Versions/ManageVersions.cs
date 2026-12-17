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
        private VersionFileInfo _leagueClientSelectionAnchor;
        private VersionFileInfo _gameClientSelectionAnchor;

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

        public ObservableCollection<LocaleOption> AvailableLocales { get; set; }
        public ObservableCollection<LocaleOption> FilteredCatalogLocales { get; } = new();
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

                string settingsPreferredLocale = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
                _lastPreferredLocale = settingsPreferredLocale;

                var preferredCodes = (_appSettings?.DownloadLocales ?? Array.Empty<string>())
                    .Select(LocaleOption.NormalizeCode)
                    .Where(code => !string.IsNullOrEmpty(code))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (preferredCodes.Count == 0)
                {
                    preferredCodes.Add(settingsPreferredLocale);
                }

                var preferredSet = new HashSet<string>(preferredCodes, StringComparer.OrdinalIgnoreCase);
                var catalogLookup = new Dictionary<string, LocaleOption>(StringComparer.OrdinalIgnoreCase);

                void RegisterCatalogCode(string rawCode, string displayName = null)
                {
                    string normalized = LocaleOption.NormalizeCode(rawCode);
                    if (string.IsNullOrEmpty(normalized) || catalogLookup.ContainsKey(normalized)) return;

                    bool isPinned = preferredSet.Contains(normalized);
                    var option = new LocaleOption
                    {
                        Code = normalized,
                        DisplayName = displayName ?? LocaleOption.GetDisplayName(normalized),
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

                foreach (var code in preferredCodes)
                {
                    RegisterCatalogCode(code);
                    if (catalogLookup.TryGetValue(code, out var option))
                    {
                        AvailableLocales.Add(option);
                    }
                }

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
                _suppressLocalePersistence = true;
                try
                {
                    if (option.IsPinned)
                    {
                        if (!AvailableLocales.Contains(option))
                        {
                            AvailableLocales.Add(option);
                        }
                        option.IsSelected = true;
                    }
                    else
                    {
                        AvailableLocales.Remove(option);
                        option.IsSelected = false;
                    }
                }
                finally
                {
                    _suppressLocalePersistence = false;
                }

                SaveLocalePreferences();
            }
        }

        public void SyncPreferredLocale()
        {
            string nextPreferred = LocaleOption.NormalizeCode(_appSettings?.PreferredLocale) ?? "en_US";
            if (string.Equals(_lastPreferredLocale, nextPreferred, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string previousPreferred = _lastPreferredLocale;
            _lastPreferredLocale = nextPreferred;

            _suppressLocalePersistence = true;
            try
            {
                var target = EnsureCatalogLocale(nextPreferred);

                // If only the previous preferred locale was pinned, swap cleanly to the new preferred locale.
                if (AvailableLocales.Count == 1 &&
                    !string.IsNullOrEmpty(previousPreferred) &&
                    string.Equals(AvailableLocales[0].Code, previousPreferred, StringComparison.OrdinalIgnoreCase))
                {
                    var oldOption = AvailableLocales[0];
                    oldOption.IsPinned = false;
                    oldOption.IsSelected = false;
                    AvailableLocales.Clear();
                }
                else
                {
                    foreach (var existing in AvailableLocales)
                    {
                        existing.IsSelected = false;
                    }
                }

                target.IsPinned = true;
                target.IsSelected = true;
                if (!AvailableLocales.Contains(target))
                {
                    AvailableLocales.Insert(0, target);
                }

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
                var target = EnsureCatalogLocale(preferred);

                foreach (var locale in _allCatalogLocales)
                {
                    bool isTarget = ReferenceEquals(locale, target);
                    locale.IsPinned = isTarget;
                    locale.IsSelected = isTarget;
                }

                AvailableLocales.Clear();
                AvailableLocales.Add(target);
                RefreshFilteredCatalogLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }

            SaveLocalePreferences();
        }

        public void ClearLocales()
        {
            _suppressLocalePersistence = true;
            try
            {
                foreach (var locale in _allCatalogLocales)
                {
                    locale.IsPinned = false;
                    locale.IsSelected = false;
                }

                AvailableLocales.Clear();
                RefreshFilteredCatalogLocales();
            }
            finally
            {
                _suppressLocalePersistence = false;
            }

            SaveLocalePreferences();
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
                .Where(l => string.IsNullOrEmpty(query)
                    || l.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || l.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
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

            _appSettings.DownloadLocales = new SafeList<string>(AvailableLocales.Select(l => l.Code));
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
            bool isGame, KeyModifiers modifiers)
        {
            if (version == null || !visibleVersions.Contains(version)) return;
            bool wasSelected = version.IsSelected;
            if (!modifiers.HasFlag(KeyModifiers.Control))
            {
                foreach (VersionFileInfo file in AllLeagueClientVersions.Concat(AllLoLGameClientVersions))
                    file.IsSelected = false;
                version.IsSelected = !wasSelected;
            }
            else
            {
                version.IsSelected = !wasSelected;
            }

            if (isGame) _gameClientSelectionAnchor = version;
            else _leagueClientSelectionAnchor = version;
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
