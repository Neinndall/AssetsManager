using Avalonia.Controls;
using Avalonia.Media;
using Material.Icons;

namespace AssetsManager.Views.Settings
{
    public partial class SettingsSectionHeader : UserControl
    {
        public SettingsSectionHeader() => InitializeComponent();

        public string Title
        {
            get => SectionTitle.Text;
            set => SectionTitle.Text = value;
        }

        public string Description
        {
            get => SectionDescription.Text;
            set => SectionDescription.Text = value;
        }

        public MaterialIconKind Icon
        {
            get => SectionIcon.Kind;
            set => SectionIcon.Kind = value;
        }

        public Color Accent
        {
            get => (SectionIcon.Foreground as ISolidColorBrush)?.Color ?? default;
            set
            {
                SectionIcon.Foreground = new SolidColorBrush(value);
                IconTile.Background = new SolidColorBrush(Color.FromArgb(0x16, value.R, value.G, value.B));
            }
        }
    }
}
