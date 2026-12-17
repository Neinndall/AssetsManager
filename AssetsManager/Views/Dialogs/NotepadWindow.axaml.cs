using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AssetsManager.Views.Dialogs
{
    public partial class NotepadWindow : Window
    {
        private string _currentFilePath;
        private bool _wordWrap = true;

        private static readonly IBrush ActiveBrush = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush LinkForegroundBrush = new SolidColorBrush(Color.Parse("#58A6FF"));
        private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#64748B"));

        public NotepadWindow()
        {
            InitializeComponent();

            Editor.TextArea.Caret.CaretBrush = ActiveBrush;
            Editor.TextArea.TextView.LinkTextForegroundBrush = LinkForegroundBrush;
            Editor.TextArea.TextView.LinkTextUnderline = false;
            Editor.Options.RequireControlModifierForHyperlinkClick = true;
            Editor.TextChanged += (_, _) => UpdateStats();
            FindBar.Attach(Editor);
            Opened += (_, _) => Editor.TextArea.Focus();
            KeyDown += NotepadWindow_KeyDown;
            UpdateStats();
        }

        private void NotepadWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (e.Key == Key.O)
                {
                    OpenFile_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                }
                else if (e.Key == Key.S)
                {
                    SaveFile_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                }
                else if (e.Key == Key.F)
                {
                    FindBar.Open(Editor);
                    e.Handled = true;
                }
            }
        }

        private void UpdateStats()
        {
            int lines = Editor.Document?.LineCount ?? 1;
            int chars = Editor.Text?.Length ?? 0;
            StatsText.Text = $"Lines: {lines:N0}  ·  Characters: {chars:N0}";
        }

        private void ToggleWordWrap_Click(object sender, RoutedEventArgs e)
        {
            _wordWrap = !_wordWrap;
            Editor.WordWrap = _wordWrap;
            WordWrapIcon.Foreground = _wordWrap ? ActiveBrush : MutedBrush;
        }

        private async void OpenFile_Click(object sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Text / JSON File",
                AllowMultiple = false
            });

            var file = files.FirstOrDefault();
            if (file?.Path?.LocalPath is string path && File.Exists(path))
            {
                _currentFilePath = path;
                Editor.Text = await File.ReadAllTextAsync(path);
                string name = Path.GetFileName(path);
                FileNameText.Text = name;
                Title = $"{name} — Notepad";
            }
        }

        private async void SaveFile_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
            {
                await File.WriteAllTextAsync(_currentFilePath, Editor.Text ?? string.Empty);
                return;
            }

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Notes",
                DefaultExtension = "txt",
                SuggestedFileName = "notes.txt"
            });

            if (file?.Path?.LocalPath is string path)
            {
                _currentFilePath = path;
                await File.WriteAllTextAsync(path, Editor.Text ?? string.Empty);
                string name = Path.GetFileName(path);
                FileNameText.Text = name;
                Title = $"{name} — Notepad";
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            Editor.Text = string.Empty;
            _currentFilePath = null;
            FileNameText.Text = "Scratchpad";
            Title = "Notepad";
        }
    }
}
