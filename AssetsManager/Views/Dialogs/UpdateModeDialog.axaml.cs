using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AssetsManager.Views.Dialogs
{
    public enum UpdateMode
    {
        None,
        CleanWithoutSaving,
        CleanWithSaving
    }

    public partial class UpdateModeDialog : Window
    {
        public UpdateMode SelectedMode { get; private set; } = UpdateMode.None;

        public UpdateModeDialog()
        {
            InitializeComponent();
        }

        private void CleanUpdateNoSaveButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedMode = UpdateMode.CleanWithoutSaving;
            Close(true);
        }

        private void CleanUpdateWithSaveButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedMode = UpdateMode.CleanWithSaving;
            Close(true);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedMode = UpdateMode.None;
            Close(false);
        }
    }
}
