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
        private static readonly IBrush BgBrush = new SolidColorBrush(Color.Parse("#0A0E14"));
        private static readonly IBrush DividerBrush = new SolidColorBrush(Color.Parse("#1C2433"));
        private static readonly IBrush AddedBrush = new SolidColorBrush(Color.Parse("#00E676"));
        private static readonly IBrush RemovedBrush = new SolidColorBrush(Color.Parse("#FF5252"));
        private static readonly IBrush ModifiedBrush = new SolidColorBrush(Color.Parse("#FF9100"));
        private static readonly IBrush ViewportFill = new SolidColorBrush(Color.Parse("#2B5C85FF"));
        private static readonly Pen ViewportPen = new(new SolidColorBrush(Color.Parse("#CC5C85FF")), 1);

        private DiffPaneModel _oldPane;
        private DiffPaneModel _newPane;
        private IList<DiffPiece> _unifiedLines;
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
            _oldPane = model?.OldText;
            _newPane = model?.NewText;
            _unifiedLines = null;
            _isInitialComparison = isInitialComparison;
            InvalidateVisual();
        }

        public void SetUnifiedLines(IList<DiffPiece> lines, bool isInitialComparison)
        {
            _oldPane = null;
            _newPane = null;
            _unifiedLines = lines;
            _isInitialComparison = isInitialComparison;
            InvalidateVisual();
        }

        public void UpdateViewport(double topRatio, double heightRatio)
        {
            _viewportTopRatio = Math.Clamp(topRatio, 0, 1);
            _viewportHeightRatio = Math.Clamp(heightRatio, 0.02, 1);
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var bounds = Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            context.FillRectangle(BgBrush, new Rect(0, 0, bounds.Width, bounds.Height));

            if (_unifiedLines != null)
            {
                if (!_isInitialComparison)
                {
                    DrawPaneMarkers(context, _unifiedLines, 2, bounds.Width - 4, bounds.Height);
                }
            }
            else
            {
                double halfW = bounds.Width / 2.0;
                context.FillRectangle(DividerBrush, new Rect(halfW - 0.5, 0, 1, bounds.Height));

                if (!_isInitialComparison)
                {
                    DrawPaneMarkers(context, _oldPane?.Lines, 2, halfW - 4, bounds.Height);
                    DrawPaneMarkers(context, _newPane?.Lines, halfW + 2, halfW - 4, bounds.Height);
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

        private static void DrawPaneMarkers(DrawingContext ctx, IList<DiffPiece> lines, double x, double width, double height)
        {
            if (lines == null || lines.Count == 0 || width <= 0) return;
            double ratio = height / lines.Count;

            int i = 0;
            while (i < lines.Count)
            {
                var type = lines[i].Type;
                if (type == ChangeType.Unchanged || type == ChangeType.Imaginary)
                {
                    i++;
                    continue;
                }

                int start = i;
                while (i < lines.Count && lines[i].Type == type) i++;

                IBrush brush = type switch
                {
                    ChangeType.Inserted => AddedBrush,
                    ChangeType.Deleted => RemovedBrush,
                    ChangeType.Modified => ModifiedBrush,
                    _ => null
                };

                if (brush != null)
                {
                    double y = start * ratio;
                    double h = Math.Max(1.5, (i - start) * ratio);
                    ctx.FillRectangle(brush, new Rect(x, y, width, h));
                }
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
