using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;

namespace ModularRender.Core.Export;

/// <summary>
/// Zero-dependency pure-C# **Autodesk FBX 7.4 Binary (version 7400)** scene &amp; animation exporter.
/// Produces binary <c>.fbx</c> files compatible with Blender (<c>io_scene_fbx</c>), Unreal Engine,
/// Unity, and Godot's <c>FbxDocument</c> (<c>ufbx</c>), including skinned character skeletons, baked
/// bone TRS curves, <c>BlendShape</c> morph targets &amp; curves, PBR/Phong materials with embedded PNG
/// textures, animated props/scenery, camera, and directional lights.
/// </summary>
public static class FbxBinarySceneWriter
{
    private const uint FbxVersion = 7400u;
    private const long FbxTicksPerSecond = 46_186_158_000L;

    private static readonly byte[] HeaderMagic =
    [
        (byte)'K', (byte)'a', (byte)'y', (byte)'d', (byte)'a', (byte)'r', (byte)'a', (byte)' ',
        (byte)'F', (byte)'B', (byte)'X', (byte)' ', (byte)'B', (byte)'i', (byte)'n', (byte)'a',
        (byte)'r', (byte)'y', (byte)' ', (byte)' ', 0x00, 0x1A, 0x00
    ];

    private static readonly byte[] FooterId =
    [
        0xFA, 0xBC, 0xAB, 0x09, 0xD0, 0xC8, 0xD4, 0x66,
        0xB1, 0x76, 0xFB, 0x83, 0x1C, 0xF7, 0x26, 0x7E
    ];

    private static readonly byte[] FooterMagic =
    [
        0xF8, 0x5A, 0x8C, 0x6A, 0xDE, 0xF5, 0xD9, 0x7E,
        0xEC, 0xE9, 0x0C, 0xE3, 0x75, 0x8F, 0x29, 0x0B
    ];

    private static readonly byte[] NullRecord = new byte[13];

    public static void WriteToFile(SceneExportDocument document, Scene3DExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        var outPath = settings.OutputPath;
        var outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        var bytes = BuildFbxBytes(document, settings);
        File.WriteAllBytes(outPath, bytes);
    }

    public static byte[] BuildFbxBytes(SceneExportDocument document, Scene3DExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        var rootNodes = BuildSceneTree(document, settings);
        using var ms = new MemoryStream(128 * 1024);
        WriteBinaryDocument(ms, rootNodes);
        return ms.ToArray();
    }

    /// <summary>
    /// Converts a rotation matrix (row-vector <c>v' = v * M</c>) into FBX intrinsic XYZ Euler angles in degrees,
    /// unwrapping continuously against <paramref name="previousDegrees"/> to prevent 360° flips on curves.
    /// </summary>
    public static Vector3 MatrixToFbxEulerDegreesXyz(Matrix4x4 m, Vector3? previousDegrees = null)
    {
        // Row-vector M = Rx(ax) * Ry(ay) * Rz(az):
        // M11 = cy*cz, M12 = cy*sz, M13 = -sy, M23 = sx*cy, M33 = cx*cy.
        var sy = Math.Clamp(-m.M13, -1f, 1f);
        var ay = MathF.Asin(sy);
        var cy = MathF.Cos(ay);

        float ax;
        float az;
        if (MathF.Abs(cy) > 1e-5f)
        {
            ax = MathF.Atan2(m.M23, m.M33);
            az = MathF.Atan2(m.M12, m.M11);
        }
        else
        {
            ax = MathF.Atan2(-m.M32, m.M22);
            az = 0f;
        }

        const float rad2Deg = 180f / MathF.PI;
        var deg = new Vector3(ax * rad2Deg, ay * rad2Deg, az * rad2Deg);
        if (previousDegrees is Vector3 prev)
        {
            deg = new Vector3(
                UnwrapDegrees(deg.X, prev.X),
                UnwrapDegrees(deg.Y, prev.Y),
                UnwrapDegrees(deg.Z, prev.Z));
        }

        return deg;
    }

    public static Vector3 QuaternionToFbxEulerDegreesXyz(Quaternion q, Vector3? previousDegrees = null)
    {
        var norm = q.LengthSquared() > 1e-12f ? Quaternion.Normalize(q) : Quaternion.Identity;
        return MatrixToFbxEulerDegreesXyz(Matrix4x4.CreateFromQuaternion(norm), previousDegrees);
    }

    private static float UnwrapDegrees(float angle, float reference)
    {
        var delta = angle - reference;
        while (delta > 180f)
        {
            angle -= 360f;
            delta -= 360f;
        }

        while (delta < -180f)
        {
            angle += 360f;
            delta += 360f;
        }

        return angle;
    }

    private static List<FbxNode> BuildSceneTree(SceneExportDocument document, Scene3DExportSettings settings)
    {
        var idGen = new FbxIdGenerator();
        var fps = Math.Clamp(document.FramesPerSecond, 1, 240);
        var frameCount = Math.Max(1, document.FrameCount);
        var frameTicks = new long[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            var t = i < document.FrameTimes.Length ? document.FrameTimes[i] - document.StartTimeSeconds : (float)i / fps;
            if (!float.IsFinite(t) || t < 0f)
                t = (float)i / fps;
            frameTicks[i] = (long)Math.Round(t * FbxTicksPerSecond);
        }

        var stopTick = frameTicks.Length > 0 ? frameTicks[^1] : 0L;

        var objectsNode = new FbxNode("Objects", forceContainer: true);
        var connectionsNode = new FbxNode("Connections", forceContainer: true);
        var typeCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        void CountType(string type)
        {
            typeCounts.TryGetValue(type, out var c);
            typeCounts[type] = c + 1;
        }

        void ConnectOO(long childId, long parentId)
        {
            var c = new FbxNode("C");
            c.AddString("OO");
            c.AddLong(childId);
            c.AddLong(parentId);
            connectionsNode.Children.Add(c);
        }

        void ConnectOP(long childId, long parentId, string propertyName)
        {
            var c = new FbxNode("C");
            c.AddString("OP");
            c.AddLong(childId);
            c.AddLong(parentId);
            c.AddString(propertyName);
            connectionsNode.Children.Add(c);
        }

        // AnimationStack & AnimationLayer
        var animStackId = idGen.Next();
        var animLayerId = idGen.Next();
        CountType("AnimationStack");
        CountType("AnimationLayer");
        objectsNode.Children.Add(BuildAnimationStack(animStackId, "SceneAnimation", stopTick));
        objectsNode.Children.Add(BuildAnimationLayer(animLayerId, "BaseLayer"));
        ConnectOO(animLayerId, animStackId);

        // Textures & Materials
        var textureIds = new long[document.Textures.Count];
        for (var i = 0; i < document.Textures.Count; i++)
        {
            var tex = document.Textures[i];
            if (tex.PngBytes.Length == 0)
                continue;

            var videoId = idGen.Next();
            var texId = idGen.Next();
            textureIds[i] = texId;
            CountType("Video");
            CountType("Texture");

            var safeTexName = SanitizeName(tex.Name, $"Texture_{i}");
            var relFileName = $"tex_{i}_{safeTexName}.png";
            objectsNode.Children.Add(BuildVideoNode(videoId, safeTexName, relFileName, settings.EmbedTextures ? tex.PngBytes : null));
            objectsNode.Children.Add(BuildTextureNode(texId, safeTexName, relFileName));
            ConnectOO(videoId, texId);
        }

        var materialIds = new long[document.Materials.Count];
        for (var i = 0; i < document.Materials.Count; i++)
        {
            var mat = document.Materials[i];
            var matId = idGen.Next();
            materialIds[i] = matId;
            CountType("Material");

            var safeMatName = SanitizeName(mat.Name, $"Material_{i}");
            objectsNode.Children.Add(BuildMaterialNode(matId, safeMatName, mat));

            if (mat.AlbedoTextureIndex >= 0 &&
                mat.AlbedoTextureIndex < textureIds.Length &&
                textureIds[mat.AlbedoTextureIndex] != 0)
            {
                ConnectOP(textureIds[mat.AlbedoTextureIndex], matId, "DiffuseColor");
            }
        }

        var bindPoseEntries = new List<(long NodeId, Matrix4x4 GlobalMatrix)>();

        void AddAnimatedTrsCurves(
            long targetModelId,
            ExportTransformSample[] samples,
            Matrix4x4? preMultiplyBasis = null)
        {
            if (samples.Length <= 1)
                return;

            var posX = new float[samples.Length];
            var posY = new float[samples.Length];
            var posZ = new float[samples.Length];
            var rotX = new float[samples.Length];
            var rotY = new float[samples.Length];
            var rotZ = new float[samples.Length];
            var sclX = new float[samples.Length];
            var sclY = new float[samples.Length];
            var sclZ = new float[samples.Length];

            Vector3? prevEuler = null;
            var posVaries = false;
            var rotVaries = false;
            var sclVaries = false;

            for (var f = 0; f < samples.Length; f++)
            {
                var s = samples[f];
                posX[f] = s.Position.X;
                posY[f] = s.Position.Y;
                posZ[f] = s.Position.Z;

                var q = s.Rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(s.Rotation) : Quaternion.Identity;
                var rotMat = Matrix4x4.CreateFromQuaternion(q);
                if (preMultiplyBasis is Matrix4x4 basis)
                    rotMat = basis * rotMat;

                var euler = MatrixToFbxEulerDegreesXyz(rotMat, prevEuler);
                prevEuler = euler;
                rotX[f] = euler.X;
                rotY[f] = euler.Y;
                rotZ[f] = euler.Z;

                sclX[f] = s.Scale.X;
                sclY[f] = s.Scale.Y;
                sclZ[f] = s.Scale.Z;

                if (f > 0)
                {
                    if (MathF.Abs(posX[f] - posX[0]) > 1e-5f || MathF.Abs(posY[f] - posY[0]) > 1e-5f || MathF.Abs(posZ[f] - posZ[0]) > 1e-5f)
                        posVaries = true;
                    if (MathF.Abs(rotX[f] - rotX[0]) > 1e-4f || MathF.Abs(rotY[f] - rotY[0]) > 1e-4f || MathF.Abs(rotZ[f] - rotZ[0]) > 1e-4f)
                        rotVaries = true;
                    if (MathF.Abs(sclX[f] - sclX[0]) > 1e-5f || MathF.Abs(sclY[f] - sclY[0]) > 1e-5f || MathF.Abs(sclZ[f] - sclZ[0]) > 1e-5f)
                        sclVaries = true;
                }
            }

            if (posVaries)
                EmitVector3Curve(targetModelId, "T", "Lcl Translation", posX, posY, posZ);
            if (rotVaries)
                EmitVector3Curve(targetModelId, "R", "Lcl Rotation", rotX, rotY, rotZ);
            if (sclVaries)
                EmitVector3Curve(targetModelId, "S", "Lcl Scaling", sclX, sclY, sclZ);
        }

        void EmitVector3Curve(long targetId, string curveNodeName, string targetProperty, float[] xVals, float[] yVals, float[] zVals)
        {
            var cnId = idGen.Next();
            var cxId = idGen.Next();
            var cyId = idGen.Next();
            var czId = idGen.Next();

            CountType("AnimationCurveNode");
            CountType("AnimationCurve");
            CountType("AnimationCurve");
            CountType("AnimationCurve");

            objectsNode.Children.Add(BuildAnimationCurveNode3(cnId, curveNodeName, xVals[0], yVals[0], zVals[0]));
            objectsNode.Children.Add(BuildAnimationCurve(cxId, frameTicks, xVals));
            objectsNode.Children.Add(BuildAnimationCurve(cyId, frameTicks, yVals));
            objectsNode.Children.Add(BuildAnimationCurve(czId, frameTicks, zVals));

            ConnectOO(cnId, animLayerId);
            ConnectOP(cnId, targetId, targetProperty);
            ConnectOP(cxId, cnId, "d|X");
            ConnectOP(cyId, cnId, "d|Y");
            ConnectOP(czId, cnId, "d|Z");
        }

        void EmitScalarCurve(long targetId, string curveNodeName, string targetProperty, string channelKey, float[] vals)
        {
            if (vals.Length <= 1)
                return;

            var first = vals[0];
            var varies = false;
            for (var i = 1; i < vals.Length; i++)
            {
                if (MathF.Abs(vals[i] - first) > 1e-4f)
                {
                    varies = true;
                    break;
                }
            }

            if (!varies && MathF.Abs(first) < 1e-4f)
                return;

            var cnId = idGen.Next();
            var cId = idGen.Next();
            CountType("AnimationCurveNode");
            CountType("AnimationCurve");

            objectsNode.Children.Add(BuildAnimationCurveNodeScalar(cnId, curveNodeName, channelKey, first));
            objectsNode.Children.Add(BuildAnimationCurve(cId, frameTicks, vals));

            ConnectOO(cnId, animLayerId);
            ConnectOP(cnId, targetId, targetProperty);
            ConnectOP(cId, cnId, $"d|{channelKey}");
        }

        // Helper to emit a mesh model + geometry + materials
        long EmitMeshModel(
            ExportMeshAsset mesh,
            string meshName,
            long parentModelId,
            out long geometryId)
        {
            var modelId = idGen.Next();
            geometryId = idGen.Next();
            CountType("Model");
            CountType("Geometry");

            var euler = QuaternionToFbxEulerDegreesXyz(mesh.LocalTransform.Rotation);
            objectsNode.Children.Add(BuildModelNode(modelId, meshName, "Mesh", mesh.LocalTransform.Position, euler, mesh.LocalTransform.Scale));
            objectsNode.Children.Add(BuildGeometryNode(geometryId, meshName, mesh));

            ConnectOO(modelId, parentModelId);
            ConnectOO(geometryId, modelId);

            // Connect materials in submesh order (matching LayerElementMaterial indices).
            foreach (var sm in mesh.SubMeshes)
            {
                if (sm.MaterialIndex >= 0 && sm.MaterialIndex < materialIds.Length && materialIds[sm.MaterialIndex] != 0)
                    ConnectOO(materialIds[sm.MaterialIndex], modelId);
            }

            return modelId;
        }

        // 1. Characters
        if (settings.IncludeCharacters)
        {
            for (var cIdx = 0; cIdx < document.Characters.Count; cIdx++)
            {
                var character = document.Characters[cIdx];
                var charName = SanitizeName(character.Name, $"Character_{cIdx}");
                var charRootId = idGen.Next();
                CountType("Model");

                var rootFirst = character.RootTransforms.Length > 0 ? character.RootTransforms[0] : ExportTransformSample.Identity;
                var rootFirstEuler = QuaternionToFbxEulerDegreesXyz(rootFirst.Rotation);
                objectsNode.Children.Add(BuildModelNode(charRootId, charName, "Null", rootFirst.Position, rootFirstEuler, rootFirst.Scale));
                ConnectOO(charRootId, 0);
                AddAnimatedTrsCurves(charRootId, character.RootTransforms);

                // Skeleton root null (preserving Skeleton3D local transform)
                var skel = character.Skeleton;
                var skelRootId = idGen.Next();
                CountType("Model");
                var skelEuler = QuaternionToFbxEulerDegreesXyz(skel.LocalTransform.Rotation);
                objectsNode.Children.Add(BuildModelNode(skelRootId, $"{charName}_Skeleton", "Null", skel.LocalTransform.Position, skelEuler, skel.LocalTransform.Scale));
                ConnectOO(skelRootId, charRootId);

                var charBindWorld = rootFirst.ToRowMajorMatrix();
                var skelBindWorld = skel.LocalTransform.ToRowMajorMatrix() * charBindWorld;

                // Bones (LimbNode)
                var boneCount = skel.Bones.Count;
                var boneModelIds = new long[boneCount];
                var boneBindWorldMatrices = new Matrix4x4[boneCount];
                for (var b = 0; b < boneCount; b++)
                {
                    var bone = skel.Bones[b];
                    var boneId = idGen.Next();
                    var attrId = idGen.Next();
                    boneModelIds[b] = boneId;
                    CountType("Model");
                    CountType("NodeAttribute");

                    var boneName = SanitizeName(bone.Name, $"Bone_{b}");
                    var restEuler = QuaternionToFbxEulerDegreesXyz(bone.RestLocalTransform.Rotation);
                    objectsNode.Children.Add(BuildModelNode(boneId, boneName, "LimbNode", bone.RestLocalTransform.Position, restEuler, bone.RestLocalTransform.Scale));
                    objectsNode.Children.Add(BuildLimbNodeAttribute(attrId, boneName));
                    ConnectOO(attrId, boneId);

                    boneBindWorldMatrices[b] = bone.BindSkeletonMatrix * skelBindWorld;
                    bindPoseEntries.Add((boneId, boneBindWorldMatrices[b]));
                }

                // Parent bone hierarchy connections
                for (var b = 0; b < boneCount; b++)
                {
                    var parentIdx = skel.Bones[b].ParentIndex;
                    var parentId = (parentIdx >= 0 && parentIdx < boneCount && parentIdx != b)
                        ? boneModelIds[parentIdx]
                        : skelRootId;
                    ConnectOO(boneModelIds[b], parentId);
                }

                // Per-bone baked TRS animation curves
                if (skel.FrameBonePoses.Count > 1 && boneCount > 0)
                {
                    var boneSamples = new ExportTransformSample[skel.FrameBonePoses.Count];
                    for (var b = 0; b < boneCount; b++)
                    {
                        for (var f = 0; f < skel.FrameBonePoses.Count; f++)
                        {
                            var frameArr = skel.FrameBonePoses[f];
                            boneSamples[f] = b < frameArr.Length ? frameArr[b] : skel.Bones[b].RestLocalTransform;
                        }
                        AddAnimatedTrsCurves(boneModelIds[b], boneSamples);
                    }
                }

                // Character Meshes + Skin Clusters + BlendShapes
                for (var mIdx = 0; mIdx < character.Meshes.Count; mIdx++)
                {
                    var mesh = character.Meshes[mIdx];
                    var meshName = SanitizeName(mesh.Name, $"{charName}_Mesh_{mIdx}");
                    var meshModelId = EmitMeshModel(mesh, meshName, charRootId, out var geomId);
                    var meshBindWorld = mesh.LocalTransform.ToRowMajorMatrix() * charBindWorld;
                    bindPoseEntries.Add((meshModelId, meshBindWorld));

                    // Skin Deformer + Per-Bone Clusters
                    if (mesh.SkinBinding is not null && boneCount > 0)
                    {
                        var perBoneVerts = new List<int>[boneCount];
                        var perBoneWeights = new List<double>[boneCount];
                        var vertCount = mesh.Positions.Length;
                        var bIndices = mesh.SkinBinding.BoneIndices4;
                        var bWeights = mesh.SkinBinding.BoneWeights4;

                        for (var v = 0; v < vertCount; v++)
                        {
                            var baseOff = v * 4;
                            if (baseOff + 3 >= bIndices.Length || baseOff + 3 >= bWeights.Length)
                                break;

                            for (var k = 0; k < 4; k++)
                            {
                                var bi = bIndices[baseOff + k];
                                var bw = bWeights[baseOff + k];
                                if (bi < 0 || bi >= boneCount || bw <= 1e-6f)
                                    continue;

                                perBoneVerts[bi] ??= [];
                                perBoneWeights[bi] ??= [];
                                perBoneVerts[bi].Add(v);
                                perBoneWeights[bi].Add(bw);
                            }
                        }

                        var skinId = idGen.Next();
                        CountType("Deformer");
                        objectsNode.Children.Add(BuildSkinDeformerNode(skinId, $"{meshName}_Skin"));
                        ConnectOO(skinId, geomId);

                        for (var b = 0; b < boneCount; b++)
                        {
                            if (perBoneVerts[b] is null || perBoneVerts[b].Count == 0)
                                continue;

                            var clusterId = idGen.Next();
                            CountType("Deformer");
                            objectsNode.Children.Add(BuildClusterDeformerNode(
                                clusterId,
                                $"{meshName}_Cluster_{b}",
                                perBoneVerts[b].ToArray(),
                                perBoneWeights[b].ToArray(),
                                meshBindWorld,
                                boneBindWorldMatrices[b]));
                            ConnectOO(clusterId, skinId);
                            ConnectOO(boneModelIds[b], clusterId);
                        }
                    }

                    // BlendShapes (Deformer BlendShape -> BlendShapeChannel -> Geometry Shape)
                    if (settings.IncludeBlendShapes && mesh.BlendShapes.Count > 0)
                    {
                        var bsDeformerId = idGen.Next();
                        CountType("Deformer");
                        objectsNode.Children.Add(BuildBlendShapeDeformerNode(bsDeformerId, $"{meshName}_BlendShapes"));
                        ConnectOO(bsDeformerId, geomId);

                        for (var bsIdx = 0; bsIdx < mesh.BlendShapes.Count; bsIdx++)
                        {
                            var bs = mesh.BlendShapes[bsIdx];
                            var bsName = SanitizeName(bs.Name, $"BlendShape_{bsIdx}");
                            var channelId = idGen.Next();
                            var shapeGeomId = idGen.Next();
                            CountType("Deformer");
                            CountType("Geometry");

                            var initialPct = bs.FrameWeights.Length > 0 ? bs.FrameWeights[0] * 100f : 0f;
                            objectsNode.Children.Add(BuildBlendShapeChannelNode(channelId, bsName, initialPct));
                            objectsNode.Children.Add(BuildShapeGeometryNode(shapeGeomId, bsName, bs));

                            ConnectOO(channelId, bsDeformerId);
                            ConnectOO(shapeGeomId, channelId);

                            if (bs.FrameWeights.Length > 1)
                            {
                                var pctCurve = new float[bs.FrameWeights.Length];
                                for (var f = 0; f < bs.FrameWeights.Length; f++)
                                    pctCurve[f] = bs.FrameWeights[f] * 100f;
                                EmitScalarCurve(channelId, "DeformPercent", "DeformPercent", "DeformPercent", pctCurve);
                            }
                        }
                    }
                }
            }
        }

        // 2. Props, Scenery & Reference Floor
        foreach (var obj in document.Objects)
        {
            var include = obj.Kind switch
            {
                ExportObjectKind.Prop => settings.IncludeProps,
                ExportObjectKind.Scenery => settings.IncludeScenery,
                ExportObjectKind.ReferenceFloor => settings.IncludeReferenceFloor,
                _ => false
            };
            if (!include)
                continue;

            var objName = SanitizeName(obj.Name, obj.Id);
            var objRootId = idGen.Next();
            CountType("Model");

            var firstT = obj.FrameTransforms.Length > 0 ? obj.FrameTransforms[0] : ExportTransformSample.Identity;
            var firstEuler = QuaternionToFbxEulerDegreesXyz(firstT.Rotation);
            objectsNode.Children.Add(BuildModelNode(objRootId, objName, "Null", firstT.Position, firstEuler, firstT.Scale));
            ConnectOO(objRootId, 0);
            AddAnimatedTrsCurves(objRootId, obj.FrameTransforms);

            for (var mIdx = 0; mIdx < obj.Meshes.Count; mIdx++)
            {
                var mesh = obj.Meshes[mIdx];
                var meshName = SanitizeName(mesh.Name, $"{objName}_Mesh_{mIdx}");
                EmitMeshModel(mesh, meshName, objRootId, out _);
            }
        }

        // 3. Camera (FBX camera forward is +X; pre-multiply by Ry(+90°) so FBX +X aligns with Godot -Z)
        if (settings.IncludeCamera && document.Camera is not null && document.Camera.Frames.Length > 0)
        {
            var cam = document.Camera;
            var camName = SanitizeName(cam.Name, "MainCamera");
            var camModelId = idGen.Next();
            var camAttrId = idGen.Next();
            CountType("Model");
            CountType("NodeAttribute");

            var camBasisAlign = Matrix4x4.CreateRotationY(MathF.PI * 0.5f);
            var firstCam = cam.Frames[0];
            var firstRotMat = camBasisAlign * Matrix4x4.CreateFromQuaternion(NormalizeOrIdentity(firstCam.Rotation));
            var firstEuler = MatrixToFbxEulerDegreesXyz(firstRotMat);

            objectsNode.Children.Add(BuildModelNode(camModelId, camName, "Camera", firstCam.Position, firstEuler, Vector3.One));
            objectsNode.Children.Add(BuildCameraAttributeNode(camAttrId, camName, firstCam));
            ConnectOO(camAttrId, camModelId);
            ConnectOO(camModelId, 0);

            var camSamples = new ExportTransformSample[cam.Frames.Length];
            for (var i = 0; i < cam.Frames.Length; i++)
                camSamples[i] = new ExportTransformSample(cam.Frames[i].Position, cam.Frames[i].Rotation, Vector3.One);
            AddAnimatedTrsCurves(camModelId, camSamples, camBasisAlign);
        }

        // 4. Lights (FBX directional light beam is -Y; pre-multiply by Rx(+90°) so FBX -Y aligns with Godot -Z)
        if (settings.IncludeLights)
        {
            var lightBasisAlign = Matrix4x4.CreateRotationX(MathF.PI * 0.5f);
            foreach (var light in document.Lights)
            {
                if (light.Frames.Length == 0)
                    continue;

                var lightName = SanitizeName(light.Name, "DirectionalLight");
                var lightModelId = idGen.Next();
                var lightAttrId = idGen.Next();
                CountType("Model");
                CountType("NodeAttribute");

                var firstLight = light.Frames[0];
                var firstRotMat = lightBasisAlign * Matrix4x4.CreateFromQuaternion(NormalizeOrIdentity(firstLight.Rotation));
                var firstEuler = MatrixToFbxEulerDegreesXyz(firstRotMat);

                objectsNode.Children.Add(BuildModelNode(lightModelId, lightName, "Light", firstLight.Position, firstEuler, Vector3.One));
                objectsNode.Children.Add(BuildLightAttributeNode(lightAttrId, lightName, firstLight, light.CastsShadows));
                ConnectOO(lightAttrId, lightModelId);
                ConnectOO(lightModelId, 0);

                var lightSamples = new ExportTransformSample[light.Frames.Length];
                for (var i = 0; i < light.Frames.Length; i++)
                    lightSamples[i] = new ExportTransformSample(light.Frames[i].Position, light.Frames[i].Rotation, Vector3.One);
                AddAnimatedTrsCurves(lightModelId, lightSamples, lightBasisAlign);
            }
        }

        // BindPose node
        if (bindPoseEntries.Count > 0)
        {
            var poseId = idGen.Next();
            CountType("Pose");
            objectsNode.Children.Add(BuildBindPoseNode(poseId, "BindPose", bindPoseEntries));
        }

        return
        [
            BuildHeaderExtension(),
            BuildGlobalSettings(fps, stopTick),
            BuildDocuments(idGen.Next(), document.SceneName),
            new FbxNode("References", forceContainer: true),
            BuildDefinitions(typeCounts),
            objectsNode,
            connectionsNode,
            BuildTakes("SceneAnimation", stopTick)
        ];
    }

    private static FbxNode BuildHeaderExtension()
    {
        var ext = new FbxNode("FBXHeaderExtension", forceContainer: true);
        ext.AddChildInt("FBXHeaderVersion", 1003);
        ext.AddChildInt("FBXVersion", (int)FbxVersion);
        ext.AddChildInt("EncryptionType", 0);
        ext.AddChildString("Creator", "Modular Render FBX 7.4 Binary Exporter");
        return ext;
    }

    private static FbxNode BuildGlobalSettings(int fps, long stopTick)
    {
        var gs = new FbxNode("GlobalSettings", forceContainer: true);
        gs.AddChildInt("Version", 1000);
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropInt("UpAxis", "int", "Integer", 1));
        props.Children.Add(MakePropInt("UpAxisSign", "int", "Integer", 1));
        props.Children.Add(MakePropInt("FrontAxis", "int", "Integer", 2));
        props.Children.Add(MakePropInt("FrontAxisSign", "int", "Integer", 1));
        props.Children.Add(MakePropInt("CoordAxis", "int", "Integer", 0));
        props.Children.Add(MakePropInt("CoordAxisSign", "int", "Integer", 1));
        props.Children.Add(MakePropInt("OriginalUpAxis", "int", "Integer", 1));
        props.Children.Add(MakePropInt("OriginalUpAxisSign", "int", "Integer", 1));
        // 1 FBX unit = 100 cm = 1.0 meter
        props.Children.Add(MakePropDouble("UnitScaleFactor", "double", "Number", 100.0));
        props.Children.Add(MakePropDouble("OriginalUnitScaleFactor", "double", "Number", 100.0));
        props.Children.Add(MakePropInt("TimeMode", "enum", "", 14)); // CustomFrameRate
        props.Children.Add(MakePropDouble("CustomFrameRate", "double", "Number", fps));
        props.Children.Add(MakePropLong("TimeSpanStart", "KTime", "Time", 0L));
        props.Children.Add(MakePropLong("TimeSpanStop", "KTime", "Time", stopTick));
        gs.Children.Add(props);
        return gs;
    }

    private static FbxNode BuildDocuments(long docId, string sceneName)
    {
        var docs = new FbxNode("Documents", forceContainer: true);
        docs.AddChildInt("Count", 1);
        var doc = new FbxNode("Document", forceContainer: true);
        doc.AddLong(docId);
        doc.AddString(sceneName);
        doc.AddString("Scene");
        doc.AddChildLong("RootNode", 0L);
        docs.Children.Add(doc);
        return docs;
    }

    private static FbxNode BuildDefinitions(Dictionary<string, int> typeCounts)
    {
        var defs = new FbxNode("Definitions", forceContainer: true);
        defs.AddChildInt("Version", 100);
        var total = 1 + typeCounts.Values.Sum();
        defs.AddChildInt("Count", total);

        var gsType = new FbxNode("ObjectType", forceContainer: true);
        gsType.AddString("GlobalSettings");
        gsType.AddChildInt("Count", 1);
        defs.Children.Add(gsType);

        foreach (var (typeName, count) in typeCounts)
        {
            var ot = new FbxNode("ObjectType", forceContainer: true);
            ot.AddString(typeName);
            ot.AddChildInt("Count", count);
            defs.Children.Add(ot);
        }

        return defs;
    }

    private static FbxNode BuildTakes(string takeName, long stopTick)
    {
        var takes = new FbxNode("Takes", forceContainer: true);
        takes.AddChildString("Current", takeName);
        var take = new FbxNode("Take", forceContainer: true);
        take.AddString(takeName);
        take.AddChildString("FileName", $"{takeName}.tak");
        var localTime = new FbxNode("LocalTime");
        localTime.AddLong(0L);
        localTime.AddLong(stopTick);
        take.Children.Add(localTime);
        var refTime = new FbxNode("ReferenceTime");
        refTime.AddLong(0L);
        refTime.AddLong(stopTick);
        take.Children.Add(refTime);
        takes.Children.Add(take);
        return takes;
    }

    private static FbxNode BuildModelNode(long id, string name, string subClass, Vector3 pos, Vector3 eulerDeg, Vector3 scale)
    {
        var node = new FbxNode("Model", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Model"));
        node.AddString(subClass);
        node.AddChildInt("Version", 232);

        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropInt("RotationOrder", "enum", "", 0)); // XYZ
        props.Children.Add(MakePropBool("RotationActive", "bool", "", true));
        props.Children.Add(MakePropInt("InheritType", "enum", "", 1)); // RrSs
        props.Children.Add(MakePropVec3("Lcl Translation", "Lcl Translation", "", pos.X, pos.Y, pos.Z));
        props.Children.Add(MakePropVec3("Lcl Rotation", "Lcl Rotation", "", eulerDeg.X, eulerDeg.Y, eulerDeg.Z));
        props.Children.Add(MakePropVec3("Lcl Scaling", "Lcl Scaling", "", scale.X, scale.Y, scale.Z));
        node.Children.Add(props);

        node.AddChildBool("Shading", true);
        node.AddChildString("Culling", "CullingOff");
        return node;
    }

    private static FbxNode BuildLimbNodeAttribute(long id, string name)
    {
        var node = new FbxNode("NodeAttribute", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "NodeAttribute"));
        node.AddString("LimbNode");
        node.AddChildString("TypeFlags", "Skeleton");
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropDouble("Size", "double", "Number", 0.05));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildCameraAttributeNode(long id, string name, ExportCameraFrameSample cam)
    {
        var node = new FbxNode("NodeAttribute", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "NodeAttribute"));
        node.AddString("Camera");
        node.AddChildString("TypeFlags", "Camera");
        node.AddChildInt("GeometryVersion", 124);

        var vFov = Math.Clamp(cam.VerticalFovDegrees, 5f, 150f);
        var halfRad = vFov * (MathF.PI / 360f);
        var focalLengthMm = 24.0 / (2.0 * Math.Tan(halfRad));
        var hFov = 2.0 * Math.Atan(Math.Tan(halfRad) * (16.0 / 9.0)) * (180.0 / Math.PI);

        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropDouble("FieldOfView", "FieldOfView", "", vFov));
        props.Children.Add(MakePropDouble("FieldOfViewX", "FieldOfViewX", "", hFov));
        props.Children.Add(MakePropDouble("FieldOfViewY", "FieldOfViewY", "", vFov));
        props.Children.Add(MakePropDouble("FocalLength", "Number", "", focalLengthMm));
        props.Children.Add(MakePropDouble("FilmWidth", "double", "Number", 36.0 / 25.4));
        props.Children.Add(MakePropDouble("FilmHeight", "double", "Number", 24.0 / 25.4));
        props.Children.Add(MakePropDouble("NearPlane", "double", "Number", MathF.Max(0.01f, cam.NearClip)));
        props.Children.Add(MakePropDouble("FarPlane", "double", "Number", MathF.Max(1f, cam.FarClip)));
        props.Children.Add(MakePropDouble("FocusDistance", "double", "Number", MathF.Max(0.1f, cam.FocusDistance)));
        props.Children.Add(MakePropBool("UseDepthOfField", "bool", "", cam.DepthOfFieldEnabled));
        props.Children.Add(MakePropInt("ApertureMode", "enum", "", 2)); // FocalLength / Vertical FOV
        node.Children.Add(props);

        var pos = new FbxNode("Position");
        pos.AddDouble(0); pos.AddDouble(0); pos.AddDouble(0);
        node.Children.Add(pos);
        var up = new FbxNode("Up");
        up.AddDouble(0); up.AddDouble(1); up.AddDouble(0);
        node.Children.Add(up);
        var lookAt = new FbxNode("LookAt");
        lookAt.AddDouble(1); lookAt.AddDouble(0); lookAt.AddDouble(0);
        node.Children.Add(lookAt);
        return node;
    }

    private static FbxNode BuildLightAttributeNode(long id, string name, ExportLightFrameSample light, bool castsShadows)
    {
        var node = new FbxNode("NodeAttribute", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "NodeAttribute"));
        node.AddString("Light");
        node.AddChildString("TypeFlags", "Light");
        node.AddChildInt("GeometryVersion", 124);

        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropInt("LightType", "enum", "", 1)); // Directional
        props.Children.Add(MakePropVec3("Color", "Color", "", light.Color.R, light.Color.G, light.Color.B));
        props.Children.Add(MakePropDouble("Intensity", "Number", "", MathF.Max(0f, light.Energy) * 100.0));
        props.Children.Add(MakePropBool("CastShadows", "bool", "", castsShadows));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildGeometryNode(long id, string name, ExportMeshAsset mesh)
    {
        var node = new FbxNode("Geometry", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Geometry"));
        node.AddString("Mesh");
        node.AddChildInt("GeometryVersion", 124);

        // Vertices (double[] xyz)
        var verts = new double[mesh.Positions.Length * 3];
        for (var i = 0; i < mesh.Positions.Length; i++)
        {
            var p = mesh.Positions[i];
            verts[i * 3] = p.X;
            verts[i * 3 + 1] = p.Y;
            verts[i * 3 + 2] = p.Z;
        }
        var vertsNode = new FbxNode("Vertices");
        vertsNode.AddDoubleArray(verts);
        node.Children.Add(vertsNode);

        // PolygonVertexIndex (triangles, bitwise-negate 3rd index of each tri)
        var totalTris = 0;
        foreach (var sm in mesh.SubMeshes)
            totalTris += sm.TriangleIndices.Length / 3;

        var polyIndices = new int[totalTris * 3];
        var polyMaterials = new int[totalTris];
        var triCursor = 0;
        for (var s = 0; s < mesh.SubMeshes.Count; s++)
        {
            var sm = mesh.SubMeshes[s];
            var smTris = sm.TriangleIndices.Length / 3;
            for (var t = 0; t < smTris; t++)
            {
                var i0 = sm.TriangleIndices[t * 3];
                var i1 = sm.TriangleIndices[t * 3 + 1];
                var i2 = sm.TriangleIndices[t * 3 + 2];
                polyIndices[triCursor * 3] = i0;
                polyIndices[triCursor * 3 + 1] = i1;
                polyIndices[triCursor * 3 + 2] = ~i2; // FBX negative end-of-polygon marker
                polyMaterials[triCursor] = s;
                triCursor++;
            }
        }

        var polyNode = new FbxNode("PolygonVertexIndex");
        polyNode.AddIntArray(polyIndices);
        node.Children.Add(polyNode);

        // LayerElementNormal (ByPolygonVertex, Direct)
        var hasNormals = mesh.Normals.Length == mesh.Positions.Length && mesh.Normals.Length > 0;
        if (hasNormals)
        {
            var normalDoubles = new double[totalTris * 3 * 3];
            var k = 0;
            foreach (var sm in mesh.SubMeshes)
            {
                var triLen = (sm.TriangleIndices.Length / 3) * 3;
                for (var idx = 0; idx < triLen; idx++)
                {
                    var vi = sm.TriangleIndices[idx];
                    var n = vi >= 0 && vi < mesh.Normals.Length ? mesh.Normals[vi] : Vector3.UnitY;
                    normalDoubles[k++] = n.X;
                    normalDoubles[k++] = n.Y;
                    normalDoubles[k++] = n.Z;
                }
            }

            var len = new FbxNode("LayerElementNormal", forceContainer: true);
            len.AddInt(0);
            len.AddChildInt("Version", 101);
            len.AddChildString("Name", "");
            len.AddChildString("MappingInformationType", "ByPolygonVertex");
            len.AddChildString("ReferenceInformationType", "Direct");
            var nArr = new FbxNode("Normals");
            nArr.AddDoubleArray(normalDoubles);
            len.Children.Add(nArr);
            node.Children.Add(len);
        }

        // LayerElementUV (ByPolygonVertex, IndexToDirect with V flipped for FBX bottom-left origin)
        var hasUvs = mesh.Uvs.Length == mesh.Positions.Length && mesh.Uvs.Length > 0;
        if (hasUvs)
        {
            var uvDoubles = new double[mesh.Uvs.Length * 2];
            for (var i = 0; i < mesh.Uvs.Length; i++)
            {
                uvDoubles[i * 2] = mesh.Uvs[i].X;
                uvDoubles[i * 2 + 1] = 1.0 - mesh.Uvs[i].Y;
            }

            var uvIdx = new int[totalTris * 3];
            var k = 0;
            foreach (var sm in mesh.SubMeshes)
            {
                var triLen = (sm.TriangleIndices.Length / 3) * 3;
                for (var idx = 0; idx < triLen; idx++)
                    uvIdx[k++] = sm.TriangleIndices[idx];
            }

            var leu = new FbxNode("LayerElementUV", forceContainer: true);
            leu.AddInt(0);
            leu.AddChildInt("Version", 101);
            leu.AddChildString("Name", "UVMap");
            leu.AddChildString("MappingInformationType", "ByPolygonVertex");
            leu.AddChildString("ReferenceInformationType", "IndexToDirect");
            var uvArr = new FbxNode("UV");
            uvArr.AddDoubleArray(uvDoubles);
            leu.Children.Add(uvArr);
            var uvIdxNode = new FbxNode("UVIndex");
            uvIdxNode.AddIntArray(uvIdx);
            leu.Children.Add(uvIdxNode);
            node.Children.Add(leu);
        }

        // LayerElementMaterial
        var lem = new FbxNode("LayerElementMaterial", forceContainer: true);
        lem.AddInt(0);
        lem.AddChildInt("Version", 101);
        lem.AddChildString("Name", "");
        if (mesh.SubMeshes.Count <= 1)
        {
            lem.AddChildString("MappingInformationType", "AllSame");
            lem.AddChildString("ReferenceInformationType", "IndexToDirect");
            var matArr = new FbxNode("Materials");
            matArr.AddIntArray([0]);
            lem.Children.Add(matArr);
        }
        else
        {
            lem.AddChildString("MappingInformationType", "ByPolygon");
            lem.AddChildString("ReferenceInformationType", "IndexToDirect");
            var matArr = new FbxNode("Materials");
            matArr.AddIntArray(polyMaterials);
            lem.Children.Add(matArr);
        }
        node.Children.Add(lem);

        // Layer 0 linking elements
        var layer = new FbxNode("Layer", forceContainer: true);
        layer.AddInt(0);
        layer.AddChildInt("Version", 100);
        if (hasNormals)
            layer.Children.Add(BuildLayerElementRef("LayerElementNormal", 0));
        if (hasUvs)
            layer.Children.Add(BuildLayerElementRef("LayerElementUV", 0));
        layer.Children.Add(BuildLayerElementRef("LayerElementMaterial", 0));
        node.Children.Add(layer);

        return node;
    }

    private static FbxNode BuildLayerElementRef(string type, int typedIndex)
    {
        var le = new FbxNode("LayerElement", forceContainer: true);
        le.AddChildString("Type", type);
        le.AddChildInt("TypedIndex", typedIndex);
        return le;
    }

    private static FbxNode BuildSkinDeformerNode(long id, string name)
    {
        var node = new FbxNode("Deformer", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Deformer"));
        node.AddString("Skin");
        node.AddChildInt("Version", 101);
        node.AddChildDouble("Link_DeformAcuracy", 50.0);
        return node;
    }

    private static FbxNode BuildClusterDeformerNode(
        long id,
        string name,
        int[] indices,
        double[] weights,
        Matrix4x4 meshBindWorld,
        Matrix4x4 boneBindWorld)
    {
        var node = new FbxNode("Deformer", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "SubDeformer"));
        node.AddString("Cluster");
        node.AddChildInt("Version", 100);
        node.AddChildString("UserData", "");

        var idxNode = new FbxNode("Indexes");
        idxNode.AddIntArray(indices);
        node.Children.Add(idxNode);

        var wNode = new FbxNode("Weights");
        wNode.AddDoubleArray(weights);
        node.Children.Add(wNode);

        var tNode = new FbxNode("Transform");
        tNode.AddDoubleArray(MatrixToFbxDoubles(meshBindWorld));
        node.Children.Add(tNode);

        var tlNode = new FbxNode("TransformLink");
        tlNode.AddDoubleArray(MatrixToFbxDoubles(boneBindWorld));
        node.Children.Add(tlNode);

        return node;
    }

    private static FbxNode BuildBlendShapeDeformerNode(long id, string name)
    {
        var node = new FbxNode("Deformer", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Deformer"));
        node.AddString("BlendShape");
        node.AddChildInt("Version", 100);
        return node;
    }

    private static FbxNode BuildBlendShapeChannelNode(long id, string name, float initialDeformPercent)
    {
        var node = new FbxNode("Deformer", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "SubDeformer"));
        node.AddString("BlendShapeChannel");
        node.AddChildInt("Version", 100);
        node.AddChildDouble("DeformPercent", initialDeformPercent);
        var fw = new FbxNode("FullWeights");
        fw.AddDoubleArray([100.0]);
        node.Children.Add(fw);
        return node;
    }

    private static FbxNode BuildShapeGeometryNode(long id, string name, ExportBlendShapeTarget target)
    {
        var node = new FbxNode("Geometry", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Geometry"));
        node.AddString("Shape");
        node.AddChildInt("Version", 100);

        var sparseIdx = new List<int>();
        var sparseVerts = new List<double>();
        var sparseNormals = new List<double>();
        var hasNormals = target.DeltaNormals is not null && target.DeltaNormals.Length == target.DeltaPositions.Length;

        for (var i = 0; i < target.DeltaPositions.Length; i++)
        {
            var dp = target.DeltaPositions[i];
            if (dp.LengthSquared() <= 1e-10f)
                continue;
            sparseIdx.Add(i);
            sparseVerts.Add(dp.X);
            sparseVerts.Add(dp.Y);
            sparseVerts.Add(dp.Z);
            if (hasNormals)
            {
                var dn = target.DeltaNormals![i];
                sparseNormals.Add(dn.X);
                sparseNormals.Add(dn.Y);
                sparseNormals.Add(dn.Z);
            }
        }

        var idxNode = new FbxNode("Indexes");
        idxNode.AddIntArray(sparseIdx.ToArray());
        node.Children.Add(idxNode);

        var vNode = new FbxNode("Vertices");
        vNode.AddDoubleArray(sparseVerts.ToArray());
        node.Children.Add(vNode);

        if (hasNormals && sparseNormals.Count > 0)
        {
            var nNode = new FbxNode("Normals");
            nNode.AddDoubleArray(sparseNormals.ToArray());
            node.Children.Add(nNode);
        }

        return node;
    }

    private static FbxNode BuildMaterialNode(long id, string name, ExportMaterialAsset mat)
    {
        var node = new FbxNode("Material", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Material"));
        node.AddString("");
        node.AddChildInt("Version", 102);
        node.AddChildString("ShadingModel", "phong");
        node.AddChildInt("MultiLayer", 0);

        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropVec3("DiffuseColor", "Color", "", mat.BaseColor.R, mat.BaseColor.G, mat.BaseColor.B));
        props.Children.Add(MakePropDouble("DiffuseFactor", "Number", "", 1.0));
        props.Children.Add(MakePropVec3("EmissiveColor", "Color", "", mat.EmissiveColor.R, mat.EmissiveColor.G, mat.EmissiveColor.B));
        props.Children.Add(MakePropDouble("EmissiveFactor", "Number", "", Math.Max(0f, mat.EmissiveStrength)));
        props.Children.Add(MakePropDouble("Shininess", "Number", "", Math.Clamp(1.0 - mat.Roughness, 0.02, 1.0) * 64.0));
        props.Children.Add(MakePropDouble("ReflectionFactor", "Number", "", Math.Clamp(mat.Metallic, 0f, 1f)));
        var transparency = mat.AlphaMode == ExportAlphaMode.Blend ? Math.Clamp(1f - mat.Opacity, 0f, 1f) : 0f;
        props.Children.Add(MakePropDouble("TransparencyFactor", "Number", "", transparency));
        props.Children.Add(MakePropDouble("Opacity", "Number", "", 1.0 - transparency));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildVideoNode(long id, string name, string relFileName, byte[]? embeddedPng)
    {
        var node = new FbxNode("Video", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Video"));
        node.AddString("Clip");
        node.AddChildString("Type", "Clip");
        node.AddChildInt("UseMipMap", 0);
        node.AddChildString("Filename", relFileName);
        node.AddChildString("RelativeFilename", relFileName);
        if (embeddedPng is { Length: > 0 })
        {
            var content = new FbxNode("Content");
            content.AddRaw(embeddedPng);
            node.Children.Add(content);
        }
        return node;
    }

    private static FbxNode BuildTextureNode(long id, string name, string relFileName)
    {
        var node = new FbxNode("Texture", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Texture"));
        node.AddString("");
        node.AddChildString("Type", "TextureVideoClip");
        node.AddChildInt("Version", 202);
        node.AddChildString("TextureName", FbxObjectName(name, "Texture"));
        node.AddChildString("Media", FbxObjectName(name, "Video"));
        node.AddChildString("FileName", relFileName);
        node.AddChildString("RelativeFilename", relFileName);
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropString("UVSet", "KString", "", "UVMap"));
        props.Children.Add(MakePropBool("UseMaterial", "bool", "", true));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildBindPoseNode(long id, string name, List<(long NodeId, Matrix4x4 GlobalMatrix)> entries)
    {
        var node = new FbxNode("Pose", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "Pose"));
        node.AddString("BindPose");
        node.AddChildString("Type", "BindPose");
        node.AddChildInt("Version", 100);
        node.AddChildInt("NbPoseNodes", entries.Count);

        foreach (var (nodeId, globalMat) in entries)
        {
            var pn = new FbxNode("PoseNode", forceContainer: true);
            pn.AddChildLong("Node", nodeId);
            var m = new FbxNode("Matrix");
            m.AddDoubleArray(MatrixToFbxDoubles(globalMat));
            pn.Children.Add(m);
            node.Children.Add(pn);
        }

        return node;
    }

    private static FbxNode BuildAnimationStack(long id, string name, long stopTick)
    {
        var node = new FbxNode("AnimationStack", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "AnimStack"));
        node.AddString("");
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropLong("LocalStart", "KTime", "Time", 0L));
        props.Children.Add(MakePropLong("LocalStop", "KTime", "Time", stopTick));
        props.Children.Add(MakePropLong("ReferenceStart", "KTime", "Time", 0L));
        props.Children.Add(MakePropLong("ReferenceStop", "KTime", "Time", stopTick));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildAnimationLayer(long id, string name)
    {
        var node = new FbxNode("AnimationLayer", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "AnimLayer"));
        node.AddString("");
        return node;
    }

    private static FbxNode BuildAnimationCurveNode3(long id, string name, double dx, double dy, double dz)
    {
        var node = new FbxNode("AnimationCurveNode", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "AnimCurveNode"));
        node.AddString("");
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropDouble("d|X", "Number", "", dx));
        props.Children.Add(MakePropDouble("d|Y", "Number", "", dy));
        props.Children.Add(MakePropDouble("d|Z", "Number", "", dz));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildAnimationCurveNodeScalar(long id, string name, string key, double defVal)
    {
        var node = new FbxNode("AnimationCurveNode", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName(name, "AnimCurveNode"));
        node.AddString("");
        var props = new FbxNode("Properties70", forceContainer: true);
        props.Children.Add(MakePropDouble($"d|{key}", "Number", "", defVal));
        node.Children.Add(props);
        return node;
    }

    private static FbxNode BuildAnimationCurve(long id, long[] keyTimes, float[] keyValues)
    {
        var node = new FbxNode("AnimationCurve", forceContainer: true);
        node.AddLong(id);
        node.AddString(FbxObjectName("", "AnimCurve"));
        node.AddString("");
        node.AddChildDouble("Default", keyValues.Length > 0 ? keyValues[0] : 0.0);
        node.AddChildInt("KeyVer", 4008);

        var kt = new FbxNode("KeyTime");
        kt.AddLongArray(keyTimes);
        node.Children.Add(kt);

        var kv = new FbxNode("KeyValueFloat");
        kv.AddFloatArray(keyValues);
        node.Children.Add(kv);

        var flags = new FbxNode("KeyAttrFlags");
        flags.AddIntArray([24840]); // Linear interpolation
        node.Children.Add(flags);

        var data = new FbxNode("KeyAttrDataFloat");
        data.AddFloatArray([0f, 0f, 0f, 0f]);
        node.Children.Add(data);

        var refs = new FbxNode("KeyAttrRefCount");
        refs.AddIntArray([keyTimes.Length]);
        node.Children.Add(refs);

        return node;
    }

    private static FbxNode MakePropInt(string name, string type1, string type2, int val)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("");
        p.AddInt(val);
        return p;
    }

    private static FbxNode MakePropBool(string name, string type1, string type2, bool val)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("");
        p.AddInt(val ? 1 : 0);
        return p;
    }

    private static FbxNode MakePropLong(string name, string type1, string type2, long val)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("");
        p.AddLong(val);
        return p;
    }

    private static FbxNode MakePropDouble(string name, string type1, string type2, double val)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("A");
        p.AddDouble(val);
        return p;
    }

    private static FbxNode MakePropString(string name, string type1, string type2, string val)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("");
        p.AddString(val);
        return p;
    }

    private static FbxNode MakePropVec3(string name, string type1, string type2, double x, double y, double z)
    {
        var p = new FbxNode("P");
        p.AddString(name); p.AddString(type1); p.AddString(type2); p.AddString("A");
        p.AddDouble(x); p.AddDouble(y); p.AddDouble(z);
        return p;
    }

    private static double[] MatrixToFbxDoubles(Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44
    ];

    private static Quaternion NormalizeOrIdentity(Quaternion q) =>
        q.LengthSquared() > 1e-12f ? Quaternion.Normalize(q) : Quaternion.Identity;

    // Binary FBX uses "<name>\0\x01<class>" instead of ASCII "<class>::<name>".
    private static string FbxObjectName(string name, string className) => $"{name}\0\x01{className}";

    private static string SanitizeName(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        var clean = raw.Replace('\0', '_').Replace('\x01', '_').Trim();
        return clean.Length > 0 ? clean : fallback;
    }

    // --- Binary FBX 7400 Low-Level Serializer ---

    private static void WriteBinaryDocument(Stream stream, IReadOnlyList<FbxNode> rootNodes)
    {
        using var bw = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        bw.Write(HeaderMagic);
        bw.Write(FbxVersion);

        foreach (var node in rootNodes)
            WriteNode(bw, node);

        // Root list null sentinel
        bw.Write(NullRecord);

        // Standard FBX 7400 footer
        bw.Write(FooterId);
        var pos = stream.Position;
        var pad = (int)(((pos + 15) & ~15L) - pos);
        if (pad == 0)
            pad = 16;
        bw.Write(new byte[pad]);
        bw.Write(0u);
        bw.Write(FbxVersion);
        bw.Write(new byte[120]);
        bw.Write(FooterMagic);
        bw.Flush();
    }

    private static void WriteNode(BinaryWriter bw, FbxNode node)
    {
        var stream = bw.BaseStream;
        var startPos = stream.Position;

        var nameBytes = Encoding.UTF8.GetBytes(node.Name);
        if (nameBytes.Length > 255)
            throw new InvalidOperationException($"FBX node name '{node.Name}' exceeds 255 bytes.");

        // Reserve header (EndOffset, NumProperties, PropertyListLen)
        bw.Write(0u);
        bw.Write((uint)node.Properties.Count);
        bw.Write(0u);
        bw.Write((byte)nameBytes.Length);
        bw.Write(nameBytes);

        var propStart = stream.Position;
        foreach (var prop in node.Properties)
            prop.WriteTo(bw);
        var propLen = (uint)(stream.Position - propStart);

        if (node.Children.Count > 0 || node.ForceContainer)
        {
            foreach (var child in node.Children)
                WriteNode(bw, child);
            bw.Write(NullRecord);
        }

        var endPos = stream.Position;
        if (endPos > uint.MaxValue)
            throw new InvalidOperationException("FBX 7400 file exceeds 4 GiB 32-bit offset limit.");

        // Back-patch EndOffset and PropertyListLen
        stream.Position = startPos;
        bw.Write((uint)endPos);
        stream.Position = startPos + 8;
        bw.Write(propLen);
        stream.Position = endPos;
    }

    private sealed class FbxIdGenerator
    {
        private long _next = 100_000_000L;
        public long Next() => _next++;
    }

    private sealed class FbxNode
    {
        public FbxNode(string name, bool forceContainer = false)
        {
            Name = name;
            ForceContainer = forceContainer;
        }

        public string Name { get; }
        public bool ForceContainer { get; }
        public List<FbxProperty> Properties { get; } = [];
        public List<FbxNode> Children { get; } = [];

        public void AddBool(bool v) => Properties.Add(FbxProperty.Bool(v));
        public void AddInt(int v) => Properties.Add(FbxProperty.Int(v));
        public void AddLong(long v) => Properties.Add(FbxProperty.Long(v));
        public void AddDouble(double v) => Properties.Add(FbxProperty.Double(v));
        public void AddString(string v) => Properties.Add(FbxProperty.String(v));
        public void AddRaw(byte[] v) => Properties.Add(FbxProperty.Raw(v));
        public void AddIntArray(int[] v) => Properties.Add(FbxProperty.IntArray(v));
        public void AddLongArray(long[] v) => Properties.Add(FbxProperty.LongArray(v));
        public void AddFloatArray(float[] v) => Properties.Add(FbxProperty.FloatArray(v));
        public void AddDoubleArray(double[] v) => Properties.Add(FbxProperty.DoubleArray(v));

        public void AddChildBool(string name, bool v) { var n = new FbxNode(name); n.AddBool(v); Children.Add(n); }
        public void AddChildInt(string name, int v) { var n = new FbxNode(name); n.AddInt(v); Children.Add(n); }
        public void AddChildLong(string name, long v) { var n = new FbxNode(name); n.AddLong(v); Children.Add(n); }
        public void AddChildDouble(string name, double v) { var n = new FbxNode(name); n.AddDouble(v); Children.Add(n); }
        public void AddChildString(string name, string v) { var n = new FbxNode(name); n.AddString(v); Children.Add(n); }
    }

    private readonly struct FbxProperty
    {
        private readonly byte _typeCode;
        private readonly Action<BinaryWriter> _writer;

        private FbxProperty(byte typeCode, Action<BinaryWriter> writer)
        {
            _typeCode = typeCode;
            _writer = writer;
        }

        public void WriteTo(BinaryWriter bw)
        {
            bw.Write(_typeCode);
            _writer(bw);
        }

        public static FbxProperty Bool(bool v) => new((byte)'C', bw => bw.Write((byte)(v ? 1 : 0)));
        public static FbxProperty Int(int v) => new((byte)'I', bw => bw.Write(v));
        public static FbxProperty Long(long v) => new((byte)'L', bw => bw.Write(v));
        public static FbxProperty Double(double v) => new((byte)'D', bw => bw.Write(v));

        public static FbxProperty String(string v)
        {
            var bytes = Encoding.UTF8.GetBytes(v);
            return new((byte)'S', bw =>
            {
                bw.Write((uint)bytes.Length);
                bw.Write(bytes);
            });
        }

        public static FbxProperty Raw(byte[] v) => new((byte)'R', bw =>
        {
            bw.Write((uint)v.Length);
            bw.Write(v);
        });

        public static FbxProperty IntArray(int[] arr) => PrimitiveArray((byte)'i', arr.Length, ms =>
        {
            using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            for (var i = 0; i < arr.Length; i++) w.Write(arr[i]);
        });

        public static FbxProperty LongArray(long[] arr) => PrimitiveArray((byte)'l', arr.Length, ms =>
        {
            using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            for (var i = 0; i < arr.Length; i++) w.Write(arr[i]);
        });

        public static FbxProperty FloatArray(float[] arr) => PrimitiveArray((byte)'f', arr.Length, ms =>
        {
            using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            for (var i = 0; i < arr.Length; i++) w.Write(arr[i]);
        });

        public static FbxProperty DoubleArray(double[] arr) => PrimitiveArray((byte)'d', arr.Length, ms =>
        {
            using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            for (var i = 0; i < arr.Length; i++) w.Write(arr[i]);
        });

        private static FbxProperty PrimitiveArray(byte code, int elementCount, Action<MemoryStream> serializeRaw)
        {
            using var rawMs = new MemoryStream();
            serializeRaw(rawMs);
            var rawBytes = rawMs.ToArray();

            uint encoding = 0;
            var payload = rawBytes;
            if (rawBytes.Length >= 64)
            {
                using var compMs = new MemoryStream();
                using (var z = new ZLibStream(compMs, CompressionLevel.Fastest, leaveOpen: true))
                    z.Write(rawBytes, 0, rawBytes.Length);
                var compressed = compMs.ToArray();
                if (compressed.Length < rawBytes.Length)
                {
                    encoding = 1;
                    payload = compressed;
                }
            }

            return new(code, bw =>
            {
                bw.Write((uint)elementCount);
                bw.Write(encoding);
                bw.Write((uint)payload.Length);
                bw.Write(payload);
            });
        }
    }
}
