using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Material.Icons;

namespace AssetsManager.Views.Models.Hashes
{
    public sealed class HashMethodSubItemModel : INotifyPropertyChanged
    {
        private bool _isSelected = true;

        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string BadgeText { get; init; } = string.Empty;
        public IBrush BadgeBrush { get; init; }
        public string EstimatedTime { get; init; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public sealed class HashMethodItemModel : INotifyPropertyChanged
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public MaterialIconKind IconKind { get; init; } = MaterialIconKind.LightningBolt;
        public string BadgeText { get; init; } = string.Empty;
        public IBrush BadgeBrush { get; init; }
        public string EstimatedTime { get; init; } = string.Empty;
        public int DomainIndex { get; init; }

        public ObservableCollection<HashMethodSubItemModel> SubMethods { get; } = new();
        public bool HasSubMethods => SubMethods.Count > 0;
        public int SelectedSubMethodsCount => SubMethods.Count(s => s.IsSelected);

        public void SelectAllSubMethods(bool select)
        {
            foreach (var sub in SubMethods)
            {
                sub.IsSelected = select;
            }
            OnPropertyChanged(nameof(SelectedSubMethodsCount));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
