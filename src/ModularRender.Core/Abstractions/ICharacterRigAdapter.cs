namespace ModularRender.Core.Abstractions;

/// <summary>
/// Abstraction over character model/rig loading and skeletal retargeting.
/// Phase 1 implements glTF 2.0 + Godot SkeletonProfileHumanoid, keeping the door open for VRM later.
/// </summary>
public interface ICharacterRigAdapter
{
    string FormatName { get; }
    bool CanLoad(string filePath);
}
