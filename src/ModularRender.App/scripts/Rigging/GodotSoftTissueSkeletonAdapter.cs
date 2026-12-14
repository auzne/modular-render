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
/// and its live world transform to <see cref="ISoftTissueSkeletonAdapter"/> for deterministic soft-tissue baking
/// and automatic bone/blendshape discovery across glTF, FBX, VRM, and MMD models.
/// </summary>
public sealed class GodotSoftTissueSkeletonAdapter : ISoftTissueSkeletonAdapter
{
    private readonly LoadedCharacterRig _rig;
    private readonly Skeleton3D _skeleton;
    private readonly Dictionary<HumanoidBone, int> _canonicalBoneIndices = [];
    private readonly int[][] _childrenByBone;
    private readonly string[] _boneNames;
    private readonly int[] _boneParents;
    private readonly string[] _blendShapeNames;
    private Transform3D _skeletonWorldTransform = Transform3D.Identity;
    private float _worldScale = 1.0f;

    public GodotSoftTissueSkeletonAdapter(LoadedCharacterRig rig, IReadOnlyList<MeshInstance3D> meshes)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _skeleton = rig.Skeleton;

        var boneCount = _skeleton.GetBoneCount();
        _boneNames = new string[boneCount];
        _boneParents = new int[boneCount];
        var lists = new List<int>[boneCount];
        for (var i = 0; i < boneCount; i++)
        {
            _boneNames[i] = _skeleton.GetBoneName(i);
            _boneParents[i] = _skeleton.GetBoneParent(i);
            lists[i] = [];
        }

        for (var i = 0; i < boneCount; i++)
        {
            var parent = _boneParents[i];
            if (parent >= 0 && parent < boneCount)
                lists[parent].Add(i);
        }

        _childrenByBone = new int[boneCount][];
        for (var i = 0; i < boneCount; i++)
            _childrenByBone[i] = lists[i].ToArray();

        foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>())
        {
            if (!rig.BoneMapping.TryGetBoneName(bone, out var boneName) || string.IsNullOrWhiteSpace(boneName))
                continue;

            var idx = _skeleton.FindBone(boneName);
            if (idx < 0)
            {
                for (var i = 0; i < boneCount; i++)
                {
                    if (string.Equals(_boneNames[i], boneName, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            if (idx >= 0)
                _canonicalBoneIndices[bone] = idx;
        }

        var uniqueShapes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shapeList = new List<string>();
        if (meshes is not null)
        {
            for (var m = 0; m < meshes.Count; m++)
            {
                if (meshes[m].Mesh is not ArrayMesh arrayMesh)
                    continue;

                var shapeCount = Math.Min(meshes[m].GetBlendShapeCount(), arrayMesh.GetBlendShapeCount());
                for (var s = 0; s < shapeCount; s++)
                {
                    var shapeName = arrayMesh.GetBlendShapeName(s).ToString();
                    if (!string.IsNullOrWhiteSpace(shapeName) && uniqueShapes.Add(shapeName))
                        shapeList.Add(shapeName);
                }
            }
        }

        _blendShapeNames = shapeList.ToArray();
    }

    public int BoneCount => _skeleton.GetBoneCount();

    public SoftTissueRigProfile DiscoverProfile(IReadOnlyList<string>? customBoneNames = null)
    {
        return SoftTissueRigDiscovery.Discover(
            _boneNames,
            _boneParents,
            _rig.BoneMapping,
            customBoneNames,
            _blendShapeNames);
    }

    public void UpdateWorldTransform(Transform3D skeletonWorldTransform, float characterScale)
    {
        _skeletonWorldTransform = skeletonWorldTransform;
        _worldScale = MathF.Max(1e-3f, float.IsFinite(characterScale) ? characterScale : 1.0f);
    }

    public int FindCanonicalBone(HumanoidBone bone) =>
        _canonicalBoneIndices.TryGetValue(bone, out var idx) ? idx : -1;

    public string GetBoneName(int boneIndex) => _skeleton.GetBoneName(boneIndex);

    public int GetBoneParent(int boneIndex) => _skeleton.GetBoneParent(boneIndex);

    public IReadOnlyList<int> GetBoneChildren(int boneIndex) =>
        (uint)boneIndex < (uint)_childrenByBone.Length
            ? _childrenByBone[boneIndex]
            : Array.Empty<int>();

    public NumVector3 GetBoneLocalRestPosition(int boneIndex)
    {
        var p = _skeleton.GetBoneRest(boneIndex).Origin;
        return new NumVector3(p.X, p.Y, p.Z);
    }

    public NumQuaternion GetBoneLocalRestRotation(int boneIndex)
    {
        var q = SafeBasisRotation(_skeleton.GetBoneRest(boneIndex).Basis);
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

    public NumVector3 GetBoneLocalPoseScale(int boneIndex)
    {
        var s = _skeleton.GetBonePoseScale(boneIndex);
        return new NumVector3(s.X, s.Y, s.Z);
    }

    public NumVector3 GetBoneWorldPosition(int boneIndex)
    {
        var world = _skeletonWorldTransform * _skeleton.GetBoneGlobalPose(boneIndex).Origin;
        return new NumVector3(world.X, world.Y, world.Z);
    }

    public NumQuaternion GetBoneWorldRotation(int boneIndex)
    {
        var q = SafeBasisRotation(_skeletonWorldTransform.Basis * _skeleton.GetBoneGlobalPose(boneIndex).Basis);
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    public NumVector3 GetRootWorldPosition()
    {
        var o = _skeletonWorldTransform.Origin;
        return new NumVector3(o.X, o.Y, o.Z);
    }

    public NumQuaternion GetRootWorldRotation()
    {
        var q = SafeBasisRotation(_skeletonWorldTransform.Basis);
        return new NumQuaternion(q.X, q.Y, q.Z, q.W);
    }

    private static Quaternion SafeBasisRotation(Basis basis)
    {
        var det = basis.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
            return Quaternion.Identity;

        var q = basis.Orthonormalized().GetRotationQuaternion();
        return float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W)
            ? q
            : Quaternion.Identity;
    }

    public float GetWorldScale() => _worldScale;

    public void SetBoneLocalPose(int boneIndex, NumVector3 localPosition, NumQuaternion localRotation, NumVector3 localScale)
    {
        _skeleton.SetBonePosePosition(boneIndex, new Vector3(localPosition.X, localPosition.Y, localPosition.Z));
        var q = new Quaternion(localRotation.X, localRotation.Y, localRotation.Z, localRotation.W).Normalized();
        _skeleton.SetBonePoseRotation(boneIndex, q);
        _skeleton.SetBonePoseScale(boneIndex, new Vector3(localScale.X, localScale.Y, localScale.Z));
    }
}
