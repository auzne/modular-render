using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Rigging;
using NumMatrix4x4 = System.Numerics.Matrix4x4;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Native pure-C# COLLADA 1.4.1 (<c>.dae</c>) runtime <see cref="IGodotCharacterRigAdapter"/>
/// building Godot <see cref="Skeleton3D"/>, skinned <see cref="ArrayMesh"/> surfaces, facial/body
/// <c>&lt;morph&gt;</c> BlendShapes, and external texture materials with zero external tools.
/// Also provides <see cref="BuildStaticScene"/> for static <c>.dae</c> props and scenery.
/// </summary>
public sealed class ColladaCharacterRigAdapter : IGodotCharacterRigAdapter
{
    private readonly GltfHumanoidRigAdapter _clipRetargeter;

    public ColladaCharacterRigAdapter(GltfHumanoidRigAdapter clipRetargeter)
    {
        _clipRetargeter = clipRetargeter ?? throw new ArgumentNullException(nameof(clipRetargeter));
    }

    public string FormatName => "COLLADA Native (.dae)";

    public IReadOnlyList<string> SupportedExtensions { get; } = [".dae"];

    public bool CanLoad(string filePath) => ColladaParser.IsColladaFilePath(filePath);

    public RigBoneMapping InspectRig(string filePath)
        => InspectRig(filePath, boneMappingOverrides: null);

    public RigBoneMapping InspectRig(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var doc = ColladaParser.ParseFile(filePath);
        var uniqueBoneNames = BuildUniqueJointNames(doc.Joints);
        var formatLabel = $"COLLADA {doc.Version}";

        var mapping = HumanoidBoneMap.BuildMapping(
            doc.Name,
            filePath,
            formatLabel,
            uniqueBoneNames,
            null,
            boneMappingOverrides);

        return mapping with
        {
            VrmVersionLabel = formatLabel,
            ExpressionPresetCount = doc.TotalMorphTargetCount,
            MToonMaterialCount = doc.Materials.Count
        };
    }

    public LoadedCharacterRig LoadCharacter(string filePath)
        => LoadCharacter(filePath, boneMappingOverrides: null);

    public LoadedCharacterRig LoadCharacter(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var doc = ColladaParser.ParseFile(filePath);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;

        var rootNode = new Node3D { Name = SanitizeNodeName(doc.Name, "ColladaCharacter") };
        var skeleton = new Skeleton3D { Name = "ColladaSkeleton" };
        rootNode.AddChild(skeleton);

        var uniqueBoneNames = BuildUniqueJointNames(doc.Joints);
        var jointCount = doc.Joints.Count;

        for (var i = 0; i < jointCount; i++)
            skeleton.AddBone(uniqueBoneNames[i]);

        for (var i = 0; i < jointCount; i++)
        {
            var parentIdx = doc.Joints[i].ParentIndex;
            if (parentIdx >= 0 && parentIdx < jointCount && parentIdx != i)
                skeleton.SetBoneParent(i, parentIdx);
        }

        for (var i = 0; i < jointCount; i++)
        {
            var localTransform = ToGodotTransform(doc.Joints[i].LocalTransform);
            var safeRest = OrthonormalizeRestTransform(localTransform);
            skeleton.SetBoneRest(i, safeRest);
            skeleton.SetBonePosePosition(i, safeRest.Origin);
            skeleton.SetBonePoseRotation(i, safeRest.Basis.GetRotationQuaternion());
            skeleton.SetBonePoseScale(i, Vector3.One);
        }

        var (meshParts, loadedAnyTexture) = BuildMeshNodes(
            doc,
            baseDir,
            skeleton,
            rootNode);

        var formatLabel = $"COLLADA {doc.Version}";
        var mapping = HumanoidBoneMap.BuildMapping(
            doc.Name,
            filePath,
            formatLabel,
            uniqueBoneNames,
            null,
            boneMappingOverrides) with
        {
            VrmVersionLabel = formatLabel,
            ExpressionPresetCount = doc.TotalMorphTargetCount,
            MToonMaterialCount = doc.Materials.Count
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
            SkeletonPathFromAnimationRoot = new NodePath("ColladaSkeleton"),
            MeshParts = meshParts,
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

    /// <summary>
    /// Builds a standalone Godot <see cref="Node3D"/> tree from any <c>.dae</c> file for props,
    /// scenery, or Asset Browser thumbnails.
    /// </summary>
    public static Node3D BuildStaticScene(string filePath)
    {
        var doc = ColladaParser.ParseFile(filePath);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        var root = new Node3D { Name = SanitizeNodeName(doc.Name, "ColladaScene") };

        if (doc.HasSkeleton)
        {
            var skeleton = new Skeleton3D { Name = "ColladaSkeleton" };
            root.AddChild(skeleton);
            var names = BuildUniqueJointNames(doc.Joints);
            for (var i = 0; i < doc.Joints.Count; i++)
                skeleton.AddBone(names[i]);
            for (var i = 0; i < doc.Joints.Count; i++)
            {
                var p = doc.Joints[i].ParentIndex;
                if (p >= 0 && p < doc.Joints.Count && p != i)
                    skeleton.SetBoneParent(i, p);
            }
            for (var i = 0; i < doc.Joints.Count; i++)
            {
                var rest = OrthonormalizeRestTransform(ToGodotTransform(doc.Joints[i].LocalTransform));
                skeleton.SetBoneRest(i, rest);
                skeleton.SetBonePosePosition(i, rest.Origin);
                skeleton.SetBonePoseRotation(i, rest.Basis.GetRotationQuaternion());
                skeleton.SetBonePoseScale(i, Vector3.One);
            }

            BuildMeshNodes(doc, baseDir, skeleton, root);
        }
        else
        {
            BuildMeshNodes(doc, baseDir, skeleton: null, root);
        }

        return root;
    }

    private static (List<CharacterMeshPartBinding> MeshParts, bool LoadedAnyTexture) BuildMeshNodes(
        ColladaDocument doc,
        string baseDir,
        Skeleton3D? skeleton,
        Node3D rootNode)
    {
        var meshParts = new List<CharacterMeshPartBinding>();
        var usedPartNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var textureCache = new Dictionary<string, (ImageTexture? Tex, bool HasAlpha)>(StringComparer.OrdinalIgnoreCase);
        var loadedAnyTexture = false;
        var maxBoneIdx = Math.Max(0, doc.Joints.Count - 1);

        for (var mIdx = 0; mIdx < doc.Meshes.Count; mIdx++)
        {
            var meshObj = doc.Meshes[mIdx];
            if (meshObj.Vertices.Length == 0 || meshObj.Surfaces.Count == 0)
                continue;

            var arrayMesh = new ArrayMesh
            {
                ResourceName = meshObj.Name,
                BlendShapeMode = Mesh.BlendShapeMode.Relative
            };

            // Pre-index morph targets for this mesh
            var morphTargets = meshObj.MorphTargets;
            var morphDeltaMaps = new Dictionary<int, Vector3>[morphTargets.Count];
            var morphNames = new string[morphTargets.Count];
            var usedMorphNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var mt = 0; mt < morphTargets.Count; mt++)
            {
                var target = morphTargets[mt];
                var mName = string.IsNullOrWhiteSpace(target.Name) ? $"Morph_{mt}" : target.Name;
                if (!usedMorphNames.Add(mName))
                    mName = $"{mName}_{mt}";
                morphNames[mt] = mName;
                arrayMesh.AddBlendShape(mName);

                var dMap = new Dictionary<int, Vector3>(target.Deltas.Count);
                foreach (var d in target.Deltas)
                    dMap[d.VertexIndex] = ToGodotVec3(d.PositionDelta);
                morphDeltaMaps[mt] = dMap;
            }

            var addedSurfaces = 0;
            for (var sIdx = 0; sIdx < meshObj.Surfaces.Count; sIdx++)
            {
                var surf = meshObj.Surfaces[sIdx];
                var triCount = surf.Indices.Length / 3;
                if (triCount <= 0)
                    continue;

                var globalToLocal = new Dictionary<int, int>();
                var localToGlobal = new List<int>();
                var surfaceIndices = new List<int>(triCount * 3);

                for (var t = 0; t < triCount; t++)
                {
                    var b = t * 3;
                    var g0 = surf.Indices[b];
                    var g1 = surf.Indices[b + 1];
                    var g2 = surf.Indices[b + 2];
                    if ((uint)g0 >= (uint)meshObj.Vertices.Length ||
                        (uint)g1 >= (uint)meshObj.Vertices.Length ||
                        (uint)g2 >= (uint)meshObj.Vertices.Length)
                    {
                        continue;
                    }

                    // Convert COLLADA right-handed CCW triangles to Godot 4 CW front-face winding
                    surfaceIndices.Add(MapVertex(g0, globalToLocal, localToGlobal));
                    surfaceIndices.Add(MapVertex(g2, globalToLocal, localToGlobal));
                    surfaceIndices.Add(MapVertex(g1, globalToLocal, localToGlobal));
                }

                var vCount = localToGlobal.Count;
                if (vCount == 0 || surfaceIndices.Count < 3)
                    continue;

                var positions = new Vector3[vCount];
                var normals = new Vector3[vCount];
                var uvs = new Vector2[vCount];
                var isSkinnedSurface = meshObj.IsSkinned && skeleton is not null && doc.Joints.Count > 0;
                int[]? boneIndices = isSkinnedSurface ? new int[vCount * 4] : null;
                float[]? boneWeights = isSkinnedSurface ? new float[vCount * 4] : null;

                for (var lv = 0; lv < vCount; lv++)
                {
                    var v = meshObj.Vertices[localToGlobal[lv]];
                    positions[lv] = ToGodotVec3(v.Position);
                    var n = ToGodotVec3(v.Normal);
                    normals[lv] = n.LengthSquared() > 1e-6f ? n.Normalized() : Vector3.Up;
                    uvs[lv] = new Vector2(v.Uv.X, v.Uv.Y);

                    if (boneIndices is not null && boneWeights is not null)
                    {
                        var bo = lv * 4;
                        boneIndices[bo] = Math.Clamp(v.Bone0, 0, maxBoneIdx);
                        boneIndices[bo + 1] = Math.Clamp(v.Bone1, 0, maxBoneIdx);
                        boneIndices[bo + 2] = Math.Clamp(v.Bone2, 0, maxBoneIdx);
                        boneIndices[bo + 3] = Math.Clamp(v.Bone3, 0, maxBoneIdx);
                        boneWeights[bo] = v.Weight0;
                        boneWeights[bo + 1] = v.Weight1;
                        boneWeights[bo + 2] = v.Weight2;
                        boneWeights[bo + 3] = v.Weight3;
                    }
                }

                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = positions;
                arrays[(int)Mesh.ArrayType.Normal] = normals;
                arrays[(int)Mesh.ArrayType.TexUV] = uvs;
                arrays[(int)Mesh.ArrayType.Index] = surfaceIndices.ToArray();
                if (boneIndices is not null && boneWeights is not null)
                {
                    arrays[(int)Mesh.ArrayType.Bones] = boneIndices;
                    arrays[(int)Mesh.ArrayType.Weights] = boneWeights;
                }

                Godot.Collections.Array<Godot.Collections.Array>? blendShapeArrays = null;
                if (morphTargets.Count > 0)
                {
                    blendShapeArrays = [];
                    var zeroNormals = new Vector3[vCount];
                    for (var mt = 0; mt < morphTargets.Count; mt++)
                    {
                        var dMap = morphDeltaMaps[mt];
                        var deltas = new Vector3[vCount];
                        for (var lv = 0; lv < vCount; lv++)
                        {
                            if (dMap.TryGetValue(localToGlobal[lv], out var d))
                                deltas[lv] = d;
                        }

                        var bsArr = new Godot.Collections.Array();
                        bsArr.Resize((int)Mesh.ArrayType.Max);
                        bsArr[(int)Mesh.ArrayType.Vertex] = deltas;
                        bsArr[(int)Mesh.ArrayType.Normal] = zeroNormals;
                        blendShapeArrays.Add(bsArr);
                    }
                }

                arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blendShapeArrays);

                ColladaMaterial? matDef = null;
                if (!string.IsNullOrWhiteSpace(surf.MaterialId))
                    doc.Materials.TryGetValue(surf.MaterialId, out matDef);
                if (matDef is null && !string.IsNullOrWhiteSpace(surf.MaterialSymbol))
                    doc.Materials.TryGetValue(surf.MaterialSymbol, out matDef);

                var surfName = matDef?.Name ?? (string.IsNullOrWhiteSpace(surf.MaterialSymbol) ? $"Surface_{sIdx}" : surf.MaterialSymbol);
                arrayMesh.SurfaceSetName(addedSurfaces, surfName);

                var godotMat = BuildMaterial(matDef, baseDir, textureCache, out var usedTex);
                if (usedTex)
                    loadedAnyTexture = true;
                arrayMesh.SurfaceSetMaterial(addedSurfaces, godotMat);
                addedSurfaces++;
            }

            if (addedSurfaces == 0)
                continue;

            var meshInstance = new MeshInstance3D
            {
                Name = SanitizeNodeName(meshObj.Name, $"ColladaMesh_{mIdx}"),
                Mesh = arrayMesh
            };

            if (meshObj.IsSkinned && skeleton is not null && doc.Joints.Count > 0)
            {
                var skin = BuildSkinForMesh(doc, meshObj);
                meshInstance.Skin = skin;
                meshInstance.Skeleton = new NodePath("..");
                skeleton.AddChild(meshInstance);
            }
            else
            {
                meshInstance.Transform = ToGodotTransform(meshObj.WorldTransform);
                rootNode.AddChild(meshInstance);
            }

            var basePartName = string.IsNullOrWhiteSpace(meshObj.Name) ? $"Mesh_{mIdx}" : meshObj.Name.Trim();
            var partName = basePartName;
            var suffix = 2;
            while (!usedPartNames.Add(partName))
                partName = $"{basePartName} #{suffix++}";

            meshParts.Add(new CharacterMeshPartBinding(
                PartName: partName,
                MeshInstance: meshInstance,
                SurfaceIndex: 0,
                IsWholeMeshNode: true));
        }

        return (meshParts, loadedAnyTexture);
    }

    private static Skin BuildSkinForMesh(ColladaDocument doc, ColladaMeshObject meshObj)
    {
        var skin = new Skin();
        for (var i = 0; i < doc.Joints.Count; i++)
        {
            Transform3D ibm;
            if (meshObj.InverseBindMatrices.TryGetValue(i, out var rawIbm))
                ibm = ToGodotTransform(rawIbm);
            else
                ibm = ToGodotTransform(doc.Joints[i].WorldTransform).AffineInverse();

            skin.AddBind(i, ibm);
        }

        return skin;
    }

    private static StandardMaterial3D BuildMaterial(
        ColladaMaterial? mat,
        string baseDir,
        Dictionary<string, (ImageTexture? Tex, bool HasAlpha)> textureCache,
        out bool loadedTexture)
    {
        loadedTexture = false;
        ImageTexture? albedoTex = null;
        var texHasAlpha = false;

        if (!string.IsNullOrWhiteSpace(mat?.DiffuseTexturePath))
        {
            var (tex, hasAlpha) = LoadTextureCached(mat.DiffuseTexturePath, baseDir, textureCache);
            albedoTex = tex;
            texHasAlpha = hasAlpha;
            loadedTexture = tex is not null;
        }

        ImageTexture? normalTex = null;
        if (!string.IsNullOrWhiteSpace(mat?.NormalTexturePath))
        {
            var (tex, _) = LoadTextureCached(mat.NormalTexturePath, baseDir, textureCache);
            normalTex = tex;
        }

        var diffuse = mat?.DiffuseColor ?? System.Numerics.Vector4.One;
        var opacity = mat?.Opacity ?? 1f;
        var albedoColor = albedoTex is not null
            ? new Color(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f))
            : new Color(
                Math.Clamp(diffuse.X, 0f, 1f),
                Math.Clamp(diffuse.Y, 0f, 1f),
                Math.Clamp(diffuse.Z, 0f, 1f),
                Math.Clamp(diffuse.W * opacity, 0f, 1f));

        var shininess = mat?.Shininess ?? 24f;
        var roughness = Math.Clamp(1.0f - MathF.Sqrt(Math.Clamp(shininess, 1f, 256f) / 256f), 0.25f, 0.92f);

        var godotMat = new StandardMaterial3D
        {
            ResourceName = mat?.Name ?? "ColladaMaterial",
            AlbedoColor = albedoColor,
            AlbedoTexture = albedoTex,
            Roughness = roughness,
            Metallic = 0.0f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        if (normalTex is not null)
        {
            godotMat.NormalEnabled = true;
            godotMat.NormalTexture = normalTex;
        }

        if (mat is not null && (mat.EmissionColor.X > 0.02f || mat.EmissionColor.Y > 0.02f || mat.EmissionColor.Z > 0.02f))
        {
            godotMat.EmissionEnabled = true;
            godotMat.Emission = new Color(
                Math.Clamp(mat.EmissionColor.X, 0f, 1f),
                Math.Clamp(mat.EmissionColor.Y, 0f, 1f),
                Math.Clamp(mat.EmissionColor.Z, 0f, 1f));
        }

        if (opacity < 0.99f)
        {
            godotMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
        }
        else if (texHasAlpha || !string.IsNullOrWhiteSpace(mat?.AlphaTexturePath))
        {
            godotMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            godotMat.AlphaScissorThreshold = 0.45f;
        }

        return godotMat;
    }

    private static (ImageTexture? Tex, bool HasAlpha) LoadTextureCached(
        string relativeOrAbsPath,
        string baseDir,
        Dictionary<string, (ImageTexture? Tex, bool HasAlpha)> cache)
    {
        if (cache.TryGetValue(relativeOrAbsPath, out var existing))
            return existing;

        var resolved = ResolveTexturePath(relativeOrAbsPath, baseDir);
        if (resolved is null)
        {
            cache[relativeOrAbsPath] = (null, false);
            return (null, false);
        }

        try
        {
            using var img = Image.LoadFromFile(resolved);
            if (img is null || img.IsEmpty())
            {
                cache[relativeOrAbsPath] = (null, false);
                return (null, false);
            }

            var hasAlpha = img.DetectAlpha() != Image.AlphaMode.None;
            var tex = ImageTexture.CreateFromImage(img);
            var entry = (tex, hasAlpha);
            cache[relativeOrAbsPath] = entry;
            return entry;
        }
        catch (Exception)
        {
            cache[relativeOrAbsPath] = (null, false);
            return (null, false);
        }
    }

    private static string? ResolveTexturePath(string rawPath, string baseDir)
    {
        var normalized = rawPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized) && File.Exists(normalized))
            return normalized;

        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            var direct = Path.Combine(baseDir, normalized);
            if (File.Exists(direct))
                return direct;

            var fileNameOnly = Path.GetFileName(normalized);
            if (!string.IsNullOrWhiteSpace(fileNameOnly))
            {
                var sibling = Path.Combine(baseDir, fileNameOnly);
                if (File.Exists(sibling))
                    return sibling;

                foreach (var sub in new[] { "textures", "Textures", "channels" })
                {
                    var subCandidate = Path.Combine(baseDir, sub, fileNameOnly);
                    if (File.Exists(subCandidate))
                        return subCandidate;
                }
            }
        }

        return null;
    }

    private static string[] BuildUniqueJointNames(IReadOnlyList<ColladaJoint> joints)
    {
        var result = new string[joints.Count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < joints.Count; i++)
        {
            var baseName = string.IsNullOrWhiteSpace(joints[i].Name) ? $"Joint_{i}" : joints[i].Name.Trim();
            var name = baseName;
            var suffix = 2;
            while (!used.Add(name))
                name = $"{baseName}_{suffix++}";
            result[i] = name;
        }

        return result;
    }

    private static int MapVertex(int globalIndex, Dictionary<int, int> globalToLocal, List<int> localToGlobal)
    {
        if (globalToLocal.TryGetValue(globalIndex, out var local))
            return local;

        local = localToGlobal.Count;
        globalToLocal[globalIndex] = local;
        localToGlobal.Add(globalIndex);
        return local;
    }

    private static Vector3 ToGodotVec3(NumVector3 v) => new(v.X, v.Y, v.Z);

    private static Transform3D ToGodotTransform(NumMatrix4x4 m)
    {
        var colX = new Vector3(m.M11, m.M12, m.M13);
        var colY = new Vector3(m.M21, m.M22, m.M23);
        var colZ = new Vector3(m.M31, m.M32, m.M33);
        var origin = new Vector3(m.M41, m.M42, m.M43);
        return new Transform3D(new Basis(colX, colY, colZ), origin);
    }

    private static Transform3D OrthonormalizeRestTransform(Transform3D transform)
    {
        var b = transform.Basis;
        if (MathF.Abs(b.Determinant()) < 1e-6f)
            return new Transform3D(Basis.Identity, transform.Origin);

        return new Transform3D(b.Orthonormalized(), transform.Origin);
    }

    private static string SanitizeNodeName(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var chars = raw.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '.' or ':' or '@' or '/' or '"' or '%' or '\n' or '\r')
                chars[i] = '_';
        }

        var cleaned = new string(chars).Trim();
        return string.IsNullOrEmpty(cleaned) ? fallback : cleaned;
    }
}
