using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Controls.Shared;
using AssetsManager.Views.Models.Viewer;
using Point = Avalonia.Point;
using AvVector = Avalonia.Vector;

namespace AssetsManager.Services.Viewer.Interaction
{
    internal sealed class ViewportModelInteractionController : IDisposable
    {
        private enum TransformAxis
        {
            None,
            X,
            Y,
            Z
        }

        private readonly Control _inputSurface;
        private readonly ViewportTransformGizmo _gizmoCanvas;
        private readonly Func<ProjectionCamera> _cameraProvider;
        private readonly IReadOnlyList<SceneModel> _sceneModels;
        private readonly List<SceneModel> _selectedModels = new();
        private readonly List<(SceneModel Model, Vector3 Position)> _dragStartPositions = new();
        private readonly Dictionary<TransformAxis, Point> _axisEndpoints = new();

        private SceneModel _activeModel;
        private Point _pointerDownPosition;
        private Point _originScreen;
        private Point _dragOriginScreen;
        private Point _dragAxisEndpoint;
        private TransformAxis _dragAxis;
        private double _axisWorldLength;
        private double _dragAxisWorldLength;
        private bool _pointerMoved;
        private bool _isDragging;
        private bool _isEnabled = true;

        public ViewportModelInteractionController(
            Control inputSurface,
            ViewportTransformGizmo gizmoCanvas,
            Func<ProjectionCamera> cameraProvider,
            IReadOnlyList<SceneModel> sceneModels)
        {
            _inputSurface = inputSurface ?? throw new ArgumentNullException(nameof(inputSurface));
            _gizmoCanvas = gizmoCanvas ?? throw new ArgumentNullException(nameof(gizmoCanvas));
            _cameraProvider = cameraProvider ?? throw new ArgumentNullException(nameof(cameraProvider));
            _sceneModels = sceneModels ?? throw new ArgumentNullException(nameof(sceneModels));

            _inputSurface.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            _inputSurface.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            _inputSurface.PointerReleased += OnPointerReleased;
            _inputSurface.PointerCaptureLost += OnPointerCaptureLost;
        }

        public event Action<SceneModel, KeyModifiers> SelectionRequested;
        public Func<SceneModel, Matrix4x4> WorldMatrixProvider { get; set; }
        public event Action<SceneModel> TransformChanged;

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                _isEnabled = value;
                if (!value) _gizmoCanvas.Clear();
            }
        }

        public void SetSelection(IEnumerable<SceneModel> models, SceneModel activeModel)
        {
            if (!ReferenceEquals(_activeModel, activeModel))
            {
                _isDragging = false;
                _dragAxis = TransformAxis.None;
                _dragStartPositions.Clear();
                _axisEndpoints.Clear();
                _gizmoCanvas.Clear();
                _inputSurface.Cursor = new Cursor(StandardCursorType.Arrow);
            }
            _selectedModels.Clear();
            if (models != null)
                _selectedModels.AddRange(models.Where(model => model != null));
            _activeModel = activeModel;
            if (_activeModel == null)
                _gizmoCanvas.Clear();
        }

        public void Update(Matrix4x4 viewProjection)
        {
            ProjectionCamera camera = _cameraProvider();
            double w = _inputSurface.Bounds.Width;
            double h = _inputSurface.Bounds.Height;
            if (!_isEnabled || _activeModel == null || !_activeModel.IsVisible || w <= 0 || h <= 0 || camera == null)
            {
                _gizmoCanvas.Clear();
                return;
            }

            Vector3 origin = new((float)_activeModel.PositionX, (float)_activeModel.PositionY, (float)_activeModel.PositionZ);
            if (!ViewerInteractionService.TryCalculateGizmoAxisLength(origin, viewProjection, h, out _axisWorldLength))
            {
                _gizmoCanvas.Clear();
                return;
            }
            if (!ViewerInteractionService.TryProject(origin, viewProjection, w, h, out _originScreen))
            {
                _gizmoCanvas.Clear();
                return;
            }

            _axisEndpoints[TransformAxis.X] = Project(origin + Vector3.UnitX * (float)_axisWorldLength, viewProjection);
            _axisEndpoints[TransformAxis.Y] = Project(origin + Vector3.UnitY * (float)_axisWorldLength, viewProjection);
            _axisEndpoints[TransformAxis.Z] = Project(origin + Vector3.UnitZ * (float)_axisWorldLength, viewProjection);

            _gizmoCanvas.SetPoints(_originScreen, _axisEndpoints[TransformAxis.X], _axisEndpoints[TransformAxis.Y], _axisEndpoints[TransformAxis.Z]);
        }

        public void Dispose()
        {
            _inputSurface.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            _inputSurface.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
            _inputSurface.PointerReleased -= OnPointerReleased;
            _inputSurface.PointerCaptureLost -= OnPointerCaptureLost;
            _selectedModels.Clear();
            _dragStartPositions.Clear();
        }

        private void OnPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(_inputSurface).Properties.IsLeftButtonPressed) return;

            _pointerDownPosition = e.GetPosition(_inputSurface);
            _pointerMoved = false;
            if (!_isEnabled || _activeModel == null) return;

            if (!TryBeginAxisDrag(_pointerDownPosition)) return;

            e.Pointer.Capture(_inputSurface);
            _inputSurface.Cursor = new Cursor(StandardCursorType.SizeAll);
            e.Handled = true;
        }

        internal bool TryBeginAxisDrag(Point pointerPosition)
        {
            _pointerDownPosition = pointerPosition;
            TransformAxis axis = HitTestAxis(pointerPosition);
            if (axis == TransformAxis.None || !_axisEndpoints.TryGetValue(axis, out Point endpoint)) return false;

            _dragAxis = axis;
            _dragOriginScreen = _originScreen;
            _dragAxisEndpoint = endpoint;
            _dragAxisWorldLength = _axisWorldLength;
            _isDragging = true;
            _dragStartPositions.Clear();
            IEnumerable<SceneModel> targets = _selectedModels.Count > 0 ? _selectedModels : new[] { _activeModel };
            foreach (SceneModel model in targets)
            {
                _dragStartPositions.Add((model, new Vector3((float)model.PositionX, (float)model.PositionY, (float)model.PositionZ)));
            }
            return true;
        }

        private void OnPointerMoved(object sender, PointerEventArgs e)
        {
            Point current = e.GetPosition(_inputSurface);
            AvVector movement = current - _pointerDownPosition;
            if (movement.Length > 4) _pointerMoved = true;
            if (!_isDragging || !e.GetCurrentPoint(_inputSurface).Properties.IsLeftButtonPressed) return;

            if (ApplyDragAtScreenPoint(current))
            {
                e.Handled = true;
            }
        }

        internal bool ApplyDragAtScreenPoint(Point current)
        {
            if (!_isDragging) return false;

            AvVector movement = current - _pointerDownPosition;
            AvVector screenAxis = _dragAxisEndpoint - _dragOriginScreen;
            double screenLength = screenAxis.Length;
            if (screenLength <= 1) return false;
            screenAxis /= screenLength;

            double worldDelta = AvVector.Dot(movement, screenAxis) * _dragAxisWorldLength / screenLength;
            foreach ((SceneModel model, Vector3 start) in _dragStartPositions)
            {
                switch (_dragAxis)
                {
                    case TransformAxis.X: model.PositionX = start.X + worldDelta; break;
                    case TransformAxis.Y: model.PositionY = start.Y + worldDelta; break;
                    case TransformAxis.Z: model.PositionZ = start.Z + worldDelta; break;
                }
            }
            TransformChanged?.Invoke(_activeModel);
            return true;
        }

        private void OnPointerCaptureLost(object sender, PointerCaptureLostEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            _dragAxis = TransformAxis.None;
            _dragStartPositions.Clear();
            _inputSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        }

        private void OnPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;

            if (_isDragging)
            {
                _isDragging = false;
                _dragAxis = TransformAxis.None;
                _dragStartPositions.Clear();
                if (e.Pointer.Captured == _inputSurface) e.Pointer.Capture(null);
                _inputSurface.Cursor = new Cursor(StandardCursorType.Arrow);
                e.Handled = true;
                return;
            }

            ProjectionCamera projectionCamera = _cameraProvider();
            if (!_isEnabled || _pointerMoved || projectionCamera is not PerspectiveCamera camera) return;

            SceneModel picked = ViewerInteractionService.PickModel(
                _sceneModels,
                e.GetPosition(_inputSurface),
                _inputSurface.Bounds.Width,
                _inputSurface.Bounds.Height,
                camera,
                WorldMatrixProvider);
            SelectionRequested?.Invoke(picked, e.KeyModifiers);
        }

        private Point Project(Vector3 point, Matrix4x4 viewProjection)
        {
            return ViewerInteractionService.TryProject(
                point,
                viewProjection,
                _inputSurface.Bounds.Width,
                _inputSurface.Bounds.Height,
                out Point result)
                ? result
                : _originScreen;
        }

        private TransformAxis HitTestAxis(Point point)
        {
            const double threshold = 10;
            TransformAxis closestAxis = TransformAxis.None;
            double closestDistance = threshold;
            foreach ((TransformAxis axis, Point endpoint) in _axisEndpoints)
            {
                if (((AvVector)(endpoint - _originScreen)).Length < 15) continue;
                double distance = DistanceToSegment(point, _originScreen, endpoint);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closestAxis = axis;
                }
            }
            return closestAxis;
        }

        private static double DistanceToSegment(Point point, Point start, Point end)
        {
            AvVector segment = end - start;
            double lenSq = segment.SquaredLength;
            if (lenSq <= double.Epsilon) return ((AvVector)(point - start)).Length;
            double t = Math.Clamp(AvVector.Dot(point - start, segment) / lenSq, 0, 1);
            Point projection = start + segment * t;
            return ((AvVector)(point - projection)).Length;
        }
    }
}
