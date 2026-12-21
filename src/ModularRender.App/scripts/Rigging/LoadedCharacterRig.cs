using System;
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
/// Toggleable costume/mesh part binding on a <see cref="LoadedCharacterRig"/> supporting both
/// native <see cref="Node3D.Visible"/> (MMD per-material meshes &amp; single-surface glTF/VRM nodes)
/// and per-surface vertex-discard hiding (merged multi-surface glTF/VRM meshes).
/// </summary>
public sealed record CharacterMeshPartBinding(
    string PartName,
    MeshInstance3D MeshInstance,
    int SurfaceIndex,
    bool IsWholeMeshNode,
    Material? OriginalSurfaceOverride = null);

/// <summary>
/// Named visibility preset (e.g., extracted from MMD PMX alpha-hiding material morphs such as "Hat Off").
/// </summary>
public sealed record CharacterMeshPartPreset(
    string Name,
    IReadOnlyList<string> HiddenPartNames);

/// <summary>
/// Runtime Godot representation of a character loaded through <see cref="IGodotCharacterRigAdapter"/>.
/// </summary>
public sealed class LoadedCharacterRig
{
    private static ShaderMaterial? _hiddenSurfaceMaterial;

    public static ShaderMaterial HiddenSurfaceMaterial
    {
        get
        {
            if (_hiddenSurfaceMaterial is null || !GodotObject.IsInstanceValid(_hiddenSurfaceMaterial))
            {
                var shader = new Shader
                {
                    Code = "shader_type spatial;\nvoid vertex() { POSITION = vec4(0.0); }\n"
                };
                _hiddenSurfaceMaterial = new ShaderMaterial { Shader = shader };
            }

            return _hiddenSurfaceMaterial;
        }
    }

    public static bool IsHiddenSurfaceMaterial(Material? mat) =>
        mat is not null && ReferenceEquals(mat, _hiddenSurfaceMaterial);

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
    /// Toggleable mesh/material costume parts exposed to the Character Inspector and timed State Cues.
    /// </summary>
    public IReadOnlyList<CharacterMeshPartBinding> MeshParts { get; init; } = [];

    /// <summary>
    /// Optional 1-click costume visibility presets (e.g., MMD PMX alpha-hiding material morphs).
    /// </summary>
    public IReadOnlyList<CharacterMeshPartPreset> MeshPartPresets { get; init; } = [];

    /// <summary>
    /// True when the character rig ships with authored textured or VRM MToon materials that should be
    /// preserved by <c>LookbookViewportController</c> (except in Clay Mannequin sculpt mode).
    /// </summary>
    public bool HasAuthoredTexturedMaterials { get; init; }

    /// <summary>
    /// Deterministically applies hidden/visible state across all <see cref="MeshParts"/>.
    /// </summary>
    public void ApplyHiddenMeshParts(IReadOnlySet<string> hiddenParts)
    {
        for (var i = 0; i < MeshParts.Count; i++)
        {
            var part = MeshParts[i];
            if (!GodotObject.IsInstanceValid(part.MeshInstance))
                continue;

            var isHidden = hiddenParts.Count > 0 && hiddenParts.Contains(part.PartName);
            if (part.IsWholeMeshNode)
            {
                if (part.MeshInstance.Visible == isHidden)
                    part.MeshInstance.Visible = !isHidden;
            }
            else
            {
                var desiredOverride = isHidden ? HiddenSurfaceMaterial : part.OriginalSurfaceOverride;
                if (part.MeshInstance.GetSurfaceOverrideMaterial(part.SurfaceIndex) != desiredOverride)
                    part.MeshInstance.SetSurfaceOverrideMaterial(part.SurfaceIndex, desiredOverride);
            }
        }
    }
}

/// <summary>
/// Godot-specific extension of <see cref="ICharacterRigAdapter"/> responsible for instantiating
/// 3D rigs and retargeting modular animation clips onto a character's <see cref="Skeleton3D"/>.
/// </summary>
public interface IGodotCharacterRigAdapter : ICharacterRigAdapter
{
    LoadedCharacterRig LoadCharacter(string filePath);

    LoadedCharacterRig LoadCharacter(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
        => LoadCharacter(filePath);

    Animation? LoadAndRetargetClip(
        string clipFilePath,
        string clipName,
        LoadedCharacterRig targetRig,
        bool mirror = false);
}
