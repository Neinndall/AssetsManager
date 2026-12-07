using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AssetsManager.Views.Help
{
    public partial class BugReportsView : UserControl
    {
        public BugReportsView()
        {
            InitializeComponent();
        }

        private void ReportBug_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://github.com/Neinndall/AssetsManager/issues") { UseShellExecute = true });
        }

        private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
        {
            string logsDir = Path.Combine(AppContext.BaseDirectory, "logs");
            if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{logsDir}\"") { UseShellExecute = true });
        }
    }
}
