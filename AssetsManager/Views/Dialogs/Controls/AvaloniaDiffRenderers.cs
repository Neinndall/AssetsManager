using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DiffPlex.DiffBuilder.Model;

namespace AssetsManager.Views.Dialogs.Controls
{
    public sealed class AvaloniaDiffBackgroundRenderer : IBackgroundRenderer
    {
        private static readonly IBrush AddedLineBrush = new SolidColorBrush(Color.Parse("#2600FF6A"));
        private static readonly IBrush RemovedLineBrush = new SolidColorBrush(Color.Parse("#26FF003C"));
        private static readonly IBrush ModifiedLineBrush = new SolidColorBrush(Color.Parse("#26FF9100"));
        private static readonly IBrush ImaginaryLineBrush = new SolidColorBrush(Color.Parse("#14475569"));

        private static readonly IBrush AddedWordBrush = new SolidColorBrush(Color.Parse("#5500FF6A"));
        private static readonly IBrush RemovedWordBrush = new SolidColorBrush(Color.Parse("#55FF003C"));
        private static readonly IBrush ModifiedWordBrush = new SolidColorBrush(Color.Parse("#66FF9100"));
        private static readonly IPen ModifiedWordPen = new Pen(new SolidColorBrush(Color.Parse("#88FF9100")), 0.75);

        private readonly SideBySideDiffModel _diffModel;
        private readonly bool _isWordLevel;
        private readonly bool _isOldEditor;

        public AvaloniaDiffBackgroundRenderer(SideBySideDiffModel diffModel, bool isWordLevel, bool isOldEditor)
        {
            _diffModel = diffModel;
            _isWordLevel = isWordLevel;
            _isOldEditor = isOldEditor;
        }

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (textView.VisualLines.Count == 0 || _diffModel == null) return;

            var diffLines = _isOldEditor ? _diffModel.OldText.Lines : _diffModel.NewText.Lines;
            double width = textView.Bounds.Width;

            foreach (var line in textView.VisualLines)
            {
                int lineIndex = line.FirstDocumentLine.LineNumber - 1;
                if (lineIndex < 0 || lineIndex >= diffLines.Count) continue;

                var diffLine = diffLines[lineIndex];
                if (diffLine.Type == ChangeType.Unchanged) continue;

                var lineBrush = GetLineBrush(diffLine.Type);
                if (lineBrush != null)
                {
                    var rect = new Rect(0, line.VisualTop - textView.ScrollOffset.Y, width, line.Height);
                    drawingContext.FillRectangle(lineBrush, rect);
                }

                if (_isWordLevel && diffLine.SubPieces != null && diffLine.SubPieces.Count > 0)
                {
                    int startOffset = line.FirstDocumentLine.Offset;
                    int docEnd = textView.Document.TextLength;

                    foreach (var piece in diffLine.SubPieces)
                    {
                        if (string.IsNullOrEmpty(piece.Text)) continue;

                        if (piece.Type == ChangeType.Unchanged)
                        {
                            startOffset += piece.Text.Length;
                            continue;
                        }

                        var wordBrush = GetWordBrush(piece.Type, diffLine.Type);
                        var wordPen = diffLine.Type == ChangeType.Modified ? ModifiedWordPen : null;
                        int endOffset = startOffset + piece.Text.Length;
                        if (wordBrush != null && startOffset >= 0 && endOffset <= docEnd && endOffset > startOffset)
                        {
                            var geoBuilder = new BackgroundGeometryBuilder { CornerRadius = 2 };
                            geoBuilder.AddSegment(textView, new TextSegment { StartOffset = startOffset, EndOffset = endOffset });
                            var geometry = geoBuilder.CreateGeometry();
                            if (geometry != null)
                            {
                                drawingContext.DrawGeometry(wordBrush, wordPen, geometry);
                            }
                        }

                        startOffset = endOffset;
                    }
                }
            }
        }

        private static IBrush GetLineBrush(ChangeType type) => type switch
        {
            ChangeType.Inserted => AddedLineBrush,
            ChangeType.Deleted => RemovedLineBrush,
            ChangeType.Modified => ModifiedLineBrush,
            ChangeType.Imaginary => ImaginaryLineBrush,
            _ => null
        };

        private static IBrush GetWordBrush(ChangeType pieceType, ChangeType lineType)
        {
            if (lineType == ChangeType.Modified)
                return ModifiedWordBrush;

            return pieceType switch
            {
                ChangeType.Inserted => AddedWordBrush,
                ChangeType.Deleted => RemovedWordBrush,
                ChangeType.Modified => ModifiedWordBrush,
                _ => lineType switch
                {
                    ChangeType.Inserted => AddedWordBrush,
                    ChangeType.Deleted => RemovedWordBrush,
                    _ => null
                }
            };
        }
    }

    public sealed class AvaloniaUnifiedDiffBackgroundRenderer : IBackgroundRenderer
    {
        private static readonly IBrush AddedLineBrush = new SolidColorBrush(Color.Parse("#2600FF6A"));
        private static readonly IBrush RemovedLineBrush = new SolidColorBrush(Color.Parse("#26FF003C"));
        private static readonly IBrush ModifiedLineBrush = new SolidColorBrush(Color.Parse("#26FF9100"));

        private readonly IList<DiffPiece> _lines;

        public AvaloniaUnifiedDiffBackgroundRenderer(IList<DiffPiece> lines)
        {
            _lines = lines;
        }

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (textView.VisualLines.Count == 0 || _lines == null) return;
            double width = textView.Bounds.Width;

            foreach (var line in textView.VisualLines)
            {
                int lineIndex = line.FirstDocumentLine.LineNumber - 1;
                if (lineIndex < 0 || lineIndex >= _lines.Count) continue;

                var brush = _lines[lineIndex].Type switch
                {
                    ChangeType.Inserted => AddedLineBrush,
                    ChangeType.Deleted => RemovedLineBrush,
                    ChangeType.Modified => ModifiedLineBrush,
                    _ => null
                };

                if (brush != null)
                {
                    var rect = new Rect(0, line.VisualTop - textView.ScrollOffset.Y, width, line.Height);
                    drawingContext.FillRectangle(brush, rect);
                }
            }
        }
    }
}
