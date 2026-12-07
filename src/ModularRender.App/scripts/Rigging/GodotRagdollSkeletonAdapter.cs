using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using NumQuaternion = System.Numerics.Quaternion;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Adapts a Godot <see cref="LoadedCharacterRig"/> (<see cref="Skeleton3D"/> + <see cref="RigBoneMapping"/>)
/// and its live world transform to the engine-agnostic <see cref="IRagdollSkeletonAdapter"/> interface
/// for deterministic XPBD ragdoll baking.
/// </summary>
public sealed class GodotRagdollSkeletonAdapter : IRagdollSkeletonAdapter
{
    private readonly Skeleton3D _skeleton;
    private readonly Dictionary<HumanoidBone, int> _canonicalBoneIndices = [];
    private Transform3D _skeletonWorldTransform = Transform3D.Identity;
    private float _worldScale = 1.0f;

    public GodotRagdollSkeletonAdapter(LoadedCharacterRig rig)
    {
        ArgumentNullException.ThrowIfNull(rig);
        _skeleton = rig.Skeleton;

        var boneCount = _skeleton.GetBoneCount();
        foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>())
        {
            if (!rig.BoneMapping.TryGetBoneName(bone, out var boneName) || string.IsNullOrWhiteSpace(boneName))
                continue;

            var idx = _skeleton.FindBone(boneName);
            if (idx < 0)
            {
                for (var i = 0; i < boneCount; i++)
                {
                    if (string.Equals(_skeleton.GetBoneName(i), boneName, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            if (idx >= 0)
                _canonicalBoneIndices[bone] = idx;
        }
    }

    public int BoneCount => _skeleton.GetBoneCount();

    public void UpdateWorldTransform(Transform3D skeletonWorldTransform, float characterScale)
    {
        _skeletonWorldTransform = skeletonWorldTransform;
        _worldScale = MathF.Max(1e-3f, float.IsFinite(characterScale) ? characterScale : 1.0f);
    }

    public int FindCanonicalBone(HumanoidBone bone)
    {
        return _canonicalBoneIndices.TryGetValue(bone, out var idx) ? idx : -1;
    }

    public string GetBoneName(int boneIndex) => _skeleton.GetBoneName(boneIndex);

    public int GetBoneParent(int boneIndex) => _skeleton.GetBoneParent(boneIndex);

    public NumVector3 GetBoneLocalRestPosition(int boneIndex)
    {
        var p = _skeleton.GetBoneRest(boneIndex).Origin;
        return new NumVector3(p.X, p.Y, p.Z);
    }

    public NumQuaternion GetBoneLocalRestRotation(int boneIndex)
    {
        var q = _skeleton.GetBoneRest(boneIndex).Basis.Orthonormalized().GetRotationQuaternion();
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    public NumVector3 GetBoneLocalPosePosition(int boneIndex)
    {
        var p = _skeleton.GetBonePosePosition(boneIndex);
        return new NumVector3(p.X, p.Y, p.Z);
    }

    public NumQuaternion GetBoneLocalPoseRotation(int boneIndex)
    {
        var q = _skeleton.GetBonePoseRotation(boneIndex);
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    public NumVector3 GetBoneWorldPosition(int boneIndex)
    {
        var world = _skeletonWorldTransform * _skeleton.GetBoneGlobalPose(boneIndex).Origin;
        return new NumVector3(world.X, world.Y, world.Z);
    }

    public NumQuaternion GetBoneWorldRotation(int boneIndex)
    {
        var basis = (_skeletonWorldTransform.Basis * _skeleton.GetBoneGlobalPose(boneIndex).Basis).Orthonormalized();
        var q = basis.GetRotationQuaternion();
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    public NumVector3 GetRootWorldPosition()
    {
        var o = _skeletonWorldTransform.Origin;
        return new NumVector3(o.X, o.Y, o.Z);
    }

    public NumQuaternion GetRootWorldRotation()
    {
        var q = _skeletonWorldTransform.Basis.Orthonormalized().GetRotationQuaternion();
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    public float GetWorldScale() => _worldScale;

    public void SetBoneLocalPose(int boneIndex, NumVector3 localPosition, NumQuaternion localRotation)
    {
        _skeleton.SetBonePosePosition(boneIndex, new Vector3(localPosition.X, localPosition.Y, localPosition.Z));
        var q = new Quaternion(localRotation.X, localRotation.Y, localRotation.Z, localRotation.W).Normalized();
        _skeleton.SetBonePoseRotation(boneIndex, q);
    }
}
