using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Updater;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;

namespace AssetsManager.Views.Help
{
    public partial class UpdatesView : UserControl
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly UpdateManager _updateManager;

        public UpdatesView() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public UpdatesView(IServiceProvider serviceProvider, UpdateManager updateManager)
        {
            _serviceProvider = serviceProvider;
            _updateManager = updateManager;

            InitializeComponent();
            TxtCurrentVersion.Text = VersionInfo.Version;
        }

        private async void BtnOpenUpdateCenter_Click(object sender, RoutedEventArgs e)
        {
            var commitWindow = _serviceProvider.GetRequiredService<CommitHistoryWindow>();
            commitWindow.Initialize(VersionInfo.Version);

            var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
            if (owner != null && owner.IsVisible)
            {
                await commitWindow.ShowDialog(owner);
            }
            else
            {
                commitWindow.Show();
            }
        }

        private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            BtnCheckUpdates.IsEnabled = false;
            TxtStatusMessage.Text = "Contacting GitHub Releases...";
            try
            {
                var owner = TopLevel.GetTopLevel(this) as Window ?? App.MainWindowInstance;
                await _updateManager.CheckForUpdatesAsync(owner, showNoUpdatesMessage: true);
                TxtStatusMessage.Text = "Release check completed.";
            }
            catch (Exception ex)
            {
                TxtStatusMessage.Text = $"Update check failed: {ex.Message}";
            }
            finally
            {
                BtnCheckUpdates.IsEnabled = true;
            }
        }
    }
}
