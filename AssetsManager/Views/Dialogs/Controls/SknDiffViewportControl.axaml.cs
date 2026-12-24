using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Silk.NET.OpenGL;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Interaction;
using AssetsManager.Services.Viewer.Rendering;
using AssetsManager.Services.Viewer.Resources;
using AssetsManager.Utils;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Dialogs.Controls;
using AssetsManager.Views.Models.Viewer;
using Point = Avalonia.Point;

namespace AssetsManager.Views.Dialogs.Controls
{
    public partial class SknDiffViewportControl : UserControl
    {
        private GL _gl;
        private GlMeshRenderer _meshRenderer;
        private PreviewSurfaceRenderer _previewSurfaceRenderer;
        private SknVertexInspectionRenderer _inspectionRenderer;
        private ViewportFrameScheduler _frameScheduler;
        private OpenGlSnapshotService _snapshotService;
        private OpenGlSnapshotService.SnapshotRequest _pendingSnapshot;

        private readonly List<SceneModel> _loadedModels = new();
        private readonly List<SceneModel> _auxiliaryModels = new();
        private IReadOnlyList<SknVertexInspectionBatch> _inspectionBatches = Array.Empty<SknVertexInspectionBatch>();
        private SknDiffInspectionModel _inspectionModel;
        internal Func<string, bool> PartVisibilityFilter { get; set; } = _ => true;

        // Orbit camera state
        private float _yaw = 0f;
        private float _pitch = 0.2f;
        private float _distance = 280f;
        private Vector3 _target = new(0f, 85f, 0f);
        private bool _isOrbiting;
        private bool _isPanning;
        private Point _lastPointer;

        private bool _wireframe;
        private bool _showGrid = true;
        private bool _autoRotate;
        private string _sceneName = "Model";

        public SknDiffViewportModel ViewModel { get; } = new();
        public LogService LogService { get; set; }
        public AppSettings AppSettings { get; set; }

        public event Action<float, float, float, Vector3> CameraMoved;

        public SknDiffViewportControl()
        {
            InitializeComponent();
            GlViewport.GlReady += OnGlReady;
            GlViewport.GlRender += OnGlRender;
            GlViewport.GlDeinit += OnGlDeinit;

            _frameScheduler = new ViewportFrameScheduler(this, () => GlViewport.RequestRender());
            Loaded += (_, _) => _frameScheduler.Start();
            Unloaded += (_, _) => _frameScheduler.Stop();
        }

        public void SetModels(SceneModel primary, params SceneModel[] auxiliary)
        {
            _loadedModels.Clear();
            _auxiliaryModels.Clear();
            if (primary != null)
            {
                _loadedModels.Add(primary);
                _sceneName = primary.Name ?? "Model";
            }
            else
            {
                _sceneName = "Empty";
            }

            if (auxiliary != null)
            {
                foreach (var aux in auxiliary)
                {
                    if (aux != null) _auxiliaryModels.Add(aux);
                }
            }

            FrameModel();
            GlViewport.RequestRender();
        }

        public void AddAuxiliaryModel(SceneModel model)
        {
            if (model == null) return;
            _auxiliaryModels.Add(model);
            GlViewport.RequestRender();
        }

        public void ClearAuxiliaryModels()
        {
            _auxiliaryModels.Clear();
            GlViewport.RequestRender();
        }

        internal void SetInspectionModel(SknDiffInspectionModel model)
        {
            _inspectionModel = model;
            GlViewport.RequestRender();
        }

        internal void SetInspectionGeometry(IReadOnlyList<SknVertexInspectionBatch> batches)
        {
            _inspectionBatches = batches ?? Array.Empty<SknVertexInspectionBatch>();
            GlViewport.RequestRender();
        }

        public void RequestRender() => GlViewport.RequestRender();

        public void FocusPositions(IEnumerable<Vector3> positions)
        {
            if (positions == null) return;
            Vector3 min = new(float.MaxValue);
            Vector3 max = new(float.MinValue);
            int count = 0;
            foreach (var p in positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                count++;
            }
            if (count == 0) return;

            _target = (min + max) * 0.5f;
            float radius = Vector3.Distance(min, max) * 0.5f;
            _distance = Math.Clamp(Math.Max(radius * 2.4f, 65f), 40f, 2500f);
            EmitCameraMoved();
            GlViewport.RequestRender();
        }

        public void SetAutoRotate(bool enabled) => _autoRotate = enabled;

        public void SetWireframe(bool enabled)
        {
            _wireframe = enabled;
            GlViewport.RequestRender();
        }

        public void SetGridVisible(bool visible)
        {
            _showGrid = visible;
            GlViewport.RequestRender();
        }

        public void SetCameraAngles(float yaw, float pitch)
        {
            _yaw = yaw;
            _pitch = pitch;
            EmitCameraMoved();
            GlViewport.RequestRender();
        }

        public void SyncCameraFrom(float yaw, float pitch, float distance, Vector3 target)
        {
            _yaw = yaw;
            _pitch = pitch;
            _distance = distance;
            _target = target;
            GlViewport.RequestRender();
        }

        public async Task TakeSnapshotAsync()
        {
            var top = TopLevel.GetTopLevel(this);
            _pendingSnapshot = await OpenGlSnapshotService.RequestUhdSnapshotAsync(
                top, _gl != null, GlViewport.PixelWidth, GlViewport.PixelHeight, _sceneName, LogService);
            GlViewport.RequestRender();
        }

        public void FrameModel()
        {
            Rect3D bounds = Rect3D.Empty;
            foreach (var m in _loadedModels)
            {
                foreach (var p in m.Parts)
                {
                    if (p.Geometry?.Bounds is { IsEmpty: false } b) bounds.Union(b);
                }
            }

            if (!bounds.IsEmpty)
            {
                _target = new Vector3(
                    (float)(bounds.X + bounds.SizeX * 0.5),
                    (float)(bounds.Y + bounds.SizeY * 0.5),
                    (float)(bounds.Z + bounds.SizeZ * 0.5));
                double radius = Math.Sqrt(bounds.SizeX * bounds.SizeX + bounds.SizeY * bounds.SizeY + bounds.SizeZ * bounds.SizeZ) * 0.5;
                _distance = (float)Math.Clamp(radius * 2.6, 60.0, 2500.0);
            }
            else
            {
                _target = new Vector3(0f, 85f, 0f);
                _distance = 280f;
            }

            _yaw = 0f;
            _pitch = 0.2f;
            EmitCameraMoved();
        }

        private void OnGlReady(GL gl)
        {
            _gl = gl;
            _meshRenderer = new GlMeshRenderer();
            _meshRenderer.Initialize(gl);

            _previewSurfaceRenderer = new PreviewSurfaceRenderer();
            _previewSurfaceRenderer.Initialize(gl, SceneElements.LoadGroundAppearance(AppSettings, LogService));

            _inspectionRenderer = new SknVertexInspectionRenderer(gl);
            _snapshotService = new OpenGlSnapshotService();
        }

        private void OnGlRender(GL gl, int fb, TimeSpan delta)
        {
            if (_gl == null || _meshRenderer == null) return;

            double dt = Math.Clamp(delta.TotalSeconds, 0.0, 0.1);
            if (_autoRotate)
            {
                _yaw += (float)(dt * 0.65);
            }

            int w = GlViewport.PixelWidth;
            int h = GlViewport.PixelHeight;
            if (w <= 0 || h <= 0) return;

            if (_pendingSnapshot != null)
            {
                _snapshotService?.ProcessPendingSnapshot(ref _pendingSnapshot, gl, w, h, (sw, sh) => RenderScene(gl, sw, sh), LogService);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
                gl.Viewport(0, 0, (uint)w, (uint)h);
            }

            RenderScene(gl, w, h);
        }

        private void RenderScene(GL gl, int width, int height)
        {
            gl.Enable(EnableCap.DepthTest);
            gl.DepthMask(true);
            gl.ClearColor(0.039f, 0.055f, 0.078f, 1.0f);
            gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

            float cosPitch = MathF.Cos(_pitch);
            Vector3 eye = _target + new Vector3(
                MathF.Sin(_yaw) * cosPitch * _distance,
                MathF.Sin(_pitch) * _distance,
                MathF.Cos(_yaw) * cosPitch * _distance);
            Vector3 lookDir = _target - eye;
            var view = Matrix4x4.CreateLookAt(eye, _target, Vector3.UnitY);
            float aspect = (float)width / Math.Max(1, height);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(
                45f * (MathF.PI / 180f),
                aspect,
                CameraPresets.CalculateProjectionNearPlane(lookDir),
                CameraPresets.CalculateProjectionFarPlane(lookDir));
            var viewProj = view * proj;

            var lighting = GlMeshRenderer.StudioCharacterLighting(
                ViewModel.AmbientIntensity,
                ViewModel.LightRotation,
                ViewModel.LightHeight);

            _previewSurfaceRenderer?.Prepare(_showGrid, showGround: false, showStage: false);
            _previewSurfaceRenderer?.Render(viewProj, _showGrid, showGround: false, showStage: false);

            bool effectiveWire = _wireframe || (_inspectionModel?.Edges ?? false);

            foreach (var model in _loadedModels)
            {
                _meshRenderer.Render(
                    model, viewProj, view, proj, eye,
                    lighting.LightDirection, lighting.LightColor,
                    lighting.FillDirection, lighting.FillColor,
                    lighting.AmbientColor,
                    wireOverlay: effectiveWire);
            }
            foreach (var model in _auxiliaryModels)
            {
                _meshRenderer.Render(
                    model, viewProj, view, proj, eye,
                    lighting.LightDirection, lighting.LightColor,
                    lighting.FillDirection, lighting.FillColor,
                    lighting.AmbientColor,
                    wireOverlay: effectiveWire);
            }

            if (_inspectionRenderer != null && _inspectionModel != null && _inspectionBatches.Count > 0 &&
                (_inspectionModel.Vertices || _inspectionModel.Normals))
            {
                _inspectionRenderer.Render(
                    _inspectionBatches,
                    viewProj,
                    PartVisibilityFilter ?? (_ => true),
                    _inspectionModel.Vertices,
                    _inspectionModel.Normals,
                    _inspectionModel.ThroughMesh,
                    (float)_inspectionModel.PointSize,
                    (float)_inspectionModel.NormalLength);
            }
        }

        private void OnGlDeinit(GL gl)
        {
            _frameScheduler?.Stop();
            _inspectionRenderer?.Dispose();
            _meshRenderer?.Dispose();
            _previewSurfaceRenderer?.Dispose();
            _inspectionRenderer = null;
            _meshRenderer = null;
            _previewSurfaceRenderer = null;
            _gl = null;
        }

        private void CameraSurface_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(CameraInputSurface).Properties;
            _lastPointer = e.GetPosition(CameraInputSurface);
            if (props.IsLeftButtonPressed) { _isOrbiting = true; e.Pointer.Capture(CameraInputSurface); }
            else if (props.IsRightButtonPressed || props.IsMiddleButtonPressed) { _isPanning = true; e.Pointer.Capture(CameraInputSurface); }
        }

        private void CameraSurface_PointerMoved(object sender, PointerEventArgs e)
        {
            if (!_isOrbiting && !_isPanning) return;
            var pos = e.GetPosition(CameraInputSurface);
            double dx = pos.X - _lastPointer.X;
            double dy = pos.Y - _lastPointer.Y;
            _lastPointer = pos;

            if (_isOrbiting)
            {
                _yaw -= (float)(dx * 0.008);
                _pitch = Math.Clamp(_pitch + (float)(dy * 0.008), -1.45f, 1.45f);
            }
            else if (_isPanning)
            {
                float panScale = _distance * 0.0018f;
                Vector3 right = new(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw));
                _target -= right * (float)(dx * panScale);
                _target += Vector3.UnitY * (float)(dy * panScale);
            }

            EmitCameraMoved();
            GlViewport.RequestRender();
        }

        private void CameraSurface_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            _isOrbiting = false;
            _isPanning = false;
            if (e.Pointer.Captured == CameraInputSurface) e.Pointer.Capture(null);
        }

        private void CameraSurface_PointerWheelChanged(object sender, PointerWheelEventArgs e)
        {
            float factor = e.Delta.Y > 0 ? 0.88f : 1.14f;
            _distance = Math.Clamp(_distance * factor, 20f, 5000f);
            EmitCameraMoved();
            GlViewport.RequestRender();
        }

        private void EmitCameraMoved() => CameraMoved?.Invoke(_yaw, _pitch, _distance, _target);

        private void ViewportClipGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double w = ViewportClipGrid.Bounds.Width;
            double h = ViewportClipGrid.Bounds.Height;
            if (w > 0 && h > 0)
            {
                // Rounded bottom corners (radius 9) matching the parent card's CornerRadius="10"
                var geom = new Avalonia.Media.StreamGeometry();
                using (var ctx = geom.Open())
                {
                    const double r = 9.0;
                    ctx.BeginFigure(new Point(0, 0), isFilled: true);
                    ctx.LineTo(new Point(w, 0));
                    ctx.LineTo(new Point(w, h - r));
                    ctx.ArcTo(new Point(w - r, h), new Size(r, r), 0, false, Avalonia.Media.SweepDirection.Clockwise);
                    ctx.LineTo(new Point(r, h));
                    ctx.ArcTo(new Point(0, h - r), new Size(r, r), 0, false, Avalonia.Media.SweepDirection.Clockwise);
                    ctx.EndFigure(true);
                }
                ViewportClipGrid.Clip = geom;
            }
        }

        public void Cleanup()
        {
            _frameScheduler?.Dispose();
            _loadedModels.Clear();
            _auxiliaryModels.Clear();
        }
    }
}
