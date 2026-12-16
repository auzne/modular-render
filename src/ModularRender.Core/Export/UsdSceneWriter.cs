using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace ModularRender.Core.Export;

/// <summary>
/// Zero-dependency pure-C# OpenUSD (<c>.usda</c> ASCII &amp; uncompressed 64-byte-aligned <c>.usdz</c>)
/// scene &amp; animation exporter supporting <c>UsdSkel</c> skeletons, per-frame baked bone animations,
/// <c>BlendShape</c> targets, <c>UsdShade</c> <c>UsdPreviewSurface</c> PBR materials with textures,
/// <c>UsdGeom</c> props/scenery/cameras, and <c>UsdLux</c> directional &amp; dome lights.
/// </summary>
public static class UsdSceneWriter
{
    private const float VerticalApertureMm = 24.0f;
    private const float HorizontalApertureMm = 36.0f;

    public static void WriteToFile(SceneExportDocument document, Scene3DExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        var outPath = settings.OutputPath;
        var outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        if (settings.Format == Scene3DExportFormat.Usdz)
        {
            WriteUsdzFile(document, settings, outPath);
        }
        else
        {
            WriteUsdaFile(document, settings, outPath);
        }
    }

    /// <summary>
    /// Generates OpenUSD 1.0 ASCII (<c>.usda</c>) text for <paramref name="document"/>.
    /// </summary>
    public static string BuildUsdaString(
        SceneExportDocument document,
        Scene3DExportSettings settings,
        string texturePathPrefix = "./textures/")
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        var sb = new StringBuilder(64 * 1024);
        var frameCount = Math.Max(1, document.FrameCount);
        var fps = Math.Clamp(document.FramesPerSecond, 1, 240);
        var endTimeCode = Math.Max(0, frameCount - 1);

        sb.AppendLine("#usda 1.0");
        sb.AppendLine("(");
        sb.AppendLine("    defaultPrim = \"Scene\"");
        sb.AppendLine($"    doc = \"Exported by Modular Render ({EscapeUsdString(document.SceneName)})\"");
        sb.AppendLine(F($"    endTimeCode = {endTimeCode}"));
        sb.AppendLine(F($"    framesPerSecond = {fps}"));
        sb.AppendLine("    metersPerUnit = 1");
        sb.AppendLine("    startTimeCode = 0");
        sb.AppendLine(F($"    timeCodesPerSecond = {fps}"));
        sb.AppendLine("    upAxis = \"Y\"");
        sb.AppendLine(")");
        sb.AppendLine();
        sb.AppendLine("def Xform \"Scene\"");
        sb.AppendLine("{");

        // 1. Materials & Textures
        var materialPrimPaths = new string[document.Materials.Count];
        if (document.Materials.Count > 0)
        {
            sb.AppendLine("    def Scope \"Materials\"");
            sb.AppendLine("    {");
            var usedMatNames = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < document.Materials.Count; i++)
            {
                var mat = document.Materials[i];
                var matName = MakeUniqueIdentifier(mat.Name, $"Material_{i}", usedMatNames);
                materialPrimPaths[i] = $"/Scene/Materials/{matName}";
                WriteMaterial(sb, mat, matName, document.Textures, texturePathPrefix, settings.EmbedTextures || settings.Format == Scene3DExportFormat.Usda);
            }
            sb.AppendLine("    }");
            sb.AppendLine();
        }

        // 2. Characters (UsdSkel)
        if (settings.IncludeCharacters && document.Characters.Count > 0)
        {
            sb.AppendLine("    def Xform \"Characters\"");
            sb.AppendLine("    {");
            var usedCharNames = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < document.Characters.Count; i++)
            {
                var character = document.Characters[i];
                var charName = MakeUniqueIdentifier(character.Name, $"Character_{i}", usedCharNames);
                WriteCharacter(sb, character, charName, materialPrimPaths, settings.IncludeBlendShapes);
            }
            sb.AppendLine("    }");
            sb.AppendLine();
        }

        // 3. Props, Scenery & Reference Floor
        var props = document.Objects.Where(o => o.Kind == ExportObjectKind.Prop && settings.IncludeProps).ToList();
        var sceneries = document.Objects.Where(o => o.Kind == ExportObjectKind.Scenery && settings.IncludeScenery).ToList();
        var floors = document.Objects.Where(o => o.Kind == ExportObjectKind.ReferenceFloor && settings.IncludeReferenceFloor).ToList();

        if (props.Count > 0)
        {
            WriteObjectGroup(sb, "Props", props, materialPrimPaths);
        }

        if (sceneries.Count > 0)
        {
            WriteObjectGroup(sb, "Scenery", sceneries, materialPrimPaths);
        }

        if (floors.Count > 0)
        {
            WriteObjectGroup(sb, "EnvironmentFloor", floors, materialPrimPaths);
        }

        // 4. Camera
        if (settings.IncludeCamera && document.Camera is not null && document.Camera.Frames.Length > 0)
        {
            sb.AppendLine("    def Xform \"Cameras\"");
            sb.AppendLine("    {");
            WriteCamera(sb, document.Camera);
            sb.AppendLine("    }");
            sb.AppendLine();
        }

        // 5. Lights (Directional + Ambient Sky DomeLight)
        if (settings.IncludeLights)
        {
            sb.AppendLine("    def Xform \"Lights\"");
            sb.AppendLine("    {");
            var usedLightNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var light in document.Lights)
            {
                if (light.Frames.Length == 0)
                    continue;
                var lightName = MakeUniqueIdentifier(light.Name, "DirectionalLight", usedLightNames);
                WriteDistantLight(sb, light, lightName);
            }

            WriteDomeLight(sb, document.Environment);
            sb.AppendLine("    }");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void WriteUsdaFile(SceneExportDocument document, Scene3DExportSettings settings, string outPath)
    {
        var outDir = Path.GetDirectoryName(outPath) ?? ".";
        var texturesDirName = $"{SanitizeFileStem(Path.GetFileNameWithoutExtension(outPath))}_textures";
        if (document.Textures.Count > 0)
        {
            var texDir = Path.Combine(outDir, texturesDirName);
            Directory.CreateDirectory(texDir);
            for (var i = 0; i < document.Textures.Count; i++)
            {
                var tex = document.Textures[i];
                if (tex.PngBytes.Length == 0)
                    continue;
                File.WriteAllBytes(Path.Combine(texDir, GetTextureFileName(i, tex)), tex.PngBytes);
            }
        }

        var usdaText = BuildUsdaString(document, settings, $"./{texturesDirName}/");
        File.WriteAllText(outPath, usdaText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WriteUsdzFile(SceneExportDocument document, Scene3DExportSettings settings, string outPath)
    {
        var stem = SanitizeFileStem(Path.GetFileNameWithoutExtension(outPath));
        var usdaEntryName = $"{stem}.usda";
        var usdaText = BuildUsdaString(document, settings, "textures/");
        var usdaBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(usdaText);

        var entries = new List<(string Name, byte[] Data)>
        {
            (usdaEntryName, usdaBytes)
        };

        for (var i = 0; i < document.Textures.Count; i++)
        {
            var tex = document.Textures[i];
            if (tex.PngBytes.Length == 0)
                continue;
            entries.Add(($"textures/{GetTextureFileName(i, tex)}", tex.PngBytes));
        }

        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);
        WriteUncompressedAlignedUsdz(fs, entries);
    }

    /// <summary>
    /// Writes a strict Pixar/Apple USDZ archive: uncompressed ZIP (method 0, no data descriptor)
    /// with every entry's payload offset aligned to a 64-byte boundary via ZIP extra field padding.
    /// </summary>
    public static void WriteUncompressedAlignedUsdz(Stream output, IReadOnlyList<(string Name, byte[] Data)> entries)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(entries);

        using var bw = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        var centralDir = new List<(byte[] NameBytes, uint Crc32, uint Size, uint LocalHeaderOffset)>(entries.Count);

        foreach (var (name, data) in entries)
        {
            var normalizedName = name.Replace('\\', '/');
            var nameBytes = Encoding.UTF8.GetBytes(normalizedName);
            var crc = ComputeCrc32(data);
            var localHeaderOffset = (uint)output.Position;

            // Local file header is 30 bytes + nameBytes.Length + extraLen.
            // Data must start on a 64-byte boundary.
            var unpaddedDataOffset = localHeaderOffset + 30u + (uint)nameBytes.Length;
            var remainder = unpaddedDataOffset % 64u;
            ushort extraLen = 0;
            if (remainder != 0)
            {
                extraLen = (ushort)(64u - remainder);
                // ZIP extra field header is 4 bytes (id + size); if < 4 bytes remain, add another 64 bytes.
                if (extraLen < 4)
                    extraLen += 64;
            }

            // Local File Header
            bw.Write(0x04034b50u); // signature
            bw.Write((ushort)20);  // version needed
            bw.Write((ushort)0);   // flags
            bw.Write((ushort)0);   // compression method: Store (0)
            bw.Write((ushort)0);   // mod time
            bw.Write((ushort)0);   // mod date
            bw.Write(crc);
            bw.Write((uint)data.Length);
            bw.Write((uint)data.Length);
            bw.Write((ushort)nameBytes.Length);
            bw.Write(extraLen);
            bw.Write(nameBytes);

            if (extraLen > 0)
            {
                // Pixar USDZ padding extra field (header ID 0x1986, size = extraLen - 4, zero payload).
                bw.Write((ushort)0x1986);
                bw.Write((ushort)(extraLen - 4));
                if (extraLen > 4)
                    bw.Write(new byte[extraLen - 4]);
            }

            bw.Write(data);
            centralDir.Add((nameBytes, crc, (uint)data.Length, localHeaderOffset));
        }

        var centralDirOffset = (uint)output.Position;
        foreach (var entry in centralDir)
        {
            bw.Write(0x02014b50u); // central dir signature
            bw.Write((ushort)20);  // version made by
            bw.Write((ushort)20);  // version needed
            bw.Write((ushort)0);   // flags
            bw.Write((ushort)0);   // method = Store
            bw.Write((ushort)0);   // time
            bw.Write((ushort)0);   // date
            bw.Write(entry.Crc32);
            bw.Write(entry.Size);
            bw.Write(entry.Size);
            bw.Write((ushort)entry.NameBytes.Length);
            bw.Write((ushort)0);   // extra len
            bw.Write((ushort)0);   // comment len
            bw.Write((ushort)0);   // disk start
            bw.Write((ushort)0);   // internal attrs
            bw.Write(0u);          // external attrs
            bw.Write(entry.LocalHeaderOffset);
            bw.Write(entry.NameBytes);
        }

        var centralDirSize = (uint)output.Position - centralDirOffset;
        bw.Write(0x06054b50u); // EOCD signature
        bw.Write((ushort)0);   // disk number
        bw.Write((ushort)0);   // central dir start disk
        bw.Write((ushort)centralDir.Count);
        bw.Write((ushort)centralDir.Count);
        bw.Write(centralDirSize);
        bw.Write(centralDirOffset);
        bw.Write((ushort)0);   // comment len
        bw.Flush();
    }

    private static void WriteMaterial(
        StringBuilder sb,
        ExportMaterialAsset mat,
        string matName,
        IReadOnlyList<ExportTextureAsset> textures,
        string texturePathPrefix,
        bool includeTextures)
    {
        var hasTexture = includeTextures &&
                         mat.AlbedoTextureIndex >= 0 &&
                         mat.AlbedoTextureIndex < textures.Count &&
                         textures[mat.AlbedoTextureIndex].PngBytes.Length > 0;

        sb.AppendLine($"        def Material \"{matName}\"");
        sb.AppendLine("        {");
        sb.AppendLine($"            token outputs:surface.connect = </Scene/Materials/{matName}/PreviewSurface.outputs:surface>");
        sb.AppendLine();
        sb.AppendLine("            def Shader \"PreviewSurface\"");
        sb.AppendLine("            {");
        sb.AppendLine("                uniform token info:id = \"UsdPreviewSurface\"");

        if (hasTexture)
        {
            sb.AppendLine($"                color3f inputs:diffuseColor.connect = </Scene/Materials/{matName}/DiffuseTexture.outputs:rgb>");
        }
        else
        {
            sb.AppendLine(F($"                color3f inputs:diffuseColor = ({mat.BaseColor.R:0.####}, {mat.BaseColor.G:0.####}, {mat.BaseColor.B:0.####})"));
        }

        sb.AppendLine(F($"                float inputs:metallic = {Math.Clamp(mat.Metallic, 0f, 1f):0.####}"));
        sb.AppendLine(F($"                float inputs:roughness = {Math.Clamp(mat.Roughness, 0.04f, 1f):0.####}"));
        if (mat.EmissiveStrength > 1e-4f)
        {
            var er = mat.EmissiveColor.R * mat.EmissiveStrength;
            var eg = mat.EmissiveColor.G * mat.EmissiveStrength;
            var eb = mat.EmissiveColor.B * mat.EmissiveStrength;
            sb.AppendLine(F($"                color3f inputs:emissiveColor = ({er:0.####}, {eg:0.####}, {eb:0.####})"));
        }

        if (mat.AlphaMode == ExportAlphaMode.Mask)
        {
            if (hasTexture)
                sb.AppendLine($"                float inputs:opacity.connect = </Scene/Materials/{matName}/DiffuseTexture.outputs:a>");
            sb.AppendLine(F($"                float inputs:opacityThreshold = {Math.Clamp(mat.AlphaCutoff, 0.01f, 0.99f):0.####}"));
        }
        else if (mat.AlphaMode == ExportAlphaMode.Blend)
        {
            if (hasTexture)
                sb.AppendLine($"                float inputs:opacity.connect = </Scene/Materials/{matName}/DiffuseTexture.outputs:a>");
            else
                sb.AppendLine(F($"                float inputs:opacity = {Math.Clamp(mat.Opacity, 0f, 1f):0.####}"));
        }

        sb.AppendLine("                token outputs:surface");
        sb.AppendLine("            }");

        if (hasTexture)
        {
            var tex = textures[mat.AlbedoTextureIndex];
            var assetRef = $"{texturePathPrefix}{GetTextureFileName(mat.AlbedoTextureIndex, tex)}";
            sb.AppendLine();
            sb.AppendLine("            def Shader \"PrimvarSt\"");
            sb.AppendLine("            {");
            sb.AppendLine("                uniform token info:id = \"UsdPrimvarReader_float2\"");
            sb.AppendLine("                token inputs:varname = \"st\"");
            sb.AppendLine("                float2 outputs:result");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            def Shader \"DiffuseTexture\"");
            sb.AppendLine("            {");
            sb.AppendLine("                uniform token info:id = \"UsdUVTexture\"");
            sb.AppendLine($"                asset inputs:file = @{assetRef}@");
            sb.AppendLine("                token inputs:sourceColorSpace = \"sRGB\"");
            sb.AppendLine("                token inputs:wrapS = \"repeat\"");
            sb.AppendLine("                token inputs:wrapT = \"repeat\"");
            sb.AppendLine($"                float2 inputs:st.connect = </Scene/Materials/{matName}/PrimvarSt.outputs:result>");
            sb.AppendLine("                float3 outputs:rgb");
            sb.AppendLine("                float outputs:a");
            sb.AppendLine("            }");
        }

        sb.AppendLine("        }");
    }

    private static void WriteCharacter(
        StringBuilder sb,
        ExportCharacterAsset character,
        string charName,
        string[] materialPrimPaths,
        bool includeBlendShapes)
    {
        var charPath = $"/Scene/Characters/{charName}";
        var skel = character.Skeleton;
        var boneCount = skel.Bones.Count;
        var jointPaths = BuildUsdJointPaths(skel.Bones);

        // Collect unique blendshape channel names across this character's meshes.
        var charBlendShapeNames = new List<string>();
        var charBlendShapeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        if (includeBlendShapes)
        {
            foreach (var mesh in character.Meshes)
            {
                foreach (var bs in mesh.BlendShapes)
                {
                    if (!charBlendShapeIndex.ContainsKey(bs.Name))
                    {
                        charBlendShapeIndex[bs.Name] = charBlendShapeNames.Count;
                        charBlendShapeNames.Add(bs.Name);
                    }
                }
            }
        }

        sb.AppendLine($"        def SkelRoot \"{charName}\"");
        sb.AppendLine("        {");
        WriteTransformSamples(sb, "            ", character.RootTransforms);
        sb.AppendLine();

        // Skeleton prim
        sb.AppendLine("            def Skeleton \"Skeleton\"");
        sb.AppendLine("            {");
        if (!IsIdentity(skel.LocalTransform))
            WriteStaticTransform(sb, "                ", skel.LocalTransform);

        sb.Append("                uniform token[] joints = [");
        for (var i = 0; i < boneCount; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append('"').Append(jointPaths[i]).Append('"');
        }
        sb.AppendLine("]");

        sb.Append("                uniform matrix4d[] bindTransforms = [");
        for (var i = 0; i < boneCount; i++)
        {
            if (i > 0) sb.Append(", ");
            AppendMatrix4d(sb, skel.Bones[i].BindSkeletonMatrix);
        }
        sb.AppendLine("]");

        sb.Append("                uniform matrix4d[] restTransforms = [");
        for (var i = 0; i < boneCount; i++)
        {
            if (i > 0) sb.Append(", ");
            AppendMatrix4d(sb, skel.Bones[i].RestLocalTransform.ToRowMajorMatrix());
        }
        sb.AppendLine("]");
        sb.AppendLine("            }");
        sb.AppendLine();

        // SkelAnimation prim
        sb.AppendLine("            def SkelAnimation \"Anim\"");
        sb.AppendLine("            {");
        sb.Append("                uniform token[] joints = [");
        for (var i = 0; i < boneCount; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append('"').Append(jointPaths[i]).Append('"');
        }
        sb.AppendLine("]");

        if (skel.FrameBonePoses.Count > 0 && boneCount > 0)
        {
            sb.AppendLine("                float3[] translations.timeSamples = {");
            for (var f = 0; f < skel.FrameBonePoses.Count; f++)
            {
                var framePoses = skel.FrameBonePoses[f];
                sb.Append(F($"                    {f}: ["));
                for (var b = 0; b < boneCount; b++)
                {
                    if (b > 0) sb.Append(", ");
                    var p = b < framePoses.Length ? framePoses[b].Position : skel.Bones[b].RestLocalTransform.Position;
                    AppendVec3(sb, p);
                }
                sb.AppendLine(f + 1 < skel.FrameBonePoses.Count ? "]," : "]");
            }
            sb.AppendLine("                }");

            sb.AppendLine("                quatf[] rotations.timeSamples = {");
            for (var f = 0; f < skel.FrameBonePoses.Count; f++)
            {
                var framePoses = skel.FrameBonePoses[f];
                sb.Append(F($"                    {f}: ["));
                for (var b = 0; b < boneCount; b++)
                {
                    if (b > 0) sb.Append(", ");
                    var q = b < framePoses.Length ? framePoses[b].Rotation : skel.Bones[b].RestLocalTransform.Rotation;
                    if (q.LengthSquared() < 1e-12f) q = Quaternion.Identity;
                    else q = Quaternion.Normalize(q);
                    sb.Append(F($"({q.W:0.######}, {q.X:0.######}, {q.Y:0.######}, {q.Z:0.######})"));
                }
                sb.AppendLine(f + 1 < skel.FrameBonePoses.Count ? "]," : "]");
            }
            sb.AppendLine("                }");

            sb.AppendLine("                half3[] scales.timeSamples = {");
            for (var f = 0; f < skel.FrameBonePoses.Count; f++)
            {
                var framePoses = skel.FrameBonePoses[f];
                sb.Append(F($"                    {f}: ["));
                for (var b = 0; b < boneCount; b++)
                {
                    if (b > 0) sb.Append(", ");
                    var s = b < framePoses.Length ? framePoses[b].Scale : skel.Bones[b].RestLocalTransform.Scale;
                    AppendVec3(sb, s);
                }
                sb.AppendLine(f + 1 < skel.FrameBonePoses.Count ? "]," : "]");
            }
            sb.AppendLine("                }");
        }

        if (charBlendShapeNames.Count > 0)
        {
            sb.Append("                uniform token[] blendShapes = [");
            for (var i = 0; i < charBlendShapeNames.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(MakeSafeIdentifier(charBlendShapeNames[i], $"BS_{i}")).Append('"');
            }
            sb.AppendLine("]");

            var frameCount = Math.Max(1, skel.FrameBonePoses.Count);
            // Map each unique channel to the first mesh blendshape curve with that name.
            var curvesByChannel = new float[]?[charBlendShapeNames.Count];
            foreach (var mesh in character.Meshes)
            {
                foreach (var bs in mesh.BlendShapes)
                {
                    var idx = charBlendShapeIndex[bs.Name];
                    curvesByChannel[idx] ??= bs.FrameWeights;
                }
            }

            sb.AppendLine("                float[] blendShapeWeights.timeSamples = {");
            for (var f = 0; f < frameCount; f++)
            {
                sb.Append(F($"                    {f}: ["));
                for (var c = 0; c < charBlendShapeNames.Count; c++)
                {
                    if (c > 0) sb.Append(", ");
                    var curve = curvesByChannel[c];
                    var w = curve is not null && f < curve.Length ? curve[f] : 0f;
                    sb.Append(F($"{w:0.#####}"));
                }
                sb.AppendLine(f + 1 < frameCount ? "]," : "]");
            }
            sb.AppendLine("                }");
        }

        sb.AppendLine("            }");
        sb.AppendLine();

        // Meshes
        var usedMeshNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < character.Meshes.Count; i++)
        {
            var mesh = character.Meshes[i];
            var meshName = MakeUniqueIdentifier(mesh.Name, $"Mesh_{i}", usedMeshNames);
            WriteMesh(
                sb,
                indent: "            ",
                mesh: mesh,
                meshName: meshName,
                materialPrimPaths: materialPrimPaths,
                skeletonPath: boneCount > 0 ? $"{charPath}/Skeleton" : null,
                animationSourcePath: boneCount > 0 ? $"{charPath}/Anim" : null,
                includeBlendShapes: includeBlendShapes);
        }

        sb.AppendLine("        }");
    }

    private static void WriteObjectGroup(
        StringBuilder sb,
        string groupName,
        IReadOnlyList<ExportObjectAsset> objects,
        string[] materialPrimPaths)
    {
        sb.AppendLine($"    def Xform \"{groupName}\"");
        sb.AppendLine("    {");
        var usedObjNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < objects.Count; i++)
        {
            var obj = objects[i];
            var objName = MakeUniqueIdentifier(obj.Name, $"{groupName}_{i}", usedObjNames);
            sb.AppendLine($"        def Xform \"{objName}\"");
            sb.AppendLine("        {");
            WriteTransformSamples(sb, "            ", obj.FrameTransforms);

            var usedMeshNames = new HashSet<string>(StringComparer.Ordinal);
            for (var m = 0; m < obj.Meshes.Count; m++)
            {
                var mesh = obj.Meshes[m];
                var meshName = MakeUniqueIdentifier(mesh.Name, $"Mesh_{m}", usedMeshNames);
                WriteMesh(sb, "            ", mesh, meshName, materialPrimPaths, skeletonPath: null, animationSourcePath: null, includeBlendShapes: true);
            }

            sb.AppendLine("        }");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static void WriteMesh(
        StringBuilder sb,
        string indent,
        ExportMeshAsset mesh,
        string meshName,
        string[] materialPrimPaths,
        string? skeletonPath,
        string? animationSourcePath,
        bool includeBlendShapes)
    {
        var isSkinned = skeletonPath is not null && mesh.SkinBinding is not null;
        var hasBlendShapes = includeBlendShapes && mesh.BlendShapes.Count > 0 && skeletonPath is not null;
        var singleMaterialIdx = mesh.SubMeshes.Count == 1 ? mesh.SubMeshes[0].MaterialIndex : -1;
        var hasDirectMaterial = singleMaterialIdx >= 0 && singleMaterialIdx < materialPrimPaths.Length;

        var schemas = new List<string>();
        if (isSkinned || hasBlendShapes)
            schemas.Add("\"SkelBindingAPI\"");
        if (hasDirectMaterial)
            schemas.Add("\"MaterialBindingAPI\"");

        sb.Append($"{indent}def Mesh \"{meshName}\"");
        if (schemas.Count > 0)
            sb.Append($" (prepend apiSchemas = [{string.Join(", ", schemas)}])");
        sb.AppendLine();
        sb.AppendLine($"{indent}{{");

        if (!IsIdentity(mesh.LocalTransform))
            WriteStaticTransform(sb, indent + "    ", mesh.LocalTransform);

        sb.AppendLine($"{indent}    uniform token subdivisionScheme = \"none\"");

        // Collect all triangle indices across submeshes.
        var totalTris = 0;
        foreach (var sm in mesh.SubMeshes)
            totalTris += sm.TriangleIndices.Length / 3;

        sb.Append($"{indent}    int[] faceVertexCounts = [");
        for (var t = 0; t < totalTris; t++)
        {
            if (t > 0) sb.Append(", ");
            sb.Append('3');
        }
        sb.AppendLine("]");

        sb.Append($"{indent}    int[] faceVertexIndices = [");
        var writtenIdx = 0;
        foreach (var sm in mesh.SubMeshes)
        {
            var triLen = (sm.TriangleIndices.Length / 3) * 3;
            for (var k = 0; k < triLen; k++)
            {
                if (writtenIdx++ > 0) sb.Append(", ");
                sb.Append(sm.TriangleIndices[k]);
            }
        }
        sb.AppendLine("]");

        var hasAnimatedNonSkinnedPoints = includeBlendShapes &&
                                          skeletonPath is null &&
                                          mesh.BlendShapes.Count > 0 &&
                                          mesh.BlendShapes.Any(bs => bs.FrameWeights.Length > 0 && bs.DeltaPositions.Length == mesh.Positions.Length);

        if (hasAnimatedNonSkinnedPoints)
        {
            var sampleFrameCount = mesh.BlendShapes.Max(bs => bs.FrameWeights.Length);
            if (sampleFrameCount <= 1)
            {
                sb.Append($"{indent}    point3f[] points = [");
                for (var v = 0; v < mesh.Positions.Length; v++)
                {
                    if (v > 0) sb.Append(", ");
                    var p = mesh.Positions[v];
                    for (var b = 0; b < mesh.BlendShapes.Count; b++)
                    {
                        var bs = mesh.BlendShapes[b];
                        if (bs.FrameWeights.Length > 0 && v < bs.DeltaPositions.Length)
                            p += bs.DeltaPositions[v] * bs.FrameWeights[0];
                    }
                    AppendVec3(sb, p);
                }
                sb.AppendLine("]");
            }
            else
            {
                sb.AppendLine($"{indent}    point3f[] points.timeSamples = {{");
                for (var f = 0; f < sampleFrameCount; f++)
                {
                    sb.Append($"{indent}        {f}: [");
                    for (var v = 0; v < mesh.Positions.Length; v++)
                    {
                        if (v > 0) sb.Append(", ");
                        var p = mesh.Positions[v];
                        for (var b = 0; b < mesh.BlendShapes.Count; b++)
                        {
                            var bs = mesh.BlendShapes[b];
                            if (f < bs.FrameWeights.Length && v < bs.DeltaPositions.Length)
                            {
                                var w = bs.FrameWeights[f];
                                if (MathF.Abs(w) > 1e-6f)
                                    p += bs.DeltaPositions[v] * w;
                            }
                        }
                        AppendVec3(sb, p);
                    }
                    sb.AppendLine(f + 1 < sampleFrameCount ? "]," : "]");
                }
                sb.AppendLine($"{indent}    }}");
            }
        }
        else
        {
            sb.Append($"{indent}    point3f[] points = [");
            for (var v = 0; v < mesh.Positions.Length; v++)
            {
                if (v > 0) sb.Append(", ");
                AppendVec3(sb, mesh.Positions[v]);
            }
            sb.AppendLine("]");
        }

        if (mesh.Normals.Length == mesh.Positions.Length && mesh.Normals.Length > 0)
        {
            sb.Append($"{indent}    normal3f[] normals = [");
            for (var v = 0; v < mesh.Normals.Length; v++)
            {
                if (v > 0) sb.Append(", ");
                AppendVec3(sb, mesh.Normals[v]);
            }
            sb.AppendLine("] (interpolation = \"vertex\")");
        }

        if (mesh.Uvs.Length == mesh.Positions.Length && mesh.Uvs.Length > 0)
        {
            sb.Append($"{indent}    texCoord2f[] primvars:st = [");
            for (var v = 0; v < mesh.Uvs.Length; v++)
            {
                if (v > 0) sb.Append(", ");
                var uv = mesh.Uvs[v];
                // Flip V for USD bottom-left texture coordinates.
                sb.Append(F($"({uv.X:0.#####}, {1f - uv.Y:0.#####})"));
            }
            sb.AppendLine("] (interpolation = \"vertex\")");
        }

        if (hasDirectMaterial)
        {
            sb.AppendLine($"{indent}    rel material:binding = <{materialPrimPaths[singleMaterialIdx]}>");
        }
        else if (mesh.SubMeshes.Count > 1)
        {
            var faceOffset = 0;
            for (var s = 0; s < mesh.SubMeshes.Count; s++)
            {
                var sm = mesh.SubMeshes[s];
                var faceCount = sm.TriangleIndices.Length / 3;
                var hasMat = sm.MaterialIndex >= 0 && sm.MaterialIndex < materialPrimPaths.Length;
                sb.AppendLine($"{indent}    def GeomSubset \"Subset_{s}\" (prepend apiSchemas = [\"MaterialBindingAPI\"])");
                sb.AppendLine($"{indent}    {{");
                sb.AppendLine($"{indent}        uniform token elementType = \"face\"");
                sb.AppendLine($"{indent}        uniform token familyName = \"materialBind\"");
                sb.Append($"{indent}        int[] indices = [");
                for (var f = 0; f < faceCount; f++)
                {
                    if (f > 0) sb.Append(", ");
                    sb.Append(faceOffset + f);
                }
                sb.AppendLine("]");
                if (hasMat)
                    sb.AppendLine($"{indent}        rel material:binding = <{materialPrimPaths[sm.MaterialIndex]}>");
                sb.AppendLine($"{indent}    }}");
                faceOffset += faceCount;
            }
        }

        if (isSkinned && mesh.SkinBinding is not null)
        {
            sb.AppendLine($"{indent}    rel skel:skeleton = <{skeletonPath}>");
            if (animationSourcePath is not null)
                sb.AppendLine($"{indent}    rel skel:animationSource = <{animationSourcePath}>");

            sb.Append($"{indent}    matrix4d primvars:skel:geomBindTransform = ");
            AppendMatrix4d(sb, mesh.LocalTransform.ToRowMajorMatrix());
            sb.AppendLine();

            sb.Append($"{indent}    int[] primvars:skel:jointIndices = [");
            for (var i = 0; i < mesh.SkinBinding.BoneIndices4.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(mesh.SkinBinding.BoneIndices4[i]);
            }
            sb.AppendLine("] (elementSize = 4, interpolation = \"vertex\")");

            sb.Append($"{indent}    float[] primvars:skel:jointWeights = [");
            for (var i = 0; i < mesh.SkinBinding.BoneWeights4.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(F($"{mesh.SkinBinding.BoneWeights4[i]:0.#####}"));
            }
            sb.AppendLine("] (elementSize = 4, interpolation = \"vertex\")");
        }
        else if (hasBlendShapes)
        {
            sb.AppendLine($"{indent}    rel skel:skeleton = <{skeletonPath}>");
            if (animationSourcePath is not null)
                sb.AppendLine($"{indent}    rel skel:animationSource = <{animationSourcePath}>");
        }

        if (hasBlendShapes)
        {
            var bsTokens = new List<string>(mesh.BlendShapes.Count);
            var bsPrimNames = new List<string>(mesh.BlendShapes.Count);
            var usedBsNames = new HashSet<string>(StringComparer.Ordinal);
            for (var b = 0; b < mesh.BlendShapes.Count; b++)
            {
                var bs = mesh.BlendShapes[b];
                var token = MakeSafeIdentifier(bs.Name, $"BS_{b}");
                var primName = MakeUniqueIdentifier($"BlendShape_{bs.Name}", $"BlendShape_{b}", usedBsNames);
                bsTokens.Add($"\"{token}\"");
                bsPrimNames.Add($"<./{primName}>");
            }

            sb.AppendLine($"{indent}    uniform token[] skel:blendShapes = [{string.Join(", ", bsTokens)}]");
            sb.AppendLine($"{indent}    rel skel:blendShapeTargets = [{string.Join(", ", bsPrimNames)}]");

            usedBsNames.Clear();
            for (var b = 0; b < mesh.BlendShapes.Count; b++)
            {
                var bs = mesh.BlendShapes[b];
                var primName = MakeUniqueIdentifier($"BlendShape_{bs.Name}", $"BlendShape_{b}", usedBsNames);
                var sparseIndices = new List<int>();
                var sparseOffsets = new List<Vector3>();
                for (var v = 0; v < bs.DeltaPositions.Length; v++)
                {
                    if (bs.DeltaPositions[v].LengthSquared() > 1e-10f)
                    {
                        sparseIndices.Add(v);
                        sparseOffsets.Add(bs.DeltaPositions[v]);
                    }
                }

                sb.AppendLine($"{indent}    def BlendShape \"{primName}\"");
                sb.AppendLine($"{indent}    {{");
                sb.Append($"{indent}        uniform int[] pointIndices = [");
                for (var k = 0; k < sparseIndices.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    sb.Append(sparseIndices[k]);
                }
                sb.AppendLine("]");

                sb.Append($"{indent}        uniform vector3f[] offsets = [");
                for (var k = 0; k < sparseOffsets.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    AppendVec3(sb, sparseOffsets[k]);
                }
                sb.AppendLine("]");
                sb.AppendLine($"{indent}    }}");
            }
        }

        sb.AppendLine($"{indent}}}");
    }

    private static void WriteCamera(StringBuilder sb, ExportCameraTrack camera)
    {
        var camName = MakeSafeIdentifier(camera.Name, "MainCamera");
        var first = camera.Frames[0];

        sb.AppendLine($"        def Camera \"{camName}\"");
        sb.AppendLine("        {");

        var xforms = new ExportTransformSample[camera.Frames.Length];
        for (var i = 0; i < camera.Frames.Length; i++)
            xforms[i] = new ExportTransformSample(camera.Frames[i].Position, camera.Frames[i].Rotation, Vector3.One);
        WriteTransformSamples(sb, "            ", xforms);

        sb.AppendLine(F($"            float2 clippingRange = ({MathF.Max(0.01f, first.NearClip):0.####}, {MathF.Max(1f, first.FarClip):0.####})"));
        sb.AppendLine(F($"            float horizontalAperture = {HorizontalApertureMm:0.##}"));
        sb.AppendLine(F($"            float verticalAperture = {VerticalApertureMm:0.##}"));
        sb.AppendLine("            token projection = \"perspective\"");

        var fovVaries = camera.Frames.Any(f => MathF.Abs(f.VerticalFovDegrees - first.VerticalFovDegrees) > 1e-3f);
        if (fovVaries)
        {
            sb.AppendLine("            float focalLength.timeSamples = {");
            for (var i = 0; i < camera.Frames.Length; i++)
            {
                var fl = ComputeFocalLengthMm(camera.Frames[i].VerticalFovDegrees);
                sb.AppendLine(F($"                {i}: {fl:0.####}{(i + 1 < camera.Frames.Length ? "," : string.Empty)}"));
            }
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine(F($"            float focalLength = {ComputeFocalLengthMm(first.VerticalFovDegrees):0.####}"));
        }

        var focusVaries = camera.Frames.Any(f => MathF.Abs(f.FocusDistance - first.FocusDistance) > 1e-3f);
        if (focusVaries)
        {
            sb.AppendLine("            float focusDistance.timeSamples = {");
            for (var i = 0; i < camera.Frames.Length; i++)
            {
                sb.AppendLine(F($"                {i}: {MathF.Max(0.1f, camera.Frames[i].FocusDistance):0.####}{(i + 1 < camera.Frames.Length ? "," : string.Empty)}"));
            }
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine(F($"            float focusDistance = {MathF.Max(0.1f, first.FocusDistance):0.####}"));
        }

        sb.AppendLine("        }");
    }

    private static void WriteDistantLight(StringBuilder sb, ExportLightTrack light, string lightName)
    {
        var first = light.Frames[0];
        var usdLightType = light.Kind switch
        {
            ExportLightKind.Point or ExportLightKind.Spot => "SphereLight",
            ExportLightKind.Area => "RectLight",
            _ => "DistantLight"
        };
        sb.AppendLine($"        def {usdLightType} \"{lightName}\"");
        sb.AppendLine("        {");

        var xforms = new ExportTransformSample[light.Frames.Length];
        for (var i = 0; i < light.Frames.Length; i++)
            xforms[i] = new ExportTransformSample(light.Frames[i].Position, light.Frames[i].Rotation, Vector3.One);
        WriteTransformSamples(sb, "            ", xforms);

        if (light.Kind == ExportLightKind.Area)
        {
            sb.AppendLine(F($"            float inputs:width = {MathF.Max(0.05f, light.AreaWidth):0.####}"));
            sb.AppendLine(F($"            float inputs:height = {MathF.Max(0.05f, light.AreaHeight):0.####}"));
        }
        else if (light.Kind is ExportLightKind.Point or ExportLightKind.Spot)
        {
            sb.AppendLine(F($"            float inputs:radius = {MathF.Max(0.02f, light.ShadowRadius):0.####}"));
            if (light.Kind == ExportLightKind.Spot)
                sb.AppendLine(F($"            float inputs:shaping:cone:angle = {Math.Clamp(light.SpotAngleDegrees, 2f, 89f):0.##}"));
        }

        var colorVaries = light.Frames.Any(f =>
            MathF.Abs(f.Color.R - first.Color.R) > 1e-3f ||
            MathF.Abs(f.Color.G - first.Color.G) > 1e-3f ||
            MathF.Abs(f.Color.B - first.Color.B) > 1e-3f);
        if (colorVaries)
        {
            sb.AppendLine("            color3f inputs:color.timeSamples = {");
            for (var i = 0; i < light.Frames.Length; i++)
            {
                var c = light.Frames[i].Color;
                sb.AppendLine(F($"                {i}: ({c.R:0.####}, {c.G:0.####}, {c.B:0.####}){(i + 1 < light.Frames.Length ? "," : string.Empty)}"));
            }
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine(F($"            color3f inputs:color = ({first.Color.R:0.####}, {first.Color.G:0.####}, {first.Color.B:0.####})"));
        }

        var energyVaries = light.Frames.Any(f => MathF.Abs(f.Energy - first.Energy) > 1e-3f);
        if (energyVaries)
        {
            sb.AppendLine("            float inputs:intensity.timeSamples = {");
            for (var i = 0; i < light.Frames.Length; i++)
            {
                sb.AppendLine(F($"                {i}: {MathF.Max(0f, light.Frames[i].Energy):0.####}{(i + 1 < light.Frames.Length ? "," : string.Empty)}"));
            }
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine(F($"            float inputs:intensity = {MathF.Max(0f, first.Energy):0.####}"));
        }

        sb.AppendLine("        }");
    }

    private static void WriteDomeLight(StringBuilder sb, ExportEnvironmentMetadata env)
    {
        var skyR = (env.SkyTopColor.R + env.SkyHorizonColor.R) * 0.5f;
        var skyG = (env.SkyTopColor.G + env.SkyHorizonColor.G) * 0.5f;
        var skyB = (env.SkyTopColor.B + env.SkyHorizonColor.B) * 0.5f;

        sb.AppendLine("        def DomeLight \"SkyDome\"");
        sb.AppendLine("        {");
        if (!string.IsNullOrWhiteSpace(env.CustomSkyboxPath))
        {
            var escapedPath = env.CustomSkyboxPath.Replace("\\", "/").Replace("@", string.Empty);
            sb.AppendLine($"            asset inputs:texture:file = @{escapedPath}@");
            sb.AppendLine("            token inputs:texture:format = \"latlong\"");
            sb.AppendLine(F($"            float inputs:intensity = {MathF.Max(0f, env.AmbientEnergy * env.CustomSkyboxEnergy):0.####}"));
            if (MathF.Abs(env.CustomSkyboxRotationDegrees) > 1e-3f)
            {
                sb.AppendLine("            uniform token[] xformOpOrder = [\"xformOp:rotateY\"]");
                sb.AppendLine(F($"            float xformOp:rotateY = {env.CustomSkyboxRotationDegrees:0.##}"));
            }
        }
        else
        {
            sb.AppendLine(F($"            color3f inputs:color = ({skyR:0.####}, {skyG:0.####}, {skyB:0.####})"));
            sb.AppendLine(F($"            float inputs:intensity = {MathF.Max(0f, env.AmbientEnergy):0.####}"));
        }
        sb.AppendLine("        }");
    }

    private static void WriteTransformSamples(StringBuilder sb, string indent, ExportTransformSample[] samples)
    {
        if (samples.Length == 0)
            return;

        var first = samples[0];
        var isAnimated = samples.Length > 1 && samples.Any(s =>
            Vector3.DistanceSquared(s.Position, first.Position) > 1e-8f ||
            Vector3.DistanceSquared(s.Scale, first.Scale) > 1e-8f ||
            MathF.Abs(Quaternion.Dot(s.Rotation, first.Rotation)) < 0.999999f);

        sb.AppendLine($"{indent}uniform token[] xformOpOrder = [\"xformOp:transform\"]");
        if (!isAnimated)
        {
            sb.Append($"{indent}matrix4d xformOp:transform = ");
            AppendMatrix4d(sb, first.ToRowMajorMatrix());
            sb.AppendLine();
            return;
        }

        sb.AppendLine($"{indent}matrix4d xformOp:transform.timeSamples = {{");
        for (var i = 0; i < samples.Length; i++)
        {
            sb.Append(F($"{indent}    {i}: "));
            AppendMatrix4d(sb, samples[i].ToRowMajorMatrix());
            sb.AppendLine(i + 1 < samples.Length ? "," : string.Empty);
        }
        sb.AppendLine($"{indent}}}");
    }

    private static void WriteStaticTransform(StringBuilder sb, string indent, ExportTransformSample transform)
    {
        sb.AppendLine($"{indent}uniform token[] xformOpOrder = [\"xformOp:transform\"]");
        sb.Append($"{indent}matrix4d xformOp:transform = ");
        AppendMatrix4d(sb, transform.ToRowMajorMatrix());
        sb.AppendLine();
    }

    private static string[] BuildUsdJointPaths(IReadOnlyList<ExportBoneDefinition> bones)
    {
        var count = bones.Count;
        var paths = new string[count];
        var siblingNamesByParent = new Dictionary<int, HashSet<string>>();

        string ResolvePath(int idx)
        {
            if (paths[idx] is not null)
                return paths[idx];

            var parentIdx = bones[idx].ParentIndex;
            if (!siblingNamesByParent.TryGetValue(parentIdx, out var used))
            {
                used = new HashSet<string>(StringComparer.Ordinal);
                siblingNamesByParent[parentIdx] = used;
            }

            var safeLocal = MakeUniqueIdentifier(bones[idx].Name, $"Bone_{idx}", used);
            if (parentIdx >= 0 && parentIdx < count && parentIdx != idx)
            {
                paths[idx] = $"{ResolvePath(parentIdx)}/{safeLocal}";
            }
            else
            {
                paths[idx] = safeLocal;
            }

            return paths[idx];
        }

        for (var i = 0; i < count; i++)
            ResolvePath(i);

        return paths;
    }

    private static float ComputeFocalLengthMm(float verticalFovDegrees)
    {
        var clamped = Math.Clamp(verticalFovDegrees, 5f, 150f);
        var halfRad = clamped * (MathF.PI / 360f);
        return VerticalApertureMm / (2f * MathF.Tan(halfRad));
    }

    private static bool IsIdentity(ExportTransformSample t) =>
        t.Position.LengthSquared() < 1e-10f &&
        Vector3.DistanceSquared(t.Scale, Vector3.One) < 1e-10f &&
        MathF.Abs(Quaternion.Dot(t.Rotation, Quaternion.Identity)) > 0.999999f;

    private static void AppendVec3(StringBuilder sb, Vector3 v) =>
        sb.Append(F($"({v.X:0.#####}, {v.Y:0.#####}, {v.Z:0.#####})"));

    private static void AppendMatrix4d(StringBuilder sb, Matrix4x4 m) =>
        sb.Append(F($"( ({m.M11:0.######}, {m.M12:0.######}, {m.M13:0.######}, {m.M14:0.######}), ({m.M21:0.######}, {m.M22:0.######}, {m.M23:0.######}, {m.M24:0.######}), ({m.M31:0.######}, {m.M32:0.######}, {m.M33:0.######}, {m.M34:0.######}), ({m.M41:0.######}, {m.M42:0.######}, {m.M43:0.######}, {m.M44:0.######}) )"));

    private static string GetTextureFileName(int index, ExportTextureAsset texture) =>
        $"tex_{index}_{SanitizeFileStem(texture.Name)}.png";

    private static string MakeUniqueIdentifier(string? raw, string fallback, HashSet<string> used)
    {
        var baseName = MakeSafeIdentifier(raw, fallback);
        if (used.Add(baseName))
            return baseName;

        var suffix = 2;
        while (!used.Add($"{baseName}_{suffix}"))
            suffix++;
        return $"{baseName}_{suffix}";
    }

    private static string MakeSafeIdentifier(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        var result = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(result))
            return fallback;
        if (char.IsDigit(result[0]))
            result = "_" + result;
        return result;
    }

    private static string SanitizeFileStem(string? raw)
    {
        var safe = MakeSafeIdentifier(raw, "scene");
        return safe.Length > 48 ? safe[..48] : safe;
    }

    private static string EscapeUsdString(string? raw) =>
        (raw ?? string.Empty).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        for (var i = 0; i < data.Length; i++)
            crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
