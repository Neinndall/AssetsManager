using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json.Serialization;
using Avalonia.Media.Imaging;
using AssetsManager.Utils;

namespace AssetsManager.Views.Models.Monitor
{
    public class SalesCatalog
    {
        [JsonPropertyName("catalog")]
        public List<CatalogItem> Catalog { get; set; }
    }

    public class CatalogItem : INotifyPropertyChanged
    {
        [JsonPropertyName("itemId")]
        public int ItemId { get; set; }

        [JsonPropertyName("inventoryType")]
        public string InventoryType { get; set; }

        [JsonPropertyName("subInventoryType")]
        public string SubInventoryType { get; set; }

        [JsonPropertyName("rp")]
        public int? Rp { get; set; }

        private string _formattedOriginalPrice;
        public string FormattedOriginalPrice => _formattedOriginalPrice ??= Rp.HasValue ? $"Original Price: {Rp.Value} RP" : "Original Price: N/A";

        [JsonPropertyName("ip")]
        public int? Ip { get; set; }

        private string _name;

        [JsonPropertyName("name")]
        public string Name
        {
            get => _name;
            set => _name = value?.Trim();
        }

        [JsonPropertyName("sale")]
        public SaleInfo Sale { get; set; }

        private string _imagePath;
        private Bitmap _imageBitmap;

        [JsonIgnore]
        public string ImagePath
        {
            get => _imagePath;
            set
            {
                if (_imagePath != value)
                {
                    _imagePath = value;
                    LoadBitmapFromPath(value);
                    OnPropertyChanged();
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

        [JsonIgnore]
        public string OriginalPriceText => Rp.HasValue ? $"{Rp.Value} RP" : string.Empty;

        [JsonIgnore]
        public bool HasOriginalPrice => Rp.HasValue && Rp.Value > 0;

        [JsonIgnore]
        public string SalePriceText => Sale != null ? $"{Sale.Rp} RP" : "N/A";

        [JsonIgnore]
        public string DiscountBadgeText => Sale != null ? $"-{Sale.PercentOff}%" : string.Empty;

        [JsonIgnore]
        public string EndDateText => Sale?.FormattedEndDate ?? string.Empty;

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

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class SaleInfo
    {
        [JsonPropertyName("rp")]
        public int Rp { get; set; }

        [JsonPropertyName("percentOff")]
        public int PercentOff { get; set; }

        [JsonPropertyName("endDate")]
        public DateTime EndDateValue { get; set; }

        private string _formattedEndDate;
        public string FormattedEndDate => _formattedEndDate ??= FormatUtils.FormatTimeRemaining(EndDateValue);

        private string _formattedSaleDetails;
        public string FormattedSaleDetails => _formattedSaleDetails ??= $"Sale: {Rp} RP ({PercentOff}% off)";
    }
}
