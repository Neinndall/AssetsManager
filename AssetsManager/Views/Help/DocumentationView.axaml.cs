using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AssetsManager.Views.Help
{
    public partial class DocumentationView : UserControl
    {
        public DocumentationView()
        {
            InitializeComponent();
        }

        private void OpenDocs_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://github.com/Neinndall/AssetsManager#readme") { UseShellExecute = true });
        }
    }
}
