using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Tests.Support;
using AssetsManager.Services.Core;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Parsers;
using AssetsManager.Services.Viewer.Animation;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Services.Viewer.Parsing;
using AssetsManager.Services.Viewer.Rendering;
using AssetsManager.Services.Viewer.Resolvers;
using AssetsManager.Utils;
using AssetsManager.Utils.Viewport;
using AssetsManager.Views.Models.Viewer;
using LeagueToolkit.Core.Mesh;
using Silk.NET.OpenGL;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Viewer.Rendering;

public sealed class CharacterOutlineInstalledTests
{
    [InstalledChampionFact("Ahri")]
    public async Task JadeAhriResolvesItsMapCategoryAndDrawsTheActualTranslatedOutlineShader()
    {
        string install = InstalledSkins.FindInstall();
        Assert.NotNull(install);
        var settings = InstalledSkins.Settings(install);
        var log = new LogService(new Serilog.LoggerConfiguration().CreateLogger());
        var directories = new DirectoriesCreator();
        using var hashes = new HashResolverService(directories, log);
        hashes.LoadHashes(); hashes.LoadBinHashes();
        var provider = new WadContentProvider(log, new WadNodeLoaderService(null, log), directories, new SvgParser());
        var loader = new MapCharacterLoadingService(new MapAssetResolver(provider, settings),
            new MapCharacterSkinParser(), new MapCharacterMeshDecoder(), hashes, log);
        var asset = await loader.LoadAsync("Characters/Jade_Ahri/Skins/Skin0", null);
        Assert.NotNull(asset);
        Assert.True(asset.Materials.Outlines.Count >= 4);
        var outline = asset.Materials.Outlines["Body"];
        Assert.Equal(5, outline.Width); Assert.Equal(4500, outline.CameraDistance); Assert.Equal(-20, outline.DepthOffset);
        Assert.EndsWith("Jade_CharacterOutline", outline.Material.ShaderPath);
        Assert.NotEmpty(outline.Material.Program.Passes);
        Assert.NotNull(SknMaterialTextureResolver.MatchTextureKey(outline.MaskPath, asset.Textures.Keys.ToArray()));
        Assert.Empty(outline.Material.DynamicParameters);
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var context = new HiddenWglContext();
                using var gl = GL.GetApi(context.GetProcAddress);
                using var draw = new SkinSubmeshRenderer(gl, settings, null);
                var result = draw.Render(asset, asset.Mesh.Ranges.First(range => range.Name.Equals("Body", StringComparison.OrdinalIgnoreCase)), outline.Material);
                Assert.True(result.Bound);
                Assert.True(result.Covered > 20);
                Assert.Equal(0, result.NonFinite);
                Assert.Empty(result.MissingTextures);
                Assert.Equal(GLEnum.NoError, gl.GetError());
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [InstalledChampionFact("Ahri")]
    public async Task ChampionOutlineGameShaderPassReceivesPartGearAndModelGameState()
    {
        string install = InstalledSkins.FindInstall();
        Assert.NotNull(install);
        var settings = InstalledSkins.Settings(install);
        var log = new LogService(new Serilog.LoggerConfiguration().CreateLogger());
        var directories = new DirectoriesCreator();
        using var hashes = new HashResolverService(directories, log);
        hashes.LoadHashes(); hashes.LoadBinHashes();
        var provider = new WadContentProvider(log, new WadNodeLoaderService(null, log), directories, new SvgParser());
        var resolver = new MapAssetResolver(provider, settings);
        var loader = new MapCharacterLoadingService(resolver,
            new MapCharacterSkinParser(), new MapCharacterMeshDecoder(), hashes, log);
        var asset = await loader.LoadAsync("Characters/Jade_Ahri/Skins/Skin0", null);
        Assert.NotNull(asset);
        var resolvedMesh = await resolver.ResolveReferenceAsync(asset.Skin.Mesh, null);
        Assert.NotNull(resolvedMesh);
        using Stream meshStream = await resolver.OpenReadAsync(resolvedMesh);
        using var skin = SkinnedMesh.ReadFromSimpleSkin(meshStream);

        var bodyOutline = asset.Materials.Outlines["Body"];
        var dynamicOutlineColor = new GameMaterialDynamicParameter(
            "Outline_Color",
            state => state.Gear == 1
                ? new Vector4(1f, 0f, 0f, 1f)
                : new Vector4(0f, 0f, 1f, 1f));
        var outlineWithDynamicColor = bodyOutline with
        {
            Material = bodyOutline.Material with
            {
                DynamicParameters = new[] { dynamicOutlineColor }
            }
        };

        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var context = new HiddenWglContext();
                using var gl = GL.GetApi(context.GetProcAddress);
                const int size = 128;
                uint fbo = gl.GenFramebuffer();
                uint colorTex = gl.GenTexture();
                uint depthRbo = gl.GenRenderbuffer();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
                gl.BindTexture(TextureTarget.Texture2D, colorTex);
                gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, size, size, 0,
                    PixelFormat.Rgba, PixelType.UnsignedByte, ReadOnlySpan<byte>.Empty);
                gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2D, colorTex, 0);
                gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthRbo);
                gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, size, size);
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                    RenderbufferTarget.Renderbuffer, depthRbo);
                Assert.Equal(GLEnum.FramebufferComplete, gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));

                var range = asset.Mesh.Ranges.First(r => r.Name.Equals("Body", StringComparison.OrdinalIgnoreCase));
                var mesh = new MeshGeometry3D
                {
                    Positions = new Point3DCollection(asset.Mesh.Positions.Select(p => new Point3D(p.X, p.Y, p.Z))),
                    Normals = new Vector3DCollection(asset.Mesh.Normals.Select(n => new Vector3D(n.X, n.Y, n.Z))),
                    TextureCoordinates = new PointCollection(asset.Mesh.Uv.Select(uv => new Avalonia.Point(uv.X, uv.Y))),
                    TriangleIndices = new Int32Collection(asset.Mesh.Indices.Skip(range.StartIndex).Take(range.IndexCount).Select(i => (int)i))
                };

                var part = new ModelPart("Body", new GeometryModel3D(mesh, null))
                {
                    IsVisible = true,
                    MaterialDefinition = ModelMaterialDefinition.Missing with { Outline = outlineWithDynamicColor },
                    AllTextures = new Dictionary<string, Bitmap>(asset.Textures, StringComparer.OrdinalIgnoreCase),
                    SourceVertexIndices = Enumerable.Range(0, asset.Mesh.VertexCount).ToArray()
                };
                var model = new SceneModel
                {
                    Name = "Jade_Ahri_Test",
                    IsVisible = true,
                    Skeleton = asset.Skeleton,
                    SkinnedMesh = skin,
                    Scale = asset.Skin.Scale,
                    SkinningMatrices = AnimationService.CreateBindSkinningMatrices(asset.Skeleton)
                };
                model.Parts.Add(part);
                model.GpuSkinningData = GpuSkinningData.TryCreate(asset.Skeleton, skin, model.Parts, out string skinningFailure);
                Assert.True(model.GpuSkinningData != null, skinningFailure);

                using var renderer = new GlMeshRenderer(settings);
                renderer.Initialize(gl);
                renderer.OutlinesEnabled = true;

                var center = new Vector3(0f, 90f, 0f);
                var eye = new Vector3(0f, 90f, 260f);
                var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
                var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, 1f, 1f, 2000f);
                var viewProj = view * proj;

                byte[] RenderWithGear(int gear)
                {
                    part.EquippedGearIndex = gear;
                    model.GameState = GameMaterialState.Resting with { Gear = gear };
                    gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
                    gl.Viewport(0, 0, size, size);
                    gl.ClearColor(0f, 0f, 0f, 0f);
                    gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                    renderer.Render(
                        model, viewProj, view, proj, eye,
                        Vector3.Normalize(new Vector3(0.25f, 0.75f, -0.05f)), new Vector3(0.4f),
                        Vector3.UnitY, Vector3.Zero, new Vector3(0.6f),
                        StudioViewMode.Lit, wireOverlay: false, shadersEnabled: true);
                    var pixels = new byte[size * size * 4];
                    gl.ReadPixels(0, 0, size, size, PixelFormat.Rgba, PixelType.UnsignedByte, pixels.AsSpan());
                    return pixels;
                }

                byte[] basePixels = RenderWithGear(0);
                byte[] gearOnePixels = RenderWithGear(1);
                int redDominantBase = Enumerable.Range(0, size * size).Count(i =>
                    basePixels[i * 4 + 3] > 0 && basePixels[i * 4] > 180 && basePixels[i * 4 + 2] < 80);
                int redDominantGearOne = Enumerable.Range(0, size * size).Count(i =>
                    gearOnePixels[i * 4 + 3] > 0 && gearOnePixels[i * 4] > 180 && gearOnePixels[i * 4 + 2] < 80);

                Assert.Equal(0, redDominantBase);
                Assert.True(redDominantGearOne > 20, $"Expected red outline pixels when Gear=1, got {redDominantGearOne}");
                Assert.Equal(GLEnum.NoError, gl.GetError());

                gl.DeleteFramebuffer(fbo);
                gl.DeleteTexture(colorTex);
                gl.DeleteRenderbuffer(depthRbo);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
