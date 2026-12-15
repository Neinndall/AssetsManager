using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DiffPlex.DiffBuilder.Model;

namespace AssetsManager.Views.Dialogs.Controls
{
    public sealed class DiffMinimapControl : Control
    {
        internal readonly record struct MinimapSpan(int StartLine, int LineCount, ChangeType Type);

        private static readonly IBrush BgBrush = new SolidColorBrush(Color.Parse("#0A0E14"));
        private static readonly IBrush DividerBrush = new SolidColorBrush(Color.Parse("#1C2433"));
        private static readonly IBrush AddedBrush = new SolidColorBrush(Color.Parse("#00E676"));
        private static readonly IBrush RemovedBrush = new SolidColorBrush(Color.Parse("#FF5252"));
        private static readonly IBrush ModifiedBrush = new SolidColorBrush(Color.Parse("#FF9100"));
        private static readonly IBrush ViewportFill = new SolidColorBrush(Color.Parse("#2B5C85FF"));
        private static readonly Pen ViewportPen = new(new SolidColorBrush(Color.Parse("#CC5C85FF")), 1);

        private IReadOnlyList<MinimapSpan> _oldSpans;
        private IReadOnlyList<MinimapSpan> _newSpans;
        private IReadOnlyList<MinimapSpan> _unifiedSpans;
        private int _oldTotalLines;
        private int _newTotalLines;
        private int _unifiedTotalLines;
        private bool _isUnifiedMode;
        private bool _isInitialComparison;
        private double _viewportTopRatio;
        private double _viewportHeightRatio = 0.1;
        private bool _isDragging;

        public event Action<double> ScrollPercentageRequested;

        public DiffMinimapControl()
        {
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        public void SetDiffModel(SideBySideDiffModel model, bool isInitialComparison)
        {
            var oldLines = model?.OldText?.Lines;
            var newLines = model?.NewText?.Lines;
            SetPrecomputedSideBySideSpans(
                isInitialComparison ? Array.Empty<MinimapSpan>() : BuildSpans(oldLines),
                oldLines?.Count ?? 0,
                isInitialComparison ? Array.Empty<MinimapSpan>() : BuildSpans(newLines),
                newLines?.Count ?? 0,
                isInitialComparison);
        }

        internal void SetPrecomputedSideBySideSpans(
            IReadOnlyList<MinimapSpan> oldSpans,
            int oldTotalLines,
            IReadOnlyList<MinimapSpan> newSpans,
            int newTotalLines,
            bool isInitialComparison)
        {
            _oldSpans = oldSpans;
            _oldTotalLines = oldTotalLines;
            _newSpans = newSpans;
            _newTotalLines = newTotalLines;
            _unifiedSpans = null;
            _unifiedTotalLines = 0;
            _isUnifiedMode = false;
            _isInitialComparison = isInitialComparison;
            InvalidateVisual();
        }

        public void SetUnifiedLines(IList<DiffPiece> lines, bool isInitialComparison)
        {
            SetPrecomputedUnifiedSpans(
                isInitialComparison ? Array.Empty<MinimapSpan>() : BuildSpans(lines),
                lines?.Count ?? 0,
                isInitialComparison);
        }

        internal void SetPrecomputedUnifiedSpans(
            IReadOnlyList<MinimapSpan> unifiedSpans,
            int totalLines,
            bool isInitialComparison)
        {
            _oldSpans = null;
            _oldTotalLines = 0;
            _newSpans = null;
            _newTotalLines = 0;
            _unifiedSpans = unifiedSpans;
            _unifiedTotalLines = totalLines;
            _isUnifiedMode = true;
            _isInitialComparison = isInitialComparison;
            InvalidateVisual();
        }

        internal static List<MinimapSpan> BuildSpans(IList<DiffPiece> lines)
        {
            var spans = new List<MinimapSpan>();
            if (lines == null || lines.Count == 0) return spans;

            int i = 0;
            int count = lines.Count;
            while (i < count)
            {
                var type = lines[i].Type;
                if (type == ChangeType.Unchanged || type == ChangeType.Imaginary)
                {
                    i++;
                    continue;
                }

                int start = i;
                while (i < count && lines[i].Type == type) i++;
                spans.Add(new MinimapSpan(start, i - start, type));
            }

            return spans;
        }

        public void UpdateViewport(double topRatio, double heightRatio)
        {
            double clampedTop = Math.Clamp(topRatio, 0, 1);
            double clampedHeight = Math.Clamp(heightRatio, 0.02, 1);
            if (Math.Abs(_viewportTopRatio - clampedTop) < 0.0001 &&
                Math.Abs(_viewportHeightRatio - clampedHeight) < 0.0001)
            {
                return;
            }

            _viewportTopRatio = clampedTop;
            _viewportHeightRatio = clampedHeight;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var bounds = Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            context.FillRectangle(BgBrush, new Rect(0, 0, bounds.Width, bounds.Height));

            if (_isUnifiedMode)
            {
                if (!_isInitialComparison)
                {
                    DrawSpans(context, _unifiedSpans, _unifiedTotalLines, 2, bounds.Width - 4, bounds.Height);
                }
            }
            else
            {
                double halfW = bounds.Width / 2.0;
                context.FillRectangle(DividerBrush, new Rect(halfW - 0.5, 0, 1, bounds.Height));

                if (!_isInitialComparison)
                {
                    DrawSpans(context, _oldSpans, _oldTotalLines, 2, halfW - 4, bounds.Height);
                    DrawSpans(context, _newSpans, _newTotalLines, halfW + 2, halfW - 4, bounds.Height);
                }
            }

            // Viewport indicator
            double vpTop = _viewportTopRatio * bounds.Height;
            double vpHeight = Math.Max(8, _viewportHeightRatio * bounds.Height);
            if (vpTop + vpHeight > bounds.Height) vpTop = Math.Max(0, bounds.Height - vpHeight);

            var vpRect = new Rect(0.5, vpTop, bounds.Width - 1, vpHeight);
            context.FillRectangle(ViewportFill, vpRect);
            context.DrawRectangle(ViewportPen, vpRect);
        }

        private static void DrawSpans(
            DrawingContext ctx,
            IReadOnlyList<MinimapSpan> spans,
            int totalLines,
            double x,
            double width,
            double height)
        {
            if (spans == null || spans.Count == 0 || totalLines <= 0 || width <= 0) return;

            double ratio = height / totalLines;
            double lastY = -10;
            double lastBottom = -10;
            ChangeType lastType = ChangeType.Unchanged;

            for (int i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                IBrush brush = span.Type switch
                {
                    ChangeType.Inserted => AddedBrush,
                    ChangeType.Deleted => RemovedBrush,
                    ChangeType.Modified => ModifiedBrush,
                    _ => null
                };
                if (brush == null) continue;

                double y = span.StartLine * ratio;
                double h = Math.Max(1.5, span.LineCount * ratio);
                double bottom = y + h;

                // Coalesce sub-pixel spans of the same change type on large files (e.g. map11.bin).
                if (span.Type == lastType && y >= lastY && bottom <= lastBottom)
                    continue;

                ctx.FillRectangle(brush, new Rect(x, y, width, h));
                lastY = y;
                lastBottom = bottom;
                lastType = span.Type;
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _isDragging = true;
                e.Pointer.Capture(this);
                EmitScroll(e.GetPosition(this).Y);
                e.Handled = true;
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_isDragging)
            {
                EmitScroll(e.GetPosition(this).Y);
                e.Handled = true;
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_isDragging)
            {
                _isDragging = false;
                if (e.Pointer.Captured == this) e.Pointer.Capture(null);
                e.Handled = true;
            }
        }

        private void EmitScroll(double y)
        {
            if (Bounds.Height <= 0) return;
            double pct = Math.Clamp(y / Bounds.Height, 0.0, 1.0);
            ScrollPercentageRequested?.Invoke(pct);
        }
    }
}
