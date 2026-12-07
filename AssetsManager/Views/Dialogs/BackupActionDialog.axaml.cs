using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AssetsManager.Views.Dialogs
{
    public enum BackupAction
    {
        None,
        Overwrite,
        Clone
    }

    public partial class BackupActionDialog : Window
    {
        public BackupAction SelectedAction { get; private set; } = BackupAction.None;

        public BackupActionDialog()
        {
            InitializeComponent();
        }

        private void DragRegion_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        }

        private void OverwriteButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = BackupAction.Overwrite;
            Close(true);
        }

        private void CloneButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = BackupAction.Clone;
            Close(true);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = BackupAction.None;
            Close(false);
        }
    }
}
