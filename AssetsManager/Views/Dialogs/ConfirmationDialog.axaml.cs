using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Material.Icons;

namespace AssetsManager.Views.Dialogs
{
    public enum CustomMessageBoxIcon
    {
        None,
        Info,
        Question,
        Warning,
        Error,
        Success
    }

    public enum CustomMessageBoxButtons
    {
        YesNo,
        OK
    }

    public partial class ConfirmationDialog : Window
    {
        public bool? Result { get; private set; }

        public ConfirmationDialog()
        {
            InitializeComponent();
        }

        public void Initialize(
            string title,
            string message,
            CustomMessageBoxButtons buttons = CustomMessageBoxButtons.YesNo,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.None)
        {
            Title = title;
            TitleTextBlock.Text = title;
            MessageTextBlock.Text = message;

            if (buttons == CustomMessageBoxButtons.OK)
            {
                YesNoPanel.IsVisible = false;
                BtnOk.IsVisible = true;
                BtnOk.IsDefault = true;
                BtnOk.IsCancel = true;
            }
            else
            {
                YesNoPanel.IsVisible = true;
                BtnOk.IsVisible = false;
                BtnYes.IsDefault = true;
                BtnNo.IsCancel = true;
            }

            var (kind, accentHex, badgeBgHex, badgeBorderHex) = icon switch
            {
                CustomMessageBoxIcon.Question => (MaterialIconKind.HelpCircleOutline, "#818CF8", "#1B1633", "#352B63"),
                CustomMessageBoxIcon.Warning => (MaterialIconKind.AlertOutline, "#F59E0B", "#241D0E", "#4D3B12"),
                CustomMessageBoxIcon.Error => (MaterialIconKind.CloseCircleOutline, "#F87171", "#28121B", "#5B1B30"),
                CustomMessageBoxIcon.Success => (MaterialIconKind.CheckCircleOutline, "#34D399", "#0D2820", "#1A4D3E"),
                _ => (MaterialIconKind.InformationOutline, "#38BDF8", "#0E2438", "#1C3D5A")
            };

            var accentBrush = new SolidColorBrush(Color.Parse(accentHex));
            IconControl.Kind = kind;
            IconControl.Foreground = accentBrush;
            AccentBar.Background = accentBrush;
            IconBadge.Background = new SolidColorBrush(Color.Parse(badgeBgHex));
            IconBadge.BorderBrush = new SolidColorBrush(Color.Parse(badgeBorderHex));
        }

        private void DragRegion_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            Close(false);
        }

        private void BtnYes_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            Close(true);
        }

        private void BtnNo_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            Close(false);
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            Close(true);
        }
    }
}
