using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AssetsManager.Utils.Viewport;
using Point3D = AssetsManager.Utils.Viewport.Point3D;
using Vector3D = AssetsManager.Utils.Viewport.Vector3D;

namespace AssetsManager.Views.Helpers
{
    internal readonly record struct CameraPose(
        Point3D Position,
        Vector3D Look,
        Vector3D Up,
        double FieldOfView,
        double OrthographicWidth,
        bool Orthographic);

    internal static class CameraNavigation
    {
        internal const double MinimumApproach = 80.0;
        internal const double DefaultOrbitMinDistance = 10.0;
        internal const double MinimumHeight = 30.0;
        internal const double ZoomFraction = 0.08;
        internal const double MinimumZoomStep = 5.0;
        internal const double MaximumZoomStep = 120.0;
        internal const double WalkSpeed = 300.0;

        internal static (Point3D Position, Vector3D LookDirection) DollyPerspective(
            Point3D position,
            Vector3D lookDirection,
            int delta,
            double speedMultiplier,
            double minDistance,
            double maxDistance)
        {
            double currentDistance = lookDirection.Length;
            if (delta == 0 || !double.IsFinite(currentDistance) || currentDistance <= 0.001)
                return (position, lookDirection);

            Point3D heldTarget = position + lookDirection;
            Vector3D unitLook = lookDirection / currentDistance;
            double baseStep = Math.Clamp(currentDistance * ZoomFraction, MinimumZoomStep, MaximumZoomStep);
            double step = baseStep * Math.Max(0.01, speedMultiplier);
            double nearest = minDistance > 0d ? minDistance : DefaultOrbitMinDistance;
            double farthest = double.IsFinite(maxDistance) ? Math.Max(nearest, maxDistance) : double.MaxValue;
            double nextDistance = Math.Clamp(currentDistance - delta * step, nearest, farthest);
            Vector3D nextLook = unitLook * nextDistance;
            return (heldTarget - nextLook, nextLook);
        }

        internal static CameraPose Rotate(CameraPose pose, double yawDegrees, double pitchDegrees, bool orbit)
        {
            double distance = pose.Look.Length;
            if (!double.IsFinite(distance) || distance < 1e-6 ||
                !double.IsFinite(yawDegrees) || !double.IsFinite(pitchDegrees) ||
                (yawDegrees == 0 && pitchDegrees == 0))
                return pose;

            Vector3D forward = pose.Look / distance;
            Vector3D heading = new(forward.X, 0, forward.Z);
            double horizontalLength = heading.Length;
            if (horizontalLength < 1e-6)
                heading = forward.Y < 0
                    ? new Vector3D(pose.Up.X, 0, pose.Up.Z)
                    : new Vector3D(-pose.Up.X, 0, -pose.Up.Z);
            if (heading.LengthSquared < 1e-12)
                heading = new Vector3D(0, 0, -1);
            heading.Normalize();

            double yaw = (yawDegrees % 360) * Math.PI / 180;
            heading = new Vector3D(
                heading.X * Math.Cos(yaw) + heading.Z * Math.Sin(yaw),
                0,
                -heading.X * Math.Sin(yaw) + heading.Z * Math.Cos(yaw));
            double pitch = Math.Atan2(forward.Y, horizontalLength);
            if (pitchDegrees != 0)
                pitch = Math.Clamp(pitch + pitchDegrees * Math.PI / 180, -89 * Math.PI / 180, 89 * Math.PI / 180);

            Vector3D look = (heading * Math.Cos(pitch) + new Vector3D(0, Math.Sin(pitch), 0)) * distance;
            Vector3D up = -heading * Math.Sin(pitch) + new Vector3D(0, Math.Cos(pitch), 0);
            return pose with
            {
                Position = orbit ? pose.Position + pose.Look - look : pose.Position,
                Look = look,
                Up = up
            };
        }

        internal static bool TryGetRay(CameraPose pose, Size surface, Point pixel, out Point3D origin, out Vector3D direction)
        {
            origin = pose.Position;
            direction = default;
            if (surface.Width < 1 || surface.Height < 1 || pose.Look.LengthSquared < 1e-12)
                return false;

            Vector3D forward = pose.Look;
            forward.Normalize();
            Vector3D right = Vector3D.CrossProduct(forward, pose.Up);
            if (right.LengthSquared < 1e-12)
                return false;
            right.Normalize();
            Vector3D up = Vector3D.CrossProduct(right, forward);

            double aspect = surface.Width / surface.Height;
            double ndcX = 2.0 * pixel.X / surface.Width - 1.0;
            double ndcY = 1.0 - 2.0 * pixel.Y / surface.Height;

            if (pose.Orthographic)
            {
                double halfWidth = Math.Max(1.0, pose.OrthographicWidth) * 0.5;
                origin = pose.Position + right * (ndcX * halfWidth) + up * (ndcY * halfWidth / aspect);
                direction = forward;
                return true;
            }

            double tanHalf = Math.Tan(pose.FieldOfView * Math.PI / 360.0);
            direction = forward + right * (ndcX * tanHalf * aspect) + up * (ndcY * tanHalf);
            direction.Normalize();
            return true;
        }

        internal static bool TryIntersectGround(Point3D origin, Vector3D direction, double groundY, out Point3D hit)
        {
            hit = default;
            if (Math.Abs(direction.Y) < 1e-9)
                return false;
            double distance = (groundY - origin.Y) / direction.Y;
            if (!double.IsFinite(distance) || distance <= 0)
                return false;
            hit = origin + direction * distance;
            return true;
        }

        internal static bool TryGetGroundPoint(CameraPose pose, Size surface, Point pixel, double groundY, out Point3D hit)
        {
            hit = default;
            return TryGetRay(pose, surface, pixel, out Point3D origin, out Vector3D direction) &&
                   TryIntersectGround(origin, direction, groundY, out hit);
        }

        internal static Point3D Zoom(Point3D position, Point3D focus, int delta, double speed, double groundY, double maximumDistance)
        {
            Vector3D toFocus = focus - position;
            double distance = toFocus.Length;
            if (delta == 0 || distance < 1e-6)
                return position;
            Vector3D direction = toFocus / distance;
            double travel = Math.Clamp(distance * ZoomFraction, MinimumZoomStep, MaximumZoomStep) * Math.Max(0.01, speed);

            Point3D next;
            if (delta > 0)
            {
                double approach = Math.Min(travel, Math.Max(0.0, distance - MinimumApproach));
                next = position + direction * approach;
                double glide = travel - approach;
                Vector3D horizontal = new(direction.X, 0, direction.Z);
                if (glide > 0 && horizontal.LengthSquared > 1e-12)
                {
                    horizontal.Normalize();
                    next += horizontal * glide;
                }
            }
            else
            {
                double limit = double.IsFinite(maximumDistance) ? maximumDistance : double.MaxValue;
                double retreat = Math.Min(travel, Math.Max(0.0, limit - distance));
                next = position - direction * retreat;
            }

            return AboveGround(next, groundY);
        }

        internal static Vector3D Walk(CameraPose pose, double forward, double strafe, double seconds, double speed)
        {
            if ((forward == 0 && strafe == 0) || seconds <= 0 || !double.IsFinite(seconds))
                return default;

            Vector3D ahead = new(pose.Look.X, 0, pose.Look.Z);
            if (ahead.LengthSquared < 1e-6)
                ahead = new Vector3D(pose.Up.X, 0, pose.Up.Z);
            if (ahead.LengthSquared < 1e-12)
                return default;
            ahead.Normalize();
            Vector3D right = Vector3D.CrossProduct(ahead, new Vector3D(0, 1, 0));
            right.Normalize();

            Vector3D move = ahead * forward + right * strafe;
            if (move.LengthSquared < 1e-12)
                return default;
            move.Normalize();

            double pace = WalkSpeed * Math.Max(0.01, speed);
            return move * (pace * seconds);
        }

        internal static Vector3D GroundedLook(Point3D position, Vector3D look, double groundY)
        {
            if (look.LengthSquared < 1e-12)
                return look;
            Vector3D direction = look;
            direction.Normalize();
            return TryIntersectGround(position, direction, groundY, out Point3D hit)
                ? hit - position
                : look;
        }

        internal static Point3D OrthographicZoomPosition(Point3D position, Point3D cursorOnCameraPlane, double widthFactor) =>
            cursorOnCameraPlane + (position - cursorOnCameraPlane) * widthFactor;

        internal static (Point3D Target, Point3D Position, Vector3D LookDirection)? FocusPose(
            System.Numerics.Vector3 enginePosition,
            Vector3D currentLookDirection)
        {
            double distance = currentLookDirection.Length;
            if (!double.IsFinite(distance) || distance <= 0.001)
                return null;

            Point3D target = new(-enginePosition.X, enginePosition.Y, enginePosition.Z);
            Vector3D direction = currentLookDirection;
            direction.Normalize();
            double focusDistance = Math.Min(distance, 1500d);
            Vector3D lookDirection = direction * focusDistance;
            Point3D position = target - lookDirection;
            return (target, position, lookDirection);
        }

        private static Point3D AboveGround(Point3D position, double groundY)
        {
            if (position.Y < groundY + MinimumHeight)
                position.Y = groundY + MinimumHeight;
            return position;
        }
    }

    public class CustomCameraController : IDisposable
    {
        private static readonly Cursor RotateCursor = new(StandardCursorType.SizeAll);
        private static readonly Cursor PanCursor = new(StandardCursorType.Hand);

        private Viewport3D _viewport;
        private Control _inputSurface;
        private TopLevel _topLevel;
        private DispatcherTimer _frameTimer;
        private readonly HashSet<Key> _heldKeys = new();
        private bool _isAttached;
        private bool _isActive = true;
        private bool _isRotating;
        private bool _isOrbiting;
        private Vector3D _pendingRotation;
        private bool _isPanning;
        private long _lastWalkTimestamp;
        private Point _lastMousePosition;

        private Point3D _targetPosition;
        private Vector3D _targetLookDirection;
        private Vector3D _targetUpDirection;
        private bool _isTransitioning;
        private const double SmoothFactor = 0.15;
        private const double TransitionThreshold = 0.05;
        internal const double MapGroundHeight = 10.0;

        public double ZoomSensitivity { get; set; } = 80.0;
        public bool IsMapGroundCollisionEnabled { get; set; }
        public double OrthographicMinWidth { get; set; } = 10.0;
        public double OrthographicMaxWidth { get; set; } = 20000.0;
        public double PerspectiveMinDistance { get; set; }
        public double PerspectiveMaxDistance { get; set; } = double.PositiveInfinity;
        public double? MapNavigationGroundHeight { get; set; }

        private bool IsMapNavigation => MapNavigationGroundHeight.HasValue;
        public event EventHandler RotationStarted;
        public event EventHandler RotationEnded;

        public CustomCameraController(Viewport3D viewport, Control inputSurface)
        {
            _viewport = viewport;
            _inputSurface = inputSurface;

            _inputSurface.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            _inputSurface.PointerReleased += OnPointerReleased;
            _inputSurface.PointerMoved += OnPointerMoved;
            _inputSurface.PointerWheelChanged += OnPointerWheelChanged;
            _inputSurface.PointerCaptureLost += OnPointerCaptureLost;
            _inputSurface.AttachedToVisualTree += OnAttachedToVisualTree;
            _inputSurface.DetachedFromVisualTree += OnDetachedFromVisualTree;

            AttachTopLevelKeys();

            _frameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _frameTimer.Tick += (_, _) => StepFrame();
            _isAttached = TopLevel.GetTopLevel(_inputSurface) != null;
            UpdateTimerState();

            if (_viewport.Camera is ProjectionCamera camera)
                SetCamera(camera);
        }

        internal void SetActive(bool active)
        {
            if (_isActive == active) return;
            _isActive = active;
            if (!active)
            {
                _heldKeys.Clear();
                _lastWalkTimestamp = 0;
            }
            UpdateTimerState();
        }

        private void UpdateTimerState()
        {
            if (_frameTimer == null) return;
            if (_isActive && _isAttached)
                _frameTimer.Start();
            else
                _frameTimer.Stop();
        }

        private void OnAttachedToVisualTree(object sender, VisualTreeAttachmentEventArgs e)
        {
            _isAttached = true;
            AttachTopLevelKeys();
            UpdateTimerState();
        }

        private void OnDetachedFromVisualTree(object sender, VisualTreeAttachmentEventArgs e)
        {
            _isAttached = false;
            DetachTopLevelKeys();
            UpdateTimerState();
        }

        private void AttachTopLevelKeys()
        {
            DetachTopLevelKeys();
            _topLevel = TopLevel.GetTopLevel(_inputSurface);
            if (_topLevel != null)
            {
                _topLevel.AddHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel);
                _topLevel.AddHandler(InputElement.KeyUpEvent, OnTopLevelKeyUp, RoutingStrategies.Tunnel);
                _topLevel.LostFocus += OnTopLevelLostFocus;
                if (_topLevel is Window win) win.Deactivated += OnTopLevelDeactivated;
            }
        }

        private void DetachTopLevelKeys()
        {
            if (_topLevel != null)
            {
                _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown);
                _topLevel.RemoveHandler(InputElement.KeyUpEvent, OnTopLevelKeyUp);
                _topLevel.LostFocus -= OnTopLevelLostFocus;
                if (_topLevel is Window win) win.Deactivated -= OnTopLevelDeactivated;
                _topLevel = null;
            }
            _heldKeys.Clear();
        }

        private void OnTopLevelLostFocus(object sender, RoutedEventArgs e) => _heldKeys.Clear();
        private void OnTopLevelDeactivated(object sender, EventArgs e) => _heldKeys.Clear();

        private void OnTopLevelKeyDown(object sender, KeyEventArgs e) => _heldKeys.Add(e.Key);
        private void OnTopLevelKeyUp(object sender, KeyEventArgs e) => _heldKeys.Remove(e.Key);

        public void SetCamera(ProjectionCamera camera)
        {
            if (_viewport == null || camera == null) return;
            _viewport.Camera = camera;
            _targetPosition = camera.Position;
            _targetLookDirection = camera.LookDirection;
            _targetUpDirection = camera.UpDirection;
            _isTransitioning = false;
            _pendingRotation = default;
        }

        public void Dispose()
        {
            if (_viewport != null)
            {
                _frameTimer?.Stop();
                _frameTimer = null;
                DetachTopLevelKeys();
                if (_inputSurface != null)
                {
                    _inputSurface.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
                    _inputSurface.PointerReleased -= OnPointerReleased;
                    _inputSurface.PointerMoved -= OnPointerMoved;
                    _inputSurface.PointerWheelChanged -= OnPointerWheelChanged;
                    _inputSurface.PointerCaptureLost -= OnPointerCaptureLost;
                    _inputSurface.AttachedToVisualTree -= OnAttachedToVisualTree;
                    _inputSurface.DetachedFromVisualTree -= OnDetachedFromVisualTree;
                }
                _inputSurface = null;
                _viewport = null;
            }
        }

        public void FlyTo(Vector3D lookDirection, Vector3D upDirection, double distance = 500)
        {
            lookDirection.Normalize();
            var targetPos = new Point3D(0, 0, 0) - (lookDirection * distance);
            FlyTo(targetPos, lookDirection, upDirection);
        }

        public void FlyTo(Point3D position, Vector3D lookDirection, Vector3D upDirection)
        {
            if (_viewport?.Camera is not ProjectionCamera) return;
            _targetPosition = ConstrainMapPosition(position);
            _targetLookDirection = lookDirection;
            _targetUpDirection = upDirection;
            _isTransitioning = true;
            _pendingRotation = default;
        }

        public void SnapTo(Point3D position, Vector3D lookDirection, Vector3D upDirection)
        {
            if (_viewport?.Camera is not ProjectionCamera camera) return;
            position = ConstrainMapPosition(position);
            _targetPosition = position;
            _targetLookDirection = lookDirection;
            _targetUpDirection = upDirection;
            _isTransitioning = false;
            _pendingRotation = default;

            camera.Position = position;
            camera.LookDirection = lookDirection;
            camera.UpDirection = upDirection;
        }

        public void Reset()
        {
            FlyTo(new Point3D(0.00, 2386.00, 670.00), new Vector3D(0.00, -250.00, -650.00), new Vector3D(0.00, 1.00, 0.00));
        }

        internal void StepFrame()
        {
            if (_viewport?.Camera is not ProjectionCamera camera) return;
            ApplyPendingRotation();
            Walk(camera);
            if (!_isTransitioning) return;

            var currentPos = camera.Position;
            var newPos = ConstrainMapPosition(currentPos + (_targetPosition - currentPos) * SmoothFactor);
            camera.Position = newPos;

            var currentLook = camera.LookDirection;
            var newLook = currentLook + (_targetLookDirection - currentLook) * SmoothFactor;
            camera.LookDirection = newLook;

            var currentUp = camera.UpDirection;
            var newUp = currentUp + (_targetUpDirection - currentUp) * SmoothFactor;
            camera.UpDirection = newUp;

            bool posReached = (newPos - _targetPosition).Length < TransitionThreshold;
            bool lookReached = (newLook - _targetLookDirection).Length < TransitionThreshold;

            if (posReached && lookReached)
            {
                camera.Position = _targetPosition;
                camera.LookDirection = _targetLookDirection;
                camera.UpDirection = _targetUpDirection;
                _isTransitioning = false;
            }
        }

        private void OnPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.Handled) return;
            var props = e.GetCurrentPoint(_inputSurface).Properties;

            if (props.IsMiddleButtonPressed)
            {
                e.Handled = true;
            }

            if (IsMapNavigation && props.IsLeftButtonPressed && e.ClickCount == 2 &&
                TryFlyToGroundPoint(e.GetPosition(_inputSurface)))
            {
                e.Handled = true;
                return;
            }

            _isTransitioning = false;

            if (props.IsLeftButtonPressed)
            {
                RotationStarted?.Invoke(this, EventArgs.Empty);
                _isRotating = true;
                _isOrbiting = (e.KeyModifiers & KeyModifiers.Alt) != 0 || _viewport.Camera is OrthographicCamera;
                _pendingRotation = default;
                _lastMousePosition = e.GetPosition(_inputSurface);
                _inputSurface.Cursor = RotateCursor;
                e.Pointer.Capture(_inputSurface);
            }
            else if (props.IsRightButtonPressed)
            {
                _isPanning = true;
                _lastMousePosition = e.GetPosition(_inputSurface);
                _inputSurface.Cursor = PanCursor;
                e.Pointer.Capture(_inputSurface);
            }
        }

        private void OnPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            var props = e.GetCurrentPoint(_inputSurface).Properties;
            if (!props.IsLeftButtonPressed && _isRotating)
            {
                ApplyPendingRotation();
                _isRotating = false;
                _inputSurface.Cursor = Cursor.Default;
                e.Pointer.Capture(null);
                RotationEnded?.Invoke(this, EventArgs.Empty);
            }
            if (!props.IsRightButtonPressed && _isPanning)
            {
                _isPanning = false;
                _inputSurface.Cursor = Cursor.Default;
                e.Pointer.Capture(null);
            }
        }

        private void OnPointerCaptureLost(object sender, PointerCaptureLostEventArgs e)
        {
            bool wasRotating = _isRotating;
            _isRotating = false;
            _isPanning = false;
            _pendingRotation = default;
            if (_inputSurface != null) _inputSurface.Cursor = Cursor.Default;
            if (wasRotating) RotationEnded?.Invoke(this, EventArgs.Empty);
        }

        private void OnPointerMoved(object sender, PointerEventArgs e)
        {
            var props = e.GetCurrentPoint(_inputSurface).Properties;
            if (_isRotating && props.IsLeftButtonPressed)
            {
                var current = e.GetPosition(_inputSurface);
                var delta = current - _lastMousePosition;
                QueueRotation(new Vector(delta.X, delta.Y));
                _lastMousePosition = current;
            }
            else if (_isPanning && props.IsRightButtonPressed)
            {
                var current = e.GetPosition(_inputSurface);
                var delta = new Point(current.X - _lastMousePosition.X, current.Y - _lastMousePosition.Y);
                Pan(delta);
                _lastMousePosition = current;
                if (_viewport.Camera is ProjectionCamera camera)
                    SyncTargetsToCamera(camera);
            }
        }

        private void OnPointerWheelChanged(object sender, PointerWheelEventArgs e)
        {
            ApplyPendingRotation();
            if (_viewport?.Camera is not ProjectionCamera camera) return;
            if (Math.Abs(e.Delta.Y) < 1e-6) return;

            int delta = e.Delta.Y > 0 ? 1 : -1;
            double speedMultiplier = 1.0;
            if ((e.KeyModifiers & KeyModifiers.Shift) != 0) speedMultiplier = 5.0;
            else if ((e.KeyModifiers & KeyModifiers.Control) != 0) speedMultiplier = 0.2;

            if (IsMapNavigation)
            {
                ZoomMap(camera, e.GetPosition(_inputSurface), delta, speedMultiplier);
                e.Handled = true;
                return;
            }

            if (camera is OrthographicCamera orthographic)
            {
                double factor = Math.Pow(1.12, -delta * speedMultiplier);
                orthographic.Width = Math.Clamp(orthographic.Width * factor, OrthographicMinWidth, OrthographicMaxWidth);
                _isTransitioning = false;
                e.Handled = true;
                return;
            }

            if (!_isTransitioning)
            {
                SyncTargetsToCamera(camera);
                _isTransitioning = true;
            }

            var (nextPosition, nextLook) = CameraNavigation.DollyPerspective(
                _targetPosition,
                _targetLookDirection,
                delta,
                speedMultiplier,
                PerspectiveMinDistance,
                PerspectiveMaxDistance);
            _targetPosition = ConstrainMapPosition(nextPosition);
            _targetLookDirection = nextLook;
            e.Handled = true;
        }

        internal void QueueRotation(Vector mouseDelta)
        {
            const double sensitivity = 0.25;
            _pendingRotation += new Vector3D(-mouseDelta.X * sensitivity, -mouseDelta.Y * sensitivity, 0);
        }

        internal void ApplyPendingRotation()
        {
            if (_pendingRotation.LengthSquared == 0 || _viewport?.Camera is not ProjectionCamera camera)
                return;

            Vector3D delta = _pendingRotation;
            _pendingRotation = default;
            CameraPose pose = CameraNavigation.Rotate(Pose(camera), delta.X, delta.Y, _isOrbiting);
            Point3D position = ConstrainMapPosition(pose.Position);
            camera.Position = position;
            camera.LookDirection = _isOrbiting ? pose.Position + pose.Look - position : pose.Look;
            camera.UpDirection = pose.Up;
            SyncTargetsToCamera(camera);
        }

        private void Pan(Point delta)
        {
            if (_viewport?.Camera is not ProjectionCamera camera) return;

            var lookDir = camera.LookDirection;
            var upDir = camera.UpDirection;
            var rightDir = Vector3D.CrossProduct(lookDir, upDir);
            rightDir.Normalize();
            var orthoUp = Vector3D.CrossProduct(rightDir, lookDir);
            orthoUp.Normalize();

            double distance = lookDir.Length;
            double sensitivity = distance * 0.0006;

            var translation = rightDir * (-delta.X * sensitivity) + orthoUp * (delta.Y * sensitivity);
            var nextPosition = camera.Position + translation;
            if (IsMapGroundCollisionEnabled && nextPosition.Y < MapGroundHeight)
                nextPosition -= orthoUp * (delta.Y * sensitivity);

            camera.Position = ConstrainMapPosition(nextPosition);
        }

        public bool IsNavigationKey(Key key) =>
            key is (Key.W or Key.A or Key.S or Key.D) && IsWalkInputAvailable();

        private bool IsWalkInputAvailable()
        {
            if (_inputSurface?.IsPointerOver != true) return false;
            var focused = _topLevel?.FocusManager?.GetFocusedElement();
            if (focused is TextBox) return false;
            return true;
        }

        private CameraPose Pose(ProjectionCamera camera) => Pose(camera, camera.Position, camera.LookDirection);

        private static CameraPose Pose(ProjectionCamera camera, Point3D position, Vector3D look) => new(
            position,
            look,
            camera.UpDirection,
            (camera as PerspectiveCamera)?.FieldOfView ?? 45.0,
            (camera as OrthographicCamera)?.Width ?? 0.0,
            camera is OrthographicCamera);

        private Size SurfaceSize => new(_inputSurface.Bounds.Width, _inputSurface.Bounds.Height);

        private void ZoomMap(ProjectionCamera camera, Point cursor, int delta, double speed)
        {
            double ground = MapNavigationGroundHeight.Value;
            if (camera is OrthographicCamera orthographic)
            {
                _isTransitioning = false;
                double width = Math.Clamp(orthographic.Width * Math.Pow(1.12, -delta * speed), OrthographicMinWidth, OrthographicMaxWidth);
                if (CameraNavigation.TryGetRay(Pose(camera), SurfaceSize, cursor, out Point3D anchor, out _))
                    camera.Position = CameraNavigation.OrthographicZoomPosition(camera.Position, anchor, width / orthographic.Width);
                orthographic.Width = width;
                SyncTargetsToCamera(camera);
                return;
            }

            if (!_isTransitioning) SyncTargetsToCamera(camera);
            CameraPose pose = Pose(camera, _targetPosition, _targetLookDirection);
            Point3D focus = CameraNavigation.TryGetGroundPoint(pose, SurfaceSize, cursor, ground, out Point3D hit)
                ? hit : _targetPosition + _targetLookDirection;
            Point3D next = CameraNavigation.Zoom(_targetPosition, focus, delta, speed, ground, PerspectiveMaxDistance);
            _targetPosition = next;
            _targetLookDirection = CameraNavigation.GroundedLook(next, _targetLookDirection, ground);
            _isTransitioning = true;
        }

        private bool TryFlyToGroundPoint(Point cursor)
        {
            if (_viewport?.Camera is not PerspectiveCamera camera ||
                !CameraNavigation.TryGetGroundPoint(Pose(camera), SurfaceSize, cursor, MapNavigationGroundHeight.Value, out Point3D hit))
                return false;

            Vector3D direction = camera.LookDirection;
            direction.Normalize();
            double distance = Math.Clamp(camera.LookDirection.Length, MapFlyMinimumDistance, MapFlyMaximumDistance);
            Vector3D look = direction * distance;
            FlyTo(hit - look, look, camera.UpDirection);
            return true;
        }

        private void Walk(ProjectionCamera camera)
        {
            long now = Stopwatch.GetTimestamp();
            double seconds = _lastWalkTimestamp == 0 ? 0 : Math.Min((now - _lastWalkTimestamp) / (double)Stopwatch.Frequency, MaximumWalkStep);
            if (!IsWalkInputAvailable())
            {
                _lastWalkTimestamp = 0;
                return;
            }

            double forward = (_heldKeys.Contains(Key.W) ? 1 : 0) - (_heldKeys.Contains(Key.S) ? 1 : 0);
            double strafe = (_heldKeys.Contains(Key.D) ? 1 : 0) - (_heldKeys.Contains(Key.A) ? 1 : 0);
            if (forward == 0 && strafe == 0)
            {
                _lastWalkTimestamp = 0;
                return;
            }

            _lastWalkTimestamp = now;
            double speed = (_heldKeys.Contains(Key.LeftShift) || _heldKeys.Contains(Key.RightShift)) ? 3.0
                : (_heldKeys.Contains(Key.LeftCtrl) || _heldKeys.Contains(Key.RightCtrl)) ? 0.25
                : 1.0;
            Vector3D move = CameraNavigation.Walk(Pose(camera), forward, strafe, seconds, speed);
            if (move.LengthSquared < 1e-12) return;

            camera.Position += move;
            if (_isTransitioning) _targetPosition += move;
            else SyncTargetsToCamera(camera);
        }

        private void SyncTargetsToCamera(ProjectionCamera camera)
        {
            _targetPosition = camera.Position;
            _targetLookDirection = camera.LookDirection;
            _targetUpDirection = camera.UpDirection;
        }

        private const double MapFlyMinimumDistance = 400.0;
        private const double MapFlyMaximumDistance = 4000.0;
        private const double MaximumWalkStep = 0.1;

        internal static Point3D ConstrainMapPosition(Point3D position, bool collisionEnabled)
        {
            if (collisionEnabled && position.Y < MapGroundHeight)
                position.Y = MapGroundHeight;
            return position;
        }

        private Point3D ConstrainMapPosition(Point3D position) => ConstrainMapPosition(position, IsMapGroundCollisionEnabled);
    }
}
