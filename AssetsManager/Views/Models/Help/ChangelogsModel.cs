using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Material.Icons;

namespace AssetsManager.Views.Models.Help
{
    public class ChangeItem
    {
        public string Text { get; set; }
        public bool IsSubheading { get; set; }
        public bool IsDescription { get; set; }
        public int IndentationLevel { get; set; }
        public Avalonia.Thickness ItemMargin => new(IndentationLevel * 12, 2, 0, 2);
        public FontWeight TextWeight => FontWeight.Normal;
        public IBrush TextForeground => new SolidColorBrush(Color.Parse(IsDescription ? "#94A3B8" : "#E2E8F0"));
        public bool ShowBullet => !IsDescription;
    }

    public class ChangeGroup
    {
        public string Title { get; set; }
        public MaterialIconKind Icon { get; set; }
        public IBrush IconColor { get; set; }
        public List<ChangeItem> Changes { get; set; } = new();
        public int ItemCount => Changes.Count;
    }

    public class ChangelogVersion : INotifyPropertyChanged
    {
        public string Version { get; set; }
        public bool IsLatest { get; set; }
        public string UpdateType { get; set; }
        public IBrush UpdateTypeColor { get; set; } = Brushes.Transparent;
        public IBrush UpdateTypeBackground { get; set; } = new SolidColorBrush(Color.Parse("#141B29"));
        public string UpdateDescription { get; set; }
        public bool HasDescription => !string.IsNullOrWhiteSpace(UpdateDescription);

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ChevronKind));
                }
            }
        }

        public MaterialIconKind ChevronKind => IsExpanded ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown;

        public List<ChangeGroup> Groups { get; set; } = new();

        public int TotalChanges => Groups.Sum(g => g.Changes.Count);
        public string SummaryText => TotalChanges > 0
            ? $"{Groups.Count} {(Groups.Count == 1 ? "category" : "categories")} · {TotalChanges} {(TotalChanges == 1 ? "entry" : "entries")}"
            : "Release notes";

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
