using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AssetsManager.Views.Models.Viewer;
using static AssetsManager.Services.Viewer.Animation.SkinDynamicsChainSolver;

namespace AssetsManager.Services.Viewer.Animation;

/// <summary>
/// Per-chain XPBD particle and Cosserat rod runtime for <see cref="SkinDynamicsChainDefinition"/>.
/// Steps in world space and blends simulated joint positions and rotations back into local pose space.
/// </summary>
internal sealed class SkinDynamicsChainRuntime
{
    private const int NoChild = -1;
    private const int ManyChildren = -2;
    private static readonly Vec3D WorldUp = new(0d, 1d, 0d);

    private readonly record struct TreeInfo(
        int First,
        int Count,
        int GroupIndex,
        bool UseRods,
        bool RestFromPose,
        double TimeScale);

    private readonly record struct BoundSphere(int JointSlot, Vec3D LocalCenter, double Radius);
    private readonly record struct BoundCapsule(
        int JointASlot,
        Vec3D LocalEndA,
        double RadiusA,
        int JointBSlot,
        Vec3D LocalEndB,
        double RadiusB);

    internal SkinDynamicsChainDefinition Definition { get; }
    internal int[] AffectedSlots { get; }
    internal bool HasSimulatedNodes => AffectedSlots.Length > 0;

    private readonly SolverSettings _settings;
    private readonly int _count;
    private readonly int[] _joint;
    private readonly int[] _parent;
    private readonly int[] _child;
    private readonly int[] _depth;
    private readonly int[] _tree;
    private readonly byte[] _simulated;
    private readonly byte[] _pinned;
    private readonly TreeInfo[] _trees;

    private readonly double[] _along;
    private readonly double[] _damping;
    private readonly double[] _radius;
    private readonly double[] _attraction;
    private readonly double[] _limitAngle;
    private readonly double[] _stretch;
    private readonly double[] _envelope;
    private readonly double[] _bindRestLength;
    private readonly double[] _restLength;
    private readonly double[] _bindLinkRest;

    private readonly Vec3D[] _animPosition;
    private readonly QuatD[] _animRotation;
    private readonly Vec3D[] _position;
    private readonly Vec3D[] _previous;
    private readonly QuatD[] _orientation;
    private readonly byte[] _oriented;
    private readonly Vec3D[] _restDirection;
    private readonly QuatD[] _restTurn;
    private readonly QuatD[] _simRotation;

    private readonly LateralLink[] _links;
    private readonly StretchShearConstraint[] _stretchShear;
    private readonly BendTwistConstraint[] _bendTwist;

    private readonly Vec3D _gravity;
    private readonly double _groundY;
    private readonly BoundSphere[] _boundSpheres;
    private readonly BoundCapsule[] _boundCapsules;
    private readonly PlacedSphere[] _placedSpheres;
    private readonly PlacedCapsule[] _placedCapsules;
    private Vec3D _planeOrigin;
    private Vec3D _planeNormal = WorldUp;

    private double _previousDt;
    private bool _resetPending = true;

    internal SkinDynamicsChainRuntime(
        SkinDynamicsChainDefinition definition,
        int[] parents,
        Func<uint, int> jointLookup,
        Vector3[] bindLocalTranslations = null,
        Matrix4x4[] bindWorldTransforms = null,
        SolverSettings? settings = null)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _settings = settings ?? DefaultSettings;

        int jointCount = parents?.Length ?? 0;
        var children = BuildChildren(parents);

        var jointList = new List<int>();
        var parentList = new List<int>();
        var depthList = new List<int>();
        var treeList = new List<int>();
        var simulatedList = new List<byte>();
        var trees = new List<TreeInfo>();

        var groups = definition.EffectiveGroups;
        for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            SkinDynamicsTreeGroupDefinition group = groups[groupIndex];
            if (group?.Trees == null) continue;
            SkinDynamicsChainProperties props = group.EffectiveProperties;

            foreach (SkinDynamicsTreeDefinition treeDef in group.Trees)
            {
                int rootSlot = treeDef != null && treeDef.Root != 0u ? jointLookup(treeDef.Root) : -1;
                if (rootSlot < 0 || rootSlot >= jointCount) continue;

                int first = jointList.Count;
                var excluded = new HashSet<int>();
                foreach (uint excludedHash in treeDef.EffectiveExcluded)
                {
                    int slot = jointLookup(excludedHash);
                    if (slot >= 0) excluded.Add(slot);
                }
                // The tree root is always pinned and simulated regardless of ExcludeJointNames.
                excluded.Remove(rootSlot);

                int treeIndex = trees.Count;
                void Walk(int slot, int above, int level, bool live)
                {
                    int node = jointList.Count;
                    bool alive = live && !excluded.Contains(slot);
                    jointList.Add(slot);
                    parentList.Add(above);
                    depthList.Add(level);
                    treeList.Add(treeIndex);
                    simulatedList.Add(alive ? (byte)1 : (byte)0);
                    foreach (int below in children[slot])
                        Walk(below, node, level + 1, alive);
                }

                Walk(rootSlot, -1, 0, true);
                trees.Add(new TreeInfo(
                    first,
                    jointList.Count - first,
                    groupIndex,
                    props.UseRodPhysics,
                    group.RestLengthFromPose,
                    props.UseRodPhysics ? _settings.RodAttractionScale : 1d));
            }
        }

        _count = jointList.Count;
        _joint = jointList.ToArray();
        _parent = parentList.ToArray();
        _child = new int[_count];
        Array.Fill(_child, NoChild);
        _depth = depthList.ToArray();
        _tree = treeList.ToArray();
        _simulated = simulatedList.ToArray();
        _pinned = new byte[_count];
        _trees = trees.ToArray();

        _along = new double[_count];
        _damping = new double[_count];
        _radius = new double[_count];
        _attraction = new double[_count];
        _limitAngle = new double[_count];
        Array.Fill(_limitAngle, 180d);
        _stretch = new double[_count];
        _envelope = new double[_count];
        Array.Fill(_envelope, 1d);
        _bindRestLength = new double[_count];
        _restLength = new double[_count];

        _animPosition = new Vec3D[_count];
        _animRotation = new QuatD[_count];
        _position = new Vec3D[_count];
        _previous = new Vec3D[_count];
        _orientation = new QuatD[_count];
        _oriented = new byte[_count];
        _restDirection = new Vec3D[_count];
        _restTurn = new QuatD[_count];
        _simRotation = new QuatD[_count];

        Vec3D baseGravity = definition.GravityOverride is { } ov ? Vec3D.From(ov) : _settings.Gravity;
        double gravScale = float.IsFinite(definition.GravityScale) ? definition.GravityScale : 1f;
        _gravity = baseGravity * gravScale;
        _groundY = LowestBindY(bindWorldTransforms);

        var affected = new HashSet<int>();
        for (int node = 0; node < _count; node++)
        {
            int above = _parent[node];
            if (above < 0)
            {
                _pinned[node] = 1;
            }
            else if (_simulated[node] == 1)
            {
                _child[above] = _child[above] == NoChild ? node : ManyChildren;
                affected.Add(_joint[node]);
            }

            if (above >= 0 && bindLocalTranslations != null && _joint[node] < bindLocalTranslations.Length)
            {
                double len = Vec3D.From(bindLocalTranslations[_joint[node]]).Length;
                _bindRestLength[node] = len;
                _restLength[node] = len;
            }
        }
        AffectedSlots = affected.OrderBy(slot => slot).ToArray();

        AssignParameters(groups, bindLocalTranslations);
        (_stretchShear, _bendTwist) = BuildRods(groups);
        _links = BuildLateralLinks(groups, bindWorldTransforms);
        _bindLinkRest = new double[_links.Length];
        for (int i = 0; i < _links.Length; i++)
            _bindLinkRest[i] = _links[i].Rest;
        (_boundSpheres, _boundCapsules) = BindColliders(definition.Colliders, jointCount, jointLookup);
        _placedSpheres = new PlacedSphere[_boundSpheres.Length];
        _placedCapsules = new PlacedCapsule[_boundCapsules.Length];
    }

    internal void Reset()
    {
        _previousDt = 0d;
        _resetPending = true;
    }

    internal void Step(
        Matrix4x4[] worldMatrices,
        Matrix4x4 rootTransform,
        double dt)
    {
        if (_count == 0 || dt < Epsilon || !double.IsFinite(dt))
            return;

        if (!Matrix4x4.Decompose(rootTransform, out Vector3 rootScaleVec, out Quaternion rootRotQ, out Vector3 rootPosVec))
        {
            rootScaleVec = Vector3.One;
            rootRotQ = Quaternion.Identity;
            rootPosVec = Vector3.Zero;
        }

        double rootScale = Math.Abs(rootScaleVec.Y) > 1e-6f ? Math.Abs(rootScaleVec.Y) : 1d;
        var rootPos = Vec3D.From(rootPosVec);
        var rootRot = QuatD.From(rootRotQ).Normalized();

        Sync(worldMatrices, rootPos, rootRot, rootScale);
        Integrate(dt);
        Solve(
            _settings,
            dt,
            _position,
            _orientation,
            _restDirection,
            _restTurn,
            _restLength,
            _simulated,
            _pinned,
            _radius,
            _links,
            _stretchShear,
            _bendTwist,
            _placedSpheres,
            _placedCapsules,
            _planeOrigin,
            _planeNormal);
        Limit();
        SettleRotations();
        _previousDt = dt;
    }

    internal bool WriteInto(Matrix4x4[] worldMatrices, double weight, Matrix4x4[] locals, bool[] writtenSlots = null)
    {
        if (_count == 0 || weight <= Epsilon)
            return false;

        double globalEnvelope = Clamp01(Definition.GlobalEnvelope);
        if (globalEnvelope <= Epsilon)
            return false;

        bool wroteAny = false;
        for (int node = 0; node < _count; node++)
        {
            if (_simulated[node] == 0 || _pinned[node] == 1)
                continue;

            int above = _parent[node];
            double blend = Clamp01(weight * globalEnvelope * _envelope[node]);
            if (blend <= Epsilon)
                continue;

            int slot = _joint[node];
            int parentSlot = _joint[above];
            if (!Matrix4x4.Decompose(locals[slot], out Vector3 localScale, out Quaternion localRotQ, out Vector3 localPos))
                continue;

            Matrix4x4.Decompose(worldMatrices[parentSlot], out Vector3 parentWorldScale, out _, out _);

            Vec3D localDelta = _simRotation[above].Unrotate(_position[node] - _position[above]);
            double simX = MathF.Abs(parentWorldScale.X) > 1e-6f ? localDelta.X / parentWorldScale.X : 0d;
            double simY = MathF.Abs(parentWorldScale.Y) > 1e-6f ? localDelta.Y / parentWorldScale.Y : 0d;
            double simZ = MathF.Abs(parentWorldScale.Z) > 1e-6f ? localDelta.Z / parentWorldScale.Z : 0d;

            var blendedPos = new Vector3(
                (float)(localPos.X + (simX - localPos.X) * blend),
                (float)(localPos.Y + (simY - localPos.Y) * blend),
                (float)(localPos.Z + (simZ - localPos.Z) * blend));

            QuatD targetLocalRot = QuatD.Relative(_simRotation[above], _simRotation[node]).Normalized();
            QuatD blendedRot = QuatD.Slerp(QuatD.From(localRotQ).Normalized(), targetLocalRot, blend);

            locals[slot] =
                Matrix4x4.CreateScale(localScale) *
                Matrix4x4.CreateFromQuaternion(blendedRot.ToQuaternion()) *
                Matrix4x4.CreateTranslation(blendedPos);
            if (writtenSlots != null && slot < writtenSlots.Length)
                writtenSlots[slot] = true;
            wroteAny = true;
        }
        return wroteAny;
    }

    private void Sync(Matrix4x4[] worldMatrices, Vec3D rootPos, QuatD rootRot, double rootScale)
    {
        for (int node = 0; node < _count; node++)
        {
            int slot = _joint[node];
            if (Matrix4x4.Decompose(worldMatrices[slot], out _, out Quaternion rot, out Vector3 pos))
            {
                _animPosition[node] = Vec3D.From(pos);
                _animRotation[node] = QuatD.From(rot).Normalized();
            }
            else
            {
                _animPosition[node] = Vec3D.From(worldMatrices[slot].Translation);
                _animRotation[node] = QuatD.Identity;
            }
        }

        bool reset = _resetPending;
        for (int node = 0; node < _count; node++)
        {
            if (_pinned[node] == 0 && !reset)
                continue;
            _previous[node] = reset ? _animPosition[node] : _position[node];
            _position[node] = _animPosition[node];
            _orientation[node] = _animRotation[node];
        }
        _resetPending = false;

        for (int node = 0; node < _count; node++)
        {
            int above = _parent[node];
            if (above < 0) continue;

            Vec3D bone = _animPosition[node] - _animPosition[above];
            _restLength[node] = _trees[_tree[node]].RestFromPose
                ? bone.Length
                : _bindRestLength[node] * rootScale;

            _restTurn[node] = QuatD.Relative(_animRotation[above], _animRotation[node]).Normalized();
            if (_oriented[above] == 1 && _child[above] == node)
            {
                Vec3D dir = _animRotation[above].Unrotate(bone);
                double norm = dir.Length;
                _restDirection[above] = norm > Epsilon ? dir * (1d / norm) : new Vec3D(0d, 1d, 0d);
            }
        }

        for (int i = 0; i < _links.Length; i++)
            _links[i].Rest = _bindLinkRest[i] * rootScale;

        for (int i = 0; i < _bendTwist.Length; i++)
        {
            double rest = _restLength[_bendTwist[i].Node];
            _bendTwist[i].Bend = BendCompliance(_bendTwist[i].BendStiffness, rest);
            _bendTwist[i].Twist = BendCompliance(_bendTwist[i].TwistStiffness, rest);
        }

        PlaceShapes(worldMatrices, rootPos, rootRot, rootScale);
    }

    private void PlaceShapes(Matrix4x4[] worldMatrices, Vec3D rootPos, QuatD rootRot, double rootScale)
    {
        for (int i = 0; i < _boundSpheres.Length; i++)
        {
            BoundSphere sphere = _boundSpheres[i];
            _placedSpheres[i] = new PlacedSphere
            {
                Center = PlacePoint(worldMatrices[sphere.JointSlot], sphere.LocalCenter),
                Radius = sphere.Radius * rootScale
            };
        }

        for (int i = 0; i < _boundCapsules.Length; i++)
        {
            BoundCapsule cap = _boundCapsules[i];
            _placedCapsules[i] = new PlacedCapsule
            {
                EndA = PlacePoint(worldMatrices[cap.JointASlot], cap.LocalEndA),
                RadiusA = cap.RadiusA * rootScale,
                EndB = PlacePoint(worldMatrices[cap.JointBSlot], cap.LocalEndB),
                RadiusB = cap.RadiusB * rootScale
            };
        }

        _planeOrigin = rootPos + rootRot.Rotate(new Vec3D(0d, _groundY * rootScale, 0d));
        _planeNormal = rootRot.Rotate(WorldUp);
    }

    private static Vec3D PlacePoint(Matrix4x4 world, Vec3D local)
    {
        if (!Matrix4x4.Decompose(world, out Vector3 scale, out Quaternion rot, out Vector3 pos))
            return Vec3D.From(world.Translation) + local;

        var scaled = new Vec3D(local.X * scale.X, local.Y * scale.Y, local.Z * scale.Z);
        return Vec3D.From(pos) + QuatD.From(rot).Normalized().Rotate(scaled);
    }

    private void Integrate(double dt)
    {
        bool hasVelocity = _previousDt >= Epsilon;
        double invPrevDt = hasVelocity ? 1d / _previousDt : 0d;
        double dtSq = dt * dt;

        for (int node = 0; node < _count; node++)
        {
            if (_simulated[node] == 0 || _pinned[node] == 1)
                continue;

            int above = _parent[node];
            TreeInfo tree = _trees[_tree[node]];
            double kept = 1d - _damping[node];
            double pull = 1d - Math.Pow(1d - _attraction[node], dt * tree.TimeScale);

            Vec3D here = _position[node];
            Vec3D vel = hasVelocity ? (here - _previous[node]) * invPrevDt : default;
            Vec3D moved = here + vel * (kept * dt) + _gravity * dtSq;
            Vec3D held = _position[above] + (_animPosition[node] - _animPosition[above]);

            _previous[node] = here;
            _position[node] = moved + (held - moved) * pull;

            if (_oriented[node] == 0)
                continue;

            QuatD targetOri = _oriented[above] == 1
                ? QuatD.Multiply(_orientation[above], _restTurn[node]).Normalized()
                : _animRotation[node];
            _orientation[node] = QuatD.Slerp(_orientation[node], targetOri, pull);
        }
    }

    private void Limit()
    {
        for (int node = 0; node < _count; node++)
        {
            if (_simulated[node] == 0 || _pinned[node] == 1)
                continue;

            int above = _parent[node];
            bool rods = _trees[_tree[node]].UseRods;
            Vec3D bone = _animPosition[node] - _animPosition[above];
            Vec3D swing = _position[node] - _position[above];

            double cone = _limitAngle[node];
            double boneLen = bone.Length;
            double swingLen = swing.Length;
            if (cone < 180d && boneLen > Epsilon && swingLen > Epsilon)
            {
                double cosine = Math.Clamp(Vec3D.Dot(bone, swing) / (boneLen * swingLen), -1d, 1d);
                double over = Math.Acos(cosine) - (cone * Math.PI / 180d);
                if (over > 0d)
                {
                    Vec3D axis = Vec3D.Cross(bone, swing);
                    double axisNorm = axis.Length;
                    Vec3D unitAxis;
                    if (axisNorm > Epsilon)
                    {
                        unitAxis = axis * (1d / axisNorm);
                    }
                    else
                    {
                        // Opposite vectors have zero cross product; pick a deterministic axis
                        // perpendicular to the animated bone so the cone clamp never skips.
                        Vec3D perp = Math.Abs(bone.X) > Math.Abs(bone.Z)
                            ? new Vec3D(-bone.Y, bone.X, 0d)
                            : new Vec3D(0d, -bone.Z, bone.Y);
                        double perpNorm = perp.Length;
                        unitAxis = perpNorm > Epsilon ? perp * (1d / perpNorm) : new Vec3D(0d, 1d, 0d);
                    }

                    QuatD q = QuatD.FromAxisAngle(unitAxis, -over);
                    swing = q.Rotate(swing);
                    if (rods && _oriented[above] == 1 && _pinned[above] == 0)
                        _orientation[above] = QuatD.Multiply(q, _orientation[above]).Normalized();
                }
            }

            double reach = 1d;
            if (!rods && swingLen > Epsilon)
            {
                double stretch = _stretch[node];
                reach = ((1d - stretch) * _restLength[node] + stretch * swingLen) / swingLen;
            }
            _position[node] = _position[above] + swing * reach;
        }
    }

    private void SettleRotations()
    {
        for (int node = 0; node < _count; node++)
        {
            int above = _parent[node];
            int child = _child[node];
            if (above < 0)
            {
                _simRotation[node] = _animRotation[node];
            }
            else if (_simulated[node] == 1 && _oriented[node] == 1)
            {
                _simRotation[node] = _orientation[node];
            }
            else if (_simulated[node] == 1 && child >= 0)
            {
                Vec3D animBone = _animPosition[child] - _animPosition[node];
                Vec3D simBone = _position[child] - _position[node];
                QuatD turn = QuatD.ShortestArc(animBone, simBone);
                _simRotation[node] = QuatD.Multiply(turn, _animRotation[node]).Normalized();
            }
            else
            {
                _simRotation[node] = QuatD.Multiply(_simRotation[above], _restTurn[node]).Normalized();
            }
        }
    }

    private void AssignParameters(
        IReadOnlyList<SkinDynamicsTreeGroupDefinition> groups,
        Vector3[] bindLocalTranslations)
    {
        var arc = new double[_count];
        var treeFull = new double[_trees.Length];
        for (int node = 0; node < _count; node++)
        {
            int above = _parent[node];
            if (above < 0) continue;

            double segLen = bindLocalTranslations != null && _joint[node] < bindLocalTranslations.Length
                ? Vec3D.From(bindLocalTranslations[_joint[node]]).Length
                : 1d;
            arc[node] = arc[above] + segLen;
            if (_simulated[node] == 1)
                treeFull[_tree[node]] = Math.Max(treeFull[_tree[node]], arc[node]);
        }

        var groupFull = new double[groups.Count];
        for (int i = 0; i < _trees.Length; i++)
        {
            int gi = _trees[i].GroupIndex;
            groupFull[gi] = Math.Max(groupFull[gi], treeFull[i]);
        }

        for (int node = 0; node < _count; node++)
        {
            if (_simulated[node] == 0) continue;

            TreeInfo tree = _trees[_tree[node]];
            SkinDynamicsTreeGroupDefinition group = groups[tree.GroupIndex];
            double total = group.SharedCurveLength ? groupFull[tree.GroupIndex] : treeFull[_tree[node]];
            if (total <= Epsilon) continue;

            SkinDynamicsChainProperties props = group.EffectiveProperties;
            double t = arc[node] / total;
            _along[node] = t;
            // Clamp damping, attraction, stretch, and envelope to [0, 1] so out-of-range authored curves
            // cannot reverse velocity or extrapolate transforms.
            _damping[node] = Clamp01(ScaledValue(props.EffectiveDamping, t));
            _attraction[node] = Clamp01(ScaledValue(props.EffectiveAttraction, t));
            _limitAngle[node] = Math.Clamp(ScaledValue(props.EffectiveLimitAngle, t), 0d, 180d);
            _stretch[node] = Clamp01(ScaledValue(props.EffectiveStretch, t));
            _envelope[node] = Clamp01(ScaledValue(props.EffectiveEnvelope, t));
            _radius[node] = Math.Max(0d, ScaledValue(props.EffectiveRadius, t));
        }

        for (int node = 0; node < _count; node++)
        {
            SkinDynamicsTreeGroupDefinition group = groups[_trees[_tree[node]].GroupIndex];
            if (group.TipsWithoutRadius && _child[node] == NoChild)
                _radius[node] = 0d;
        }
    }

    private (StretchShearConstraint[] StretchShear, BendTwistConstraint[] BendTwist) BuildRods(
        IReadOnlyList<SkinDynamicsTreeGroupDefinition> groups)
    {
        var stretchList = new List<StretchShearConstraint>();
        var bendList = new List<BendTwistConstraint>();

        for (int node = 0; node < _count; node++)
        {
            TreeInfo tree = _trees[_tree[node]];
            if (!tree.UseRods || _simulated[node] == 0 || _child[node] < 0)
                continue;

            SkinDynamicsChainProperties props = groups[tree.GroupIndex].EffectiveProperties;
            double t = _along[node];
            _oriented[node] = 1;
            stretchList.Add(new StretchShearConstraint
            {
                Node = node,
                Child = _child[node],
                Stretch = StretchCompliance(ScaledValue(props.EffectiveRodStretch, t)),
                Shear = StretchCompliance(ScaledValue(props.EffectiveRodShear, t))
            });

            int above = _parent[node];
            if (above < 0 || _oriented[above] == 0)
                continue;

            double bendStiff = ScaledValue(props.EffectiveRodBend, t);
            double twistStiff = ScaledValue(props.EffectiveRodTwist, t);
            bendList.Add(new BendTwistConstraint
            {
                Parent = above,
                Node = node,
                BendStiffness = bendStiff,
                TwistStiffness = twistStiff,
                Bend = BendCompliance(bendStiff, _restLength[node]),
                Twist = BendCompliance(twistStiff, _restLength[node])
            });
        }

        return (stretchList.ToArray(), bendList.ToArray());
    }

    private LateralLink[] BuildLateralLinks(
        IReadOnlyList<SkinDynamicsTreeGroupDefinition> groups,
        Matrix4x4[] bindWorldTransforms)
    {
        if (bindWorldTransforms == null)
            return Array.Empty<LateralLink>();

        var links = new List<LateralLink>();
        for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            SkinDynamicsTreeGroupDefinition group = groups[groupIndex];
            if (!group.LateralLinks) continue;

            double compliance = LinkCompliance(group.LateralLinkMaterial);
            var members = _trees.Where(t => t.GroupIndex == groupIndex).ToArray();
            for (int m = 0; m + 1 < members.Length; m++)
            {
                TreeInfo here = members[m];
                TreeInfo next = members[m + 1];
                for (int a = here.First + 1; a < here.First + here.Count; a++)
                {
                    if (_simulated[a] == 0) continue;
                    for (int b = next.First; b < next.First + next.Count; b++)
                    {
                        if (_simulated[b] == 0 || _depth[b] != _depth[a]) continue;
                        int slotA = _joint[a];
                        int slotB = _joint[b];
                        if (slotA >= bindWorldTransforms.Length || slotB >= bindWorldTransforms.Length) continue;
                        double rest = Vec3D.From(bindWorldTransforms[slotB].Translation - bindWorldTransforms[slotA].Translation).Length;
                        links.Add(new LateralLink { A = a, B = b, Rest = rest, Compliance = compliance });
                    }
                }
            }
        }
        return links.ToArray();
    }

    private static (BoundSphere[] Spheres, BoundCapsule[] Capsules) BindColliders(
        SkinDynamicsColliderSet colliders,
        int jointCount,
        Func<uint, int> jointLookup)
    {
        if (colliders == null)
            return (Array.Empty<BoundSphere>(), Array.Empty<BoundCapsule>());

        var spheres = new List<BoundSphere>();
        if (colliders.Spheres != null)
        {
            foreach (SkinDynamicsSphereCollider s in colliders.Spheres)
            {
                int slot = jointLookup(s.JointHash);
                if (slot >= 0 && slot < jointCount && s.Radius > 0f)
                    spheres.Add(new BoundSphere(slot, Vec3D.From(s.Center), s.Radius));
            }
        }

        var capsules = new List<BoundCapsule>();
        if (colliders.Capsules != null)
        {
            foreach (SkinDynamicsCapsuleCollider c in colliders.Capsules)
            {
                int slotA = jointLookup(c.JointAHash);
                int slotB = jointLookup(c.JointBHash);
                if (slotA >= 0 && slotA < jointCount && slotB >= 0 && slotB < jointCount)
                    capsules.Add(new BoundCapsule(slotA, Vec3D.From(c.EndA), Math.Max(0d, c.RadiusA),
                        slotB, Vec3D.From(c.EndB), Math.Max(0d, c.RadiusB)));
            }
        }

        return (spheres.ToArray(), capsules.ToArray());
    }

    private static List<int>[] BuildChildren(int[] parents)
    {
        int count = parents?.Length ?? 0;
        var children = new List<int>[count];
        for (int i = 0; i < count; i++) children[i] = new List<int>();
        for (int i = 0; i < count; i++)
        {
            int p = parents[i];
            if (p >= 0 && p < count)
                children[p].Add(i);
        }
        return children;
    }

    private static double LowestBindY(Matrix4x4[] bindWorldTransforms)
    {
        if (bindWorldTransforms == null || bindWorldTransforms.Length == 0)
            return 0d;

        double low = double.PositiveInfinity;
        for (int i = 0; i < bindWorldTransforms.Length; i++)
        {
            float y = bindWorldTransforms[i].Translation.Y;
            if (float.IsFinite(y) && y < low)
                low = y;
        }
        return double.IsFinite(low) ? low : 0d;
    }
}
