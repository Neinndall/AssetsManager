using System;
using System.Collections.Generic;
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
        private readonly List<(int Offset, int Length)> _matches = new();
        private int _currentIndex = -1;

        public FindInDocumentBar()
        {
            InitializeComponent();
        }

        public void Attach(TextEditor editor)
        {
            _editor = editor;
        }

        public void Open(TextEditor editor = null)
        {
            if (editor != null) _editor = editor;
            IsVisible = true;

            if (_editor != null && _editor.SelectionLength > 0 && _editor.SelectionLength < 120)
            {
                string sel = _editor.SelectedText;
                if (!sel.Contains('\n') && !sel.Contains('\r'))
                    TxtQuery.Text = sel;
            }

            RefreshMatches(jumpToNearest: true);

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
            IsVisible = false;
            _editor?.Focus();
        }

        private void RefreshMatches(bool jumpToNearest)
        {
            _matches.Clear();
            _currentIndex = -1;

            string query = TxtQuery?.Text;
            string text = _editor?.Text;
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(text))
            {
                TxtMatches.Text = "0 / 0";
                return;
            }

            var comparison = BtnCaseSensitive?.IsChecked == true
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase;

            int pos = 0;
            while ((pos = text.IndexOf(query, pos, comparison)) >= 0)
            {
                _matches.Add((pos, query.Length));
                pos += Math.Max(1, query.Length);
                if (_matches.Count >= 5000) break;
            }

            if (_matches.Count == 0)
            {
                TxtMatches.Text = "0 / 0";
                return;
            }

            if (jumpToNearest)
            {
                int caret = _editor.CaretOffset;
                _currentIndex = _matches.FindIndex(m => m.Offset >= caret);
                if (_currentIndex < 0) _currentIndex = 0;
                SelectMatch(_currentIndex);
            }
            else
            {
                TxtMatches.Text = $"0 / {_matches.Count}";
            }
        }

        private void SelectMatch(int index)
        {
            if (_editor == null || _matches.Count == 0) return;
            _currentIndex = (index % _matches.Count + _matches.Count) % _matches.Count;
            var (offset, length) = _matches[_currentIndex];
            _editor.Select(offset, length);
            var loc = _editor.Document.GetLocation(offset);
            _editor.ScrollTo(loc.Line, loc.Column);
            TxtMatches.Text = $"{_currentIndex + 1} / {_matches.Count}";
        }

        private void TxtQuery_TextChanged(object sender, TextChangedEventArgs e) => RefreshMatches(jumpToNearest: true);
        private void CaseSensitive_Click(object sender, RoutedEventArgs e) => RefreshMatches(jumpToNearest: true);
        private void NextMatch_Click(object sender, RoutedEventArgs e) => SelectMatch(_currentIndex + 1);
        private void PrevMatch_Click(object sender, RoutedEventArgs e) => SelectMatch(_currentIndex - 1);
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
                SelectMatch(_currentIndex + (prev ? -1 : 1));
                e.Handled = true;
            }
        }
    }
}
