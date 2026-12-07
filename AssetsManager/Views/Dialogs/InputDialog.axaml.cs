using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AssetsManager.Views.Dialogs
{
    public partial class InputDialog : Window
    {
        public string InputText
        {
            get => InputTextBox.Text ?? string.Empty;
            set => InputTextBox.Text = value;
        }

        public InputDialog()
        {
            InitializeComponent();
            Opened += (_, _) =>
            {
                InputTextBox.Focus();
                InputTextBox.SelectAll();
            };
        }

        internal static void ApplyMultiLineMode(TextBox textBox, bool isMultiLine)
        {
            textBox.AcceptsReturn = isMultiLine;
            textBox.TextWrapping = isMultiLine ? TextWrapping.Wrap : TextWrapping.NoWrap;
            textBox.MinHeight = isMultiLine ? 96 : 34;
            textBox.VerticalContentAlignment = isMultiLine
                ? Avalonia.Layout.VerticalAlignment.Top
                : Avalonia.Layout.VerticalAlignment.Center;
        }

        public void Initialize(string title, string question, string defaultAnswer = "", bool isMultiLine = false)
        {
            Title = title;
            TitleTextBlock.Text = title;
            QuestionTextBlock.Text = question;
            ApplyMultiLineMode(InputTextBox, isMultiLine);
            InputText = defaultAnswer;
            BtnOk.IsDefault = !isMultiLine;
        }

        private void DragRegion_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e) => Close(true);
        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close(false);
    }
}
