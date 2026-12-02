using Godot;
using ModularRender.Core.Abstractions;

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
