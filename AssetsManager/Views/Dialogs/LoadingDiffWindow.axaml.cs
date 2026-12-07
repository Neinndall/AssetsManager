using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AssetsManager.Views.Dialogs
{
    public partial class LoadingDiffWindow : Window
    {
        public LoadingDiffWindow()
        {
            InitializeComponent();
        }

        public void SetTitleText(string title)
        {
            if (TxtTitle != null) TxtTitle.Text = title;
        }

        public void UpdateStage(string description, double progress)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (TxtDescription != null) TxtDescription.Text = description;
                if (ProgressBar != null) ProgressBar.Value = progress;
            }, DispatcherPriority.Render);
        }
    }
}
