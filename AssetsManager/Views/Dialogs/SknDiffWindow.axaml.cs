using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Services.Viewer.Rendering;
using AssetsManager.Services.Viewer.Semantics;
using AssetsManager.Utils;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Models.Dialogs.Controls;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Dialogs
{
    public partial class SknDiffWindow : Window
    {
        private readonly SknLoadingService _sknLoadingService;
        private readonly LogService _logService;
        private readonly AppSettings _appSettings;

        private SceneModel _oldScene;
        private SceneModel _newScene;
        private bool _isSyncingCamera;

        private readonly SknDiffInspectionModel _inspection = new();
        private IReadOnlyDictionary<string, SknVertexPartDiff> _vertexDiffs = new Dictionary<string, SknVertexPartDiff>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshGeometry3D> _addedGeometryCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshGeometry3D> _removedGeometryCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshGeometry3D> _commonGeometryCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshGeometry3D> _attributeGeometryCache = new(StringComparer.OrdinalIgnoreCase);
        private SknVertexInspectionBatch[] _oldInspection = Array.Empty<SknVertexInspectionBatch>();
        private SknVertexInspectionBatch[] _newInspection = Array.Empty<SknVertexInspectionBatch>();
        private List<MeshPartToggleItem> _partItems = new();

        public SknDiffWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public SknDiffWindow(SknLoadingService sknLoadingService, LogService logService, AppSettings appSettings)
        {
            InitializeComponent();
            _sknLoadingService = sknLoadingService;
            _logService = logService;
            _appSettings = appSettings;

            OldViewport.LogService = logService;
            OldViewport.AppSettings = appSettings;
            NewViewport.LogService = logService;
            NewViewport.AppSettings = appSettings;

            OldViewport.SetInspectionModel(_inspection);
            NewViewport.SetInspectionModel(_inspection);
            OldViewport.PartVisibilityFilter = IsPartUserVisible;
            NewViewport.PartVisibilityFilter = IsPartUserVisible;
            InspectionPanelRoot.DataContext = _inspection;
            _inspection.PropertyChanged += Inspection_PropertyChanged;

            OldViewport.CameraMoved += (yaw, pitch, dist, target) => SyncCamera(NewViewport, yaw, pitch, dist, target);
            NewViewport.CameraMoved += (yaw, pitch, dist, target) => SyncCamera(OldViewport, yaw, pitch, dist, target);

            Closed += (_, _) =>
            {
                _inspection.PropertyChanged -= Inspection_PropertyChanged;
                OldViewport.Cleanup();
                NewViewport.Cleanup();
                _oldScene?.Dispose();
                _newScene?.Dispose();
            };
        }

        public async Task LoadSknDiffAsync(string displayName, byte[] oldBytes, byte[] newBytes)
        {
            string name = string.IsNullOrWhiteSpace(displayName) ? "Model.skn" : Path.GetFileName(displayName);
            OldFileNameLabel.Text = name;
            NewFileNameLabel.Text = name;

            string tempDir = Path.Combine(Path.GetTempPath(), "AssetsManager_SknDiff_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                if (oldBytes != null && oldBytes.Length > 0)
                {
                    string oldFile = Path.Combine(tempDir, "old_" + name);
                    await File.WriteAllBytesAsync(oldFile, oldBytes);
                    _oldScene = await _sknLoadingService.LoadModel(oldFile);
                }

                if (newBytes != null && newBytes.Length > 0)
                {
                    string newFile = Path.Combine(tempDir, "new_" + name);
                    await File.WriteAllBytesAsync(newFile, newBytes);
                    _newScene = await _sknLoadingService.LoadModel(newFile);
                }

                // Analyze diffs BEFORE attaching scenes to viewports so the raw untextured
                // white mesh never flashes before colored diff overlays are ready.
                int attrChangedTotal = await Task.Run(AnalyzeGeometryDiffs);
                _inspection.Summary = attrChangedTotal > 0
                    ? $"{attrChangedTotal} part(s) changed"
                    : "No vertex changes";

                foreach (var p in _oldScene?.Parts ?? Enumerable.Empty<ModelPart>()) p.IsVisible = false;
                foreach (var p in _newScene?.Parts ?? Enumerable.Empty<ModelPart>()) p.IsVisible = false;

                RebuildInspectionGeometry();
                PopulateMeshParts();
                UpdateMetrics();

                OldViewport.SetModels(_oldScene);
                NewViewport.SetModels(_newScene);
                UpdateVisualHighlighting();
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private int AnalyzeGeometryDiffs()
        {
            _addedGeometryCache.Clear();
            _removedGeometryCache.Clear();
            _commonGeometryCache.Clear();
            _attributeGeometryCache.Clear();

            _vertexDiffs = SknVertexDiffAnalyzer.Compare(_oldScene?.SkinnedMesh, _newScene?.SkinnedMesh);

            int attrChangedTotal = _vertexDiffs.Values.Count(v => v.HasChanges);

            var oldParts = _oldScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);
            var newParts = _newScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);

            foreach (string partName in oldParts.Keys.Intersect(newParts.Keys, StringComparer.OrdinalIgnoreCase))
            {
                var oldMesh = oldParts[partName].Geometry?.Geometry as MeshGeometry3D;
                var newMesh = newParts[partName].Geometry?.Geometry as MeshGeometry3D;
                if (oldMesh == null || newMesh == null) continue;

                var common = SknMeshDiffAnalyzer.ExtractCommonMesh(oldMesh, newMesh);
                if (common != null)
                {
                    _commonGeometryCache[partName] = common;
                    if (_vertexDiffs.TryGetValue(partName, out var vd) && vd.HasChanges)
                    {
                        var affected = SknMeshDiffAnalyzer.ExtractAffectedMesh(common, vd.PositionsFor(_inspection.Attribute));
                        if (affected != null) _attributeGeometryCache[partName] = affected;
                    }
                }

                var added = SknMeshDiffAnalyzer.ExtractDifferenceMesh(oldMesh, newMesh);
                if (added != null) _addedGeometryCache[partName] = added;

                var removed = SknMeshDiffAnalyzer.ExtractDifferenceMesh(newMesh, oldMesh);
                if (removed != null) _removedGeometryCache[partName] = removed;
            }

            return attrChangedTotal;
        }

        private void RebuildInspectionGeometry()
        {
            _oldInspection = SknVertexInspection.Build(_oldScene?.SkinnedMesh, _vertexDiffs, _inspection.Attribute, _inspection.ChangedOnly)
                .Select(part => new SknVertexInspectionBatch(_oldScene, part, new Vector4(1f, 0.25f, 0.3f, 1f))).ToArray();
            _newInspection = SknVertexInspection.Build(_newScene?.SkinnedMesh, _vertexDiffs, _inspection.Attribute, _inspection.ChangedOnly)
                .Select(part => new SknVertexInspectionBatch(_newScene, part, new Vector4(0.2f, 1f, 0.4f, 1f))).ToArray();
        }

        private void Inspection_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SknDiffInspectionModel.Summary)) return;

            if (e.PropertyName is nameof(SknDiffInspectionModel.Attribute) or nameof(SknDiffInspectionModel.ChangedOnly))
            {
                RebuildInspectionGeometry();
                _attributeGeometryCache.Clear();
                foreach (var pair in _commonGeometryCache)
                {
                    if (_vertexDiffs.TryGetValue(pair.Key, out var diff) && diff.HasChanges)
                    {
                        var mesh = SknMeshDiffAnalyzer.ExtractAffectedMesh(pair.Value, diff.PositionsFor(_inspection.Attribute));
                        if (mesh != null) _attributeGeometryCache[pair.Key] = mesh;
                    }
                }
                UpdateVisualHighlighting();
            }
            else if (e.PropertyName == nameof(SknDiffInspectionModel.Surfaces))
            {
                UpdateVisualHighlighting();
            }

            OldViewport.RequestRender();
            NewViewport.RequestRender();
        }

        private void UpdateVisualHighlighting()
        {
            if (_oldScene == null && _newScene == null) return;

            bool combined = BtnCombined.IsChecked == true;
            bool showAdded = ChkFilterAdded.IsChecked == true;
            bool showRemoved = ChkFilterRemoved.IsChecked == true;
            bool showContext = ChkFilterContext.IsChecked == true;
            bool showAttributes = ChkFilterAttributes.IsChecked == true && _inspection.Surfaces;
            bool ghost = ChkGhost.IsChecked == true;

            OldViewport.ClearAuxiliaryModels();
            NewViewport.ClearAuxiliaryModels();

            foreach (var p in _oldScene?.Parts ?? Enumerable.Empty<ModelPart>()) p.IsVisible = false;
            foreach (var p in _newScene?.Parts ?? Enumerable.Empty<ModelPart>()) p.IsVisible = false;

            var oldParts = _oldScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);
            var newParts = _newScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);

            var green = new Vector4(0.15f, 0.90f, 0.40f, 1f);
            var red = new Vector4(1.00f, 0.20f, 0.25f, 1f);
            var gray = new Vector4(0.45f, 0.49f, 0.56f, ghost ? 0.16f : 1f);
            var purple = new Vector4(0.70f, 0.40f, 1.00f, 1f);

            var newTargetViewport = NewViewport;
            var oldTargetViewport = combined ? NewViewport : OldViewport;

            OldViewport.SetInspectionGeometry(combined ? Array.Empty<SknVertexInspectionBatch>() : _oldInspection);
            NewViewport.SetInspectionGeometry(combined ? _oldInspection.Concat(_newInspection).ToArray() : _newInspection);

            foreach (string name in oldParts.Keys.Union(newParts.Keys, StringComparer.OrdinalIgnoreCase))
            {
                if (!IsPartUserVisible(name)) continue;

                oldParts.TryGetValue(name, out var oldPart);
                newParts.TryGetValue(name, out var newPart);

                if (oldPart == null && newPart != null)
                {
                    if (showAdded && newPart.Geometry?.Geometry is MeshGeometry3D nm)
                        AddDiffOverlay(newTargetViewport, "New_" + name, nm, green);
                }
                else if (newPart == null && oldPart != null)
                {
                    if (showRemoved && oldPart.Geometry?.Geometry is MeshGeometry3D om)
                        AddDiffOverlay(oldTargetViewport, "Old_" + name, om, red);
                }
                else
                {
                    if (showAdded && _addedGeometryCache.TryGetValue(name, out var addedMesh))
                        AddDiffOverlay(newTargetViewport, "New_" + name, addedMesh, green);

                    if (showRemoved && _removedGeometryCache.TryGetValue(name, out var removedMesh))
                        AddDiffOverlay(oldTargetViewport, "Old_" + name, removedMesh, red);

                    if (showAttributes && _attributeGeometryCache.TryGetValue(name, out var attrMesh))
                    {
                        AddDiffOverlay(newTargetViewport, "AttrNew_" + name, attrMesh, purple);
                        if (!combined) AddDiffOverlay(OldViewport, "AttrOld_" + name, attrMesh, purple);
                    }

                    if (showContext && _commonGeometryCache.TryGetValue(name, out var commonMesh))
                    {
                        var ctxMesh = (showAttributes && _attributeGeometryCache.TryGetValue(name, out var attr))
                            ? SknMeshDiffAnalyzer.ExtractDifferenceMesh(attr, commonMesh)
                            : commonMesh;
                        if (ctxMesh != null)
                        {
                            AddDiffOverlay(newTargetViewport, "CtxNew_" + name, ctxMesh, gray);
                            if (!combined) AddDiffOverlay(OldViewport, "CtxOld_" + name, ctxMesh, gray);
                        }
                    }
                }
            }

            OldViewport.RequestRender();
            NewViewport.RequestRender();
        }

        private void AddDiffOverlay(Controls.SknDiffViewportControl viewport, string name, MeshGeometry3D mesh, Vector4 tint)
        {
            var part = new ModelPart(name, new GeometryModel3D(mesh, null))
            {
                ColorTint = tint,
                ForceUnlit = false,
                AlphaCutoff = 0f,
                IsVisible = true
            };
            var scene = new SceneModel
            {
                Name = name,
                IsVisible = true,
                PositionY = 0
            };
            scene.AddPart(part);
            viewport.AddAuxiliaryModel(scene);
        }

        private bool IsPartUserVisible(string partName)
        {
            var item = _partItems.FirstOrDefault(i => string.Equals(i.Name, partName, StringComparison.OrdinalIgnoreCase));
            return item?.IsVisible ?? true;
        }

        private void UpdateMetrics()
        {
            int oldVerts = CountVertices(_oldScene);
            int newVerts = CountVertices(_newScene);
            int oldFaces = CountFaces(_oldScene);
            int newFaces = CountFaces(_newScene);

            int dv = newVerts - oldVerts;
            int df = newFaces - oldFaces;

            TxtVertexDelta.Text = $"{oldVerts:N0} → {newVerts:N0} ({dv:+#;-#;0})";
            TxtFaceDelta.Text = $"{oldFaces:N0} → {newFaces:N0} ({df:+#;-#;0})";
        }

        private static int CountVertices(SceneModel model)
            => model?.Parts?.Sum(p => p.Geometry?.Geometry?.Positions?.Count ?? 0) ?? 0;

        private static int CountFaces(SceneModel model)
            => model?.Parts?.Sum(p => (p.Geometry?.Geometry?.TriangleIndices?.Count ?? 0) / 3) ?? 0;

        private void SyncCamera(Controls.SknDiffViewportControl targetViewport, float yaw, float pitch, float dist, Vector3 target)
        {
            if (_isSyncingCamera) return;
            _isSyncingCamera = true;
            try { targetViewport.SyncCameraFrom(yaw, pitch, dist, target); }
            finally { _isSyncingCamera = false; }
        }

        private void InspectorToggle_Click(object sender, RoutedEventArgs e)
        {
            RightInspectorPanel.IsVisible = BtnInspectorToggle.IsChecked == true;
        }

        private void CollapseInspectorSections_Click(object sender, RoutedEventArgs e)
        {
            SecViewComparison.IsChecked = false;
            SecCamera.IsChecked = false;
            SecVertexInspection.IsChecked = false;
            SecMeshParts.IsChecked = false;
        }

        private void SideBySide_Click(object sender, RoutedEventArgs e)
        {
            BtnSideBySide.IsChecked = true;
            BtnCombined.IsChecked = false;
            ApplyViewportLayout(combined: false);
        }

        private void Combined_Click(object sender, RoutedEventArgs e)
        {
            BtnCombined.IsChecked = true;
            BtnSideBySide.IsChecked = false;
            ApplyViewportLayout(combined: true);
        }

        private void ApplyViewportLayout(bool combined)
        {
            OldViewportContainer.IsVisible = !combined;
            ViewportSplitter.IsVisible = !combined;
            Grid.SetColumn(NewViewportContainer, combined ? 0 : 2);
            Grid.SetColumnSpan(NewViewportContainer, combined ? 3 : 1);
            NewHeaderLabel.Text = combined ? "COMBINED OVERLAY (OLD + NEW)" : "NEW VERSION";
            UpdateVisualHighlighting();
        }

        private void SurfaceFilter_Click(object sender, RoutedEventArgs e) => UpdateVisualHighlighting();
        private void Ghost_Click(object sender, RoutedEventArgs e) => UpdateVisualHighlighting();

        private void AutoRotate_Click(object sender, RoutedEventArgs e)
        {
            bool on = ChkAutoRotate.IsChecked == true;
            OldViewport.SetAutoRotate(on);
            NewViewport.SetAutoRotate(on);
        }

        private void WireframeAll_Click(object sender, RoutedEventArgs e)
        {
            bool on = ChkWireframe.IsChecked == true;
            OldViewport.SetWireframe(on);
            NewViewport.SetWireframe(on);
        }

        private void GridAll_Click(object sender, RoutedEventArgs e)
        {
            bool on = ChkGrid.IsChecked == true;
            OldViewport.SetGridVisible(on);
            NewViewport.SetGridVisible(on);
        }

        private void CamFront_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(0f, 0.12f);
        private void CamBack_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(MathF.PI, 0.12f);
        private void CamRight_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(MathF.PI * 0.5f, 0.12f);
        private void CamLeft_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(-MathF.PI * 0.5f, 0.12f);
        private void CamTop_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(0f, 1.42f);
        private void CamBottom_Click(object sender, RoutedEventArgs e) => NewViewport.SetCameraAngles(0f, -1.42f);

        private async void Snapshot_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await NewViewport.TakeSnapshotAsync();
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, "Failed to capture 3D diff snapshot.");
            }
        }

        private void PopulateMeshParts()
        {
            var oldParts = _oldScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);
            var newParts = _newScene?.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);

            var items = new List<MeshPartToggleItem>();
            foreach (string name in oldParts.Keys.Union(newParts.Keys, StringComparer.OrdinalIgnoreCase))
            {
                oldParts.TryGetValue(name, out var op);
                newParts.TryGetValue(name, out var np);

                string status;
                IBrush brush;
                string delta = string.Empty;
                int rank = 3;

                if (op == null && np != null)
                {
                    int tris = SknMeshDiffAnalyzer.GetTriangleCount(np.Geometry?.Geometry as MeshGeometry3D);
                    status = "ADDED";
                    brush = new SolidColorBrush(Color.Parse("#26E666"));
                    delta = $"+{tris:N0} tris";
                    rank = 0;
                }
                else if (np == null && op != null)
                {
                    int tris = SknMeshDiffAnalyzer.GetTriangleCount(op.Geometry?.Geometry as MeshGeometry3D);
                    status = "REMOVED";
                    brush = new SolidColorBrush(Color.Parse("#FF3340"));
                    delta = $"-{tris:N0} tris";
                    rank = 0;
                }
                else
                {
                    int addTris = _addedGeometryCache.TryGetValue(name, out var am) ? SknMeshDiffAnalyzer.GetTriangleCount(am) : 0;
                    int remTris = _removedGeometryCache.TryGetValue(name, out var rm) ? SknMeshDiffAnalyzer.GetTriangleCount(rm) : 0;
                    bool hasAttr = _vertexDiffs.TryGetValue(name, out var vd) && vd.HasChanges;

                    if (addTris > 0 || remTris > 0)
                    {
                        status = "MODIFIED";
                        brush = new SolidColorBrush(Color.Parse("#F59E0B"));
                        delta = $"+{addTris:N0} / -{remTris:N0} tris";
                        rank = 1;
                    }
                    else if (hasAttr)
                    {
                        status = "ATTR";
                        brush = new SolidColorBrush(Color.Parse("#B366FF"));
                        delta = "Vertex attributes changed";
                        rank = 2;
                    }
                    else
                    {
                        status = "SAME";
                        brush = new SolidColorBrush(Color.Parse("#64748B"));
                        rank = 3;
                    }
                }

                items.Add(new MeshPartToggleItem
                {
                    Name = name,
                    IsVisible = true,
                    StatusLabel = status,
                    StatusBrush = brush,
                    DeltaText = delta,
                    SortRank = rank
                });
            }

            _partItems = items.OrderBy(i => i.SortRank).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
            TxtPartsCount.Text = _partItems.Count.ToString();
            MeshPartsList.ItemsSource = _partItems;
        }

        private void MeshPartCheck_Click(object sender, RoutedEventArgs e) => UpdateVisualHighlighting();

        private void ShowAllParts_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _partItems) i.IsVisible = true;
            MeshPartsList.ItemsSource = null;
            MeshPartsList.ItemsSource = _partItems;
            UpdateVisualHighlighting();
        }

        private void HideAllParts_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _partItems) i.IsVisible = false;
            MeshPartsList.ItemsSource = null;
            MeshPartsList.ItemsSource = _partItems;
            UpdateVisualHighlighting();
        }

        private IEnumerable<Vector3> InspectionWorldPositions(string partName = null) =>
            _oldInspection.Concat(_newInspection)
                .Where(b => IsPartUserVisible(b.Part.Name) &&
                            (partName == null || string.Equals(b.Part.Name, partName, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(b => b.Part.Positions.Select(p => Vector3.Transform(p, GlMeshRenderer.CreateWorldMatrix(b.Model))));

        private void FocusInspection_Click(object sender, RoutedEventArgs e)
        {
            var pts = InspectionWorldPositions().ToArray();
            if (pts.Length > 0) NewViewport.FocusPositions(pts);
        }

        private void FocusPart_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string name }) return;
            var affected = InspectionWorldPositions(name).ToArray();
            if (affected.Length > 0)
            {
                NewViewport.FocusPositions(affected);
                return;
            }
            var pts = new List<Vector3>();
            foreach (var scene in new[] { _oldScene, _newScene }.Where(s => s != null))
            {
                foreach (var part in scene.Parts.Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    if (part.Geometry?.Geometry is MeshGeometry3D mesh)
                    {
                        var world = GlMeshRenderer.CreateWorldMatrix(scene);
                        pts.AddRange(mesh.Positions.Select(pt => Vector3.Transform(new Vector3((float)pt.X, (float)pt.Y, (float)pt.Z), world)));
                    }
                }
            }
            if (pts.Count > 0) NewViewport.FocusPositions(pts);
        }

        private void ResetCameras_Click(object sender, RoutedEventArgs e)
        {
            OldViewport.FrameModel();
            NewViewport.FrameModel();
        }

        private sealed class MeshPartToggleItem
        {
            public string Name { get; set; }
            public bool IsVisible { get; set; } = true;
            public string StatusLabel { get; set; }
            public IBrush StatusBrush { get; set; }
            public string DeltaText { get; set; }
            public bool HasDelta => !string.IsNullOrEmpty(DeltaText);
            public int SortRank { get; set; }
        }
    }
}
