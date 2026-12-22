using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Up-axis declared in a COLLADA <c>&lt;asset&gt;&lt;up_axis&gt;</c> element.
/// </summary>
public enum ColladaUpAxis
{
    YUp = 0,
    ZUp = 1,
    XUp = 2
}

/// <summary>
/// A single joint in a parsed COLLADA skeleton hierarchy, already converted into
/// right-handed Godot <c>Y_UP</c> meter space.
/// </summary>
public sealed record ColladaJoint
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Sid { get; init; }
    public required string Name { get; init; }
    public int ParentIndex { get; init; } = -1;

    /// <summary>
    /// Local rest transform relative to <see cref="ParentIndex"/> in Godot <c>Y_UP</c> meter space
    /// (row-vector <see cref="Matrix4x4"/> convention: translation in <c>M41..M43</c>).
    /// </summary>
    public Matrix4x4 LocalTransform { get; init; } = Matrix4x4.Identity;

    /// <summary>
    /// World rest transform in Godot <c>Y_UP</c> meter space.
    /// </summary>
    public Matrix4x4 WorldTransform { get; init; } = Matrix4x4.Identity;
}

/// <summary>
/// Parsed COLLADA material &amp; texture bindings resolved from <c>&lt;library_materials&gt;</c>,
/// <c>&lt;library_effects&gt;</c>, and <c>&lt;library_images&gt;</c>.
/// </summary>
public sealed record ColladaMaterial
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public Vector4 DiffuseColor { get; init; } = Vector4.One;
    public Vector4 SpecularColor { get; init; } = new(0.2f, 0.2f, 0.2f, 1f);
    public Vector4 EmissionColor { get; init; } = Vector4.Zero;
    public float Shininess { get; init; } = 24f;
    public float Opacity { get; init; } = 1f;
    public string? DiffuseTexturePath { get; init; }
    public string? NormalTexturePath { get; init; }
    public string? SpecularTexturePath { get; init; }
    public string? AlphaTexturePath { get; init; }
    public string? AmbientTexturePath { get; init; }
}

/// <summary>
/// Expanded render vertex in Godot <c>Y_UP</c> meter space with up to 4 normalized bone influences.
/// </summary>
public readonly record struct ColladaVertex(
    Vector3 Position,
    Vector3 Normal,
    Vector2 Uv,
    int Bone0,
    int Bone1,
    int Bone2,
    int Bone3,
    float Weight0,
    float Weight1,
    float Weight2,
    float Weight3,
    int SourcePositionIndex);

/// <summary>
/// A triangle-list material surface belonging to a <see cref="ColladaMeshObject"/>.
/// </summary>
public sealed record ColladaMeshSurface
{
    public required string MaterialSymbol { get; init; }
    public string? MaterialId { get; init; }
    public required int[] Indices { get; init; }
}

/// <summary>
/// Vertex delta entry for a COLLADA <c>&lt;morph&gt;</c> blendshape target, indexed by
/// expanded vertex index inside its owning <see cref="ColladaMeshObject"/>.
/// </summary>
public readonly record struct ColladaMorphDelta(int VertexIndex, Vector3 PositionDelta);

/// <summary>
/// Named facial or body blendshape target extracted from a COLLADA <c>&lt;morph&gt;</c> controller.
/// </summary>
public sealed record ColladaMorphTarget
{
    public required string Name { get; init; }
    public required IReadOnlyList<ColladaMorphDelta> Deltas { get; init; }
}

/// <summary>
/// One scene mesh instance (either skinned via <c>&lt;instance_controller&gt;</c> or static via
/// <c>&lt;instance_geometry&gt;</c>) converted into Godot <c>Y_UP</c> meter space.
/// </summary>
public sealed record ColladaMeshObject
{
    public required string NodeId { get; init; }
    public required string Name { get; init; }
    public required string GeometryId { get; init; }
    public bool IsSkinned { get; init; }
    public Matrix4x4 WorldTransform { get; init; } = Matrix4x4.Identity;
    public required ColladaVertex[] Vertices { get; init; }
    public required IReadOnlyList<ColladaMeshSurface> Surfaces { get; init; }
    public IReadOnlyList<ColladaMorphTarget> MorphTargets { get; init; } = [];

    /// <summary>
    /// Per-joint inverse bind matrices (keyed by <see cref="ColladaJoint.Index"/>) in Godot <c>Y_UP</c> meter space.
    /// </summary>
    public IReadOnlyDictionary<int, Matrix4x4> InverseBindMatrices { get; init; } =
        new Dictionary<int, Matrix4x4>();
}

/// <summary>
/// Pure-C# parsed representation of a COLLADA 1.4.1 (<c>.dae</c>) 3D asset (rigged character or static scene).
/// </summary>
public sealed class ColladaDocument
{
    public required string Name { get; init; }
    public string? SourcePath { get; init; }
    public string Version { get; init; } = "1.4.1";
    public string? AuthoringTool { get; init; }
    public ColladaUpAxis UpAxis { get; init; } = ColladaUpAxis.YUp;
    public float UnitMeters { get; init; } = 1.0f;
    public required IReadOnlyList<ColladaJoint> Joints { get; init; }
    public required IReadOnlyList<ColladaMeshObject> Meshes { get; init; }
    public required IReadOnlyDictionary<string, ColladaMaterial> Materials { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public bool HasSkeleton => Joints.Count > 0;
    public int TotalMorphTargetCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < Meshes.Count; i++)
                count += Meshes[i].MorphTargets.Count;
            return count;
        }
    }

    /// <summary>
    /// Proper right-handed rotation matrix (row-vector convention, <c>det = +1</c>) converting
    /// COLLADA coordinates into Godot <c>Y_UP</c> coordinates:
    /// <list type="bullet">
    /// <item><description><c>Z_UP</c>: <c>(x, y, z) -&gt; (x, z, -y)</c> (Blender front <c>-Y</c> becomes Godot <c>+Z</c>)</description></item>
    /// <item><description><c>X_UP</c>: <c>(x, y, z) -&gt; (-y, x, z)</c></description></item>
    /// <item><description><c>Y_UP</c>: Identity</description></item>
    /// </list>
    /// </summary>
    public static Matrix4x4 BuildAxisConversionMatrix(ColladaUpAxis upAxis) => upAxis switch
    {
        ColladaUpAxis.ZUp => new Matrix4x4(
            1f, 0f, 0f, 0f,
            0f, 0f, -1f, 0f,
            0f, 1f, 0f, 0f,
            0f, 0f, 0f, 1f),

        ColladaUpAxis.XUp => new Matrix4x4(
            0f, 1f, 0f, 0f,
            -1f, 0f, 0f, 0f,
            0f, 0f, 1f, 0f,
            0f, 0f, 0f, 1f),

        _ => Matrix4x4.Identity
    };

    public static Matrix4x4 ConvertMatrixToGodot(Matrix4x4 colladaRowVectorMatrix, ColladaUpAxis upAxis, float unitMeters)
    {
        var scaled = ScaleMatrixTranslation(colladaRowVectorMatrix, unitMeters);
        if (upAxis == ColladaUpAxis.YUp)
            return scaled;

        var c = BuildAxisConversionMatrix(upAxis);
        var cInv = Matrix4x4.Transpose(c);
        return cInv * scaled * c;
    }

    public static Vector3 ConvertPositionToGodot(Vector3 colladaPos, ColladaUpAxis upAxis, float unitMeters)
    {
        var scaled = colladaPos * unitMeters;
        return upAxis == ColladaUpAxis.YUp
            ? scaled
            : Vector3.Transform(scaled, BuildAxisConversionMatrix(upAxis));
    }

    public static Vector3 ConvertDirectionToGodot(Vector3 colladaDir, ColladaUpAxis upAxis)
    {
        var converted = upAxis == ColladaUpAxis.YUp
            ? colladaDir
            : Vector3.TransformNormal(colladaDir, BuildAxisConversionMatrix(upAxis));
        var lenSq = converted.LengthSquared();
        return lenSq > 1e-10f ? converted / MathF.Sqrt(lenSq) : Vector3.UnitY;
    }

    public static Matrix4x4 ScaleMatrixTranslation(Matrix4x4 m, float scale)
    {
        if (MathF.Abs(scale - 1f) < 1e-6f)
            return m;

        return m with
        {
            M41 = m.M41 * scale,
            M42 = m.M42 * scale,
            M43 = m.M43 * scale
        };
    }
}
