using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Resolvers;
using AssetsManager.Views.Models.Viewer;
using LeagueToolkit.Core.Animation;
using LeagueToolkit.Hashing;

namespace AssetsManager.Services.Viewer.Animation;

/// <summary>
/// Double-precision XPBD constraint solver, curve evaluator, and collider reader for
/// <see cref="SkinDynamicsChainRuntime"/>. Stack value types keep per-step simulation
/// allocation-free and thread-safe.
/// </summary>
internal static class SkinDynamicsChainSolver
{
    internal const double Epsilon = 1e-9;
    internal const byte CurveLinear = 0;
    internal const byte CurveStepped = 1;
    internal const byte CurveCubic = 2;

    internal readonly record struct SolverSettings(
        Vec3D Gravity,
        int Iterations,
        int Substeps,
        double Threshold,
        int CollisionMode,
        double RodAttractionScale);

    internal static readonly SolverSettings DefaultSettings = new(
        Gravity: new Vec3D(0d, -981d, 0d),
        Iterations: 1,
        Substeps: 50,
        Threshold: 1e-5,
        CollisionMode: 0,
        RodAttractionScale: 1d);

    // 100x the XPBD material table (concrete, wood, leather, tendon, rubber, muscle, fat).
    private static readonly double[] LateralLinkComplianceTable =
    {
        4e-9, 1.6e-8, 1e-6, 2e-6, 1e-4, 0.02, 0.1
    };

    internal readonly struct Vec3D
    {
        internal readonly double X;
        internal readonly double Y;
        internal readonly double Z;

        internal Vec3D(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal static Vec3D From(Vector3 value) => new(value.X, value.Y, value.Z);
        internal Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
        internal double LengthSquared => X * X + Y * Y + Z * Z;
        internal double Length => Math.Sqrt(LengthSquared);

        public static Vec3D operator +(Vec3D a, Vec3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3D operator -(Vec3D a, Vec3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3D operator *(Vec3D v, double s) => new(v.X * s, v.Y * s, v.Z * s);
        public static Vec3D operator *(double s, Vec3D v) => new(v.X * s, v.Y * s, v.Z * s);

        internal static double Dot(Vec3D a, Vec3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        internal static Vec3D Cross(Vec3D a, Vec3D b) => new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);
    }

    internal readonly struct QuatD
    {
        internal static readonly QuatD Identity = new(0d, 0d, 0d, 1d);

        internal readonly double X;
        internal readonly double Y;
        internal readonly double Z;
        internal readonly double W;

        internal QuatD(double x, double y, double z, double w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        internal static QuatD From(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
        internal Quaternion ToQuaternion() => new((float)X, (float)Y, (float)Z, (float)W);
        internal QuatD Conjugate => new(-X, -Y, -Z, W);

        internal QuatD Normalized()
        {
            double norm = Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
            return norm < Epsilon ? Identity : new QuatD(X / norm, Y / norm, Z / norm, W / norm);
        }

        internal static QuatD Multiply(QuatD a, QuatD b) => new(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        internal static QuatD Relative(QuatD a, QuatD b) => Multiply(a.Conjugate, b);

        internal Vec3D Rotate(Vec3D v)
        {
            double tx = 2d * (Y * v.Z - Z * v.Y);
            double ty = 2d * (Z * v.X - X * v.Z);
            double tz = 2d * (X * v.Y - Y * v.X);
            return new Vec3D(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx));
        }

        internal Vec3D Unrotate(Vec3D v) => Conjugate.Rotate(v);

        internal static QuatD FromAxisAngle(Vec3D unitAxis, double radians)
        {
            double half = radians * 0.5d;
            double s = Math.Sin(half);
            return new QuatD(unitAxis.X * s, unitAxis.Y * s, unitAxis.Z * s, Math.Cos(half));
        }

        internal static QuatD ShortestArc(Vec3D from, Vec3D to)
        {
            double fromLen = from.Length;
            double toLen = to.Length;
            if (fromLen < Epsilon || toLen < Epsilon)
                return Identity;

            double fx = from.X / fromLen, fy = from.Y / fromLen, fz = from.Z / fromLen;
            double tx = to.X / toLen, ty = to.Y / toLen, tz = to.Z / toLen;
            double cosine = fx * tx + fy * ty + fz * tz;

            if (cosine < -1d + 1e-6)
            {
                double ax = 0d, ay = -fz, az = fy;
                if (Math.Abs(fx) > Math.Abs(fz))
                {
                    ax = -fy;
                    ay = fx;
                    az = 0d;
                }
                double norm = Math.Sqrt(ax * ax + ay * ay + az * az);
                return norm < Epsilon ? Identity : new QuatD(ax / norm, ay / norm, az / norm, 0d);
            }

            return new QuatD(
                fy * tz - fz * ty,
                fz * tx - fx * tz,
                fx * ty - fy * tx,
                1d + cosine).Normalized();
        }

        internal static QuatD Slerp(QuatD a, QuatD b, double mix)
        {
            double cosine = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            double sign = cosine < 0d ? -1d : 1d;
            cosine *= sign;

            double fromWeight = 1d - mix;
            double toWeight = mix;
            if (cosine < 1d - 1e-6)
            {
                double angle = Math.Acos(Math.Min(cosine, 1d));
                double sine = Math.Sin(angle);
                fromWeight = Math.Sin((1d - mix) * angle) / sine;
                toWeight = Math.Sin(mix * angle) / sine;
            }
            toWeight *= sign;

            return new QuatD(
                a.X * fromWeight + b.X * toWeight,
                a.Y * fromWeight + b.Y * toWeight,
                a.Z * fromWeight + b.Z * toWeight,
                a.W * fromWeight + b.W * toWeight).Normalized();
        }
    }

    internal struct LateralLink
    {
        internal int A;
        internal int B;
        internal double Rest;
        internal double Compliance;
        internal double Lambda;
    }

    internal struct StretchShearConstraint
    {
        internal int Node;
        internal int Child;
        internal double Stretch;
        internal double Shear;
        internal double LambdaAlong;
        internal double LambdaX;
        internal double LambdaY;
        internal double LambdaZ;
    }

    internal struct BendTwistConstraint
    {
        internal int Parent;
        internal int Node;
        internal double BendStiffness;
        internal double TwistStiffness;
        internal double Bend;
        internal double Twist;
        internal double LambdaTwist;
        internal double LambdaX;
        internal double LambdaY;
        internal double LambdaZ;
    }

    internal struct PlacedSphere
    {
        internal Vec3D Center;
        internal double Radius;
    }

    internal struct PlacedCapsule
    {
        internal Vec3D EndA;
        internal double RadiusA;
        internal Vec3D EndB;
        internal double RadiusB;
    }

    internal static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0d, 1d) : 0d;

    internal static double LinkCompliance(byte material) =>
        material < LateralLinkComplianceTable.Length ? LateralLinkComplianceTable[material] : 0d;

    internal static double StretchCompliance(double stiffness) =>
        Math.Pow(10d, -(1d + 9d * Clamp01(stiffness))) - 1e-10;

    internal static double BendCompliance(double stiffness, double restLength) =>
        (Math.Pow(10d, 1d - 8d * Clamp01(stiffness)) - 1e-7) * restLength;

    internal static double SampleCurve(SkinDynamicsCurveKeys curve, double t)
    {
        if (curve == null || curve.Values == null || curve.Values.Count == 0)
            return 0d;

        var times = curve.Times;
        var values = curve.Values;
        var modes = curve.Modes;
        if (values.Count == 1 || times == null || times.Count == 0 || t <= times[0])
            return values[0];

        int last = times.Count - 1;
        if (t >= times[last])
            return values[^1];

        int cursor = 0;
        for (int span = 0; span < last; span++)
        {
            byte mode = modes == null || modes.Count == 0
                ? CurveLinear
                : (span < modes.Count ? modes[span] : CurveLinear);
            double from = times[span];
            double width = times[span + 1] - from;

            if (t < times[span + 1])
            {
                if (CursorAdvance(mode) == 0)
                    break;
                double along = width > 0d ? (t - from) / width : 0d;
                return EvaluateSpan(values, cursor, mode, along, width);
            }
            cursor += CursorAdvance(mode);
        }

        return values[^1];
    }

    internal static double ScaledValue(SkinDynamicsScaledCurve scaled, double t)
    {
        if (scaled == null) return 0d;
        if (!scaled.UseCurve || scaled.Curve == null) return scaled.Value;
        return scaled.Value * Clamp01(SampleCurve(scaled.Curve, t));
    }

    private static int CursorAdvance(byte mode) => mode switch
    {
        CurveCubic => 3,
        CurveLinear or CurveStepped => 1,
        _ => 0
    };

    private static double EvaluateSpan(
        System.Collections.Generic.IReadOnlyList<float> values,
        int cursor,
        byte mode,
        double along,
        double width)
    {
        double from = cursor < values.Count ? values[cursor] : 0d;
        if (mode == CurveStepped)
            return from;

        if (mode == CurveCubic)
        {
            double to = cursor + 3 < values.Count ? values[cursor + 3] : from;
            double slopeA = cursor + 1 < values.Count ? values[cursor + 1] : 0d;
            double slopeB = cursor + 2 < values.Count ? values[cursor + 2] : 0d;
            double control1 = from + (width / 3d) * slopeA;
            double control2 = to - (width / 3d) * slopeB;
            double rest = 1d - along;
            return rest * rest * rest * from +
                   3d * rest * rest * along * control1 +
                   3d * rest * along * along * control2 +
                   along * along * along * to;
        }

        double linearTo = cursor + 1 < values.Count ? values[cursor + 1] : from;
        return from + (linearTo - from) * along;
    }

    /// <summary>
    /// Parses the binary dynamics collider file format (8-byte header, sphere list, capsule list)
    /// and converts bind-pose centers into each target joint's local frame when bind transforms are given.
    /// </summary>
    internal static SkinDynamicsColliderSet ReadColliderFile(
        ReadOnlySpan<byte> bytes,
        Matrix4x4[] bindWorldTransforms = null,
        Func<uint, int> jointLookup = null)
    {
        if (bytes.Length < 16)
            throw new ArgumentOutOfRangeException(nameof(bytes), "Dynamics collider file is truncated.");

        int offset = 8;

        static uint ReadUInt32(ReadOnlySpan<byte> data, ref int cursor)
        {
            if (cursor + 4 > data.Length)
                throw new ArgumentOutOfRangeException(nameof(data), "Dynamics collider file ended unexpectedly.");
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(cursor, 4));
            cursor += 4;
            return value;
        }

        static float ReadSingle(ReadOnlySpan<byte> data, ref int cursor)
        {
            if (cursor + 4 > data.Length)
                throw new ArgumentOutOfRangeException(nameof(data), "Dynamics collider file ended unexpectedly.");
            float value = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(cursor, 4));
            cursor += 4;
            return float.IsFinite(value) ? value : 0f;
        }

        static string ReadName(ReadOnlySpan<byte> data, ref int cursor)
        {
            uint length = ReadUInt32(data, ref cursor);
            if (length > (uint)(data.Length - cursor))
                throw new ArgumentOutOfRangeException(nameof(data), "A collider joint name reaches past the file.");
            string text = Encoding.UTF8.GetString(data.Slice(cursor, (int)length));
            cursor += (int)length;
            return text;
        }

        Vector3 ToJointLocal(uint jointHash, Vector3 bindPoint)
        {
            if (bindWorldTransforms == null || jointLookup == null)
                return bindPoint;
            int slot = jointLookup(jointHash);
            if (slot < 0 || slot >= bindWorldTransforms.Length)
                return bindPoint;
            if (!Matrix4x4.Decompose(bindWorldTransforms[slot], out Vector3 scale, out Quaternion rot, out Vector3 pos))
                return bindPoint;
            Vector3 local = Vector3.Transform(bindPoint - pos, Quaternion.Conjugate(rot));
            return new Vector3(
                MathF.Abs(scale.X) > 1e-6f ? local.X / scale.X : 0f,
                MathF.Abs(scale.Y) > 1e-6f ? local.Y / scale.Y : 0f,
                MathF.Abs(scale.Z) > 1e-6f ? local.Z / scale.Z : 0f);
        }

        (uint Hash, Vector3 Point, float Radius) ReadEnd(ReadOnlySpan<byte> data, ref int cursor)
        {
            string name = ReadName(data, ref cursor);
            uint hash = string.IsNullOrEmpty(name) ? 0u : Fnv1a.HashLower(name);
            var point = new Vector3(ReadSingle(data, ref cursor), ReadSingle(data, ref cursor), ReadSingle(data, ref cursor));
            float radius = MathF.Max(0f, ReadSingle(data, ref cursor));
            return (hash, ToJointLocal(hash, point), radius);
        }

        uint sphereCount = ReadUInt32(bytes, ref offset);
        if (sphereCount > (uint)((bytes.Length - offset) / 20))
            throw new ArgumentOutOfRangeException(nameof(bytes), "Dynamics collider sphere count exceeds file size.");
        var spheres = new SkinDynamicsSphereCollider[sphereCount];
        for (int i = 0; i < spheres.Length; i++)
        {
            var end = ReadEnd(bytes, ref offset);
            spheres[i] = new SkinDynamicsSphereCollider(end.Hash, end.Point, end.Radius);
        }

        uint capsuleCount = ReadUInt32(bytes, ref offset);
        if (capsuleCount > (uint)((bytes.Length - offset) / 40))
            throw new ArgumentOutOfRangeException(nameof(bytes), "Dynamics collider capsule count exceeds file size.");
        var capsules = new SkinDynamicsCapsuleCollider[capsuleCount];
        for (int i = 0; i < capsules.Length; i++)
        {
            var a = ReadEnd(bytes, ref offset);
            var b = ReadEnd(bytes, ref offset);
            capsules[i] = new SkinDynamicsCapsuleCollider(a.Hash, a.Point, a.Radius, b.Hash, b.Point, b.Radius);
        }

        return new SkinDynamicsColliderSet(spheres, capsules);
    }

    /// <summary>
    /// Resolves and decodes external dynamics collider files referenced by chains in <paramref name="pose"/>.
    /// Returns <paramref name="pose"/> unchanged when no chain references an unloaded collider file.
    /// </summary>
    internal static async Task<SkinPoseDefinition> LoadCollidersAsync(
        SkinPoseDefinition pose,
        RigResource skeleton,
        MapAssetResolver assetResolver,
        string projectRoot,
        string fallbackDirectory,
        LogService logService,
        CancellationToken cancellationToken = default)
    {
        if (pose == null || pose.Chains.Count == 0 || skeleton == null)
            return pose ?? SkinPoseDefinition.Empty;

        bool needsLoad = false;
        for (int i = 0; i < pose.Chains.Count; i++)
        {
            if (pose.Chains[i].Colliders == null && !string.IsNullOrWhiteSpace(pose.Chains[i].ColliderFile))
            {
                needsLoad = true;
                break;
            }
        }
        if (!needsLoad)
            return pose;

        Matrix4x4[] bindWorlds = AnimationService.CreateBindWorldTransforms(skeleton);
        var jointLookup = new Dictionary<uint, int>(skeleton.Joints.Count);
        for (int i = 0; i < skeleton.Joints.Count; i++)
        {
            string name = skeleton.Joints[i].Name;
            if (!string.IsNullOrEmpty(name))
                jointLookup.TryAdd(Fnv1a.HashLower(name), i);
        }

        int FindJoint(uint hash) => hash != 0u && jointLookup.TryGetValue(hash, out int slot) ? slot : -1;

        var cache = new Dictionary<string, SkinDynamicsColliderSet>(StringComparer.OrdinalIgnoreCase);
        var updated = new SkinDynamicsChainDefinition[pose.Chains.Count];
        bool changed = false;

        for (int i = 0; i < pose.Chains.Count; i++)
        {
            SkinDynamicsChainDefinition chain = pose.Chains[i];
            updated[i] = chain;
            if (chain.Colliders != null || string.IsNullOrWhiteSpace(chain.ColliderFile))
                continue;

            string path = chain.ColliderFile;
            if (!cache.TryGetValue(path, out SkinDynamicsColliderSet colliders))
            {
                colliders = await TryReadColliderAssetAsync(
                    path,
                    bindWorlds,
                    FindJoint,
                    assetResolver,
                    projectRoot,
                    fallbackDirectory,
                    logService,
                    cancellationToken).ConfigureAwait(false);
                cache[path] = colliders;
            }

            if (colliders != null)
            {
                updated[i] = chain with { Colliders = colliders };
                changed = true;
            }
        }

        return changed ? pose with { Chains = updated } : pose;
    }

    private static async Task<SkinDynamicsColliderSet> TryReadColliderAssetAsync(
        string virtualPath,
        Matrix4x4[] bindWorlds,
        Func<uint, int> jointLookup,
        MapAssetResolver assetResolver,
        string projectRoot,
        string fallbackDirectory,
        LogService logService,
        CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes = null;
            string physicalPath = TryFindPhysicalColliderPath(virtualPath, projectRoot, fallbackDirectory);
            if (physicalPath != null)
            {
                bytes = await File.ReadAllBytesAsync(physicalPath, cancellationToken).ConfigureAwait(false);
            }
            else if (assetResolver != null)
            {
                MapResolvedAsset resolved = await assetResolver.ResolveReferenceAsync(
                    MapAssetReference.FromAuthoredPath(virtualPath),
                    projectRoot ?? fallbackDirectory,
                    cancellationToken).ConfigureAwait(false);
                if (resolved != null)
                    bytes = await assetResolver.ReadBytesAsync(resolved, cancellationToken).ConfigureAwait(false);
            }

            if (bytes == null || bytes.Length == 0)
                return null;

            return ReadColliderFile(bytes, bindWorlds, jointLookup);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logService?.LogWarning($"Could not load dynamics collider file '{virtualPath}': {ex.Message}");
            return null;
        }
    }

    private static string TryFindPhysicalColliderPath(string virtualPath, string projectRoot, string fallbackDirectory)
    {
        if (string.IsNullOrWhiteSpace(virtualPath))
            return null;
        if (Path.IsPathRooted(virtualPath) && File.Exists(virtualPath))
            return virtualPath;

        string relative = virtualPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            string candidate = Path.Combine(projectRoot, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        if (!string.IsNullOrWhiteSpace(fallbackDirectory))
        {
            string direct = Path.Combine(fallbackDirectory, Path.GetFileName(relative));
            if (File.Exists(direct))
                return direct;

            DirectoryInfo dir = new(fallbackDirectory);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    internal static void Solve(
        SolverSettings settings,
        double dt,
        Vec3D[] position,
        QuatD[] orientation,
        Vec3D[] restDirection,
        QuatD[] restTurn,
        double[] restLength,
        byte[] simulated,
        byte[] pinned,
        double[] radius,
        LateralLink[] links,
        StretchShearConstraint[] stretchShear,
        BendTwistConstraint[] bendTwist,
        PlacedSphere[] spheres,
        PlacedCapsule[] capsules,
        Vec3D planeOrigin,
        Vec3D planeNormal)
    {
        bool everyPass = settings.CollisionMode == 1;
        if (!everyPass)
            Collide(position, simulated, pinned, radius, spheres, capsules, planeOrigin, planeNormal);

        bool constrained = links.Length + stretchShear.Length + bendTwist.Length > 0;
        if (!constrained)
        {
            if (everyPass)
                Collide(position, simulated, pinned, radius, spheres, capsules, planeOrigin, planeNormal);
            return;
        }

        int substeps = Math.Max(settings.Substeps, 1);
        int iterations = Math.Max(settings.Iterations, 1);
        double h = dt / substeps;
        double inverseSquare = h > Epsilon ? 1d / (h * h) : 0d;

        for (int substep = 0; substep < substeps; substep++)
        {
            for (int i = 0; i < links.Length; i++)
                links[i].Lambda = 0d;
            for (int i = 0; i < stretchShear.Length; i++)
            {
                stretchShear[i].LambdaAlong = 0d;
                stretchShear[i].LambdaX = 0d;
                stretchShear[i].LambdaY = 0d;
                stretchShear[i].LambdaZ = 0d;
            }
            for (int i = 0; i < bendTwist.Length; i++)
            {
                bendTwist[i].LambdaTwist = 0d;
                bendTwist[i].LambdaX = 0d;
                bendTwist[i].LambdaY = 0d;
                bendTwist[i].LambdaZ = 0d;
            }

            double passError = 0d;
            for (int pass = 0; pass < iterations; pass++)
            {
                passError = ConstraintPass(
                    inverseSquare,
                    position,
                    orientation,
                    restDirection,
                    restTurn,
                    restLength,
                    simulated,
                    pinned,
                    links,
                    stretchShear,
                    bendTwist);
                if (everyPass)
                    Collide(position, simulated, pinned, radius, spheres, capsules, planeOrigin, planeNormal);
                if (passError < settings.Threshold)
                    break;
            }

            // Once all constraints are already satisfied within threshold and no per-pass collision
            // can perturb positions, further substeps would only apply zero deltas.
            if (!everyPass && passError < settings.Threshold)
                break;
        }
    }

    private static double ConstraintPass(
        double inverseSquare,
        Vec3D[] position,
        QuatD[] orientation,
        Vec3D[] restDirection,
        QuatD[] restTurn,
        double[] restLength,
        byte[] simulated,
        byte[] pinned,
        LateralLink[] links,
        StretchShearConstraint[] stretchShear,
        BendTwistConstraint[] bendTwist)
    {
        double error = 0d;
        for (int i = 0; i < links.Length; i++)
        {
            double e = SolveLink(ref links[i], links[i].Compliance * inverseSquare, position, simulated, pinned);
            if (e > error) error = e;
        }
        for (int i = 0; i < stretchShear.Length; i++)
        {
            double e = SolveStretchShear(ref stretchShear[i], inverseSquare, position, orientation, restDirection, restLength, simulated, pinned);
            if (e > error) error = e;
        }
        for (int i = 0; i < bendTwist.Length; i++)
        {
            double e = SolveBendTwist(ref bendTwist[i], inverseSquare, orientation, restTurn, restDirection, pinned);
            if (e > error) error = e;
        }
        return error;
    }

    private static double InverseMass(byte[] simulated, byte[] pinned, int node) =>
        pinned[node] == 1 || simulated[node] == 0 ? 0d : 1d;

    private static double SolveLink(
        ref LateralLink link,
        double alpha,
        Vec3D[] position,
        byte[] simulated,
        byte[] pinned)
    {
        Vec3D d = position[link.B] - position[link.A];
        double span = d.Length;
        double wa = InverseMass(simulated, pinned, link.A);
        double wb = InverseMass(simulated, pinned, link.B);
        double denom = wa + wb + alpha;
        if (span < Epsilon || denom == 0d) return 0d;

        double stretch = span - link.Rest;
        double delta = (-stretch - alpha * link.Lambda) / denom;
        link.Lambda += delta;

        Vec3D push = d * (delta / span);
        position[link.A] = position[link.A] - push * wa;
        position[link.B] = position[link.B] + push * wb;
        return Math.Abs(stretch);
    }

    private static double SolveStretchShear(
        ref StretchShearConstraint rod,
        double inverseSquare,
        Vec3D[] position,
        QuatD[] orientation,
        Vec3D[] restDirection,
        double[] restLength,
        byte[] simulated,
        byte[] pinned)
    {
        double rest = restLength[rod.Child];
        double wa = InverseMass(simulated, pinned, rod.Node);
        double wb = InverseMass(simulated, pinned, rod.Child);
        double wq = pinned[rod.Node] == 1 ? 0d : 1d;

        QuatD q = orientation[rod.Node];
        Vec3D e = restDirection[rod.Node];
        Vec3D local = q.Unrotate(position[rod.Child] - position[rod.Node]) - e * rest;
        double along = Vec3D.Dot(local, e);

        double stretchDenom = wa + wb + rod.Stretch * inverseSquare;
        double shearAlpha = rod.Shear * inverseSquare;
        double shearDenom = wa + wb + 4d * wq * rest * rest + shearAlpha;
        if (stretchDenom == 0d || shearDenom == 0d) return 0d;

        double stretchAlpha = rod.Stretch * inverseSquare;
        double stretchDelta = (-along - stretchAlpha * rod.LambdaAlong) / stretchDenom;
        rod.LambdaAlong += stretchDelta;

        double offX = local.X - along * e.X;
        double offY = local.Y - along * e.Y;
        double offZ = local.Z - along * e.Z;
        double across = Math.Max(Math.Abs(offX), Math.Max(Math.Abs(offY), Math.Abs(offZ)));

        double dx = (-offX - shearAlpha * rod.LambdaX) / shearDenom;
        double dy = (-offY - shearAlpha * rod.LambdaY) / shearDenom;
        double dz = (-offZ - shearAlpha * rod.LambdaZ) / shearDenom;
        rod.LambdaX += dx;
        rod.LambdaY += dy;
        rod.LambdaZ += dz;

        Vec3D localCorr = new(
            -(stretchDelta * e.X + dx),
            -(stretchDelta * e.Y + dy),
            -(stretchDelta * e.Z + dz));
        Vec3D worldCorr = q.Rotate(localCorr);
        position[rod.Node] = position[rod.Node] + worldCorr * wa;
        position[rod.Child] = position[rod.Child] - worldCorr * wb;

        if (wq > 0d)
        {
            Vec3D shearWorld = q.Rotate(new Vec3D(-dx, -dy, -dz));
            var pure = new QuatD(shearWorld.X, shearWorld.Y, shearWorld.Z, 0d);
            var negAxis = new QuatD(-e.X, -e.Y, -e.Z, 0d);
            QuatD turned = QuatD.Multiply(q, negAxis);
            QuatD dq = QuatD.Multiply(pure, turned);
            double factor = 2d * wq * rest;
            orientation[rod.Node] = new QuatD(
                q.X + factor * dq.X,
                q.Y + factor * dq.Y,
                q.Z + factor * dq.Z,
                q.W + factor * dq.W).Normalized();
        }

        return Math.Max(Math.Abs(along), across);
    }

    private static double SolveBendTwist(
        ref BendTwistConstraint turn,
        double inverseSquare,
        QuatD[] orientation,
        QuatD[] restTurn,
        Vec3D[] restDirection,
        byte[] pinned)
    {
        double w0 = pinned[turn.Parent] == 1 ? 0d : 1d;
        double w1 = pinned[turn.Node] == 1 ? 0d : 1d;
        double weight = w0 + w1;
        if (weight == 0d) return 0d;

        QuatD q0 = orientation[turn.Parent];
        QuatD q1 = orientation[turn.Node];
        QuatD rest = restTurn[turn.Node];
        QuatD omega = QuatD.Relative(q0, q1);

        double apart =
            (omega.X - rest.X) * (omega.X - rest.X) +
            (omega.Y - rest.Y) * (omega.Y - rest.Y) +
            (omega.Z - rest.Z) * (omega.Z - rest.Z) +
            (omega.W - rest.W) * (omega.W - rest.W);
        double together =
            (omega.X + rest.X) * (omega.X + rest.X) +
            (omega.Y + rest.Y) * (omega.Y + rest.Y) +
            (omega.Z + rest.Z) * (omega.Z + rest.Z) +
            (omega.W + rest.W) * (omega.W + rest.W);
        double sign = apart > together ? 1d : -1d;

        double ox = omega.X + sign * rest.X;
        double oy = omega.Y + sign * rest.Y;
        double oz = omega.Z + sign * rest.Z;

        Vec3D e = restDirection[turn.Parent];
        double about = ox * e.X + oy * e.Y + oz * e.Z;
        double twistAlpha = turn.Twist * inverseSquare;
        double bendAlpha = turn.Bend * inverseSquare;

        double twistDelta = (-about - twistAlpha * turn.LambdaTwist) / (weight + twistAlpha);
        turn.LambdaTwist += twistDelta;

        double offX = ox - about * e.X;
        double offY = oy - about * e.Y;
        double offZ = oz - about * e.Z;
        double across = Math.Max(Math.Abs(offX), Math.Max(Math.Abs(offY), Math.Abs(offZ)));

        double bx = (-offX - bendAlpha * turn.LambdaX) / (weight + bendAlpha);
        double by = (-offY - bendAlpha * turn.LambdaY) / (weight + bendAlpha);
        double bz = (-offZ - bendAlpha * turn.LambdaZ) / (weight + bendAlpha);
        turn.LambdaX += bx;
        turn.LambdaY += by;
        turn.LambdaZ += bz;

        var pure = new QuatD(
            -(twistDelta * e.X + bx),
            -(twistDelta * e.Y + by),
            -(twistDelta * e.Z + bz),
            0d);

        QuatD dq0 = QuatD.Multiply(q1, pure);
        QuatD dq1 = QuatD.Multiply(q0, pure);
        if (w0 > 0d)
        {
            orientation[turn.Parent] = new QuatD(
                q0.X + w0 * dq0.X,
                q0.Y + w0 * dq0.Y,
                q0.Z + w0 * dq0.Z,
                q0.W + w0 * dq0.W).Normalized();
        }
        if (w1 > 0d)
        {
            orientation[turn.Node] = new QuatD(
                q1.X - w1 * dq1.X,
                q1.Y - w1 * dq1.Y,
                q1.Z - w1 * dq1.Z,
                q1.W - w1 * dq1.W).Normalized();
        }

        return Math.Max(Math.Abs(about), across);
    }

    internal static void Collide(
        Vec3D[] position,
        byte[] simulated,
        byte[] pinned,
        double[] radius,
        PlacedSphere[] spheres,
        PlacedCapsule[] capsules,
        Vec3D planeOrigin,
        Vec3D planeNormal)
    {
        for (int node = 0; node < position.Length; node++)
        {
            double r = radius[node];
            if (simulated[node] == 0 || pinned[node] == 1 || r <= 0d)
                continue;

            Vec3D p = position[node];
            for (int i = 0; i < spheres.Length; i++)
                p = PushOut(p, spheres[i].Center, spheres[i].Radius + r);

            for (int i = 0; i < capsules.Length; i++)
            {
                PlacedCapsule cap = capsules[i];
                Vec3D ab = cap.EndB - cap.EndA;
                double span = ab.LengthSquared;
                double t = cap.RadiusB > cap.RadiusA ? 1d : 0d;
                if (span > Epsilon)
                    t = Math.Clamp(Vec3D.Dot(p - cap.EndA, ab) / span, 0d, 1d);
                Vec3D nearest = cap.EndA + ab * t;
                double capRadius = (1d - t) * cap.RadiusA + t * cap.RadiusB + r;
                p = PushOut(p, nearest, capRadius);
            }

            double depth = r - Vec3D.Dot(p - planeOrigin, planeNormal);
            if (depth > 0d)
                p = p + planeNormal * depth;

            position[node] = p;
        }
    }

    private static Vec3D PushOut(Vec3D p, Vec3D center, double reach)
    {
        Vec3D d = p - center;
        double sq = d.LengthSquared;
        if (sq >= reach * reach)
            return p;
        if (sq <= Epsilon)
            return new Vec3D(center.X, center.Y + reach, center.Z);
        double scale = reach / Math.Sqrt(sq);
        return center + d * scale;
    }
}
