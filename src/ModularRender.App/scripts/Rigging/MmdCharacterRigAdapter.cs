using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Native pure-C# MMD (<c>.pmx</c> 2.0/2.1 &amp; <c>.pmd</c> 1.0) runtime <see cref="IGodotCharacterRigAdapter"/>
/// building Godot <see cref="Skeleton3D"/>, skinned <see cref="ArrayMesh"/> surfaces, vertex morph
/// BlendShapes, sibling textures/materials, and unified <see cref="SecondaryMotionRigDefinition"/>
/// SpringBone physics with zero external tools.
/// </summary>
public sealed class MmdCharacterRigAdapter : IGodotCharacterRigAdapter
{
    private readonly GltfHumanoidRigAdapter _clipRetargeter;

    public MmdCharacterRigAdapter(GltfHumanoidRigAdapter clipRetargeter)
    {
        _clipRetargeter = clipRetargeter ?? throw new ArgumentNullException(nameof(clipRetargeter));
    }

    public string FormatName => "MMD Native (.pmx / .pmd)";

    public IReadOnlyList<string> SupportedExtensions { get; } = [".pmx", ".pmd"];

    public bool CanLoad(string filePath) => MmdBinaryParser.IsMmdFilePath(filePath);

    public RigBoneMapping InspectRig(string filePath)
        => InspectRig(filePath, boneMappingOverrides: null);

    public RigBoneMapping InspectRig(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var doc = MmdBinaryParser.ParseFile(filePath);
        var uniqueBoneNames = BuildUniqueBoneNames(doc.Bones);
        var secondaryRig = MmdSecondaryMotionMapper.BuildSecondaryMotionRig(doc);
        var englishFallbacks = MmdSecondaryMotionMapper.BuildEnglishFallbackOverrides(doc);

        var formatLabel = doc.Format == MmdModelFormat.Pmx
            ? $"MMD PMX {doc.Version:0.0}"
            : $"MMD PMD {doc.Version:0.0}";

        var mapping = HumanoidBoneMap.BuildMapping(
            doc.Name,
            filePath,
            formatLabel,
            uniqueBoneNames,
            englishFallbacks,
            boneMappingOverrides);

        return mapping with
        {
            VrmVersionLabel = formatLabel,
            ExpressionPresetCount = doc.VertexMorphs.Count,
            MToonMaterialCount = doc.Materials.Count,
            SpringChainCount = secondaryRig.Chains.Count,
            SpringColliderCount = secondaryRig.Colliders.Count
        };
    }

    public LoadedCharacterRig LoadCharacter(string filePath)
        => LoadCharacter(filePath, boneMappingOverrides: null);

    public LoadedCharacterRig LoadCharacter(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var doc = MmdBinaryParser.ParseFile(filePath);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        var scale = MmdModelDocument.DefaultMetersPerMmdUnit;

        var rootNode = new Node3D { Name = SanitizeNodeName(doc.Name, "MmdCharacter") };
        var skeleton = new Skeleton3D { Name = "MmdSkeleton" };
        rootNode.AddChild(skeleton);

        // 1. Build Skeleton3D + Skin inverse bind poses
        var uniqueBoneNames = BuildUniqueBoneNames(doc.Bones);
        var boneCount = doc.Bones.Count;
        var worldRestPositions = new Vector3[boneCount];

        for (var i = 0; i < boneCount; i++)
        {
            skeleton.AddBone(uniqueBoneNames[i]);
            worldRestPositions[i] = ToGodot(MmdModelDocument.ToGodotPosition(doc.Bones[i].Position, scale));
        }

        for (var i = 0; i < boneCount; i++)
        {
            var parentIdx = doc.Bones[i].ParentIndex;
            if (parentIdx >= 0 && parentIdx < boneCount && parentIdx != i)
                skeleton.SetBoneParent(i, parentIdx);
        }

        var skin = new Skin();
        for (var i = 0; i < boneCount; i++)
        {
            var parentIdx = doc.Bones[i].ParentIndex;
            var localPos = parentIdx >= 0 && parentIdx < boneCount && parentIdx != i
                ? worldRestPositions[i] - worldRestPositions[parentIdx]
                : worldRestPositions[i];

            skeleton.SetBoneRest(i, new Transform3D(Basis.Identity, localPos));
            skeleton.SetBonePosePosition(i, localPos);
            skeleton.SetBonePoseRotation(i, Quaternion.Identity);
            skeleton.SetBonePoseScale(i, Vector3.One);

            skin.AddBind(i, new Transform3D(Basis.Identity, -worldRestPositions[i]));
        }

        // 2. Build per-material skinned MeshInstance3D children so every costume/accessory part
        // can be toggled cleanly via native MeshInstance3D.Visible (zero shadows/overdraw/outline pass)
        var (meshParts, materialIndexToPartName, loadedAnyTexture) = BuildPerMaterialSkinnedMeshes(
            doc,
            baseDir,
            scale,
            skin,
            skeleton);

        var meshPartPresets = BuildMaterialVisibilityPresets(doc, materialIndexToPartName);
        var inheritanceRules = BuildBoneInheritanceRules(doc.Bones);

        // 3. Build BoneMapping + SkeletonProfileHumanoid + SecondaryMotionRig
        var secondaryRig = MmdSecondaryMotionMapper.BuildSecondaryMotionRig(doc, scale);
        var englishFallbacks = MmdSecondaryMotionMapper.BuildEnglishFallbackOverrides(doc);
        var formatLabel = doc.Format == MmdModelFormat.Pmx
            ? $"MMD PMX {doc.Version:0.0}"
            : $"MMD PMD {doc.Version:0.0}";

        var mapping = HumanoidBoneMap.BuildMapping(
            doc.Name,
            filePath,
            formatLabel,
            uniqueBoneNames,
            englishFallbacks,
            boneMappingOverrides) with
        {
            VrmVersionLabel = formatLabel,
            ExpressionPresetCount = doc.VertexMorphs.Count,
            MToonMaterialCount = doc.Materials.Count,
            SpringChainCount = secondaryRig.Chains.Count,
            SpringColliderCount = secondaryRig.Colliders.Count
        };

        var profile = new SkeletonProfileHumanoid();
        var boneMap = new BoneMap { Profile = profile };
        foreach (var (canonicalBone, skeletonBoneName) in mapping.MappedBones)
            boneMap.SetSkeletonBoneName(HumanoidBoneMap.GetCanonicalName(canonicalBone), skeletonBoneName);

        var animPlayer = new AnimationPlayer { Name = "ModularAnimationPlayer" };
        rootNode.AddChild(animPlayer);

        return new LoadedCharacterRig
        {
            RootNode = rootNode,
            Skeleton = skeleton,
            AnimationPlayer = animPlayer,
            HumanoidProfile = profile,
            BoneMap = boneMap,
            BoneMapping = mapping,
            SkeletonPathFromAnimationRoot = new NodePath("MmdSkeleton"),
            SecondaryMotionRig = secondaryRig,
            BoneInheritanceRules = inheritanceRules,
            MeshParts = meshParts,
            MeshPartPresets = meshPartPresets,
            HasAuthoredTexturedMaterials = loadedAnyTexture || doc.Materials.Count > 0
        };
    }

    public Animation? LoadAndRetargetClip(
        string clipFilePath,
        string clipName,
        LoadedCharacterRig targetRig,
        bool mirror = false)
    {
        return _clipRetargeter.LoadAndRetargetClip(clipFilePath, clipName, targetRig, mirror);
    }

    private static (
        List<CharacterMeshPartBinding> MeshParts,
        Dictionary<int, string> MaterialIndexToPartName,
        bool LoadedAnyTexture) BuildPerMaterialSkinnedMeshes(
        MmdModelDocument doc,
        string baseDir,
        float scale,
        Skin skin,
        Skeleton3D skeleton)
    {
        var loadedAnyTexture = false;
        var meshParts = new List<CharacterMeshPartBinding>();
        var materialIndexToPartName = new Dictionary<int, string>();
        var usedPartNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Precompute vertex morph delta lookup maps once across all surfaces
        var morphList = doc.VertexMorphs;
        var morphNames = new string[morphList.Count];
        var morphOffsetMaps = new Dictionary<int, Vector3>[morphList.Count];
        var usedMorphNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var m = 0; m < morphList.Count; m++)
        {
            var morph = morphList[m];
            var morphName = string.IsNullOrWhiteSpace(morph.Name) ? $"Morph_{m}" : morph.Name;
            if (!usedMorphNames.Add(morphName))
                morphName = $"{morphName}_{m}";
            morphNames[m] = morphName;

            var map = new Dictionary<int, Vector3>(morph.Offsets.Count);
            foreach (var off in morph.Offsets)
            {
                var delta = ToGodot(MmdModelDocument.ToGodotPosition(off.Offset, scale));
                if (delta.LengthSquared() > 1e-10f)
                    map[off.VertexIndex] = map.TryGetValue(off.VertexIndex, out var prev) ? prev + delta : delta;
            }

            morphOffsetMaps[m] = map;
        }

        var textureCache = new Dictionary<string, (ImageTexture? Tex, bool HasAlpha)>(StringComparer.OrdinalIgnoreCase);
        var maxBoneIdx = Math.Max(0, doc.Bones.Count - 1);
        var totalVerts = doc.Vertices.Count;
        var allIndices = doc.Indices;

        // If a minimal file has no materials, create a single default material covering all indices
        var materials = doc.Materials.Count > 0
            ? doc.Materials
            :
            [
                new MmdMaterial
                {
                    Name = "DefaultMaterial",
                    IndexOffset = 0,
                    IndexCount = allIndices.Length
                }
            ];

        for (var matIdx = 0; matIdx < materials.Count; matIdx++)
        {
            var mat = materials[matIdx];
            if (mat.IndexCount < 3 || mat.IndexOffset >= allIndices.Length)
                continue;

            var endIdx = Math.Min(allIndices.Length, mat.IndexOffset + mat.IndexCount);
            var triCount = (endIdx - mat.IndexOffset) / 3;
            if (triCount <= 0)
                continue;

            // Compact vertices referenced by this surface
            var globalToLocal = new Dictionary<int, int>();
            var localToGlobal = new List<int>();
            var surfaceIndices = new List<int>(triCount * 3);

            for (var t = 0; t < triCount; t++)
            {
                var baseI = mat.IndexOffset + (t * 3);
                var g0 = allIndices[baseI];
                var g1 = allIndices[baseI + 1];
                var g2 = allIndices[baseI + 2];
                if ((uint)g0 >= (uint)totalVerts || (uint)g1 >= (uint)totalVerts || (uint)g2 >= (uint)totalVerts)
                    continue;

                surfaceIndices.Add(MapVertex(g0, globalToLocal, localToGlobal));
                surfaceIndices.Add(MapVertex(g1, globalToLocal, localToGlobal));
                surfaceIndices.Add(MapVertex(g2, globalToLocal, localToGlobal));
            }

            var vCount = localToGlobal.Count;
            if (vCount == 0 || surfaceIndices.Count < 3)
                continue;

            var positions = new Vector3[vCount];
            var normals = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var boneIndices = new int[vCount * 4];
            var boneWeights = new float[vCount * 4];

            for (var lv = 0; lv < vCount; lv++)
            {
                var v = doc.Vertices[localToGlobal[lv]];
                positions[lv] = ToGodot(MmdModelDocument.ToGodotPosition(v.Position, scale));

                var nrm = ToGodot(MmdModelDocument.ToGodotDirection(v.Normal));
                normals[lv] = nrm.LengthSquared() > 1e-6f ? nrm.Normalized() : Vector3.Up;
                uvs[lv] = new Vector2(v.Uv.X, v.Uv.Y);

                var bBase = lv * 4;
                boneIndices[bBase] = Math.Clamp(v.Bone0, 0, maxBoneIdx);
                boneIndices[bBase + 1] = Math.Clamp(v.Bone1, 0, maxBoneIdx);
                boneIndices[bBase + 2] = Math.Clamp(v.Bone2, 0, maxBoneIdx);
                boneIndices[bBase + 3] = Math.Clamp(v.Bone3, 0, maxBoneIdx);
                boneWeights[bBase] = v.Weight0;
                boneWeights[bBase + 1] = v.Weight1;
                boneWeights[bBase + 2] = v.Weight2;
                boneWeights[bBase + 3] = v.Weight3;
            }

            var rawPartName = !string.IsNullOrWhiteSpace(mat.Name)
                ? mat.Name.Trim()
                : !string.IsNullOrWhiteSpace(mat.NameEnglish)
                    ? mat.NameEnglish.Trim()
                    : $"Material_{matIdx}";
            var partName = rawPartName;
            var suffix = 2;
            while (!usedPartNames.Add(partName))
                partName = $"{rawPartName} #{suffix++}";
            materialIndexToPartName[matIdx] = partName;

            var arrayMesh = new ArrayMesh
            {
                ResourceName = partName,
                BlendShapeMode = Mesh.BlendShapeMode.Relative
            };

            // Only attach vertex morphs that actually move at least one vertex in this material surface!
            var activeMorphIndices = new List<int>();
            for (var m = 0; m < morphList.Count; m++)
            {
                var offsetMap = morphOffsetMaps[m];
                if (offsetMap.Count == 0)
                    continue;

                var touchesSurface = false;
                if (offsetMap.Count <= vCount)
                {
                    foreach (var gv in offsetMap.Keys)
                    {
                        if (globalToLocal.ContainsKey(gv))
                        {
                            touchesSurface = true;
                            break;
                        }
                    }
                }
                else
                {
                    for (var lv = 0; lv < vCount; lv++)
                    {
                        if (offsetMap.ContainsKey(localToGlobal[lv]))
                        {
                            touchesSurface = true;
                            break;
                        }
                    }
                }

                if (touchesSurface)
                {
                    arrayMesh.AddBlendShape(morphNames[m]);
                    activeMorphIndices.Add(m);
                }
            }

            var surfaceArrays = new Godot.Collections.Array();
            surfaceArrays.Resize((int)Mesh.ArrayType.Max);
            surfaceArrays[(int)Mesh.ArrayType.Vertex] = positions;
            surfaceArrays[(int)Mesh.ArrayType.Normal] = normals;
            surfaceArrays[(int)Mesh.ArrayType.TexUV] = uvs;
            surfaceArrays[(int)Mesh.ArrayType.Bones] = boneIndices;
            surfaceArrays[(int)Mesh.ArrayType.Weights] = boneWeights;
            surfaceArrays[(int)Mesh.ArrayType.Index] = surfaceIndices.ToArray();

            Godot.Collections.Array<Godot.Collections.Array>? blendShapeArrays = null;
            if (activeMorphIndices.Count > 0)
            {
                blendShapeArrays = [];
                var zeroNormals = new Vector3[vCount];

                for (var am = 0; am < activeMorphIndices.Count; am++)
                {
                    var offsetMap = morphOffsetMaps[activeMorphIndices[am]];
                    var deltas = new Vector3[vCount];
                    for (var lv = 0; lv < vCount; lv++)
                    {
                        if (offsetMap.TryGetValue(localToGlobal[lv], out var d))
                            deltas[lv] = d;
                    }

                    var bsArr = new Godot.Collections.Array();
                    bsArr.Resize((int)Mesh.ArrayType.Max);
                    bsArr[(int)Mesh.ArrayType.Vertex] = deltas;
                    bsArr[(int)Mesh.ArrayType.Normal] = zeroNormals;
                    blendShapeArrays.Add(bsArr);
                }
            }

            arrayMesh.AddSurfaceFromArrays(
                Mesh.PrimitiveType.Triangles,
                surfaceArrays,
                blendShapeArrays);
            arrayMesh.SurfaceSetName(0, partName);

            var godotMat = BuildMaterial(mat, baseDir, textureCache, out var usedTex);
            if (usedTex)
                loadedAnyTexture = true;
            arrayMesh.SurfaceSetMaterial(0, godotMat);

            var meshInstance = new MeshInstance3D
            {
                Name = SanitizeNodeName($"MmdPart_{matIdx}_{partName}", $"MmdPart_{matIdx}"),
                Mesh = arrayMesh,
                Skin = skin,
                Skeleton = new NodePath("..")
            };
            skeleton.AddChild(meshInstance);

            meshParts.Add(new CharacterMeshPartBinding(
                PartName: partName,
                MeshInstance: meshInstance,
                SurfaceIndex: 0,
                IsWholeMeshNode: true));
        }

        return (meshParts, materialIndexToPartName, loadedAnyTexture);
    }

    private static List<CharacterMeshPartPreset> BuildMaterialVisibilityPresets(
        MmdModelDocument doc,
        Dictionary<int, string> materialIndexToPartName)
    {
        var presets = new List<CharacterMeshPartPreset>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var morph in doc.MaterialVisibilityMorphs)
        {
            var hiddenParts = new List<string>();
            foreach (var matIdx in morph.HiddenMaterialIndices)
            {
                if (materialIndexToPartName.TryGetValue(matIdx, out var partName) &&
                    !hiddenParts.Contains(partName, StringComparer.OrdinalIgnoreCase))
                {
                    hiddenParts.Add(partName);
                }
            }

            if (hiddenParts.Count == 0)
                continue;

            var presetName = !string.IsNullOrWhiteSpace(morph.NameEnglish) && string.IsNullOrWhiteSpace(morph.Name)
                ? morph.NameEnglish.Trim()
                : morph.Name.Trim();
            if (string.IsNullOrWhiteSpace(presetName))
                presetName = $"Preset_{presets.Count + 1}";

            if (seenNames.Add(presetName))
                presets.Add(new CharacterMeshPartPreset(presetName, hiddenParts));
        }

        return presets;
    }

    private static StandardMaterial3D BuildMaterial(
        MmdMaterial mat,
        string baseDir,
        Dictionary<string, (ImageTexture? Tex, bool HasAlpha)> textureCache,
        out bool loadedTexture)
    {
        loadedTexture = false;
        ImageTexture? albedoTex = null;
        var texHasAlpha = false;

        if (!string.IsNullOrWhiteSpace(mat.DiffuseTexturePath))
        {
            if (!textureCache.TryGetValue(mat.DiffuseTexturePath, out var cached))
            {
                cached = TryLoadSiblingTexture(baseDir, mat.DiffuseTexturePath);
                textureCache[mat.DiffuseTexturePath] = cached;
            }

            albedoTex = cached.Tex;
            texHasAlpha = cached.HasAlpha;
            loadedTexture = albedoTex is not null;
        }

        var stdMat = new StandardMaterial3D
        {
            ResourceName = mat.Name,
            AlbedoColor = new Color(mat.DiffuseColor.R, mat.DiffuseColor.G, mat.DiffuseColor.B, mat.DiffuseColor.A),
            AlbedoTexture = albedoTex,
            DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Toon,
            Roughness = Math.Clamp(1f - (mat.SpecularPower / 64f), 0.25f, 0.95f),
            Metallic = 0.0f,
            CullMode = mat.DoubleSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back
        };

        if (mat.DiffuseColor.A < 0.985f)
        {
            stdMat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        }
        else if (texHasAlpha)
        {
            stdMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            stdMat.AlphaScissorThreshold = 0.35f;
        }

        if (mat.DrawEdge && mat.EdgeSize > 0.05f && mat.EdgeColor.A > 0.05f)
        {
            stdMat.NextPass = new StandardMaterial3D
            {
                CullMode = BaseMaterial3D.CullModeEnum.Front,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Grow = true,
                GrowAmount = Math.Clamp(mat.EdgeSize * 0.004f, 0.001f, 0.018f),
                AlbedoColor = new Color(mat.EdgeColor.R, mat.EdgeColor.G, mat.EdgeColor.B, 1f)
            };
        }

        return stdMat;
    }

    private static (ImageTexture? Tex, bool HasAlpha) TryLoadSiblingTexture(string baseDir, string relativePath)
    {
        var resolved = ResolveSiblingFileCaseInsensitive(baseDir, relativePath);
        if (resolved is null)
            return (null, false);

        try
        {
            using var img = new Image();
            var err = img.Load(resolved);
            if (err != Error.Ok || img.IsEmpty())
                return (null, false);

            var hasAlpha = img.DetectAlpha() != Image.AlphaMode.None;
            var tex = ImageTexture.CreateFromImage(img);
            return (tex, hasAlpha);
        }
        catch
        {
            return (null, false);
        }
    }

    internal static string? ResolveSiblingFileCaseInsensitive(string baseDir, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(relativePath))
            return null;

        var normalized = relativePath.Replace('\\', '/').Trim().TrimStart('/');
        if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
            return null;

        var direct = Path.Combine(baseDir, normalized.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(direct))
            return direct;

        // Walk directory segments case-insensitively (handles Windows-authored MMD models on Linux)
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = baseDir;
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            var isLast = i == segments.Length - 1;
            var candidate = Path.Combine(current, seg);
            if (isLast ? File.Exists(candidate) : Directory.Exists(candidate))
            {
                current = candidate;
                continue;
            }

            if (!Directory.Exists(current))
                return null;

            string? match = null;
            var entries = isLast ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);
            foreach (var entry in entries)
            {
                if (string.Equals(Path.GetFileName(entry), seg, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match is null)
                return null;

            current = match;
        }

        return File.Exists(current) ? current : null;
    }

    private static int MapVertex(int globalIdx, Dictionary<int, int> globalToLocal, List<int> localToGlobal)
    {
        if (globalToLocal.TryGetValue(globalIdx, out var localIdx))
            return localIdx;

        localIdx = localToGlobal.Count;
        globalToLocal[globalIdx] = localIdx;
        localToGlobal.Add(globalIdx);
        return localIdx;
    }

    private static BoneTransformInheritanceRule[] BuildBoneInheritanceRules(IReadOnlyList<MmdBone> bones)
    {
        var boneCount = bones.Count;
        var rawByTarget = new Dictionary<int, BoneTransformInheritanceRule>();
        for (var i = 0; i < boneCount; i++)
        {
            var b = bones[i];
            if (!b.InheritRotation && !b.InheritTranslation)
                continue;
            if (b.InheritParentIndex < 0 || b.InheritParentIndex >= boneCount || b.InheritParentIndex == i)
                continue;
            if (!float.IsFinite(b.InheritWeight) || MathF.Abs(b.InheritWeight) < 1e-4f)
                continue;

            rawByTarget[i] = new BoneTransformInheritanceRule(
                TargetBoneIndex: i,
                SourceBoneIndex: b.InheritParentIndex,
                Weight: b.InheritWeight,
                InheritRotation: b.InheritRotation,
                InheritTranslation: b.InheritTranslation);
        }

        if (rawByTarget.Count == 0)
            return [];

        // Topologically sort rules so source bones evaluate before dependent target bones.
        var ordered = new List<BoneTransformInheritanceRule>(rawByTarget.Count);
        var state = new Dictionary<int, byte>(rawByTarget.Count); // 1 = visiting, 2 = visited

        void Visit(int targetIdx)
        {
            if (state.TryGetValue(targetIdx, out var s))
                return;

            state[targetIdx] = 1;
            var rule = rawByTarget[targetIdx];
            if (rawByTarget.ContainsKey(rule.SourceBoneIndex))
                Visit(rule.SourceBoneIndex);

            state[targetIdx] = 2;
            ordered.Add(rule);
        }

        for (var i = 0; i < boneCount; i++)
        {
            if (rawByTarget.ContainsKey(i))
                Visit(i);
        }

        return ordered.ToArray();
    }

    private static string[] BuildUniqueBoneNames(IReadOnlyList<MmdBone> bones)
    {
        var names = new string[bones.Count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < bones.Count; i++)
        {
            var raw = string.IsNullOrWhiteSpace(bones[i].Name) ? $"Bone_{i}" : bones[i].Name;
            if (used.Add(raw))
            {
                names[i] = raw;
            }
            else
            {
                var unique = $"{raw}_{i}";
                used.Add(unique);
                names[i] = unique;
            }
        }

        return names;
    }

    private static string SanitizeNodeName(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var cleaned = raw.Replace("/", "_").Replace(":", "_").Replace("@", "_").Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private static Vector3 ToGodot(NumVector3 v) => new(v.X, v.Y, v.Z);
}
