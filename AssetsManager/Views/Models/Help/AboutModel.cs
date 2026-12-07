using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using AssetsManager.Utils;
using Material.Icons;

namespace AssetsManager.Views.Models.Help
{
    public class AboutModel : INotifyPropertyChanged
    {
        private static IBrush _cachedBuildBrush;
        public string ApplicationVersion => VersionInfo.Version;
        public string BuildType => VersionInfo.IsQA ? "EXPERIMENTAL BUILD" : "STABLE BUILD";
        public MaterialIconKind BuildIcon => VersionInfo.IsQA ? MaterialIconKind.Flask : MaterialIconKind.CheckDecagram;

        public IBrush BuildBrush => _cachedBuildBrush ??= new SolidColorBrush(
            Color.Parse(VersionInfo.IsQA ? "#F59E0B" : "#34D399"));

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
