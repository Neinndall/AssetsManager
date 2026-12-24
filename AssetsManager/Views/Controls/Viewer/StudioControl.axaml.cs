using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Animation;
using AssetsManager.Services.Viewer.Interaction;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Services.Viewer.Rendering;
using AssetsManager.Services.Viewer.Resources;
using AssetsManager.Services.Viewer.Runtime;
using AssetsManager.Services.Viewer.Semantics;
using AssetsManager.Services.Viewer.Vfx.Composition;
using AssetsManager.Services.Viewer.Vfx.Loading;
using AssetsManager.Services.Viewer.Vfx.Rendering;
using AssetsManager.Services.Viewer.Vfx.Resources;
using AssetsManager.Services.Viewer.Vfx.Session;
using AssetsManager.Utils;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Viewer;
using Point3D = AssetsManager.Utils.Viewport.Point3D;
using Vector3D = AssetsManager.Utils.Viewport.Vector3D;

namespace AssetsManager.Views.Controls.Viewer
{
    /// <summary>
    /// Host for the 3D Studio browser, viewport, playback and contextual inspector (1:1 Avalonia port).
    /// </summary>
    public partial class StudioControl : UserControl
    {
        private readonly StudioModel _model;
        private Silk.NET.OpenGL.GL _gl;
        private int _currentFramebuffer;
        private VfxRenderSession _vfxRenderer;
        private VfxLoadingService.Bundle _activeBundle;
        private bool _isCleanedUp;
        private bool _isActive;
        private bool _isGlStarted;
        private bool _discardNextSimulationDelta;
        private bool _isExitPending;
        private bool _isBulkEmitterStateChange;
        private bool _isUpdatingRigControls;
        private bool _isUpdatingChancePinControls;
        private bool _isUpdatingAnimationParameter;
        private VfxSystemDiagnosticItem _pendingSystem;
        private VfxSystemDiagnosticItem _inspectedSystem;
        private StudioSpellBrowserItem _pendingSpell;
        private VfxSpellPreviewPlan _activeSpellPlan;
        private GlMeshRenderer _championMeshRenderer;
        private SceneModel _championModel;
        private AnimationService _championAnimationService;
        private LeagueToolkit.Core.Animation.RigResource _championBindSkeleton;
        private Func<string, uint, Matrix4x4?> _championBindBoneTransformProvider;
        private Matrix4x4[] _championBindSkinningMatrices = Array.Empty<Matrix4x4>();
        private Matrix4x4[] _championBindWorldTransforms = Array.Empty<Matrix4x4>();
        private VfxClipCatalog _clipCatalog;
        private AnimationClipCatalogItem _activeAnimationClip;
        private readonly Dictionary<ModelPart, bool> _animationBasePartVisibility = new();
        private readonly HashSet<uint> _animationBaseHiddenSubmeshes = new();
        private readonly HashSet<uint> _characterAuthoredHiddenSubmeshes = new();
        private double _championAuthoredScale = 1d;
        private bool _isApplyingCharacterViewportState;
        private IReadOnlyList<VfxClipCueEvaluator.VisibilityEntry> _animationVisibilityTimeline =
            Array.Empty<VfxClipCueEvaluator.VisibilityEntry>();
        private VfxLoadingService.Bundle _championBundle;
        private string _championSknPath;
        private string _championSearchDir;
        private uint _championFormPathHash;
        private bool _championAwaitingFirstPose;
        private string _animationSearchDirectory;
        private int _championLoadGeneration;
        private System.Threading.CancellationTokenSource _scanCancellation;
        private System.Threading.CancellationTokenSource _binCancellation;
        private System.Threading.CancellationTokenSource _championModelCancellation;
        private System.Threading.CancellationTokenSource _mapCancellation;
        private System.Threading.CancellationTokenSource _mapLayerCancellation;
        private System.Threading.CancellationTokenSource _mapClipCancellation;
        private System.Threading.CancellationTokenSource _animationClipCancellation;
        private MapSceneRuntime _mapSceneRuntime;
        private bool _mapSceneIsCharacterBackdrop;
        private MapBrowserNode _mapBrowserRoot;
        private MapGeometryRenderer _mapGeometryRenderer;
        private MapCharacterRenderer _mapCharacterRenderer;
        private MapParticleRenderer _mapParticleRenderer;
        private MapPostEffectsRenderer _mapPostEffectsRenderer;
        private AssetsManager.Services.Viewer.Rendering.Core.GlSceneCapture _terrainDepthCapture;
        private uint _frameTerrainDepth;
        private uint _frameTerrainWidth;
        private uint _frameTerrainHeight;
        private FxaaPostEffectsRenderer _fxaaRenderer;
        private CheckerboardBackgroundRenderer _checkerboardBackgroundRenderer;
        private SmaaPostEffectsRenderer _smaaRenderer;
        private SkyRenderer _skyRenderer;
        private CubeMapData _genericSkyCube;
        private CubeMapData _mapSkyCube;
        private bool _skyCubeDirty;
        private readonly List<SceneModel> _characterInteractionModels = new();
        private ViewportModelInteractionController _characterInteractionController;
        private MapCharacterRuntimeGroup _activeMapCharacterGroup;
        private MapCharacterData _activeMapCharacterPlacement;
        private AnimationClipDefinition _activeMapCharacterClip;
        private IReadOnlyList<VfxClipCueEvaluator.VisibilityEntry> _mapAnimationVisibilityTimeline =
            Array.Empty<VfxClipCueEvaluator.VisibilityEntry>();
        private double _mapAnimationVisibilityDuration;
        private bool _mapGpuSceneDirty;
        private bool _mapVisibilityDirty;
        private bool _mapLightingDirty;
        private bool _mapTexturesDirty;
        private MapPath _mapLookOverrideOwner;
        private MapSunPreviewOverride? _mapSunPreviewOverride;
        private bool _hasMapPostEffectsOverride;
        private MapPostEffectsData _mapPostEffectsOverride;
        private MapSsaoPreviewOverride? _mapSsaoPreviewOverride;
        private Func<string, uint, Matrix4x4?> _mapClipPoseBoneTransformProvider;
        private bool _isUpdatingMapPreviewControls;
        private bool _isSwitchingWorkspaceTab;
        private StudioWorkspaceTab _pendingWorkspaceRestoreTab;
        private readonly List<Line> _characterArmatureLines = new();
        private readonly List<TextBlock> _characterJointLabels = new();
        private readonly object _mapTextureUpdateGate = new();
        private readonly Dictionary<string, MapTextureImage> _pendingMapTextureUpdates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MapTextureImage> _pendingMapProgramTextureUpdates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MapTextureImage> _pendingMapLightmapUpdates = new(StringComparer.OrdinalIgnoreCase);
        private MapSceneRuntime _pendingMapTextureRuntime;
        private bool _mapTexturePublishQueued;
        private bool _suppressMapVariantReload;
        private PreviewSurfaceRenderer _previewSurfaceRenderer;
        private PerspectiveCamera _previewPerspectiveCamera;
        private OrthographicCamera _previewOrthographicCamera;
        private bool _isLoadingPreviewPreferences;
        private bool _suppressCameraPresetFit;
        private bool _deferOrbitProjectionSwap;

        private enum MapTextureUpdateKind
        {
            Base,
            Program,
            Lightmap
        }

        private sealed record StandaloneRunMemory(
            int Seed,
            double Playhead,
            float Speed,
            VfxRigSettings RigSettings,
            int[] Muted,
            int[] Soloed);

        private readonly Dictionary<string, StandaloneRunMemory> _standaloneRunMemory =
            new(StringComparer.OrdinalIgnoreCase);

        internal const int StandalonePlaybackSeed = 1337;
        internal const double PreviewLoopMinimumSpan = 1d / 60d;
        private static readonly double[] PlaybackSpeedDetents =
            { 0.05d, 0.1d, 0.25d, 0.5d, 1d, 1.5d, 2d };

        public LogService LogService { get; set; }
        public SknLoadingService SknLoadingService { get; set; }
        public ChromaLoadingService ChromaLoadingService
        {
            get => StudioChromaLibrary.ChromaLoadingService;
            set => StudioChromaLibrary.ChromaLoadingService = value;
        }
        public CustomMessageBoxService CustomMessageBoxService
        {
            get => StudioChromaLibrary.CustomMessageBoxService;
            set => StudioChromaLibrary.CustomMessageBoxService = value;
        }
        public VfxLoadingService VfxLoadingService { get; set; }
        internal MapViewerSceneService MapViewerSceneService { get; set; }
        public AppSettings AppSettings { get; set; }

        public event EventHandler ExitRequested;

        private static readonly Point3D VfxCameraPosition = new(0, 320, 500);
        private static readonly Point3D VfxCameraTarget = new(0, 0, 0);
        private static readonly Vector3D VfxCameraUpDirection = new(0, 1, 0);

        private readonly Viewport3D _dummyViewport = new Viewport3D
        {
            Camera = CreateVfxCamera()
        };
        private CustomCameraController _cameraController;

        internal static PerspectiveCamera CreateVfxCamera()
        {
            return new PerspectiveCamera(
                VfxCameraPosition,
                VfxCameraTarget - VfxCameraPosition,
                VfxCameraUpDirection,
                45);
        }

        public StudioControl()
        {
            _model = new StudioModel();
            _previewPerspectiveCamera = (PerspectiveCamera)_dummyViewport.Camera;
            _previewOrthographicCamera = new OrthographicCamera(
                VfxCameraPosition,
                VfxCameraTarget - VfxCameraPosition,
                VfxCameraUpDirection,
                VfxRigMotion.ChampionHeight * 4.0);
            InitializeComponent();
            StudioBrowserView.Owner = this;
            StudioViewportView.Owner = this;
            StudioTimelineView.Owner = this;
            StudioInspectorView.Owner = this;

            DataContext = _model;
            _model.PropertyChanged += OnModelPropertyChanged;
            _model.MapVisibilityRequested += OnMapVisibilityRequested;
            StudioChromaLibrary.SelectionRequested += LoadStudioChromas;
            StudioChromaLibrary.CloseRequested += (_, _) => _model.IsChromaLibraryVisible = false;
            StudioChromaLibrary.SourceChangeRequested += (_, _) => ChooseChromaFolder();

            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
            PropertyChanged += OnControlPropertyChanged;
            AddHandler(InputElement.KeyDownEvent, RunKeys_PreviewKeyDown, RoutingStrategies.Tunnel);
        }

        private void OnControlPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsVisibleProperty)
                OnControlVisibilityChanged();
        }

        private RowDefinition ProjectFilesRow => RootGrid?.RowDefinitions.Count > 2 ? RootGrid.RowDefinitions[2] : null;
        private ColumnDefinition CenterContentCol => WorkspaceGrid?.ColumnDefinitions.Count > 2 ? WorkspaceGrid.ColumnDefinitions[2] : null;
        private ColumnDefinition InspectorSplitterCol => WorkspaceGrid?.ColumnDefinitions.Count > 3 ? WorkspaceGrid.ColumnDefinitions[3] : null;
        private ColumnDefinition InspectorCol => WorkspaceGrid?.ColumnDefinitions.Count > 4 ? WorkspaceGrid.ColumnDefinitions[4] : null;
        private RowDefinition TimelineSplitterRow => CenterGrid?.RowDefinitions.Count > 2 ? CenterGrid.RowDefinitions[2] : null;
        private RowDefinition TimelineDeckRow => CenterGrid?.RowDefinitions.Count > 3 ? CenterGrid.RowDefinitions[3] : null;

        private StudioSkinItem _browserSkin;
    }
}
