using System.Collections.Generic;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;

namespace ModularRender.App.Rigging;

/// <summary>
/// Deterministic bone-to-bone local delta inheritance rule (used by MMD PMX D-bones such as
/// <c>左足D</c>/<c>左ひざD</c>/<c>左足首D</c>, arm twist bones <c>左腕捩1..3</c>, and hip/shoulder cancel bones).
/// </summary>
public readonly record struct BoneTransformInheritanceRule(
    int TargetBoneIndex,
    int SourceBoneIndex,
    float Weight,
    bool InheritRotation,
    bool InheritTranslation);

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
    /// Topologically ordered MMD append/inherit transform rules evaluated after animation &amp; Contact IK.
    /// </summary>
    public IReadOnlyList<BoneTransformInheritanceRule> BoneInheritanceRules { get; init; } = [];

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
