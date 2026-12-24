using Silk.NET.OpenGL;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using RiftShade;
using AssetsManager.Services.Viewer.Rendering.GameShaders;
using AssetsManager.Views.Models.Viewer;
using LeagueToolkit.Core.Wad;
using AssetsManager.Tests.Support;
using Xunit;
using Xunit.Abstractions;

namespace AssetsManager.Tests.xUnit.Services.Viewer.Map
{
    public sealed class GameParticleProgramResolverTests(ITestOutputHelper output)
    {
        [Theory]
        [InlineData(3, VfxPrimitiveKind.Mesh)]
        [InlineData(4, VfxPrimitiveKind.Mesh)]
        [InlineData(5, VfxPrimitiveKind.Mesh)]
        [InlineData(3, VfxPrimitiveKind.AttachedMesh)]
        [InlineData(4, VfxPrimitiveKind.AttachedMesh)]
        [InlineData(5, VfxPrimitiveKind.AttachedMesh)]
        public void LocalSpaceUvVariantPreservesItsReflectedParameters(int mode, VfxPrimitiveKind primitive)
        {
            string root = FindInstalledShaderCacheRoot();
            Assert.NotNull(root);
            var emitter = Emitter() with
            {
                PrimitiveKind = primitive, IsMeshPrimitive = true, UvMode = (byte)mode,
                TextureMultPath = "mult.tex"
            };
            var program = GameParticleProgramResolver.Create(emitter, true);
            Assert.Contains(program.Passes[0].Defines, define => define.Name == "LOCAL_SPACE_UV");
            Assert.Contains(program.Passes[0].Defines, define => define.Name == "MULT_PASS");
            Assert.Empty(program.Passes[0].Parameters);
            Assert.Equal(primitive == VfxPrimitiveKind.Mesh ? "ParticleSystem/MESH" : "SkinnedMesh/PARTICLE",
                GameParticleProgramResolver.ResolvePair(emitter, true).Name);
            string cache = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            using var wad = new WadFile(cache);
            var bytecode = Assert.Single(GameShaderProgramResolver.ReadProgram(program, wad, cache).Passes).Bytecode;
            Assert.True(bytecode.Ready, bytecode.Failure);
            var translated = GameShaderTranslator.Translate(bytecode.Program.Vertex, bytecode.Program.VertexReflection,
                bytecode.Program.Pixel, bytecode.Program.PixelReflection);
            Assert.True(translated.Ready, translated.Failure);
            foreach (string name in new[] { "vParticleUVTransform", "vParticleUVTransformMult" })
            {
                var member = Assert.Single(translated.Program.Vertex.Sidecar.Blocks
                    .SelectMany(block => block.Members), member => member.Name == name);
                Assert.Equal(48u, member.Size);
                output.WriteLine($"{primitive}, mode={mode}: {name}: offset={member.Offset}, size={member.Size}");
            }
            if (mode == 3) output.WriteLine(translated.Program.Vertex.Glsl);
        }

        [Fact]
        public void NativeBorderSelectionIncludesEveryAuthoredLayerAndExcludesCustomMaterials()
        {
            var emitter = Emitter() with
            {
                RenderState = VfxEmitterRenderState.Default with { TextureAddressMode = 3 },
                TextureMultPath = "mult.tex", TextureMultAddressMode = 3,
                ParticleColorTexturePath = "color.tex",
                PaletteDefinition = new VfxPaletteDefinition(1, VfxCurve3.Const(Vector3.Zero), "palette.tex", AddressMode: 3),
                AlphaErosion = new VfxAlphaErosionDefinition("erosion.tex", VfxCurveF.Const(0.5f), 0.1f, 0.1f, 3)
            };
            Assert.Equal(new[] { "TEXTURE", "TEXTUREMULT", "sPalettesTexture", "sAlphaErosionTexture", "NORMAL_MAP" },
                GameParticleProgramResolver.BorderedTextures(emitter));
            Assert.Equal(2, GameParticleProgramResolver.TextureAddressMode(emitter, "PARTICLE_COLOR_TEXTURE"));
            Assert.Empty(GameParticleProgramResolver.BorderedTextures(Emitter()));
            Assert.Empty(GameParticleProgramResolver.BorderedTextures(emitter with
                { CustomMaterial = ModelMaterialDefinition.TextureOnly("custom.tex") }));
        }

        public static System.Collections.Generic.IEnumerable<object[]> SoftDepthVariants()
        {
            foreach (bool mesh in new[] { false, true })
            foreach (bool soft in new[] { false, true })
            foreach (bool mult in new[] { false, true })
            foreach (bool palette in new[] { false, true })
                yield return new object[] { mesh, soft, mult, palette };
        }

        [Theory]
        [MemberData(nameof(SoftDepthVariants))]
        public void NativeSoftDepthAdapterPreservesReflectedBuffersAndOtherFeatures(
            bool mesh, bool soft, bool mult, bool palette)
        {
            string root = FindInstalledShaderCacheRoot();
            if (root == null) return;
            var emitter = Emitter() with
            {
                PrimitiveKind = mesh ? VfxPrimitiveKind.Mesh : VfxPrimitiveKind.CameraQuad,
                IsMeshPrimitive = mesh,
                SoftParticle = soft ? new VfxSoftParticleDefinition(0, 10, 100, 10) : null,
                TextureMultPath = mult ? "mult.tex" : null,
                PaletteDefinition = palette
                    ? new VfxPaletteDefinition(32, VfxCurve3.Const(new Vector3(6, 0, 0)), "palette.tex") : null
            };
            GameMaterialProgram program = GameParticleProgramResolver.Create(emitter, mesh);
            string cache = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            using var wad = new WadFile(cache);
            var bytecode = Assert.Single(GameShaderProgramResolver.ReadProgram(program, wad, cache).Passes).Bytecode;
            Assert.True(bytecode.Ready, bytecode.Failure);
            var translated = GameShaderTranslator.Translate(bytecode.Program.Vertex, bytecode.Program.VertexReflection,
                bytecode.Program.Pixel, bytecode.Program.PixelReflection);
            Assert.True(translated.Ready, translated.Failure);
            Assert.Equal(soft, translated.Program.Pixel.Applied.Contains(GameShaderTranslator.AppliedPatch.OrthographicParticleDepth));
            Assert.Equal(soft, translated.Program.Pixel.Glsl.Contains("uParticleOrthographicDepthSpan", StringComparison.Ordinal));
            Assert.DoesNotContain(GameShaderTranslator.AppliedPatch.OrthographicParticleDepth, translated.Program.Vertex.Applied);
            foreach (var reflected in bytecode.Program.PixelReflection.ConstantBuffers)
            {
                var block = Assert.Single(translated.Program.Pixel.Sidecar.Blocks, value => value.Name == reflected.Name);
                Assert.Equal(reflected.Size, block.Size);
                Assert.Equal(reflected.Members.Select(member => (member.Name, member.Offset, member.Size)),
                    block.Members.Select(member => (member.Name, member.Offset, member.Size)));
            }
        }

        [Theory]
        [InlineData(VfxPrimitiveKind.CameraQuad, null)]
        [InlineData(VfxPrimitiveKind.CameraQuad, "")]
        [InlineData(VfxPrimitiveKind.CameraQuad, " ")]
        [InlineData(VfxPrimitiveKind.Mesh, null)]
        [InlineData(VfxPrimitiveKind.AttachedMesh, null)]
        public void PaletteProgramSelectionDoesNotDependOnTheAuthoredTexturePath(
            VfxPrimitiveKind primitive, string texturePath)
        {
            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            string install = InstalledSkins.FindInstall();
            Assert.NotNull(install);
            using var runtime = new GameShaderRuntime(gl, false, InstalledSkins.Settings(install));
            bool mesh = primitive != VfxPrimitiveKind.CameraQuad;
            var emitter = Emitter() with
            {
                PrimitiveKind = primitive,
                IsMeshPrimitive = mesh,
                PaletteDefinition = new VfxPaletteDefinition(
                    32, VfxCurve3.Const(new Vector3(6f, 0f, 0f)), texturePath)
            };

            Assert.Null(runtime.ParticleProgramFallback(emitter, mesh));
            Assert.True(runtime.GetParticlePassCount(emitter, mesh) > 0);
        }

        [Theory]
        [InlineData(VfxPrimitiveKind.CameraQuad)]
        [InlineData(VfxPrimitiveKind.Mesh)]
        [InlineData(VfxPrimitiveKind.AttachedMesh)]
        public void PaletteWithTextureStillUsesNativeParticleProgram(VfxPrimitiveKind primitive)
        {
            string root = FindInstalledShaderCacheRoot();
            if (root == null) return;
            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            using var runtime = new GameShaderRuntime(gl, false, InstalledSkins.Settings(root));
            bool mesh = primitive != VfxPrimitiveKind.CameraQuad;
            var emitter = Emitter() with
            {
                PrimitiveKind = primitive,
                IsMeshPrimitive = mesh,
                PaletteDefinition = new VfxPaletteDefinition(
                    32, VfxCurve3.Const(new Vector3(6f, 0f, 0f)), "palette.tex")
            };

            Assert.Null(runtime.ParticleProgramFallback(emitter, mesh));
            Assert.Equal(1, runtime.GetParticlePassCount(emitter, mesh));
            Assert.NotEqual(0u, runtime.UseParticleProgram(emitter, mesh, 0));
        }

        [Fact]
        public void DefaultQuadUsesTheAuthoredHlslStageTocsAndTranslatesWhenTheCacheIsInstalled()
        {
            GameMaterialProgram program = GameParticleProgramResolver.Create(Emitter(), meshGeometry: false);
            GameMaterialPass pass = Assert.Single(program.Passes);

            Assert.Equal(GameMaterialKind.Particles, program.Kind);
            Assert.Equal("ParticleSystem/QUAD", pass.ShaderPath);
            Assert.Equal(
                "assets/shaders/hlsl/particlesystem/quad_vs.vs-dx11",
                GameShaderProgramResolver.TocPath(pass.VertexShaderPath, "vs"));
            Assert.Equal(
                "assets/shaders/hlsl/particlesystem/quad_ps.ps-dx11",
                GameShaderProgramResolver.TocPath(pass.PixelShaderPath, "ps"));
            Assert.Contains(pass.Defines, define => define.Name == "ALPHA_TEST");

            string root = FindInstalledShaderCacheRoot();
            if (root == null)
                return;

            string cachePath = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            using var wad = new WadFile(cachePath);
            GameShaderProgramResolver.ShaderBytecodeMaterialProgram read =
                GameShaderProgramResolver.ReadProgram(program, wad, cachePath);
            GameShaderProgramResolver.ShaderBytecodeRead bytecode = Assert.Single(read.Passes).Bytecode;
            Assert.True(bytecode.Ready, bytecode.Failure);

            GameShaderTranslator.TranslationRead translated = GameShaderTranslator.Translate(
                bytecode.Program.Vertex,
                bytecode.Program.VertexReflection,
                bytecode.Program.Pixel,
                bytecode.Program.PixelReflection);
            Assert.True(translated.Ready, translated.Failure);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void NativeParticleBonePaletteDoesNotAliasTranslatedShaderBlocks(bool attached, bool distortion)
        {
            string root = FindInstalledShaderCacheRoot();
            if (root == null) return;
            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            using var runtime = new GameShaderRuntime(gl, false, InstalledSkins.Settings(root));
            var emitter = Emitter() with
            {
                IsMeshPrimitive = true, MeshIsSkinned = true,
                PrimitiveKind = attached ? VfxPrimitiveKind.AttachedMesh : VfxPrimitiveKind.Mesh,
                Distortion = distortion ? new VfxDistortionDefinition(1f, 1, "normal.tex") : null
            };
            uint program = runtime.UseParticleProgram(emitter, true, 0);
            Assert.NotEqual(0u, program);
            uint boneBlock = gl.GetUniformBlockIndex(program, "VfxBoneTransforms");
            Assert.NotEqual(uint.MaxValue, boneBlock);
            gl.GetActiveUniformBlock(program, boneBlock, GLEnum.UniformBlockBinding, out int paletteBinding);
            Assert.Equal((int)AssetsManager.Services.Viewer.Vfx.Rendering.VfxShaderSource.BoneTransformsBinding, paletteBinding);
            gl.GetProgram(program, GLEnum.ActiveUniformBlocks, out int count);
            for (uint block = 0; block < count; block++)
            {
                if (block == boneBlock) continue;
                gl.GetActiveUniformBlock(program, block, GLEnum.UniformBlockBinding, out int binding);
                Assert.NotEqual(paletteBinding, binding);
            }
        }

        public static System.Collections.Generic.IEnumerable<object[]> DistortionPhaseSelections()
        {
            foreach (var primitive in new[] { VfxPrimitiveKind.CameraQuad, VfxPrimitiveKind.Mesh, VfxPrimitiveKind.AttachedMesh })
            {
                yield return new object[] { primitive, 1, (byte)7, false, false, true, true };
                yield return new object[] { primitive, 0, (byte)7, false, false, true, false };
                yield return new object[] { primitive, 1, (byte)7, true, false, true, false };
                yield return new object[] { primitive, 1, (byte)7, false, true, true, false };
                yield return new object[] { primitive, 1, (byte)0, false, false, true, false };
                yield return new object[] { primitive, 1, (byte)4, false, false, true, false };
                yield return new object[] { primitive, 0, (byte)3, false, false, true, true };
                yield return new object[] { primitive, 0, (byte)7, false, false, false, false };
            }
        }

        [Theory]
        [MemberData(nameof(DistortionPhaseSelections))]
        public void NativeSelectionFollowsResolvedDistortionPhaseAndPreservesColorFeatures(
            VfxPrimitiveKind primitive, int mode, byte phase, bool ground, bool hud, bool present, bool distorts)
        {
            bool mesh = primitive != VfxPrimitiveKind.CameraQuad;
            var emitter = Emitter() with
            {
                PrimitiveKind = primitive,
                IsMeshPrimitive = mesh,
                RenderState = VfxEmitterRenderState.Default with { AlphaReference = 127, RenderPhase = phase },
                Distortion = present ? new VfxDistortionDefinition(0.1f, mode, null) : null,
                IsGroundLayer = ground,
                IsHudLayer = hud,
                TextureMultPath = "mult.tex",
                AlphaErosion = new VfxAlphaErosionDefinition("erosion.tex", VfxCurveF.Const(1f), 0.25f, 0.5f, 0),
                SoftParticle = new VfxSoftParticleDefinition(0f, 1f, 0f, 1f)
            };
            Assert.Equal(distorts, emitter.DrawsAsDistortion);
            string color = primitive switch
            {
                VfxPrimitiveKind.Mesh => "ParticleSystem/MESH",
                VfxPrimitiveKind.AttachedMesh => "SkinnedMesh/PARTICLE",
                _ => "ParticleSystem/QUAD"
            };
            string distortion = primitive switch
            {
                VfxPrimitiveKind.Mesh => "ParticleSystem/DISTORTION_MESH",
                VfxPrimitiveKind.AttachedMesh => "SkinnedMesh/PARTICLE_DISTORTION",
                _ => "ParticleSystem/DISTORTION"
            };
            var program = GameParticleProgramResolver.Create(emitter, mesh);
            Assert.NotNull(program);
            var pass = Assert.Single(program.Passes);
            Assert.Equal(distorts ? distortion : color, pass.ShaderPath);
            string[] expected = distorts ? new[] { "ALPHA_TEST" }
                : mesh ? new[] { "ALPHA_TEST", "ALPHA_EROSION", "MULT_PASS", "SOFT_PARTICLES", "USE_VERTEX_COLORS" }
                : new[] { "ALPHA_TEST", "ALPHA_EROSION", "MULT_PASS", "SOFT_PARTICLES" };
            Assert.Equal(expected.OrderBy(name => name), pass.Defines.Select(define => define.Name).OrderBy(name => name));
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(0, true)]
        public void DisabledDistortionKeepsUnsupportedColorQuadsOnStockPrograms(int uvMode, bool reflective)
        {
            var emitter = Emitter() with
            {
                UvMode = (byte)uvMode,
                Distortion = new VfxDistortionDefinition(0.1f, 0, null),
                Reflection = reflective ? new VfxReflectionDefinition(1, 1, 1, 1, Vector4.One, Vector4.One, null) : null
            };
            Assert.Null(GameParticleProgramResolver.Create(emitter, false));
            Assert.NotNull(GameParticleProgramResolver.Create(emitter with
            {
                RenderState = emitter.RenderState with { RenderPhase = 3 }
            }, false));
        }

        [Fact]
        public void PairSelectionUsesSeparateScreenFixedMeshAttachedAndDistortionHlslFiles()
        {
            AssertPair(
                GameParticleProgramResolver.ResolvePair(Emitter(), meshGeometry: false),
                "ParticleSystem/QUAD",
                GameParticleProgramResolver.QuadVertexPath,
                GameParticleProgramResolver.QuadPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(Emitter() with { UvMode = 1 }, meshGeometry: false),
                "ParticleSystem/QUAD_ScreenSpaceUV",
                GameParticleProgramResolver.ScreenSpaceQuadVertexPath,
                GameParticleProgramResolver.ScreenSpaceQuadPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(Emitter() with { UvMode = 2 }, meshGeometry: false),
                "ParticleSystem/QUAD_FixedAlphaUV",
                GameParticleProgramResolver.FixedAlphaQuadVertexPath,
                GameParticleProgramResolver.FixedAlphaQuadPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(Emitter(), meshGeometry: true),
                "ParticleSystem/MESH",
                GameParticleProgramResolver.MeshVertexPath,
                GameParticleProgramResolver.MeshPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(
                    Emitter() with { PrimitiveKind = VfxPrimitiveKind.AttachedMesh },
                    meshGeometry: true),
                "SkinnedMesh/PARTICLE",
                GameParticleProgramResolver.AttachedMeshVertexPath,
                GameParticleProgramResolver.AttachedMeshPixelPath);

            VfxEmitterDefinition distortion = Emitter() with
            {
                Distortion = new VfxDistortionDefinition(1f, 1, "normal.tex")
            };
            AssertPair(
                GameParticleProgramResolver.ResolvePair(
                    Emitter() with { MeshIsSkinned = true },
                    meshGeometry: true),
                "ParticleSystem/MESH",
                GameParticleProgramResolver.MeshVertexPath,
                GameParticleProgramResolver.MeshPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(distortion, meshGeometry: false),
                "ParticleSystem/DISTORTION",
                GameParticleProgramResolver.DistortionVertexPath,
                GameParticleProgramResolver.DistortionPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(distortion, meshGeometry: true),
                "ParticleSystem/DISTORTION_MESH",
                GameParticleProgramResolver.DistortionMeshVertexPath,
                GameParticleProgramResolver.DistortionMeshPixelPath);
            AssertPair(
                GameParticleProgramResolver.ResolvePair(
                    distortion with { PrimitiveKind = VfxPrimitiveKind.AttachedMesh },
                    meshGeometry: true),
                "SkinnedMesh/PARTICLE_DISTORTION",
                GameParticleProgramResolver.DistortionAttachedVertexPath,
                GameParticleProgramResolver.DistortionAttachedPixelPath);
        }

        [Fact]
        public void UnsupportedQuadModesDeferToTheExistingParticleRenderer()
        {
            Assert.Null(GameParticleProgramResolver.Create(
                Emitter() with { UvMode = 1 },
                meshGeometry: false));
            Assert.Null(GameParticleProgramResolver.Create(
                Emitter() with { UvMode = 2 },
                meshGeometry: false));
            Assert.Null(GameParticleProgramResolver.Create(
                Emitter() with
                {
                    Reflection = new VfxReflectionDefinition(
                        1f,
                        1f,
                        1f,
                        1f,
                        Vector4.One,
                        Vector4.One,
                        "reflection.dds")
                },
                meshGeometry: false));
        }

        [Fact]
        public void EmitterDefinesComeFromAuthoredFieldsAndMeshModes()
        {
            VfxEmitterDefinition emitter = Emitter() with
            {
                RenderState = VfxEmitterRenderState.Default with { AlphaReference = 0 },
                UvMode = 5,
                AlphaErosion = new VfxAlphaErosionDefinition(
                    "erosion.tex",
                    VfxCurveF.Const(1f),
                    0f,
                    0f,
                    0),
                TextureMultPath = "mult.tex",
                PaletteDefinition = new VfxPaletteDefinition(2, VfxCurve3.Const(Vector3.Zero)),
                SoftParticle = new VfxSoftParticleDefinition(0f, 1f, 0f, 1f),
                Reflection = new VfxReflectionDefinition(
                    1f,
                    1f,
                    1f,
                    1f,
                    Vector4.One,
                    Vector4.One,
                    "reflection.dds")
            };

            string[] names = GameParticleProgramResolver.BuildEmitterDefines(emitter, meshGeometry: true)
                .Select(define => define.Name)
                .ToArray();

            Assert.Equal(
                new[]
                {
                    "ALPHA_EROSION",
                    "MULT_PASS",
                    "LOCAL_SPACE_UV",
                    "USE_VERTEX_COLORS",
                    "PALETTIZE_TEXTURES",
                    "SOFT_PARTICLES",
                    "REFLECTIVE"
                },
                names);
            Assert.DoesNotContain("ALPHA_TEST", names);
            Assert.DoesNotContain(
                "SCREEN_SPACE_UV",
                GameParticleProgramResolver.BuildEmitterDefines(emitter, meshGeometry: false)
                    .Select(define => define.Name));
        }

        [Theory]
        [InlineData(0, 4, 0.125f)]
        [InlineData(1, 4, 0.375f)]
        [InlineData(2, 4, 0.625f)]
        [InlineData(3, 4, 0.875f)]
        public void PaletteRowNormalizedCalculatesCenterRowVCoordinate(float pickedRow, int count, float expectedV)
        {
            var palette = new VfxPaletteDefinition(count, VfxCurve3.Const(new Vector3(pickedRow, 0f, 0f)));
            Assert.Equal(expectedV, AssetsManager.Services.Viewer.Vfx.Rendering.VfxOpenGlRenderer.PaletteRowNormalized(palette), 5);
        }

        [Theory]
        [InlineData(VfxPrimitiveKind.CameraQuad)]
        [InlineData(VfxPrimitiveKind.ArbitraryQuad)]
        [InlineData(VfxPrimitiveKind.Beam)]
        [InlineData(VfxPrimitiveKind.Ray)]
        [InlineData(VfxPrimitiveKind.CameraTrail)]
        [InlineData(VfxPrimitiveKind.ArbitraryTrail)]
        [InlineData(VfxPrimitiveKind.CameraSegmentBeam)]
        public void NonMeshNativeGateRejectsUnsupportedUvModesAndReflectionWithoutDistortion(VfxPrimitiveKind primitive)
        {
            var reflection = new VfxReflectionDefinition(1f, 2f, 0f, 1f, Vector4.One, Vector4.One, "cube.dds");
            var distortion = new VfxDistortionDefinition(1f, 1, "normal.tex");
            for (byte uvMode = 0; uvMode <= 5; uvMode++)
            {
                VfxEmitterDefinition emitter = Emitter() with
                {
                    PrimitiveKind = primitive,
                    IsMeshPrimitive = false,
                    UvMode = uvMode,
                    TextureMultPath = "mult.tex",
                    AlphaErosion = new VfxAlphaErosionDefinition("erosion.tex", VfxCurveF.Const(0.5f), 0.1f, 0.1f, 0),
                    PaletteDefinition = new VfxPaletteDefinition(4, VfxCurve3.Const(Vector3.Zero), "palette.tex"),
                    SoftParticle = new VfxSoftParticleDefinition(0f, 1f, 0f, 1f)
                };

                bool expectedUnreflected = uvMode is not (1 or 2);
                Assert.Equal(expectedUnreflected, GameParticleProgramResolver.CanCreateNativeProgram(emitter, false));
                if (expectedUnreflected)
                {
                    AssertPair(
                        GameParticleProgramResolver.ResolvePair(emitter, false),
                        "ParticleSystem/QUAD",
                        GameParticleProgramResolver.QuadVertexPath,
                        GameParticleProgramResolver.QuadPixelPath);
                    string[] defines = GameParticleProgramResolver.BuildEmitterDefines(emitter, false)
                        .Select(define => define.Name)
                        .ToArray();
                    Assert.DoesNotContain("SCREEN_SPACE_UV", defines);
                    Assert.DoesNotContain("LOCAL_SPACE_UV", defines);
                    Assert.DoesNotContain("REFLECTIVE", defines);
                }

                // Quad/beam shaders have no REFLECTIVE permutation; non-distortion reflective emitters fall back cleanly.
                Assert.False(GameParticleProgramResolver.CanCreateNativeProgram(emitter with { Reflection = reflection }, false));
                Assert.True(GameParticleProgramResolver.CanCreateNativeProgram(emitter with { Reflection = reflection, Distortion = distortion }, false));
            }
        }

        [Fact]
        public void MeshAndAttachedMeshNativeGateAcceptsAllUvModesAndReflectionCombinationsOnInstalledCache()
        {
            string root = FindInstalledShaderCacheRoot();
            if (root == null)
                return;

            string cachePath = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            var reflection = new VfxReflectionDefinition(1f, 2f, 0.25f, 1f, Vector4.One, Vector4.One, "cube.dds");
            var alphaErosion = new VfxAlphaErosionDefinition("erosion.tex", VfxCurveF.Const(1f), 0f, 0f, 0);
            var softParticle = new VfxSoftParticleDefinition(0f, 1f, 0f, 1f);
            var palette = new VfxPaletteDefinition(4, VfxCurve3.Const(Vector3.Zero), "palette.tex");

            using var wad = new WadFile(cachePath);
            using var context = new HiddenWglContext();
            Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            var glFailures = new System.Collections.Generic.List<string>();
            try
            {
                foreach (VfxPrimitiveKind primitive in new[] { VfxPrimitiveKind.Mesh, VfxPrimitiveKind.AttachedMesh })
                foreach (byte uvMode in new byte[] { 0, 1, 2, 3, 4, 5 })
                foreach (bool hasReflection in new[] { false, true })
                foreach (bool stackedFeatures in new[] { false, true })
                {
                    VfxEmitterDefinition emitter = Emitter() with
                    {
                        PrimitiveKind = primitive,
                        IsMeshPrimitive = true,
                        UvMode = uvMode,
                        Reflection = hasReflection ? reflection : null,
                        TextureMultPath = stackedFeatures ? "mult.tex" : null,
                        AlphaErosion = stackedFeatures ? alphaErosion : null,
                        PaletteDefinition = stackedFeatures ? palette : null,
                        SoftParticle = stackedFeatures ? softParticle : null
                    };

                    Assert.True(GameParticleProgramResolver.CanCreateNativeProgram(emitter, true));
                    GameMaterialProgram program = GameParticleProgramResolver.Create(emitter, true);
                    Assert.NotNull(program);

                    string[] defineNames = program.Passes[0].Defines.Select(define => define.Name).ToArray();
                    Assert.Equal(hasReflection, defineNames.Contains("REFLECTIVE"));
                    Assert.Equal(uvMode == 1, defineNames.Contains("SCREEN_SPACE_UV"));
                    Assert.Equal(uvMode == 2, defineNames.Contains("SEPARATE_ALPHA_UV"));
                    Assert.Equal(uvMode is 3 or 4 or 5, defineNames.Contains("LOCAL_SPACE_UV"));

                    if (uvMode is 4 or 5 && !stackedFeatures && hasReflection)
                        continue; // Modes 3, 4, 5 map to the exact same LOCAL_SPACE_UV define set.

                    GameShaderProgramResolver.ShaderBytecodeMaterialProgram bytecodes =
                        GameShaderProgramResolver.ReadProgram(program, wad, cachePath);
                    GameShaderProgramResolver.ShaderBytecodePassRead pass = Assert.Single(bytecodes.Passes);
                    Assert.True(pass.Bytecode.Ready, $"{primitive} uv={uvMode} refl={hasReflection}: {pass.Bytecode.Failure}");

                    GameShaderTranslator.TranslationRead translated = GameShaderTranslator.Translate(
                        pass.Bytecode.Program.Vertex,
                        pass.Bytecode.Program.VertexReflection,
                        pass.Bytecode.Program.Pixel,
                        pass.Bytecode.Program.PixelReflection);
                    Assert.True(translated.Ready, $"{primitive} uv={uvMode} refl={hasReflection}: {translated.Failure}");

                    GameShaderTranslator.TranslatedProgram composed = GameParticleShaderPrelude.Compose(translated.Program, true);
                    uint linked = 0;
                    try
                    {
                        linked = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateRawProgram(
                            gl,
                            ToDesktopGlsl(composed.Vertex.Glsl),
                            ToDesktopGlsl(composed.Pixel.Glsl));
                    }
                    catch (System.Exception ex)
                    {
                        glFailures.Add($"{primitive} uv={uvMode} refl={hasReflection} stacked={stackedFeatures}: {ex.Message}");
                    }
                    finally
                    {
                        if (linked != 0)
                            gl.DeleteProgram(linked);
                    }
                }
                Assert.Empty(glFailures);
            }
            finally
            {
                gl.Dispose();
            }
        }

        [Fact]
        public void StockParticlePermutationsComposeAndCompileAgainstAnInvisibleWglContext()
        {
            string root = FindInstalledShaderCacheRoot();
            if (root == null)
                return;

            string cachePath = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            var alphaErosion = new VfxAlphaErosionDefinition(
                "erosion.tex",
                VfxCurveF.Const(1f),
                0f,
                0f,
                0);
            var softParticle = new VfxSoftParticleDefinition(0f, 1f, 0f, 1f);
            var distortion = new VfxDistortionDefinition(1f, 1, "normal.tex");
            var reflection = new VfxReflectionDefinition(
                1f,
                1f,
                1f,
                1f,
                Vector4.One,
                Vector4.One,
                "reflection.dds");
            var cases = new[]
            {
                new ParticleShaderCase("QUAD", Emitter(), false),
                // Its $Globals is declared uvec4 (the shader bit-casts it), so the rewritten erosion
                // parameters must keep that type.
                new ParticleShaderCase("QUAD ALPHA_EROSION", Emitter() with { AlphaErosion = alphaErosion }, false),
                new ParticleShaderCase(
                    "QUAD ALPHA_EROSION MULT_PASS SOFT_PARTICLES",
                    Emitter() with
                    {
                        AlphaErosion = alphaErosion,
                        TextureMultPath = "mult.tex",
                        SoftParticle = softParticle
                    },
                    false),
                new ParticleShaderCase(
                    "MESH REFLECTIVE",
                    Emitter() with { Reflection = reflection },
                    true),
                new ParticleShaderCase(
                    "ATTACHED MESH",
                    Emitter() with { PrimitiveKind = VfxPrimitiveKind.AttachedMesh },
                    true),
                new ParticleShaderCase(
                    "DISTORTION QUAD",
                    Emitter() with { Distortion = distortion },
                    false),
                new ParticleShaderCase(
                    "DISTORTION MESH",
                    Emitter() with { Distortion = distortion },
                    true),
                new ParticleShaderCase(
                    "DISTORTION ATTACHED MESH",
                    Emitter() with
                    {
                        Distortion = distortion,
                        PrimitiveKind = VfxPrimitiveKind.AttachedMesh
                    },
                    true)
            };

            using var wad = new WadFile(cachePath);
            using var context = new HiddenWglContext();
            Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            var glFailures = new System.Collections.Generic.List<string>();
            try
            {
                Assert.NotEmpty(gl.GetStringS(Silk.NET.OpenGL.StringName.Version));
                foreach (ParticleShaderCase shaderCase in cases)
                {
                    GameMaterialProgram program = GameParticleProgramResolver.Create(
                        shaderCase.Emitter,
                        shaderCase.Mesh);
                    Assert.NotNull(program);
                    GameShaderProgramResolver.ShaderBytecodeMaterialProgram bytecodes =
                        GameShaderProgramResolver.ReadProgram(program, wad, cachePath);
                    GameShaderProgramResolver.ShaderBytecodePassRead pass = Assert.Single(bytecodes.Passes);
                    Assert.True(pass.Bytecode.Ready, $"{shaderCase.Name}: {pass.Bytecode.Failure}");

                    GameShaderTranslator.TranslationRead translated = GameShaderTranslator.Translate(
                        pass.Bytecode.Program.Vertex,
                        pass.Bytecode.Program.VertexReflection,
                        pass.Bytecode.Program.Pixel,
                        pass.Bytecode.Program.PixelReflection);
                    Assert.True(translated.Ready, $"{shaderCase.Name}: {translated.Failure}");

                    GameShaderTranslator.TranslatedProgram composed = GameParticleShaderPrelude.Compose(
                        translated.Program,
                        shaderCase.Mesh);
                    Assert.Single(System.Text.RegularExpressions.Regex.Matches(
                        composed.Vertex.Glsl,
                        @"\bvoid\s+main\s*\("));
                    Assert.Single(System.Text.RegularExpressions.Regex.Matches(
                        composed.Pixel.Glsl,
                        @"\bvoid\s+main\s*\("));
                    Assert.Contains("void particleGeometry()", composed.Vertex.Glsl);
                    Assert.Contains("void particleFeed()", composed.Vertex.Glsl);
                    Assert.Contains("particleGeometry(); particleFeed();", composed.Vertex.Glsl);
                    Assert.Contains(
                        shaderCase.Mesh
                            ? "layout(location=0) in vec3 aPos;"
                            : "layout(location=0) in vec2 aCorner;",
                        composed.Vertex.Glsl);
                    // USE_VERTEX_COLORS mesh stages read the mesh's own vertex colour, BGRA like the quad tint.
                    if (shaderCase.Mesh && translated.Program.Vertex.Glsl.Contains("a_COLOR", System.StringComparison.Ordinal))
                        Assert.Contains("a_COLOR = vec4(vMeshColor.bgra);", composed.Vertex.Glsl);

                    string vertex = ToDesktopGlsl(composed.Vertex.Glsl);
                    string pixel = ToDesktopGlsl(composed.Pixel.Glsl);
                    uint linked = 0;
                    try
                    {
                        linked = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateRawProgram(
                            gl,
                            vertex,
                            pixel);
                        Assert.Equal(
                            0,
                            gl.GetAttribLocation(linked, shaderCase.Mesh ? "aPos" : "aCorner"));
                    }
                    catch (System.Exception ex)
                    {
                        glFailures.Add($"{shaderCase.Name} prelude failed GLSL compile/link: {ex.Message}");
                    }
                    finally
                    {
                        if (linked != 0)
                            gl.DeleteProgram(linked);
                    }
                }
                Assert.Empty(glFailures);
            }
            finally
            {
                gl.Dispose();
            }
        }

        [Theory]
        [InlineData("ASSETS/Shaders/HLSL/ParticleSystem/QUAD_VS_FixedAlphaUV.vs", "vs", GameShaderTranslator.AppliedPatch.BaseVertexZero, true)]
        [InlineData("ASSETS/Shaders/HLSL/ParticleSystem/QUAD_VS.vs", "vs", GameShaderTranslator.AppliedPatch.SafeHalfUnpack, true)]
        // PBE shader updates can drop OpImageQueryLevels from Mantis_Env_Baked_PBR; keep verifying OpenGL compilation across all permutations.
        [InlineData("Shaders/StaticMesh/Mantis_Env_Baked_PBR", "ps", GameShaderTranslator.AppliedPatch.MipLevelsOne, false)]
        public void EsUnsupportedQueriesTranslateAndCompileOnDesktopOpenGl(
            string shader,
            string stage,
            GameShaderTranslator.AppliedPatch expected,
            bool requirePatch)
        {
            // The only two causes the ShaderCache sweep found: BaseVertex and textureQueryLevels have no GLSL ES form.
            string root = FindInstalledShaderCacheRoot();
            if (root == null)
                return;

            string cachePath = Path.Combine(root, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client");
            using var wad = new WadFile(cachePath);
            string toc = GameShaderProgramResolver.TocPath(shader, stage);
            ulong tocHash = LeagueToolkit.Hashing.XxHash64Ext.Hash(toc);
            if (!wad.Chunks.ContainsKey(tocHash))
                return;

            LeagueToolkit.Core.Renderer.ShaderToc table;
            using (var tocBytes = wad.LoadChunkDecompressed(tocHash))
            using (var tocStream = new MemoryStream(tocBytes.Span.ToArray(), writable: false))
                table = new LeagueToolkit.Core.Renderer.ShaderToc(tocStream);

            using var context = new HiddenWglContext();
            Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            var failures = new System.Collections.Generic.List<string>();
            int patched = 0;
            try
            {
                foreach (uint shaderId in System.Linq.Enumerable.Distinct(table.ShaderIds))
                {
                    byte[] bundle;
                    using (var bundleBytes = wad.LoadChunkDecompressed(
                               LeagueToolkit.Hashing.XxHash64Ext.Hash(GameShaderProgramResolver.BundlePath(toc, shaderId))))
                        bundle = bundleBytes.Span.ToArray();
                    byte[] dxbc = GameShaderProgramResolver.ReadBundleRecord(bundle, shaderId % 100);

                    GameShaderTranslator.TranslatedStage translated = GameShaderTranslator.TranslateStage(
                        dxbc,
                        DxbcReflection.Reflect(dxbc),
                        stage == "vs" ? GameShaderTranslator.Stage.Vertex : GameShaderTranslator.Stage.Pixel);
                    if (translated.Applied.Contains(expected))
                        patched++;

                    Silk.NET.OpenGL.ShaderType type = stage == "vs"
                        ? Silk.NET.OpenGL.ShaderType.VertexShader
                        : Silk.NET.OpenGL.ShaderType.FragmentShader;
                    uint handle = gl.CreateShader(type);
                    try
                    {
                        gl.ShaderSource(handle, ToDesktopGlsl(translated.Glsl));
                        gl.CompileShader(handle);
                        gl.GetShader(handle, Silk.NET.OpenGL.ShaderParameterName.CompileStatus, out int compiled);
                        if (compiled == 0)
                            failures.Add($"{toc}#{shaderId}: {gl.GetShaderInfoLog(handle)}");
                    }
                    finally
                    {
                        gl.DeleteShader(handle);
                    }
                }
                Assert.Empty(failures);
                if (requirePatch)
                    Assert.True(patched > 0, $"No permutation of {toc} needed {expected}.");
            }
            finally
            {
                gl.Dispose();
            }
        }

        [Theory]
        [InlineData("Maps/MapGeometry/Map11/Base_SRX")]
        // Bloom's base water refracts the captured scene colour and depth.
        [InlineData("Maps/MapGeometry/Map11/Bloom")]
        public async System.Threading.Tasks.Task InstalledMap11ProgramsCompileAndLinkOnDesktopOpenGl(string map)
        {
            string root = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory),
                "Map11.wad.client");
            if (!Directory.Exists(root) || FindInstalledShaderCacheRoot() == null)
                return;

            int linked = 0;
            var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            await AssetsManager.Tests.Diagnostics.Viewer.MapShaderAuditDiagnostic.Run(
                root, map, program =>
                {
                    string vertex = ToDesktopGlsl(program.Vertex.Glsl);
                    string fragment = ToDesktopGlsl(GameParticleShaderPrelude.WithScreenCopy(program.Pixel.Glsl));
                    if (!seen.Add(vertex + fragment))
                        return;
                    using var context = new HiddenWglContext();
                    using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
                    uint handle = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateRawProgram(
                        gl, vertex, fragment);
                    gl.DeleteProgram(handle);
                    linked++;
                });
            Assert.True(linked > 0, "Map11 must supply translated programs for the GPU check.");
        }

        [Theory]
        [InlineData("Characters/Aatrox/Skins/Skin5", "Sword")]
        [InlineData("Characters/Aatrox/Skins/Skin5", "Body")]
        // LLM_BASE reflects ENV_CUBE by glossiness.
        [InlineData("Characters/Aatrox/Skins/Skin11", "Body")]
        // The R wings rest dissolved (Dissolve_Bias 0.7) and show with the AatroxRFX buff.
        [InlineData("Characters/Aatrox/Skins/Skin11", "Wings", "AatroxRFX")]
        // Matcap_Iridescent_Holographic: matcap, iridescence and holographic noise over the diffuse. At rest the
        // body's dynamic Dissolve_Bias/Gradient_Sharpness leave it whole; Shadow_Form (the R form) has TintColor 0.
        [InlineData("Characters/Aatrox/Skins/Skin40", "Body")]
        [InlineData("Characters/Aatrox/Skins/Skin40", "Sword")]
        // Define sets the ShaderCache never compiled, drawn with the nearest compiled permutation.
        [InlineData("Characters/KSante/Skins/Skin18", "LWeaponShield")]
        [InlineData("Characters/KSante/Skins/Skin18", "LWeaponSmear")]
        [InlineData("Characters/KSante/Skins/Skin18", "LWeaponBlade")]
        [InlineData("Characters/KSante/Skins/Skin18", "Recall_Body")]
        [InlineData("Characters/Kayn/Skins/Skin32", "Flipbook_Assassin")]
        [InlineData("Characters/Sett/Skins/Skin76", "Body")]
        // Zeri Skin1 and Vladimir PsyOps pick their resting permutation through dynamicMaterial.staticSwitch;
        // Akali's kama reads its SKN vertex colours.
        [InlineData("Characters/Zeri/Skins/Skin1", "Body")]
        [InlineData("Characters/Vladimir/Skins/Skin49", "Body")]
        [InlineData("Characters/Akali/Skins/Skin1", "kama_left")]
        public async System.Threading.Tasks.Task InstalledSkinSubmeshDrawsVisiblePixelsWithItsGameProgram(string skin, string submesh, string buff = null)
        {
            string install = InstalledSkins.FindInstall();
            if (install == null)
                return;

            var settings = InstalledSkins.Settings(install);
            var log = new AssetsManager.Services.Core.LogService(new Serilog.LoggerConfiguration().CreateLogger());
            string projectRoot = Path.Combine(Path.GetTempPath(), "am-skin-gpu-probe");
            Directory.CreateDirectory(projectRoot);
            MapCharacterAssetData asset = await InstalledSkins.CreateLoader(settings, log).LoadAsync(skin, projectRoot);
            Assert.NotNull(asset);
            MapCharacterMeshRange range = asset.Mesh.Ranges.Single(item => item.Name == submesh);
            ModelMaterialDefinition material = asset.Materials.ResolveMaterialDefinition(submesh);

            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            // The generic sky the viewport shows is also the environment PBR materials light from.
            var sky = Environment.GetEnvironmentVariable("AM_SKIN_GPU_NO_SKY") == "1"
                ? null
                : AssetsManager.Views.Helpers.SceneElements.LoadGenericSkyCube(settings, log);
            using var renderer = new SkinSubmeshRenderer(gl, settings, sky, 256);
            string snapshots = Environment.GetEnvironmentVariable("AM_SKIN_GPU_SNAPSHOTS");
            SkinSubmeshRenderer.Result result = renderer.Render(asset, range, material, keepPixels: !string.IsNullOrWhiteSpace(snapshots),
                state: buff == null ? null : GameMaterialState.From(0, new[] { buff }, null));
            Assert.True(result.Bound, $"{submesh}: the game program did not bind.");
            if (result.Pixels != null)
                renderer.SavePng(result.Pixels, Path.Combine(snapshots, $"{skin.Replace('/', '_')}_{submesh}.png"));

            string summary = $"covered={result.Covered} nonFinite={result.NonFinite} mean={result.Mean} missingTextures={string.Join(",", result.MissingTextures)}";
            Console.WriteLine($"[SkinGpu] {skin} {submesh} shader={material.Program?.Passes[0].ShaderPath} {summary}");
            Assert.True(result.Covered > 0 && result.NonFinite == 0, $"{submesh}: {summary}");
        }

        // Aatrox Skin33 lights its sword fire (Sword_VFX, DissolveValue) only with the AatroxInCombat buff.
        [Fact]
        public async System.Threading.Tasks.Task InstalledSkinBuffStateRevealsItsDissolvedSubmesh()
        {
            string install = InstalledSkins.FindInstall();
            if (install == null)
                return;

            var settings = InstalledSkins.Settings(install);
            var log = new AssetsManager.Services.Core.LogService(new Serilog.LoggerConfiguration().CreateLogger());
            string projectRoot = Path.Combine(Path.GetTempPath(), "am-skin-gpu-probe");
            Directory.CreateDirectory(projectRoot);
            MapCharacterAssetData asset = await InstalledSkins.CreateLoader(settings, log).LoadAsync("Characters/Aatrox/Skins/Skin33", projectRoot);
            MapCharacterMeshRange range = asset.Mesh.Ranges.Single(item => item.Name == "Sword_VFX");
            ModelMaterialDefinition material = asset.Materials.ResolveMaterialDefinition("Sword_VFX");

            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            using var renderer = new SkinSubmeshRenderer(gl, settings, null, 128);
            SkinSubmeshRenderer.Result resting = renderer.Render(asset, range, material);
            SkinSubmeshRenderer.Result combat = renderer.Render(asset, range, material,
                state: GameMaterialState.From(0, new[] { "AatroxInCombat" }, null));

            Console.WriteLine($"[SkinState] resting covered={resting.Covered} combat covered={combat.Covered} mean={combat.Mean} peak={combat.MaxComponent}");
            Assert.Equal(0, resting.Covered);
            Assert.True(combat.Covered > 0);
        }

        // FEATURE_BLOOM skin shaders write glow to SV_Target1; GameShaderBloom routes it, blurs it and adds it.
        [Theory]
        [InlineData("Characters/Aatrox/Skins/Skin40", "Sword")]
        [InlineData("Characters/KSante/Skins/Skin18", "LWeaponBlade")]
        [InlineData("Characters/Aatrox/Skins/Skin30", "FX")]
        public async System.Threading.Tasks.Task InstalledSkinSubmeshGlowsWhereItsShaderWritesBloom(string skin, string submesh)
        {
            string install = InstalledSkins.FindInstall();
            if (install == null)
                return;

            var settings = InstalledSkins.Settings(install);
            var log = new AssetsManager.Services.Core.LogService(new Serilog.LoggerConfiguration().CreateLogger());
            string projectRoot = Path.Combine(Path.GetTempPath(), "am-skin-gpu-probe");
            Directory.CreateDirectory(projectRoot);
            MapCharacterAssetData asset = await InstalledSkins.CreateLoader(settings, log).LoadAsync(skin, projectRoot);
            MapCharacterMeshRange range = asset.Mesh.Ranges.Single(item => item.Name == submesh);
            ModelMaterialDefinition material = asset.Materials.ResolveMaterialDefinition(submesh);

            using var context = new HiddenWglContext();
            using GL gl = GL.GetApi(context.GetProcAddress);
            using var renderer = new SkinSubmeshRenderer(gl, settings, AssetsManager.Views.Helpers.SceneElements.LoadGenericSkyCube(settings, log), 256);
            string snapshots = Environment.GetEnvironmentVariable("AM_SKIN_GPU_SNAPSHOTS");
            SkinSubmeshRenderer.Result glow = renderer.Render(asset, range, material, keepPixels: !string.IsNullOrWhiteSpace(snapshots), glowOnly: true);
            if (glow.Pixels != null)
                renderer.SavePng(glow.Pixels, Path.Combine(snapshots, $"{skin.Replace('/', '_')}_{submesh}_glow.png"));

            Console.WriteLine($"[SkinGlow] {skin} {submesh} shader={material.Program?.Passes[0].ShaderPath} mean={glow.Mean} peak={glow.MaxComponent} nonFinite={glow.NonFinite}");
            Assert.True(glow.Bound);
            Assert.Equal(0, glow.NonFinite);
            Assert.True(glow.MaxComponent > 0.01f, $"{submesh}: no glow, peak {glow.MaxComponent}");
        }

        [Fact]
        public void MapPostEffectProgramsCompileAndLinkOnDesktopOpenGl()
        {
            using var context = new HiddenWglContext();
            using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            foreach (string fragment in new[]
                     {
                         AssetsManager.Services.Viewer.Rendering.MapPostEffectsRenderer.OcclusionFragment,
                         AssetsManager.Services.Viewer.Rendering.MapPostEffectsRenderer.BlurFragment,
                         AssetsManager.Services.Viewer.Rendering.MapPostEffectsRenderer.PostFragment
                     })
            {
                uint program = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateProgram(
                    gl,
                    false,
                    AssetsManager.Services.Viewer.Rendering.MapPostEffectsRenderer.FullscreenVertex,
                    fragment);
                Assert.NotEqual(0u, program);
                gl.DeleteProgram(program);
            }
        }

        [Fact]
        public void ScreenTexturesFlipUvReadsAndKeepFragCoordFetches()
        {
            const string source =
                "uniform highp sampler2D sDepthTexture_SharedTexture;\n" +
                "uniform highp sampler2D SAMPLER_BACK_BUFFER_COPY_SharedTexture;\n" +
                "void main(){ float d = texture(sDepthTexture_SharedTexture, uv).x;" +
                " vec4 c = texture(SAMPLER_BACK_BUFFER_COPY_SharedTexture, uv);" +
                " float f = texelFetch(sDepthTexture_SharedTexture, ivec2(gl_FragCoord.xy), 0).x; }";

            string patched = GameParticleShaderPrelude.WithScreenCopy(source);

            Assert.Contains("particleScreenDepth(uv)", patched);
            Assert.Contains("particleScreenCopy(uv)", patched);
            Assert.Contains("vec4 particleScreenDepth(vec2 at){ return texture(sDepthTexture_SharedTexture, vec2(at.x, 1.0-at.y)); }", patched);
            Assert.Contains("texelFetch(sDepthTexture_SharedTexture, ivec2(gl_FragCoord.xy), 0)", patched);
            Assert.Equal("void main(){}", GameParticleShaderPrelude.WithScreenCopy("void main(){}"));
        }

        [Fact]
        public void ScreenSamplersBindTheFrameCaptures()
        {
            var frame = new GameShaderRuntime.Frame(
                System.Numerics.Matrix4x4.Identity,
                System.Numerics.Matrix4x4.Identity,
                System.Numerics.Vector3.Zero,
                0f,
                null,
                SceneColor: 5,
                SceneDepth: 6);

            Assert.Equal(5u, GameShaderRuntime.ScreenTextureFor(GameShaderRuntime.SceneColorTexture, frame));
            Assert.Equal(6u, GameShaderRuntime.ScreenTextureFor(GameShaderRuntime.SceneDepthTexture, frame));
            Assert.Equal(0u, GameShaderRuntime.ScreenTextureFor("TERRAIN_BLEND_SharedTexture", frame));
            Assert.Equal(0u, GameShaderRuntime.ScreenTextureFor(GameShaderRuntime.SceneColorTexture, frame with { SceneColor = 0 }));
        }

        [Theory]
        [InlineData(0, false, true)]
        [InlineData(1, false, true)]
        [InlineData(3, false, false)]
        [InlineData(1, true, false)]
        public void ParticlePassClassificationPreservesOpaqueModeAndGround(int blend, bool ground, bool expected)
        {
            var emitter = Emitter() with { BlendMode = blend, IsGroundLayer = ground };
            Assert.Equal(expected, AssetsManager.Services.Viewer.Vfx.Rendering.VfxOpenGlRenderer.IsParticlePassTransparent(emitter, false));
            Assert.False(AssetsManager.Services.Viewer.Vfx.Rendering.VfxOpenGlRenderer.IsParticlePassTransparent(emitter, false, false));
            Assert.Equal(!ground, AssetsManager.Services.Viewer.Vfx.Rendering.VfxOpenGlRenderer.IsParticlePassTransparent(emitter, false, true));
        }

        [Fact]
        public void CustomParticlePassTextureWinsOverEmitterAliasAndDoesNotLeakAcrossPasses()
        {
            var handles = new System.Collections.Generic.Dictionary<string, uint>
            {
                ["TEXTURE"] = 99, ["assets/first.tex"] = 11, ["assets/second.tex"] = 22,
                ["0000000000001234"] = 33, ["sDepthTexture_SharedTexture"] = 44
            };
            uint? Lookup(string name) => handles.TryGetValue(name, out uint handle) ? handle : null;
            GameMaterialTexture Texture(string path, ulong hash = 0) => new(
                "TEXTURE", new MapTextureReference(path, hash),
                GameMaterialTextureSource.Material, null);
            Assert.Equal((uint)11, GameShaderRuntime.ResolveParticleTexture(true, "TEXTURE__TX", Texture("assets/first.tex"), Lookup));
            Assert.Equal((uint)22, GameShaderRuntime.ResolveParticleTexture(true, "TEXTURE__TX", Texture("assets/second.tex"), Lookup));
            Assert.Equal((uint)33, GameShaderRuntime.ResolveParticleTexture(true, "TEXTURE__TX", Texture(null, 0x1234), Lookup));
            Assert.Null(GameShaderRuntime.ResolveParticleTexture(true, "TEXTURE__TX", Texture("assets/missing.tex"), Lookup));
            Assert.Equal((uint)99, GameShaderRuntime.ResolveParticleTexture(false, "TEXTURE", null, Lookup));
            Assert.Equal((uint)44, GameShaderRuntime.ResolveParticleTexture(true, "sDepthTexture_SharedTexture", null, Lookup));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SmaaRunsAllThreePassesResizesAndRestoresFramebuffer(bool diagonal)
        {
            using var context = new HiddenWglContext();
            using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            using var smaa = new AssetsManager.Services.Viewer.Rendering.SmaaPostEffectsRenderer();
            smaa.Initialize(gl);
            uint source = gl.GenTexture(), target = gl.GenTexture(), framebuffer = gl.GenFramebuffer();
            try
            {
                foreach (var size in new[] { (Width: 16, Height: 16), (Width: 7, Height: 9), (Width: 16, Height: 16) })
                {
                    byte[] pixels = new byte[size.Width * size.Height * 4];
                    for (int y = 0; y < size.Height; y++)
                    for (int x = 0; x < size.Width; x++)
                    {
                        int at = (y * size.Width + x) * 4;
                        byte color = diagonal ? (byte)(x > y ? 255 : 0) : (byte)96;
                        pixels[at] = pixels[at + 1] = pixels[at + 2] = color;
                        pixels[at + 3] = 255;
                    }
                    gl.ActiveTexture(Silk.NET.OpenGL.TextureUnit.Texture0);
                    gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, source);
                    gl.TexImage2D(Silk.NET.OpenGL.TextureTarget.Texture2D, 0, Silk.NET.OpenGL.InternalFormat.Rgba8,
                        (uint)size.Width, (uint)size.Height, 0, Silk.NET.OpenGL.PixelFormat.Rgba,
                        Silk.NET.OpenGL.PixelType.UnsignedByte, pixels.AsSpan());
                    gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMinFilter,
                        (int)Silk.NET.OpenGL.TextureMinFilter.Linear);
                    gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMagFilter,
                        (int)Silk.NET.OpenGL.TextureMagFilter.Linear);
                    gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureWrapS,
                        (int)Silk.NET.OpenGL.TextureWrapMode.ClampToEdge);
                    gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureWrapT,
                        (int)Silk.NET.OpenGL.TextureWrapMode.ClampToEdge);
                    gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, target);
                    gl.TexImage2D(Silk.NET.OpenGL.TextureTarget.Texture2D, 0, Silk.NET.OpenGL.InternalFormat.Rgba8,
                        (uint)size.Width, (uint)size.Height, 0, Silk.NET.OpenGL.PixelFormat.Rgba,
                        Silk.NET.OpenGL.PixelType.UnsignedByte, ReadOnlySpan<byte>.Empty);
                    gl.BindFramebuffer(Silk.NET.OpenGL.FramebufferTarget.Framebuffer, framebuffer);
                    gl.FramebufferTexture2D(Silk.NET.OpenGL.FramebufferTarget.Framebuffer,
                        Silk.NET.OpenGL.FramebufferAttachment.ColorAttachment0, Silk.NET.OpenGL.TextureTarget.Texture2D, target, 0);
                    gl.Viewport(0, 0, (uint)size.Width, (uint)size.Height);
                    gl.Enable(Silk.NET.OpenGL.EnableCap.ScissorTest);
                    gl.Enable(Silk.NET.OpenGL.EnableCap.DepthTest);
                    gl.DepthMask(true);
                    smaa.RenderTexture(source, size.Width, size.Height);
                    gl.GetInteger(Silk.NET.OpenGL.GLEnum.DrawFramebufferBinding, out int bound);
                    Assert.Equal(framebuffer, (uint)bound);
                    Assert.True(gl.IsEnabled(Silk.NET.OpenGL.EnableCap.ScissorTest));
                    Assert.True(gl.IsEnabled(Silk.NET.OpenGL.EnableCap.DepthTest));
                    byte[] result = new byte[pixels.Length];
                    gl.ReadPixels(0, 0, (uint)size.Width, (uint)size.Height, Silk.NET.OpenGL.PixelFormat.Rgba,
                        Silk.NET.OpenGL.PixelType.UnsignedByte, result.AsSpan());
                    if (!diagonal)
                    {
                        for (int i = 0; i < result.Length; i += 4)
                            Assert.InRange(result[i], 95, 97);
                    }
                    else
                    {
                        Assert.Contains(Enumerable.Range(0, size.Width * size.Height),
                            at => result[at * 4] > 0 && result[at * 4] < 255);
                        Assert.Contains(Enumerable.Range(0, size.Width * size.Height), at => result[at * 4] == 0);
                        Assert.Contains(Enumerable.Range(0, size.Width * size.Height), at => result[at * 4] == 255);
                    }
                    Assert.Equal(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
                }
            }
            finally
            {
                gl.BindFramebuffer(Silk.NET.OpenGL.FramebufferTarget.Framebuffer, 0);
                gl.DeleteFramebuffer(framebuffer); gl.DeleteTexture(source); gl.DeleteTexture(target);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TransparentDoubleSideDrawsBackThenFrontAndRestoresCulling(bool doubleSide)
        {
            using var context = new HiddenWglContext();
            using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            using var runtime = new GameShaderRuntime(gl, false, null);
            var faces = new System.Collections.Generic.List<int>();
            gl.Disable(Silk.NET.OpenGL.EnableCap.CullFace);
            gl.CullFace(Silk.NET.OpenGL.TriangleFace.Back);
            runtime.DrawIndexedPass((mode, count, type, offset) =>
            {
                gl.GetInteger(Silk.NET.OpenGL.GLEnum.CullFaceMode, out int face);
                faces.Add(face);
                Assert.Equal(3, count);
                Assert.Equal(System.IntPtr.Zero, offset);
            }, 3, System.IntPtr.Zero, doubleSide);

            Assert.Equal(
                doubleSide
                    ? new[] { (int)Silk.NET.OpenGL.TriangleFace.Front, (int)Silk.NET.OpenGL.TriangleFace.Back }
                    : new[] { (int)Silk.NET.OpenGL.TriangleFace.Back },
                faces);
            Assert.False(gl.IsEnabled(Silk.NET.OpenGL.EnableCap.CullFace));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CapturedSolidDepthMatchesFreshSceneWithTransparentDepthWrites(bool writesDepth)
        {
            using var context = new HiddenWglContext();
            using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            const string vertex = @"
uniform float uDepth;
void main()
{
    vec2 point = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(point * 2.0 - 1.0, uDepth, 1.0);
}";
            const string fragment = @"out vec4 FragColor;
void main() { FragColor = vec4(0.4, 0.6, 0.8, 0.5); }";
            uint program = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateProgram(gl, false, vertex, fragment);
            uint vao = gl.GenVertexArray();
            using var capture = new AssetsManager.Services.Viewer.Rendering.Core.GlSceneCapture(gl);
            try
            {
                gl.Viewport(0, 0, 1, 1);
                gl.BindVertexArray(vao);
                gl.UseProgram(program);
                gl.Enable(Silk.NET.OpenGL.EnableCap.DepthTest);
                gl.DepthFunc(Silk.NET.OpenGL.DepthFunction.Lequal);
                int depth = gl.GetUniformLocation(program, "uDepth");

                void DrawSolidScene()
                {
                    gl.DepthMask(true);
                    gl.ClearDepth(1.0);
                    gl.Clear(Silk.NET.OpenGL.ClearBufferMask.DepthBufferBit);
                    gl.Disable(Silk.NET.OpenGL.EnableCap.Blend);
                    gl.Uniform1(depth, 0.6f);
                    gl.DrawArrays(Silk.NET.OpenGL.PrimitiveType.Triangles, 0, 3);
                    gl.Enable(Silk.NET.OpenGL.EnableCap.Blend);
                    gl.BlendFunc(Silk.NET.OpenGL.BlendingFactor.SrcAlpha, Silk.NET.OpenGL.BlendingFactor.OneMinusSrcAlpha);
                    gl.DepthMask(writesDepth);
                    gl.Uniform1(depth, -0.2f);
                    gl.DrawArrays(Silk.NET.OpenGL.PrimitiveType.Triangles, 0, 3);
                }

                DrawSolidScene();
                capture.Capture(1, 1, captureColor: false, captureDepth: true);
                float copied;
                gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, capture.DepthTexture);
                gl.GetTexImage<float>(Silk.NET.OpenGL.GLEnum.Texture2D, 0,
                    Silk.NET.OpenGL.GLEnum.DepthComponent, Silk.NET.OpenGL.GLEnum.Float, out copied);

                DrawSolidScene();
                float rebuilt;
                gl.ReadPixels<float>(0, 0, 1, 1,
                    Silk.NET.OpenGL.GLEnum.DepthComponent, Silk.NET.OpenGL.GLEnum.Float, out rebuilt);
                Assert.Equal(writesDepth ? 0.4f : 0.8f, copied, 5);
                Assert.Equal(rebuilt, copied, 5);
            }
            finally
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteProgram(program);
            }
        }

        [Fact]
        public void MapPreviewShadersCompileAndLinkOnDesktopOpenGl()
        {
            using var context = new HiddenWglContext();
            using Silk.NET.OpenGL.GL gl = Silk.NET.OpenGL.GL.GetApi(context.GetProcAddress);
            var sources = new[]
            {
                (
                    AssetsManager.Services.Viewer.Rendering.MapGeometryShaderSource.Vertex,
                    AssetsManager.Services.Viewer.Rendering.MapGeometryShaderSource.Fragment),
                (
                    AssetsManager.Services.Viewer.Rendering.MapCharacterShaderSource.Vertex,
                    AssetsManager.Services.Viewer.Rendering.MapCharacterShaderSource.Fragment),
                (
                    AssetsManager.Services.Viewer.Rendering.Core.GlMeshShaderSource.Vertex,
                    AssetsManager.Services.Viewer.Rendering.Core.GlMeshShaderSource.Fragment)
            };
            foreach ((string vertex, string fragment) in sources)
            {
                uint program = AssetsManager.Utils.Rendering.GlShaderCompiler.CreateProgram(
                    gl, false, vertex, fragment);
                try
                {
                    Assert.NotEqual(0u, program);
                }
                finally
                {
                    gl.DeleteProgram(program);
                }
            }
        }

        private sealed record ParticleShaderCase(
            string Name,
            VfxEmitterDefinition Emitter,
            bool Mesh);

        private static string ToDesktopGlsl(string source) => GameShaderRuntime.ToDesktopGlsl(source);

        [System.Runtime.InteropServices.DllImport(
            "opengl32.dll",
            EntryPoint = "wglGetProcAddress",
            CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
        private static extern System.IntPtr WglGetProcAddress(string procName);

        [System.Runtime.InteropServices.DllImport(
            "kernel32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
        private static extern System.IntPtr GetProcAddress(System.IntPtr module, string procName);

        [System.Runtime.InteropServices.DllImport(
            "kernel32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern System.IntPtr LoadLibrary(string libraryName);

        private static readonly System.IntPtr OpenGlModule = LoadLibrary("opengl32.dll");

        private static System.IntPtr GetWglProcAddress(string procName)
        {
            System.IntPtr address = WglGetProcAddress(procName);
            long value = address.ToInt64();
            if (address == System.IntPtr.Zero || value is 1 or 2 or 3 or -1)
                address = GetProcAddress(OpenGlModule, procName);
            return address;
        }
        private static void AssertPair(
            GameParticleProgramResolver.ShaderPair pair,
            string name,
            string vertex,
            string pixel)
        {
            Assert.Equal(name, pair.Name);
            Assert.Equal(vertex, pair.VertexPath);
            Assert.Equal(pixel, pair.PixelPath);
        }

        private static string FindInstalledShaderCacheRoot() =>
            new[]
                {
                    @"C:\Riot Games\League of Legends (PBE)",
                    @"C:\Riot Games\League of Legends"
                }
                .FirstOrDefault(candidate =>
                    File.Exists(Path.Combine(candidate, @"Game\DATA\FINAL\ShaderCache.dx11.wad.client")));

        private static VfxEmitterDefinition Emitter() =>
            new(
                Name: "test",
                Rate: VfxCurveF.Const(1f),
                ParticleLifetime: VfxCurveF.Const(1f),
                EmitterLifetime: null,
                ParticleLinger: 0f,
                TimeBeforeFirstEmission: 0f,
                IsSingleParticle: true,
                Disabled: false,
                BlendMode: 1,
                BirthScale: VfxCurve3.Const(Vector3.One),
                ScaleOverLife: null,
                BirthColor: VfxCurve4.Const(Vector4.One),
                ColorOverLife: null,
                BirthVelocity: null,
                Acceleration: null,
                BirthRotationalVelocity: null,
                EmitterPosition: VfxCurve3.Const(Vector3.Zero),
                TexturePath: "particle.tex",
                TexDiv: Vector2.One,
                NumFrames: 1,
                RandomStartFrame: false,
                IsMeshPrimitive: false,
                RenderState: VfxEmitterRenderState.Default);
    }
}
