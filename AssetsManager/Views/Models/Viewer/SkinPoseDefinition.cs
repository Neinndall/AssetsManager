using System;
using System.Collections.Generic;
using System.Numerics;

namespace AssetsManager.Views.Models.Viewer;

/// <summary>Authored pose modifiers and attachment points, independent of GPU resources.</summary>
internal sealed record SkinPoseDefinition
{
    internal static readonly SkinPoseDefinition Empty = new();
    internal IReadOnlyList<SkinSpringDefinition> Springs { get; init; } = Array.Empty<SkinSpringDefinition>();
    internal IReadOnlyList<SkinSocketDefinition> Sockets { get; init; } = Array.Empty<SkinSocketDefinition>();
    internal IReadOnlyList<SkinConformDefinition> Conforms { get; init; } = Array.Empty<SkinConformDefinition>();
    internal IReadOnlyList<SkinOrientationDefinition> Orientations { get; init; } = Array.Empty<SkinOrientationDefinition>();
    internal IReadOnlyList<SkinDynamicsChainDefinition> Chains { get; init; } = Array.Empty<SkinDynamicsChainDefinition>();
    internal IReadOnlyList<uint> UnsupportedClasses { get; init; } = Array.Empty<uint>();
    internal bool HasDynamics => Springs.Count + Conforms.Count + Orientations.Count + Chains.Count > 0;
}

internal sealed record SkinSpringDefinition(uint Name, uint Joint, float Mass = 0.1f,
    float Stiffness = 2.5f, float Damping = 1f, bool DoTranslation = false, bool DoRotation = false,
    float MaxDistance = 0f, float MaxAngle = 0f, bool Invert = false, bool DefaultOn = true);

internal enum SkinSocketKind { Joint, World, Unsupported }

internal sealed record SkinSocketDefinition(string Name, SkinSocketKind Kind, uint Parent,
    Vector3 Position, Vector3 Rotation = default, Vector3 FreezePosition = default,
    Vector3 FreezeRotation = default);

internal sealed record SkinExtraConformChain(uint Start, uint End, float RightBias);

internal sealed record SkinConformDefinition(uint Start, uint End, uint Mask, float MaxAngle = 65f,
    float Damping = 10f, float Frequency = 10f, float VelocityMultiplier = -0.5f,
    bool OnlyInTurns = false, float ActivationAngle = 0.5f, float ActivationDistance = 200f,
    float BlendDistance = 400f)
{
    internal IReadOnlyList<SkinExtraConformChain> ExtraChains { get; init; } = Array.Empty<SkinExtraConformChain>();
}

internal sealed record SkinOrientationDefinition(IReadOnlyList<uint> Joints, uint SourceClass,
    Vector3? ConstantSource, byte OrientationType = 0, byte PlaneConstraint = 1,
    byte TiltAxis = 0, byte AimAxis = 3, bool AimNegated = true, bool Flipped = false,
    float MaxAngle = 180f, bool DefaultOn = true);

internal sealed record SkinDynamicsCurveKeys(
    IReadOnlyList<float> Times,
    IReadOnlyList<float> Values,
    IReadOnlyList<byte> Modes);

internal sealed record SkinDynamicsScaledCurve(float Value, bool UseCurve = true, SkinDynamicsCurveKeys Curve = null)
{
    internal static SkinDynamicsScaledCurve Constant(float value) => new(value, false, null);
}

internal sealed record SkinDynamicsChainProperties(
    bool UseRodPhysics = false,
    SkinDynamicsScaledCurve Damping = null,
    SkinDynamicsScaledCurve Attraction = null,
    SkinDynamicsScaledCurve Radius = null,
    SkinDynamicsScaledCurve Envelope = null,
    SkinDynamicsScaledCurve LimitAngle = null,
    SkinDynamicsScaledCurve Stretch = null,
    SkinDynamicsScaledCurve RodBend = null,
    SkinDynamicsScaledCurve RodTwist = null,
    SkinDynamicsScaledCurve RodStretch = null,
    SkinDynamicsScaledCurve RodShear = null)
{
    internal static readonly SkinDynamicsChainProperties Default = new();
    internal SkinDynamicsScaledCurve EffectiveDamping => Damping ?? SkinDynamicsScaledCurve.Constant(0.5f);
    internal SkinDynamicsScaledCurve EffectiveAttraction => Attraction ?? SkinDynamicsScaledCurve.Constant(0.5f);
    internal SkinDynamicsScaledCurve EffectiveRadius => Radius ?? SkinDynamicsScaledCurve.Constant(5f);
    internal SkinDynamicsScaledCurve EffectiveEnvelope => Envelope ?? SkinDynamicsScaledCurve.Constant(1f);
    internal SkinDynamicsScaledCurve EffectiveLimitAngle => LimitAngle ?? SkinDynamicsScaledCurve.Constant(180f);
    internal SkinDynamicsScaledCurve EffectiveStretch => Stretch ?? SkinDynamicsScaledCurve.Constant(0f);
    internal SkinDynamicsScaledCurve EffectiveRodBend => RodBend ?? SkinDynamicsScaledCurve.Constant(1f);
    internal SkinDynamicsScaledCurve EffectiveRodTwist => RodTwist ?? SkinDynamicsScaledCurve.Constant(1f);
    internal SkinDynamicsScaledCurve EffectiveRodStretch => RodStretch ?? SkinDynamicsScaledCurve.Constant(1f);
    internal SkinDynamicsScaledCurve EffectiveRodShear => RodShear ?? SkinDynamicsScaledCurve.Constant(1f);
}

internal sealed record SkinDynamicsTreeDefinition(uint Root, IReadOnlyList<uint> Excluded = null)
{
    internal IReadOnlyList<uint> EffectiveExcluded => Excluded ?? Array.Empty<uint>();
}

internal sealed record SkinDynamicsTreeGroupDefinition(
    IReadOnlyList<SkinDynamicsTreeDefinition> Trees,
    SkinDynamicsChainProperties Properties = null,
    bool SharedCurveLength = false,
    bool LateralLinks = false,
    byte LateralLinkMaterial = 2,
    bool RestLengthFromPose = true,
    bool TipsWithoutRadius = false)
{
    internal SkinDynamicsChainProperties EffectiveProperties => Properties ?? SkinDynamicsChainProperties.Default;
}

internal sealed record SkinDynamicsSphereCollider(uint JointHash, Vector3 Center, float Radius);

internal sealed record SkinDynamicsCapsuleCollider(
    uint JointAHash,
    Vector3 EndA,
    float RadiusA,
    uint JointBHash,
    Vector3 EndB,
    float RadiusB);

internal sealed record SkinDynamicsColliderSet(
    IReadOnlyList<SkinDynamicsSphereCollider> Spheres,
    IReadOnlyList<SkinDynamicsCapsuleCollider> Capsules);

internal sealed record SkinDynamicsChainDefinition(
    bool DefaultOn = true,
    float GlobalEnvelope = 1f,
    float GravityScale = 1f,
    Vector3? GravityOverride = null,
    string ColliderFile = null,
    IReadOnlyList<SkinDynamicsTreeGroupDefinition> Groups = null,
    SkinDynamicsColliderSet Colliders = null)
{
    internal IReadOnlyList<SkinDynamicsTreeGroupDefinition> EffectiveGroups =>
        Groups ?? Array.Empty<SkinDynamicsTreeGroupDefinition>();
}
