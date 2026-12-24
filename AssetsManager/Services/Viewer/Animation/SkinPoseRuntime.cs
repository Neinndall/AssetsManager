using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Services.Viewer.Animation;

/// <summary>Pose dynamics shared by mesh skinning and VFX. Clip sampling is independent of draw order.</summary>
internal sealed class SkinPoseRuntime
{
    internal const double DefaultInteractiveBakeBudgetMs = 4d;
    private const double SharedInteractiveBakeWindowMs = 16d;

    [ThreadStatic] private static long _sharedBakeWindowStart;
    [ThreadStatic] private static double _sharedBakeSpentMs;

    internal static void ResetInteractiveBakeBudget()
    {
        _sharedBakeWindowStart = 0L;
        _sharedBakeSpentMs = 0d;
    }

    private readonly record struct BlendMoment(double At, float Target, float Duration);
    private readonly record struct CompactJointPose(Vector3 Position, Quaternion Rotation, bool Active);

    private sealed class CompactChainTake
    {
        internal int Frames { get; }
        internal float Duration { get; }
        internal object Key { get; }
        internal CompactJointPose[] Poses { get; }

        internal CompactChainTake(int frames, float duration, object key, CompactJointPose[] poses)
        {
            Frames = frames;
            Duration = duration;
            Key = key;
            Poses = poses;
        }
    }

    private sealed class ChainBakeJob
    {
        internal int Frames { get; }
        internal float Duration { get; }
        internal float Dt { get; }
        internal object Key { get; }
        internal int TotalSteps { get; }
        internal int CurrentStep { get; set; }
        internal CompactJointPose[] Poses { get; }
        internal SkinSpringRuntime[] Springs { get; }
        internal SkinDynamicsChainRuntime[] Chains { get; }
        internal bool[] ChainIdle { get; }
        internal Matrix4x4[] Locals { get; }
        internal Matrix4x4[] World { get; }
        internal bool[] WrittenSlots { get; }

        internal ChainBakeJob(
            int frames,
            float duration,
            object key,
            int jointCount,
            int chainSlotCount,
            SkinSpringRuntime[] springs,
            SkinDynamicsChainRuntime[] chains)
        {
            Frames = frames;
            Duration = duration;
            Dt = duration / frames;
            Key = key;
            TotalSteps = frames * 3;
            Poses = new CompactJointPose[frames * chainSlotCount];
            Springs = springs;
            Chains = chains;
            ChainIdle = new bool[chains.Length];
            Locals = new Matrix4x4[jointCount];
            World = new Matrix4x4[jointCount];
            WrittenSlots = new bool[jointCount];
        }
    }

    private readonly SkinPoseDefinition _definition;
    private readonly int[] _parents;
    private readonly int[] _order;
    private readonly Func<uint, int> _joint;
    private readonly Vector3[] _bindLocalTranslations;
    private readonly Matrix4x4[] _bindWorldTransforms;
    private readonly SkinSpringRuntime[] _springs;
    private readonly SkinConformRuntime[] _conforms;
    private readonly SkinDynamicsChainRuntime[] _chains;
    private readonly bool[] _chainIdle;
    private readonly int[] _conformSlots;
    private readonly int[] _chainSlots;
    private readonly Matrix4x4[] _world;
    private readonly bool[] _chainWrittenSlots;
    private readonly Dictionary<AnimationLockOrientationCue, Quaternion> _locks = new();

    private AnimationLockOrientationCue[] _lockCues = Array.Empty<AnimationLockOrientationCue>();
    private AnimationConformToPathCue[] _conformCues = Array.Empty<AnimationConformToPathCue>();
    private AnimationSpringCue[] _springCues = Array.Empty<AnimationSpringCue>();
    private BlendMoment[] _orientationMomentsDefaultOn = Array.Empty<BlendMoment>();
    private BlendMoment[] _orientationMomentsDefaultOff = Array.Empty<BlendMoment>();
    private BlendMoment[] _chainMomentsDefaultOn = Array.Empty<BlendMoment>();
    private BlendMoment[] _chainMomentsDefaultOff = Array.Empty<BlendMoment>();
    private IReadOnlyList<AnimationMaskDefinition> _masks = Array.Empty<AnimationMaskDefinition>();

    private Matrix4x4 _root = Matrix4x4.Identity;
    private Matrix4x4 _previousRoot = Matrix4x4.Identity;
    private bool _hasRoot;
    private bool _live;
    private bool _chainLiveSettled;
    private float _chainLiveAccumulator;
    private float _lastTime = float.NaN;
    private float _previousLiveTime = float.NaN;
    private float _pendingStep;

    private Matrix4x4[] _liveConform;
    private Matrix4x4[] _previousLiveConform;
    private Matrix4x4[] _conformComposeLocals;
    private readonly Action _conformComposeAction;
    private CompactJointPose[] _liveChainPoses;
    private CompactJointPose[] _staticBindChainPoses;
    private Matrix4x4 _staticBindRoot = Matrix4x4.Identity;
    private float _staticBindTime = float.NaN;
    private Matrix4x4[] _chainScratchLocals;

    private Matrix4x4[][] _take;
    private float _takeDuration;
    private object _takeKey;

    private CompactChainTake _chainTake;
    private ChainBakeJob _pendingChainBake;
    internal bool IsChainBakeInProgress { get; private set; }

    internal SkinPoseRuntime(
        SkinPoseDefinition definition,
        int[] parents,
        int[] order,
        Func<uint, int> joint,
        Vector3[] bindLocalTranslations = null,
        Matrix4x4[] bindWorldTransforms = null)
    {
        _definition = definition;
        _parents = parents;
        _order = order;
        _joint = joint;
        _bindLocalTranslations = bindLocalTranslations;
        _bindWorldTransforms = bindWorldTransforms;
        _springs = definition.Springs.Select(model => new SkinSpringRuntime(model)).ToArray();
        _conforms = definition.Conforms.Select(model => new SkinConformRuntime(model, parents, joint)).ToArray();
        _chains = definition.Chains
            .Select(model => new SkinDynamicsChainRuntime(model, parents, joint, bindLocalTranslations, bindWorldTransforms))
            .Where(chain => chain.HasSimulatedNodes)
            .ToArray();
        _chainIdle = new bool[_chains.Length];
        _conformSlots = _conforms.SelectMany(conform => conform.AffectedSlots).Distinct().ToArray();
        _chainSlots = _chains.SelectMany(chain => chain.AffectedSlots).Distinct().OrderBy(slot => slot).ToArray();
        _world = new Matrix4x4[parents.Length];
        _chainWrittenSlots = new bool[parents.Length];
        _conformComposeAction = () => Compose(_conformComposeLocals, _world, _root);
    }

    internal void SetCues(IReadOnlyList<AnimationClipTimedCue> cues, IReadOnlyList<AnimationMaskDefinition> masks)
    {
        IReadOnlyList<AnimationClipTimedCue> source = cues ?? Array.Empty<AnimationClipTimedCue>();
        _lockCues = source.OfType<AnimationLockOrientationCue>().ToArray();
        _conformCues = source.OfType<AnimationConformToPathCue>().ToArray();
        _springCues = source.OfType<AnimationSpringCue>().ToArray();
        var chainBlendCues = source.OfType<AnimationDynamicsChainBlendCue>().ToArray();

        AnimationOrientationCue[] orientationCues = source.OfType<AnimationOrientationCue>()
            .Where(cue => cue.BlendFromSeconds.HasValue)
            .ToArray();
        _orientationMomentsDefaultOn = BuildOrientationMoments(orientationCues, defaultOn: true);
        _orientationMomentsDefaultOff = BuildOrientationMoments(orientationCues, defaultOn: false);
        _chainMomentsDefaultOn = BuildChainMoments(chainBlendCues, defaultOn: true);
        _chainMomentsDefaultOff = BuildChainMoments(chainBlendCues, defaultOn: false);

        _masks = masks ?? Array.Empty<AnimationMaskDefinition>();
        _take = null;
        _chainTake = null;
        _pendingChainBake = null;
        IsChainBakeInProgress = false;
        ResetLive();
    }

    internal void Advance(float time, Matrix4x4 root, float dt, float duration = 0f)
    {
        if (!Matrix4x4.Decompose(root, out Vector3 scale, out _, out Vector3 position) ||
            !SkinPoseReader.IsFinite(scale) || !SkinPoseReader.IsFinite(position)) root = Matrix4x4.Identity;
        bool wrappedForward = float.IsFinite(_lastTime) &&
            duration > 0.25f &&
            time < _lastTime &&
            _lastTime >= duration - 0.25f &&
            time <= 0.25f &&
            (duration - _lastTime) + time <= 0.25f;
        bool seek = float.IsFinite(_lastTime) && !wrappedForward && (time < _lastTime || time - _lastTime > 0.25f);
        if (seek) ResetLive();
        _previousLiveTime = float.IsFinite(_lastTime) ? _lastTime : time;
        _lastTime = time;
        if (!_live && _hasRoot && root != _root)
        {
            _live = true;
            _pendingChainBake = null;
            IsChainBakeInProgress = false;
        }
        _previousRoot = _hasRoot ? _root : root;
        _root = root;
        _hasRoot = true;
        for (int i = 0; i < _lockCues.Length; i++)
        {
            AnimationLockOrientationCue cue = _lockCues[i];
            if (AnimationPoseCues.Active(cue, time) && !_locks.ContainsKey(cue))
            {
                Matrix4x4.Decompose(_previousRoot, out _, out Quaternion captured, out _);
                _locks[cue] = captured;
            }
        }
        _pendingStep = _live && float.IsFinite(dt) ? Math.Clamp(dt, 0f, 1f / 15f) : 0f;

        if (_pendingStep > 0f)
        {
            // Bound integration at 60 Hz while distributing the unit's movement across substeps.
            int count = Math.Max(1, (int)MathF.Ceiling(_pendingStep * 60f));
            Matrix4x4.Decompose(_previousRoot, out Vector3 beforeScale, out Quaternion beforeRotation, out Vector3 beforePosition);
            Matrix4x4.Decompose(root, out Vector3 nextScale, out Quaternion nextRotation, out Vector3 nextPosition);
            for (int step = 1; step <= count; step++)
            {
                float t = (float)step / count;
                Matrix4x4 moved = Matrix4x4.CreateScale(Vector3.Lerp(beforeScale, nextScale, t)) *
                    Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(beforeRotation, nextRotation, t)) *
                    Matrix4x4.CreateTranslation(Vector3.Lerp(beforePosition, nextPosition, t));
                foreach (SkinSpringRuntime spring in _springs) spring.Step(moved, _pendingStep / count);
            }
        }
        else if (!_live)
        {
            // Two frames of warm-up precede the first movement, as in the game reader.
            foreach (SkinSpringRuntime spring in _springs) spring.Step(root, 1f / 60f);
        }
    }

    internal void ResetLive()
    {
        foreach (SkinSpringRuntime spring in _springs) spring.Reset();
        foreach (SkinConformRuntime conform in _conforms) conform.Reset();
        foreach (SkinDynamicsChainRuntime chain in _chains) chain.Reset();
        Array.Clear(_chainIdle);
        _locks.Clear();
        _live = false;
        _chainLiveSettled = false;
        _chainLiveAccumulator = 0f;
        _liveConform = null;
        _previousLiveConform = null;
        _liveChainPoses = null;
        _staticBindChainPoses = null;
        _staticBindTime = float.NaN;
        _pendingStep = 0f;
        _hasRoot = false;
        _lastTime = float.NaN;
        _previousLiveTime = float.NaN;
    }

    internal void ApplyConforms(float time, float duration, object clipKey, Matrix4x4[] locals,
        Action<float, Matrix4x4[]> sampleBase)
    {
        if (_conforms.Length == 0) return;
        if (_live)
        {
            if (_pendingStep > 0f)
            {
                if (_liveConform != null)
                {
                    _previousLiveConform ??= new Matrix4x4[_liveConform.Length];
                    _liveConform.CopyTo(_previousLiveConform, 0);
                }
                _conformComposeLocals = locals;
                _conformComposeAction();
                float before = Math.Max(time - _pendingStep, 0f);
                for (int i = 0; i < _conforms.Length; i++)
                {
                    CrossMask(_conforms[i], before, time);
                    _conforms[i].Step(locals, _world, _parents, _root, _pendingStep, MaskWeight, _conformComposeAction);
                }
                _liveConform ??= new Matrix4x4[locals.Length];
                locals.CopyTo(_liveConform, 0);
            }
            else if (_liveConform != null) CopyRotations(_liveConform, locals);
            return;
        }

        if (_take == null || !ReferenceEquals(clipKey, _takeKey) || duration != _takeDuration)
            Bake(duration, clipKey, sampleBase);
        if (_take is not { Length: > 0 }) return;
        float frame = AnimationService.FoldAnimationTime(time, duration) / duration * _take.Length;
        int at = Math.Min((int)frame, _take.Length - 1), next = (at + 1) % _take.Length;
        float blend = frame - at;
        foreach (int slot in _conformSlots)
        {
            if (!Matrix4x4.Decompose(locals[slot], out Vector3 scale, out _, out Vector3 position) ||
                !Matrix4x4.Decompose(_take[at][slot], out _, out Quaternion a, out _) ||
                !Matrix4x4.Decompose(_take[next][slot], out _, out Quaternion b, out _)) continue;
            locals[slot] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(a, b, blend)) *
                Matrix4x4.CreateTranslation(position);
        }
    }

    private void Bake(float duration, object key, Action<float, Matrix4x4[]> sampleBase)
    {
        _takeDuration = duration;
        _takeKey = key;
        if (!(duration > 0f) || !float.IsFinite(duration)) { _take = Array.Empty<Matrix4x4[]>(); return; }
        // At most 16 MiB of matrices per actor. Long clips lower the bake rate rather than grow without bound.
        int frames = Math.Clamp((int)Math.Min(Math.Ceiling(duration * 60d), int.MaxValue), 1,
            Math.Max(1, Math.Min(4096, 262144 / Math.Max(1, _parents.Length))));
        float dt = duration / frames;
        _take = new Matrix4x4[frames][];
        var locals = new Matrix4x4[_parents.Length];
        var world = new Matrix4x4[_parents.Length];
        Action compose = () => Compose(locals, world, Matrix4x4.Identity);
        foreach (SkinConformRuntime conform in _conforms) conform.Reset();
        for (int pass = 0; pass < 3; pass++)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                float time = frame * dt;
                sampleBase(time, locals);
                compose();
                foreach (SkinConformRuntime conform in _conforms)
                {
                    CrossMask(conform, frame == 0 ? -1f : (frame - 1) * dt, time);
                    conform.Step(locals, world, _parents, Matrix4x4.Identity, dt, MaskWeight, compose);
                }
                if (pass == 2) _take[frame] = (Matrix4x4[])locals.Clone();
            }
            foreach (SkinConformRuntime conform in _conforms) conform.BlendMask(conform.Definition.Mask, 0f);
        }
    }

    private void CrossMask(SkinConformRuntime conform, float before, float time)
    {
        for (int i = 0; i < _conformCues.Length; i++)
        {
            AnimationConformToPathCue cue = _conformCues[i];
            if (cue.AtSeconds > before && cue.AtSeconds <= time) conform.BlendMask(cue.MaskHash, cue.BlendInSeconds);
            if (cue.UntilSeconds is { } end && end > before && end <= time)
                conform.BlendMask(conform.Definition.Mask, cue.BlendOutSeconds);
        }
    }

    private float MaskWeight(uint hash, int slot)
    {
        for (int i = 0; i < _masks.Count; i++)
        {
            AnimationMaskDefinition mask = _masks[i];
            if (mask.Hash != hash) continue;
            return slot < mask.Weights.Count && float.IsFinite(mask.Weights[slot])
                ? Math.Clamp(mask.Weights[slot], 0f, 1f) : 0f;
        }
        return 1f;
    }

    private void CopyRotations(Matrix4x4[] from, Matrix4x4[] into)
    {
        for (int i = 0; i < _conformSlots.Length; i++)
        {
            int slot = _conformSlots[i];
            if (!Matrix4x4.Decompose(into[slot], out Vector3 scale, out _, out Vector3 position) ||
                !Matrix4x4.Decompose(from[slot], out _, out Quaternion rotation, out _)) continue;
            into[slot] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        }
    }

    private void ApplyLiveConformSubstep(Matrix4x4[] into, float share)
    {
        if (_conforms.Length == 0 || _liveConform == null) return;
        if (_previousLiveConform == null)
        {
            CopyRotations(_liveConform, into);
            return;
        }
        for (int i = 0; i < _conformSlots.Length; i++)
        {
            int slot = _conformSlots[i];
            if (!Matrix4x4.Decompose(into[slot], out Vector3 scale, out _, out Vector3 position) ||
                !Matrix4x4.Decompose(_previousLiveConform[slot], out _, out Quaternion beforeRot, out _) ||
                !Matrix4x4.Decompose(_liveConform[slot], out _, out Quaternion nextRot, out _)) continue;
            Quaternion blended = Quaternion.Slerp(beforeRot, nextRot, share);
            into[slot] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(blended) * Matrix4x4.CreateTranslation(position);
        }
    }

    internal void ApplyLocks(float time, Matrix4x4[] locals)
    {
        if (!_live || _lockCues.Length == 0) return;
        Matrix4x4.Decompose(_root, out _, out Quaternion facing, out _);
        for (int i = 0; i < _lockCues.Length; i++)
        {
            AnimationLockOrientationCue cue = _lockCues[i];
            int slot = _joint(cue.JointHash);
            if (slot < 0) continue;
            bool active = AnimationPoseCues.Active(cue, time);
            if (!_locks.TryGetValue(cue, out Quaternion held)) continue;
            float weight = active ? 1f : cue.UntilSeconds is { } end && cue.BlendOutSeconds > 0f
                ? Math.Clamp(1f - ((time - (float)end) / cue.BlendOutSeconds), 0f, 1f) : 0f;
            if (weight <= 0f) continue;
            if (!Matrix4x4.Decompose(locals[slot], out Vector3 scale, out Quaternion rotation, out Vector3 position)) continue;
            Quaternion delta = Quaternion.Slerp(Quaternion.Identity, Quaternion.Inverse(facing) * held, weight);
            rotation = Quaternion.Normalize(delta * rotation);
            locals[slot] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        }
    }

    internal void ApplyPost(
        float time,
        Matrix4x4[] locals,
        Matrix4x4[] worlds,
        float duration = 0f,
        object clipKey = null,
        Action<float, Matrix4x4[]> sampleBase = null,
        double? bakeBudgetMs = null,
        Action<float, Matrix4x4[]> applyJointSnaps = null)
    {
        float stepDt = _pendingStep;
        // Sampling must reuse this frame's conform result even without post modifiers.
        _pendingStep = 0f;

        ApplySpringsAndOrientations(time, locals, _world, _root, _springs);
        if (_chains.Length > 0)
            ApplyChains(time, duration, clipKey, locals, sampleBase, applyJointSnaps, stepDt, bakeBudgetMs);
        Compose(locals, worlds, Matrix4x4.Identity);
    }

    private void ApplySpringsAndOrientations(
        float time,
        Matrix4x4[] locals,
        Matrix4x4[] world,
        Matrix4x4 root,
        SkinSpringRuntime[] springs)
    {
        if (springs.Length == 0 && _definition.Orientations.Count == 0) return;
        Compose(locals, world, root);
        for (int i = 0; i < springs.Length; i++)
        {
            SkinSpringRuntime spring = springs[i];
            int slot = _joint(spring.Definition.Joint);
            if (slot < 0) continue;
            float weight = SpringWeight(time, spring.Definition);
            locals[slot] = spring.Apply(locals[slot], _parents[slot] < 0 ? root : world[_parents[slot]], weight);
            Compose(locals, world, root);
        }
        for (int i = 0; i < _definition.Orientations.Count; i++)
        {
            SkinOrientationDefinition orientation = _definition.Orientations[i];
            // Dynamic logic drivers need a live unit. Preserve the clip until their source can be evaluated.
            if (orientation.ConstantSource is not { } source) continue;
            float weight = EvaluateMoments(
                orientation.DefaultOn ? _orientationMomentsDefaultOn : _orientationMomentsDefaultOff,
                time,
                orientation.DefaultOn);
            if (weight <= 0f) continue;
            for (int j = 0; j < orientation.Joints.Count; j++)
            {
                int slot = _joint(orientation.Joints[j]);
                if (slot < 0) continue;
                Vector3 direction = source - (orientation.OrientationType == 1 ? world[slot].Translation : Vector3.Zero);
                if (direction.LengthSquared() <= 1e-12f) continue;
                Matrix4x4.Decompose(_parents[slot] < 0 ? root : world[_parents[slot]], out _, out Quaternion parent, out _);
                if (!Matrix4x4.Decompose(locals[slot], out Vector3 scale, out Quaternion rotation, out Vector3 position)) continue;
                Quaternion aimed = SkinOrientationSolver.Aim(orientation, direction);
                rotation = Quaternion.Slerp(rotation, Quaternion.Normalize(Quaternion.Inverse(parent) * aimed), weight);
                locals[slot] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
                Compose(locals, world, root);
            }
        }
    }

    private float SpringWeight(float time, SkinSpringDefinition spring)
    {
        float weight = spring.DefaultOn ? 1f : 0f;
        for (int i = 0; i < _springCues.Length; i++)
        {
            AnimationSpringCue cue = _springCues[i];
            if (AnimationPoseCues.Active(cue, time) &&
                (cue.SpringHash == 0 || cue.SpringHash == spring.Name))
            {
                weight = spring.DefaultOn ? 0f : 1f;
            }
        }
        return weight;
    }

    private bool HasAnyPotentiallyActiveChain()
    {
        if (_chainMomentsDefaultOn.Length > 0) return true;
        for (int i = 0; i < _chains.Length; i++)
        {
            if (_chains[i].Definition.DefaultOn && _chains[i].Definition.GlobalEnvelope > 1e-6f)
                return true;
        }
        return false;
    }

    private void ApplyChains(
        float time,
        float duration,
        object clipKey,
        Matrix4x4[] locals,
        Action<float, Matrix4x4[]> sampleBase,
        Action<float, Matrix4x4[]> applyJointSnaps,
        float stepDt,
        double? bakeBudgetMs)
    {
        if (!HasAnyPotentiallyActiveChain())
            return;

        if (_live)
        {
            ApplyChainsLive(time, duration, locals, sampleBase, applyJointSnaps, stepDt);
            return;
        }

        if (duration > 0f && float.IsFinite(duration) && sampleBase != null)
        {
            ApplyChainsBaked(time, duration, clipKey, locals, sampleBase, applyJointSnaps, bakeBudgetMs);
            return;
        }

        ApplyChainsStatic(time, locals);
    }

    private void ApplyChainsLive(
        float time,
        float duration,
        Matrix4x4[] locals,
        Action<float, Matrix4x4[]> sampleBase,
        Action<float, Matrix4x4[]> applyJointSnaps,
        float stepDt)
    {
        const float fixedDt = 1f / 60f;
        _chainScratchLocals ??= new Matrix4x4[locals.Length];
        _liveChainPoses ??= new CompactJointPose[_chainSlots.Length];

        if (!_chainLiveSettled)
        {
            for (int i = 0; i < _chains.Length; i++) _chains[i].Reset();
            Array.Clear(_chainIdle);
            for (int step = 0; step < 60; step++)
            {
                locals.CopyTo(_chainScratchLocals, 0);
                StepChainsOnce(time, _chainScratchLocals, _world, _root, fixedDt, _chains, _chainIdle, _chainWrittenSlots);
            }
            CaptureCompactPoses(_chainScratchLocals, _chainWrittenSlots, _liveChainPoses, 0);
            ApplyCompactPoses(_liveChainPoses, 0, locals);
            _chainLiveSettled = true;
            _chainLiveAccumulator = 0f;
            return;
        }

        if (stepDt > 0f)
        {
            // Accumulate to fixed 60 Hz steps so per-step damping stays identical across
            // 60 Hz, 144 Hz, and 165 Hz displays without over-damping at high refresh rates.
            _chainLiveAccumulator = Math.Min(_chainLiveAccumulator + stepDt, 1f / 15f);
            int count = (int)MathF.Floor(_chainLiveAccumulator * 60f + 1e-6f);
            if (count > 0)
            {
                _chainLiveAccumulator = Math.Max(0f, _chainLiveAccumulator - count * fixedDt);
                Matrix4x4.Decompose(_previousRoot, out Vector3 beforeScale, out Quaternion beforeRot, out Vector3 beforePos);
                Matrix4x4.Decompose(_root, out Vector3 nextScale, out Quaternion nextRot, out Vector3 nextPos);
                float startTime = float.IsFinite(_previousLiveTime) ? _previousLiveTime : time;
                bool useInterpolatedBase = sampleBase != null && duration > 0f && float.IsFinite(duration) && count > 1;

                for (int step = 1; step <= count; step++)
                {
                    float share = (float)step / count;
                    Matrix4x4 moved = Matrix4x4.CreateScale(Vector3.Lerp(beforeScale, nextScale, share)) *
                        Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(beforeRot, nextRot, share)) *
                        Matrix4x4.CreateTranslation(Vector3.Lerp(beforePos, nextPos, share));
                    float subTime = useInterpolatedBase
                        ? InterpolateClipTime(startTime, time, duration, share)
                        : time;
                    if (useInterpolatedBase)
                    {
                        sampleBase(subTime, _chainScratchLocals);
                        ApplyLocks(subTime, _chainScratchLocals);
                        ApplyLiveConformSubstep(_chainScratchLocals, share);
                        applyJointSnaps?.Invoke(subTime, _chainScratchLocals);
                        ApplySpringsAndOrientations(subTime, _chainScratchLocals, _world, moved, _springs);
                    }
                    else
                    {
                        locals.CopyTo(_chainScratchLocals, 0);
                    }
                    StepChainsOnce(subTime, _chainScratchLocals, _world, moved, fixedDt, _chains, _chainIdle, _chainWrittenSlots);
                }

                CaptureCompactPoses(_chainScratchLocals, _chainWrittenSlots, _liveChainPoses, 0);
                ApplyCompactPoses(_liveChainPoses, 0, locals);
                return;
            }
        }

        ApplyCompactPoses(_liveChainPoses, 0, locals);
    }

    private void ApplyChainsBaked(
        float time,
        float duration,
        object clipKey,
        Matrix4x4[] locals,
        Action<float, Matrix4x4[]> sampleBase,
        Action<float, Matrix4x4[]> applyJointSnaps,
        double? bakeBudgetMs)
    {
        bool takeMatches = _chainTake != null &&
            ReferenceEquals(clipKey, _chainTake.Key) &&
            duration == _chainTake.Duration;

        IsChainBakeInProgress = !takeMatches;
        if (!takeMatches)
        {
            // Non-blocking bone/root sampling queries pass bakeBudgetMs <= 0 so they never
            // stall the UI thread by finishing an in-progress bake synchronously.
            if (bakeBudgetMs is <= 0d)
                return;

            double? effectiveBudgetMs = bakeBudgetMs;
            bool usingSharedBudget = bakeBudgetMs.HasValue;
            if (usingSharedBudget)
            {
                long now = Stopwatch.GetTimestamp();
                if (_sharedBakeWindowStart == 0L ||
                    Stopwatch.GetElapsedTime(_sharedBakeWindowStart, now).TotalMilliseconds >= SharedInteractiveBakeWindowMs)
                {
                    _sharedBakeWindowStart = now;
                    _sharedBakeSpentMs = 0d;
                }
                double windowCap = Math.Max(DefaultInteractiveBakeBudgetMs, bakeBudgetMs.Value);
                double remaining = Math.Min(bakeBudgetMs.Value, windowCap - _sharedBakeSpentMs);
                if (remaining <= 0d)
                    return;
                effectiveBudgetMs = remaining;
            }

            long stepStart = usingSharedBudget ? Stopwatch.GetTimestamp() : 0L;
            if (_pendingChainBake == null ||
                !ReferenceEquals(clipKey, _pendingChainBake.Key) ||
                duration != _pendingChainBake.Duration)
            {
                _pendingChainBake = CreateChainBakeJob(duration, clipKey);
            }

            ChainBakeJob job = _pendingChainBake;
            AdvanceChainBakeJob(job, sampleBase, applyJointSnaps, effectiveBudgetMs, stepStart);
            if (usingSharedBudget)
                _sharedBakeSpentMs += Stopwatch.GetElapsedTime(stepStart).TotalMilliseconds;
            if (job.CurrentStep < job.TotalSteps)
                return;

            _chainTake = new CompactChainTake(job.Frames, job.Duration, job.Key, job.Poses);
            IsChainBakeInProgress = false;
        }
        _pendingChainBake = null;

        int slotCount = _chainSlots.Length;
        float frame = AnimationService.FoldAnimationTime(time, duration) / duration * _chainTake.Frames;
        int at = Math.Min((int)frame, _chainTake.Frames - 1);
        int next = (at + 1) % _chainTake.Frames;
        float blend = frame - at;
        int offsetA = at * slotCount;
        int offsetB = next * slotCount;
        CompactJointPose[] poses = _chainTake.Poses;

        for (int i = 0; i < slotCount; i++)
        {
            CompactJointPose a = poses[offsetA + i];
            CompactJointPose b = poses[offsetB + i];
            if (!a.Active && !b.Active)
                continue;

            int slot = _chainSlots[i];
            if (!Matrix4x4.Decompose(locals[slot], out Vector3 scale, out Quaternion baseRot, out Vector3 basePos))
                continue;

            Vector3 posA = a.Active ? a.Position : basePos;
            Quaternion rotA = a.Active ? a.Rotation : baseRot;
            Vector3 posB = b.Active ? b.Position : basePos;
            Quaternion rotB = b.Active ? b.Rotation : baseRot;

            locals[slot] =
                Matrix4x4.CreateScale(scale) *
                Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(rotA, rotB, blend)) *
                Matrix4x4.CreateTranslation(Vector3.Lerp(posA, posB, blend));
        }
    }

    private void ApplyChainsStatic(float time, Matrix4x4[] locals)
    {
        // Static / bind-pose preview: settle chains once under gravity and reuse until pose/root changes.
        if (_staticBindChainPoses == null || _staticBindRoot != _root || _staticBindTime != time)
        {
            _chainScratchLocals ??= new Matrix4x4[locals.Length];
            _staticBindChainPoses ??= new CompactJointPose[_chainSlots.Length];
            for (int i = 0; i < _chains.Length; i++) _chains[i].Reset();
            Array.Clear(_chainIdle);
            for (int step = 0; step < 60; step++)
            {
                locals.CopyTo(_chainScratchLocals, 0);
                StepChainsOnce(time, _chainScratchLocals, _world, _root, 1f / 60f, _chains, _chainIdle, _chainWrittenSlots);
            }
            CaptureCompactPoses(_chainScratchLocals, _chainWrittenSlots, _staticBindChainPoses, 0);
            _staticBindRoot = _root;
            _staticBindTime = time;
        }
        ApplyCompactPoses(_staticBindChainPoses, 0, locals);
    }

    private ChainBakeJob CreateChainBakeJob(float duration, object key)
    {
        // Compact storage holds only simulated chain joints (Position + Rotation + Active = 32 B/slot),
        // keeping memory bounded even on long clips.
        int frames = Math.Clamp((int)Math.Min(Math.Ceiling(duration * 60d), int.MaxValue), 1, 4096);
        SkinSpringRuntime[] bakeSprings = _definition.Springs
            .Select(model => new SkinSpringRuntime(model))
            .ToArray();
        SkinDynamicsChainRuntime[] bakeChains = _definition.Chains
            .Select(model => new SkinDynamicsChainRuntime(model, _parents, _joint, _bindLocalTranslations, _bindWorldTransforms))
            .Where(chain => chain.HasSimulatedNodes)
            .ToArray();

        foreach (SkinSpringRuntime spring in bakeSprings)
        {
            spring.Step(Matrix4x4.Identity, 1f / 60f);
            spring.Step(Matrix4x4.Identity, 1f / 60f);
        }

        return new ChainBakeJob(frames, duration, key, _parents.Length, _chainSlots.Length, bakeSprings, bakeChains);
    }

    private void AdvanceChainBakeJob(
        ChainBakeJob job,
        Action<float, Matrix4x4[]> sampleBase,
        Action<float, Matrix4x4[]> applyJointSnaps,
        double? budgetMs,
        long started)
    {
        int slotCount = _chainSlots.Length;

        while (job.CurrentStep < job.TotalSteps)
        {
            int pass = job.CurrentStep / job.Frames;
            int frame = job.CurrentStep - pass * job.Frames;
            float frameTime = frame * job.Dt;

            sampleBase(frameTime, job.Locals);
            ApplyLocks(frameTime, job.Locals);

            // Reuse the same cached conform rotations as the visible pose.
            ApplyConforms(frameTime, job.Duration, job.Key, job.Locals, sampleBase);
            applyJointSnaps?.Invoke(frameTime, job.Locals);
            ApplySpringsAndOrientations(frameTime, job.Locals, job.World, Matrix4x4.Identity, job.Springs);
            StepChainsOnce(frameTime, job.Locals, job.World, Matrix4x4.Identity, job.Dt, job.Chains, job.ChainIdle, job.WrittenSlots);

            if (pass == 2)
                CaptureCompactPoses(job.Locals, job.WrittenSlots, job.Poses, frame * slotCount);

            job.CurrentStep++;
            if (budgetMs.HasValue && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= budgetMs.Value)
                break;
        }
    }

    private void StepChainsOnce(
        float time,
        Matrix4x4[] locals,
        Matrix4x4[] world,
        Matrix4x4 root,
        float dt,
        SkinDynamicsChainRuntime[] chains,
        bool[] chainIdle,
        bool[] writtenSlots)
    {
        for (int i = 0; i < _chainSlots.Length; i++)
            writtenSlots[_chainSlots[i]] = false;

        bool stale = true;
        for (int i = 0; i < chains.Length; i++)
        {
            SkinDynamicsChainRuntime chain = chains[i];
            float weight = EvaluateMoments(
                chain.Definition.DefaultOn ? _chainMomentsDefaultOn : _chainMomentsDefaultOff,
                time,
                chain.Definition.DefaultOn);
            if (weight <= 1e-6f)
            {
                chainIdle[i] = true;
                continue;
            }
            if (chainIdle[i])
            {
                chain.Reset();
                chainIdle[i] = false;
            }
            if (stale)
            {
                Compose(locals, world, root);
                stale = false;
            }
            chain.Step(world, root, dt);
            if (chain.WriteInto(world, weight, locals, writtenSlots))
                stale = true;
        }
    }

    private void CaptureCompactPoses(Matrix4x4[] locals, bool[] writtenSlots, CompactJointPose[] target, int targetOffset)
    {
        for (int i = 0; i < _chainSlots.Length; i++)
        {
            int slot = _chainSlots[i];
            if (!writtenSlots[slot] ||
                !Matrix4x4.Decompose(locals[slot], out _, out Quaternion rot, out Vector3 pos))
            {
                target[targetOffset + i] = default;
                continue;
            }
            target[targetOffset + i] = new CompactJointPose(pos, rot, true);
        }
    }

    private void ApplyCompactPoses(CompactJointPose[] source, int sourceOffset, Matrix4x4[] locals)
    {
        for (int i = 0; i < _chainSlots.Length; i++)
        {
            CompactJointPose pose = source[sourceOffset + i];
            if (!pose.Active) continue;
            int slot = _chainSlots[i];
            if (!Matrix4x4.Decompose(locals[slot], out Vector3 scale, out _, out _))
                continue;
            locals[slot] =
                Matrix4x4.CreateScale(scale) *
                Matrix4x4.CreateFromQuaternion(pose.Rotation) *
                Matrix4x4.CreateTranslation(pose.Position);
        }
    }

    private static float InterpolateClipTime(float start, float end, float duration, float share)
    {
        float delta = end - start;
        if (delta < 0f && duration > 0f)
            delta += duration;
        return AnimationService.FoldAnimationTime(start + delta * share, duration);
    }

    private static BlendMoment[] BuildOrientationMoments(AnimationOrientationCue[] cues, bool defaultOn)
    {
        if (cues.Length == 0) return Array.Empty<BlendMoment>();
        float resting = defaultOn ? 1f : 0f;
        var list = new List<BlendMoment>(cues.Length * 2);
        for (int i = 0; i < cues.Length; i++)
        {
            AnimationOrientationCue cue = cues[i];
            list.Add(new BlendMoment(cue.AtSeconds, 1f - resting, cue.BlendFromSeconds.Value));
            if (cue.UntilSeconds is { } end)
                list.Add(new BlendMoment(end, resting, cue.BlendToSeconds));
        }
        list.Sort((a, b) => a.At.CompareTo(b.At));
        return list.ToArray();
    }

    private static BlendMoment[] BuildChainMoments(AnimationDynamicsChainBlendCue[] cues, bool defaultOn)
    {
        if (cues.Length == 0) return Array.Empty<BlendMoment>();
        float resting = defaultOn ? 1f : 0f;
        var list = new List<BlendMoment>(cues.Length * 2);
        for (int i = 0; i < cues.Length; i++)
        {
            AnimationDynamicsChainBlendCue cue = cues[i];
            list.Add(new BlendMoment(cue.AtSeconds, 1f - resting, cue.BlendFromSeconds));
            if (cue.UntilSeconds is { } end)
                list.Add(new BlendMoment(end, resting, cue.BlendToSeconds));
        }
        list.Sort((a, b) => a.At.CompareTo(b.At));
        return list.ToArray();
    }

    private static float EvaluateMoments(BlendMoment[] moments, float time, bool defaultOn)
    {
        float resting = defaultOn ? 1f : 0f;
        if (moments.Length == 0) return resting;

        float weight = resting, from = resting, target = resting, duration = 0f;
        double last = 0d;
        for (int i = 0; i < moments.Length; i++)
        {
            BlendMoment moment = moments[i];
            if (moment.At > time) break;
            weight = duration > 0f ? float.Lerp(from, target, Math.Clamp((float)(moment.At - last) / duration, 0f, 1f)) : target;
            from = weight;
            target = moment.Target;
            duration = Math.Max(moment.Duration, 0f);
            last = moment.At;
        }
        return duration > 0f ? float.Lerp(from, target, Math.Clamp((float)(time - last) / duration, 0f, 1f)) : target;
    }

    private void Compose(Matrix4x4[] locals, Matrix4x4[] worlds, Matrix4x4 root)
    {
        foreach (int slot in _order)
            worlds[slot] = locals[slot] * (_parents[slot] < 0 ? root : worlds[_parents[slot]]);
    }
}
