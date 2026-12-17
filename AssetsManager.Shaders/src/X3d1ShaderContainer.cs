using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace AssetsManager.Shaders
{
    /// <summary>
    /// Parses Riot's X3D1 (v2) shader cache wrapper introduced in League of Legends 17.1 PBE,
    /// where DXBC containers have their RDEF chunk stripped and replaced by an XXH32-hashed
    /// reflection header plus fixed high t-register slots for shared engine resources.
    /// </summary>
    internal static class X3d1ShaderContainer
    {
        private const uint SupportedVersion = 2;
        private const int TrailerBytes = 12;

        // D3D10/11 SM5 SHEX declaration opcodes.
        private const uint OpcodeDclResource = 88;
        private const uint OpcodeDclSampler = 90;
        private const uint OpcodeDclResourceRaw = 161;
        private const uint OpcodeDclResourceStructured = 162;

        private readonly record struct X3d1Var(uint Hash, uint Offset, uint Size);
        private readonly record struct X3d1Cbuffer(uint Hash, uint Slot, uint Size, X3d1Var[] Vars);
        private readonly record struct X3d1Resource(uint Hash, uint Slot, byte Flag);

        private readonly record struct X3d1Header(
            X3d1Cbuffer[] ConstantBuffers,
            X3d1Resource[] Samplers,
            X3d1Resource[] Textures,
            X3d1Resource[] DataBuffers,
            uint[] SharedTextures,
            uint[] SharedDataBuffers,
            int DxbcOffset);

        private readonly record struct ShexResourceDecl(
            uint Register,
            ShaderResourceKind Kind,
            ShaderResourceDimension Dimension);

        private static readonly Dictionary<uint, string> KnownConstantBuffers = BuildHashMap(
            "$Globals",
            "BonesCB",
            "PerFrameVertexCB",
            "PerFramePixelCB",
            "CharacterPerDrawVertexCB",
            "CharacterPerDrawPS",
            "VFXDynamicPerParticleInstanceCBVS",
            "VFXDynamicPerParticleInstanceCBPS",
            "GrassDisortVS",
            "IBL_CUBEMAP_SCALES_BUFFER",
            "EnvironmentTransitionVertexCB",
            "EnvironmentTransitionPixelCB",
            "MantisSharedMapParameters",
            "ClusterData",
            "GameplayTexture");

        private static readonly Dictionary<uint, string> KnownSharedSamplers = BuildSuffixHashMap(
            "_SharedSampler",
            "Clamp_No_Mip",
            "Clamp_Linear_Mip",
            "Clamp_Nearest_Mip",
            "Shadow_PCF_Border",
            "Wrap_Linear_Mip",
            "Wrap_No_Mip",
            "Wrap_Nearest_Mip",
            "Border_Linear_Mip",
            "Border_No_Mip",
            "Mirror_Linear_Mip",
            "Mirror_No_Mip");

        private static readonly Dictionary<uint, (string Name, uint FixedRegister)> KnownSharedTextures =
            new()
            {
                [Hash("sVfxCustomDepthTexture")] = ("sVfxCustomDepthTexture_SharedTexture", 92),
                [Hash("GAMEPLAY_TEXTURE")] = ("GAMEPLAY_TEXTURE_SharedTexture", 95),
                [Hash("CLOUD_CARDS")] = ("CLOUD_CARDS_SharedTexture", 97),
                [Hash("CLUSTER_MAP")] = ("CLUSTER_MAP_SharedTexture", 101),
                [Hash("DYNAMIC_ENV_LIGHT_IDS")] = ("DYNAMIC_ENV_LIGHT_IDS_SharedTexture", 103),
                [Hash("DYNAMIC_ENV_LIGHT_FACTOR")] = ("DYNAMIC_ENV_LIGHT_FACTOR_SharedTexture", 104),
                [Hash("PIXEL_COLOR_REMAP_RAMP")] = ("PIXEL_COLOR_REMAP_RAMP_SharedTexture", 105),
                [Hash("NAV_GRID_TYPE_MASK")] = ("NAV_GRID_TYPE_MASK_SharedTexture", 107),
                [Hash("POINT_SHADOW_MAP_DEPTH_PCF")] = ("POINT_SHADOW_MAP_DEPTH_PCF_SharedTexture", 108),
                [Hash("SPOT_SHADOW_MAP_DEPTH_PCF")] = ("SPOT_SHADOW_MAP_DEPTH_PCF_SharedTexture", 109),
                [Hash("NAVMESH_MASK_TEXTURE")] = ("NAVMESH_MASK_TEXTURE_SharedTexture", 110),
                [Hash("GRASS_TINT_MAP_ALTERNATE")] = ("GRASS_TINT_MAP_ALTERNATE_SharedTexture", 112),
                [Hash("SPOT_PROJECTED_TEXTURE")] = ("SPOT_PROJECTED_TEXTURE_SharedTexture", 113),
                [Hash("GRASS_TINT_MAP")] = ("GRASS_TINT_MAP_SharedTexture", 114),
                [Hash("LIGHT_GRID_TEXTURE")] = ("LIGHT_GRID_TEXTURE_SharedTexture", 115),
                [Hash("IBL_CUBEMAP")] = ("IBL_CUBEMAP_SharedTexture", 116),
                [Hash("SHADOW_MAP_DEPTH_PCF")] = ("SHADOW_MAP_DEPTH_PCF_SharedTexture", 117),
                [Hash("CLOUDS_TEXTURE")] = ("CLOUDS_TEXTURE_SharedTexture", 118),
                [Hash("FOW_MAP")] = ("FOW_MAP_SharedTexture", 119),
                [Hash("UI_PRIMARY_TEXTURE")] = ("UI_PRIMARY_TEXTURE_SharedTexture", 120),
                [Hash("ENV_CUBE")] = ("ENV_CUBE_SharedTexture", 122),
                [Hash("TERRAIN_BLEND")] = ("TERRAIN_BLEND_SharedTexture", 123),
                [Hash("SAMPLER_BACK_BUFFER_COPY")] = ("SAMPLER_BACK_BUFFER_COPY_SharedTexture", 126),
                [Hash("sDepthTexture")] = ("sDepthTexture_SharedTexture", 127),
                [Hash("SAMPLER_GAMMA_LOOK_UP")] = ("SAMPLER_GAMMA_LOOK_UP_SharedTexture", uint.MaxValue),
            };

        private static readonly Dictionary<uint, (string Name, uint FixedRegister)> KnownSharedBuffers =
            new()
            {
                [Hash("IBL_CUBEMAP_SCALES")] = ("IBL_CUBEMAP_SCALES_SharedDataBuffer", 85),
                [Hash("CLUSTER_DATA_BUFFER")] = ("CLUSTER_DATA_BUFFER_SharedDataBuffer", 87),
                [Hash("LightRegionInfo")] = ("LightRegionInfo_SharedDataBuffer", 88),
                [Hash("ParticleQuadInstanceInfo")] = ("ParticleQuadInstanceInfo_SharedDataBuffer", 122),
                [Hash("ParticleMeshInstanceInfo")] = ("ParticleMeshInstanceInfo_SharedDataBuffer", 123),
                [Hash("ParticleInstanceInfo")] = ("ParticleInstanceInfo_SharedDataBuffer", 124),
            };

        private static readonly Dictionary<uint, string> KnownMaterialNames = BuildHashMap(
            // Common skinned / static / map textures
            "DIFFUSE_MAP",
            "EMISSIVE_MAP",
            "NORMAL_MAP",
            "RMA_MAP",
            "BAKED_LIGHT",
            "STATIONARY_LIGHT",
            "LIGHTMAP",
            "MASK_TEXTURE",
            // Native VFX particle textures
            "TEXTURE",
            "TEXTUREMULT",
            "PARTICLE_COLOR_TEXTURE",
            "sPalettesTexture",
            "sAlphaErosionTexture",
            "REFLECTION_MAP",
            "REFLECTION_MAP_TX",
            // Engine / preview globals
            "WORLD_MATRIX",
            "WORLD_MATRIX_INV",
            "mWorld",
            "BONES",
            "MESH_CENTER",
            "BAKED_LIGHT_SCALE_AND_BIAS",
            "STATIONARY_LIGHT_SCALE_AND_BIAS",
            // Native VFX particle globals
            "TEXTURE_INFO",
            "TEXTURE_INFO_2",
            "PARTICLE_DEPTH_PUSH_PULL",
            "AlphaTestReferenceValue",
            "cAlphaErosionParams",
            "cAlphaErosionTextureMixer",
            "cPaletteSelectMain",
            "cPaletteSrcMixerMain",
            "kColorFactor",
            "cSoftParticleParams",
            "cSoftParticleControl",
            "vFresnel",
            "vReflection",
            "vReflectionFColor",
            "DistortionPower",
            "vParticleUVTransform",
            "vParticleUVTransformMult",
            "COLOR_LOOKUP_UV");

        internal static bool IsX3d1(ReadOnlySpan<byte> bytes) =>
            bytes.Length >= 8 &&
            bytes[0] == (byte)'X' &&
            bytes[1] == (byte)'3' &&
            bytes[2] == (byte)'D' &&
            bytes[3] == (byte)'1';

        internal static byte[] TrimRecord(ReadOnlySpan<byte> bytes)
        {
            X3d1Header header = ParseHeader(bytes);
            ReadOnlySpan<byte> dxbc = bytes.Slice(header.DxbcOffset);
            byte[] trimmedDxbc = DxbcReflection.TrimContainer(dxbc);
            byte[] result = new byte[header.DxbcOffset + trimmedDxbc.Length];
            bytes.Slice(0, header.DxbcOffset).CopyTo(result);
            trimmedDxbc.CopyTo(result.AsSpan(header.DxbcOffset));
            return result;
        }

        internal static byte[] ExtractDxbc(ReadOnlySpan<byte> bytes)
        {
            X3d1Header header = ParseHeader(bytes);
            return DxbcReflection.TrimContainer(bytes.Slice(header.DxbcOffset));
        }

        internal static ShaderReflectionData Reflect(
            ReadOnlySpan<byte> bytes,
            IReadOnlyCollection<string> knownNames,
            Func<ReadOnlySpan<byte>, IReadOnlyDictionary<string, byte[]>> readDxbcChunks,
            Func<byte[], IReadOnlyList<ShaderSignatureData>> readSignature)
        {
            X3d1Header header = ParseHeader(bytes);
            byte[] dxbc = DxbcReflection.TrimContainer(bytes.Slice(header.DxbcOffset));
            IReadOnlyDictionary<string, byte[]> chunks = readDxbcChunks(dxbc);

            IReadOnlyList<ShaderSignatureData> inputs = chunks.TryGetValue("ISGN", out byte[] isgn)
                ? readSignature(isgn)
                : Array.Empty<ShaderSignatureData>();
            IReadOnlyList<ShaderSignatureData> outputs = chunks.TryGetValue("OSGN", out byte[] osgn)
                ? readSignature(osgn)
                : Array.Empty<ShaderSignatureData>();

            byte major = 5;
            byte minor = 0;
            var shexResources = new Dictionary<uint, ShexResourceDecl>();
            if (chunks.TryGetValue("SHEX", out byte[] shex) || chunks.TryGetValue("SHDR", out shex))
                ParseShexDeclarations(shex, out major, out minor, shexResources);

            Dictionary<uint, string> dynamicNames = BuildDynamicNameMap(knownNames);

            var resources = new List<ShaderResourceData>();
            var constantBuffers = new List<ShaderConstantBufferData>(header.ConstantBuffers.Length);

            foreach (X3d1Cbuffer cb in header.ConstantBuffers)
            {
                string cbName = ResolveConstantBufferName(cb.Hash, cb.Slot, dynamicNames);
                var members = new List<ShaderMemberData>(cb.Vars.Length);
                foreach (X3d1Var v in cb.Vars)
                {
                    string memberName = ResolveGlobalMemberName(v.Hash, dynamicNames);
                    members.Add(new ShaderMemberData(
                        memberName,
                        v.Offset,
                        v.Size,
                        Used: true,
                        InferMemberType(v.Size)));
                }

                // X3D1 omits member lists for fixed engine CBs; synthesize the fixed-offset members
                // consumed by the particle prelude (BONES, mWorld) and orthographic depth adapter.
                if (members.Count == 0)
                {
                    if (cbName == "PerFramePixelCB" && cb.Size >= 96)
                    {
                        members.Add(new ShaderMemberData(
                            "cDepthConversionParams", Offset: 80, Size: 16, Used: true, InferMemberType(16)));
                    }
                    else if (cbName == "BonesCB" && cb.Size >= 48)
                    {
                        members.Add(new ShaderMemberData(
                            "BONES", Offset: 0, Size: cb.Size, Used: true, InferMemberType(cb.Size)));
                    }
                    else if (cbName == "CharacterPerDrawVertexCB" && cb.Size >= 64)
                    {
                        members.Add(new ShaderMemberData(
                            "mWorld", Offset: 0, Size: 64, Used: true, InferMemberType(64)));
                    }
                }

                constantBuffers.Add(new ShaderConstantBufferData(cbName, cb.Size, cb.Slot, members));
                resources.Add(new ShaderResourceData(
                    cbName,
                    ShaderResourceKind.Cbuffer,
                    ShaderResourceDimension.Unknown,
                    cb.Slot,
                    Count: 1,
                    RawKind: 0,
                    RawDimension: 0));
            }

            foreach (X3d1Resource sampler in header.Samplers)
            {
                string samplerName = ResolveSamplerName(sampler.Hash, sampler.Slot, dynamicNames);
                resources.Add(new ShaderResourceData(
                    samplerName,
                    ShaderResourceKind.Sampler,
                    ShaderResourceDimension.Unknown,
                    sampler.Slot,
                    Count: 1,
                    RawKind: 3,
                    RawDimension: 0));
            }

            var boundTRegisters = new HashSet<uint>();

            foreach (X3d1Resource tex in header.Textures)
            {
                // Flag 1 marks UAV / writable textures (uN), not SRV textures (tN).
                if (tex.Flag != 0)
                    continue;

                boundTRegisters.Add(tex.Slot);
                ShaderResourceDimension dim = shexResources.TryGetValue(tex.Slot, out ShexResourceDecl decl)
                    ? decl.Dimension
                    : ShaderResourceDimension.Texture2D;
                ShaderResourceKind kind = decl.Kind != default ? decl.Kind : ShaderResourceKind.Texture;
                string texName = ResolveTextureName(tex.Hash, tex.Slot, dynamicNames);
                resources.Add(new ShaderResourceData(
                    texName,
                    kind,
                    dim,
                    tex.Slot,
                    Count: 1,
                    RawKind: 2,
                    RawDimension: 0));
            }

            foreach (X3d1Resource buf in header.DataBuffers)
            {
                boundTRegisters.Add(buf.Slot);
                ShaderResourceDimension dim = shexResources.TryGetValue(buf.Slot, out ShexResourceDecl decl)
                    ? decl.Dimension
                    : ShaderResourceDimension.Buffer;
                ShaderResourceKind kind = decl.Kind != default ? decl.Kind : ShaderResourceKind.Structured;
                string bufName = ResolveTextureName(buf.Hash, buf.Slot, dynamicNames);
                resources.Add(new ShaderResourceData(
                    bufName,
                    kind,
                    dim,
                    buf.Slot,
                    Count: 1,
                    RawKind: 5,
                    RawDimension: 1));
            }

            foreach (uint sharedHash in header.SharedTextures)
            {
                if (KnownSharedTextures.TryGetValue(sharedHash, out var info) &&
                    info.FixedRegister != uint.MaxValue &&
                    shexResources.TryGetValue(info.FixedRegister, out ShexResourceDecl decl) &&
                    boundTRegisters.Add(info.FixedRegister))
                {
                    resources.Add(new ShaderResourceData(
                        info.Name,
                        decl.Kind,
                        decl.Dimension,
                        info.FixedRegister,
                        Count: 1,
                        RawKind: 2,
                        RawDimension: 0));
                }
            }

            foreach (uint sharedHash in header.SharedDataBuffers)
            {
                if (KnownSharedBuffers.TryGetValue(sharedHash, out var info) &&
                    shexResources.TryGetValue(info.FixedRegister, out ShexResourceDecl decl) &&
                    boundTRegisters.Add(info.FixedRegister))
                {
                    resources.Add(new ShaderResourceData(
                        info.Name,
                        decl.Kind,
                        decl.Dimension,
                        info.FixedRegister,
                        Count: 1,
                        RawKind: 5,
                        RawDimension: 1));
                }
            }

            // Keep any remaining SHEX t-register declared by the shader (e.g. newly added shared textures)
            // so SPIRV-Cross always sees a named binding with its exact dimension.
            foreach (ShexResourceDecl decl in shexResources.Values.OrderBy(item => item.Register))
            {
                if (!boundTRegisters.Add(decl.Register))
                    continue;
                string fallbackName = decl.Kind == ShaderResourceKind.Structured
                    ? $"SharedDataBuffer_t{decl.Register}_SharedDataBuffer"
                    : $"SharedTexture_t{decl.Register}_SharedTexture";
                resources.Add(new ShaderResourceData(
                    fallbackName,
                    decl.Kind,
                    decl.Dimension,
                    decl.Register,
                    Count: 1,
                    RawKind: decl.Kind == ShaderResourceKind.Structured ? 5u : 2u,
                    RawDimension: 0));
            }

            return new ShaderReflectionData(major, minor, resources, constantBuffers, inputs, outputs);
        }

        private static X3d1Header ParseHeader(ReadOnlySpan<byte> bytes)
        {
            if (!IsX3d1(bytes))
                throw new InvalidDataException("Not an X3D1 shader container.");

            int pos = 4;
            uint version = ReadU32(bytes, ref pos);
            if (version != SupportedVersion)
                throw new InvalidDataException($"Unsupported X3D1 shader container version {version}.");

            uint cbCount = ReadU32(bytes, ref pos);
            var cbs = new X3d1Cbuffer[cbCount];
            for (uint i = 0; i < cbCount; i++)
            {
                uint hash = ReadU32(bytes, ref pos);
                uint slot = ReadU32(bytes, ref pos);
                uint size = ReadU32(bytes, ref pos);
                uint varCount = ReadU32(bytes, ref pos);
                var vars = new X3d1Var[varCount];
                for (uint v = 0; v < varCount; v++)
                {
                    uint vHash = ReadU32(bytes, ref pos);
                    uint vOff = ReadU32(bytes, ref pos);
                    uint vSize = ReadU32(bytes, ref pos);
                    vars[v] = new X3d1Var(vHash, vOff, vSize);
                }
                cbs[i] = new X3d1Cbuffer(hash, slot, size, vars);
            }

            X3d1Resource[] samplers = ReadResourceList(bytes, ref pos);
            X3d1Resource[] textures = ReadResourceList(bytes, ref pos);
            X3d1Resource[] dataBuffers = ReadResourceList(bytes, ref pos);
            uint[] sharedTextures = ReadHashList(bytes, ref pos);
            uint[] sharedDataBuffers = ReadHashList(bytes, ref pos);

            if (pos > bytes.Length - TrailerBytes)
                throw new InvalidDataException("X3D1 shader header is truncated before DXBC payload.");
            pos += TrailerBytes;

            if (pos > bytes.Length - 4 ||
                bytes[pos] != (byte)'D' || bytes[pos + 1] != (byte)'X' ||
                bytes[pos + 2] != (byte)'B' || bytes[pos + 3] != (byte)'C')
            {
                throw new InvalidDataException($"X3D1 shader payload at offset {pos} is not a DXBC container.");
            }

            return new X3d1Header(cbs, samplers, textures, dataBuffers, sharedTextures, sharedDataBuffers, pos);
        }

        private static X3d1Resource[] ReadResourceList(ReadOnlySpan<byte> bytes, ref int pos)
        {
            uint count = ReadU32(bytes, ref pos);
            var list = new X3d1Resource[count];
            for (uint i = 0; i < count; i++)
            {
                uint hash = ReadU32(bytes, ref pos);
                uint slot = ReadU32(bytes, ref pos);
                if (pos >= bytes.Length)
                    throw new InvalidDataException("X3D1 resource entry is truncated.");
                byte flag = bytes[pos++];
                list[i] = new X3d1Resource(hash, slot, flag);
            }
            return list;
        }

        private static uint[] ReadHashList(ReadOnlySpan<byte> bytes, ref int pos)
        {
            uint count = ReadU32(bytes, ref pos);
            var list = new uint[count];
            for (uint i = 0; i < count; i++)
                list[i] = ReadU32(bytes, ref pos);
            return list;
        }

        private static void ParseShexDeclarations(
            byte[] shex,
            out byte major,
            out byte minor,
            Dictionary<uint, ShexResourceDecl> resources)
        {
            major = 5;
            minor = 0;
            if (shex == null || shex.Length < 8)
                return;

            ReadOnlySpan<byte> span = shex;
            uint verToken = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(0, 4));
            major = (byte)((verToken >> 4) & 0xFu);
            minor = (byte)(verToken & 0xFu);

            int pos = 8;
            while (pos + 4 <= span.Length)
            {
                uint op = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(pos, 4));
                uint opcode = op & 0x7FFu;
                int opLen = (int)((op >> 24) & 0x7Fu);
                if (opLen <= 0 || pos + opLen * 4 > span.Length)
                    break;

                if (opcode == OpcodeDclResource && opLen >= 3)
                {
                    uint reg = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(pos + 8, 4));
                    uint rawDim = (op >> 11) & 0x1Fu;
                    resources[reg] = new ShexResourceDecl(
                        reg,
                        ShaderResourceKind.Texture,
                        MapShexDimension(rawDim));
                }
                else if ((opcode == OpcodeDclResourceRaw || opcode == OpcodeDclResourceStructured) && opLen >= 3)
                {
                    uint reg = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(pos + 8, 4));
                    resources[reg] = new ShexResourceDecl(
                        reg,
                        ShaderResourceKind.Structured,
                        ShaderResourceDimension.Buffer);
                }

                pos += opLen * 4;
            }
        }

        private static ShaderResourceDimension MapShexDimension(uint rawDim) => rawDim switch
        {
            1 => ShaderResourceDimension.Buffer,
            2 => ShaderResourceDimension.Texture1D,
            3 or 4 => ShaderResourceDimension.Texture2D,
            5 => ShaderResourceDimension.Texture3D,
            6 => ShaderResourceDimension.Cube,
            7 => ShaderResourceDimension.Texture1DArray,
            8 or 9 => ShaderResourceDimension.Texture2DArray,
            10 => ShaderResourceDimension.CubeArray,
            _ => ShaderResourceDimension.Other
        };

        private static ShaderMemberTypeData InferMemberType(uint size) => size switch
        {
            <= 4 => new ShaderMemberTypeData(ShaderScalarKind.Float, 1, 1, 0, ShaderTypeClass.Scalar, 3, 0),
            <= 8 => new ShaderMemberTypeData(ShaderScalarKind.Float, 1, 2, 0, ShaderTypeClass.Vector, 3, 1),
            <= 12 => new ShaderMemberTypeData(ShaderScalarKind.Float, 1, 3, 0, ShaderTypeClass.Vector, 3, 1),
            <= 16 => new ShaderMemberTypeData(ShaderScalarKind.Float, 1, 4, 0, ShaderTypeClass.Vector, 3, 1),
            48 => new ShaderMemberTypeData(ShaderScalarKind.Float, 3, 4, 0, ShaderTypeClass.MatrixRows, 3, 2),
            64 => new ShaderMemberTypeData(ShaderScalarKind.Float, 4, 4, 0, ShaderTypeClass.MatrixColumns, 3, 3),
            _ => new ShaderMemberTypeData(ShaderScalarKind.Float, 1, 4, (ushort)(size / 16u), ShaderTypeClass.Vector, 3, 1)
        };

        private static Dictionary<uint, string> BuildDynamicNameMap(IReadOnlyCollection<string> knownNames)
        {
            if (knownNames == null || knownNames.Count == 0)
                return null;

            var map = new Dictionary<uint, string>();
            foreach (string raw in knownNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string trimmed = raw.Trim();
                map.TryAdd(Hash(trimmed), trimmed);
                if (trimmed.EndsWith("__TX", StringComparison.Ordinal))
                {
                    string stem = trimmed[..^4];
                    map.TryAdd(Hash(stem), stem);
                }
                else if (trimmed.EndsWith("__SMP", StringComparison.Ordinal))
                {
                    string stem = trimmed[..^5];
                    map.TryAdd(Hash(stem), stem);
                }
            }
            return map;
        }

        private static string ResolveConstantBufferName(uint hash, uint slot, Dictionary<uint, string> dynamicNames)
        {
            if (KnownConstantBuffers.TryGetValue(hash, out string known))
                return known;
            if (dynamicNames != null && dynamicNames.TryGetValue(hash, out string dynamicName))
                return dynamicName;
            return $"CB_{slot}_{hash:x8}";
        }

        private static string ResolveGlobalMemberName(uint hash, Dictionary<uint, string> dynamicNames)
        {
            if (dynamicNames != null && dynamicNames.TryGetValue(hash, out string dynamicName))
                return dynamicName;
            if (KnownMaterialNames.TryGetValue(hash, out string known))
                return known;
            return $"u_{hash:x8}";
        }

        private static string ResolveSamplerName(uint hash, uint slot, Dictionary<uint, string> dynamicNames)
        {
            if (KnownSharedSamplers.TryGetValue(hash, out string shared))
                return shared;
            if (dynamicNames != null && dynamicNames.TryGetValue(hash, out string dynamicName))
                return dynamicName.EndsWith("__SMP", StringComparison.Ordinal) ? dynamicName : dynamicName + "__SMP";
            if (KnownMaterialNames.TryGetValue(hash, out string known))
                return known + "__SMP";
            return $"s_{slot}_{hash:x8}__SMP";
        }

        private static string ResolveTextureName(uint hash, uint slot, Dictionary<uint, string> dynamicNames)
        {
            if (dynamicNames != null && dynamicNames.TryGetValue(hash, out string dynamicName))
                return dynamicName.EndsWith("__TX", StringComparison.Ordinal) ? dynamicName : dynamicName + "__TX";
            if (KnownMaterialNames.TryGetValue(hash, out string known))
                return known + "__TX";
            return $"t_{slot}_{hash:x8}__TX";
        }

        private static uint ReadU32(ReadOnlySpan<byte> bytes, ref int pos)
        {
            if (pos > bytes.Length - sizeof(uint))
                throw new InvalidDataException($"X3D1 header is truncated at offset {pos}.");
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(pos, sizeof(uint)));
            pos += sizeof(uint);
            return value;
        }

        private static Dictionary<uint, string> BuildHashMap(params string[] names)
        {
            var map = new Dictionary<uint, string>(names.Length);
            foreach (string name in names)
                map.TryAdd(Hash(name), name);
            return map;
        }

        private static Dictionary<uint, string> BuildSuffixHashMap(string suffix, params string[] stems)
        {
            var map = new Dictionary<uint, string>(stems.Length);
            foreach (string stem in stems)
                map.TryAdd(Hash(stem), stem + suffix);
            return map;
        }

        /// <summary>XXH32(seed = 0) over ASCII bytes, matching Riot's X3D1 reflection hash.</summary>
        internal static uint Hash(string text)
        {
            const uint p1 = 2654435761u;
            const uint p2 = 2246822519u;
            const uint p3 = 3266489917u;
            const uint p4 = 668265263u;
            const uint p5 = 374761393u;

            byte[] data = Encoding.ASCII.GetBytes(text);
            int len = data.Length;
            int idx = 0;
            uint h32;

            if (len >= 16)
            {
                uint v1 = unchecked(p1 + p2);
                uint v2 = p2;
                uint v3 = 0;
                uint v4 = unchecked(0u - p1);
                int limit = len - 16;
                do
                {
                    v1 = BitOperations.RotateLeft(v1 + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(idx, 4)) * p2, 13) * p1;
                    v2 = BitOperations.RotateLeft(v2 + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(idx + 4, 4)) * p2, 13) * p1;
                    v3 = BitOperations.RotateLeft(v3 + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(idx + 8, 4)) * p2, 13) * p1;
                    v4 = BitOperations.RotateLeft(v4 + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(idx + 12, 4)) * p2, 13) * p1;
                    idx += 16;
                } while (idx <= limit);

                h32 = BitOperations.RotateLeft(v1, 1) +
                      BitOperations.RotateLeft(v2, 7) +
                      BitOperations.RotateLeft(v3, 12) +
                      BitOperations.RotateLeft(v4, 18);
            }
            else
            {
                h32 = p5;
            }

            h32 += (uint)len;

            while (idx <= len - 4)
            {
                h32 += BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(idx, 4)) * p3;
                h32 = BitOperations.RotateLeft(h32, 17) * p4;
                idx += 4;
            }

            while (idx < len)
            {
                h32 += data[idx] * p5;
                h32 = BitOperations.RotateLeft(h32, 11) * p1;
                idx++;
            }

            h32 ^= h32 >> 15;
            h32 *= p2;
            h32 ^= h32 >> 13;
            h32 *= p3;
            h32 ^= h32 >> 16;
            return h32;
        }
    }
}
