using System;
using System.IO;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using AssetsManager.Views.Models.Monitor;
using AssetsManager.Views.Models.Settings;
using AssetsManager.Views.Models.Audio;

namespace AssetsManager.Utils
{
    public class AppSettings : INotifyPropertyChanged
    {
        public bool SyncHashesWithCDTB { get; set; }
        public bool EnableExtraction { get; set; } 
        public bool OrganizeExtractedAssets { get; set; } = true;
        public ReportGenerationSettings ReportGeneration { get; set; } = new();

        private StudioParametersSettings _studioParameters;
        public StudioParametersSettings StudioParameters
        {
            get => _studioParameters;
            set
            {
                if (_studioParameters != null)
                    _studioParameters.PropertyChanged -= OnStudioParametersPropertyChanged;
                _studioParameters = value ?? new StudioParametersSettings();
                _studioParameters.PropertyChanged += OnStudioParametersPropertyChanged;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StudioParameters)));
            }
        }

        public AppSettings()
        {
            _studioParameters = new StudioParametersSettings();
            _studioParameters.PropertyChanged += OnStudioParametersPropertyChanged;
        }

        private void OnStudioParametersPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StudioParameters)));
        }

        // Preserve the existing settings key across the Studio rename.
        [JsonProperty("VfxStudio")]
        public StudioSettings Studio { get; set; } = new();
        private IList<string> _studioRecentProjects = new SafeList<string>();
        public IList<string> StudioRecentProjects
        {
            get => _studioRecentProjects;
            set => _studioRecentProjects = WrapList(value);
        }
        public bool AssetWatcherUpdates { get; set; }
        public bool AssetTrackerTimer { get; set; }
        public bool SaveJsonHistory { get; set; }
        public bool SaveWadComparisonHistory { get; set; }
        public bool BackgroundUpdates { get; set; }
        public bool CheckPbeStatus { get; set; }
        public bool NewsUpdates { get; set; }
        public bool MinimizeToTrayOnClose { get; set; }

        public int UpdateCheckFrequency { get; set; }
        public int AssetTrackerFrequency { get; set; }
        public int PbeStatusFrequency { get; set; }
        public int NewsUpdateFrequency { get; set; }

        private string _lolPbeDirectory;
        public string LolPbeDirectory
        {
            get => _lolPbeDirectory;
            set => SetProperty(ref _lolPbeDirectory, value);
        }

        private string _lolLiveDirectory;
        public string LolLiveDirectory
        {
            get => _lolLiveDirectory;
            set => SetProperty(ref _lolLiveDirectory, value);
        }

        private string _tftPbeDirectory;
        public string TftPbeDirectory
        {
            get => _tftPbeDirectory;
            set => SetProperty(ref _tftPbeDirectory, value);
        }

        private string _defaultExtractedSelectDirectory;
        public string DefaultExtractedSelectDirectory
        {
            get => _defaultExtractedSelectDirectory;
            set => SetProperty(ref _defaultExtractedSelectDirectory, value);
        }
        public string LastPbeStatusMessage { get; set; }
        public string LastPbeCheckTime { get; set; }
        public PreferredClient PreferredClient { get; set; } = PreferredClient.PBE;
        public PreferredDirectory PreferredDirectory { get; set; } = PreferredDirectory.All;
        public string PreferredLocale { get; set; } = "en_US";
        private string _customGroundLogoPath = string.Empty;
        private double _groundLogoScale = 1.0;
        private double _groundLogoOpacity = 1.0;

        public string CustomGroundLogoPath
        {
            get => _customGroundLogoPath;
            set => SetGroundLogoProperty(ref _customGroundLogoPath, value);
        }

        public double GroundLogoScale
        {
            get => _groundLogoScale;
            set => SetGroundLogoProperty(ref _groundLogoScale, value);
        }

        public double GroundLogoOpacity
        {
            get => _groundLogoOpacity;
            set => SetGroundLogoProperty(ref _groundLogoOpacity, value);
        }

        private static IList<T> WrapList<T>(IList<T> value) =>
            value is SafeList<T> sl ? sl : new SafeList<T>(value ?? new List<T>());

        private static ConcurrentDictionary<TKey, TValue> WrapDictionary<TKey, TValue>(IDictionary<TKey, TValue> value) =>
            value is ConcurrentDictionary<TKey, TValue> cd ? cd : new ConcurrentDictionary<TKey, TValue>(value ?? new Dictionary<TKey, TValue>());

        private ConcurrentDictionary<string, long> _hashesSizes = new ConcurrentDictionary<string, long>();
        // Informational snapshot of local catalog sizes; synchronization reads the files directly.
        public IDictionary<string, long> HashesSizes
        {
            get => _hashesSizes;
            set => _hashesSizes = WrapDictionary(value);
        }

        public AudioExportFormat? AudioExportFormat { get; set; }
        public VideoExportFormat VideoExportFormat { get; set; } = VideoExportFormat.Original;
        public ImageExportFormat SmartImageExportFormat { get; set; } = ImageExportFormat.Original;
        public SvgExportFormat SmartSvgExportFormat { get; set; } = SvgExportFormat.Original;
        public DataExportFormat SmartDataExportFormat { get; set; } = DataExportFormat.Original;
        public SvgExportFormat AutoSvgExportFormat { get; set; } = SvgExportFormat.Original;
        public AudioExportFormat? AutoWemExportFormat { get; set; }
        public ImageExportFormat ImageExportFormat { get; set; } = ImageExportFormat.Original;
        public DataExportFormat DataExportFormat { get; set; } = DataExportFormat.Original;

        // New structure for monitored assets (Local WADs/Plugins)
        private IList<MonitoredAsset> _monitoredAssets = new SafeList<MonitoredAsset>();
        public IList<MonitoredAsset> MonitoredAssets
        {
            get => _monitoredAssets;
            set => _monitoredAssets = WrapList(value);
        }

        private IList<HistoryEntry> _diffHistory = new SafeList<HistoryEntry>();
        public IList<HistoryEntry> DiffHistory
        {
            get => _diffHistory;
            set => _diffHistory = WrapList(value);
        }

        private IList<string> _favoritePaths = new SafeList<string>();
        public IList<string> FavoritePaths
        {
            get => _favoritePaths;
            set => _favoritePaths = WrapList(value);
        }

        private IList<string> _searchHistory = new SafeList<string>();
        public IList<string> SearchHistory
        {
            get => _searchHistory;
            set => _searchHistory = WrapList(value);
        }

        private IList<AudioPlaylistPack> _audioPlaylists = new SafeList<AudioPlaylistPack>();
        public IList<AudioPlaylistPack> AudioPlaylists
        {
            get => _audioPlaylists;
            set => _audioPlaylists = WrapList(value);
        }

        private IList<string> _downloadLocales = new SafeList<string>();
        public IList<string> DownloadLocales
        {
            get => _downloadLocales;
            set => _downloadLocales = WrapList(value);
        }

        private IList<string> _discoveredManifestLocales = new SafeList<string>();
        public IList<string> DiscoveredManifestLocales
        {
            get => _discoveredManifestLocales;
            set => _discoveredManifestLocales = WrapList(value);
        }

        public ApiSettings ApiSettings { get; set; } = new ApiSettings();

        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler ConfigurationSaved;

        private void SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void SetGroundLogoProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
            => SetProperty(ref field, value, propertyName);

        private const string ConfigFilePath = "config.json";
        private static readonly SemaphoreSlim _saveSemaphore = new SemaphoreSlim(1, 1);

        private void SaveInternal()
        {
            var json = JsonConvert.SerializeObject(this, Formatting.Indented);
            File.WriteAllText(ConfigFilePath, json);
        }

        private async Task SaveInternalAsync()
        {
            var json = JsonConvert.SerializeObject(this, Formatting.Indented);
            await File.WriteAllTextAsync(ConfigFilePath, json).ConfigureAwait(false);
        }

        public void Save()
        {
            _saveSemaphore.Wait();
            try
            {
                SaveInternal();
            }
            finally
            {
                _saveSemaphore.Release();
            }
            ConfigurationSaved?.Invoke(this, EventArgs.Empty);
        }

        public async Task SaveAsync()
        {
            await PersistAsync();
            ConfigurationSaved?.Invoke(this, EventArgs.Empty);
        }

        // Persist without notifying views that preferences have changed.
        internal async Task PersistAsync()
        {
            await _saveSemaphore.WaitAsync().ConfigureAwait(false);
            try
            {
                await SaveInternalAsync().ConfigureAwait(false);
            }
            finally
            {
                _saveSemaphore.Release();
            }
        }

        public static AppSettings LoadSettings()
        {
            _saveSemaphore.Wait();
            try
            {
                if (!File.Exists(ConfigFilePath))
                {
                    var defaultSettings = GetDefaultSettings();
                    defaultSettings.SaveInternal();
                    return defaultSettings;
                }

                var json = File.ReadAllText(ConfigFilePath);
                var jsonObject = JObject.Parse(json);
                var settings = jsonObject.ToObject<AppSettings>() ?? GetDefaultSettings();

                bool needsResave = false;

                // Preserve Viewer environment preferences across older config layouts.
                if (jsonObject["StudioParameters"] == null)
                {
                    if (jsonObject["ViewerEnvironment"] is JObject viewerEnvironmentJson)
                    {
                        settings.StudioParameters = new StudioParametersSettings
                        {
                            GroundVisible = viewerEnvironmentJson.Value<bool?>("GroundVisible") ?? false,
                            GridVisible = viewerEnvironmentJson.Value<bool?>("GridVisible") ?? true,
                            SkyVisible = viewerEnvironmentJson.Value<bool?>("SkyVisible") ??
                                         viewerEnvironmentJson.Value<bool?>("SkyboxVisible") ?? false,
                            TransparentBackground = viewerEnvironmentJson.Value<bool?>("TransparentBackground") ?? false
                        };
                        needsResave = true;
                    }
                    else if (jsonObject["StudioGroundVisible"] != null ||
                             jsonObject["StudioGridVisible"] != null ||
                             jsonObject["StudioSkyboxVisible"] != null ||
                             jsonObject["StudioTransparentBackground"] != null)
                    {
                        settings.StudioParameters = new StudioParametersSettings
                        {
                            GroundVisible = jsonObject.Value<bool?>("StudioGroundVisible") ?? false,
                            GridVisible = jsonObject.Value<bool?>("StudioGridVisible") ?? true,
                            SkyVisible = jsonObject.Value<bool?>("StudioSkyboxVisible") ?? false,
                            TransparentBackground = jsonObject.Value<bool?>("StudioTransparentBackground") ?? false
                        };
                        needsResave = true;
                    }
                }

                // Migrate the former shared display settings into the Studio preferences.
                if (jsonObject["VfxStudio"] == null && jsonObject["StudioParameters"] is JObject studioJson &&
                    (studioJson["VfxCameraPreset"] != null || studioJson["VfxWireframeMode"] != null))
                {
                    string legacyWire = studioJson.Value<string>("VfxWireframeMode") ?? "Off";
                    settings.Studio = new StudioSettings
                    {
                        CameraPreset = studioJson.Value<string>("VfxCameraPreset") ?? "Orbit",
                        ViewMode = LegacyStudioViewMode(legacyWire),
                        WireOverlay = string.Equals(legacyWire, "Overlay", StringComparison.OrdinalIgnoreCase)
                    };
                    needsResave = true;
                }
                else if (jsonObject["VfxStudio"] is JObject studioDisplayJson &&
                         studioDisplayJson["ViewMode"] == null &&
                         studioDisplayJson["WireframeMode"] != null)
                {
                    string legacyWire = studioDisplayJson.Value<string>("WireframeMode") ?? "Off";
                    settings.Studio ??= new StudioSettings();
                    settings.Studio.ViewMode = LegacyStudioViewMode(legacyWire);
                    settings.Studio.WireOverlay = string.Equals(legacyWire, "Overlay", StringComparison.OrdinalIgnoreCase);
                    needsResave = true;
                }

                settings.StudioParameters ??= GetDefaultSettings().StudioParameters;
                settings.Studio ??= GetDefaultSettings().Studio;

                if (jsonObject["StudioParameters"] is JObject currentStudioJson &&
                    currentStudioJson["SkyVisible"] == null &&
                    currentStudioJson["SkyboxVisible"] != null)
                {
                    settings.StudioParameters.SkyVisible = currentStudioJson.Value<bool?>("SkyboxVisible") ?? false;
                    needsResave = true;
                }

                // A previous AssetsManager build temporarily shared these controls through
                // StudioParameters. Carry those saved choices back into 3D Studio once, then keep
                // both viewers independent.
                JObject sharedDisplayJson = jsonObject["StudioParameters"] as JObject;
                JObject savedStudioJson = jsonObject["VfxStudio"] as JObject;
                if (savedStudioJson?["ViewMode"] == null)
                {
                    string sharedViewMode = sharedDisplayJson?.Value<string>("ViewMode");
                    if (!string.IsNullOrWhiteSpace(sharedViewMode))
                        settings.Studio.ViewMode = sharedViewMode;
                    needsResave = true;
                }
                if (savedStudioJson?["WireOverlay"] == null)
                {
                    bool? sharedWireOverlay = sharedDisplayJson?.Value<bool?>("WireOverlay");
                    if (sharedWireOverlay.HasValue)
                        settings.Studio.WireOverlay = sharedWireOverlay.Value;
                    needsResave = true;
                }
                settings.MonitoredAssets ??= new SafeList<MonitoredAsset>();
                settings.DiffHistory ??= new SafeList<HistoryEntry>();
                settings.FavoritePaths ??= new SafeList<string>();
                settings.SearchHistory ??= new SafeList<string>();
                settings.AudioPlaylists ??= new SafeList<AudioPlaylistPack>();
                settings.DownloadLocales ??= new SafeList<string>();
                settings.DiscoveredManifestLocales ??= new SafeList<string>();
                if (string.IsNullOrWhiteSpace(settings.PreferredLocale))
                {
                    settings.PreferredLocale = "en_US";
                }

                // Robustly initialize and heal ApiSettings
                if (settings.ApiSettings == null)
                {
                    settings.ApiSettings = GetDefaultSettings().ApiSettings;
                    needsResave = true;
                }
                else
                {
                    settings.ApiSettings.Token ??= new TokenInfo();
                }

                if (needsResave)
                {
                    settings.SaveInternal();
                }

                return settings;
            }
            finally
            {
                _saveSemaphore.Release();
            }
        }

        private static string LegacyStudioViewMode(string legacyWireframeMode) =>
            legacyWireframeMode?.ToLowerInvariant() switch
            {
                "only" => "Wireframe",
                _ => "Lit"
            };

        public static AppSettings GetDefaultSettings()
        {
            return new AppSettings
            {
                SyncHashesWithCDTB = true,
                EnableExtraction = false,
                OrganizeExtractedAssets = true,
                ReportGeneration = new ReportGenerationSettings
                {
                    Enabled = false,
                    FilterNew = false,
                    FilterModified = false,
                    FilterRenamed = false,
                    FilterRemoved = false
                },
                AssetWatcherUpdates = false,
                AssetTrackerTimer = false,
                SaveJsonHistory = false,
                SaveWadComparisonHistory = false,
                BackgroundUpdates = false,
                CheckPbeStatus = false,
                NewsUpdates = false,
                MinimizeToTrayOnClose = false,
                UpdateCheckFrequency = 10,
                AssetTrackerFrequency = 60,
                PbeStatusFrequency = 10,
                NewsUpdateFrequency = 30,
                LolPbeDirectory = null,
                LolLiveDirectory = null,
                TftPbeDirectory = null,
                DefaultExtractedSelectDirectory = null,
                CustomGroundLogoPath = null,
                GroundLogoScale = 1.0,
                GroundLogoOpacity = 1.0,
                StudioParameters = new StudioParametersSettings
                {
                    GroundVisible = false,
                    GridVisible = true,
                    SkyVisible = false,
                    StageVisible = false,
                    TransparentBackground = false,
                    EnableFxaa = true
                },
                Studio = new StudioSettings
                {
                    CameraPreset = "Orbit",
                    ViewMode = "Lit",
                    WireOverlay = false
                },
                AudioExportFormat = null,
                VideoExportFormat = VideoExportFormat.Original,
                ImageExportFormat = ImageExportFormat.Original,
                DataExportFormat = DataExportFormat.Original,
                LastPbeStatusMessage = null,
                LastPbeCheckTime = null,
                PreferredClient = PreferredClient.PBE,
                PreferredDirectory = PreferredDirectory.All,
                PreferredLocale = "en_US",
                HashesSizes = new ConcurrentDictionary<string, long>(),
                MonitoredAssets = new SafeList<MonitoredAsset>(),
                DiffHistory = new SafeList<HistoryEntry>(),
                FavoritePaths = new SafeList<string>(),
                SearchHistory = new SafeList<string>(),
                AudioPlaylists = new SafeList<AudioPlaylistPack>(),
                DownloadLocales = new SafeList<string>(),
                DiscoveredManifestLocales = new SafeList<string>(),
                ApiSettings = new ApiSettings
                {
                    Token = new TokenInfo(),
                    ClientTarget = ApiClientTarget.PBE,
                    OfflineCachePersistence = true
                },
            };
        }

        public static void SaveSettings(AppSettings settings)
        {
            settings.Save();
        }

        public static async Task SaveSettingsAsync(AppSettings settings)
        {
            await settings.SaveAsync();
        }

        public void ResetToDefaults()
        {
            var defaultSettings = GetDefaultSettings();

            AssetWatcherUpdates = defaultSettings.AssetWatcherUpdates;
            EnableExtraction = defaultSettings.EnableExtraction;
            OrganizeExtractedAssets = defaultSettings.OrganizeExtractedAssets;
            ReportGeneration = defaultSettings.ReportGeneration;
            LolPbeDirectory = defaultSettings.LolPbeDirectory;
            LolLiveDirectory = defaultSettings.LolLiveDirectory;
            TftPbeDirectory = defaultSettings.TftPbeDirectory;
            DefaultExtractedSelectDirectory = defaultSettings.DefaultExtractedSelectDirectory;
            CustomGroundLogoPath = defaultSettings.CustomGroundLogoPath;
            GroundLogoScale = defaultSettings.GroundLogoScale;
            GroundLogoOpacity = defaultSettings.GroundLogoOpacity;
            StudioParameters = defaultSettings.StudioParameters;
            Studio = defaultSettings.Studio;
            AudioExportFormat = defaultSettings.AudioExportFormat;
            VideoExportFormat = defaultSettings.VideoExportFormat;
            SmartImageExportFormat = defaultSettings.SmartImageExportFormat;
            SmartSvgExportFormat = defaultSettings.SmartSvgExportFormat;
            SmartDataExportFormat = defaultSettings.SmartDataExportFormat;
            AutoSvgExportFormat = defaultSettings.AutoSvgExportFormat;
            AutoWemExportFormat = defaultSettings.AutoWemExportFormat;
            ImageExportFormat = defaultSettings.ImageExportFormat;
            DataExportFormat = defaultSettings.DataExportFormat;
            SaveJsonHistory = defaultSettings.SaveJsonHistory;
            SaveWadComparisonHistory = defaultSettings.SaveWadComparisonHistory;
            BackgroundUpdates = defaultSettings.BackgroundUpdates;
            CheckPbeStatus = defaultSettings.CheckPbeStatus;
            NewsUpdates = defaultSettings.NewsUpdates;
            MinimizeToTrayOnClose = defaultSettings.MinimizeToTrayOnClose;
            LastPbeStatusMessage = defaultSettings.LastPbeStatusMessage;
            PreferredClient = defaultSettings.PreferredClient;
            PreferredDirectory = defaultSettings.PreferredDirectory;
            PreferredLocale = defaultSettings.PreferredLocale;
            UpdateCheckFrequency = defaultSettings.UpdateCheckFrequency;
            PbeStatusFrequency = defaultSettings.PbeStatusFrequency;
            NewsUpdateFrequency = defaultSettings.NewsUpdateFrequency;
            MonitoredAssets = defaultSettings.MonitoredAssets;
            DiffHistory = defaultSettings.DiffHistory;
            AssetTrackerTimer = defaultSettings.AssetTrackerTimer;
            AssetTrackerFrequency = defaultSettings.AssetTrackerFrequency;
            FavoritePaths = defaultSettings.FavoritePaths;
            SearchHistory = defaultSettings.SearchHistory;
            AudioPlaylists = defaultSettings.AudioPlaylists;
            DownloadLocales = defaultSettings.DownloadLocales;
            DiscoveredManifestLocales = defaultSettings.DiscoveredManifestLocales;
            ApiSettings = defaultSettings.ApiSettings;
            SyncHashesWithCDTB = defaultSettings.SyncHashesWithCDTB;
            // Preserve the last recorded local catalog sizes.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public class StudioParametersSettings : INotifyPropertyChanged
    {
        private bool _groundVisible;
        private bool _gridVisible = true;
        private bool _skyVisible;
        private bool _stageVisible;
        private bool _transparentBackground;
        private bool _enableFxaa = true;
        private string _antiAliasingMode = "Fxaa";
        private int _effectsQuality = 3;
        public int EffectsQuality
        {
            get => _effectsQuality;
            set { if (value is >= 0 and <= 4) SetProperty(ref _effectsQuality, value); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public bool GroundVisible
        {
            get => _groundVisible;
            set => SetProperty(ref _groundVisible, value);
        }

        public bool GridVisible
        {
            get => _gridVisible;
            set => SetProperty(ref _gridVisible, value);
        }

        public bool SkyVisible
        {
            get => _skyVisible;
            set => SetProperty(ref _skyVisible, value);
        }

        public bool StageVisible
        {
            get => _stageVisible;
            set => SetProperty(ref _stageVisible, value);
        }

        public bool TransparentBackground
        {
            get => _transparentBackground;
            set => SetProperty(ref _transparentBackground, value);
        }

        public string AntiAliasingMode
        {
            get => _antiAliasingMode;
            set
            {
                string mode = string.Equals(value, "Smaa", StringComparison.OrdinalIgnoreCase) ? "Smaa" : "Fxaa";
                if (_antiAliasingMode == mode) return;
                SetProperty(ref _antiAliasingMode, mode);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AntiAliasingSelection)));
            }
        }

        public bool EnableFxaa
        {
            get => _enableFxaa;
            set
            {
                if (_enableFxaa == value) return;
                SetProperty(ref _enableFxaa, value);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AntiAliasingSelection)));
            }
        }

        // The selector combines the existing persisted fields without changing saved settings.
        [JsonIgnore]
        public string AntiAliasingSelection
        {
            get => EnableFxaa ? AntiAliasingMode : "Off";
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (string.Equals(value, "Off", StringComparison.OrdinalIgnoreCase))
                    EnableFxaa = false;
                else
                {
                    AntiAliasingMode = value;
                    EnableFxaa = true;
                }
            }
        }

        private void SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>
    /// Persisted 3D Studio display choices. Shaders, Champion VFX, Map VFX and Map Structures are
    /// session-only: they start off on every launch so heavy content loads only when requested.
    /// </summary>
    public class StudioSettings
    {
        public string CameraPreset { get; set; } = "Orbit";
        public string ViewMode { get; set; } = "Lit";
        public bool WireOverlay { get; set; }
        public bool CharacterOutlines { get; set; } = true;
    }

    public class ReportGenerationSettings
    {
        public bool Enabled { get; set; }
        public bool FilterNew { get; set; }
        public bool FilterModified { get; set; }
        public bool FilterRenamed { get; set; }
        public bool FilterRemoved { get; set; }
    }

    public class SafeList<T> : IList<T>
    {
        private readonly List<T> _list = new List<T>();
        private readonly object _lock = new object();
        public SafeList() {}
        public SafeList(IEnumerable<T> col) => _list.AddRange(col ?? Enumerable.Empty<T>());
        public T this[int i] { get { lock(_lock) return _list[i]; } set { lock(_lock) _list[i] = value; } }
        public int Count { get { lock(_lock) return _list.Count; } }
        public bool IsReadOnly => false;
        public void Add(T item) { lock(_lock) _list.Add(item); }
        public void Clear() { lock(_lock) _list.Clear(); }
        public bool Contains(T item) { lock(_lock) return _list.Contains(item); }
        public void CopyTo(T[] array, int index) { lock(_lock) _list.CopyTo(array, index); }
        public int IndexOf(T item) { lock(_lock) return _list.IndexOf(item); }
        public void Insert(int index, T item) { lock(_lock) _list.Insert(index, item); }
        public bool Remove(T item) { lock(_lock) return _list.Remove(item); }
        public void RemoveAt(int index) { lock(_lock) _list.RemoveAt(index); }
        public IEnumerator<T> GetEnumerator() { lock(_lock) return new List<T>(_list).GetEnumerator(); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
