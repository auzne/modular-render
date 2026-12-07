using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Physics;
using NumQuaternion = System.Numerics.Quaternion;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Adapts a Godot <see cref="Skeleton3D"/> and its current world transform to the engine-agnostic
/// <see cref="ISpringBoneSkeletonAdapter"/> interface for deterministic SpringBone baking.
/// </summary>
public sealed class GodotSpringBoneSkeletonAdapter : ISpringBoneSkeletonAdapter
{
    private readonly Skeleton3D _skeleton;
    private readonly int[][] _childrenByBone;
    private Transform3D _skeletonWorldTransform = Transform3D.Identity;
    private float _worldScale = 1.0f;

    public GodotSpringBoneSkeletonAdapter(Skeleton3D skeleton)
    {
        _skeleton = skeleton ?? throw new ArgumentNullException(nameof(skeleton));
        var count = _skeleton.GetBoneCount();
        var lists = new List<int>[count];
        for (var i = 0; i < count; i++)
            lists[i] = [];

        for (var i = 0; i < count; i++)
        {
            var parent = _skeleton.GetBoneParent(i);
            if (parent >= 0 && parent < count)
                lists[parent].Add(i);
        }

        _childrenByBone = new int[count][];
        for (var i = 0; i < count; i++)
            _childrenByBone[i] = lists[i].ToArray();
    }

    public void UpdateWorldTransform(Transform3D skeletonWorldTransform, float characterScale)
    {
        _skeletonWorldTransform = skeletonWorldTransform;
        _worldScale = MathF.Max(1e-3f, float.IsFinite(characterScale) ? characterScale : 1.0f);
    }

    public int FindBone(string boneName)
    {
        if (string.IsNullOrWhiteSpace(boneName))
            return -1;

        var exact = _skeleton.FindBone(boneName);
        if (exact >= 0)
            return exact;

        var count = _skeleton.GetBoneCount();
        for (var i = 0; i < count; i++)
        {
            if (string.Equals(_skeleton.GetBoneName(i), boneName, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    public int GetBoneParent(int boneIndex) => _skeleton.GetBoneParent(boneIndex);

    public IReadOnlyList<int> GetBoneChildren(int boneIndex)
    {
        return (uint)boneIndex < (uint)_childrenByBone.Length
            ? _childrenByBone[boneIndex]
            : Array.Empty<int>();
    }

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

    public void SetBoneLocalPoseRotation(int boneIndex, NumQuaternion localRotation)
    {
        var q = new Quaternion(localRotation.X, localRotation.Y, localRotation.Z, localRotation.W).Normalized();
        _skeleton.SetBonePoseRotation(boneIndex, q);
    }
}
