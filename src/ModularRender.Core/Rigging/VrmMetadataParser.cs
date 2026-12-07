using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Detected VRM specification generation inside a <c>.vrm</c> / <c>.glb</c> / <c>.gltf</c> asset.
/// </summary>
public enum VrmVersion
{
    None,
    Vrm0x,
    Vrm10
}

/// <summary>
/// Single morph target bind inside a VRM expression or VRM 0.x blendshape preset group.
/// </summary>
public sealed record VrmMorphTargetBind(
    int MeshIndex,
    string? MeshName,
    int MorphTargetIndex,
    string? MorphTargetName,
    float Weight);

/// <summary>
/// Normalized VRM expression preset (e.g., <c>aa</c>, <c>ih</c>, <c>ou</c>, <c>ee</c>, <c>oh</c>,
/// <c>blink</c>, <c>happy</c>, <c>angry</c>, <c>sad</c>, <c>relaxed</c>, <c>surprised</c>)
/// mapping to one or more mesh morph target binds.
/// </summary>
public sealed record VrmExpressionBinding(
    string CanonicalPresetName,
    bool IsBinary,
    IReadOnlyList<VrmMorphTargetBind> MorphTargetBinds);

/// <summary>
/// Normalized MToon stylized material metadata parsed from VRM 1.0 (<c>VRMC_materials_mtoon</c>)
/// or VRM 0.x (<c>VRM.materialProperties</c>).
/// </summary>
public sealed record VrmMToonMaterialMetadata
{
    public required int MaterialIndex { get; init; }
    public required string MaterialName { get; init; }
    public SceneColor ShadeColor { get; init; } = new(0.75f, 0.75f, 0.80f, 1f);
    public float ShadingShiftFactor { get; init; } = 0.0f;
    public float ShadingToonyFactor { get; init; } = 0.9f;
    public bool OutlineEnabled { get; init; }
    public float OutlineWidthMeters { get; init; } = 0.008f;
    public SceneColor OutlineColor { get; init; } = new(0.08f, 0.08f, 0.12f, 1f);
    public SceneColor RimColor { get; init; } = new(0f, 0f, 0f, 1f);
    public float RimFresnelPower { get; init; } = 5.0f;
    public bool DoubleSided { get; init; }
}

/// <summary>
/// Complete engine-agnostic metadata parsed from a VRM 0.x or VRM 1.0 asset.
/// </summary>
public sealed record VrmDocumentMetadata
{
    public required VrmVersion Version { get; init; }
    public string? SpecVersion { get; init; }
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? LicenseSummary { get; init; }

    /// <summary>
    /// Authoritative humanoid bone mapping declared by the VRM humanoid extension, taking precedence
    /// over heuristic name matching.
    /// </summary>
    public IReadOnlyDictionary<HumanoidBone, string> AuthoritativeHumanoidBones { get; init; } =
        new Dictionary<HumanoidBone, string>();

    public IReadOnlyList<VrmExpressionBinding> Expressions { get; init; } = [];
    public IReadOnlyList<VrmMToonMaterialMetadata> MToonMaterials { get; init; } = [];
    public SecondaryMotionRigDefinition SecondaryMotionRig { get; init; } = SecondaryMotionRigDefinition.Empty;

    public bool IsVrm => Version != VrmVersion.None;
}

/// <summary>
/// Pure-C# GLB/glTF JSON chunk parser supporting both **VRM 1.0** (<c>VRMC_vrm</c>, <c>VRMC_springBone</c>,
/// <c>VRMC_materials_mtoon</c>) and **VRM 0.x** (<c>VRM</c>: <c>meta</c>, <c>humanoid</c>,
/// <c>blendShapeMaster</c>, <c>secondaryAnimation</c>, <c>materialProperties</c>) with zero external dependencies.
/// </summary>
public static class VrmMetadataParser
{
    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint GlbJsonChunkType = 0x4E4F534A; // "JSON"

    private static readonly Dictionary<string, HumanoidBone> VrmHumanoidBoneTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hips"] = HumanoidBone.Hips,
        ["spine"] = HumanoidBone.Spine,
        ["chest"] = HumanoidBone.Chest,
        ["upperChest"] = HumanoidBone.UpperChest,
        ["neck"] = HumanoidBone.Neck,
        ["head"] = HumanoidBone.Head,

        ["leftShoulder"] = HumanoidBone.LeftShoulder,
        ["leftUpperArm"] = HumanoidBone.LeftUpperArm,
        ["leftLowerArm"] = HumanoidBone.LeftLowerArm,
        ["leftHand"] = HumanoidBone.LeftHand,

        ["rightShoulder"] = HumanoidBone.RightShoulder,
        ["rightUpperArm"] = HumanoidBone.RightUpperArm,
        ["rightLowerArm"] = HumanoidBone.RightLowerArm,
        ["rightHand"] = HumanoidBone.RightHand,

        ["leftUpperLeg"] = HumanoidBone.LeftUpperLeg,
        ["leftLowerLeg"] = HumanoidBone.LeftLowerLeg,
        ["leftFoot"] = HumanoidBone.LeftFoot,
        ["leftToes"] = HumanoidBone.LeftToes,

        ["rightUpperLeg"] = HumanoidBone.RightUpperLeg,
        ["rightLowerLeg"] = HumanoidBone.RightLowerLeg,
        ["rightFoot"] = HumanoidBone.RightFoot,
        ["rightToes"] = HumanoidBone.RightToes,

        // VRM 1.0 & VRM 0.x finger names (VRM 0.x uses Proximal/Intermediate/Distal for thumb,
        // whereas VRM 1.0 uses Metacarpal/Proximal/Distal).
        ["leftThumbMetacarpal"] = HumanoidBone.LeftThumbMetacarpal,
        ["leftThumbProximal"] = HumanoidBone.LeftThumbProximal,
        ["leftThumbIntermediate"] = HumanoidBone.LeftThumbProximal,
        ["leftThumbDistal"] = HumanoidBone.LeftThumbDistal,
        ["leftIndexProximal"] = HumanoidBone.LeftIndexProximal,
        ["leftIndexIntermediate"] = HumanoidBone.LeftIndexIntermediate,
        ["leftIndexDistal"] = HumanoidBone.LeftIndexDistal,
        ["leftMiddleProximal"] = HumanoidBone.LeftMiddleProximal,
        ["leftMiddleIntermediate"] = HumanoidBone.LeftMiddleIntermediate,
        ["leftMiddleDistal"] = HumanoidBone.LeftMiddleDistal,
        ["leftRingProximal"] = HumanoidBone.LeftRingProximal,
        ["leftRingIntermediate"] = HumanoidBone.LeftRingIntermediate,
        ["leftRingDistal"] = HumanoidBone.LeftRingDistal,
        ["leftLittleProximal"] = HumanoidBone.LeftLittleProximal,
        ["leftLittleIntermediate"] = HumanoidBone.LeftLittleIntermediate,
        ["leftLittleDistal"] = HumanoidBone.LeftLittleDistal,

        ["rightThumbMetacarpal"] = HumanoidBone.RightThumbMetacarpal,
        ["rightThumbProximal"] = HumanoidBone.RightThumbProximal,
        ["rightThumbIntermediate"] = HumanoidBone.RightThumbProximal,
        ["rightThumbDistal"] = HumanoidBone.RightThumbDistal,
        ["rightIndexProximal"] = HumanoidBone.RightIndexProximal,
        ["rightIndexIntermediate"] = HumanoidBone.RightIndexIntermediate,
        ["rightIndexDistal"] = HumanoidBone.RightIndexDistal,
        ["rightMiddleProximal"] = HumanoidBone.RightMiddleProximal,
        ["rightMiddleIntermediate"] = HumanoidBone.RightMiddleIntermediate,
        ["rightMiddleDistal"] = HumanoidBone.RightMiddleDistal,
        ["rightRingProximal"] = HumanoidBone.RightRingProximal,
        ["rightRingIntermediate"] = HumanoidBone.RightRingIntermediate,
        ["rightRingDistal"] = HumanoidBone.RightRingDistal,
        ["rightLittleProximal"] = HumanoidBone.RightLittleProximal,
        ["rightLittleIntermediate"] = HumanoidBone.RightLittleIntermediate,
        ["rightLittleDistal"] = HumanoidBone.RightLittleDistal
    };

    /// <summary>
    /// Attempts to read and parse VRM 0.x or VRM 1.0 metadata from a <c>.vrm</c>, <c>.glb</c>, or <c>.gltf</c> file.
    /// Returns <c>false</c> cleanly for plain glTF files without VRM extensions.
    /// </summary>
    public static bool TryParseFile(string filePath, out VrmDocumentMetadata? metadata)
    {
        metadata = null;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            using var stream = File.OpenRead(filePath);
            var json = ExtractGltfJson(stream);
            if (string.IsNullOrWhiteSpace(json))
                return false;

            return TryParseGltfJson(json, out metadata);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Extracts the UTF-8 glTF JSON chunk from a binary GLB/VRM stream, or reads a text <c>.gltf</c> stream directly.
    /// </summary>
    public static string? ExtractGltfJson(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
            return null;

        var startPos = stream.CanSeek ? stream.Position : 0L;
        Span<byte> header = stackalloc byte[20];
        var read = ReadExactOrAvailable(stream, header);
        if (read < 4)
            return null;

        var magic = BitConverter.ToUInt32(header[..4]);
        if (magic == GlbMagic)
        {
            if (read < 20)
                return null;

            var version = BitConverter.ToUInt32(header[4..8]);
            if (version != 2)
                return null;

            var chunkLength = BitConverter.ToUInt32(header[12..16]);
            var chunkType = BitConverter.ToUInt32(header[16..20]);
            if (chunkType != GlbJsonChunkType || chunkLength == 0 || chunkLength > 64 * 1024 * 1024)
                return null;

            var jsonBytes = new byte[chunkLength];
            var total = 0;
            while (total < jsonBytes.Length)
            {
                var n = stream.Read(jsonBytes, total, jsonBytes.Length - total);
                if (n <= 0)
                    return null;
                total += n;
            }

            return Encoding.UTF8.GetString(jsonBytes).TrimEnd('\0', ' ');
        }

        // Plain UTF-8 .gltf JSON file
        if (stream.CanSeek)
        {
            stream.Position = startPos;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            return reader.ReadToEnd();
        }

        using var ms = new MemoryStream();
        ms.Write(header[..read]);
        stream.CopyTo(ms);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Parses VRM 1.0 or VRM 0.x extensions from a glTF 2.0 JSON document.
    /// Returns <c>false</c> when the document contains neither <c>VRMC_vrm</c> nor <c>VRM</c>.
    /// </summary>
    public static bool TryParseGltfJson(string gltfJson, out VrmDocumentMetadata? metadata)
    {
        metadata = null;
        if (string.IsNullOrWhiteSpace(gltfJson))
            return false;

        using var doc = JsonDocument.Parse(gltfJson, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return false;

        if (!root.TryGetProperty("extensions", out var extensions) || extensions.ValueKind != JsonValueKind.Object)
            return false;

        var nodes = ParseGltfNodes(root);
        var meshes = ParseGltfMeshes(root);
        var materialNames = ParseGltfMaterialNames(root);

        if (extensions.TryGetProperty("VRMC_vrm", out var vrm10) && vrm10.ValueKind == JsonValueKind.Object)
        {
            metadata = ParseVrm10(root, extensions, vrm10, nodes, meshes, materialNames);
            return true;
        }

        if (extensions.TryGetProperty("VRM", out var vrm0x) && vrm0x.ValueKind == JsonValueKind.Object)
        {
            metadata = ParseVrm0x(vrm0x, nodes, meshes, materialNames);
            return true;
        }

        return false;
    }

    private static VrmDocumentMetadata ParseVrm10(
        JsonElement gltfRoot,
        JsonElement extensions,
        JsonElement vrm10,
        List<GltfNodeInfo> nodes,
        List<GltfMeshInfo> meshes,
        List<string> materialNames)
    {
        var specVersion = GetString(vrm10, "specVersion") ?? "1.0";
        string? title = null;
        string? author = null;
        string? license = null;

        if (vrm10.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            title = GetString(meta, "name");
            license = GetString(meta, "licenseUrl");
            if (meta.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var a in authors.EnumerateArray())
                {
                    if (a.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(a.GetString()))
                        list.Add(a.GetString()!.Trim());
                }

                if (list.Count > 0)
                    author = string.Join(", ", list);
            }
        }

        // 1. Authoritative Humanoid Bones (VRMC_vrm.humanoid.humanBones)
        var bones = new Dictionary<HumanoidBone, string>();
        if (vrm10.TryGetProperty("humanoid", out var humanoid) &&
            humanoid.ValueKind == JsonValueKind.Object &&
            humanoid.TryGetProperty("humanBones", out var humanBones) &&
            humanBones.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in humanBones.EnumerateObject())
            {
                if (!VrmHumanoidBoneTable.TryGetValue(prop.Name, out var canonical))
                    continue;

                if (prop.Value.ValueKind == JsonValueKind.Object &&
                    TryGetInt(prop.Value, "node", out var nodeIdx) &&
                    TryGetNodeName(nodes, nodeIdx, out var boneName))
                {
                    bones[canonical] = boneName;
                }
            }
        }

        // 2. Expressions (VRMC_vrm.expressions.preset + custom)
        var expressions = new List<VrmExpressionBinding>();
        if (vrm10.TryGetProperty("expressions", out var exprRoot) && exprRoot.ValueKind == JsonValueKind.Object)
        {
            if (exprRoot.TryGetProperty("preset", out var presets) && presets.ValueKind == JsonValueKind.Object)
            {
                foreach (var presetProp in presets.EnumerateObject())
                {
                    var binding = ParseVrm10Expression(presetProp.Name, presetProp.Value, nodes, meshes);
                    if (binding is not null)
                        expressions.Add(binding);
                }
            }

            if (exprRoot.TryGetProperty("custom", out var custom) && custom.ValueKind == JsonValueKind.Object)
            {
                foreach (var customProp in custom.EnumerateObject())
                {
                    var binding = ParseVrm10Expression(customProp.Name, customProp.Value, nodes, meshes);
                    if (binding is not null)
                        expressions.Add(binding);
                }
            }
        }

        // 3. SpringBone (extensions.VRMC_springBone)
        var secondaryMotion = SecondaryMotionRigDefinition.Empty;
        if (extensions.TryGetProperty("VRMC_springBone", out var springExt) && springExt.ValueKind == JsonValueKind.Object)
            secondaryMotion = ParseVrm10SpringBone(springExt, nodes);

        // 4. MToon Materials (materials[*].extensions.VRMC_materials_mtoon)
        var mtoonMaterials = ParseVrm10MToonMaterials(gltfRoot, materialNames);

        return new VrmDocumentMetadata
        {
            Version = VrmVersion.Vrm10,
            SpecVersion = specVersion,
            Title = title,
            Author = author,
            LicenseSummary = license,
            AuthoritativeHumanoidBones = bones,
            Expressions = expressions,
            MToonMaterials = mtoonMaterials,
            SecondaryMotionRig = secondaryMotion
        };
    }

    private static VrmExpressionBinding? ParseVrm10Expression(
        string rawName,
        JsonElement exprElem,
        List<GltfNodeInfo> nodes,
        List<GltfMeshInfo> meshes)
    {
        if (exprElem.ValueKind != JsonValueKind.Object)
            return null;

        var canonicalName = NormalizeExpressionPresetName(rawName);
        var isBinary = GetBool(exprElem, "isBinary", false);
        var binds = new List<VrmMorphTargetBind>();

        if (exprElem.TryGetProperty("morphTargetBinds", out var morphArr) && morphArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var bind in morphArr.EnumerateArray())
            {
                if (bind.ValueKind != JsonValueKind.Object)
                    continue;

                if (!TryGetInt(bind, "node", out var nodeIdx) || !TryGetInt(bind, "index", out var morphIdx))
                    continue;

                var weight = Math.Clamp(GetFloat(bind, "weight", 1.0f), 0f, 1f);
                var meshIdx = nodeIdx >= 0 && nodeIdx < nodes.Count ? nodes[nodeIdx].MeshIndex : -1;
                var meshName = meshIdx >= 0 && meshIdx < meshes.Count ? meshes[meshIdx].Name : null;
                var targetName = meshIdx >= 0 && meshIdx < meshes.Count && morphIdx >= 0 && morphIdx < meshes[meshIdx].TargetNames.Count
                    ? meshes[meshIdx].TargetNames[morphIdx]
                    : null;

                binds.Add(new VrmMorphTargetBind(meshIdx, meshName, morphIdx, targetName, weight));
            }
        }

        return binds.Count > 0 ? new VrmExpressionBinding(canonicalName, isBinary, binds) : null;
    }

    private static SecondaryMotionRigDefinition ParseVrm10SpringBone(JsonElement springExt, List<GltfNodeInfo> nodes)
    {
        // Parse individual colliders
        var rawColliders = new List<(string BoneName, SpringColliderShape Shape, Vector3 Offset, Vector3 Tail, float Radius)>();
        if (springExt.TryGetProperty("colliders", out var colArr) && colArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in colArr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object ||
                    !TryGetInt(c, "node", out var nodeIdx) ||
                    !TryGetNodeName(nodes, nodeIdx, out var boneName))
                {
                    rawColliders.Add((string.Empty, SpringColliderShape.Sphere, Vector3.Zero, Vector3.Zero, 0f));
                    continue;
                }

                var shape = SpringColliderShape.Sphere;
                var offset = Vector3.Zero;
                var tail = Vector3.Zero;
                var radius = 0.05f;

                if (c.TryGetProperty("shape", out var shapeObj) && shapeObj.ValueKind == JsonValueKind.Object)
                {
                    if (shapeObj.TryGetProperty("capsule", out var cap) && cap.ValueKind == JsonValueKind.Object)
                    {
                        shape = SpringColliderShape.Capsule;
                        offset = ReadVec3Array(cap, "offset", Vector3.Zero);
                        tail = ReadVec3Array(cap, "tail", offset);
                        radius = MathF.Max(0.001f, GetFloat(cap, "radius", 0.05f));
                    }
                    else if (shapeObj.TryGetProperty("sphere", out var sph) && sph.ValueKind == JsonValueKind.Object)
                    {
                        shape = SpringColliderShape.Sphere;
                        offset = ReadVec3Array(sph, "offset", Vector3.Zero);
                        radius = MathF.Max(0.001f, GetFloat(sph, "radius", 0.05f));
                    }
                }

                rawColliders.Add((boneName, shape, offset, tail, radius));
            }
        }

        // Parse colliderGroups -> flatten into SpringColliderDefinition tagged with group IDs
        var colliders = new List<SpringColliderDefinition>();
        var groupIdsByIndex = new Dictionary<int, string>();
        if (springExt.TryGetProperty("colliderGroups", out var cgArr) && cgArr.ValueKind == JsonValueKind.Array)
        {
            var cgIdx = 0;
            foreach (var cg in cgArr.EnumerateArray())
            {
                var groupId = GetString(cg, "name");
                if (string.IsNullOrWhiteSpace(groupId))
                    groupId = $"vrm1_cg_{cgIdx}";
                else
                    groupId = $"{groupId}_{cgIdx}";

                groupIdsByIndex[cgIdx] = groupId;

                if (cg.ValueKind == JsonValueKind.Object &&
                    cg.TryGetProperty("colliders", out var colIndices) &&
                    colIndices.ValueKind == JsonValueKind.Array)
                {
                    foreach (var idxElem in colIndices.EnumerateArray())
                    {
                        if (!idxElem.TryGetInt32(out var ci) || ci < 0 || ci >= rawColliders.Count)
                            continue;

                        var rc = rawColliders[ci];
                        if (string.IsNullOrWhiteSpace(rc.BoneName) || rc.Radius <= 0f)
                            continue;

                        colliders.Add(new SpringColliderDefinition
                        {
                            GroupId = groupId,
                            BoneName = rc.BoneName,
                            Shape = rc.Shape,
                            LocalOffset = rc.Offset,
                            LocalTailOffset = rc.Tail,
                            Radius = rc.Radius
                        });
                    }
                }

                cgIdx++;
            }
        }

        // Parse springs
        var chains = new List<SpringBoneChainDefinition>();
        if (springExt.TryGetProperty("springs", out var springsArr) && springsArr.ValueKind == JsonValueKind.Array)
        {
            var springIdx = 0;
            foreach (var spring in springsArr.EnumerateArray())
            {
                if (spring.ValueKind != JsonValueKind.Object)
                    continue;

                var name = GetString(spring, "name") ?? $"Spring_{springIdx}";
                string? centerBone = null;
                if (TryGetInt(spring, "center", out var centerIdx) && TryGetNodeName(nodes, centerIdx, out var resolvedCenter))
                    centerBone = resolvedCenter;

                var joints = new List<SpringBoneJointDefinition>();
                if (spring.TryGetProperty("joints", out var jointsArr) && jointsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var j in jointsArr.EnumerateArray())
                    {
                        if (j.ValueKind != JsonValueKind.Object ||
                            !TryGetInt(j, "node", out var nodeIdx) ||
                            !TryGetNodeName(nodes, nodeIdx, out var boneName))
                        {
                            continue;
                        }

                        var gravityDir = ReadVec3Array(j, "gravityDir", new Vector3(0f, -1f, 0f));
                        if (gravityDir.LengthSquared() > 1e-6f)
                            gravityDir = Vector3.Normalize(gravityDir);
                        else
                            gravityDir = new Vector3(0f, -1f, 0f);

                        joints.Add(new SpringBoneJointDefinition
                        {
                            BoneName = boneName,
                            HitRadius = Math.Clamp(GetFloat(j, "hitRadius", 0.02f), 0f, 1.0f),
                            Stiffness = Math.Clamp(GetFloat(j, "stiffness", 1.0f), 0f, 10.0f),
                            DragForce = Math.Clamp(GetFloat(j, "dragForce", 0.4f), 0f, 1.0f),
                            GravityPower = Math.Clamp(GetFloat(j, "gravityPower", 0.0f), 0f, 10.0f),
                            GravityDirection = gravityDir
                        });
                    }
                }

                var linkedGroups = new List<string>();
                if (spring.TryGetProperty("colliderGroups", out var cgIndices) && cgIndices.ValueKind == JsonValueKind.Array)
                {
                    foreach (var gElem in cgIndices.EnumerateArray())
                    {
                        if (gElem.TryGetInt32(out var gIdx) && groupIdsByIndex.TryGetValue(gIdx, out var gId))
                            linkedGroups.Add(gId);
                    }
                }

                if (joints.Count > 0)
                {
                    chains.Add(new SpringBoneChainDefinition
                    {
                        Name = name,
                        CenterBoneName = centerBone,
                        Joints = joints,
                        ColliderGroupIds = linkedGroups
                    });
                }

                springIdx++;
            }
        }

        return new SecondaryMotionRigDefinition
        {
            SourceFormat = "VRM 1.0 (VRMC_springBone)",
            Chains = chains,
            Colliders = colliders
        };
    }

    private static List<VrmMToonMaterialMetadata> ParseVrm10MToonMaterials(JsonElement gltfRoot, List<string> materialNames)
    {
        var result = new List<VrmMToonMaterialMetadata>();
        if (!gltfRoot.TryGetProperty("materials", out var matArr) || matArr.ValueKind != JsonValueKind.Array)
            return result;

        var idx = 0;
        foreach (var mat in matArr.EnumerateArray())
        {
            if (mat.ValueKind == JsonValueKind.Object &&
                mat.TryGetProperty("extensions", out var matExt) &&
                matExt.ValueKind == JsonValueKind.Object &&
                matExt.TryGetProperty("VRMC_materials_mtoon", out var mtoon) &&
                mtoon.ValueKind == JsonValueKind.Object)
            {
                var matName = idx < materialNames.Count ? materialNames[idx] : $"Material_{idx}";
                var outlineMode = GetString(mtoon, "outlineWidthMode") ?? "none";
                var outlineEnabled = !string.Equals(outlineMode, "none", StringComparison.OrdinalIgnoreCase);

                result.Add(new VrmMToonMaterialMetadata
                {
                    MaterialIndex = idx,
                    MaterialName = matName,
                    ShadeColor = ReadColorArray(mtoon, "shadeColorFactor", new SceneColor(0.75f, 0.75f, 0.80f, 1f)),
                    ShadingShiftFactor = GetFloat(mtoon, "shadingShiftFactor", 0f),
                    ShadingToonyFactor = GetFloat(mtoon, "shadingToonyFactor", 0.9f),
                    OutlineEnabled = outlineEnabled,
                    OutlineWidthMeters = Math.Clamp(GetFloat(mtoon, "outlineWidthFactor", 0.008f), 0f, 0.08f),
                    OutlineColor = ReadColorArray(mtoon, "outlineColorFactor", new SceneColor(0.08f, 0.08f, 0.12f, 1f)),
                    RimColor = ReadColorArray(mtoon, "parametricRimColorFactor", new SceneColor(0f, 0f, 0f, 1f)),
                    RimFresnelPower = Math.Clamp(GetFloat(mtoon, "parametricRimFresnelPowerFactor", 5.0f), 0.1f, 32f),
                    DoubleSided = GetBool(mat, "doubleSided", false)
                });
            }

            idx++;
        }

        return result;
    }

    private static VrmDocumentMetadata ParseVrm0x(
        JsonElement vrm0x,
        List<GltfNodeInfo> nodes,
        List<GltfMeshInfo> meshes,
        List<string> materialNames)
    {
        var specVersion = GetString(vrm0x, "specVersion") ?? "0.0";
        string? title = null;
        string? author = null;
        string? license = null;

        if (vrm0x.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            title = GetString(meta, "title");
            author = GetString(meta, "author");
            license = GetString(meta, "licenseName");
        }

        // 1. Authoritative Humanoid Bones (VRM.humanoid.humanBones array)
        var bones = new Dictionary<HumanoidBone, string>();
        if (vrm0x.TryGetProperty("humanoid", out var humanoid) &&
            humanoid.ValueKind == JsonValueKind.Object &&
            humanoid.TryGetProperty("humanBones", out var humanBonesArr) &&
            humanBonesArr.ValueKind == JsonValueKind.Array)
        {
            // First check whether the model uses thumbIntermediate (VRM 0.x thumb naming:
            // leftThumbProximal -> Metacarpal, leftThumbIntermediate -> Proximal, leftThumbDistal -> Distal).
            var hasThumbIntermediate = false;
            foreach (var entry in humanBonesArr.EnumerateArray())
            {
                var boneKey = GetString(entry, "bone");
                if (string.Equals(boneKey, "leftThumbIntermediate", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(boneKey, "rightThumbIntermediate", StringComparison.OrdinalIgnoreCase))
                {
                    hasThumbIntermediate = true;
                    break;
                }
            }

            foreach (var entry in humanBonesArr.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var boneKey = GetString(entry, "bone");
                if (string.IsNullOrWhiteSpace(boneKey) || !TryGetInt(entry, "node", out var nodeIdx))
                    continue;

                if (!TryGetNodeName(nodes, nodeIdx, out var boneName))
                    continue;

                HumanoidBone canonical;
                if (hasThumbIntermediate && string.Equals(boneKey, "leftThumbProximal", StringComparison.OrdinalIgnoreCase))
                    canonical = HumanoidBone.LeftThumbMetacarpal;
                else if (hasThumbIntermediate && string.Equals(boneKey, "rightThumbProximal", StringComparison.OrdinalIgnoreCase))
                    canonical = HumanoidBone.RightThumbMetacarpal;
                else if (!VrmHumanoidBoneTable.TryGetValue(boneKey, out canonical))
                    continue;

                bones[canonical] = boneName;
            }
        }

        // 2. BlendShapeMaster (VRM.blendShapeMaster.blendShapeGroups)
        var expressions = new List<VrmExpressionBinding>();
        if (vrm0x.TryGetProperty("blendShapeMaster", out var bsm) &&
            bsm.ValueKind == JsonValueKind.Object &&
            bsm.TryGetProperty("blendShapeGroups", out var groupsArr) &&
            groupsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in groupsArr.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object)
                    continue;

                var rawName = GetString(group, "presetName");
                if (string.IsNullOrWhiteSpace(rawName) || string.Equals(rawName, "unknown", StringComparison.OrdinalIgnoreCase))
                    rawName = GetString(group, "name") ?? "unknown";

                var canonicalName = NormalizeExpressionPresetName(rawName);
                var isBinary = GetBool(group, "isBinary", false);
                var binds = new List<VrmMorphTargetBind>();

                if (group.TryGetProperty("binds", out var bindsArr) && bindsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var bind in bindsArr.EnumerateArray())
                    {
                        if (bind.ValueKind != JsonValueKind.Object)
                            continue;

                        if (!TryGetInt(bind, "mesh", out var meshIdx) || !TryGetInt(bind, "index", out var morphIdx))
                            continue;

                        // VRM 0.x stores weight in 0..100
                        var rawWeight = GetFloat(bind, "weight", 100f);
                        var weight = Math.Clamp(rawWeight > 1.0f ? rawWeight / 100f : rawWeight, 0f, 1f);
                        var meshName = meshIdx >= 0 && meshIdx < meshes.Count ? meshes[meshIdx].Name : null;
                        var targetName = meshIdx >= 0 && meshIdx < meshes.Count && morphIdx >= 0 && morphIdx < meshes[meshIdx].TargetNames.Count
                            ? meshes[meshIdx].TargetNames[morphIdx]
                            : null;

                        binds.Add(new VrmMorphTargetBind(meshIdx, meshName, morphIdx, targetName, weight));
                    }
                }

                if (binds.Count > 0)
                    expressions.Add(new VrmExpressionBinding(canonicalName, isBinary, binds));
            }
        }

        // 3. SecondaryAnimation (VRM.secondaryAnimation)
        var secondaryMotion = SecondaryMotionRigDefinition.Empty;
        if (vrm0x.TryGetProperty("secondaryAnimation", out var secAnim) && secAnim.ValueKind == JsonValueKind.Object)
            secondaryMotion = ParseVrm0xSecondaryAnimation(secAnim, nodes);

        // 4. MaterialProperties (VRM.materialProperties)
        var mtoonMaterials = ParseVrm0xMaterialProperties(vrm0x, materialNames);

        return new VrmDocumentMetadata
        {
            Version = VrmVersion.Vrm0x,
            SpecVersion = specVersion,
            Title = title,
            Author = author,
            LicenseSummary = license,
            AuthoritativeHumanoidBones = bones,
            Expressions = expressions,
            MToonMaterials = mtoonMaterials,
            SecondaryMotionRig = secondaryMotion
        };
    }

    private static SecondaryMotionRigDefinition ParseVrm0xSecondaryAnimation(JsonElement secAnim, List<GltfNodeInfo> nodes)
    {
        var colliders = new List<SpringColliderDefinition>();
        var groupIdsByIndex = new Dictionary<int, string>();

        if (secAnim.TryGetProperty("colliderGroups", out var cgArr) && cgArr.ValueKind == JsonValueKind.Array)
        {
            var cgIdx = 0;
            foreach (var cg in cgArr.EnumerateArray())
            {
                var groupId = $"vrm0_cg_{cgIdx}";
                groupIdsByIndex[cgIdx] = groupId;

                if (cg.ValueKind == JsonValueKind.Object &&
                    TryGetInt(cg, "node", out var nodeIdx) &&
                    TryGetNodeName(nodes, nodeIdx, out var boneName) &&
                    cg.TryGetProperty("colliders", out var colArr) &&
                    colArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in colArr.EnumerateArray())
                    {
                        if (c.ValueKind != JsonValueKind.Object)
                            continue;

                        // VRM 0.x collider offset uses Unity coords -> convert X flip to glTF right-handed space
                        var offset = ReadVec3Object(c, "offset", Vector3.Zero);
                        offset = new Vector3(-offset.X, offset.Y, offset.Z);
                        var radius = MathF.Max(0.001f, GetFloat(c, "radius", 0.05f));

                        colliders.Add(new SpringColliderDefinition
                        {
                            GroupId = groupId,
                            BoneName = boneName,
                            Shape = SpringColliderShape.Sphere,
                            LocalOffset = offset,
                            Radius = radius
                        });
                    }
                }

                cgIdx++;
            }
        }

        var chains = new List<SpringBoneChainDefinition>();
        if (secAnim.TryGetProperty("boneGroups", out var bgArr) && bgArr.ValueKind == JsonValueKind.Array)
        {
            var bgIdx = 0;
            foreach (var bg in bgArr.EnumerateArray())
            {
                if (bg.ValueKind != JsonValueKind.Object)
                    continue;

                var comment = GetString(bg, "comment");
                var baseName = string.IsNullOrWhiteSpace(comment) ? $"SpringGroup_{bgIdx}" : comment.Trim();

                // Note: VRM 0.x spec spells stiffness as "stiffiness" (typo in spec); accept both!
                var stiffness = bg.TryGetProperty("stiffiness", out _)
                    ? GetFloat(bg, "stiffiness", 1.0f)
                    : GetFloat(bg, "stiffness", 1.0f);
                var gravityPower = Math.Clamp(GetFloat(bg, "gravityPower", 0.0f), 0f, 10f);
                var gravityDir = ReadVec3Object(bg, "gravityDir", new Vector3(0f, -1f, 0f));
                gravityDir = new Vector3(-gravityDir.X, gravityDir.Y, gravityDir.Z);
                if (gravityDir.LengthSquared() > 1e-6f)
                    gravityDir = Vector3.Normalize(gravityDir);
                else
                    gravityDir = new Vector3(0f, -1f, 0f);

                var dragForce = Math.Clamp(GetFloat(bg, "dragForce", 0.4f), 0f, 1f);
                var hitRadius = Math.Clamp(GetFloat(bg, "hitRadius", 0.02f), 0f, 1f);

                string? centerBone = null;
                if (TryGetInt(bg, "center", out var centerIdx) && centerIdx >= 0 && TryGetNodeName(nodes, centerIdx, out var resolvedCenter))
                    centerBone = resolvedCenter;

                var linkedGroups = new List<string>();
                if (bg.TryGetProperty("colliderGroups", out var cgIndices) && cgIndices.ValueKind == JsonValueKind.Array)
                {
                    foreach (var gElem in cgIndices.EnumerateArray())
                    {
                        if (gElem.TryGetInt32(out var gIdx) && groupIdsByIndex.TryGetValue(gIdx, out var gId))
                            linkedGroups.Add(gId);
                    }
                }

                // VRM 0.x specifies root bone indices in `bones`; expand each root recursively into linear chains.
                if (bg.TryGetProperty("bones", out var rootBonesArr) && rootBonesArr.ValueKind == JsonValueKind.Array)
                {
                    var chainCounter = 0;
                    foreach (var rbElem in rootBonesArr.EnumerateArray())
                    {
                        if (!rbElem.TryGetInt32(out var rootNodeIdx) || rootNodeIdx < 0 || rootNodeIdx >= nodes.Count)
                            continue;

                        var expandedPaths = new List<List<int>>();
                        ExpandNodeChains(nodes, rootNodeIdx, [], expandedPaths, new HashSet<int>());

                        foreach (var path in expandedPaths)
                        {
                            var joints = new List<SpringBoneJointDefinition>(path.Count);
                            foreach (var nodeIdx in path)
                            {
                                if (TryGetNodeName(nodes, nodeIdx, out var boneName))
                                {
                                    joints.Add(new SpringBoneJointDefinition
                                    {
                                        BoneName = boneName,
                                        HitRadius = hitRadius,
                                        Stiffness = Math.Clamp(stiffness, 0f, 10f),
                                        DragForce = dragForce,
                                        GravityPower = gravityPower,
                                        GravityDirection = gravityDir
                                    });
                                }
                            }

                            if (joints.Count > 0)
                            {
                                var chainName = expandedPaths.Count == 1 && chainCounter == 0
                                    ? baseName
                                    : $"{baseName}_{chainCounter}";
                                chains.Add(new SpringBoneChainDefinition
                                {
                                    Name = chainName,
                                    CenterBoneName = centerBone,
                                    Joints = joints,
                                    ColliderGroupIds = linkedGroups
                                });
                                chainCounter++;
                            }
                        }
                    }
                }

                bgIdx++;
            }
        }

        return new SecondaryMotionRigDefinition
        {
            SourceFormat = "VRM 0.x (secondaryAnimation)",
            Chains = chains,
            Colliders = colliders
        };
    }

    private static void ExpandNodeChains(
        List<GltfNodeInfo> nodes,
        int nodeIdx,
        List<int> currentPath,
        List<List<int>> outputPaths,
        HashSet<int> visited)
    {
        if (nodeIdx < 0 || nodeIdx >= nodes.Count || !visited.Add(nodeIdx))
            return;

        currentPath.Add(nodeIdx);
        var children = nodes[nodeIdx].Children;

        if (children.Count == 0)
        {
            outputPaths.Add([.. currentPath]);
        }
        else if (children.Count == 1)
        {
            ExpandNodeChains(nodes, children[0], currentPath, outputPaths, visited);
        }
        else
        {
            // Branching hair root: keep the current path up to the first child, and branch subsequent children.
            ExpandNodeChains(nodes, children[0], currentPath, outputPaths, visited);
            for (var i = 1; i < children.Count; i++)
                ExpandNodeChains(nodes, children[i], [nodeIdx], outputPaths, visited);
        }

        currentPath.RemoveAt(currentPath.Count - 1);
    }

    private static List<VrmMToonMaterialMetadata> ParseVrm0xMaterialProperties(JsonElement vrm0x, List<string> materialNames)
    {
        var result = new List<VrmMToonMaterialMetadata>();
        if (!vrm0x.TryGetProperty("materialProperties", out var propsArr) || propsArr.ValueKind != JsonValueKind.Array)
            return result;

        var idx = 0;
        foreach (var mp in propsArr.EnumerateArray())
        {
            if (mp.ValueKind == JsonValueKind.Object)
            {
                var shader = GetString(mp, "shader") ?? string.Empty;
                if (shader.Contains("MToon", StringComparison.OrdinalIgnoreCase))
                {
                    var name = GetString(mp, "name") ?? (idx < materialNames.Count ? materialNames[idx] : $"Material_{idx}");
                    var hasFloat = mp.TryGetProperty("floatProperties", out var floatProps) && floatProps.ValueKind == JsonValueKind.Object;
                    var hasVec = mp.TryGetProperty("vectorProperties", out var vecProps) && vecProps.ValueKind == JsonValueKind.Object;

                    var outlineMode = hasFloat ? GetFloat(floatProps, "_OutlineWidthMode", 0f) : 0f;
                    var outlineWidthRaw = hasFloat ? GetFloat(floatProps, "_OutlineWidth", 0.5f) : 0.5f;
                    var cullMode = hasFloat ? GetFloat(floatProps, "_CullMode", 2f) : 2f;

                    result.Add(new VrmMToonMaterialMetadata
                    {
                        MaterialIndex = idx,
                        MaterialName = name,
                        ShadeColor = hasVec ? ReadColorArray(vecProps, "_ShadeColor", new SceneColor(0.75f, 0.75f, 0.80f, 1f)) : new SceneColor(0.75f, 0.75f, 0.80f, 1f),
                        ShadingShiftFactor = hasFloat ? GetFloat(floatProps, "_ShadeShift", 0f) : 0f,
                        ShadingToonyFactor = hasFloat ? GetFloat(floatProps, "_ShadeToony", 0.9f) : 0.9f,
                        OutlineEnabled = outlineMode >= 0.5f,
                        // VRM 0.x _OutlineWidth is in centimeters (0.5 -> ~0.005m)
                        OutlineWidthMeters = Math.Clamp(outlineWidthRaw * 0.01f, 0f, 0.08f),
                        OutlineColor = hasVec ? ReadColorArray(vecProps, "_OutlineColor", new SceneColor(0.08f, 0.08f, 0.12f, 1f)) : new SceneColor(0.08f, 0.08f, 0.12f, 1f),
                        RimColor = hasVec ? ReadColorArray(vecProps, "_RimColor", new SceneColor(0f, 0f, 0f, 1f)) : new SceneColor(0f, 0f, 0f, 1f),
                        RimFresnelPower = hasFloat ? Math.Clamp(GetFloat(floatProps, "_RimFresnelPower", 5.0f), 0.1f, 32f) : 5.0f,
                        DoubleSided = cullMode < 0.5f
                    });
                }
            }

            idx++;
        }

        return result;
    }

    public static string NormalizeExpressionPresetName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return "unknown";

        return rawName.Trim().ToLowerInvariant() switch
        {
            "a" or "aa" => "aa",
            "i" or "ih" => "ih",
            "u" or "ou" => "ou",
            "e" or "ee" => "ee",
            "o" or "oh" => "oh",
            "blink" => "blink",
            "blink_l" or "blinkleft" => "blinkLeft",
            "blink_r" or "blinkright" => "blinkRight",
            "joy" or "happy" => "happy",
            "angry" => "angry",
            "sorrow" or "sad" => "sad",
            "fun" or "relaxed" => "relaxed",
            "surprised" => "surprised",
            "neutral" => "neutral",
            var other => other
        };
    }

    private static List<GltfNodeInfo> ParseGltfNodes(JsonElement root)
    {
        var list = new List<GltfNodeInfo>();
        if (!root.TryGetProperty("nodes", out var nodesArr) || nodesArr.ValueKind != JsonValueKind.Array)
            return list;

        var idx = 0;
        foreach (var node in nodesArr.EnumerateArray())
        {
            var name = GetString(node, "name") ?? $"Node_{idx}";
            var meshIdx = TryGetInt(node, "mesh", out var m) ? m : -1;
            var children = new List<int>();
            if (node.ValueKind == JsonValueKind.Object &&
                node.TryGetProperty("children", out var chArr) &&
                chArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var ch in chArr.EnumerateArray())
                {
                    if (ch.TryGetInt32(out var ci))
                        children.Add(ci);
                }
            }

            list.Add(new GltfNodeInfo(name, meshIdx, children));
            idx++;
        }

        return list;
    }

    private static List<GltfMeshInfo> ParseGltfMeshes(JsonElement root)
    {
        var list = new List<GltfMeshInfo>();
        if (!root.TryGetProperty("meshes", out var meshesArr) || meshesArr.ValueKind != JsonValueKind.Array)
            return list;

        var idx = 0;
        foreach (var mesh in meshesArr.EnumerateArray())
        {
            var name = GetString(mesh, "name") ?? $"Mesh_{idx}";
            var targetNames = new List<string>();

            if (mesh.ValueKind == JsonValueKind.Object)
            {
                if (mesh.TryGetProperty("extras", out var extras) &&
                    extras.ValueKind == JsonValueKind.Object &&
                    extras.TryGetProperty("targetNames", out var tnArr) &&
                    tnArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tn in tnArr.EnumerateArray())
                        targetNames.Add(tn.ValueKind == JsonValueKind.String ? tn.GetString() ?? string.Empty : string.Empty);
                }
                else if (mesh.TryGetProperty("primitives", out var prims) && prims.ValueKind == JsonValueKind.Array)
                {
                    foreach (var prim in prims.EnumerateArray())
                    {
                        if (prim.ValueKind == JsonValueKind.Object &&
                            prim.TryGetProperty("extras", out var pExtras) &&
                            pExtras.ValueKind == JsonValueKind.Object &&
                            pExtras.TryGetProperty("targetNames", out var pTn) &&
                            pTn.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var tn in pTn.EnumerateArray())
                                targetNames.Add(tn.ValueKind == JsonValueKind.String ? tn.GetString() ?? string.Empty : string.Empty);
                            break;
                        }
                    }
                }
            }

            list.Add(new GltfMeshInfo(name, targetNames));
            idx++;
        }

        return list;
    }

    private static List<string> ParseGltfMaterialNames(JsonElement root)
    {
        var list = new List<string>();
        if (!root.TryGetProperty("materials", out var matsArr) || matsArr.ValueKind != JsonValueKind.Array)
            return list;

        var idx = 0;
        foreach (var mat in matsArr.EnumerateArray())
        {
            list.Add(GetString(mat, "name") ?? $"Material_{idx}");
            idx++;
        }

        return list;
    }

    private static bool TryGetNodeName(List<GltfNodeInfo> nodes, int nodeIdx, out string boneName)
    {
        if (nodeIdx >= 0 && nodeIdx < nodes.Count && !string.IsNullOrWhiteSpace(nodes[nodeIdx].Name))
        {
            boneName = nodes[nodeIdx].Name;
            return true;
        }

        boneName = string.Empty;
        return false;
    }

    private static int ReadExactOrAvailable(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = stream.Read(buffer[total..]);
            if (n <= 0)
                break;
            total += n;
        }

        return total;
    }

    private static string? GetString(JsonElement obj, string prop)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(prop, out var val) &&
            val.ValueKind == JsonValueKind.String)
        {
            return val.GetString();
        }

        return null;
    }

    private static bool TryGetInt(JsonElement obj, string prop, out int value)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(prop, out var val) &&
            val.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static float GetFloat(JsonElement obj, string prop, float fallback)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(prop, out var val) &&
            val.TryGetSingle(out var f) &&
            float.IsFinite(f))
        {
            return f;
        }

        return fallback;
    }

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var val))
        {
            if (val.ValueKind == JsonValueKind.True)
                return true;
            if (val.ValueKind == JsonValueKind.False)
                return false;
        }

        return fallback;
    }

    private static Vector3 ReadVec3Array(JsonElement obj, string prop, Vector3 fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(prop, out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return fallback;
        }

        var vals = new float[3];
        var i = 0;
        foreach (var elem in arr.EnumerateArray())
        {
            if (i >= 3)
                break;
            if (!elem.TryGetSingle(out var v) || !float.IsFinite(v))
                return fallback;
            vals[i++] = v;
        }

        return i == 3 ? new Vector3(vals[0], vals[1], vals[2]) : fallback;
    }

    private static Vector3 ReadVec3Object(JsonElement obj, string prop, Vector3 fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(prop, out var vec) ||
            vec.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        return new Vector3(
            GetFloat(vec, "x", fallback.X),
            GetFloat(vec, "y", fallback.Y),
            GetFloat(vec, "z", fallback.Z));
    }

    private static SceneColor ReadColorArray(JsonElement obj, string prop, SceneColor fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(prop, out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return fallback;
        }

        var vals = new float[4] { fallback.R, fallback.G, fallback.B, fallback.A };
        var i = 0;
        foreach (var elem in arr.EnumerateArray())
        {
            if (i >= 4)
                break;
            if (elem.TryGetSingle(out var v) && float.IsFinite(v))
                vals[i] = Math.Clamp(v, 0f, 1f);
            i++;
        }

        return i >= 3 ? new SceneColor(vals[0], vals[1], vals[2], vals[3]) : fallback;
    }

    private sealed record GltfNodeInfo(string Name, int MeshIndex, List<int> Children);
    private sealed record GltfMeshInfo(string Name, List<string> TargetNames);
}
