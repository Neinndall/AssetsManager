using Avalonia.Controls;
using AssetsManager.Views.Models.Help;

namespace AssetsManager.Views.Help
{
    public partial class AboutView : UserControl
    {
        public AboutView()
        {
            InitializeComponent();
            DataContext = new AboutModel();
        }
    }
}
