using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Material.Icons;
using AssetsManager.Utils;

namespace AssetsManager.Views.Models.Explorer
{
    public class FavoriteItemModel : INotifyPropertyChanged
    {
        public string VirtualPath { get; set; }
        public string DisplayName { get; set; }

        private (MaterialIconKind Kind, IBrush Color)? _nodeIcon;
        public MaterialIconKind NodeIconKind => (_nodeIcon ?? GetFileIcon()).Kind;
        public IBrush NodeIconColor => (_nodeIcon ?? GetFileIcon()).Color;

        internal void UpdateNodeIcon(FileSystemNodeModel node)
        {
            if (node == null) return;
            var icon = NodeIconResolver.Resolve(node, showExpanded: false);
            if (_nodeIcon == icon) return;

            _nodeIcon = icon;
            OnPropertyChanged(nameof(NodeIconKind));
            OnPropertyChanged(nameof(NodeIconColor));
        }

        private (MaterialIconKind Kind, IBrush Color) GetFileIcon()
            => NodeIconResolver.ResolveByExtension(Path.GetExtension(DisplayName));

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
