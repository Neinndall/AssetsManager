using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Serilog;
using AssetsManager.Views.Models.Dialogs;

namespace AssetsManager.Views.Dialogs
{
    public partial class UpdateProgressWindow : Window
    {
        private readonly UpdateProgressModel _viewModel = new();

        public UpdateProgressWindow()
        {
            InitializeComponent();
            DataContext = _viewModel;
        }

        public void SetProgress(int percentage, string message)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => SetProgress(percentage, message));
                return;
            }

            Log.Debug("UpdateProgressWindow: Setting progress to {Percentage}% with message: {Message}", percentage, message);
            _viewModel.ProgressPercentage = percentage;

            if (message != null)
            {
                string details = message;
                if (details.StartsWith("Downloading... ", StringComparison.OrdinalIgnoreCase))
                    details = details.Substring("Downloading... ".Length);
                else if (details.StartsWith("Downloading ", StringComparison.OrdinalIgnoreCase))
                    details = details.Substring("Downloading ".Length);

                _viewModel.DetailsText = details;
            }
        }
    }
}
