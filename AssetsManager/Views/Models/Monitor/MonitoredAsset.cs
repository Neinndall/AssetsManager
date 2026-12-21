using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AssetsManager.Views.Models.Monitor
{
    public enum AssetSourceType
    {
        Game,
        Plugins
    }

    public enum AssetStatus
    {
        UpToDate,
        Updated,
        Error,
        Pending
    }

    public class MonitoredAsset : INotifyPropertyChanged
    {
        private string _alias;
        private string _assetPath;
        private string _wadName;
        private string _internalPath;
        private string _version;
        private AssetSourceType _sourceType;
        private ulong _lastKnownHash;

        private static readonly IBrush DefaultStatusBrush = new ImmutableSolidColorBrush(Color.Parse("#64748B"));

        public MonitoredAsset()
        {
            Status = AssetStatus.Pending;
            StatusColor = DefaultStatusBrush;
        }

        public string Version
        {
            get => _version;
            set { if (_version != value) { _version = value; OnPropertyChanged(); } }
        }

        private DateTime _lastUpdated;
        private AssetStatus _status;
        private IBrush _statusColor;
        private bool _hasChanges;
        private string _cachedStatusText;
        private string _cachedLastCheckedInfo;

        public string Alias
        {
            get => _alias;
            set { if (_alias != value) { _alias = value; OnPropertyChanged(); } }
        }

        public string AssetPath
        {
            get => _assetPath;
            set { if (_assetPath != value) { _assetPath = value; OnPropertyChanged(); } }
        }

        public string WadName
        {
            get => _wadName;
            set { if (_wadName != value) { _wadName = value; OnPropertyChanged(); } }
        }

        public string InternalPath
        {
            get => _internalPath;
            set { if (_internalPath != value) { _internalPath = value; OnPropertyChanged(); } }
        }

        public AssetSourceType SourceType
        {
            get => _sourceType;
            set { if (_sourceType != value) { _sourceType = value; OnPropertyChanged(); } }
        }

        public ulong LastKnownHash
        {
            get => _lastKnownHash;
            set { if (_lastKnownHash != value) { _lastKnownHash = value; OnPropertyChanged(); } }
        }

        public DateTime LastUpdated
        {
            get => _lastUpdated;
            set
            {
                if (_lastUpdated != value)
                {
                    _lastUpdated = value;
                    _cachedLastCheckedInfo = null;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(FormattedLastUpdated));
                    UpdateStatusInfo();
                }
            }
        }

        public string FormattedLastUpdated =>
            LastUpdated == DateTime.MinValue ? "Not checked yet" : LastUpdated.ToString("dd MMM yyyy · HH:mm");

        public AssetStatus Status
        {
            get => _status;
            set { if (_status != value) { _status = value; _cachedStatusText = null; _cachedLastCheckedInfo = null; OnPropertyChanged(); OnPropertyChanged(nameof(StatusText)); UpdateStatusInfo(); } }
        }

        public string StatusText => _cachedStatusText ??= GetStatusText();

        [Newtonsoft.Json.JsonIgnore]
        public IBrush StatusColor
        {
            get => _statusColor;
            set { if (_statusColor != value) { _statusColor = value; OnPropertyChanged(); } }
        }

        public bool HasChanges
        {
            get => _hasChanges;
            set { if (_hasChanges != value) { _hasChanges = value; OnPropertyChanged(); } }
        }

        public string LastCheckedInfo => _cachedLastCheckedInfo ??= $"Status: {GetStatusText()} | Last Update: {(_lastUpdated == DateTime.MinValue ? "N/A" : _lastUpdated.ToString("yyyy-MMM-dd HH:mm"))}";

        private string GetStatusText()
        {
            return Status switch
            {
                AssetStatus.UpToDate => "Up-to-date",
                AssetStatus.Updated => "Updated",
                AssetStatus.Error => "Error",
                AssetStatus.Pending => "Pending check",
                _ => "Unknown"
            };
        }

        private void UpdateStatusInfo()
        {
            OnPropertyChanged(nameof(LastCheckedInfo));
        }

        public string OldFilePath { get; set; }
        public string NewFilePath { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;
        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
