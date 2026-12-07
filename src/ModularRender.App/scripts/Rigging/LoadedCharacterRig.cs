using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;

namespace ModularRender.App.Rigging;

/// <summary>
/// Runtime Godot representation of a character loaded through <see cref="IGodotCharacterRigAdapter"/>.
/// </summary>
public sealed class LoadedCharacterRig
{
    public required Node3D RootNode { get; init; }
    public required Skeleton3D Skeleton { get; init; }
    public required AnimationPlayer AnimationPlayer { get; init; }
    public required SkeletonProfileHumanoid HumanoidProfile { get; init; }
    public required BoneMap BoneMap { get; init; }
    public required RigBoneMapping BoneMapping { get; init; }
    public required NodePath SkeletonPathFromAnimationRoot { get; init; }

    /// <summary>
    /// Optional parsed VRM 0.x or VRM 1.0 metadata (humanoid overrides, expressions, MToon, SpringBone).
    /// </summary>
    public VrmDocumentMetadata? VrmMetadata { get; init; }

    /// <summary>
    /// Unified secondary-motion definition (SpringBone chains &amp; colliders) extracted from VRM or MMD.
    /// </summary>
    public SecondaryMotionRigDefinition SecondaryMotionRig { get; init; } = SecondaryMotionRigDefinition.Empty;

    /// <summary>
    /// True when the character rig ships with authored textured or VRM MToon materials that should be
    /// preserved by <c>LookbookViewportController</c> (except in Clay Mannequin sculpt mode).
    /// </summary>
    public bool HasAuthoredTexturedMaterials { get; init; }
}

/// <summary>
/// Godot-specific extension of <see cref="ICharacterRigAdapter"/> responsible for instantiating
/// 3D rigs and retargeting modular animation clips onto a character's <see cref="Skeleton3D"/>.
/// </summary>
public interface IGodotCharacterRigAdapter : ICharacterRigAdapter
{
    LoadedCharacterRig LoadCharacter(string filePath);

    Animation? LoadAndRetargetClip(
        string clipFilePath,
        string clipName,
        LoadedCharacterRig targetRig,
        bool mirror = false);
}
