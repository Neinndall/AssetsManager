using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Settings;

namespace AssetsManager.Views.Models.Shared
{
    public class SettingsModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private AppSettings _settings;
        public AppSettings Settings
        {
            get => _settings;
            set
            {
                _settings = value;
                NotifySettingsChanged();
            }
        }

        public List<int> UpdateFrequencies { get; } = new() { 3, 5, 10, 20, 30 };
        public List<int> AdvancedUpdateFrequencies { get; } = new() { 3, 5, 10, 20, 30, 60 };
        public List<string> AntiAliasingOptions { get; } = new() { "Off", "Fxaa", "Smaa" };
        public List<string> VfxQualityOptions { get; } = new() { "Very Low", "Low", "Medium", "High", "Very High" };

        public List<FormatOption<AudioExportFormat?>> AudioFormatOptions { get; } =
        [
            new() { Name = "Original", Value = null },
            .. Enum.GetValues<AudioExportFormat>().Select(format =>
                new FormatOption<AudioExportFormat?> { Name = format.ToString().ToUpperInvariant(), Value = format })
        ];

        public List<FormatOption<SvgExportFormat>> SvgFormatOptions { get; } = new()
        {
            new() { Name = "Original", Value = SvgExportFormat.Original },
            new() { Name = "PNG", Value = SvgExportFormat.Png }
        };

        public List<FormatOption<VideoExportFormat>> VideoFormatOptions { get; } = new()
        {
            new FormatOption<VideoExportFormat> { Name = "Original", Value = VideoExportFormat.Original },
            new FormatOption<VideoExportFormat> { Name = "MP4", Value = VideoExportFormat.Mp4 }
        };

        public List<FormatOption<ImageExportFormat>> ImageFormatOptions { get; } = new()
        {
            new FormatOption<ImageExportFormat> { Name = "Original", Value = ImageExportFormat.Original },
            new FormatOption<ImageExportFormat> { Name = "PNG", Value = ImageExportFormat.Png },
            new FormatOption<ImageExportFormat> { Name = "JPEG", Value = ImageExportFormat.Jpeg }
        };

        public List<FormatOption<DataExportFormat>> DataFormatOptions { get; } = new()
        {
            new FormatOption<DataExportFormat> { Name = "Original", Value = DataExportFormat.Original },
            new FormatOption<DataExportFormat> { Name = "JSON", Value = DataExportFormat.Json }
        };

        public List<FormatOption<PreferredClient>> PreferredClientOptions { get; } = new()
        {
            new FormatOption<PreferredClient> { Name = "PBE", Value = PreferredClient.PBE },
            new FormatOption<PreferredClient> { Name = "LIVE", Value = PreferredClient.LIVE }
        };

        public List<FormatOption<ApiClientTarget>> ApiClientTargetOptions { get; } = new()
        {
            new FormatOption<ApiClientTarget> { Name = "PBE", Value = ApiClientTarget.PBE },
            new FormatOption<ApiClientTarget> { Name = "LIVE", Value = ApiClientTarget.LIVE }
        };

        public List<FormatOption<PreferredDirectory>> PreferredDirectoryOptions { get; } = new()
        {
            new FormatOption<PreferredDirectory> { Name = "All", Value = PreferredDirectory.All },
            new FormatOption<PreferredDirectory> { Name = "Game", Value = PreferredDirectory.Game },
            new FormatOption<PreferredDirectory> { Name = "Plugins", Value = PreferredDirectory.Plugins }
        };

        public List<FormatOption<string>> PreferredLocaleOptions { get; } = LocaleOption.BuiltInCatalog
            .Select(l => new FormatOption<string> { Name = $"{l.Code} · {l.DisplayName}", Value = l.Code })
            .ToList();

        public FormatOption<AudioExportFormat?> SelectedAudioFormat
        {
            get => AudioFormatOptions.FirstOrDefault(o => o.Value == Settings?.AudioExportFormat) ?? AudioFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.AudioExportFormat = value.Value; OnPropertyChanged(nameof(SelectedAudioFormat)); } }
        }

        public FormatOption<VideoExportFormat> SelectedVideoFormat
        {
            get => VideoFormatOptions.FirstOrDefault(o => o.Value == Settings?.VideoExportFormat) ?? VideoFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.VideoExportFormat = value.Value; OnPropertyChanged(nameof(SelectedVideoFormat)); } }
        }

        public FormatOption<ImageExportFormat> SelectedSmartImageFormat
        {
            get => ImageFormatOptions.FirstOrDefault(o => o.Value == Settings?.SmartImageExportFormat) ?? ImageFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.SmartImageExportFormat = value.Value; OnPropertyChanged(nameof(SelectedSmartImageFormat)); } }
        }

        public FormatOption<SvgExportFormat> SelectedSmartSvgFormat
        {
            get => SvgFormatOptions.FirstOrDefault(o => o.Value == Settings?.SmartSvgExportFormat) ?? SvgFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.SmartSvgExportFormat = value.Value; OnPropertyChanged(nameof(SelectedSmartSvgFormat)); } }
        }

        public FormatOption<DataExportFormat> SelectedSmartDataFormat
        {
            get => DataFormatOptions.FirstOrDefault(o => o.Value == Settings?.SmartDataExportFormat) ?? DataFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.SmartDataExportFormat = value.Value; OnPropertyChanged(nameof(SelectedSmartDataFormat)); } }
        }

        public FormatOption<SvgExportFormat> SelectedAutoSvgFormat
        {
            get => SvgFormatOptions.FirstOrDefault(o => o.Value == Settings?.AutoSvgExportFormat) ?? SvgFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.AutoSvgExportFormat = value.Value; OnPropertyChanged(nameof(SelectedAutoSvgFormat)); } }
        }

        public FormatOption<AudioExportFormat?> SelectedAutoWemFormat
        {
            get => AudioFormatOptions.FirstOrDefault(o => o.Value == Settings?.AutoWemExportFormat) ?? AudioFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.AutoWemExportFormat = value.Value; OnPropertyChanged(nameof(SelectedAutoWemFormat)); } }
        }

        public FormatOption<ImageExportFormat> SelectedImageFormat
        {
            get => ImageFormatOptions.FirstOrDefault(o => o.Value == Settings?.ImageExportFormat) ?? ImageFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.ImageExportFormat = value.Value; OnPropertyChanged(nameof(SelectedImageFormat)); } }
        }

        public FormatOption<DataExportFormat> SelectedDataFormat
        {
            get => DataFormatOptions.FirstOrDefault(o => o.Value == Settings?.DataExportFormat) ?? DataFormatOptions[0];
            set { if (Settings != null && value != null) { Settings.DataExportFormat = value.Value; OnPropertyChanged(nameof(SelectedDataFormat)); } }
        }

        public FormatOption<PreferredClient> SelectedPreferredClient
        {
            get => PreferredClientOptions.FirstOrDefault(o => o.Value == Settings?.PreferredClient) ?? PreferredClientOptions[0];
            set { if (Settings != null && value != null) { Settings.PreferredClient = value.Value; OnPropertyChanged(nameof(SelectedPreferredClient)); } }
        }

        public FormatOption<ApiClientTarget> SelectedApiClientTarget
        {
            get => ApiClientTargetOptions.FirstOrDefault(o => o.Value == Settings?.ApiSettings?.ClientTarget) ?? ApiClientTargetOptions[0];
            set { if (Settings?.ApiSettings != null && value != null) { Settings.ApiSettings.ClientTarget = value.Value; OnPropertyChanged(nameof(SelectedApiClientTarget)); } }
        }

        public FormatOption<PreferredDirectory> SelectedPreferredDirectory
        {
            get => PreferredDirectoryOptions.FirstOrDefault(o => o.Value == Settings?.PreferredDirectory) ?? PreferredDirectoryOptions[0];
            set { if (Settings != null && value != null) { Settings.PreferredDirectory = value.Value; OnPropertyChanged(nameof(SelectedPreferredDirectory)); } }
        }

        public FormatOption<string> SelectedPreferredLocale
        {
            get
            {
                string current = LocaleOption.NormalizeCode(Settings?.PreferredLocale) ?? "en_US";
                return PreferredLocaleOptions.FirstOrDefault(o => string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase))
                       ?? PreferredLocaleOptions[0];
            }
            set
            {
                if (Settings != null && value != null)
                {
                    Settings.PreferredLocale = value.Value;
                    OnPropertyChanged(nameof(SelectedPreferredLocale));
                }
            }
        }

        public void NotifySettingsChanged()
        {
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(SelectedAudioFormat));
            OnPropertyChanged(nameof(SelectedVideoFormat));
            OnPropertyChanged(nameof(SelectedSmartImageFormat));
            OnPropertyChanged(nameof(SelectedSmartSvgFormat));
            OnPropertyChanged(nameof(SelectedSmartDataFormat));
            OnPropertyChanged(nameof(SelectedAutoSvgFormat));
            OnPropertyChanged(nameof(SelectedAutoWemFormat));
            OnPropertyChanged(nameof(SelectedImageFormat));
            OnPropertyChanged(nameof(SelectedDataFormat));
            OnPropertyChanged(nameof(SelectedPreferredClient));
            OnPropertyChanged(nameof(SelectedApiClientTarget));
            OnPropertyChanged(nameof(SelectedPreferredDirectory));
            OnPropertyChanged(nameof(SelectedPreferredLocale));
        }

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
