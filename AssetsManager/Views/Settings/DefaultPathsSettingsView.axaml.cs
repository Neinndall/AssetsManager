using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using AssetsManager.Views.Models.Shared;

namespace AssetsManager.Views.Settings
{
    public partial class DefaultPathsSettingsView : UserControl
    {
        public SettingsModel ViewModel => DataContext as SettingsModel;

        public DefaultPathsSettingsView()
        {
            InitializeComponent();
        }

        private async Task<string> PickFolderAsync(string title, string initialDirectory = null)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider == null) return null;

            IStorageFolder startLocation = null;
            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                startLocation = await topLevel.StorageProvider.TryGetFolderFromPathAsync(initialDirectory);
            }

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = startLocation
            });

            var folder = folders.FirstOrDefault();
            return folder?.TryGetLocalPath() ?? folder?.Path?.LocalPath;
        }

        private async void BtnBrowsePbe_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select League of Legends PBE Directory", ViewModel.Settings.LolPbeDirectory);
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.LolPbeDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseLive_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select League of Legends Live Directory", ViewModel.Settings.LolLiveDirectory);
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.LolLiveDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseTftPbe_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select Teamfight Tactics PBE Directory", ViewModel.Settings.TftPbeDirectory);
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.TftPbeDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseExtraction_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select Default Extraction Directory", ViewModel.Settings.DefaultExtractedSelectDirectory);
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.DefaultExtractedSelectDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseGroundLogo_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider == null) return;

            IStorageFolder startLocation = null;
            string currentDir = !string.IsNullOrWhiteSpace(ViewModel.Settings.CustomGroundLogoPath)
                ? Path.GetDirectoryName(ViewModel.Settings.CustomGroundLogoPath)
                : null;
            if (!string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir))
            {
                startLocation = await topLevel.StorageProvider.TryGetFolderFromPathAsync(currentDir);
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Viewport Ground Logo",
                AllowMultiple = false,
                SuggestedStartLocation = startLocation,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Ground Logo Image") { Patterns = new[] { "*.png", "*.webp" } },
                    FilePickerFileTypes.All
                }
            });

            var file = files.FirstOrDefault();
            var path = file?.TryGetLocalPath() ?? file?.Path?.LocalPath;
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.CustomGroundLogoPath = path;
                ViewModel.NotifySettingsChanged();
            }
        }
    }
}
