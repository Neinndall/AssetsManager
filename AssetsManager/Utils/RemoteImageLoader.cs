using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Lightweight async HTTP image loader with in-memory Bitmap cache for Avalonia Image controls.
    /// </summary>
    public static class RemoteImageLoader
    {
        private static readonly ConcurrentDictionary<string, Bitmap> Cache = new(StringComparer.OrdinalIgnoreCase);

        public static readonly AttachedProperty<string> SourceUrlProperty =
            AvaloniaProperty.RegisterAttached<Image, string>("SourceUrl", typeof(RemoteImageLoader));

        static RemoteImageLoader()
        {
            SourceUrlProperty.Changed.AddClassHandler<Image>(OnSourceUrlChanged);
        }

        public static string GetSourceUrl(Image image) => image.GetValue(SourceUrlProperty);
        public static void SetSourceUrl(Image image, string value) => image.SetValue(SourceUrlProperty, value);

        private static async void OnSourceUrlChanged(Image image, AvaloniaPropertyChangedEventArgs e)
        {
            string url = e.NewValue as string;
            if (string.IsNullOrWhiteSpace(url))
            {
                image.Source = null;
                return;
            }

            if (Cache.TryGetValue(url, out var cached))
            {
                image.Source = cached;
                return;
            }

            image.Source = null;
            var bitmap = await LoadBitmapAsync(url);
            if (bitmap != null && string.Equals(GetSourceUrl(image), url, StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (string.Equals(GetSourceUrl(image), url, StringComparison.OrdinalIgnoreCase))
                    {
                        image.Source = bitmap;
                    }
                });
            }
        }

        public static async Task<Bitmap> LoadBitmapAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (Cache.TryGetValue(url, out var cached)) return cached;

            try
            {
                var http = App.ServiceProvider?.GetService<HttpClient>() ?? new HttpClient();
                var bytes = await http.GetByteArrayAsync(url);
                if (bytes == null || bytes.Length == 0) return null;

                using var ms = new MemoryStream(bytes);
                var bitmap = new Bitmap(ms);
                Cache.TryAdd(url, bitmap);
                return bitmap;
            }
            catch
            {
                return null;
            }
        }
    }
}
