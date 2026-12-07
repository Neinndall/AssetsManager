using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AssetsManager.Views.Controls.Shared
{
    /// <summary>Draws the shared viewport XYZ transform gizmo directly on an Avalonia overlay control.</summary>
    public sealed class ViewportTransformGizmo : Control
    {
        private static readonly Pen XPen = new(new SolidColorBrush(Color.FromRgb(0xff, 0x5a, 0x5f)), 4, lineCap: PenLineCap.Round);
        private static readonly Pen YPen = new(new SolidColorBrush(Color.FromRgb(0x35, 0xe5, 0x8a)), 4, lineCap: PenLineCap.Round);
        private static readonly Pen ZPen = new(new SolidColorBrush(Color.FromRgb(0x4d, 0xa3, 0xff)), 4, lineCap: PenLineCap.Round);
        private static readonly IBrush OriginFill = new SolidColorBrush(Color.FromRgb(0xf4, 0xf4, 0xf5));
        private static readonly Pen OriginPen = new(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1b)), 2);

        private Point _origin, _x, _y, _z;
        private bool _hasGizmo;

        public ViewportTransformGizmo()
        {
            IsHitTestVisible = false;
        }

        internal void SetPoints(Point origin, Point x, Point y, Point z)
        {
            if (_hasGizmo && _origin == origin && _x == x && _y == y && _z == z) return;
            _origin = origin;
            _x = x;
            _y = y;
            _z = z;
            _hasGizmo = true;
            InvalidateVisual();
        }

        internal void Clear()
        {
            if (!_hasGizmo) return;
            _hasGizmo = false;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (!_hasGizmo) return;
            context.DrawLine(XPen, _origin, _x);
            context.DrawLine(YPen, _origin, _y);
            context.DrawLine(ZPen, _origin, _z);
            context.DrawEllipse(OriginFill, OriginPen, _origin, 4, 4);
        }
    }
}
