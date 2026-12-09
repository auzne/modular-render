using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Detected MikuMikuDance model container format.
/// </summary>
public enum MmdModelFormat
{
    Pmx,
    Pmd
}

/// <summary>
/// Per-vertex skinning &amp; attribute record parsed from a <c>.pmx</c> or <c>.pmd</c> file
/// (stored in MMD native left-handed coordinates prior to Godot conversion).
/// </summary>
public readonly record struct MmdVertex(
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
    float Weight3);

public enum MmdSphereMode
{
    None = 0,
    Multiply = 1,
    Add = 2,
    SubTexture = 3
}

public sealed record MmdMaterial
{
    public required string Name { get; init; }
    public string? NameEnglish { get; init; }
    public SceneColor DiffuseColor { get; init; } = new(1f, 1f, 1f, 1f);
    public SceneColor SpecularColor { get; init; } = new(0.2f, 0.2f, 0.2f, 1f);
    public float SpecularPower { get; init; } = 8f;
    public SceneColor AmbientColor { get; init; } = new(0.3f, 0.3f, 0.3f, 1f);
    public bool DoubleSided { get; init; }
    public bool DrawEdge { get; init; }
    public SceneColor EdgeColor { get; init; } = new(0.08f, 0.08f, 0.10f, 1f);
    public float EdgeSize { get; init; } = 1.0f;
    public string? DiffuseTexturePath { get; init; }
    public string? SphereTexturePath { get; init; }
    public MmdSphereMode SphereMode { get; init; } = MmdSphereMode.None;
    public string? ToonTexturePath { get; init; }
    public int IndexOffset { get; init; }
    public int IndexCount { get; init; }
}

public sealed record MmdBone
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public string? NameEnglish { get; init; }
    public Vector3 Position { get; init; }
    public int ParentIndex { get; init; } = -1;
    public int Layer { get; init; }
    public bool IsIk { get; init; }
    public bool InheritRotation { get; init; }
    public bool InheritTranslation { get; init; }
    public int InheritParentIndex { get; init; } = -1;
    public float InheritWeight { get; init; }
}

public readonly record struct MmdVertexMorphOffset(int VertexIndex, Vector3 Offset);

public sealed record MmdVertexMorph
{
    public required string Name { get; init; }
    public string? NameEnglish { get; init; }
    public byte Panel { get; init; }
    public required IReadOnlyList<MmdVertexMorphOffset> Offsets { get; init; }
}

/// <summary>
/// PMX material morph (type 8) that hides one or more materials by zeroing their diffuse alpha
/// (used on MMD models for 1-click costume/accessory toggles such as "Hat Off" or "Jacket Off").
/// </summary>
public sealed record MmdMaterialVisibilityMorph
{
    public required string Name { get; init; }
    public string? NameEnglish { get; init; }
    public required IReadOnlyList<int> HiddenMaterialIndices { get; init; }
}

public enum MmdRigidBodyShape
{
    Sphere = 0,
    Box = 1,
    Capsule = 2
}

public enum MmdRigidBodyMode
{
    FollowBone = 0,
    Dynamic = 1,
    DynamicWithBonePosition = 2
}

public sealed record MmdRigidBody
{
    public required string Name { get; init; }
    public int BoneIndex { get; init; } = -1;
    public byte GroupIndex { get; init; }
    public ushort CollisionGroupMask { get; init; } = 0xFFFF;
    public MmdRigidBodyShape Shape { get; init; } = MmdRigidBodyShape.Sphere;
    public Vector3 ShapeSize { get; init; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 Position { get; init; }
    public Vector3 RotationRadians { get; init; }
    public float Mass { get; init; } = 1.0f;
    public float LinearDamping { get; init; } = 0.5f;
    public float AngularDamping { get; init; } = 0.5f;
    public float Restitution { get; init; }
    public float Friction { get; init; } = 0.5f;
    public MmdRigidBodyMode Mode { get; init; } = MmdRigidBodyMode.FollowBone;
}

public sealed record MmdJoint
{
    public required string Name { get; init; }
    public int RigidBodyIndexA { get; init; } = -1;
    public int RigidBodyIndexB { get; init; } = -1;
    public Vector3 Position { get; init; }
    public Vector3 RotationRadians { get; init; }
    public Vector3 PositionLimitMin { get; init; }
    public Vector3 PositionLimitMax { get; init; }
    public Vector3 RotationLimitMin { get; init; }
    public Vector3 RotationLimitMax { get; init; }
    public Vector3 SpringPosition { get; init; }
    public Vector3 SpringRotation { get; init; }
}

/// <summary>
/// Engine-agnostic MMD model parsed from <c>.pmx</c> (2.0 / 2.1) or <c>.pmd</c> (1.0).
/// </summary>
public sealed record MmdModelDocument
{
    /// <summary>
    /// Standard MMD-unit to meter conversion factor (20 MMD units ≈ 1.60 m).
    /// </summary>
    public const float DefaultMetersPerMmdUnit = 0.08f;

    public required MmdModelFormat Format { get; init; }
    public required float Version { get; init; }
    public required string Name { get; init; }
    public string? NameEnglish { get; init; }
    public string? Comment { get; init; }
    public string? SourcePath { get; init; }

    public required IReadOnlyList<MmdVertex> Vertices { get; init; }
    public required int[] Indices { get; init; }
    public required IReadOnlyList<string> Textures { get; init; }
    public required IReadOnlyList<MmdMaterial> Materials { get; init; }
    public required IReadOnlyList<MmdBone> Bones { get; init; }
    public required IReadOnlyList<MmdVertexMorph> VertexMorphs { get; init; }
    public IReadOnlyList<MmdMaterialVisibilityMorph> MaterialVisibilityMorphs { get; init; } = [];
    public IReadOnlyList<MmdRigidBody> RigidBodies { get; init; } = [];
    public IReadOnlyList<MmdJoint> Joints { get; init; } = [];

    /// <summary>
    /// Converts a position from MMD left-handed units to Godot/glTF right-handed meters (<c>(x, y, -z) * scale</c>).
    /// </summary>
    public static Vector3 ToGodotPosition(Vector3 mmdPos, float metersPerUnit = DefaultMetersPerMmdUnit)
        => new(mmdPos.X * metersPerUnit, mmdPos.Y * metersPerUnit, -mmdPos.Z * metersPerUnit);

    /// <summary>
    /// Converts a direction/normal vector from MMD left-handed space to Godot/glTF right-handed space (<c>(x, y, -z)</c>).
    /// </summary>
    public static Vector3 ToGodotDirection(Vector3 mmdDir)
        => new(mmdDir.X, mmdDir.Y, -mmdDir.Z);

    /// <summary>
    /// Converts a rotation quaternion from MMD left-handed (DirectX) coordinates to Godot/glTF
    /// right-handed coordinates (<c>(-x, -y, z, w)</c>, normalized).
    /// </summary>
    public static Quaternion ToGodotQuaternion(Quaternion mmdQuat)
    {
        var q = new Quaternion(-mmdQuat.X, -mmdQuat.Y, mmdQuat.Z, mmdQuat.W);
        var lenSq = q.LengthSquared();
        return lenSq > 1e-12f && float.IsFinite(lenSq) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }

    /// <summary>
    /// Returns all unique, normalized relative texture paths referenced by materials in this model.
    /// </summary>
    public IReadOnlyList<string> GetReferencedRelativeTexturePaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        void AddIfValid(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;

            var normalized = raw.Replace('\\', '/').Trim().TrimStart('/');
            if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
                return;

            if (seen.Add(normalized))
                result.Add(normalized);
        }

        foreach (var tex in Textures)
            AddIfValid(tex);

        foreach (var mat in Materials)
        {
            AddIfValid(mat.DiffuseTexturePath);
            AddIfValid(mat.SphereTexturePath);
            AddIfValid(mat.ToonTexturePath);
        }

        return result;
    }
}
