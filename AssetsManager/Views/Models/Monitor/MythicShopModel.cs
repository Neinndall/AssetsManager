using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using AssetsManager.Utils.Framework;

namespace AssetsManager.Views.Models.Monitor
{
    public class MythicShopResponse
    {
        [JsonPropertyName("data")]
        public List<MythicShopData> Data { get; set; }
    }

    public class MythicShopData
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("displayMetadata")]
        public MythicShopDisplayMetadata DisplayMetadata { get; set; }

        [JsonPropertyName("catalogEntries")]
        public List<MythicShopCatalogEntry> CatalogEntries { get; set; }
    }

    public class MythicShopDisplayMetadata
    {
        [JsonPropertyName("shoppefront")]
        public MythicShoppefrontMetadata Shoppefront { get; set; }
    }

    public class MythicShoppefrontMetadata
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("categories")]
        public List<string> Categories { get; set; }
    }

    public class MythicShopCatalogEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("purchaseUnits")]
        public List<MythicShopPurchaseUnit> PurchaseUnits { get; set; }

        [JsonPropertyName("endTime")]
        public DateTime EndTime { get; set; }
    }

    public class MythicShopPurchaseUnit
    {
        [JsonPropertyName("paymentOptions")]
        public List<MythicShopPaymentOption> PaymentOptions { get; set; }

        [JsonPropertyName("fulfillment")]
        public MythicShopFulfillment Fulfillment { get; set; }
    }

    public class MythicShopPaymentOption
    {
        [JsonPropertyName("payments")]
        public List<MythicShopPayment> Payments { get; set; }
    }

    public class MythicShopPayment
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("currencyId")]
        public string CurrencyId { get; set; }

        [JsonPropertyName("delta")]
        public int Delta { get; set; }

        [JsonPropertyName("finalDelta")]
        public int? FinalDelta { get; set; }
    }

    public class MythicShopFulfillment
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("itemId")]
        public string ItemId { get; set; }
    }

    public class MythicShopCategory : INotifyPropertyChanged
    {
        public string CategoryName { get; set; }
        public ObservableRangeCollection<MythicShopModel> Items { get; set; }

        public MythicShopCategory()
        {
            Items = new ObservableRangeCollection<MythicShopModel>();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class MythicShopModel : INotifyPropertyChanged
    {
        private string _name;
        public string Name { get => _name; set => SetProperty(ref _name, value); }

        public string ItemId { get; set; }

        private int _price;
        public int Price { get => _price; set => SetProperty(ref _price, value); }

        private string _endTime;
        public string EndTime { get => _endTime; set => SetProperty(ref _endTime, value); }

        private string _imagePath;
        private Bitmap _imageBitmap;

        public string ImagePath
        {
            get => _imagePath;
            set
            {
                if (SetProperty(ref _imagePath, value))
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

        [JsonIgnore]
        public bool HasEndTime => !string.IsNullOrWhiteSpace(EndTime);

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
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return true;
        }
    }
}
