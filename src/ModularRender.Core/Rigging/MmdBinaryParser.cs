using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Pure-C# binary parser for MikuMikuDance **PMX 2.0 / 2.1** (<c>.pmx</c>) and **PMD 1.0** (<c>.pmd</c>)
/// character models, reading geometry, skinning weights (BDEF1/BDEF2/BDEF4/SDEF/QDEF), materials &amp; textures,
/// skeleton bones, vertex/group morphs, rigid bodies, and spring joints with zero external dependencies.
/// </summary>
public static class MmdBinaryParser
{
    public static bool IsMmdFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".pmx", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".pmd", StringComparison.OrdinalIgnoreCase);
    }

    public static MmdModelDocument ParseFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"MMD model file not found: '{filePath}'.", filePath);

        using var stream = File.OpenRead(filePath);
        return Parse(stream, filePath);
    }

    /// <summary>
    /// Fast helper used by <c>ProjectPackager</c> to collect all unique relative sibling texture paths
    /// referenced by a <c>.pmx</c> or <c>.pmd</c> file without building Godot resources.
    /// </summary>
    public static IReadOnlyList<string> ExtractReferencedTexturePaths(string filePath)
    {
        if (!IsMmdFilePath(filePath) || !File.Exists(filePath))
            return [];

        try
        {
            var doc = ParseFile(filePath);
            return doc.GetReferencedRelativeTexturePaths();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException)
        {
            return [];
        }
    }

    public static MmdModelDocument Parse(Stream stream, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);

        var magic = reader.ReadBytes(3);
        if (magic.Length < 3)
            throw new InvalidDataException("MMD file is truncated (fewer than 3 header bytes).");

        if (magic[0] == (byte)'P' && magic[1] == (byte)'M' && magic[2] == (byte)'X')
        {
            var fourth = reader.ReadByte();
            if (fourth != (byte)' ')
                throw new InvalidDataException("Invalid PMX signature (expected 'PMX ').");
            return ParsePmx(reader, sourcePath);
        }

        if (magic[0] == (byte)'P' && magic[1] == (byte)'m' && magic[2] == (byte)'d')
        {
            return ParsePmd(reader, sourcePath);
        }

        throw new InvalidDataException($"Unrecognized MMD header signature '{Encoding.ASCII.GetString(magic)}'. Expected 'PMX ' or 'Pmd'.");
    }

    private static MmdModelDocument ParsePmx(BinaryReader reader, string? sourcePath)
    {
        var version = reader.ReadSingle();
        if (version < 1.99f || version > 2.2f)
            throw new InvalidDataException($"Unsupported PMX version {version:0.0} (expected 2.0 or 2.1).");

        var globalsCount = reader.ReadByte();
        if (globalsCount < 8)
            throw new InvalidDataException($"Invalid PMX globals count {globalsCount} (expected >= 8).");

        var globals = reader.ReadBytes(globalsCount);
        var encoding = globals[0] == 0 ? Encoding.Unicode : Encoding.UTF8;
        var extraVec4Count = globals[1];
        var vertIdxSize = globals[2];
        var texIdxSize = globals[3];
        var matIdxSize = globals[4];
        var boneIdxSize = globals[5];
        var morphIdxSize = globals[6];
        var rbIdxSize = globals[7];

        var nameLocal = ReadPmxString(reader, encoding);
        var nameEnglish = ReadPmxString(reader, encoding);
        var commentLocal = ReadPmxString(reader, encoding);
        _ = ReadPmxString(reader, encoding); // commentEnglish

        // 1. Vertices
        var vertCount = reader.ReadInt32();
        if (vertCount < 0 || vertCount > 2_000_000)
            throw new InvalidDataException($"Invalid PMX vertex count: {vertCount}.");

        var vertices = new MmdVertex[vertCount];
        for (var i = 0; i < vertCount; i++)
        {
            var pos = ReadVec3(reader);
            var nrm = ReadVec3(reader);
            var uv = ReadVec2(reader);
            if (extraVec4Count > 0)
                reader.BaseStream.Seek(extraVec4Count * 16L, SeekOrigin.Current);

            var deformType = reader.ReadByte();
            int b0 = 0, b1 = 0, b2 = 0, b3 = 0;
            float w0 = 1f, w1 = 0f, w2 = 0f, w3 = 0f;

            switch (deformType)
            {
                case 0: // BDEF1
                    b0 = ReadSignedIndex(reader, boneIdxSize);
                    w0 = 1f;
                    break;
                case 1: // BDEF2
                    b0 = ReadSignedIndex(reader, boneIdxSize);
                    b1 = ReadSignedIndex(reader, boneIdxSize);
                    w0 = reader.ReadSingle();
                    w1 = 1f - w0;
                    break;
                case 2: // BDEF4
                case 4: // QDEF (PMX 2.1)
                    b0 = ReadSignedIndex(reader, boneIdxSize);
                    b1 = ReadSignedIndex(reader, boneIdxSize);
                    b2 = ReadSignedIndex(reader, boneIdxSize);
                    b3 = ReadSignedIndex(reader, boneIdxSize);
                    w0 = reader.ReadSingle();
                    w1 = reader.ReadSingle();
                    w2 = reader.ReadSingle();
                    w3 = reader.ReadSingle();
                    break;
                case 3: // SDEF -> decode weights cleanly and skip C, R0, R1 (36 bytes)
                    b0 = ReadSignedIndex(reader, boneIdxSize);
                    b1 = ReadSignedIndex(reader, boneIdxSize);
                    w0 = reader.ReadSingle();
                    w1 = 1f - w0;
                    reader.BaseStream.Seek(36L, SeekOrigin.Current);
                    break;
                default:
                    throw new InvalidDataException($"Unsupported PMX vertex deform type {deformType} at vertex {i}.");
            }

            _ = reader.ReadSingle(); // edgeScale

            NormalizeSkinWeights(ref b0, ref b1, ref b2, ref b3, ref w0, ref w1, ref w2, ref w3);
            vertices[i] = new MmdVertex(pos, nrm, uv, b0, b1, b2, b3, w0, w1, w2, w3);
        }

        // 2. Surfaces (triangle vertex indices)
        var indexCount = reader.ReadInt32();
        if (indexCount < 0 || indexCount > 12_000_000)
            throw new InvalidDataException($"Invalid PMX surface index count: {indexCount}.");

        var indices = new int[indexCount];
        for (var i = 0; i < indexCount; i++)
            indices[i] = ReadVertexIndex(reader, vertIdxSize);

        // 3. Textures
        var texCount = reader.ReadInt32();
        if (texCount < 0 || texCount > 100_000)
            throw new InvalidDataException($"Invalid PMX texture count: {texCount}.");

        var textures = new string[texCount];
        for (var i = 0; i < texCount; i++)
            textures[i] = ReadPmxString(reader, encoding).Replace('\\', '/').Trim();

        // 4. Materials
        var matCount = reader.ReadInt32();
        if (matCount < 0 || matCount > 100_000)
            throw new InvalidDataException($"Invalid PMX material count: {matCount}.");

        var materials = new MmdMaterial[matCount];
        var runningIdxOffset = 0;
        for (var i = 0; i < matCount; i++)
        {
            var mName = ReadPmxString(reader, encoding);
            var mNameEn = ReadPmxString(reader, encoding);
            var diffuse = ReadColor4(reader);
            var specular = ReadColor3(reader);
            var specPower = reader.ReadSingle();
            var ambient = ReadColor3(reader);
            var flags = reader.ReadByte();
            var edgeColor = ReadColor4(reader);
            var edgeSize = reader.ReadSingle();
            var diffTexIdx = ReadSignedIndex(reader, texIdxSize);
            var sphTexIdx = ReadSignedIndex(reader, texIdxSize);
            var sphMode = (MmdSphereMode)reader.ReadByte();
            var sharedToonFlag = reader.ReadByte();
            int toonTexIdx;
            if (sharedToonFlag == 1)
                toonTexIdx = reader.ReadByte();
            else
                toonTexIdx = ReadSignedIndex(reader, texIdxSize);

            _ = ReadPmxString(reader, encoding); // memo
            var surfaceIndexCount = reader.ReadInt32();

            materials[i] = new MmdMaterial
            {
                Name = string.IsNullOrWhiteSpace(mName) ? $"Material_{i}" : mName,
                NameEnglish = string.IsNullOrWhiteSpace(mNameEn) ? null : mNameEn,
                DiffuseColor = diffuse,
                SpecularColor = specular,
                SpecularPower = specPower,
                AmbientColor = ambient,
                DoubleSided = (flags & 0x01) != 0,
                DrawEdge = (flags & 0x10) != 0,
                EdgeColor = edgeColor,
                EdgeSize = edgeSize,
                DiffuseTexturePath = ResolveTextureIndex(textures, diffTexIdx),
                SphereTexturePath = ResolveTextureIndex(textures, sphTexIdx),
                SphereMode = sphMode,
                ToonTexturePath = sharedToonFlag == 0 ? ResolveTextureIndex(textures, toonTexIdx) : null,
                IndexOffset = runningIdxOffset,
                IndexCount = Math.Max(0, surfaceIndexCount)
            };

            runningIdxOffset += Math.Max(0, surfaceIndexCount);
        }

        // 5. Bones
        var boneCount = reader.ReadInt32();
        if (boneCount < 0 || boneCount > 100_000)
            throw new InvalidDataException($"Invalid PMX bone count: {boneCount}.");

        var bones = new MmdBone[boneCount];
        for (var i = 0; i < boneCount; i++)
        {
            var bName = ReadPmxString(reader, encoding);
            var bNameEn = ReadPmxString(reader, encoding);
            var bPos = ReadVec3(reader);
            var parentIdx = ReadSignedIndex(reader, boneIdxSize);
            var layer = reader.ReadInt32();
            var flags = reader.ReadUInt16();

            if ((flags & 0x0001) != 0)
                _ = ReadSignedIndex(reader, boneIdxSize); // tail bone index
            else
                _ = ReadVec3(reader); // tail offset

            var inheritRotation = (flags & 0x0100) != 0;
            var inheritTranslation = (flags & 0x0200) != 0;
            var inheritParentIdx = -1;
            var inheritWeight = 0f;
            if (inheritRotation || inheritTranslation)
            {
                inheritParentIdx = ReadSignedIndex(reader, boneIdxSize);
                inheritWeight = reader.ReadSingle();
            }

            if ((flags & 0x0400) != 0)
                _ = ReadVec3(reader); // fixed axis

            if ((flags & 0x0800) != 0)
            {
                _ = ReadVec3(reader); // local X
                _ = ReadVec3(reader); // local Z
            }

            if ((flags & 0x2000) != 0)
                _ = reader.ReadInt32(); // external parent key

            var isIk = (flags & 0x0020) != 0;
            if (isIk)
            {
                _ = ReadSignedIndex(reader, boneIdxSize); // IK target
                _ = reader.ReadInt32();                   // loop count
                _ = reader.ReadSingle();                  // angle limit rad
                var linkCount = reader.ReadInt32();
                for (var l = 0; l < linkCount; l++)
                {
                    _ = ReadSignedIndex(reader, boneIdxSize);
                    var hasLimits = reader.ReadByte();
                    if (hasLimits != 0)
                    {
                        _ = ReadVec3(reader); // min angle
                        _ = ReadVec3(reader); // max angle
                    }
                }
            }

            bones[i] = new MmdBone
            {
                Index = i,
                Name = string.IsNullOrWhiteSpace(bName) ? (!string.IsNullOrWhiteSpace(bNameEn) ? bNameEn : $"Bone_{i}") : bName,
                NameEnglish = string.IsNullOrWhiteSpace(bNameEn) ? null : bNameEn,
                Position = bPos,
                ParentIndex = parentIdx >= 0 && parentIdx < boneCount && parentIdx != i ? parentIdx : -1,
                Layer = layer,
                IsIk = isIk,
                InheritRotation = inheritRotation && inheritParentIdx >= 0 && inheritParentIdx < boneCount && inheritParentIdx != i,
                InheritTranslation = inheritTranslation && inheritParentIdx >= 0 && inheritParentIdx < boneCount && inheritParentIdx != i,
                InheritParentIndex = inheritParentIdx >= 0 && inheritParentIdx < boneCount && inheritParentIdx != i ? inheritParentIdx : -1,
                InheritWeight = float.IsFinite(inheritWeight) ? inheritWeight : 0f
            };
        }

        // 6. Morphs (extract Vertex morphs, alpha-hiding Material morphs, and flatten Group morphs)
        var rawVertexMorphs = new Dictionary<int, MmdVertexMorph>();
        var rawMaterialVisMorphs = new Dictionary<int, MmdMaterialVisibilityMorph>();
        var rawGroupMorphs = new List<(int Index, string Name, string? NameEn, byte Panel, List<(int MorphIdx, float Weight)> Items)>();

        if (HasRemainingBytes(reader, 4))
        {
            var morphCount = reader.ReadInt32();
            if (morphCount < 0 || morphCount > 100_000)
                throw new InvalidDataException($"Invalid PMX morph count: {morphCount}.");

            for (var i = 0; i < morphCount; i++)
            {
                var mName = ReadPmxString(reader, encoding);
                var mNameEn = ReadPmxString(reader, encoding);
                var panel = reader.ReadByte();
                var morphType = reader.ReadByte();
                var elemCount = reader.ReadInt32();

                switch (morphType)
                {
                    case 0: // Group
                    {
                        var groupItems = new List<(int, float)>(Math.Max(0, elemCount));
                        for (var e = 0; e < elemCount; e++)
                        {
                            var subIdx = ReadSignedIndex(reader, morphIdxSize);
                            var weight = reader.ReadSingle();
                            groupItems.Add((subIdx, weight));
                        }

                        rawGroupMorphs.Add((i, mName, string.IsNullOrWhiteSpace(mNameEn) ? null : mNameEn, panel, groupItems));
                        break;
                    }
                    case 1: // Vertex
                    {
                        var offsets = new List<MmdVertexMorphOffset>(Math.Max(0, elemCount));
                        for (var e = 0; e < elemCount; e++)
                        {
                            var vIdx = ReadVertexIndex(reader, vertIdxSize);
                            var off = ReadVec3(reader);
                            if (vIdx >= 0 && vIdx < vertCount)
                                offsets.Add(new MmdVertexMorphOffset(vIdx, off));
                        }

                        if (offsets.Count > 0)
                        {
                            rawVertexMorphs[i] = new MmdVertexMorph
                            {
                                Name = string.IsNullOrWhiteSpace(mName) ? $"Morph_{i}" : mName,
                                NameEnglish = string.IsNullOrWhiteSpace(mNameEn) ? null : mNameEn,
                                Panel = panel,
                                Offsets = offsets
                            };
                        }

                        break;
                    }
                    case 2: // Bone
                        reader.BaseStream.Seek(elemCount * (long)(boneIdxSize + 28), SeekOrigin.Current);
                        break;
                    case 3: // UV
                    case 4: // Additional UV 1
                    case 5: // Additional UV 2
                    case 6: // Additional UV 3
                    case 7: // Additional UV 4
                        reader.BaseStream.Seek(elemCount * (long)(vertIdxSize + 16), SeekOrigin.Current);
                        break;
                    case 8: // Material (matIdxSize + 113 bytes per element)
                    {
                        var hiddenMats = new List<int>();
                        var seenMats = new HashSet<int>();
                        for (var e = 0; e < elemCount; e++)
                        {
                            var matIdx = ReadSignedIndex(reader, matIdxSize);
                            var op = reader.ReadByte(); // 0 = Multiply, 1 = Add
                            _ = reader.ReadSingle(); // diffuse R
                            _ = reader.ReadSingle(); // diffuse G
                            _ = reader.ReadSingle(); // diffuse B
                            var diffA = reader.ReadSingle(); // diffuse A
                            // Skip remaining 96 bytes: spec(12)+specPow(4)+amb(12)+edgeCol(16)+edgeSz(4)+tex(16)+sphere(16)+toon(16)
                            reader.BaseStream.Seek(96, SeekOrigin.Current);

                            var hidesMaterial = (op == 0 && diffA <= 0.05f) || (op == 1 && diffA <= -0.95f);
                            if (hidesMaterial && matIdx >= 0 && matIdx < matCount && seenMats.Add(matIdx))
                                hiddenMats.Add(matIdx);
                        }

                        if (hiddenMats.Count > 0)
                        {
                            rawMaterialVisMorphs[i] = new MmdMaterialVisibilityMorph
                            {
                                Name = string.IsNullOrWhiteSpace(mName) ? $"MatMorph_{i}" : mName,
                                NameEnglish = string.IsNullOrWhiteSpace(mNameEn) ? null : mNameEn,
                                HiddenMaterialIndices = hiddenMats
                            };
                        }

                        break;
                    }
                    case 9: // Flip (PMX 2.1)
                        reader.BaseStream.Seek(elemCount * (long)(morphIdxSize + 4), SeekOrigin.Current);
                        break;
                    case 10: // Impulse (PMX 2.1)
                        reader.BaseStream.Seek(elemCount * (long)(rbIdxSize + 25), SeekOrigin.Current);
                        break;
                    default:
                        throw new InvalidDataException($"Unsupported PMX morph type {morphType} at morph {i}.");
                }
            }
        }

        // Flatten single-level Group morphs referencing Vertex morphs or Material visibility morphs
        var allVertexMorphs = new List<MmdVertexMorph>(rawVertexMorphs.Values);
        var allMaterialVisMorphs = new List<MmdMaterialVisibilityMorph>(rawMaterialVisMorphs.Values);
        foreach (var grp in rawGroupMorphs)
        {
            var combined = new Dictionary<int, Vector3>();
            var combinedHiddenMats = new List<int>();
            var seenHiddenMats = new HashSet<int>();
            foreach (var (subIdx, weight) in grp.Items)
            {
                if (MathF.Abs(weight) <= 1e-5f)
                    continue;

                if (rawVertexMorphs.TryGetValue(subIdx, out var subMorph))
                {
                    foreach (var off in subMorph.Offsets)
                    {
                        combined[off.VertexIndex] = combined.TryGetValue(off.VertexIndex, out var prev)
                            ? prev + (off.Offset * weight)
                            : off.Offset * weight;
                    }
                }

                if (weight > 0.5f && rawMaterialVisMorphs.TryGetValue(subIdx, out var subMatMorph))
                {
                    foreach (var mIdx in subMatMorph.HiddenMaterialIndices)
                    {
                        if (seenHiddenMats.Add(mIdx))
                            combinedHiddenMats.Add(mIdx);
                    }
                }
            }

            if (combined.Count > 0)
            {
                var flattened = combined.Select(kv => new MmdVertexMorphOffset(kv.Key, kv.Value)).ToArray();
                allVertexMorphs.Add(new MmdVertexMorph
                {
                    Name = string.IsNullOrWhiteSpace(grp.Name) ? $"GroupMorph_{grp.Index}" : grp.Name,
                    NameEnglish = grp.NameEn,
                    Panel = grp.Panel,
                    Offsets = flattened
                });
            }

            if (combinedHiddenMats.Count > 0)
            {
                allMaterialVisMorphs.Add(new MmdMaterialVisibilityMorph
                {
                    Name = string.IsNullOrWhiteSpace(grp.Name) ? $"GroupMatMorph_{grp.Index}" : grp.Name,
                    NameEnglish = grp.NameEn,
                    HiddenMaterialIndices = combinedHiddenMats
                });
            }
        }

        // 7. Display Frames (skip cleanly to reach Rigid Bodies)
        if (HasRemainingBytes(reader, 4))
        {
            var frameCount = reader.ReadInt32();
            for (var f = 0; f < frameCount; f++)
            {
                _ = ReadPmxString(reader, encoding); // name
                _ = ReadPmxString(reader, encoding); // nameEn
                _ = reader.ReadByte();               // special flag
                var elemCount = reader.ReadInt32();
                for (var e = 0; e < elemCount; e++)
                {
                    var targetType = reader.ReadByte(); // 0=bone, 1=morph
                    _ = ReadSignedIndex(reader, targetType == 0 ? boneIdxSize : morphIdxSize);
                }
            }
        }

        // 8. Rigid Bodies
        var rigidBodies = new List<MmdRigidBody>();
        if (HasRemainingBytes(reader, 4))
        {
            var rbCount = reader.ReadInt32();
            if (rbCount is >= 0 and <= 100_000)
            {
                for (var i = 0; i < rbCount; i++)
                {
                    var rbName = ReadPmxString(reader, encoding);
                    _ = ReadPmxString(reader, encoding); // nameEn
                    var rbBoneIdx = ReadSignedIndex(reader, boneIdxSize);
                    var groupIdx = reader.ReadByte();
                    var colMask = reader.ReadUInt16();
                    var shape = (MmdRigidBodyShape)reader.ReadByte();
                    var size = ReadVec3(reader);
                    var pos = ReadVec3(reader);
                    var rot = ReadVec3(reader);
                    var mass = reader.ReadSingle();
                    var linDamp = reader.ReadSingle();
                    var angDamp = reader.ReadSingle();
                    var restit = reader.ReadSingle();
                    var frict = reader.ReadSingle();
                    var mode = (MmdRigidBodyMode)reader.ReadByte();

                    rigidBodies.Add(new MmdRigidBody
                    {
                        Name = string.IsNullOrWhiteSpace(rbName) ? $"RigidBody_{i}" : rbName,
                        BoneIndex = rbBoneIdx >= 0 && rbBoneIdx < boneCount ? rbBoneIdx : -1,
                        GroupIndex = groupIdx,
                        CollisionGroupMask = colMask,
                        Shape = shape,
                        ShapeSize = size,
                        Position = pos,
                        RotationRadians = rot,
                        Mass = mass,
                        LinearDamping = linDamp,
                        AngularDamping = angDamp,
                        Restitution = restit,
                        Friction = frict,
                        Mode = mode
                    });
                }
            }
        }

        // 9. Joints
        var joints = new List<MmdJoint>();
        if (HasRemainingBytes(reader, 4))
        {
            var jointCount = reader.ReadInt32();
            if (jointCount is >= 0 and <= 100_000)
            {
                for (var i = 0; i < jointCount; i++)
                {
                    var jName = ReadPmxString(reader, encoding);
                    _ = ReadPmxString(reader, encoding); // nameEn
                    _ = reader.ReadByte();               // joint type (0 = spring 6DOF)
                    var rbA = ReadSignedIndex(reader, rbIdxSize);
                    var rbB = ReadSignedIndex(reader, rbIdxSize);
                    var pos = ReadVec3(reader);
                    var rot = ReadVec3(reader);
                    var posMin = ReadVec3(reader);
                    var posMax = ReadVec3(reader);
                    var rotMin = ReadVec3(reader);
                    var rotMax = ReadVec3(reader);
                    var springPos = ReadVec3(reader);
                    var springRot = ReadVec3(reader);

                    joints.Add(new MmdJoint
                    {
                        Name = string.IsNullOrWhiteSpace(jName) ? $"Joint_{i}" : jName,
                        RigidBodyIndexA = rbA,
                        RigidBodyIndexB = rbB,
                        Position = pos,
                        RotationRadians = rot,
                        PositionLimitMin = posMin,
                        PositionLimitMax = posMax,
                        RotationLimitMin = rotMin,
                        RotationLimitMax = rotMax,
                        SpringPosition = springPos,
                        SpringRotation = springRot
                    });
                }
            }
        }

        var displayName = !string.IsNullOrWhiteSpace(nameLocal)
            ? nameLocal
            : !string.IsNullOrWhiteSpace(nameEnglish)
                ? nameEnglish
                : !string.IsNullOrWhiteSpace(sourcePath)
                    ? Path.GetFileNameWithoutExtension(sourcePath)
                    : "MMD Model";

        return new MmdModelDocument
        {
            Format = MmdModelFormat.Pmx,
            Version = version,
            Name = displayName,
            NameEnglish = string.IsNullOrWhiteSpace(nameEnglish) ? null : nameEnglish,
            Comment = string.IsNullOrWhiteSpace(commentLocal) ? null : commentLocal,
            SourcePath = sourcePath,
            Vertices = vertices,
            Indices = indices,
            Textures = textures,
            Materials = materials,
            Bones = bones,
            VertexMorphs = allVertexMorphs,
            MaterialVisibilityMorphs = allMaterialVisMorphs,
            RigidBodies = rigidBodies,
            Joints = joints
        };
    }

    private static MmdModelDocument ParsePmd(BinaryReader reader, string? sourcePath)
    {
        var version = reader.ReadSingle();
        var modelName = ShiftJisDecoder.Decode(reader.ReadBytes(20));
        var comment = ShiftJisDecoder.Decode(reader.ReadBytes(256));

        // 1. Vertices
        var vertCount = (int)reader.ReadUInt32();
        if (vertCount < 0 || vertCount > 2_000_000)
            throw new InvalidDataException($"Invalid PMD vertex count: {vertCount}.");

        var vertices = new MmdVertex[vertCount];
        for (var i = 0; i < vertCount; i++)
        {
            var pos = ReadVec3(reader);
            var nrm = ReadVec3(reader);
            var uv = ReadVec2(reader);
            var b0 = (int)reader.ReadUInt16();
            var b1 = (int)reader.ReadUInt16();
            var w0 = reader.ReadByte() / 100f;
            var w1 = 1f - w0;
            _ = reader.ReadByte(); // edgeFlag
            int b2 = 0, b3 = 0;
            float w2 = 0f, w3 = 0f;
            NormalizeSkinWeights(ref b0, ref b1, ref b2, ref b3, ref w0, ref w1, ref w2, ref w3);
            vertices[i] = new MmdVertex(pos, nrm, uv, b0, b1, b2, b3, w0, w1, w2, w3);
        }

        // 2. Indices
        var indexCount = (int)reader.ReadUInt32();
        if (indexCount < 0 || indexCount > 12_000_000)
            throw new InvalidDataException($"Invalid PMD index count: {indexCount}.");

        var indices = new int[indexCount];
        for (var i = 0; i < indexCount; i++)
            indices[i] = reader.ReadUInt16();

        // 3. Materials
        var matCount = (int)reader.ReadUInt32();
        if (matCount < 0 || matCount > 100_000)
            throw new InvalidDataException($"Invalid PMD material count: {matCount}.");

        var materials = new MmdMaterial[matCount];
        var textures = new List<string>();
        var runningOffset = 0;
        for (var i = 0; i < matCount; i++)
        {
            var diffuse = ReadColor4(reader);
            var specPower = reader.ReadSingle();
            var specular = ReadColor3(reader);
            var ambient = ReadColor3(reader);
            _ = reader.ReadByte(); // toonIndex
            var edgeFlag = reader.ReadByte();
            var faceVertCount = (int)reader.ReadUInt32();
            var texRaw = ShiftJisDecoder.Decode(reader.ReadBytes(20)).Replace('\\', '/').Trim();

            string? diffTex = null;
            string? sphTex = null;
            var sphMode = MmdSphereMode.None;

            if (!string.IsNullOrWhiteSpace(texRaw))
            {
                var parts = texRaw.Split('*', StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                {
                    var trimmed = p.Trim();
                    if (trimmed.EndsWith(".sph", StringComparison.OrdinalIgnoreCase))
                    {
                        sphTex = trimmed;
                        sphMode = MmdSphereMode.Multiply;
                    }
                    else if (trimmed.EndsWith(".spa", StringComparison.OrdinalIgnoreCase))
                    {
                        sphTex = trimmed;
                        sphMode = MmdSphereMode.Add;
                    }
                    else
                    {
                        diffTex ??= trimmed;
                    }

                    if (!textures.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                        textures.Add(trimmed);
                }
            }

            materials[i] = new MmdMaterial
            {
                Name = $"Material_{i}",
                DiffuseColor = diffuse,
                SpecularColor = specular,
                SpecularPower = specPower,
                AmbientColor = ambient,
                DoubleSided = diffuse.A < 0.999f,
                DrawEdge = edgeFlag != 0,
                DiffuseTexturePath = diffTex,
                SphereTexturePath = sphTex,
                SphereMode = sphMode,
                IndexOffset = runningOffset,
                IndexCount = Math.Max(0, faceVertCount)
            };

            runningOffset += Math.Max(0, faceVertCount);
        }

        // 4. Bones
        var boneCount = reader.ReadUInt16();
        var bones = new MmdBone[boneCount];
        for (var i = 0; i < boneCount; i++)
        {
            var bName = ShiftJisDecoder.Decode(reader.ReadBytes(20));
            var parentIdx = (int)reader.ReadInt16();
            _ = reader.ReadInt16(); // tailBoneIdx
            var boneType = reader.ReadByte();
            _ = reader.ReadInt16(); // ikParentBoneIdx
            var bPos = ReadVec3(reader);

            bones[i] = new MmdBone
            {
                Index = i,
                Name = string.IsNullOrWhiteSpace(bName) ? $"Bone_{i}" : bName,
                Position = bPos,
                ParentIndex = parentIdx >= 0 && parentIdx < boneCount && parentIdx != i ? parentIdx : -1,
                IsIk = boneType == 4
            };
        }

        // 5. IK List (skip)
        if (HasRemainingBytes(reader, 2))
        {
            var ikCount = reader.ReadUInt16();
            for (var i = 0; i < ikCount; i++)
            {
                _ = reader.ReadUInt16(); // boneIdx
                _ = reader.ReadUInt16(); // targetIdx
                var chainLen = reader.ReadByte();
                _ = reader.ReadUInt16(); // iterations
                _ = reader.ReadSingle(); // controlWeight
                reader.BaseStream.Seek(chainLen * 2L, SeekOrigin.Current);
            }
        }

        // 6. Skin / Vertex Morphs (skin 0 = base index map, skins 1..N = relative offsets into base)
        var vertexMorphs = new List<MmdVertexMorph>();
        if (HasRemainingBytes(reader, 2))
        {
            var skinCount = reader.ReadUInt16();
            int[]? baseVertexIndices = null;
            for (var s = 0; s < skinCount; s++)
            {
                var sName = ShiftJisDecoder.Decode(reader.ReadBytes(20));
                var sVertCount = (int)reader.ReadUInt32();
                var sType = reader.ReadByte();

                if (s == 0 && sType == 0)
                {
                    baseVertexIndices = new int[sVertCount];
                    for (var v = 0; v < sVertCount; v++)
                    {
                        baseVertexIndices[v] = (int)reader.ReadUInt32();
                        _ = ReadVec3(reader); // base position
                    }
                }
                else
                {
                    var offsets = new List<MmdVertexMorphOffset>(Math.Max(0, sVertCount));
                    for (var v = 0; v < sVertCount; v++)
                    {
                        var mappedIdx = (int)reader.ReadUInt32();
                        var offset = ReadVec3(reader);
                        var trueVertIdx = baseVertexIndices is not null && mappedIdx >= 0 && mappedIdx < baseVertexIndices.Length
                            ? baseVertexIndices[mappedIdx]
                            : mappedIdx;

                        if (trueVertIdx >= 0 && trueVertIdx < vertCount)
                            offsets.Add(new MmdVertexMorphOffset(trueVertIdx, offset));
                    }

                    if (offsets.Count > 0)
                    {
                        vertexMorphs.Add(new MmdVertexMorph
                        {
                            Name = string.IsNullOrWhiteSpace(sName) ? $"Morph_{s}" : sName,
                            Panel = sType,
                            Offsets = offsets
                        });
                    }
                }
            }
        }

        // 7. Optional trailing sections: display lists, English names, custom toons, rigid bodies, joints
        var rigidBodies = new List<MmdRigidBody>();
        var joints = new List<MmdJoint>();
        try
        {
            if (HasRemainingBytes(reader, 1))
            {
                var skinDispCount = reader.ReadByte();
                reader.BaseStream.Seek(skinDispCount * 2L, SeekOrigin.Current);

                var boneGroupCount = reader.ReadByte();
                reader.BaseStream.Seek(boneGroupCount * 50L, SeekOrigin.Current);

                var boneDispCount = reader.ReadUInt32();
                reader.BaseStream.Seek(boneDispCount * 3L, SeekOrigin.Current);

                if (HasRemainingBytes(reader, 1))
                {
                    var hasEnglish = reader.ReadByte();
                    if (hasEnglish != 0)
                    {
                        _ = reader.ReadBytes(20 + 256); // model name + comment
                        for (var i = 0; i < boneCount; i++)
                        {
                            var bEn = ShiftJisDecoder.Decode(reader.ReadBytes(20));
                            if (!string.IsNullOrWhiteSpace(bEn))
                                bones[i] = bones[i] with { NameEnglish = bEn };
                        }

                        var nonBaseMorphs = vertexMorphs.Count;
                        for (var i = 0; i < nonBaseMorphs; i++)
                        {
                            var mEn = ShiftJisDecoder.Decode(reader.ReadBytes(20));
                            if (!string.IsNullOrWhiteSpace(mEn))
                                vertexMorphs[i] = vertexMorphs[i] with { NameEnglish = mEn };
                        }

                        reader.BaseStream.Seek(boneGroupCount * 50L, SeekOrigin.Current);
                    }
                }

                // Custom toon textures (10 * 100 bytes)
                if (HasRemainingBytes(reader, 1000))
                    reader.BaseStream.Seek(1000L, SeekOrigin.Current);

                // PMD Rigid Bodies (83 bytes each)
                if (HasRemainingBytes(reader, 4))
                {
                    var rbCount = (int)reader.ReadUInt32();
                    if (rbCount is >= 0 and <= 100_000)
                    {
                        for (var i = 0; i < rbCount; i++)
                        {
                            var rbName = ShiftJisDecoder.Decode(reader.ReadBytes(20));
                            var rbBoneIdx = (int)reader.ReadInt16();
                            var group = reader.ReadByte();
                            var colMask = reader.ReadUInt16();
                            var shape = (MmdRigidBodyShape)reader.ReadByte();
                            var size = ReadVec3(reader);
                            var relPos = ReadVec3(reader);
                            var rot = ReadVec3(reader);
                            var mass = reader.ReadSingle();
                            var linDamp = reader.ReadSingle();
                            var angDamp = reader.ReadSingle();
                            var restit = reader.ReadSingle();
                            var frict = reader.ReadSingle();
                            var mode = (MmdRigidBodyMode)reader.ReadByte();

                            // PMD rigid body position is relative to its associated bone (unlike PMX world space)
                            var boneOrigin = rbBoneIdx >= 0 && rbBoneIdx < boneCount
                                ? bones[rbBoneIdx].Position
                                : Vector3.Zero;

                            rigidBodies.Add(new MmdRigidBody
                            {
                                Name = string.IsNullOrWhiteSpace(rbName) ? $"RigidBody_{i}" : rbName,
                                BoneIndex = rbBoneIdx >= 0 && rbBoneIdx < boneCount ? rbBoneIdx : -1,
                                GroupIndex = group,
                                CollisionGroupMask = colMask,
                                Shape = shape,
                                ShapeSize = size,
                                Position = boneOrigin + relPos,
                                RotationRadians = rot,
                                Mass = mass,
                                LinearDamping = linDamp,
                                AngularDamping = angDamp,
                                Restitution = restit,
                                Friction = frict,
                                Mode = mode
                            });
                        }
                    }
                }

                // PMD Joints (124 bytes each)
                if (HasRemainingBytes(reader, 4))
                {
                    var jCount = (int)reader.ReadUInt32();
                    if (jCount is >= 0 and <= 100_000)
                    {
                        for (var i = 0; i < jCount; i++)
                        {
                            var jName = ShiftJisDecoder.Decode(reader.ReadBytes(20));
                            var rbA = (int)reader.ReadUInt32();
                            var rbB = (int)reader.ReadUInt32();
                            var pos = ReadVec3(reader);
                            var rot = ReadVec3(reader);
                            var posMin = ReadVec3(reader);
                            var posMax = ReadVec3(reader);
                            var rotMin = ReadVec3(reader);
                            var rotMax = ReadVec3(reader);
                            var springPos = ReadVec3(reader);
                            var springRot = ReadVec3(reader);

                            joints.Add(new MmdJoint
                            {
                                Name = string.IsNullOrWhiteSpace(jName) ? $"Joint_{i}" : jName,
                                RigidBodyIndexA = rbA,
                                RigidBodyIndexB = rbB,
                                Position = pos,
                                RotationRadians = rot,
                                PositionLimitMin = posMin,
                                PositionLimitMax = posMax,
                                RotationLimitMin = rotMin,
                                RotationLimitMax = rotMax,
                                SpringPosition = springPos,
                                SpringRotation = springRot
                            });
                        }
                    }
                }
            }
        }
        catch (EndOfStreamException)
        {
            // Optional trailing PMD extensions may be omitted in minimal PMD files.
        }

        var displayName = !string.IsNullOrWhiteSpace(modelName)
            ? modelName
            : !string.IsNullOrWhiteSpace(sourcePath)
                ? Path.GetFileNameWithoutExtension(sourcePath)
                : "PMD Model";

        return new MmdModelDocument
        {
            Format = MmdModelFormat.Pmd,
            Version = version,
            Name = displayName,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment,
            SourcePath = sourcePath,
            Vertices = vertices,
            Indices = indices,
            Textures = textures,
            Materials = materials,
            Bones = bones,
            VertexMorphs = vertexMorphs,
            RigidBodies = rigidBodies,
            Joints = joints
        };
    }

    private static string ReadPmxString(BinaryReader reader, Encoding encoding)
    {
        var byteLen = reader.ReadInt32();
        if (byteLen <= 0)
            return string.Empty;

        var bytes = reader.ReadBytes(byteLen);
        return encoding.GetString(bytes).TrimEnd('\0');
    }

    private static int ReadVertexIndex(BinaryReader reader, byte size) => size switch
    {
        1 => reader.ReadByte(),
        2 => reader.ReadUInt16(),
        4 => reader.ReadInt32(),
        _ => throw new InvalidDataException($"Invalid PMX vertex index byte size {size}.")
    };

    private static int ReadSignedIndex(BinaryReader reader, byte size) => size switch
    {
        1 => reader.ReadSByte(),
        2 => reader.ReadInt16(),
        4 => reader.ReadInt32(),
        _ => throw new InvalidDataException($"Invalid PMX signed index byte size {size}.")
    };

    private static Vector2 ReadVec2(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle());
    private static Vector3 ReadVec3(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static SceneColor ReadColor3(BinaryReader reader) => new(
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        1f);

    private static SceneColor ReadColor4(BinaryReader reader) => new(
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        Math.Clamp(reader.ReadSingle(), 0f, 1f),
        Math.Clamp(reader.ReadSingle(), 0f, 1f));

    private static string? ResolveTextureIndex(string[] textures, int idx)
    {
        if (idx >= 0 && idx < textures.Length && !string.IsNullOrWhiteSpace(textures[idx]))
            return textures[idx];
        return null;
    }

    private static bool HasRemainingBytes(BinaryReader reader, int needed)
    {
        return reader.BaseStream.CanSeek
            ? (reader.BaseStream.Length - reader.BaseStream.Position) >= needed
            : true;
    }

    private static void NormalizeSkinWeights(
        ref int b0, ref int b1, ref int b2, ref int b3,
        ref float w0, ref float w1, ref float w2, ref float w3)
    {
        if (b0 < 0 || !float.IsFinite(w0) || w0 < 0f) { b0 = 0; w0 = 0f; }
        if (b1 < 0 || !float.IsFinite(w1) || w1 < 0f) { b1 = 0; w1 = 0f; }
        if (b2 < 0 || !float.IsFinite(w2) || w2 < 0f) { b2 = 0; w2 = 0f; }
        if (b3 < 0 || !float.IsFinite(w3) || w3 < 0f) { b3 = 0; w3 = 0f; }

        var sum = w0 + w1 + w2 + w3;
        if (sum <= 1e-5f)
        {
            w0 = 1f;
            w1 = 0f;
            w2 = 0f;
            w3 = 0f;
            return;
        }

        var inv = 1f / sum;
        w0 *= inv;
        w1 *= inv;
        w2 *= inv;
        w3 *= inv;
    }
}
