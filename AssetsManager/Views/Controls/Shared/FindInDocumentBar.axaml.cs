using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit;

namespace AssetsManager.Views.Controls.Shared
{
    public partial class FindInDocumentBar : UserControl
    {
        private TextEditor _editor;
        private readonly DocumentMatches _matches = new();
        private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };

        public FindInDocumentBar()
        {
            InitializeComponent();
            _refreshTimer.Tick += (_, _) => RefreshCounter();
            Unloaded += (_, _) => StopTracking();
            Loaded += (_, _) =>
            {
                if (IsVisible) Attach(_editor);
            };
        }

        public void Attach(TextEditor editor)
        {
            StopTracking();
            _editor = editor;
            if (IsVisible && _editor != null)
            {
                _editor.TextChanged += EditorTextChanged;
                RefreshCounter();
            }
        }

        public void Open(TextEditor editor = null)
        {
            IsVisible = true;
            Attach(editor ?? _editor);
            if (_editor != null && _editor.SelectionLength > 0 && _editor.SelectionLength < 120)
            {
                string sel = _editor.SelectedText;
                if (!sel.Contains('\n') && !sel.Contains('\r'))
                    TxtQuery.Text = sel;
            }

            SelectMatch(previous: false, fromCaret: true);

            // Defer focus until Avalonia finishes showing the newly visible bar so Focus() is not ignored.
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsVisible) return;
                TxtQuery.Focus();
                TxtQuery.SelectAll();
            }, DispatcherPriority.Input);
        }

        public void Close()
        {
            StopTracking();
            IsVisible = false;
            _editor?.Focus();
        }

        private void StopTracking()
        {
            if (_editor != null) _editor.TextChanged -= EditorTextChanged;
            _refreshTimer.Stop();
            _matches.Clear();
        }

        private void EditorTextChanged(object sender, EventArgs e)
        {
            _matches.Clear();
            TxtMatches.Text = "0 / 0";
            // Avoid rescanning large editable documents on every keystroke.
            _refreshTimer.Stop();
            if (!string.IsNullOrEmpty(TxtQuery.Text)) _refreshTimer.Start();
        }

        private void RefreshCounter()
        {
            _refreshTimer.Stop();
            if (!IsVisible) return;
            _matches.Update(_editor?.Document, TxtQuery.Text, BtnCaseSensitive.IsChecked == true);
            UpdateCounter();
        }

        private void SelectMatch(bool previous, bool fromCaret = false)
        {
            if (!IsVisible) return;
            // Navigation can precede the deferred refresh after a document change.
            _refreshTimer.Stop();
            var document = _editor?.Document;
            _matches.Update(document, TxtQuery.Text, BtnCaseSensitive.IsChecked == true);
            if (document != null && _matches.Move(document, _editor.CaretOffset, previous, fromCaret) is { } match)
            {
                _editor.Select(match.Offset, match.Length);
                if (document != _editor.Document) return;
                var loc = document.GetLocation(match.Offset);
                _editor.ScrollTo(loc.Line, loc.Column);
            }
            UpdateCounter();
        }

        private void UpdateCounter() => TxtMatches.Text = $"{_matches.Position} / {_matches.Count}";

        private void TxtQuery_TextChanged(object sender, TextChangedEventArgs e) => SelectMatch(previous: false, fromCaret: true);
        private void CaseSensitive_Click(object sender, RoutedEventArgs e) => SelectMatch(previous: false, fromCaret: true);
        private void NextMatch_Click(object sender, RoutedEventArgs e) => SelectMatch(previous: false);
        private void PrevMatch_Click(object sender, RoutedEventArgs e) => SelectMatch(previous: true);
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void TxtQuery_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                bool prev = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                SelectMatch(prev);
                e.Handled = true;
            }
        }
    }
}
