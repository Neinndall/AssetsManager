using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AssetsManager.Views.Models.Monitor
{
    // DTOs for Progression API
    public class ProgressionResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("milestones")]
        public List<ProgressionMilestone> Milestones { get; set; }
    }

    public class ProgressionMilestone
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("properties")]
        public Dictionary<string, object> Properties { get; set; }
    }

    // DTOs for Rewards API
    public class RewardsResponse
    {
        [JsonPropertyName("data")]
        public List<RewardGroup> Data { get; set; }
    }

    public class RewardGroup
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("rewards")]
        public List<RewardItem> Rewards { get; set; }
    }

    public class RewardItem
    {
        [JsonPropertyName("quantity")]
        public long Quantity { get; set; }

        [JsonPropertyName("media")]
        public RewardMedia Media { get; set; }

        [JsonPropertyName("localizations")]
        public RewardLocalization Localizations { get; set; }
    }

    public class RewardMedia
    {
        [JsonPropertyName("iconUrl")]
        public string IconUrl { get; set; }
    }

    public class RewardLocalization
    {
        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("details")]
        public string Details { get; set; }
    }

    // ViewModel for UI display
    public class PassRewardModel : INotifyPropertyChanged
    {
        private string _level;
        public string Level { get => _level; set => SetProperty(ref _level, value); }

        private string _title;
        public string Title { get => _title; set => SetProperty(ref _title, value); }

        private string _details;
        public string Details { get => _details; set => SetProperty(ref _details, value); }

        private string _iconUrl;
        private Bitmap _imageBitmap;

        public string IconUrl
        {
            get => _iconUrl;
            set
            {
                if (SetProperty(ref _iconUrl, value))
                {
                    LoadBitmapFromPath(value);
                }
            }
        }

        [JsonIgnore]
        public Bitmap ImageBitmap
        {
            get => _imageBitmap;
            private set
            {
                if (!ReferenceEquals(_imageBitmap, value))
                {
                    var previous = _imageBitmap;
                    _imageBitmap = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasImage));
                    previous?.Dispose();
                }
            }
        }

        [JsonIgnore]
        public bool HasImage => _imageBitmap != null;

        private long _quantity;
        public long Quantity
        {
            get => _quantity;
            set
            {
                if (SetProperty(ref _quantity, value))
                {
                    OnPropertyChanged(nameof(HasQuantity));
                    OnPropertyChanged(nameof(QuantityBadgeText));
                }
            }
        }

        [JsonIgnore]
        public bool HasQuantity => Quantity > 1;

        [JsonIgnore]
        public string QuantityBadgeText => $"x{Quantity}";

        private bool _isFree;
        public bool IsFree
        {
            get => _isFree;
            set
            {
                if (SetProperty(ref _isFree, value))
                {
                    OnPropertyChanged(nameof(TierLabel));
                    OnPropertyChanged(nameof(TierAccentBrush));
                    OnPropertyChanged(nameof(TierBadgeBackground));
                    OnPropertyChanged(nameof(TierBadgeBorder));
                }
            }
        }

        [JsonIgnore]
        public string TierLabel => IsFree ? "FREE" : "PASS";

        private static readonly IBrush FreeAccentBrush = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush PassAccentBrush = new SolidColorBrush(Color.Parse("#F59E0B"));
        private static readonly IBrush FreeBadgeBg = new SolidColorBrush(Color.Parse("#0D2820"));
        private static readonly IBrush PassBadgeBg = new SolidColorBrush(Color.Parse("#241D0E"));
        private static readonly IBrush FreeBadgeBorder = new SolidColorBrush(Color.Parse("#1A4D3E"));
        private static readonly IBrush PassBadgeBorder = new SolidColorBrush(Color.Parse("#4D3B12"));

        [JsonIgnore]
        public IBrush TierAccentBrush => IsFree ? FreeAccentBrush : PassAccentBrush;

        [JsonIgnore]
        public IBrush TierBadgeBackground => IsFree ? FreeBadgeBg : PassBadgeBg;

        [JsonIgnore]
        public IBrush TierBadgeBorder => IsFree ? FreeBadgeBorder : PassBadgeBorder;

        private void LoadBitmapFromPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                ImageBitmap = null;
                return;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using var ms = new MemoryStream(bytes);
                ImageBitmap = new Bitmap(ms);
            }
            catch
            {
                ImageBitmap = null;
            }
        }

        private string _originalTitle;
        public string OriginalTitle { get => _originalTitle; set => SetProperty(ref _originalTitle, value); }

        private string _originalIconUrl;
        public string OriginalIconUrl { get => _originalIconUrl; set => SetProperty(ref _originalIconUrl, value); }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
