using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using AssetsManager.Services.Viewer.Animation;
using AssetsManager.Services.Viewer.Resolvers;
using AssetsManager.Services.Viewer.Vfx.Parsing;
using AssetsManager.Views.Models.Viewer;
using Avalonia.Media.Imaging;
using LeagueToolkit.Core.Animation;
using LeagueToolkit.Core.Animation.Builders;
using LeagueToolkit.Core.Meta;
using LeagueToolkit.Core.Meta.Properties;
using LeagueToolkit.Hashing;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Viewer;

public sealed class SkinDynamicsChainTests
{
    private static uint H(string name) => Fnv1a.HashLower(name);
    private static BinTreeStruct Struct(string field, string type, params BinTreeProperty[] fields) => new(H(field), H(type), fields);
    private static BinTreeContainer List(string name, BinPropertyType type, params BinTreeProperty[] values) => new(H(name), type, values);

    [Fact]
    public void ReaderParsesFullDynamicsChainDefinitionAndSanitizesDefaults()
    {
        var curve = Struct("Curve", "CurveFloat",
            List("times", BinPropertyType.F32, new BinTreeF32(0, 0f), new BinTreeF32(0, 1f)),
            List("values", BinPropertyType.F32, new BinTreeF32(0, 0.25f), new BinTreeF32(0, 1f)),
            List("InterpModes", BinPropertyType.U8, new BinTreeU8(0, 0)));

        var properties = Struct("ChainProperties", "DynamicsChainProperties",
            new BinTreeBool(H("UseRodPhysics"), true),
            Struct("Damping", "CurveScaledFloat", new BinTreeF32(H("value"), 0.35f), new BinTreeBool(H("UseCurve"), false)),
            Struct("AnimPoseAttraction", "CurveScaledFloat", new BinTreeF32(H("value"), 0.8f), new BinTreeBool(H("UseCurve"), true), curve),
            Struct("JointRadius", "CurveScaledFloat", new BinTreeF32(H("value"), 7.5f), new BinTreeBool(H("UseCurve"), false)),
            Struct("LimitAngle", "CurveScaledFloat", new BinTreeF32(H("value"), 45f), new BinTreeBool(H("UseCurve"), false)),
            Struct("RodBendStiffness", "CurveScaledFloat", new BinTreeF32(H("value"), 0.6f), new BinTreeBool(H("UseCurve"), false)));

        var group = Struct("", "DynamicsJointTreeGroupData",
            List("JointTrees", BinPropertyType.Struct,
                Struct("", "DynamicsJointTreeData",
                    new BinTreeString(H("RootJointName"), "Cape_0"),
                    List("ExcludeJointNames", BinPropertyType.String, new BinTreeString(0, "Cape_Tip")))),
            properties,
            new BinTreeBool(0x04e1a2c8u, true),
            new BinTreeBool(H("GenerateLateralLinks"), true),
            new BinTreeU8(H("LateralLinkMaterial"), 4),
            new BinTreeBool(0x56670932u, false),
            new BinTreeBool(0x23382109u, true));

        var modifier = Struct("", "DynamicsChainRigPoseModifierData",
            new BinTreeBool(H("DefaultOn"), false),
            new BinTreeF32(H("GlobalEnvelope"), 0.75f),
            Struct("PhysicsSimLocalSettings", "PhysicsSimLocalSettings",
                new BinTreeF32(H("GravityScale"), 0.5f),
                new BinTreeOptional(H("GravityOverride"), new BinTreeVector3(0, new Vector3(0f, -500f, 10f)))),
            new BinTreeString(0xbb1d1aacu, "assets/characters/test/colliders.bin"),
            List("JointTreeGroups", BinPropertyType.Struct, group));

        var mesh = Struct("skinMeshProperties", "SkinMeshDataProperties",
            List("rigPoseModifierData", BinPropertyType.Struct, modifier));

        SkinPoseDefinition definition = SkinPoseReader.Read(mesh);
        SkinDynamicsChainDefinition chain = Assert.Single(definition.Chains);
        Assert.False(chain.DefaultOn);
        Assert.Equal(0.75f, chain.GlobalEnvelope);
        Assert.Equal(0.5f, chain.GravityScale);
        Assert.Equal(new Vector3(0f, -500f, 10f), chain.GravityOverride);
        Assert.Equal("assets/characters/test/colliders.bin", chain.ColliderFile);
        Assert.True(definition.HasDynamics);

        SkinDynamicsTreeGroupDefinition parsedGroup = Assert.Single(chain.Groups);
        Assert.True(parsedGroup.SharedCurveLength);
        Assert.True(parsedGroup.LateralLinks);
        Assert.Equal((byte)4, parsedGroup.LateralLinkMaterial);
        Assert.False(parsedGroup.RestLengthFromPose);
        Assert.True(parsedGroup.TipsWithoutRadius);
        Assert.True(parsedGroup.EffectiveProperties.UseRodPhysics);
        Assert.Equal(0.35f, parsedGroup.EffectiveProperties.EffectiveDamping.Value);
        Assert.False(parsedGroup.EffectiveProperties.EffectiveDamping.UseCurve);
        Assert.NotNull(parsedGroup.EffectiveProperties.EffectiveAttraction.Curve);
        Assert.Equal(45f, parsedGroup.EffectiveProperties.EffectiveLimitAngle.Value);
        Assert.Equal(0.6f, parsedGroup.EffectiveProperties.EffectiveRodBend.Value);
        Assert.Equal(1f, parsedGroup.EffectiveProperties.EffectiveEnvelope.Value); // Default when omitted.

        SkinDynamicsTreeDefinition parsedTree = Assert.Single(parsedGroup.Trees);
        Assert.Equal(H("Cape_0"), parsedTree.Root);
        Assert.Equal(H("Cape_Tip"), Assert.Single(parsedTree.EffectiveExcluded));
    }

    [Fact]
    public void CurveEvaluatorMatchesLinearSteppedCubicAndClampingRules()
    {
        var linear = new SkinDynamicsCurveKeys(new[] { 0f, 1f }, new[] { 0.2f, 0.8f }, new byte[] { 0 });
        Assert.Equal(0.2d, SkinDynamicsChainSolver.SampleCurve(linear, -0.5d), 6);
        Assert.Equal(0.5d, SkinDynamicsChainSolver.SampleCurve(linear, 0.5d), 6);
        Assert.Equal(0.8d, SkinDynamicsChainSolver.SampleCurve(linear, 2.0d), 6);

        var stepped = new SkinDynamicsCurveKeys(new[] { 0f, 0.5f, 1f }, new[] { 0.1f, 0.9f, 1.0f }, new byte[] { 1, 0 });
        Assert.Equal(0.1d, SkinDynamicsChainSolver.SampleCurve(stepped, 0.49d), 6);
        Assert.Equal(0.95d, SkinDynamicsChainSolver.SampleCurve(stepped, 0.75d), 6);

        // Cubic span with zero slopes: symmetric smoothstep from 0 to 1 hits 0.5 at midpoint.
        var cubic = new SkinDynamicsCurveKeys(new[] { 0f, 1f }, new[] { 0f, 0f, 0f, 1f }, new byte[] { 2 });
        Assert.Equal(0.5d, SkinDynamicsChainSolver.SampleCurve(cubic, 0.5d), 6);
        Assert.Equal(0.15625d, SkinDynamicsChainSolver.SampleCurve(cubic, 0.25d), 6);

        Assert.Equal(0d, SkinDynamicsChainSolver.StretchCompliance(1d), 10);
        Assert.True(SkinDynamicsChainSolver.StretchCompliance(0d) > 0.09d);
        Assert.Equal(0d, SkinDynamicsChainSolver.BendCompliance(1d, 10d), 6);
        Assert.Equal(1e-6, SkinDynamicsChainSolver.LinkCompliance(2), 12);
    }

    [Fact]
    public void ColliderFileReaderParsesSpheresAndCapsulesIntoJointLocalFrameAndRejectsTruncated()
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0u);
            writer.Write(0u);
            // 1 sphere on "Spine" at world (10, 20, 30), radius 5
            writer.Write(1u);
            WriteColliderEnd(writer, "Spine", 10f, 20f, 30f, 5f);
            // 1 capsule between "Spine" and "Head"
            writer.Write(1u);
            WriteColliderEnd(writer, "Spine", 10f, 25f, 30f, 4f);
            WriteColliderEnd(writer, "Head", 10f, 35f, 30f, 3f);
        }

        Matrix4x4[] bindWorlds =
        {
            Matrix4x4.CreateTranslation(10f, 20f, 30f), // Spine
            Matrix4x4.CreateTranslation(10f, 30f, 30f)  // Head
        };
        int Lookup(uint hash) => hash == H("Spine") ? 0 : hash == H("Head") ? 1 : -1;

        SkinDynamicsColliderSet parsed = SkinDynamicsChainSolver.ReadColliderFile(ms.ToArray(), bindWorlds, Lookup);
        SkinDynamicsSphereCollider sphere = Assert.Single(parsed.Spheres);
        Assert.Equal(H("Spine"), sphere.JointHash);
        Assert.True(Vector3.Distance(Vector3.Zero, sphere.Center) < 1e-4f);
        Assert.Equal(5f, sphere.Radius);

        SkinDynamicsCapsuleCollider capsule = Assert.Single(parsed.Capsules);
        Assert.True(Vector3.Distance(new Vector3(0f, 5f, 0f), capsule.EndA) < 1e-4f);
        Assert.True(Vector3.Distance(new Vector3(0f, 5f, 0f), capsule.EndB) < 1e-4f);
        Assert.Equal(4f, capsule.RadiusA);
        Assert.Equal(3f, capsule.RadiusB);

        Assert.Throws<ArgumentOutOfRangeException>(() => SkinDynamicsChainSolver.ReadColliderFile(new byte[10]));
    }

    [Fact]
    public void ParticleChainSagsUnderGravityPreservesRestLengthAndRespectsConeAndExcludedSubtree()
    {
        // Chain extending horizontally along +X: Root(0) -> Mid(1) -> Tip(2) -> Excluded(3)
        int[] parents = { -1, 0, 1, 2 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] locals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] worlds = ComposeWorlds(parents, locals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Mid") ? 1 : hash == H("Tip") ? 2 : hash == H("Excluded") ? 3 : -1;

        var props = new SkinDynamicsChainProperties(
            UseRodPhysics: false,
            Damping: SkinDynamicsScaledCurve.Constant(1.5f), // Out-of-range damping must clamp safely to 1.0, never flip sign.
            Attraction: SkinDynamicsScaledCurve.Constant(0f),
            Radius: SkinDynamicsScaledCurve.Constant(0f),
            Envelope: SkinDynamicsScaledCurve.Constant(1f),
            LimitAngle: SkinDynamicsScaledCurve.Constant(30f),
            Stretch: SkinDynamicsScaledCurve.Constant(0f));

        var chainDef = new SkinDynamicsChainDefinition(
            DefaultOn: true,
            GlobalEnvelope: 1f,
            GravityScale: 1f,
            Groups: new[]
            {
                new SkinDynamicsTreeGroupDefinition(
                    new[] { new SkinDynamicsTreeDefinition(H("Root"), new[] { H("Excluded") }) },
                    props)
            });

        var runtime = new SkinDynamicsChainRuntime(chainDef, parents, Lookup, bindLocals, worlds);
        Assert.Equal(new[] { 1, 2 }, runtime.AffectedSlots); // Root pinned, Excluded omitted.

        for (int step = 0; step < 30; step++)
            runtime.Step(worlds, Matrix4x4.Identity, 1d / 60d);

        var outputLocals = (Matrix4x4[])locals.Clone();
        runtime.WriteInto(worlds, 1d, outputLocals);
        Matrix4x4[] outputWorlds = ComposeWorlds(parents, outputLocals);

        // Gravity pulls Mid and Tip downward (-Y), while keeping bone length ~10 and angle <= 30 deg.
        Vector3 rootPos = outputWorlds[0].Translation;
        Vector3 midPos = outputWorlds[1].Translation;
        Vector3 tipPos = outputWorlds[2].Translation;
        Assert.True(midPos.Y < rootPos.Y - 1f, $"Expected Mid to sag under gravity: rootY={rootPos.Y}, midY={midPos.Y}");
        Assert.InRange(Vector3.Distance(rootPos, midPos), 9.9f, 10.1f);
        Assert.InRange(Vector3.Distance(midPos, tipPos), 9.9f, 10.1f);

        Vector3 dir0 = Vector3.Normalize(midPos - rootPos);
        float angleDeg = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitX, dir0), -1f, 1f)) * (180f / MathF.PI);
        Assert.InRange(angleDeg, 1f, 30.5f);
    }

    [Fact]
    public void CosseratRodPhysicsHoldsStiffRodStraightAndBendsWhenFlexible()
    {
        int[] parents = { -1, 0, 1 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] locals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] worlds = ComposeWorlds(parents, locals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Mid") ? 1 : hash == H("Tip") ? 2 : -1;

        float SimulateTipY(float bendStiffness)
        {
            var props = new SkinDynamicsChainProperties(
                UseRodPhysics: true,
                Damping: SkinDynamicsScaledCurve.Constant(0.2f),
                Attraction: SkinDynamicsScaledCurve.Constant(0f),
                Radius: SkinDynamicsScaledCurve.Constant(0f),
                Envelope: SkinDynamicsScaledCurve.Constant(1f),
                LimitAngle: SkinDynamicsScaledCurve.Constant(180f),
                RodBend: SkinDynamicsScaledCurve.Constant(bendStiffness),
                RodTwist: SkinDynamicsScaledCurve.Constant(bendStiffness),
                RodStretch: SkinDynamicsScaledCurve.Constant(1f),
                RodShear: SkinDynamicsScaledCurve.Constant(1f));
            var def = new SkinDynamicsChainDefinition(
                Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, props) });
            var runtime = new SkinDynamicsChainRuntime(def, parents, Lookup, bindLocals, worlds);
            for (int step = 0; step < 20; step++)
                runtime.Step(worlds, Matrix4x4.Identity, 1d / 60d);

            var outLocals = (Matrix4x4[])locals.Clone();
            runtime.WriteInto(worlds, 1d, outLocals);
            Matrix4x4[] outWorlds = ComposeWorlds(parents, outLocals);
            Assert.True(float.IsFinite(outWorlds[2].Translation.Y));
            Assert.InRange(Vector3.Distance(outWorlds[0].Translation, outWorlds[1].Translation), 9.5f, 10.5f);
            return outWorlds[2].Translation.Y;
        }

        float stiffTipY = SimulateTipY(1.0f);
        float softTipY = SimulateTipY(0.0f);
        Assert.True(softTipY < stiffTipY - 0.5f, $"Expected flexible rod ({softTipY:F2}) to droop further than stiff rod ({stiffTipY:F2}).");
    }

    [Fact]
    public void CollidersPushParticlesOutOfSphereCapsuleAndGroundPlane()
    {
        // Foot joint sits at Y=0 (lowest bind Y = ground plane), Root at Y=10, Tip starts at Y=2.
        int[] fullParents = { -1, 0, -1, -1 };
        Vector3[] fullBind = { new(0f, 10f, 0f), new(0f, -8f, 0f), new(0f, 0f, 0f), new(0f, 4f, 0f) };
        Matrix4x4[] fullLocals = fullBind.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] fullWorlds = ComposeWorlds(fullParents, fullLocals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Tip") ? 1 : hash == H("Foot") ? 2 : hash == H("Hip") ? 3 : -1;

        var props = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0.5f),
            Attraction: SkinDynamicsScaledCurve.Constant(0f),
            Radius: SkinDynamicsScaledCurve.Constant(3f),
            Stretch: SkinDynamicsScaledCurve.Constant(1f));

        // 1. Ground plane at Y=0 + particle radius 3 keeps Tip >= Y=3.0 under gravity.
        var groundDef = new SkinDynamicsChainDefinition(
            Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, props) });
        var groundRt = new SkinDynamicsChainRuntime(groundDef, fullParents, Lookup, fullBind, fullWorlds);
        for (int step = 0; step < 20; step++)
            groundRt.Step(fullWorlds, Matrix4x4.Identity, 1d / 60d);
        var groundLocals = (Matrix4x4[])fullLocals.Clone();
        groundRt.WriteInto(fullWorlds, 1d, groundLocals);
        Matrix4x4[] groundWorlds = ComposeWorlds(fullParents, groundLocals);
        Assert.True(groundWorlds[1].Translation.Y >= 2.95f, $"Tip penetrated ground plane: Y={groundWorlds[1].Translation.Y:F2}");

        // 2. Sphere collider at (0, 2, 0) with radius 5 + particle radius 3 pushes Tip to distance >= 8.
        var sphereColliders = new SkinDynamicsColliderSet(
            new[] { new SkinDynamicsSphereCollider(H("Foot"), new Vector3(0f, 2f, 0f), 5f) },
            Array.Empty<SkinDynamicsCapsuleCollider>());
        var sphereDef = groundDef with { GravityScale = 0f, Colliders = sphereColliders };
        var sphereRt = new SkinDynamicsChainRuntime(sphereDef, fullParents, Lookup, fullBind, fullWorlds);
        sphereRt.Step(fullWorlds, Matrix4x4.Identity, 1d / 60d);
        var sphereLocals = (Matrix4x4[])fullLocals.Clone();
        sphereRt.WriteInto(fullWorlds, 1d, sphereLocals);
        Matrix4x4[] sphereWorlds = ComposeWorlds(fullParents, sphereLocals);
        Assert.True(Vector3.Distance(sphereWorlds[1].Translation, new Vector3(0f, 2f, 0f)) >= 7.95f,
            $"Tip stayed inside sphere collider: pos={sphereWorlds[1].Translation}");

        // 3. Tapered capsule collider between Foot(0,0,0, r=4) and Hip(0,4,0, r=6) pushes Tip(0,2,0) out to radius >= 5+3=8.
        var capColliders = new SkinDynamicsColliderSet(
            Array.Empty<SkinDynamicsSphereCollider>(),
            new[] { new SkinDynamicsCapsuleCollider(H("Foot"), Vector3.Zero, 4f, H("Hip"), Vector3.Zero, 6f) });
        var capDef = groundDef with { GravityScale = 0f, Colliders = capColliders };
        var capRt = new SkinDynamicsChainRuntime(capDef, fullParents, Lookup, fullBind, fullWorlds);
        capRt.Step(fullWorlds, Matrix4x4.Identity, 1d / 60d);
        var capLocals = (Matrix4x4[])fullLocals.Clone();
        capRt.WriteInto(fullWorlds, 1d, capLocals);
        Matrix4x4[] capWorlds = ComposeWorlds(fullParents, capLocals);
        Assert.True(Vector3.Distance(capWorlds[1].Translation, new Vector3(0f, 2f, 0f)) >= 7.95f,
            $"Tip stayed inside tapered capsule collider: pos={capWorlds[1].Translation}");
    }

    [Fact]
    public void LateralLinksTieAdjacentTreesTogetherAtMatchingDepth()
    {
        // Two parallel strands at Z=0 and Z=10; move second root to Z=30 to stretch lateral link.
        int[] parents = { -1, 0, -1, 2 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(0f, -10f, 0f), new(0f, 100f, 10f), new(0f, -10f, 0f) };
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, bindLocals.Select(Matrix4x4.CreateTranslation).ToArray());

        Matrix4x4[] stretchedLocals =
        {
            Matrix4x4.CreateTranslation(0f, 100f, 0f),
            Matrix4x4.CreateTranslation(0f, -10f, 0f),
            Matrix4x4.CreateTranslation(0f, 100f, 30f),
            Matrix4x4.CreateTranslation(0f, -10f, 0f)
        };
        Matrix4x4[] stretchedWorlds = ComposeWorlds(parents, stretchedLocals);
        int Lookup(uint hash) => hash == H("A0") ? 0 : hash == H("A1") ? 1 : hash == H("B0") ? 2 : hash == H("B1") ? 3 : -1;

        var props = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0.5f),
            Attraction: SkinDynamicsScaledCurve.Constant(0f),
            Radius: SkinDynamicsScaledCurve.Constant(0f),
            Stretch: SkinDynamicsScaledCurve.Constant(1f));
        var def = new SkinDynamicsChainDefinition(
            GravityScale: 0f,
            Groups: new[]
            {
                new SkinDynamicsTreeGroupDefinition(
                    new[] { new SkinDynamicsTreeDefinition(H("A0")), new SkinDynamicsTreeDefinition(H("B0")) },
                    props,
                    LateralLinks: true,
                    LateralLinkMaterial: 0) // Stiffest concrete compliance
            });

        var runtime = new SkinDynamicsChainRuntime(def, parents, Lookup, bindLocals, bindWorlds);
        runtime.Step(stretchedWorlds, Matrix4x4.Identity, 1d / 60d);

        var outLocals = (Matrix4x4[])stretchedLocals.Clone();
        runtime.WriteInto(stretchedWorlds, 1d, outLocals);
        Matrix4x4[] outWorlds = ComposeWorlds(parents, outLocals);
        float tipDistance = Vector3.Distance(outWorlds[1].Translation, outWorlds[3].Translation);
        Assert.True(tipDistance < 12f, $"Lateral link failed to pull tips near bind distance 10: actual={tipDistance:F2}");
    }

    [Fact]
    public void PoseRuntimeBakesStationaryChainDeterministicallyAndStepsLiveAtFixedRateAcrossRefreshRates()
    {
        int[] parents = { -1, 0, 1 };
        int[] order = { 0, 1, 2 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Mid") ? 1 : hash == H("Tip") ? 2 : -1;

        var props = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0.3f),
            Attraction: SkinDynamicsScaledCurve.Constant(0.1f),
            Radius: SkinDynamicsScaledCurve.Constant(0f));
        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    DefaultOn: true,
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, props) })
            }
        };

        void SampleClip(float time, Matrix4x4[] into)
        {
            baseLocals.CopyTo(into, 0);
            into[0] = Matrix4x4.CreateTranslation(0f, 100f + MathF.Sin(time * MathF.Tau) * 5f, 0f);
        }

        // 1. Stationary baked pass is deterministic across arbitrary seeks.
        var runtimeA = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var locals1 = new Matrix4x4[3];
        var worlds1 = new Matrix4x4[3];
        SampleClip(0.5f, locals1);
        runtimeA.Advance(0.5f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtimeA.ApplyPost(0.5f, locals1, worlds1, 1f, "clipA", SampleClip);

        var locals2 = new Matrix4x4[3];
        var worlds2 = new Matrix4x4[3];
        SampleClip(0.5f, locals2);
        runtimeA.Advance(0.5f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtimeA.ApplyPost(0.5f, locals2, worlds2, 1f, "clipA", SampleClip);

        Assert.True(worlds1[2].Translation.Y < worlds1[0].Translation.Y - 1f);
        Assert.Equal(worlds1[2].Translation.Y, worlds2[2].Translation.Y, 4);

        // 2. Live mode uses a fixed 60 Hz accumulator so 60 Hz and 165 Hz frame cadence produce consistent physics.
        Vector3 RunLiveAtRate(int hz)
        {
            var rt = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
            var l = new Matrix4x4[3];
            var w = new Matrix4x4[3];
            float dt = 1f / hz;
            for (int frame = 0; frame <= hz / 2; frame++)
            {
                float t = frame * dt;
                Matrix4x4 root = Matrix4x4.CreateTranslation(t * 200f, 0f, 0f);
                SampleClip(t, l);
                rt.Advance(t, root, dt, 1f);
                rt.ApplyPost(t, l, w, 1f, "clipA", SampleClip);
            }
            return w[2].Translation;
        }

        Vector3 tip30 = RunLiveAtRate(30);
        Vector3 tip60 = RunLiveAtRate(60);
        Vector3 tip144 = RunLiveAtRate(144);
        Vector3 tip165 = RunLiveAtRate(165);
        Assert.True(Vector3.Distance(tip60, tip30) < 2.0f,
            $"Live DynamicsChain diverged between 60 Hz ({tip60}) and 30 Hz ({tip30}).");
        Assert.True(Vector3.Distance(tip60, tip144) < 2.0f,
            $"Live DynamicsChain diverged between 60 Hz ({tip60}) and 144 Hz ({tip144}).");
        Assert.True(Vector3.Distance(tip60, tip165) < 2.0f,
            $"Live DynamicsChain diverged between 60 Hz ({tip60}) and 165 Hz ({tip165}).");
    }

    [Fact]
    public void AnimationParserReadsDynamicsChainBlendEventAndCueTogglesChainWeight()
    {
        var clipEvent = new BinTreeStruct(0, H("DynamicsChainBlendEventData"), new BinTreeProperty[]
        {
            new BinTreeF32(H("mStartFrame"), 6f),
            new BinTreeF32(H("mEndFrame"), 18f),
            new BinTreeF32(H("BlendFromDefaultDuration"), 0.1f),
            new BinTreeF32(H("BlendToDefaultDuration"), 0.2f)
        });
        var eventMap = new BinTreeMap(H("mEventDataMap"), BinPropertyType.Hash, BinPropertyType.Struct,
            new[] { new KeyValuePair<BinTreeProperty, BinTreeProperty>(new BinTreeHash(0, H("ChainOff")), clipEvent) });
        var clipMap = new BinTreeMap(H("mClipDataMap"), BinPropertyType.Hash, BinPropertyType.Struct,
            new[] { new KeyValuePair<BinTreeProperty, BinTreeProperty>(new BinTreeHash(0, H("Idle1")), Struct("", "AtomicClipData", eventMap)) });
        var graph = Assert.Single(VfxAnimationParser.ExtractAnimationGraphs(
            new BinTree(new[] { new BinTreeObject("Animations/Test", "AnimationGraphData", new BinTreeProperty[] { clipMap }) }, Array.Empty<string>()), null, null));
        AnimationClipDefinition clip = Assert.Single(graph.Clips);
        AnimationDynamicsChainBlendEventDefinition blendEvent = Assert.Single(clip.Events.OfType<AnimationDynamicsChainBlendEventDefinition>());
        Assert.Equal(6f, blendEvent.StartFrame);
        Assert.Equal(18f, blendEvent.EndFrame);
        Assert.Equal(0.1f, blendEvent.BlendFromSeconds);
        Assert.Equal(0.2f, blendEvent.BlendToSeconds);

        AnimationDynamicsChainBlendCue timed = Assert.IsType<AnimationDynamicsChainBlendCue>(
            AnimationPoseCues.Timed(blendEvent, 0.2d, 0.6d));
        Assert.Equal(0.2d, timed.AtSeconds);
        Assert.Equal(0.6d, timed.UntilSeconds);
    }

    [Fact]
    public async System.Threading.Tasks.Task ColliderLoaderResolvesPhysicalColliderFileIntoJointLocalFrame()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "AssetsManagerColliderTests", Guid.NewGuid().ToString("N"));
        string relativePath = "assets/characters/test/skin0.col";
        string fullPath = Path.Combine(tempRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        try
        {
            using (var fs = File.Create(fullPath))
            using (var writer = new BinaryWriter(fs, Encoding.UTF8))
            {
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(1u);
                WriteColliderEnd(writer, "Spine", 10f, 25f, 0f, 6f);
                writer.Write(0u);
            }

            var builder = new RigResourceBuilder();
            builder.CreateJoint("Spine")
                .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 20f, 0f))
                .WithInverseBindTransform(Matrix4x4.CreateTranslation(-10f, -20f, 0f));
            RigResource skeleton = builder.Build();

            var pose = new SkinPoseDefinition
            {
                Chains = new[]
                {
                    new SkinDynamicsChainDefinition(
                        ColliderFile: relativePath,
                        Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Spine")) }) })
                }
            };

            SkinPoseDefinition loaded = await SkinDynamicsChainSolver.LoadCollidersAsync(
                pose, skeleton, null, tempRoot, null, null);

            SkinDynamicsSphereCollider sphere = Assert.Single(loaded.Chains[0].Colliders.Spheres);
            Assert.Equal(H("Spine"), sphere.JointHash);
            Assert.True(Vector3.Distance(new Vector3(0f, 5f, 0f), sphere.Center) < 1e-4f);
            Assert.Equal(6f, sphere.Radius);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void DisabledChainDoesNotOverwriteAnimationOrPriorModifiers()
    {
        int[] parents = { -1, 0, 1 };
        int[] order = { 0, 1, 2 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, bindLocals.Select(Matrix4x4.CreateTranslation).ToArray());
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Mid") ? 1 : hash == H("Tip") ? 2 : -1;

        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    DefaultOn: false,
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }) })
            }
        };

        void SampleClip(float _, Matrix4x4[] into)
        {
            into[0] = Matrix4x4.CreateTranslation(0f, 100f, 0f);
            into[1] = Matrix4x4.CreateTranslation(10f, 0f, 0f);
            into[2] = Matrix4x4.CreateTranslation(10f, 0f, 0f);
        }

        // Baked path: external modifier sets Tip local X = 42; disabled chain must preserve 42.
        var runtime = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var locals = new Matrix4x4[]
        {
            Matrix4x4.CreateTranslation(0f, 100f, 0f),
            Matrix4x4.CreateTranslation(10f, 0f, 0f),
            Matrix4x4.CreateTranslation(42f, 0f, 0f)
        };
        var worlds = new Matrix4x4[3];
        runtime.Advance(0.5f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtime.ApplyPost(0.5f, locals, worlds, 1f, "clip", SampleClip);
        Assert.Equal(42f, locals[2].Translation.X, 4);

        // Live path with blend cue toggling off at t = 0.8s: inactive slots must stay untouched.
        runtime.SetCues(new AnimationClipTimedCue[] { new AnimationDynamicsChainBlendCue(0.1d, 0.5d, 0f, 0f) }, null);
        runtime.Advance(0.8f, Matrix4x4.CreateTranslation(50f, 0f, 0f), 1f / 60f, 1f);
        locals[2] = Matrix4x4.CreateTranslation(42f, 0f, 0f);
        runtime.ApplyPost(0.8f, locals, worlds, 1f, "clip", SampleClip);
        Assert.Equal(42f, locals[2].Translation.X, 4);
    }

    [Fact]
    public void BakedChainSeesPriorOrientationModifierInGameOrder()
    {
        // Root(0) is aimed by JointOrientation toward +Z; Chain hangs off Root(0) -> Tip(1) along local +X.
        int[] parents = { -1, 0 };
        int[] order = { 0, 1 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Tip") ? 1 : -1;

        var chainProps = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0.5f),
            Attraction: SkinDynamicsScaledCurve.Constant(1f),
            Radius: SkinDynamicsScaledCurve.Constant(0f));

        var withOrientation = new SkinPoseDefinition
        {
            Orientations = new[]
            {
                new SkinOrientationDefinition(new[] { H("Root") }, 0u, new Vector3(1f, 0f, 0f),
                    OrientationType: 0, PlaneConstraint: 1, AimAxis: 3, AimNegated: false, MaxAngle: 180f, DefaultOn: true)
            },
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    GravityScale: 0f,
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, chainProps) })
            }
        };

        void SampleClip(float _, Matrix4x4[] into) => baseLocals.CopyTo(into, 0);

        var runtime = new SkinPoseRuntime(withOrientation, parents, order, Lookup, bindLocals, bindWorlds);
        var locals = (Matrix4x4[])baseLocals.Clone();
        var worlds = new Matrix4x4[2];
        runtime.Advance(0.5f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtime.ApplyPost(0.5f, locals, worlds, 1f, "clip", SampleClip);

        // With attraction=1 and gravity=0, Tip should remain at local (+10, 0, 0) under the oriented Root
        // (i.e. world Z != 0 because Root turned), not pulled back to un-oriented world (+10, 100, 0).
        Assert.True(MathF.Abs(worlds[1].Translation.Z) > 5f,
            $"Baked chain ignored prior Orientation modifier: tipWorld={worlds[1].Translation}");
    }

    [Fact]
    public void IncrementalBakeMakesBoundedProgressAndCompletesCleanly()
    {
        int[] parents = { -1, 0, 1, 2 };
        int[] order = { 0, 1, 2, 3 };
        Vector3[] bindLocals = { Vector3.Zero, new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Foot") ? 0 : hash == H("Root") ? 1 : hash == H("Mid") ? 2 : hash == H("Tip") ? 3 : -1;

        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }) })
            }
        };
        void SampleClip(float _, Matrix4x4[] into) => baseLocals.CopyTo(into, 0);

        var runtime = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var locals = (Matrix4x4[])baseLocals.Clone();
        var worlds = new Matrix4x4[4];

        // Tiny budget forces multi-frame incremental bake.
        runtime.Advance(0.2f, Matrix4x4.Identity, 1f / 60f, 2f);
        runtime.ApplyPost(0.2f, locals, worlds, 2f, "longClip", SampleClip, bakeBudgetMs: 0.0001d);
        Assert.True(runtime.IsChainBakeInProgress);

        // Complete synchronously and verify gravity sag lands.
        baseLocals.CopyTo(locals, 0);
        runtime.ApplyPost(0.2f, locals, worlds, 2f, "longClip", SampleClip, bakeBudgetMs: null);
        Assert.False(runtime.IsChainBakeInProgress);
        Assert.True(worlds[3].Translation.Y < worlds[1].Translation.Y - 1f);
    }

    [Fact]
    public void AntiparallelConeLimitClampsExact180DegreeFlipWithoutSkipping()
    {
        // Bone points along +Y; strong -Y gravity pushes Tip straight to -Y (180 degrees opposite!).
        int[] parents = { -1, 0 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(0f, 10f, 0f) };
        Matrix4x4[] locals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] worlds = ComposeWorlds(parents, locals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Tip") ? 1 : -1;

        var props = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0f),
            Attraction: SkinDynamicsScaledCurve.Constant(0f),
            Radius: SkinDynamicsScaledCurve.Constant(0f),
            LimitAngle: SkinDynamicsScaledCurve.Constant(45f),
            Stretch: SkinDynamicsScaledCurve.Constant(0f));

        var def = new SkinDynamicsChainDefinition(
            GravityOverride: new Vector3(0f, -500000f, 0f),
            Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, props) });

        var runtime = new SkinDynamicsChainRuntime(def, parents, Lookup, bindLocals, worlds);
        runtime.Step(worlds, Matrix4x4.Identity, 1d / 60d);

        var outLocals = (Matrix4x4[])locals.Clone();
        runtime.WriteInto(worlds, 1d, outLocals);
        Matrix4x4[] outWorlds = ComposeWorlds(parents, outLocals);

        Vector3 dir = Vector3.Normalize(outWorlds[1].Translation - outWorlds[0].Translation);
        float angleDeg = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitY, dir), -1f, 1f)) * (180f / MathF.PI);
        Assert.InRange(angleDeg, 44f, 46f);
    }

    [Fact]
    public void LiveStepAllocatesZeroManagedBytesAfterWarmUp()
    {
        int[] parents = { -1, 0, 1 };
        int[] order = { 0, 1, 2 };
        Vector3[] bindLocals = { new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Root") ? 0 : hash == H("Mid") ? 1 : hash == H("Tip") ? 2 : -1;

        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }) })
            }
        };

        var runtime = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        runtime.SetCues(new AnimationClipTimedCue[] { new AnimationDynamicsChainBlendCue(0.2d, 0.6d, 0.1f, 0.1f) }, null);
        var locals = (Matrix4x4[])baseLocals.Clone();
        var worlds = new Matrix4x4[3];

        // Warm up live settle + scratch buffers.
        runtime.Advance(0f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtime.Advance(1f / 60f, Matrix4x4.CreateTranslation(10f, 0f, 0f), 1f / 60f, 1f);
        runtime.ApplyPost(1f / 60f, locals, worlds);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 2; frame <= 10; frame++)
        {
            float t = frame / 60f;
            baseLocals.CopyTo(locals, 0);
            runtime.Advance(t, Matrix4x4.CreateTranslation(frame * 10f, 0f, 0f), 1f / 60f, 1f);
            runtime.ApplyPost(t, locals, worlds);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void MapCharacterBindStateAppliesDynamicsChainPoseDefinition()
    {
        var builder = new RigResourceBuilder();
        JointBuilder foot = builder.CreateJoint("Foot")
            .WithLocalTransform(Matrix4x4.Identity)
            .WithInverseBindTransform(Matrix4x4.Identity);
        JointBuilder root = foot.CreateJoint("Root")
            .WithLocalTransform(Matrix4x4.CreateTranslation(0f, 100f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(0f, -100f, 0f));
        JointBuilder mid = root.CreateJoint("Mid")
            .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 0f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(-10f, -100f, 0f));
        mid.CreateJoint("Tip")
            .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 0f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(-20f, -100f, 0f));
        RigResource skeleton = builder.Build();

        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }) })
            }
        };
        var materials = new SknMaterialTextureResolution(
            null,
            new Dictionary<string, ModelMaterialDefinition>())
        {
            PoseDefinition = poseDef
        };
        var asset = new MapCharacterAssetData(
            new MapCharacterSkinData("Characters/Test/Skins/Skin0", null, null, 1f, MapCharacterSkinData.NoHiddenSubmeshes, 0u),
            null,
            skeleton,
            materials,
            new Dictionary<string, Bitmap>(),
            null,
            null);

        using var mapAnim = new MapCharacterAnimationRuntime(null, null);
        Matrix4x4[] skinning = mapAnim.Evaluate(asset, null, 0f);
        Assert.Equal(4, skinning.Length);
        // Skinned bind-pose Tip vertex (20, 100, 0) should sag downward under gravity in bind pose.
        Vector3 skinnedTip = Vector3.Transform(new Vector3(20f, 100f, 0f), skinning[3]);
        Assert.True(skinnedTip.Y < 99f, $"Map bind state did not simulate downward DynamicsChain sag: skinnedTip={skinnedTip}");

        // Passing a moving placement rootTransform should engage live inertia on the map evaluator too.
        Vector3 tipBeforeMove = Vector3.Transform(new Vector3(20f, 100f, 0f),
            mapAnim.Evaluate(asset, null, 0f, Matrix4x4.Identity, 1f / 60f)[3]);
        mapAnim.Evaluate(asset, null, 1f / 60f, Matrix4x4.CreateTranslation(25f, 0f, 0f), 1f / 60f);
        Vector3 tipAfterMove = Vector3.Transform(new Vector3(20f, 100f, 0f),
            mapAnim.Evaluate(asset, null, 2f / 60f, Matrix4x4.CreateTranslation(50f, 0f, 0f), 1f / 60f)[3]);
        Assert.True(Vector3.Distance(tipBeforeMove, tipAfterMove) > 0.1f,
            "Map evaluator did not respond to placement root transform motion.");
    }

    [Fact]
    public void BoneAndRootSamplingQueriesNeverTriggerSynchronousBakeStall()
    {
        var builder = new RigResourceBuilder();
        JointBuilder foot = builder.CreateJoint("Foot")
            .WithLocalTransform(Matrix4x4.Identity)
            .WithInverseBindTransform(Matrix4x4.Identity);
        JointBuilder current = foot.CreateJoint("Root")
            .WithLocalTransform(Matrix4x4.CreateTranslation(0f, 100f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(0f, -100f, 0f));
        for (int i = 1; i <= 8; i++)
        {
            current = current.CreateJoint($"Seg{i}")
                .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 0f, 0f))
                .WithInverseBindTransform(Matrix4x4.CreateTranslation(-10f * i, -100f, 0f));
        }
        RigResource skeleton = builder.Build();

        // Cosserat rod + 60 s clip ensures multi-frame incremental bake.
        var rodProps = new SkinDynamicsChainProperties(
            UseRodPhysics: true,
            Damping: SkinDynamicsScaledCurve.Constant(0.2f),
            Attraction: SkinDynamicsScaledCurve.Constant(0.2f),
            Radius: SkinDynamicsScaledCurve.Constant(1f),
            RodBend: SkinDynamicsScaledCurve.Constant(0.6f),
            RodTwist: SkinDynamicsScaledCurve.Constant(0.6f),
            RodStretch: SkinDynamicsScaledCurve.Constant(0.8f),
            RodShear: SkinDynamicsScaledCurve.Constant(0.8f));
        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, rodProps) })
            }
        };

        var clip = new TestAnimation(duration: 60f) { AnimateFoot = true };
        using var animService = new AnimationService();
        animService.ConfigurePose(poseDef, Matrix4x4.Identity);

        SkinPoseRuntime.ResetInteractiveBakeBudget();
        animService.EvaluateSkinningTransforms(0.1f, clip, skeleton);

        int samples = clip.Samples;
        Assert.True(animService.TrySampleRootTransform(0.5f, out Matrix4x4 root));
        Assert.Equal(0.5f, root.Translation.X, 5);
        Assert.Equal(0.1f, animService.WorldBoneTransforms[0].Translation.X, 5);
        Assert.True(animService.TrySampleBoneTransform(0.5f, "Seg8", H("Seg8"), out _));
        Assert.Equal(0.1f, animService.WorldBoneTransforms[0].Translation.X, 5);
        Assert.True(animService.TrySampleBoneTransformFnv(0.5f, "Seg8", H("Seg8"), out _));
        Assert.Equal(0.1f, animService.WorldBoneTransforms[0].Translation.X, 5);
        // Each query may sample its target and restore the visible pose, never advance the bake.
        Assert.InRange(clip.Samples - samples, 1, 6);
    }

    [Fact]
    public void SharedInteractiveBakeBudgetCapsMultipleActorsInSameFrameWindow()
    {
        int[] parents = { -1, 0, 1, 2, 3, 4, 5 };
        int[] order = { 0, 1, 2, 3, 4, 5, 6 };
        Vector3[] bindLocals =
        {
            Vector3.Zero, new(0f, 100f, 0f),
            new(10f, 0f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f)
        };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Root") ? 1 : -1;

        var rodProps = new SkinDynamicsChainProperties(
            UseRodPhysics: true,
            RodBend: SkinDynamicsScaledCurve.Constant(0.6f),
            RodTwist: SkinDynamicsScaledCurve.Constant(0.6f),
            RodStretch: SkinDynamicsScaledCurve.Constant(0.8f),
            RodShear: SkinDynamicsScaledCurve.Constant(0.8f));
        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }, rodProps) })
            }
        };
        void SampleClip(float _, Matrix4x4[] into) => baseLocals.CopyTo(into, 0);

        var actorA = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var actorB = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var locals = (Matrix4x4[])baseLocals.Clone();
        var worlds = new Matrix4x4[parents.Length];

        SkinPoseRuntime.ResetInteractiveBakeBudget();
        actorA.Advance(0.1f, Matrix4x4.Identity, 1f / 60f, 60f);
        actorA.ApplyPost(0.1f, locals, worlds, 60f, "clip60", SampleClip, SkinPoseRuntime.DefaultInteractiveBakeBudgetMs);
        Assert.True(actorA.IsChainBakeInProgress);

        // Actor B in the same frame window must yield immediately once shared budget is exhausted.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        baseLocals.CopyTo(locals, 0);
        actorB.Advance(0.1f, Matrix4x4.Identity, 1f / 60f, 60f);
        actorB.ApplyPost(0.1f, locals, worlds, 60f, "clip60", SampleClip, SkinPoseRuntime.DefaultInteractiveBakeBudgetMs);
        sw.Stop();

        Assert.True(actorB.IsChainBakeInProgress);
        Assert.True(sw.Elapsed.TotalMilliseconds < 2d,
            $"Second actor burned {sw.Elapsed.TotalMilliseconds:F2} ms instead of respecting shared frame budget.");
    }

    [Fact]
    public void InterpolatedLiveSubstepsPreserveConformAndApplyJointSnapInGameOrder()
    {
        int[] parents = { -1, 0, 1, 2 };
        int[] order = { 0, 1, 2, 3 };
        Vector3[] bindLocals = { Vector3.Zero, new(0f, 100f, 0f), new(10f, 0f, 0f), new(10f, 0f, 0f) };
        Matrix4x4[] baseLocals = bindLocals.Select(Matrix4x4.CreateTranslation).ToArray();
        Matrix4x4[] bindWorlds = ComposeWorlds(parents, baseLocals);
        int Lookup(uint hash) => hash == H("Foot") ? 0 : hash == H("Root") ? 1 : hash == H("Mid") ? 2 : hash == H("Tip") ? 3 : -1;

        var chainProps = new SkinDynamicsChainProperties(
            Damping: SkinDynamicsScaledCurve.Constant(0.5f),
            Attraction: SkinDynamicsScaledCurve.Constant(1f),
            Radius: SkinDynamicsScaledCurve.Constant(0f));
        var poseDef = new SkinPoseDefinition
        {
            Conforms = new[]
            {
                new SkinConformDefinition(H("Root"), H("Mid"), 0u)
            },
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    GravityScale: 0f,
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Mid")) }, chainProps) })
            }
        };

        void SampleBase(float _, Matrix4x4[] into) => baseLocals.CopyTo(into, 0);
        int snapCalls = 0;
        void ApplySnap(float _, Matrix4x4[] into)
        {
            snapCalls++;
            // Shift Root by +5 in Z via JointSnap; chain attached to Mid must follow it.
            into[1] = Matrix4x4.CreateTranslation(0f, 100f, 5f);
        }

        var runtime = new SkinPoseRuntime(poseDef, parents, order, Lookup, bindLocals, bindWorlds);
        var locals = (Matrix4x4[])baseLocals.Clone();
        var worlds = new Matrix4x4[4];

        // Trigger live mode and take a 30 Hz step (dt = 1/30 -> 2 interpolated 60 Hz substeps).
        runtime.Advance(0f, Matrix4x4.Identity, 1f / 60f, 1f);
        runtime.Advance(1f / 30f, Matrix4x4.CreateTranslation(20f, 0f, 0f), 1f / 30f, 1f);
        runtime.ApplyConforms(1f / 30f, 1f, "clip", locals, SampleBase);
        ApplySnap(1f / 30f, locals);
        runtime.ApplyPost(1f / 30f, locals, worlds, 1f, "clip", SampleBase, null, ApplySnap);

        snapCalls = 0;
        baseLocals.CopyTo(locals, 0);
        runtime.Advance(2f / 30f, Matrix4x4.CreateTranslation(40f, 0f, 0f), 1f / 30f, 1f);
        runtime.ApplyConforms(2f / 30f, 1f, "clip", locals, SampleBase);
        ApplySnap(2f / 30f, locals);
        runtime.ApplyPost(2f / 30f, locals, worlds, 1f, "clip", SampleBase, null, ApplySnap);

        // 1 main call + 2 interpolated substeps = 3 JointSnap invocations in exact game order.
        Assert.Equal(3, snapCalls);
        Assert.True(MathF.Abs(worlds[3].Translation.Z - 5f) < 1f,
            $"Live interpolated substeps lost JointSnap offset: Tip Z={worlds[3].Translation.Z:F2}");
    }

    [Fact]
    public void AnimationServiceLiveEvaluationAllocatesZeroManagedBytesAfterWarmUp()
    {
        var builder = new RigResourceBuilder();
        JointBuilder foot = builder.CreateJoint("Foot")
            .WithLocalTransform(Matrix4x4.Identity)
            .WithInverseBindTransform(Matrix4x4.Identity);
        JointBuilder root = foot.CreateJoint("Root")
            .WithLocalTransform(Matrix4x4.CreateTranslation(0f, 100f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(0f, -100f, 0f));
        JointBuilder mid = root.CreateJoint("Mid")
            .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 0f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(-10f, -100f, 0f));
        mid.CreateJoint("Tip")
            .WithLocalTransform(Matrix4x4.CreateTranslation(10f, 0f, 0f))
            .WithInverseBindTransform(Matrix4x4.CreateTranslation(-20f, -100f, 0f));
        RigResource skeleton = builder.Build();

        var poseDef = new SkinPoseDefinition
        {
            Chains = new[]
            {
                new SkinDynamicsChainDefinition(
                    Groups: new[] { new SkinDynamicsTreeGroupDefinition(new[] { new SkinDynamicsTreeDefinition(H("Root")) }) })
            }
        };

        var clip = new TestAnimation(duration: 1f);
        using var animService = new AnimationService();
        animService.ConfigurePose(poseDef, Matrix4x4.Identity);
        animService.SetPoseCues(new AnimationClipTimedCue[] { new AnimationDynamicsChainBlendCue(0.2d, 0.6d, 0.1f, 0.1f) });

        // Warm up buffers + live settle.
        animService.EvaluateSkinningTransforms(0f, clip, skeleton, 1f / 60f);
        animService.ConfigurePose(poseDef, Matrix4x4.CreateTranslation(10f, 0f, 0f));
        animService.EvaluateSkinningTransforms(1f / 60f, clip, skeleton, 1f / 60f);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 2; frame <= 10; frame++)
        {
            animService.ConfigurePose(poseDef, Matrix4x4.CreateTranslation(frame * 10f, 0f, 0f));
            animService.EvaluateSkinningTransforms(frame / 60f, clip, skeleton, 1f / 60f);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    private sealed class TestAnimation : IAnimationAsset
    {
        public TestAnimation(float duration) => Duration = duration;
        public float Duration { get; }
        public float Fps => 30f;
        public bool IsDisposed => false;
        public bool AnimateFoot { get; init; }
        public int Samples { get; private set; }
        public void Evaluate(float time, IDictionary<uint, (Quaternion Rotation, Vector3 Translation, Vector3 Scale)> pose)
        {
            Samples++;
            if (AnimateFoot)
                pose[Elf.HashLower("Foot")] = (Quaternion.Identity, new Vector3(time, 0f, 0f), Vector3.One);
        }
        public void Dispose() { }
    }

    private static void WriteColliderEnd(BinaryWriter writer, string name, float x, float y, float z, float radius)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        writer.Write((uint)utf8.Length);
        writer.Write(utf8);
        writer.Write(x);
        writer.Write(y);
        writer.Write(z);
        writer.Write(radius);
    }

    private static Matrix4x4[] ComposeWorlds(int[] parents, Matrix4x4[] locals)
    {
        var worlds = new Matrix4x4[parents.Length];
        for (int i = 0; i < parents.Length; i++)
            worlds[i] = parents[i] < 0 ? locals[i] : locals[i] * worlds[parents[i]];
        return worlds;
    }
}
