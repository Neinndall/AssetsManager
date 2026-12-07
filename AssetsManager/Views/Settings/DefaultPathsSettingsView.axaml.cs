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

        private async Task<string> PickFolderAsync(string title)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider == null) return null;

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });

            return folders.FirstOrDefault()?.Path?.LocalPath;
        }

        private async void BtnBrowsePbe_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select League of Legends PBE Directory");
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.LolPbeDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseLive_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select League of Legends Live Directory");
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.LolLiveDirectory = path;
                ViewModel.NotifySettingsChanged();
            }
        }

        private async void BtnBrowseExtraction_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.Settings == null) return;
            var path = await PickFolderAsync("Select Default Extraction Directory");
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

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Viewport Ground Logo",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Ground Logo Image") { Patterns = new[] { "*.png", "*.webp" } },
                    FilePickerFileTypes.All
                }
            });

            var path = files.FirstOrDefault()?.Path?.LocalPath;
            if (!string.IsNullOrEmpty(path))
            {
                ViewModel.Settings.CustomGroundLogoPath = path;
                ViewModel.NotifySettingsChanged();
            }
        }
    }
}
