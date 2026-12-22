using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Pure-C# COLLADA 1.4.1 (<c>.dae</c>) parser supporting rigged characters (<c>&lt;skin&gt;</c>
/// skeletons, <c>&lt;morph&gt;</c> facial/body blendshapes, <c>Z_UP</c>/<c>Y_UP</c>/<c>X_UP</c>
/// coordinate conversion, unit scaling, and external textures) as well as static 3D props and scenery.
/// Zero Godot or external library dependencies.
/// </summary>
public static class ColladaParser
{
    public static bool IsColladaFilePath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        string.Equals(Path.GetExtension(filePath), ".dae", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Fast lightweight scan extracting all relative image file paths referenced in
    /// <c>&lt;library_images&gt;/&lt;image&gt;/&lt;init_from&gt;</c> for portable <c>.mrender</c> embedding.
    /// </summary>
    public static IReadOnlyList<string> ExtractReferencedTexturePaths(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return [];

        try
        {
            using var stream = File.OpenRead(filePath);
            var xdoc = XDocument.Load(stream, LoadOptions.None);
            var root = xdoc.Root;
            if (root is null)
                return [];

            var ns = root.GetDefaultNamespace();
            return ParseImages(root, ns).Values
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static ColladaDocument ParseFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("COLLADA file path is required.", nameof(filePath));

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"COLLADA file not found: '{filePath}'.", filePath);

        using var stream = File.OpenRead(filePath);
        return ParseStream(stream, filePath);
    }

    public static ColladaDocument ParseXml(string xmlContent, string? sourcePath = null)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
            throw new InvalidDataException("COLLADA XML content is empty.");

        var xdoc = XDocument.Parse(xmlContent, LoadOptions.None);
        return ParseXDocument(xdoc, sourcePath);
    }

    public static ColladaDocument ParseStream(Stream stream, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var xdoc = XDocument.Load(stream, LoadOptions.None);
        return ParseXDocument(xdoc, sourcePath);
    }

    private static ColladaDocument ParseXDocument(XDocument xdoc, string? sourcePath)
    {
        var root = xdoc.Root ?? throw new InvalidDataException("COLLADA document has no root element.");
        var ns = root.GetDefaultNamespace();
        var warnings = new List<string>();

        var version = (string?)root.Attribute("version") ?? "1.4.1";
        var assetEl = root.Element(ns + "asset");
        var authoringTool = assetEl?.Descendants(ns + "authoring_tool").FirstOrDefault()?.Value?.Trim();
        var upAxis = ParseUpAxis(assetEl?.Element(ns + "up_axis")?.Value);
        var unitMeters = ParseFloatAttr(assetEl?.Element(ns + "unit"), "meter", 1.0f);
        if (!float.IsFinite(unitMeters) || unitMeters <= 0f)
            unitMeters = 1.0f;

        // 1. Parse images, effects, and materials
        var imagesById = ParseImages(root, ns);
        var effectsById = ParseEffects(root, ns, imagesById);
        var materialsById = ParseMaterials(root, ns, effectsById);

        // 2. Parse raw geometries (positions, normals, UVs, primitives)
        var rawGeometries = ParseGeometries(root, ns);

        // 3. Parse controllers (<skin> and <morph>)
        var (skinsById, morphsById, morphsByBaseGeomId) = ParseControllers(root, ns);

        // 4. Parse active visual_scene: joints + scene mesh instances
        var visualScene = ResolveVisualScene(root, ns);
        var joints = new List<ColladaJoint>();
        var jointIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        var jointIndexBySid = new Dictionary<string, int>(StringComparer.Ordinal);
        var jointIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        var sceneInstances = new List<RawSceneInstance>();

        if (visualScene is not null)
        {
            foreach (var topNode in visualScene.Elements(ns + "node"))
            {
                TraverseSceneNode(
                    topNode,
                    ns,
                    parentWorldCollada: Matrix4x4.Identity,
                    parentJointIndex: -1,
                    upAxis,
                    unitMeters,
                    joints,
                    jointIndexById,
                    jointIndexBySid,
                    jointIndexByName,
                    sceneInstances);
            }
        }

        // 5. Materialize mesh objects (skinned & static) with vertex weights and morph targets
        var meshes = new List<ColladaMeshObject>(sceneInstances.Count);
        foreach (var inst in sceneInstances)
        {
            var meshObj = BuildMeshObject(
                inst,
                rawGeometries,
                skinsById,
                morphsById,
                morphsByBaseGeomId,
                joints,
                jointIndexById,
                jointIndexBySid,
                jointIndexByName,
                upAxis,
                unitMeters,
                warnings);

            if (meshObj is not null)
                meshes.Add(meshObj);
        }

        var docName = !string.IsNullOrWhiteSpace(sourcePath)
            ? Path.GetFileNameWithoutExtension(sourcePath)
            : (string?)visualScene?.Attribute("name") ?? "ColladaModel";

        return new ColladaDocument
        {
            Name = string.IsNullOrWhiteSpace(docName) ? "ColladaModel" : docName,
            SourcePath = sourcePath,
            Version = version,
            AuthoringTool = authoringTool,
            UpAxis = upAxis,
            UnitMeters = unitMeters,
            Joints = joints,
            Meshes = meshes,
            Materials = materialsById,
            Warnings = warnings
        };
    }

    // --- Images, Effects & Materials ---

    private static Dictionary<string, string> ParseImages(XElement root, XNamespace ns)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var lib = root.Element(ns + "library_images");
        if (lib is null)
            return map;

        foreach (var img in lib.Elements(ns + "image"))
        {
            var id = (string?)img.Attribute("id");
            var initFrom = img.Element(ns + "init_from")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(initFrom))
                continue;

            map[id] = NormalizeColladaFileUri(initFrom);
        }

        return map;
    }

    private static Dictionary<string, ColladaMaterial> ParseEffects(
        XElement root,
        XNamespace ns,
        Dictionary<string, string> imagesById)
    {
        var map = new Dictionary<string, ColladaMaterial>(StringComparer.Ordinal);
        var lib = root.Element(ns + "library_effects");
        if (lib is null)
            return map;

        foreach (var eff in lib.Elements(ns + "effect"))
        {
            var id = (string?)eff.Attribute("id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var profile = eff.Element(ns + "profile_COMMON");
            if (profile is null)
            {
                map[id] = new ColladaMaterial { Id = id, Name = (string?)eff.Attribute("name") ?? id };
                continue;
            }

            // Map surface sid -> image id, sampler2D sid -> surface sid
            var surfaceToImage = new Dictionary<string, string>(StringComparer.Ordinal);
            var samplerToSurface = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var newparam in profile.Elements(ns + "newparam"))
            {
                var sid = (string?)newparam.Attribute("sid");
                if (string.IsNullOrWhiteSpace(sid))
                    continue;

                var surface = newparam.Element(ns + "surface");
                var initFrom = surface?.Element(ns + "init_from")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(initFrom))
                    surfaceToImage[sid] = initFrom;

                var sampler = newparam.Element(ns + "sampler2D");
                var source = sampler?.Element(ns + "source")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(source))
                    samplerToSurface[sid] = source;
            }

            string? ResolveTexture(XElement? container)
            {
                var texEl = container?.Element(ns + "texture");
                var texRef = (string?)texEl?.Attribute("texture");
                if (string.IsNullOrWhiteSpace(texRef))
                    return null;

                if (samplerToSurface.TryGetValue(texRef, out var surfSid) &&
                    surfaceToImage.TryGetValue(surfSid, out var imgId) &&
                    imagesById.TryGetValue(imgId, out var path))
                {
                    return path;
                }

                if (surfaceToImage.TryGetValue(texRef, out var directImgId) &&
                    imagesById.TryGetValue(directImgId, out var directPath))
                {
                    return directPath;
                }

                return imagesById.TryGetValue(texRef, out var rawPath) ? rawPath : null;
            }

            var tech = profile.Element(ns + "technique");
            var shader = tech?.Element(ns + "phong")
                ?? tech?.Element(ns + "lambert")
                ?? tech?.Element(ns + "blinn")
                ?? tech?.Element(ns + "constant");

            var diffuseEl = shader?.Element(ns + "diffuse");
            var specularEl = shader?.Element(ns + "specular");
            var emissionEl = shader?.Element(ns + "emission");
            var ambientEl = shader?.Element(ns + "ambient");
            var transparentEl = shader?.Element(ns + "transparent");
            var transparencyEl = shader?.Element(ns + "transparency");
            var shininessEl = shader?.Element(ns + "shininess");

            var diffuseColor = ParseColor4(diffuseEl?.Element(ns + "color")?.Value, Vector4.One);
            var specularColor = ParseColor4(specularEl?.Element(ns + "color")?.Value, new Vector4(0.2f, 0.2f, 0.2f, 1f));
            var emissionColor = ParseColor4(emissionEl?.Element(ns + "color")?.Value, Vector4.Zero);
            var shininess = ParseFloat(shininessEl?.Element(ns + "float")?.Value, 24f);
            var transparency = ParseFloat(transparencyEl?.Element(ns + "float")?.Value, 1f);

            var diffuseTex = ResolveTexture(diffuseEl);
            var specularTex = ResolveTexture(specularEl);
            var ambientTex = ResolveTexture(ambientEl);
            var alphaTex = ResolveTexture(transparentEl);

            // Normal / bump map is commonly stored inside <extra><technique><bump><texture .../>
            string? normalTex = null;
            foreach (var bump in profile.Descendants(ns + "bump"))
            {
                normalTex = ResolveTexture(bump);
                if (!string.IsNullOrWhiteSpace(normalTex))
                    break;
            }

            // Determine effective opacity cleanly (COLLADA A_ONE default: transparency=1 means opaque unless alpha < 1)
            var opacity = 1f;
            if (transparentEl is not null)
            {
                var opaqueMode = ((string?)transparentEl.Attribute("opaque") ?? "A_ONE").Trim().ToUpperInvariant();
                var transCol = ParseColor4(transparentEl.Element(ns + "color")?.Value, Vector4.One);
                if (alphaTex is null)
                {
                    opacity = opaqueMode == "RGB_ZERO"
                        ? Math.Clamp(1f - (transCol.X * transparency), 0f, 1f)
                        : Math.Clamp(transCol.W * transparency, 0f, 1f);
                }
            }

            map[id] = new ColladaMaterial
            {
                Id = id,
                Name = (string?)eff.Attribute("name") ?? id,
                DiffuseColor = diffuseColor,
                SpecularColor = specularColor,
                EmissionColor = emissionColor,
                Shininess = shininess,
                Opacity = opacity,
                DiffuseTexturePath = diffuseTex,
                NormalTexturePath = normalTex,
                SpecularTexturePath = specularTex,
                AlphaTexturePath = alphaTex,
                AmbientTexturePath = ambientTex
            };
        }

        return map;
    }

    private static Dictionary<string, ColladaMaterial> ParseMaterials(
        XElement root,
        XNamespace ns,
        Dictionary<string, ColladaMaterial> effectsById)
    {
        var map = new Dictionary<string, ColladaMaterial>(StringComparer.Ordinal);
        var lib = root.Element(ns + "library_materials");
        if (lib is null)
            return map;

        foreach (var mat in lib.Elements(ns + "material"))
        {
            var id = (string?)mat.Attribute("id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var name = (string?)mat.Attribute("name") ?? id;
            var effectUrl = TrimFragment((string?)mat.Element(ns + "instance_effect")?.Attribute("url"));
            if (!string.IsNullOrWhiteSpace(effectUrl) && effectsById.TryGetValue(effectUrl, out var effect))
            {
                map[id] = effect with { Id = id, Name = name };
            }
            else
            {
                map[id] = new ColladaMaterial { Id = id, Name = name };
            }
        }

        return map;
    }

    // --- Geometries ---

    private sealed class RawGeometry
    {
        public required string Id { get; init; }
        public required Vector3[] Positions { get; init; }
        public Vector3[]? VertexNormals { get; init; }
        public Vector2[]? VertexUvs { get; init; }
        public required Dictionary<string, float[]> FloatSources { get; init; }
        public required Dictionary<string, int> SourceStrides { get; init; }
        public required string VerticesId { get; init; }
        public required List<RawPrimitiveSet> Primitives { get; init; }
    }

    private sealed class RawPrimitiveSet
    {
        public required string MaterialSymbol { get; init; }
        public required int VertexOffset { get; init; }
        public int NormalOffset { get; init; } = -1;
        public string? NormalSourceId { get; init; }
        public int TexCoordOffset { get; init; } = -1;
        public string? TexCoordSourceId { get; init; }
        public required int Stride { get; init; }
        public required int[] TriangulatedTuples { get; init; } // Stride ints per corner, 3 corners per triangle
    }

    private static Dictionary<string, RawGeometry> ParseGeometries(XElement root, XNamespace ns)
    {
        var map = new Dictionary<string, RawGeometry>(StringComparer.Ordinal);
        var lib = root.Element(ns + "library_geometries");
        if (lib is null)
            return map;

        foreach (var geomEl in lib.Elements(ns + "geometry"))
        {
            var id = (string?)geomEl.Attribute("id");
            var meshEl = geomEl.Element(ns + "mesh");
            if (string.IsNullOrWhiteSpace(id) || meshEl is null)
                continue;

            var floatSources = new Dictionary<string, float[]>(StringComparer.Ordinal);
            var sourceStrides = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var srcEl in meshEl.Elements(ns + "source"))
            {
                var srcId = (string?)srcEl.Attribute("id");
                var fa = srcEl.Element(ns + "float_array");
                if (string.IsNullOrWhiteSpace(srcId) || fa is null)
                    continue;

                var accessor = srcEl.Element(ns + "technique_common")?.Element(ns + "accessor");
                var stride = ParseIntAttr(accessor, "stride", 3);
                floatSources[srcId] = ParseFloatArray(fa.Value);
                sourceStrides[srcId] = Math.Max(1, stride);
            }

            var vertsEl = meshEl.Element(ns + "vertices");
            var vertsId = (string?)vertsEl?.Attribute("id") ?? string.Empty;
            string? posSourceId = null;
            string? vertNormalSourceId = null;
            string? vertUvSourceId = null;

            if (vertsEl is not null)
            {
                foreach (var inp in vertsEl.Elements(ns + "input"))
                {
                    var sem = ((string?)inp.Attribute("semantic") ?? string.Empty).ToUpperInvariant();
                    var src = TrimFragment((string?)inp.Attribute("source"));
                    if (sem == "POSITION" && posSourceId is null)
                        posSourceId = src;
                    else if (sem == "NORMAL" && vertNormalSourceId is null)
                        vertNormalSourceId = src;
                    else if (sem == "TEXCOORD" && vertUvSourceId is null)
                        vertUvSourceId = src;
                }
            }

            if (string.IsNullOrWhiteSpace(posSourceId) || !floatSources.TryGetValue(posSourceId, out var posFloats))
                continue;

            var posStride = sourceStrides.GetValueOrDefault(posSourceId, 3);
            var posCount = posFloats.Length / posStride;
            var positions = new Vector3[posCount];
            for (var i = 0; i < posCount; i++)
            {
                var o = i * posStride;
                positions[i] = new Vector3(
                    posFloats[o],
                    o + 1 < posFloats.Length ? posFloats[o + 1] : 0f,
                    o + 2 < posFloats.Length ? posFloats[o + 2] : 0f);
            }

            Vector3[]? vertNormals = null;
            if (!string.IsNullOrWhiteSpace(vertNormalSourceId) && floatSources.TryGetValue(vertNormalSourceId, out var nFloats))
            {
                var nStride = sourceStrides.GetValueOrDefault(vertNormalSourceId, 3);
                var nCount = nFloats.Length / nStride;
                vertNormals = new Vector3[nCount];
                for (var i = 0; i < nCount; i++)
                {
                    var o = i * nStride;
                    vertNormals[i] = new Vector3(nFloats[o], nFloats[o + 1], nFloats[o + 2]);
                }
            }

            Vector2[]? vertUvs = null;
            if (!string.IsNullOrWhiteSpace(vertUvSourceId) && floatSources.TryGetValue(vertUvSourceId, out var uvFloats))
            {
                var uvStride = sourceStrides.GetValueOrDefault(vertUvSourceId, 2);
                var uvCount = uvFloats.Length / uvStride;
                vertUvs = new Vector2[uvCount];
                for (var i = 0; i < uvCount; i++)
                {
                    var o = i * uvStride;
                    vertUvs[i] = new Vector2(uvFloats[o], uvFloats[o + 1]);
                }
            }

            var primitives = new List<RawPrimitiveSet>();
            foreach (var child in meshEl.Elements())
            {
                var localName = child.Name.LocalName;
                if (localName is "triangles" or "polylist" or "polygons")
                {
                    var prim = ParsePrimitiveElement(child, ns, localName);
                    if (prim is not null)
                        primitives.Add(prim);
                }
            }

            map[id] = new RawGeometry
            {
                Id = id,
                Positions = positions,
                VertexNormals = vertNormals,
                VertexUvs = vertUvs,
                FloatSources = floatSources,
                SourceStrides = sourceStrides,
                VerticesId = vertsId,
                Primitives = primitives
            };
        }

        return map;
    }

    private static RawPrimitiveSet? ParsePrimitiveElement(XElement elem, XNamespace ns, string kind)
    {
        var materialSymbol = (string?)elem.Attribute("material") ?? string.Empty;
        var vertexOffset = -1;
        var normalOffset = -1;
        string? normalSourceId = null;
        var texCoordOffset = -1;
        string? texCoordSourceId = null;
        var maxOffset = 0;

        foreach (var inp in elem.Elements(ns + "input"))
        {
            var sem = ((string?)inp.Attribute("semantic") ?? string.Empty).ToUpperInvariant();
            var offset = ParseIntAttr(inp, "offset", 0);
            var src = TrimFragment((string?)inp.Attribute("source"));
            if (offset > maxOffset)
                maxOffset = offset;

            if (sem == "VERTEX" && vertexOffset < 0)
            {
                vertexOffset = offset;
            }
            else if (sem == "NORMAL" && normalOffset < 0)
            {
                normalOffset = offset;
                normalSourceId = src;
            }
            else if (sem == "TEXCOORD" && texCoordOffset < 0)
            {
                texCoordOffset = offset;
                texCoordSourceId = src;
            }
        }

        if (vertexOffset < 0)
            return null;

        var stride = maxOffset + 1;

        if (kind == "triangles")
        {
            var pEl = elem.Element(ns + "p");
            if (pEl is null)
                return null;

            var raw = ParseIntArray(pEl.Value);
            var triCount = raw.Length / (stride * 3);
            if (triCount <= 0)
                return null;

            var trimmedLen = triCount * stride * 3;
            var tuples = raw.Length == trimmedLen ? raw : raw[..trimmedLen];
            return new RawPrimitiveSet
            {
                MaterialSymbol = materialSymbol,
                VertexOffset = vertexOffset,
                NormalOffset = normalOffset,
                NormalSourceId = normalSourceId,
                TexCoordOffset = texCoordOffset,
                TexCoordSourceId = texCoordSourceId,
                Stride = stride,
                TriangulatedTuples = tuples
            };
        }

        if (kind == "polylist")
        {
            var vcountEl = elem.Element(ns + "vcount");
            var pEl = elem.Element(ns + "p");
            if (vcountEl is null || pEl is null)
                return null;

            var vcounts = ParseIntArray(vcountEl.Value);
            var raw = ParseIntArray(pEl.Value);
            var triList = new List<int>(raw.Length);
            var cursor = 0;

            for (var poly = 0; poly < vcounts.Length; poly++)
            {
                var n = vcounts[poly];
                if (n < 3 || cursor + (n * stride) > raw.Length)
                {
                    cursor += Math.Max(0, n) * stride;
                    continue;
                }

                // Fan triangulation: (0, k, k+1)
                for (var k = 1; k < n - 1; k++)
                {
                    AppendTuple(triList, raw, cursor, stride);
                    AppendTuple(triList, raw, cursor + (k * stride), stride);
                    AppendTuple(triList, raw, cursor + ((k + 1) * stride), stride);
                }

                cursor += n * stride;
            }

            if (triList.Count == 0)
                return null;

            return new RawPrimitiveSet
            {
                MaterialSymbol = materialSymbol,
                VertexOffset = vertexOffset,
                NormalOffset = normalOffset,
                NormalSourceId = normalSourceId,
                TexCoordOffset = texCoordOffset,
                TexCoordSourceId = texCoordSourceId,
                Stride = stride,
                TriangulatedTuples = triList.ToArray()
            };
        }

        // <polygons> has multiple <p> children
        var polyTris = new List<int>();
        foreach (var pEl in elem.Elements(ns + "p"))
        {
            var raw = ParseIntArray(pEl.Value);
            var n = raw.Length / stride;
            if (n < 3)
                continue;

            for (var k = 1; k < n - 1; k++)
            {
                AppendTuple(polyTris, raw, 0, stride);
                AppendTuple(polyTris, raw, k * stride, stride);
                AppendTuple(polyTris, raw, (k + 1) * stride, stride);
            }
        }

        if (polyTris.Count == 0)
            return null;

        return new RawPrimitiveSet
        {
            MaterialSymbol = materialSymbol,
            VertexOffset = vertexOffset,
            NormalOffset = normalOffset,
            NormalSourceId = normalSourceId,
            TexCoordOffset = texCoordOffset,
            TexCoordSourceId = texCoordSourceId,
            Stride = stride,
            TriangulatedTuples = polyTris.ToArray()
        };
    }

    private static void AppendTuple(List<int> dest, int[] src, int offset, int stride)
    {
        for (var i = 0; i < stride; i++)
            dest.Add(src[offset + i]);
    }

    // --- Controllers (<skin> and <morph>) ---

    private sealed class RawSkinController
    {
        public required string ControllerId { get; init; }
        public required string SourceId { get; init; }
        public Matrix4x4 BindShapeMatrix { get; init; } = Matrix4x4.Identity;
        public required string[] JointNames { get; init; }
        public required Matrix4x4[] InverseBindMatrices { get; init; }
        public required (int B0, int B1, int B2, int B3, float W0, float W1, float W2, float W3)[] VertexInfluences { get; init; }
    }

    private sealed class RawMorphController
    {
        public required string ControllerId { get; init; }
        public required string BaseGeometryId { get; init; }
        public required bool IsRelative { get; init; }
        public required string[] TargetGeometryIds { get; init; }
    }

    private static (
        Dictionary<string, RawSkinController> SkinsById,
        Dictionary<string, RawMorphController> MorphsById,
        Dictionary<string, List<RawMorphController>> MorphsByBaseGeomId) ParseControllers(XElement root, XNamespace ns)
    {
        var skins = new Dictionary<string, RawSkinController>(StringComparer.Ordinal);
        var morphs = new Dictionary<string, RawMorphController>(StringComparer.Ordinal);
        var morphsByGeom = new Dictionary<string, List<RawMorphController>>(StringComparer.Ordinal);

        var lib = root.Element(ns + "library_controllers");
        if (lib is null)
            return (skins, morphs, morphsByGeom);

        foreach (var ctrlEl in lib.Elements(ns + "controller"))
        {
            var ctrlId = (string?)ctrlEl.Attribute("id");
            if (string.IsNullOrWhiteSpace(ctrlId))
                continue;

            var skinEl = ctrlEl.Element(ns + "skin");
            if (skinEl is not null)
            {
                var parsedSkin = ParseSkinElement(ctrlId, skinEl, ns);
                if (parsedSkin is not null)
                    skins[ctrlId] = parsedSkin;
            }

            var morphEl = ctrlEl.Element(ns + "morph");
            if (morphEl is not null)
            {
                var parsedMorph = ParseMorphElement(ctrlId, morphEl, ns);
                if (parsedMorph is not null)
                {
                    morphs[ctrlId] = parsedMorph;
                    if (!morphsByGeom.TryGetValue(parsedMorph.BaseGeometryId, out var list))
                    {
                        list = [];
                        morphsByGeom[parsedMorph.BaseGeometryId] = list;
                    }

                    list.Add(parsedMorph);
                }
            }
        }

        return (skins, morphs, morphsByGeom);
    }

    private static RawSkinController? ParseSkinElement(string ctrlId, XElement skinEl, XNamespace ns)
    {
        var sourceId = TrimFragment((string?)skinEl.Attribute("source"));
        if (string.IsNullOrWhiteSpace(sourceId))
            return null;

        var bsmEl = skinEl.Element(ns + "bind_shape_matrix");
        var bindShape = bsmEl is not null ? ParseColladaMatrix(bsmEl.Value) : Matrix4x4.Identity;

        var nameSources = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var floatSources = new Dictionary<string, float[]>(StringComparer.Ordinal);

        foreach (var srcEl in skinEl.Elements(ns + "source"))
        {
            var srcId = (string?)srcEl.Attribute("id");
            if (string.IsNullOrWhiteSpace(srcId))
                continue;

            var nameArr = srcEl.Element(ns + "Name_array") ?? srcEl.Element(ns + "IDREF_array");
            if (nameArr is not null)
                nameSources[srcId] = SplitWhitespace(nameArr.Value);

            var floatArr = srcEl.Element(ns + "float_array");
            if (floatArr is not null)
                floatSources[srcId] = ParseFloatArray(floatArr.Value);
        }

        string? jointSrcId = null;
        string? ibmSrcId = null;
        var jointsEl = skinEl.Element(ns + "joints");
        if (jointsEl is not null)
        {
            foreach (var inp in jointsEl.Elements(ns + "input"))
            {
                var sem = ((string?)inp.Attribute("semantic") ?? string.Empty).ToUpperInvariant();
                var src = TrimFragment((string?)inp.Attribute("source"));
                if (sem == "JOINT")
                    jointSrcId = src;
                else if (sem == "INV_BIND_MATRIX")
                    ibmSrcId = src;
            }
        }

        if (string.IsNullOrWhiteSpace(jointSrcId) || !nameSources.TryGetValue(jointSrcId, out var jointNames))
            return null;

        var ibms = new Matrix4x4[jointNames.Length];
        if (!string.IsNullOrWhiteSpace(ibmSrcId) && floatSources.TryGetValue(ibmSrcId, out var ibmFloats))
        {
            for (var i = 0; i < jointNames.Length; i++)
            {
                var off = i * 16;
                ibms[i] = off + 16 <= ibmFloats.Length
                    ? CreateRowVectorMatrixFromColladaFloats(ibmFloats, off)
                    : Matrix4x4.Identity;
            }
        }
        else
        {
            Array.Fill(ibms, Matrix4x4.Identity);
        }

        // Parse <vertex_weights>
        var vwEl = skinEl.Element(ns + "vertex_weights");
        if (vwEl is null)
            return null;

        var jointOffset = 0;
        var weightOffset = 1;
        string? weightSrcId = null;
        var maxOffset = 1;

        foreach (var inp in vwEl.Elements(ns + "input"))
        {
            var sem = ((string?)inp.Attribute("semantic") ?? string.Empty).ToUpperInvariant();
            var off = ParseIntAttr(inp, "offset", 0);
            if (off > maxOffset)
                maxOffset = off;

            if (sem == "JOINT")
                jointOffset = off;
            else if (sem == "WEIGHT")
            {
                weightOffset = off;
                weightSrcId = TrimFragment((string?)inp.Attribute("source"));
            }
        }

        var weightsArr = !string.IsNullOrWhiteSpace(weightSrcId) && floatSources.TryGetValue(weightSrcId, out var wf)
            ? wf
            : [];
        var vcounts = ParseIntArray(vwEl.Element(ns + "vcount")?.Value ?? string.Empty);
        var vIndices = ParseIntArray(vwEl.Element(ns + "v")?.Value ?? string.Empty);
        var stride = maxOffset + 1;

        var influences = new (int B0, int B1, int B2, int B3, float W0, float W1, float W2, float W3)[vcounts.Length];
        var cursor = 0;
        var tempPairs = new List<(int JointIdx, float Weight)>(8);

        for (var vi = 0; vi < vcounts.Length; vi++)
        {
            var cnt = vcounts[vi];
            tempPairs.Clear();

            for (var k = 0; k < cnt; k++)
            {
                var tupleStart = cursor + (k * stride);
                if (tupleStart + stride > vIndices.Length)
                    break;

                var jIdx = vIndices[tupleStart + jointOffset];
                var wIdx = vIndices[tupleStart + weightOffset];
                if (jIdx < 0 || jIdx >= jointNames.Length || wIdx < 0 || wIdx >= weightsArr.Length)
                    continue;

                var w = weightsArr[wIdx];
                if (float.IsFinite(w) && w > 1e-6f)
                    tempPairs.Add((jIdx, w));
            }

            cursor += Math.Max(0, cnt) * stride;

            if (tempPairs.Count == 0)
            {
                influences[vi] = (0, 0, 0, 0, 1f, 0f, 0f, 0f);
                continue;
            }

            if (tempPairs.Count > 4)
                tempPairs.Sort((a, b) => b.Weight.CompareTo(a.Weight));

            var take = Math.Min(4, tempPairs.Count);
            float sum = 0f;
            for (var i = 0; i < take; i++)
                sum += tempPairs[i].Weight;
            var invSum = sum > 1e-6f ? 1f / sum : 1f;

            var b0 = tempPairs[0].JointIdx;
            var w0 = tempPairs[0].Weight * invSum;
            var b1 = take > 1 ? tempPairs[1].JointIdx : 0;
            var w1 = take > 1 ? tempPairs[1].Weight * invSum : 0f;
            var b2 = take > 2 ? tempPairs[2].JointIdx : 0;
            var w2 = take > 2 ? tempPairs[2].Weight * invSum : 0f;
            var b3 = take > 3 ? tempPairs[3].JointIdx : 0;
            var w3 = take > 3 ? tempPairs[3].Weight * invSum : 0f;

            influences[vi] = (b0, b1, b2, b3, w0, w1, w2, w3);
        }

        return new RawSkinController
        {
            ControllerId = ctrlId,
            SourceId = sourceId,
            BindShapeMatrix = bindShape,
            JointNames = jointNames,
            InverseBindMatrices = ibms,
            VertexInfluences = influences
        };
    }

    private static RawMorphController? ParseMorphElement(string ctrlId, XElement morphEl, XNamespace ns)
    {
        var baseGeomId = TrimFragment((string?)morphEl.Attribute("source"));
        if (string.IsNullOrWhiteSpace(baseGeomId))
            return null;

        var method = ((string?)morphEl.Attribute("method") ?? "NORMALIZED").Trim().ToUpperInvariant();
        var isRelative = method == "RELATIVE";

        var targetsEl = morphEl.Element(ns + "targets");
        string? targetSrcId = null;
        if (targetsEl is not null)
        {
            foreach (var inp in targetsEl.Elements(ns + "input"))
            {
                var sem = ((string?)inp.Attribute("semantic") ?? string.Empty).ToUpperInvariant();
                if (sem == "MORPH_TARGET")
                {
                    targetSrcId = TrimFragment((string?)inp.Attribute("source"));
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(targetSrcId))
            return null;

        var srcEl = morphEl.Elements(ns + "source")
            .FirstOrDefault(s => string.Equals((string?)s.Attribute("id"), targetSrcId, StringComparison.Ordinal));
        var arrEl = srcEl?.Element(ns + "IDREF_array") ?? srcEl?.Element(ns + "Name_array");
        if (arrEl is null)
            return null;

        var targetIds = SplitWhitespace(arrEl.Value);
        if (targetIds.Length == 0)
            return null;

        return new RawMorphController
        {
            ControllerId = ctrlId,
            BaseGeometryId = baseGeomId,
            IsRelative = isRelative,
            TargetGeometryIds = targetIds
        };
    }

    // --- Visual Scene Traversal ---

    private sealed class RawSceneInstance
    {
        public required string NodeId { get; init; }
        public required string Name { get; init; }
        public required Matrix4x4 WorldTransformCollada { get; init; }
        public string? ControllerId { get; init; }
        public string? GeometryId { get; init; }
        public required Dictionary<string, string> MaterialSymbolMap { get; init; }
    }

    private static XElement? ResolveVisualScene(XElement root, XNamespace ns)
    {
        var libVs = root.Element(ns + "library_visual_scenes");
        if (libVs is null)
            return null;

        var sceneUrl = TrimFragment((string?)root.Element(ns + "scene")?.Element(ns + "instance_visual_scene")?.Attribute("url"));
        if (!string.IsNullOrWhiteSpace(sceneUrl))
        {
            var matched = libVs.Elements(ns + "visual_scene")
                .FirstOrDefault(vs => string.Equals((string?)vs.Attribute("id"), sceneUrl, StringComparison.Ordinal));
            if (matched is not null)
                return matched;
        }

        return libVs.Elements(ns + "visual_scene").FirstOrDefault();
    }

    private static void TraverseSceneNode(
        XElement nodeEl,
        XNamespace ns,
        Matrix4x4 parentWorldCollada,
        int parentJointIndex,
        ColladaUpAxis upAxis,
        float unitMeters,
        List<ColladaJoint> joints,
        Dictionary<string, int> jointIndexById,
        Dictionary<string, int> jointIndexBySid,
        Dictionary<string, int> jointIndexByName,
        List<RawSceneInstance> instances)
    {
        var id = (string?)nodeEl.Attribute("id") ?? string.Empty;
        var sid = (string?)nodeEl.Attribute("sid") ?? string.Empty;
        var name = (string?)nodeEl.Attribute("name") ?? (string.IsNullOrWhiteSpace(id) ? "Node" : id);
        var type = ((string?)nodeEl.Attribute("type") ?? "NODE").Trim().ToUpperInvariant();

        var localCollada = ParseNodeLocalTransform(nodeEl, ns);
        // Row-vector convention: world = local * parentWorld
        var worldCollada = localCollada * parentWorldCollada;

        var currentJointIndex = parentJointIndex;
        if (type == "JOINT")
        {
            var jointIdx = joints.Count;
            var worldGodot = ColladaDocument.ConvertMatrixToGodot(worldCollada, upAxis, unitMeters);
            Matrix4x4 localGodot;
            if (parentJointIndex >= 0 && Matrix4x4.Invert(joints[parentJointIndex].WorldTransform, out var invParentWorld))
                localGodot = worldGodot * invParentWorld;
            else
                localGodot = worldGodot;

            var joint = new ColladaJoint
            {
                Index = jointIdx,
                Id = id,
                Sid = string.IsNullOrWhiteSpace(sid) ? name : sid,
                Name = name,
                ParentIndex = parentJointIndex,
                LocalTransform = localGodot,
                WorldTransform = worldGodot
            };
            joints.Add(joint);

            if (!string.IsNullOrWhiteSpace(id))
                jointIndexById.TryAdd(id, jointIdx);
            if (!string.IsNullOrWhiteSpace(joint.Sid))
                jointIndexBySid.TryAdd(joint.Sid, jointIdx);
            if (!string.IsNullOrWhiteSpace(name))
                jointIndexByName.TryAdd(name, jointIdx);

            currentJointIndex = jointIdx;
        }

        foreach (var instCtrl in nodeEl.Elements(ns + "instance_controller"))
        {
            var ctrlId = TrimFragment((string?)instCtrl.Attribute("url"));
            if (string.IsNullOrWhiteSpace(ctrlId))
                continue;

            instances.Add(new RawSceneInstance
            {
                NodeId = id,
                Name = name,
                WorldTransformCollada = worldCollada,
                ControllerId = ctrlId,
                MaterialSymbolMap = ParseMaterialBindings(instCtrl, ns)
            });
        }

        foreach (var instGeom in nodeEl.Elements(ns + "instance_geometry"))
        {
            var geomId = TrimFragment((string?)instGeom.Attribute("url"));
            if (string.IsNullOrWhiteSpace(geomId))
                continue;

            instances.Add(new RawSceneInstance
            {
                NodeId = id,
                Name = name,
                WorldTransformCollada = worldCollada,
                GeometryId = geomId,
                MaterialSymbolMap = ParseMaterialBindings(instGeom, ns)
            });
        }

        foreach (var child in nodeEl.Elements(ns + "node"))
        {
            TraverseSceneNode(
                child,
                ns,
                worldCollada,
                currentJointIndex,
                upAxis,
                unitMeters,
                joints,
                jointIndexById,
                jointIndexBySid,
                jointIndexByName,
                instances);
        }
    }

    private static Dictionary<string, string> ParseMaterialBindings(XElement instanceEl, XNamespace ns)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var instMat in instanceEl.Descendants(ns + "instance_material"))
        {
            var symbol = (string?)instMat.Attribute("symbol");
            var target = TrimFragment((string?)instMat.Attribute("target"));
            if (!string.IsNullOrWhiteSpace(symbol) && !string.IsNullOrWhiteSpace(target))
                map[symbol] = target;
        }

        return map;
    }

    // --- Mesh Materialization (Skin + Morph + Coordinate Conversion) ---

    private static ColladaMeshObject? BuildMeshObject(
        RawSceneInstance inst,
        Dictionary<string, RawGeometry> rawGeometries,
        Dictionary<string, RawSkinController> skinsById,
        Dictionary<string, RawMorphController> morphsById,
        Dictionary<string, List<RawMorphController>> morphsByBaseGeomId,
        List<ColladaJoint> joints,
        Dictionary<string, int> jointIndexById,
        Dictionary<string, int> jointIndexBySid,
        Dictionary<string, int> jointIndexByName,
        ColladaUpAxis upAxis,
        float unitMeters,
        List<string> warnings)
    {
        RawSkinController? skin = null;
        RawMorphController? morph = null;
        string? geomId = inst.GeometryId;

        if (!string.IsNullOrWhiteSpace(inst.ControllerId))
        {
            if (skinsById.TryGetValue(inst.ControllerId, out skin))
            {
                if (morphsById.TryGetValue(skin.SourceId, out morph))
                    geomId = morph.BaseGeometryId;
                else
                    geomId = skin.SourceId;
            }
            else if (morphsById.TryGetValue(inst.ControllerId, out morph))
            {
                geomId = morph.BaseGeometryId;
            }
        }

        if (string.IsNullOrWhiteSpace(geomId) || !rawGeometries.TryGetValue(geomId, out var rawGeom))
            return null;

        // Blender COLLADA often places <morph source="#BaseMesh"> alongside <skin source="#BaseMesh">
        if (morph is null && morphsByBaseGeomId.TryGetValue(geomId, out var attachedMorphs) && attachedMorphs.Count > 0)
            morph = attachedMorphs[0];

        if (rawGeom.Primitives.Count == 0)
            return null;

        // Map skin joint indices to document joint indices & convert IBMs into Godot Y_UP meter space
        var skinJointToDocJoint = Array.Empty<int>();
        var inverseBindByDocJoint = new Dictionary<int, Matrix4x4>();
        var isSkinned = skin is not null && joints.Count > 0;
        var bindShape = skin?.BindShapeMatrix ?? Matrix4x4.Identity;

        if (isSkinned && skin is not null)
        {
            skinJointToDocJoint = new int[skin.JointNames.Length];
            for (var sj = 0; sj < skin.JointNames.Length; sj++)
            {
                var docIdx = ResolveJointIndex(skin.JointNames[sj], jointIndexBySid, jointIndexByName, jointIndexById);
                if (docIdx < 0)
                {
                    docIdx = 0;
                    warnings.Add($"Skin '{skin.ControllerId}' referenced unknown joint '{skin.JointNames[sj]}'.");
                }

                skinJointToDocJoint[sj] = docIdx;
                if (sj < skin.InverseBindMatrices.Length)
                {
                    inverseBindByDocJoint[docIdx] = ColladaDocument.ConvertMatrixToGodot(
                        skin.InverseBindMatrices[sj],
                        upAxis,
                        unitMeters);
                }
            }
        }

        var worldGodot = ColladaDocument.ConvertMatrixToGodot(inst.WorldTransformCollada, upAxis, unitMeters);
        var vertexTransform = isSkinned ? bindShape : Matrix4x4.Identity;

        // Build deduplicated expanded vertices and per-primitive triangle index lists
        var vertices = new List<ColladaVertex>();
        var vertexDedup = new Dictionary<(int PosIdx, int NrmIdx, int UvIdx), int>();
        var surfaces = new List<ColladaMeshSurface>(rawGeom.Primitives.Count);

        foreach (var prim in rawGeom.Primitives)
        {
            var cornerCount = prim.TriangulatedTuples.Length / prim.Stride;
            if (cornerCount < 3)
                continue;

            float[]? nrmFloats = null;
            var nrmStride = 3;
            if (prim.NormalOffset >= 0 && !string.IsNullOrWhiteSpace(prim.NormalSourceId) &&
                rawGeom.FloatSources.TryGetValue(prim.NormalSourceId, out nrmFloats))
            {
                nrmStride = rawGeom.SourceStrides.GetValueOrDefault(prim.NormalSourceId, 3);
            }

            float[]? uvFloats = null;
            var uvStride = 2;
            if (prim.TexCoordOffset >= 0 && !string.IsNullOrWhiteSpace(prim.TexCoordSourceId) &&
                rawGeom.FloatSources.TryGetValue(prim.TexCoordSourceId, out uvFloats))
            {
                uvStride = rawGeom.SourceStrides.GetValueOrDefault(prim.TexCoordSourceId, 2);
            }

            var indices = new int[cornerCount];
            for (var c = 0; c < cornerCount; c++)
            {
                var baseIdx = c * prim.Stride;
                var posIdx = prim.TriangulatedTuples[baseIdx + prim.VertexOffset];
                if ((uint)posIdx >= (uint)rawGeom.Positions.Length)
                    posIdx = 0;

                var nrmIdx = prim.NormalOffset >= 0 ? prim.TriangulatedTuples[baseIdx + prim.NormalOffset] : -1;
                var uvIdx = prim.TexCoordOffset >= 0 ? prim.TriangulatedTuples[baseIdx + prim.TexCoordOffset] : -1;

                var key = (posIdx, nrmIdx, uvIdx);
                if (!vertexDedup.TryGetValue(key, out var vertIdx))
                {
                    var rawPos = Vector3.Transform(rawGeom.Positions[posIdx], vertexTransform);
                    var posGodot = ColladaDocument.ConvertPositionToGodot(rawPos, upAxis, unitMeters);

                    var rawNrm = Vector3.UnitY;
                    if (nrmFloats is not null && nrmIdx >= 0 && (nrmIdx * nrmStride) + 2 < nrmFloats.Length)
                    {
                        var o = nrmIdx * nrmStride;
                        rawNrm = new Vector3(nrmFloats[o], nrmFloats[o + 1], nrmFloats[o + 2]);
                    }
                    else if (rawGeom.VertexNormals is not null && (uint)posIdx < (uint)rawGeom.VertexNormals.Length)
                    {
                        rawNrm = rawGeom.VertexNormals[posIdx];
                    }

                    rawNrm = Vector3.TransformNormal(rawNrm, vertexTransform);
                    var nrmGodot = ColladaDocument.ConvertDirectionToGodot(rawNrm, upAxis);

                    var uvGodot = Vector2.Zero;
                    if (uvFloats is not null && uvIdx >= 0 && (uvIdx * uvStride) + 1 < uvFloats.Length)
                    {
                        var o = uvIdx * uvStride;
                        // COLLADA UV origin is bottom-left; flip V for Godot top-left texture coordinates
                        uvGodot = new Vector2(uvFloats[o], 1.0f - uvFloats[o + 1]);
                    }
                    else if (rawGeom.VertexUvs is not null && (uint)posIdx < (uint)rawGeom.VertexUvs.Length)
                    {
                        var uv = rawGeom.VertexUvs[posIdx];
                        uvGodot = new Vector2(uv.X, 1.0f - uv.Y);
                    }

                    int b0 = 0, b1 = 0, b2 = 0, b3 = 0;
                    float w0 = 0f, w1 = 0f, w2 = 0f, w3 = 0f;
                    if (isSkinned && skin is not null && (uint)posIdx < (uint)skin.VertexInfluences.Length)
                    {
                        var inf = skin.VertexInfluences[posIdx];
                        b0 = skinJointToDocJoint[inf.B0];
                        b1 = skinJointToDocJoint[inf.B1];
                        b2 = skinJointToDocJoint[inf.B2];
                        b3 = skinJointToDocJoint[inf.B3];
                        w0 = inf.W0;
                        w1 = inf.W1;
                        w2 = inf.W2;
                        w3 = inf.W3;
                    }

                    vertIdx = vertices.Count;
                    vertices.Add(new ColladaVertex(posGodot, nrmGodot, uvGodot, b0, b1, b2, b3, w0, w1, w2, w3, posIdx));
                    vertexDedup[key] = vertIdx;
                }

                indices[c] = vertIdx;
            }

            inst.MaterialSymbolMap.TryGetValue(prim.MaterialSymbol, out var resolvedMatId);
            surfaces.Add(new ColladaMeshSurface
            {
                MaterialSymbol = prim.MaterialSymbol,
                MaterialId = resolvedMatId,
                Indices = indices
            });
        }

        if (vertices.Count == 0 || surfaces.Count == 0)
            return null;

        // Build morph targets if present
        var morphTargets = BuildMorphTargets(morph, rawGeom, vertices, vertexTransform, upAxis, unitMeters, rawGeometries);

        return new ColladaMeshObject
        {
            NodeId = inst.NodeId,
            Name = inst.Name,
            GeometryId = geomId,
            IsSkinned = isSkinned,
            WorldTransform = worldGodot,
            Vertices = vertices.ToArray(),
            Surfaces = surfaces,
            MorphTargets = morphTargets,
            InverseBindMatrices = inverseBindByDocJoint
        };
    }

    private static IReadOnlyList<ColladaMorphTarget> BuildMorphTargets(
        RawMorphController? morph,
        RawGeometry baseGeom,
        List<ColladaVertex> expandedVertices,
        Matrix4x4 vertexTransform,
        ColladaUpAxis upAxis,
        float unitMeters,
        Dictionary<string, RawGeometry> rawGeometries)
    {
        if (morph is null || morph.TargetGeometryIds.Length == 0)
            return [];

        // Map source position index -> list of expanded vertex indices referencing it
        var expandedBySourcePos = new List<int>[baseGeom.Positions.Length];
        for (var ev = 0; ev < expandedVertices.Count; ev++)
        {
            var sp = expandedVertices[ev].SourcePositionIndex;
            if ((uint)sp >= (uint)expandedBySourcePos.Length)
                continue;

            expandedBySourcePos[sp] ??= new List<int>(2);
            expandedBySourcePos[sp].Add(ev);
        }

        var result = new List<ColladaMorphTarget>(morph.TargetGeometryIds.Length);
        var basePrefix = $"{baseGeom.Id}_morph_";

        foreach (var targetGeomId in morph.TargetGeometryIds)
        {
            if (!rawGeometries.TryGetValue(targetGeomId, out var targetGeom))
                continue;

            var count = Math.Min(baseGeom.Positions.Length, targetGeom.Positions.Length);
            var deltas = new List<ColladaMorphDelta>();

            for (var sp = 0; sp < count; sp++)
            {
                var expList = expandedBySourcePos[sp];
                if (expList is null)
                    continue;

                var rawDelta = morph.IsRelative
                    ? Vector3.TransformNormal(targetGeom.Positions[sp], vertexTransform)
                    : Vector3.Transform(targetGeom.Positions[sp], vertexTransform) -
                      Vector3.Transform(baseGeom.Positions[sp], vertexTransform);

                if (rawDelta.LengthSquared() <= 1e-10f)
                    continue;

                var deltaGodot = ColladaDocument.ConvertPositionToGodot(rawDelta, upAxis, unitMeters);
                if (deltaGodot.LengthSquared() <= 1e-10f)
                    continue;

                for (var k = 0; k < expList.Count; k++)
                    deltas.Add(new ColladaMorphDelta(expList[k], deltaGodot));
            }

            if (deltas.Count == 0)
                continue;

            var cleanName = targetGeomId.StartsWith(basePrefix, StringComparison.Ordinal)
                ? targetGeomId[basePrefix.Length..]
                : targetGeomId;

            result.Add(new ColladaMorphTarget
            {
                Name = cleanName,
                Deltas = deltas
            });
        }

        return result;
    }

    private static int ResolveJointIndex(
        string skinJointName,
        Dictionary<string, int> bySid,
        Dictionary<string, int> byName,
        Dictionary<string, int> byId)
    {
        if (bySid.TryGetValue(skinJointName, out var idx))
            return idx;
        if (byName.TryGetValue(skinJointName, out idx))
            return idx;
        if (byId.TryGetValue(skinJointName, out idx))
            return idx;

        // Fallback: Blender sometimes exports skin joint SID with spaces replaced by '_'
        var alt = skinJointName.Replace('_', ' ');
        if (byName.TryGetValue(alt, out idx))
            return idx;

        return -1;
    }

    // --- Transform & Primitive Parsing Helpers ---

    private static Matrix4x4 ParseNodeLocalTransform(XElement nodeEl, XNamespace ns)
    {
        // COLLADA applies child transform elements in document order: M_col = T1 * T2 * ... * Tn.
        // In System.Numerics row-vector convention (transposed), that is Tn_sn * ... * T2_sn * T1_sn.
        var result = Matrix4x4.Identity;
        foreach (var child in nodeEl.Elements())
        {
            var localName = child.Name.LocalName;
            Matrix4x4 step;
            switch (localName)
            {
                case "matrix":
                    step = ParseColladaMatrix(child.Value);
                    break;
                case "translate":
                {
                    var v = ParseFloatArray(child.Value);
                    step = v.Length >= 3 ? Matrix4x4.CreateTranslation(v[0], v[1], v[2]) : Matrix4x4.Identity;
                    break;
                }
                case "rotate":
                {
                    var v = ParseFloatArray(child.Value);
                    if (v.Length >= 4)
                    {
                        var axis = new Vector3(v[0], v[1], v[2]);
                        var len = axis.Length();
                        if (len > 1e-6f)
                        {
                            var radians = v[3] * (MathF.PI / 180f);
                            // CreateFromAxisAngle builds a row-vector matrix for right-handed rotation
                            step = Matrix4x4.CreateFromAxisAngle(axis / len, radians);
                        }
                        else
                        {
                            step = Matrix4x4.Identity;
                        }
                    }
                    else
                    {
                        step = Matrix4x4.Identity;
                    }
                    break;
                }
                case "scale":
                {
                    var v = ParseFloatArray(child.Value);
                    step = v.Length >= 3 ? Matrix4x4.CreateScale(v[0], v[1], v[2]) : Matrix4x4.Identity;
                    break;
                }
                default:
                    continue;
            }

            result = step * result;
        }

        return result;
    }

    private static Matrix4x4 ParseColladaMatrix(string text)
    {
        var v = ParseFloatArray(text);
        return v.Length >= 16 ? CreateRowVectorMatrixFromColladaFloats(v, 0) : Matrix4x4.Identity;
    }

    private static Matrix4x4 CreateRowVectorMatrixFromColladaFloats(float[] v, int o)
    {
        // Transpose COLLADA column-vector row-major [m00 m01 m02 m03 ...] into System.Numerics row-vector Matrix4x4
        return new Matrix4x4(
            v[o + 0], v[o + 4], v[o + 8],  v[o + 12],
            v[o + 1], v[o + 5], v[o + 9],  v[o + 13],
            v[o + 2], v[o + 6], v[o + 10], v[o + 14],
            v[o + 3], v[o + 7], v[o + 11], v[o + 15]);
    }

    private static ColladaUpAxis ParseUpAxis(string? raw) => (raw?.Trim().ToUpperInvariant()) switch
    {
        "Z_UP" => ColladaUpAxis.ZUp,
        "X_UP" => ColladaUpAxis.XUp,
        _ => ColladaUpAxis.YUp
    };

    private static string TrimFragment(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return string.Empty;

        var trimmed = uri.Trim();
        return trimmed.StartsWith('#') ? trimmed[1..] : trimmed;
    }

    private static string NormalizeColladaFileUri(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[8..];
        else if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..];

        try
        {
            return Uri.UnescapeDataString(trimmed);
        }
        catch (Exception)
        {
            return trimmed;
        }
    }

    private static Vector4 ParseColor4(string? text, Vector4 fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
            return fallback;

        var f = ParseFloatArray(text);
        if (f.Length < 3)
            return fallback;

        return new Vector4(f[0], f[1], f[2], f.Length >= 4 ? f[3] : 1f);
    }

    private static float ParseFloat(string? text, float fallback) =>
        float.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v)
            ? v
            : fallback;

    private static float ParseFloatAttr(XElement? el, string attrName, float fallback) =>
        ParseFloat((string?)el?.Attribute(attrName), fallback);

    private static int ParseIntAttr(XElement? el, string attrName, int fallback) =>
        int.TryParse((string?)el?.Attribute(attrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : fallback;

    private static string[] SplitWhitespace(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static float[] ParseFloatArray(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var tokens = SplitWhitespace(text);
        var result = new float[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            result[i] = float.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v)
                ? v
                : 0f;
        }

        return result;
    }

    private static int[] ParseIntArray(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var tokens = SplitWhitespace(text);
        var result = new int[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            result[i] = int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? v
                : 0;
        }

        return result;
    }
}
