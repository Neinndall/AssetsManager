using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.Controls;

using Avalonia.Input;
using AssetsManager.Services.Viewer.Rendering;
using AssetsManager.Services.Viewer.Vfx.Rendering;
using AssetsManager.Services.Viewer.Runtime;
using AssetsManager.Services.Viewer.Vfx.Session;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    /// <summary>
    /// Multi-Character Skin scenes. The focused actor runs through the Studio inspection pipeline;
    /// every other actor keeps its own mesh, pose and VFX session in a StudioSceneActorRuntime. Focus
    /// changes hand those objects over in both directions so no Character is decoded twice.
    /// </summary>
    public partial class StudioControl
    {
        internal const int MaxSceneActors = 8;
        private readonly SynchronizationService _synchronization = new();
        private const double SceneActorSpacing = 180d;

        private readonly Dictionary<StudioSceneActor, StudioSceneActorRuntime> _sceneActorRuntimes = new();
        private readonly Dictionary<StudioSceneActor, CancellationTokenSource> _sceneActorLoads = new();
        private readonly List<VfxRenderSession> _retiredSceneActorSessions = new();
        private readonly List<IPreparedParticlePass> _preparedParticlePasses = new();
        private readonly List<IDisposable> _preparedParticleBatches = new();
        private VfxParticleShadowScene _particleShadows;
        private StudioSceneActorRuntime _pendingActorAdoption;
        private StudioSceneActorRuntime _pendingSystemAdoption;
        private bool _isSceneFocusHandover;
        private bool _isSynchronizingSceneActorSelection;
        private bool _openSkinInOwnTab;
        private bool _startNextPreviewPaused;
        private double _startNextPreviewTime;

        /// <summary>The Character driven by the Inspector, browser and timeline in a Skin workspace.</summary>
        private StudioSceneActor FocusedActor =>
            _model.SelectedWorkspaceTab?.Kind == StudioWorkspaceTabKind.Skin
                ? _model.SelectedWorkspaceTab.FocusedActor
                : null;

        private bool IsFocusedActorVisible => FocusedActor?.IsVisible != false;
        private bool HasCurrentFocusedModel => _championModel != null &&
            FocusedActor?.HasSkin(_model.SelectedSkin) == true &&
            !_sceneActorRuntimes.Values.Any(runtime => ReferenceEquals(runtime.Model, _championModel));

        /// <summary>
        /// Consumed by the next System/Clip/Spell start: the preview restored for a newly focused actor
        /// keeps that actor's own paused state. Explicit browser selections always play.
        /// </summary>
        private bool TakeStartPreviewPaused()
        {
            bool paused = _startNextPreviewPaused;
            _startNextPreviewPaused = false;
            return paused;
        }

        /// <summary>The clip time a newly focused actor was at, so its restored clip resumes there.</summary>
        private double TakeStartPreviewTime()
        {
            double time = _startNextPreviewTime;
            _startNextPreviewTime = 0d;
            return time;
        }

        private StudioSceneActor CreateSceneActor(StudioSkinItem skin)
        {
            var actor = new StudioSceneActor(skin);
            actor.PropertyChanged += SceneActor_PropertyChanged;
            return actor;
        }

        private void SceneActor_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(StudioSceneActor.IsVisible)) return;
            RefreshCharacterInteractionTarget();
            StudioViewportView.OpenTkControl?.RequestRender();
        }

        #region Scene composition

        /// <summary>
        /// Adds a Skin to the active Skin scene next to the existing Characters. Without an active
        /// Skin scene the Skin simply opens in its own workspace tab.
        /// </summary>
        private void AddSkinToScene(StudioSkinItem skin)
        {
            if (skin == null || _isCleanedUp) return;
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (tab?.Kind != StudioWorkspaceTabKind.Skin || tab.FocusedActor == null)
            {
                OpenSkin(skin, ownTab: false);
                return;
            }

            if (tab.Actors.Count >= MaxSceneActors)
            {
                _model.StatusText = $"A scene holds up to {MaxSceneActors} Characters.";
                return;
            }

            CaptureCharacterWorkspaceState(tab);
            StudioSceneActor anchor = tab.FocusedActor;
            StudioSceneActor actor = CreateSceneActor(skin);
            actor.PositionX = tab.Actors.Max(existing => existing.PositionX) + SceneActorSpacing;
            actor.PositionY = anchor.PositionY;
            actor.PositionZ = anchor.PositionZ;
            // On a MAP backdrop a Character the map spawns (a jungle camp, a drake) stands where the game puts it.
            if (_model.HasActiveCharacterBackdrop &&
                TryGetBackdropSpawn(_mapSceneRuntime?.Scene, skin, out Vector3 spawn, out double yaw))
            {
                actor.PositionX = spawn.X;
                actor.PositionY = spawn.Y;
                actor.PositionZ = spawn.Z;
                actor.RotationY = yaw;
            }
            // Added actors keep their offset: a MAP origin never snaps them onto the anchor actor.
            actor.PlacementCustomized = true;
            actor.PlacedOnKey = anchor.PlacedOnKey;
            tab.Actors.Add(actor);
            StartSceneActorLoad(actor);
            _model.StatusText = $"Added {actor.Title} to the scene.";
        }

        /// <summary>Opens a Skin through the regular browser flow, optionally in its own tab.</summary>
        private void OpenSkin(StudioSkinItem skin, bool ownTab)
        {
            if (skin == null) return;
            _openSkinInOwnTab = ownTab;
            try
            {
                _model.SelectedSkin = skin;
            }
            finally
            {
                _openSkinInOwnTab = false;
            }
        }

        /// <summary>
        /// Moves Inspector/timeline ownership to another actor of the active scene. Loaded runtimes are
        /// swapped with the focused pipeline instead of being disposed and decoded again.
        /// </summary>
        private void FocusSceneActor(StudioSceneActor actor, bool preserveSelection = false)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (actor == null || tab?.Kind != StudioWorkspaceTabKind.Skin || !tab.Actors.Contains(actor))
                return;
            if (!preserveSelection)
            {
                _isSynchronizingSceneActorSelection = true;
                try
                {
                    foreach (StudioSceneActor item in tab.Actors)
                        item.IsSelected = ReferenceEquals(item, actor);
                    tab.SelectionAnchor = actor;
                }
                finally { _isSynchronizingSceneActorSelection = false; }
            }
            StudioSceneActor previous = tab.FocusedActor;
            if (ReferenceEquals(previous, actor))
            {
                RefreshCharacterInteractionTarget();
                RevealSceneActorInBrowser(actor.Skin);
                return;
            }

            CaptureWorkspaceSelection(tab);
            if (previous != null)
                previous.IsPlaybackPaused = !_model.IsPlaying;
            StudioSceneActorRuntime promoted = TakeSceneActorRuntime(actor);
            StudioSceneActorRuntime demoted = DetachFocusedRuntime();
            tab.FocusedActor = actor;
            // The Inspector must hold the new actor's placement before its model is installed as
            // focused; otherwise the previous actor's position would be applied to (and saved into) it.
            LoadFocusedPlacement(actor);

            if (previous != null)
            {
                if (demoted != null)
                    RegisterSceneActorRuntime(previous, demoted);
                else
                    StartSceneActorLoad(previous);
            }

            _pendingActorAdoption = promoted;
            _pendingWorkspaceRestoreTab = tab;
            _startNextPreviewPaused = actor.IsPlaybackPaused;
            _startNextPreviewTime = promoted?.Clip != null ? promoted.Session.PlaybackTime : 0d;
            _isSceneFocusHandover = true;
            _isSwitchingWorkspaceTab = true;
            try
            {
                // Rebinds the browser/Inspector to the actor; LoadBinFile adopts the promoted runtime.
                _model.SelectedSkin = actor.Skin;
                RevealSceneActorInBrowser(actor.Skin);
            }
            finally
            {
                _isSwitchingWorkspaceTab = false;
                _isSceneFocusHandover = false;
            }

            // An adoption that did not match the Skin (for example a failed load) must not leak.
            if (_pendingActorAdoption != null)
            {
                ReleaseSceneActorRuntime(_pendingActorAdoption);
                _pendingActorAdoption = null;
            }
            RefreshCharacterInteractionTarget();
        }

        private void RemoveSceneActor(StudioSceneActor actor)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (actor == null || tab?.Kind != StudioWorkspaceTabKind.Skin ||
                tab.Actors.Count <= 1 || !tab.Actors.Contains(actor))
            {
                return;
            }

            if (ReferenceEquals(tab.FocusedActor, actor))
            {
                int index = tab.Actors.IndexOf(actor);
                FocusSceneActor(tab.Actors[index == 0 ? 1 : index - 1]);
            }

            tab.Actors.Remove(actor);
            actor.PropertyChanged -= SceneActor_PropertyChanged;
            CancelSceneActorLoad(actor);
            if (_sceneActorRuntimes.Remove(actor, out StudioSceneActorRuntime runtime))
                ReleaseSceneActorRuntime(runtime);
            RefreshCharacterInteractionTarget();
            StudioViewportView.OpenTkControl?.RequestRender();
        }

        #endregion

        #region Runtime ownership

        /// <summary>
        /// Keeps runtimes only for the non-focused actors of the given Skin scene and starts loading
        /// the missing ones. Any other scene's runtimes are released.
        /// </summary>
        private void SyncSceneActorRuntimes(StudioWorkspaceTab tab)
        {
            var wanted = new HashSet<StudioSceneActor>();
            if (tab?.Kind == StudioWorkspaceTabKind.Skin)
            {
                foreach (StudioSceneActor actor in tab.Actors)
                {
                    if (!ReferenceEquals(actor, tab.FocusedActor))
                        wanted.Add(actor);
                }
            }

            foreach (StudioSceneActor actor in _sceneActorLoads.Keys.Where(actor => !wanted.Contains(actor)).ToArray())
                CancelSceneActorLoad(actor);
            foreach (StudioSceneActor actor in _sceneActorRuntimes.Keys.Where(actor => !wanted.Contains(actor)).ToArray())
            {
                _sceneActorRuntimes.Remove(actor, out StudioSceneActorRuntime runtime);
                ReleaseSceneActorRuntime(runtime);
            }
            foreach (StudioSceneActor actor in wanted)
            {
                if (!_sceneActorRuntimes.ContainsKey(actor) && !_sceneActorLoads.ContainsKey(actor))
                    StartSceneActorLoad(actor);
            }
            RefreshCharacterInteractionTarget();
        }

        private void ReleaseSceneActorRuntimes() => SyncSceneActorRuntimes(null);

        private async void StartSceneActorLoad(StudioSceneActor actor)
        {
            if (actor == null || _isCleanedUp || VfxLoadingService == null || SknLoadingService == null)
                return;

            CancelSceneActorLoad(actor);
            var operation = new CancellationTokenSource();
            _sceneActorLoads[actor] = operation;
            actor.IsLoading = true;
            actor.StatusText = "Loading…";
            StudioSceneActorRuntime runtime = null;
            try
            {
                runtime = await StudioSceneActorRuntime.LoadAsync(
                    actor,
                    VfxLoadingService,
                    SknLoadingService,
                    LogService,
                    _model.RootPath,
                    operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                if (_isCleanedUp || !IsBackgroundSceneActor(actor))
                    return;
                if (runtime == null)
                {
                    actor.StatusText = "Character mesh unavailable";
                    return;
                }

                // Enter the scene already posed on its clip, never flashing the bind pose first.
                await runtime.PlayRememberedClipAsync(actor, LogService, operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                if (_isCleanedUp || !IsBackgroundSceneActor(actor))
                    return;
                RegisterSceneActorRuntime(actor, runtime);
                runtime = null;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to load scene actor {actor.Title}.");
                actor.StatusText = "Load failed";
            }
            finally
            {
                if (runtime != null)
                    ReleaseSceneActorRuntime(runtime);
                if (_sceneActorLoads.TryGetValue(actor, out CancellationTokenSource active) &&
                    ReferenceEquals(active, operation))
                {
                    _sceneActorLoads.Remove(actor);
                    actor.IsLoading = false;
                }
                operation.Dispose();
            }
        }

        private bool IsBackgroundSceneActor(StudioSceneActor actor)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            return tab?.Kind == StudioWorkspaceTabKind.Skin &&
                   tab.Actors.Contains(actor) &&
                   !ReferenceEquals(tab.FocusedActor, actor);
        }

        private void CancelSceneActorLoad(StudioSceneActor actor)
        {
            if (actor == null || !_sceneActorLoads.Remove(actor, out CancellationTokenSource operation))
                return;
            operation.Cancel();
            actor.IsLoading = false;
        }

        private void RegisterSceneActorRuntime(StudioSceneActor actor, StudioSceneActorRuntime runtime)
        {
            _sceneActorRuntimes[actor] = runtime;
            ApplyActorTextureOverrides(actor, runtime.Model);
            runtime.SetGameStates(actor.EnabledGameStates);
            runtime.ApplyPlacement(actor);
            actor.StatusText = runtime.DescribePlayback();
            RefreshCharacterInteractionTarget();
            StudioViewportView.OpenTkControl?.RequestRender();
            if (HasCurrentFocusedModel)
                foreach (ModelPart part in _championModel.Parts)
                {
                    SynchronizeStudioPart(part, textures: false);
                    SynchronizeStudioPart(part, textures: true);
                }
            SynchronizeStudioCatalogs();
            if (_model.SelectedWorkspaceTab?.IsAnimationPlaybackSyncEnabled == true)
                _ = SynchronizeStudioPlaybackAsync();
        }

        private IEnumerable<SceneModel> ActiveCharacterModels()
        {
            if (_championModel != null) yield return _championModel;
            foreach (StudioSceneActorRuntime runtime in _sceneActorRuntimes.Values)
                yield return runtime.Model;
        }

        private static void ApplyActorTextureOverrides(StudioSceneActor actor, SceneModel model)
        {
            foreach (ModelPart part in model.Parts)
                if (actor.TextureOverrides.TryGetValue(LeagueToolkit.Hashing.Fnv1a.HashLower(part.Name), out string texture) &&
                    part.AvailableTextureNames.Contains(texture))
                    part.SelectedTextureName = texture;
        }

        private void SynchronizeStudioPart(ModelPart source, bool textures)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (!_model.CanSynchronizeScene || !HasCurrentFocusedModel ||
                !(textures ? tab.IsTextureSyncEnabled : tab.IsMeshSyncEnabled)) return;
            _synchronization.SynchronizeParts(source, ActiveCharacterModels(), textures, (model, part) =>
            {
                StudioSceneActor actor = SceneActorForModel(model);
                if (actor == null) return;
                uint hash = LeagueToolkit.Hashing.Fnv1a.HashLower(part.Name);
                if (textures) actor.TextureOverrides[hash] = part.SelectedTextureName;
                else actor.SubmeshOverrides[hash] = part.IsVisible;
            });
        }

        private void SynchronizeStudioCatalogs()
        {
            if (!_model.CanSynchronizeScene || !HasCurrentFocusedModel ||
                _model.SelectedWorkspaceTab.IsAnimationSyncEnabled != true ||
                _championModel.Skeleton == null || _activeBundle == null || _clipCatalog == null) return;
            var sources = new List<SynchronizedAnimationSource>();
            sources.AddRange(SynchronizationService.ExportClips(FocusedActor, _championModel, _clipCatalog.BuildMetadata(GetCharacterPlaybackBundle(),
                path => VfxLoadingService.ResolveAssetPath(path, _animationSearchDirectory, ".anm"), _model.AnimationParameter),
                GetCharacterPlaybackBundle(), _animationSearchDirectory));
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
                sources.AddRange(SynchronizationService.ExportClips(actor, runtime.Model,
                    runtime.OwnClips(actor), runtime.PlaybackBundle, runtime.SearchDirectory));
            SynchronizationService.ImportClips(FocusedActor, _championModel, sources, _model.DetectedAnimations);
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
                SynchronizationService.ImportClips(actor, runtime.Model, sources, runtime.OwnClips(actor));
            RefreshFocusedImportedClips();
        }

        private void RefreshFocusedImportedClips()
        {
            var merged = SynchronizationService.MergeClips(FocusedActor, _championModel, _model.DetectedAnimations);
            foreach (var stale in _model.DetectedAnimations.Where(item => item.SharedSource != null && !merged.Contains(item)).ToArray())
            {
                _model.DetectedAnimations.Remove(stale);
                if (ReferenceEquals(_model.SelectedAnimation, stale))
                    _model.SelectedAnimation = _model.DetectedAnimations.FirstOrDefault(item => item.IsBindPose);
            }
            foreach (AnimationClipCatalogItem item in merged)
                if (!_model.DetectedAnimations.Contains(item)) _model.DetectedAnimations.Add(item);
        }

        private async Task SynchronizeStudioPlaybackAsync()
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            StudioSceneActor focus = FocusedActor;
            AnimationClipCatalogItem selected = _model.SelectedAnimation;
            if (!_model.CanSynchronizeScene || !HasCurrentFocusedModel || tab.IsAnimationPlaybackSyncEnabled != true || selected == null ||
                _isSceneFocusHandover || _isSwitchingWorkspaceTab) return;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes.ToArray())
            {
                bool IsCurrent() => !_isCleanedUp && ReferenceEquals(tab, _model.SelectedWorkspaceTab) &&
                    ReferenceEquals(focus, FocusedActor) && ReferenceEquals(selected, _model.SelectedAnimation) &&
                    tab.IsAnimationPlaybackSyncEnabled && _sceneActorRuntimes.TryGetValue(actor, out var current) &&
                    ReferenceEquals(current, runtime);
                if (!IsCurrent()) return;
                try
                {
                    bool changed = await runtime.PlaySynchronizedClipAsync(selected, actor, LogService, IsCurrent);
                    if (!changed || !IsCurrent()) continue;
                    actor.IsPlaybackPaused = !_model.IsPlaying;
                    runtime.Seek(_model.CurrentTime, loop: false);
                    actor.StatusText = runtime.DescribePlayback();
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) when (!IsCurrent()) { }
                catch (Exception ex) { LogService?.LogError(ex, $"Failed to synchronize scene actor {actor.Title}."); }
            }
            StudioViewportView.OpenTkControl?.RequestRender();
        }

        private void SynchronizeStudioTransport()
        {
            if (!_model.CanSynchronizeScene || !HasCurrentFocusedModel || _model.SelectedAnimation == null ||
                _model.SelectedWorkspaceTab.IsAnimationPlaybackSyncEnabled != true ||
                _isSceneFocusHandover || _isSwitchingWorkspaceTab) return;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                if (runtime.SystemPlayback != null) continue;
                actor.IsPlaybackPaused = !_model.IsPlaying;
                runtime.Seek(_model.CurrentTime, loop: false);
            }
        }

        private StudioSceneActorRuntime TakeSceneActorRuntime(StudioSceneActor actor)
        {
            CancelSceneActorLoad(actor);
            if (!_sceneActorRuntimes.Remove(actor, out StudioSceneActorRuntime runtime)) return null;
            runtime.CancelClipPreparation();
            return runtime;
        }

        /// <summary>
        /// Moves the focused Character's loaded objects into a background runtime. The clip that is
        /// already playing keeps running, as does a ready standalone System with its own transport.
        /// </summary>
        private StudioSceneActorRuntime DetachFocusedRuntime()
        {
            if (_championModel == null || _championBundle == null ||
                !ReferenceEquals(_championBundle, _activeBundle) ||
                _championAnimationService == null || VfxLoadingService == null)
            {
                return null;
            }

            StudioSystemPlayback systemPlayback = HasSelectedSystemReady()
                ? new(_inspectedSystem.PathHash, _model.TotalDuration, _model.Speed,
                    _model.IsPreviewLoopEnabled, _model.ActiveLoopStart, _model.ActiveLoopDuration,
                    new(_model.VfxFlex0, _model.VfxFlex1, _model.VfxFlex2),
                    _model.Emitters.Where(emitter => emitter.IsMuted).Select(emitter => emitter.SourceOrder).ToArray(),
                    _model.Emitters.Where(emitter => emitter.IsSolo).Select(emitter => emitter.SourceOrder).ToArray())
                : _pendingSystemAdoption?.CanResumeSystem(_model.SelectedSystem?.PathHash ?? 0,
                    _model.SelectedSystem?.Definition, _vfxRenderer) == true
                    ? _pendingSystemAdoption.SystemPlayback : null;
            _pendingSystemAdoption = null;
            if (_inspectedSystem != null)
            {
                RememberStandaloneRun(_inspectedSystem);
                _inspectedSystem = null;
            }
            _animationClipCancellation?.Cancel();
            _animationClipCancellation = null;

            AnimationClipCatalogItem playingClip =
                _activeSpellPlan == null && _model.SelectedSystem == null &&
                _activeAnimationClip?.AnimationAsset != null && _vfxRenderer?.ActiveSystem != null
                    ? _activeAnimationClip
                    : null;
            VfxRenderSession session = _vfxRenderer ?? new VfxRenderSession(LogService, VfxLoadingService);
            var runtime = new StudioSceneActorRuntime(
                VfxLoadingService,
                _championBundle,
                _model.SelectedCharacterForm?.Definition,
                _championModel,
                _championSknPath,
                _championAnimationService,
                session,
                _clipCatalog,
                _championSearchDir ?? ResolvePreviewSearchDirectory()) { SourceIdentity = FocusedActor?.Skin.IdentityPath };

            _championModel = null;
            _championBundle = null;
            _championSknPath = null;
            _clipCatalog = null;
            _championAnimationService = null;
            _vfxRenderer = null;
            _activeAnimationClip = null;
            _animationBasePartVisibility.Clear();
            _animationBaseHiddenSubmeshes.Clear();

            if (systemPlayback != null)
            {
                runtime.AdoptPlayingSystem(systemPlayback);
            }
            else if (playingClip != null)
            {
                runtime.AdoptPlayingClip(playingClip);
            }
            else
            {
                StudioSceneActor owner = FocusedActor;
                _ = PlayDemotedClipAsync(owner, runtime);
            }
            return runtime;
        }

        private async Task PlayDemotedClipAsync(StudioSceneActor actor, StudioSceneActorRuntime runtime)
        {
            try
            {
                await runtime.PlayRememberedClipAsync(actor, LogService, CancellationToken.None);
                if (actor != null &&
                    _sceneActorRuntimes.TryGetValue(actor, out StudioSceneActorRuntime current) &&
                    ReferenceEquals(current, runtime))
                {
                    actor.StatusText = runtime.DescribePlayback();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                LogService?.LogError(ex, $"Failed to resume scene actor {actor?.Title}.");
            }
        }

        /// <summary>
        /// Returns the runtime handed over by FocusSceneActor when it belongs to the BIN being opened.
        /// </summary>
        private StudioSceneActorRuntime TakePendingActorAdoption(string binFilePath)
        {
            StudioSceneActorRuntime adoption = _pendingActorAdoption;
            string identity = adoption?.SourceIdentity ?? adoption?.Bundle?.PrimaryBinPath;
            if (identity == null ||
                !string.Equals(
                    Path.GetFullPath(identity),
                    Path.GetFullPath(binFilePath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            _pendingActorAdoption = null;
            _pendingSystemAdoption = null;
            return adoption;
        }

        /// <summary>Installs a background runtime's pose evaluator, session and clip cache as focused.</summary>
        private void AdoptFocusedServices(StudioSceneActorRuntime runtime)
        {
            if (!ReferenceEquals(_championAnimationService, runtime.Animation))
            {
                _championAnimationService?.Dispose();
                _championAnimationService = runtime.Animation;
            }
            if (!ReferenceEquals(_vfxRenderer, runtime.Session))
            {
                RetireSceneActorSession(_vfxRenderer);
                _vfxRenderer = runtime.Session;
                _vfxRenderer.SetBoneTransformSampler(null, replay: false);
            }
            _clipCatalog?.Dispose();
            _clipCatalog = runtime.ClipCatalog;
            _pendingSystemAdoption = runtime.SystemPlayback != null ? runtime : null;
        }

        private void ReleaseSceneActorRuntime(StudioSceneActorRuntime runtime)
        {
            if (runtime == null) return;
            _championMeshRenderer?.QueueRelease(runtime.Model);
            RunReleaseStep("Scene actor", runtime.ReleaseCpuState);
            RetireSceneActorSession(runtime.Session);
        }

        /// <summary>
        /// An initialized session owns GL objects and is disposed on the next render callback while the
        /// context is current; a session that never reached the GPU is released immediately.
        /// </summary>
        private void RetireSceneActorSession(VfxRenderSession session)
        {
            if (session == null) return;
            if (!session.IsInitialized || _gl == null)
                RunReleaseStep(nameof(VfxRenderSession), session.Dispose, gpuBound: true);
            else
                _retiredSceneActorSessions.Add(session);
        }

        /// <summary>Render-callback GPU work for scene actors: teardown, lazy init and queued purges.</summary>
        private void ProcessSceneActorGpuState()
        {
            foreach (VfxRenderSession session in _retiredSceneActorSessions)
                RunReleaseStep(nameof(VfxRenderSession), session.Dispose, gpuBound: true);
            _retiredSceneActorSessions.Clear();

            if (_vfxRenderer != null && !_vfxRenderer.IsInitialized && _gl != null)
                InitializeSession(_vfxRenderer);
            foreach (StudioSceneActorRuntime runtime in _sceneActorRuntimes.Values)
            {
                if (!runtime.Session.IsInitialized && _gl != null)
                    InitializeSession(runtime.Session);
                runtime.Session.ProcessPendingGpuState();
            }
        }

        private void InitializeSession(VfxRenderSession session)
        {
            try
            {
                session.Initialize(_gl, AppSettings);
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to initialize a scene actor VFX session.");
            }
        }

        private void DisposeSceneActorResources(bool disposeGpuSessions = true)
        {
            foreach (CancellationTokenSource operation in _sceneActorLoads.Values)
                operation.Cancel();
            _sceneActorLoads.Clear();
            foreach (StudioSceneActorRuntime runtime in _sceneActorRuntimes.Values)
            {
                RunReleaseStep("Scene actor", runtime.ReleaseCpuState);
                if (disposeGpuSessions || !runtime.Session.IsInitialized)
                    RunReleaseStep(nameof(VfxRenderSession), runtime.Session.Dispose, gpuBound: true);
                else
                    _retiredSceneActorSessions.Add(runtime.Session);
            }
            _sceneActorRuntimes.Clear();
            if (disposeGpuSessions)
            {
                foreach (VfxRenderSession session in _retiredSceneActorSessions)
                    RunReleaseStep(nameof(VfxRenderSession), session.Dispose, gpuBound: true);
                _retiredSceneActorSessions.Clear();
            }
            _pendingActorAdoption = null;
            _pendingSystemAdoption = null;
        }

        #endregion

        #region Frame loop

        private void AdvanceSceneActors(float deltaSeconds)
        {
            if (_sceneActorRuntimes.Count == 0 || !_model.IsSkinWorkspace) return;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                bool synchronized = runtime.SystemPlayback == null && _model.SelectedWorkspaceTab.IsAnimationPlaybackSyncEnabled &&
                    _model.SelectedAnimation != null;
                runtime.Advance(deltaSeconds, synchronized ? _model.IsPlaying : !actor.IsPlaybackPaused,
                    _model.Speed, actor, synchronized ? _model.CurrentTime : null);
            }
        }

        private void ApplySceneActorPlacements()
        {
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
                runtime.ApplyPlacement(actor);
            StudioViewportView.OpenTkControl?.RequestRender();
        }

        private void RenderSceneActorMeshes(Matrix4x4 viewProjection, Matrix4x4 view, Matrix4x4 projection, Vector3 eye)
        {
            if (!_model.IsSkinWorkspace || !_model.ShowChampionMesh) return;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                if (actor.IsVisible)
                    RenderCharacterMesh(runtime.Model, viewProjection, view, projection, eye, runtime.Session.PlaybackTime);
            }
        }

        private void PrepareParticleSession(
            VfxRenderSession session,
            MapSunData sun,
            Matrix4x4 viewProjection,
            Matrix4x4 view,
            int width,
            int height,
            Vector3? flexChannels = null)
        {
            session.AlignSurfaceEffects = _model.IsSkinWorkspace;
            session.SetEffectsQuality((VfxEffectsQuality)(AppSettings?.StudioParameters?.EffectsQuality ?? 3));
            session.SetFlexChannels(flexChannels ?? (_model.IsRawSystemsMode
                ? new Vector3(_model.VfxFlex0, _model.VfxFlex1, _model.VfxFlex2) : Vector3.Zero));
            if (_model.IsRawSystemsMode && ReferenceEquals(session, _vfxRenderer)) _model.VfxFlexMask = session.FlexChannelMask;
            session.SetSun(sun);
            session.SetViewportSize(width, height);
            session.SetTerrainDepth(_frameTerrainDepth, _frameTerrainWidth, _frameTerrainHeight);
            if (session.PrepareRenderFrame(viewProjection, view, _model.PreviewViewMode, _model.EffectivePreviewWireOverlay))
                _preparedParticlePasses.Add(session);
        }

        private void PrepareSceneActorParticles(MapSunData sun, Matrix4x4 viewProjection, Matrix4x4 view, int width, int height)
        {
            if (!_model.IsSkinWorkspace) return;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                if (actor.IsVisible && runtime.ShouldRenderParticles(_model.CharacterEffectsEnabled))
                    PrepareParticleSession(runtime.Session, sun, viewProjection, view, width, height,
                        runtime.SystemPlayback?.FlexChannels ?? Vector3.Zero);
            }
        }

        /// <summary>
        /// Draws every prepared particle owner as one global pass: all colour draws land before any
        /// owner captures the frame used by distortion.
        /// </summary>
        private void RenderPreparedParticlePasses(Action renderCharacters = null, Action<Action> renderSceneDepth = null,
            bool captureSceneBeforeGround = false)
        {
            try
            {
                PreparedParticlePasses.Render(_preparedParticlePasses, _preparedParticleBatches,
                    renderCharacters, renderSceneDepth, captureSceneBeforeGround);
            }
            finally
            {
                _preparedParticlePasses.Clear();
            }
        }

        private int SceneActorParticleCount()
        {
            int count = 0;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                if (actor.IsVisible) count += runtime.LiveParticleCount;
            }
            return count;
        }

        #endregion

        #region Placement

        /// <summary>
        /// When the focused actor is re-anchored onto a MAP origin, actors placed for another stage move
        /// by the same offset so the scene layout is preserved on the new backdrop.
        /// </summary>
        private void ShiftSceneActorsWithAnchor(Vector3 delta, string sourceKey)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (tab?.Kind != StudioWorkspaceTabKind.Skin || delta == Vector3.Zero) return;
            foreach (StudioSceneActor actor in tab.Actors)
            {
                if (ReferenceEquals(actor, tab.FocusedActor) ||
                    string.Equals(actor.PlacedOnKey, sourceKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                actor.PositionX += delta.X;
                actor.PositionY += delta.Y;
                actor.PositionZ += delta.Z;
                actor.PlacedOnKey = sourceKey;
                if (_sceneActorRuntimes.TryGetValue(actor, out StudioSceneActorRuntime runtime))
                    runtime.ApplyPlacement(actor);
            }
        }

        private StudioSceneActor SceneActorForModel(SceneModel model)
        {
            if (model == null) return null;
            if (ReferenceEquals(model, _championModel)) return FocusedActor;
            foreach ((StudioSceneActor actor, StudioSceneActorRuntime runtime) in _sceneActorRuntimes)
            {
                if (ReferenceEquals(runtime.Model, model)) return actor;
            }
            return null;
        }

        private void CharacterInteraction_SelectionRequested(SceneModel model, KeyModifiers modifiers)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (tab?.Kind != StudioWorkspaceTabKind.Skin) return;
            StudioSceneActor target = SceneActorForModel(model);
            _isSynchronizingSceneActorSelection = true;
            try
            {
                bool ctrl = modifiers.HasFlag(KeyModifiers.Control);
                if (!ctrl)
                {
                    foreach (StudioSceneActor actor in tab.Actors)
                        actor.IsSelected = ReferenceEquals(actor, target);
                }
                else if (target != null)
                {
                    target.IsSelected = !target.IsSelected;
                }
                tab.SelectionAnchor = target;
            }
            finally { _isSynchronizingSceneActorSelection = false; }
            StudioSceneActor active = target?.IsSelected == true
                ? target : tab.Actors.LastOrDefault(actor => actor.IsSelected);
            if (active != null) FocusSceneActor(active, preserveSelection: true);
            RefreshCharacterInteractionTarget();
        }

        /// <summary>Stable reference bounds follow actor placement without depending on mesh loading or dimensions.</summary>
        private VfxDefinitionBounds SceneCharacterFramingBounds()
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (StudioSceneActor actor in _model.SelectedWorkspaceTab.Actors)
            {
                if (!actor.IsVisible) continue;
                VfxDefinitionBounds bounds = DefaultPreviewBounds(
                    new Vector3((float)actor.PositionX, (float)actor.PositionY, (float)actor.PositionZ),
                    (float)actor.ScaleMultiplier);
                if (!IsFiniteBounds(bounds)) continue;
                min = Vector3.Min(min, bounds.Min);
                max = Vector3.Max(max, bounds.Max);
            }
            return new VfxDefinitionBounds(min, max);
        }

        #endregion

        #region UI handlers

        internal void AddSkinToScene_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as Control)?.DataContext is StudioSkinItem skin)
                AddSkinToScene(skin);
        }

        internal void OpenSkinInNewTab_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as Control)?.DataContext is StudioSkinItem skin)
                OpenSkin(skin, ownTab: true);
        }

        internal void SceneActorsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (_isSynchronizingSceneActorSelection || _isSwitchingWorkspaceTab ||
                sender is not ListBox list || tab?.Kind != StudioWorkspaceTabKind.Skin ||
                !ReferenceEquals(list.ItemsSource, tab.Actors) ||
                e.RemovedItems.OfType<StudioSceneActor>().Any(actor => !tab.Actors.Contains(actor))) return;

            _isSynchronizingSceneActorSelection = true;
            try
            {
                foreach (StudioSceneActor actor in tab.Actors)
                    actor.IsSelected = list.SelectedItems != null && list.SelectedItems.Contains(actor);
            }
            finally { _isSynchronizingSceneActorSelection = false; }

            StudioSceneActor added = e.AddedItems.OfType<StudioSceneActor>().LastOrDefault();
            if (added != null)
                tab.SelectionAnchor = added;
            StudioSceneActor active = added ?? (list.SelectedItems != null && list.SelectedItems.Contains(FocusedActor)
                ? FocusedActor : list.SelectedItems?.OfType<StudioSceneActor>().LastOrDefault());
            if (active != null) FocusSceneActor(active, preserveSelection: true);
            RefreshCharacterInteractionTarget();
        }

        private void SynchronizeSceneActorsListSelection()
        {
            StudioWorkspaceTab tab = _model.SelectedWorkspaceTab;
            if (_isSynchronizingSceneActorSelection || StudioInspectorView.SceneActorsList == null ||
                StudioInspectorView.SceneActorsList.SelectedItems == null ||
                tab?.Kind != StudioWorkspaceTabKind.Skin ||
                !ReferenceEquals(StudioInspectorView.SceneActorsList.ItemsSource, tab.Actors)) return;

            _isSynchronizingSceneActorSelection = true;
            try
            {
                foreach (StudioSceneActor actor in tab.Actors)
                {
                    bool selected = StudioInspectorView.SceneActorsList.SelectedItems.Contains(actor);
                    if (actor.IsSelected && !selected) StudioInspectorView.SceneActorsList.SelectedItems.Add(actor);
                    else if (!actor.IsSelected && selected) StudioInspectorView.SceneActorsList.SelectedItems.Remove(actor);
                }
            }
            finally { _isSynchronizingSceneActorSelection = false; }
        }

        internal void RemoveSceneActor_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as Control)?.DataContext is StudioSceneActor actor)
                RemoveSceneActor(actor);
        }

        #endregion
    }
}
