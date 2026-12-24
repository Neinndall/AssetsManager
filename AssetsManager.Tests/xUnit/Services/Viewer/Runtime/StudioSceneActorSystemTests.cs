using System;
using System.Linq;
using System.Numerics;
using AssetsManager.Services.Viewer.Animation;
using AssetsManager.Services.Viewer.Runtime;
using AssetsManager.Services.Viewer.Vfx.Loading;
using AssetsManager.Services.Viewer.Vfx.Session;
using AssetsManager.Tests.xUnit.Services.Viewer.Vfx;
using AssetsManager.Views.Models.Viewer;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Viewer.Runtime;

public sealed class StudioSceneActorSystemTests
{
    [Fact]
    public void ExplicitSystemStaysVisibleWithoutCharacterEffectsWhilePlayingOrPaused()
    {
        using var fixture = new Fixture();
        // Skin-driven previews obey the effects switch; explicitly opened Systems retain visibility.
        Assert.False(fixture.Runtime.ShouldRenderParticles(characterEffectsEnabled: false));
        Assert.True(fixture.Runtime.ShouldRenderParticles(characterEffectsEnabled: true));
        fixture.Session.Seek(1);
        var graph = Assert.Single(fixture.Session.Graphs);
        fixture.Runtime.AdoptPlayingSystem(fixture.Playback);

        foreach (bool playing in new[] { true, false, true })
        {
            fixture.Runtime.Advance(0.1f, playing, 1f, fixture.Actor);
            Assert.True(fixture.Runtime.ShouldRenderParticles(characterEffectsEnabled: false));
            Assert.Same(graph, Assert.Single(fixture.Session.Graphs));
            Assert.True(fixture.Session.LiveParticleCount > 0);
        }

        fixture.Session.SetSystem(null);
        Assert.False(fixture.Runtime.ShouldRenderParticles(characterEffectsEnabled: false));
        Assert.False(fixture.Runtime.ShouldRenderParticles(characterEffectsEnabled: true));
    }

    [Fact]
    public void HandoverKeepsLiveGraphsParticlesAndClockPastTheOpeningIdleDuration()
    {
        using var fixture = new Fixture();
        fixture.Session.Seek(4.25);
        var graph = Assert.Single(fixture.Session.Graphs);
        Assert.True(fixture.Session.LiveParticleCount > 0);
        var particles = graph.Root.Emitters[0].Particles.Select(particle => (particle.Age, particle.Pos)).ToArray();
        fixture.Session.SetPinnedBirthChance(0.8f);
        var rig = fixture.Session.RigSettings;
        for (int focus = 0; focus < 4; focus++)
        {
            fixture.Runtime.AdoptPlayingSystem(fixture.Playback);
            fixture.Runtime.SetGameStates(Array.Empty<string>());
            fixture.Runtime.Advance(1f, false, 2f, fixture.Actor);
            Assert.Same(graph, Assert.Single(fixture.Session.Graphs));
            Assert.Equal(4.25, fixture.Session.PlaybackTime, 5);
            Assert.Equal(particles, graph.Root.Emitters[0].Particles.Select(particle => (particle.Age, particle.Pos)).ToArray());
            Assert.Equal(rig, fixture.Session.RigSettings);
            Assert.Equal(0.8f, fixture.Session.PinnedBirthChance);
            Assert.Null(fixture.Runtime.Clip);
        }
        fixture.Runtime.Advance(0.1f, true, 2f, fixture.Actor);
        Assert.Equal(4.35, fixture.Session.PlaybackTime, 4);
        Assert.Same(graph, Assert.Single(fixture.Session.Graphs));
        Assert.Equal(fixture.Playback.Duration, fixture.Runtime.LoopDuration);
    }

    [Fact]
    public void ActorsKeepTheirOwnSystemSpeedAndPauseWhenAnotherActorChanges()
    {
        using var first = new Fixture();
        using var second = new Fixture();
        first.Session.Seek(1);
        second.Session.Seek(2);
        first.Runtime.AdoptPlayingSystem(first.Playback with { Speed = 0.5f, FlexChannels = new(1, 2, 3) });
        second.Runtime.AdoptPlayingSystem(second.Playback with { Speed = 2f, FlexChannels = new(4, 5, 6) });
        first.Runtime.Advance(0.1f, true, 2f, first.Actor, transportTime: 9);
        second.Runtime.Advance(0.1f, true, 0.5f, second.Actor, transportTime: 0);
        Assert.Equal(1.05, first.Session.PlaybackTime, 4);
        Assert.Equal(2.2, second.Session.PlaybackTime, 4);
        second.Runtime.Advance(0.1f, false, 1f, second.Actor);
        first.Runtime.Advance(0.1f, true, 1f, first.Actor);
        Assert.Equal(1.1, first.Session.PlaybackTime, 4);
        Assert.Equal(2.2, second.Session.PlaybackTime, 4);
        Assert.Equal(new Vector3(1, 2, 3), first.Runtime.SystemPlayback.FlexChannels);
        Assert.Equal(new Vector3(4, 5, 6), second.Runtime.SystemPlayback.FlexChannels);
    }

    [Fact]
    public void InspectorResumeRequiresTheSameSystemDefinitionAndLiveSession()
    {
        using var fixture = new Fixture();
        using var other = new Fixture();
        fixture.Runtime.AdoptPlayingSystem(fixture.Playback);
        Assert.True(fixture.Runtime.CanResumeSystem(fixture.Definition.PathHash, fixture.Definition, fixture.Session));
        Assert.False(fixture.Runtime.CanResumeSystem(999, fixture.Definition, fixture.Session));
        Assert.False(fixture.Runtime.CanResumeSystem(fixture.Definition.PathHash, other.Definition, fixture.Session));
        Assert.False(fixture.Runtime.CanResumeSystem(fixture.Definition.PathHash, fixture.Definition, other.Session));
        fixture.Session.SetSystem(null);
        Assert.False(fixture.Runtime.CanResumeSystem(fixture.Definition.PathHash, fixture.Definition, fixture.Session));
    }

    [Fact]
    public void SystemKeepsItsCustomLoopAndDoesNotFallBackToIdleWhenItEnds()
    {
        using var fixture = new Fixture();
        fixture.Session.Seek(1.95);
        var graph = Assert.Single(fixture.Session.Graphs);
        fixture.Runtime.AdoptPlayingSystem(fixture.Playback with { Looping = true, LoopStart = 1, LoopEnd = 2 });
        fixture.Runtime.Advance(0.1f, true, 1f, fixture.Actor);
        Assert.Equal(1, fixture.Session.PlaybackTime, 4);
        Assert.Same(graph, Assert.Single(fixture.Session.Graphs));

        fixture.Session.Seek(1.95);
        fixture.Runtime.AdoptPlayingSystem(fixture.Playback with { Duration = 2 });
        fixture.Runtime.Advance(0.1f, true, 1f, fixture.Actor);
        Assert.True(fixture.Actor.IsPlaybackPaused);
        Assert.NotNull(fixture.Runtime.SystemPlayback);
        Assert.Same(graph, Assert.Single(fixture.Session.Graphs));
        Assert.Null(fixture.Runtime.Clip);
    }

    [Fact]
    public void AdoptPlayingClipRebindsBoneSamplerWithoutReplayingOrClearingCheckpoints()
    {
        using var fixture = new Fixture();
        var systems = new System.Collections.Generic.Dictionary<uint, VfxSystemDefinition>
        {
            [fixture.Definition.PathHash] = fixture.Definition
        };
        var resourceMap = new System.Collections.Generic.Dictionary<uint, uint>
        {
            [0x1234u] = fixture.Definition.PathHash
        };
        var idleEffects = new[]
        {
            new VfxIdleEffectDefinition(0x1234u, "Idle", "Hand", 0xABCDu, null, 0u, Vector3.Zero)
        };
        fixture.Session.SetBoneTransformSampler((time, name, hash) =>
            Matrix4x4.CreateTranslation(100f, 50f, 25f));
        Assert.True(fixture.Session.SetAnimationSession(
            composition: null,
            idleEffects: idleEffects,
            systems: systems,
            resourceMap: resourceMap,
            searchDirectory: null,
            seed: 123,
            animationDuration: 3d));
        fixture.Session.Seek(1.5);
        var graph = Assert.Single(fixture.Session.Graphs);
        var particlesBeforeHandover = graph.Root.Emitters[0].Particles
            .Select(particle => (particle.Age, particle.Pos))
            .ToArray();
        Assert.NotEmpty(particlesBeforeHandover);
        Assert.Contains(particlesBeforeHandover, p => p.Pos.X > 99f);

        var clip = new AnimationClipCatalogItem("Idle1", "Idle1", null, 3f, null, null, null, null, 0, false, null);
        fixture.Runtime.AdoptPlayingClip(clip);

        // Handover must keep the already-simulated particles anchored where they were born
        // instead of replaying from t = 0 with a fresh delegate.
        var particlesAfterHandover = graph.Root.Emitters[0].Particles
            .Select(particle => (particle.Age, particle.Pos))
            .ToArray();
        Assert.Equal(particlesBeforeHandover, particlesAfterHandover);

        // Promoting back to focused clears the background runtime closure without replaying.
        fixture.Session.SetBoneTransformSampler(null, replay: false);
        Assert.Equal(particlesBeforeHandover, graph.Root.Emitters[0].Particles
            .Select(particle => (particle.Age, particle.Pos))
            .ToArray());
    }

    [Fact]
    public void LoopingClipKeepsIdleEffectsContinuousWhileRestartingClipCues()
    {
        using var fixture = new Fixture();
        var idleEmitter = VfxBeamSupportTests.Definition() with
        {
            Name = "IdleWings",
            Rate = VfxCurveF.Const(20),
            ParticleLifetime = VfxCurveF.Const(5),
            EmitterLifetime = null,
            TexturePath = null,
            PrimitiveKind = VfxPrimitiveKind.CameraQuad,
            Beam = null
        };
        var cueEmitter = VfxBeamSupportTests.Definition() with
        {
            Name = "ClipBurst",
            Rate = VfxCurveF.Const(20),
            ParticleLifetime = VfxCurveF.Const(2),
            EmitterLifetime = 0.5f,
            TexturePath = null,
            PrimitiveKind = VfxPrimitiveKind.CameraQuad,
            Beam = null
        };
        var idleSystem = new VfxSystemDefinition(101u, "Lux_Skin07_I_wings", "Effects/LuxFireWings", new[] { idleEmitter });
        var cueSystem = new VfxSystemDefinition(102u, "Idle3Burst", "Effects/Idle3Burst", new[] { cueEmitter });
        var systems = new System.Collections.Generic.Dictionary<uint, VfxSystemDefinition>
        {
            [idleSystem.PathHash] = idleSystem,
            [cueSystem.PathHash] = cueSystem
        };
        var resourceMap = new System.Collections.Generic.Dictionary<uint, uint>
        {
            [0x1001u] = idleSystem.PathHash,
            [0x1002u] = cueSystem.PathHash
        };
        var idleEffects = new[]
        {
            new VfxIdleEffectDefinition(0x1001u, "Lux_Skin07_I_wings", "Chest", 0xABCDu, null, 0u, Vector3.Zero)
        };
        var composition = new VfxAbilityComposition(
            SequencePathHash: 0x10A5E8B0u,
            SequenceClassHash: 0u,
            StartFrame: 0f,
            EndFrame: 90f,
            TickDuration: 1f / 30f,
            Events: new[]
            {
                new VfxCompositionEvent(
                    new VfxParticleEventDefinition(
                        EventHash: 0x99u,
                        NameHash: 0u,
                        StartFrame: 0f,
                        EndFrame: 30f,
                        EffectKey: 0x1002u,
                        EnemyEffectKey: 0u,
                        EffectName: "Idle3Burst",
                        IsLoop: false,
                        IsKillEvent: false,
                        IsDetachable: false,
                        IsSelfOnly: false,
                        FireIfAnimationEndsEarly: false,
                        SkipIfPastEndFrame: false,
                        ScalePlaySpeedWithAnimation: false,
                        Scale: 1f,
                        Attachments: Array.Empty<VfxParticleEventAttachment>()),
                    ResolvedSystemHash: cueSystem.PathHash,
                    System: cueSystem,
                    UsesEnemyEffect: false)
            },
            ClipName: "Idle3");

        Assert.True(fixture.Session.SetAnimationSession(
            composition: composition,
            idleEffects: idleEffects,
            systems: systems,
            resourceMap: resourceMap,
            searchDirectory: null,
            seed: 1337,
            animationDuration: 3d));

        var clip = new AnimationClipCatalogItem("Idle3", "Idle3", null, 3f, null, null, composition, null, 0, false, null);
        fixture.Runtime.AdoptPlayingClip(clip);

        // Advance near the end of pass 1 (2.95s), then cross the 3.0s loop boundary.
        fixture.Session.Seek(2.95);
        var idleGraph = fixture.Session.Graphs[0];
        var cueGraph = fixture.Session.Graphs[1];
        float idleTimeBeforeWrap = idleGraph.Root.Emitters[0].RenderTime;
        int idleParticlesBeforeWrap = idleGraph.Root.LiveParticleCount;
        Assert.True(idleTimeBeforeWrap >= 2.9f);
        Assert.True(idleParticlesBeforeWrap > 10);

        fixture.Runtime.Advance(0.1f, playing: true, speed: 1f, fixture.Actor);

        // Clip clock wrapped back to 0 and cue restarted, while idle wings stayed live and continuous.
        Assert.Equal(0d, fixture.Session.PlaybackTime, 4);
        Assert.True(
            idleGraph.Root.Emitters[0].RenderTime >= idleTimeBeforeWrap,
            $"Idle effect reset across clip loop: before={idleTimeBeforeWrap:F3}s, after={idleGraph.Root.Emitters[0].RenderTime:F3}s");
        Assert.True(
            idleGraph.Root.LiveParticleCount >= idleParticlesBeforeWrap,
            $"Idle particles were wiped on clip loop: before={idleParticlesBeforeWrap}, after={idleGraph.Root.LiveParticleCount}");
        Assert.Equal(0f, cueGraph.Root.Emitters[0].RenderTime, 4);

        // Non-zero loop start advances only restarted clip cues while keeping idle graphs continuous.
        float idleTimeBeforePartialLoop = idleGraph.Root.Emitters[0].RenderTime;
        fixture.Session.LoopTo(0.5d);
        Assert.Equal(0.5d, fixture.Session.PlaybackTime, 4);
        Assert.Equal(idleTimeBeforePartialLoop, idleGraph.Root.Emitters[0].RenderTime, 4);
        Assert.True(cueGraph.Root.Emitters[0].RenderTime >= 0.45f);

        // Explicit manual Seek still resets everything deterministically.
        fixture.Session.Seek(0d);
        Assert.Equal(0f, idleGraph.Root.Emitters[0].RenderTime, 4);
        Assert.Equal(0f, cueGraph.Root.Emitters[0].RenderTime, 4);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly VfxLoadingService _loading = new();
        internal readonly VfxSystemDefinition Definition;
        internal readonly VfxRenderSession Session;
        internal readonly StudioSceneActorRuntime Runtime;
        internal readonly StudioSceneActor Actor = new(new StudioSkinItem { OwnerName = "Evelynn", SkinIndex = 24 });
        internal readonly StudioSystemPlayback Playback;

        internal Fixture()
        {
            var emitter = VfxBeamSupportTests.Definition() with
            {
                Rate = VfxCurveF.Const(20), ParticleLifetime = VfxCurveF.Const(10), EmitterLifetime = 10,
                TexturePath = null, PrimitiveKind = VfxPrimitiveKind.CameraQuad, Beam = null
            };
            Definition = new(1, "Standalone", "Effects/Standalone", new[] { emitter });
            Session = new(loadingService: _loading);
            Session.SetSystem(new VfxSystemModel
            {
                Name = Definition.Name, Definition = Definition, TotalDuration = 20, PlaybackSeed = 123
            });
            Runtime = new(_loading, new VfxLoadingService.Bundle(), null, new SceneModel(), null,
                new AnimationService(), Session, null, null);
            Playback = new(Definition.PathHash, Session.RigDuration, 1, false, 0, Session.RigDuration,
                Vector3.Zero, Array.Empty<int>(), Array.Empty<int>());
        }

        public void Dispose()
        {
            Runtime.ReleaseCpuState();
            Session.Dispose();
            _loading.Dispose();
        }
    }
}
