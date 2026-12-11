using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace AssetsManager.Utils
{
    public static class StorageProviderExtensions
    {
        public static async Task<IStorageFolder> TryGetStartLocationAsync(this IStorageProvider storageProvider, string path)
        {
            if (storageProvider == null || string.IsNullOrWhiteSpace(path)) return null;

            string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

            try
            {
                return await storageProvider.TryGetFolderFromPathAsync(new Uri(dir));
            }
            catch
            {
                return null;
            }
        }
    }
}
