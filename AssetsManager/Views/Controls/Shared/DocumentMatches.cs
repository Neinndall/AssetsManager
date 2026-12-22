using System;
using System.Collections.Generic;
using AvaloniaEdit.Document;

namespace AssetsManager.Views.Controls.Shared
{
    internal sealed class DocumentMatches
    {
        private readonly List<int> _offsets = new();
        private ITextSourceVersion _version;
        private string _query;
        private bool _matchCase;
        private int _index = -1;

        public int Count => _offsets.Count;
        public int Position => _index + 1;

        public void Clear()
        {
            _offsets.Clear();
            _version = null;
            _query = null;
            _index = -1;
        }

        public void Update(TextDocument document, string query, bool matchCase)
        {
            if (document == null || string.IsNullOrEmpty(query))
            {
                Clear();
                return;
            }

            // Equal lengths do not imply equal content, even within the same editor.
            if (ReferenceEquals(document.Version, _version) && query == _query && matchCase == _matchCase)
                return;

            Clear();
            _version = document.Version;
            _query = query;
            _matchCase = matchCase;
            string text = document.Text;
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int pos = 0;
            while (_offsets.Count < 5000 && (pos = text.IndexOf(query, pos, comparison)) >= 0)
            {
                _offsets.Add(pos);
                pos += query.Length;
            }
        }

        public (int Offset, int Length)? Move(TextDocument document, int caret, bool previous, bool fromCaret = false)
        {
            if (document == null || !ReferenceEquals(document.Version, _version) || Count == 0) return null;

            if (_index < 0 || fromCaret)
            {
                int next = _offsets.BinarySearch(caret);
                if (next < 0) next = ~next;
                _index = previous ? next - 1 : next;
            }
            else
            {
                _index += previous ? -1 : 1;
            }

            _index = (_index + Count) % Count;
            int offset = _offsets[_index];
            if (offset > document.TextLength - _query.Length) return null;
            return (offset, _query.Length);
        }
    }
}
