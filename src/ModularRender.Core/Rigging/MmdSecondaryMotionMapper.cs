using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Converts MMD (<c>.pmx</c>/<c>.pmd</c>) rigid bodies and joints into the unified engine-agnostic
/// <see cref="SecondaryMotionRigDefinition"/> (SpringBone chains + sphere/capsule colliders)
/// so MMD hair, ribbons, and skirts simulate with the exact same deterministic solver and bake cache as VRM.
/// </summary>
public static class MmdSecondaryMotionMapper
{
    /// <summary>
    /// Builds a <see cref="SecondaryMotionRigDefinition"/> from <paramref name="doc"/>'s rigid bodies and joints,
    /// converting coordinates into Godot/glTF right-handed meters using <paramref name="metersPerUnit"/>.
    /// </summary>
    public static SecondaryMotionRigDefinition BuildSecondaryMotionRig(
        MmdModelDocument doc,
        float metersPerUnit = MmdModelDocument.DefaultMetersPerMmdUnit)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.RigidBodies.Count == 0 || doc.Bones.Count == 0)
            return SecondaryMotionRigDefinition.Empty;

        var scale = MathF.Max(1e-4f, metersPerUnit);

        // 1. Static / FollowBone rigid bodies -> Sphere & Capsule colliders grouped by MMD collision group (0..15)
        var colliders = new List<SpringColliderDefinition>();
        var activeColliderGroups = new HashSet<int>();

        for (var i = 0; i < doc.RigidBodies.Count; i++)
        {
            var rb = doc.RigidBodies[i];
            if (rb.Mode != MmdRigidBodyMode.FollowBone || rb.BoneIndex < 0 || rb.BoneIndex >= doc.Bones.Count)
                continue;

            var bone = doc.Bones[rb.BoneIndex];
            var boneWorldGodot = MmdModelDocument.ToGodotPosition(bone.Position, scale);
            var rbWorldGodot = MmdModelDocument.ToGodotPosition(rb.Position, scale);
            var localOffset = rbWorldGodot - boneWorldGodot;

            var groupId = $"mmd_grp_{rb.GroupIndex}";
            activeColliderGroups.Add(rb.GroupIndex);

            switch (rb.Shape)
            {
                case MmdRigidBodyShape.Sphere:
                {
                    var radius = MathF.Max(0.005f, rb.ShapeSize.X * scale);
                    colliders.Add(new SpringColliderDefinition
                    {
                        GroupId = groupId,
                        BoneName = bone.Name,
                        Shape = SpringColliderShape.Sphere,
                        LocalOffset = localOffset,
                        Radius = radius
                    });
                    break;
                }
                case MmdRigidBodyShape.Capsule:
                {
                    var radius = MathF.Max(0.005f, rb.ShapeSize.X * scale);
                    var halfHeight = MathF.Max(0.001f, rb.ShapeSize.Y * 0.5f * scale);
                    var axis = Vector3.Transform(Vector3.UnitY, MmdEulerToGodotQuaternion(rb.RotationRadians));
                    colliders.Add(new SpringColliderDefinition
                    {
                        GroupId = groupId,
                        BoneName = bone.Name,
                        Shape = SpringColliderShape.Capsule,
                        LocalOffset = localOffset - (axis * halfHeight),
                        LocalTailOffset = localOffset + (axis * halfHeight),
                        Radius = radius
                    });
                    break;
                }
                case MmdRigidBodyShape.Box:
                {
                    // Approximate box collider cleanly with a capsule along its longest axis (or sphere if nearly cubic)
                    var sx = MathF.Max(0.005f, rb.ShapeSize.X * scale);
                    var sy = MathF.Max(0.005f, rb.ShapeSize.Y * scale);
                    var sz = MathF.Max(0.005f, rb.ShapeSize.Z * scale);
                    var rot = MmdEulerToGodotQuaternion(rb.RotationRadians);

                    if (sy >= sx && sy >= sz && sy > MathF.Min(sx, sz) * 1.25f)
                    {
                        var r = (sx + sz) * 0.5f;
                        var halfH = MathF.Max(0.001f, sy - r);
                        var axis = Vector3.Transform(Vector3.UnitY, rot);
                        colliders.Add(new SpringColliderDefinition
                        {
                            GroupId = groupId,
                            BoneName = bone.Name,
                            Shape = SpringColliderShape.Capsule,
                            LocalOffset = localOffset - (axis * halfH),
                            LocalTailOffset = localOffset + (axis * halfH),
                            Radius = r
                        });
                    }
                    else
                    {
                        var r = MathF.Max(0.005f, (sx + sy + sz) / 3f);
                        colliders.Add(new SpringColliderDefinition
                        {
                            GroupId = groupId,
                            BoneName = bone.Name,
                            Shape = SpringColliderShape.Sphere,
                            LocalOffset = localOffset,
                            Radius = r
                        });
                    }

                    break;
                }
            }
        }

        // 2. Map dynamic rigid bodies by bone index & collect spring stiffness hints from MMD joints
        var dynamicByBone = new Dictionary<int, MmdRigidBody>();
        for (var i = 0; i < doc.RigidBodies.Count; i++)
        {
            var rb = doc.RigidBodies[i];
            if (rb.Mode == MmdRigidBodyMode.FollowBone || rb.BoneIndex < 0 || rb.BoneIndex >= doc.Bones.Count)
                continue;

            dynamicByBone.TryAdd(rb.BoneIndex, rb);
        }

        if (dynamicByBone.Count == 0)
        {
            return new SecondaryMotionRigDefinition
            {
                SourceFormat = doc.Format == MmdModelFormat.Pmx ? "MMD PMX" : "MMD PMD",
                Chains = [],
                Colliders = colliders
            };
        }

        var jointStiffnessByBone = new Dictionary<int, float>();
        foreach (var joint in doc.Joints)
        {
            if (joint.RigidBodyIndexB >= 0 && joint.RigidBodyIndexB < doc.RigidBodies.Count)
            {
                var rbB = doc.RigidBodies[joint.RigidBodyIndexB];
                if (rbB.BoneIndex >= 0)
                {
                    var rotMag = (MathF.Abs(joint.SpringRotation.X) + MathF.Abs(joint.SpringRotation.Y) + MathF.Abs(joint.SpringRotation.Z)) / 3f;
                    var normalized = Math.Clamp(0.25f + (rotMag * 0.04f), 0.15f, 3.0f);
                    jointStiffnessByBone[rbB.BoneIndex] = normalized;
                }
            }
        }

        // 3. Build bone children lookup & find roots of dynamic chains (dynamic bones whose parent is NOT dynamic)
        var childrenByBone = new Dictionary<int, List<int>>();
        foreach (var bone in doc.Bones)
        {
            if (bone.ParentIndex >= 0)
            {
                if (!childrenByBone.TryGetValue(bone.ParentIndex, out var list))
                {
                    list = [];
                    childrenByBone[bone.ParentIndex] = list;
                }

                list.Add(bone.Index);
            }
        }

        var dynamicRoots = new List<int>();
        foreach (var boneIdx in dynamicByBone.Keys.OrderBy(i => i))
        {
            var parentIdx = doc.Bones[boneIdx].ParentIndex;
            if (parentIdx < 0 || !dynamicByBone.ContainsKey(parentIdx))
                dynamicRoots.Add(boneIdx);
        }

        // Expand each dynamic root into linear root-to-tip SpringBone chains
        var chains = new List<SpringBoneChainDefinition>();
        foreach (var rootBoneIdx in dynamicRoots)
        {
            var expandedPaths = new List<List<int>>();
            ExpandDynamicPaths(rootBoneIdx, dynamicByBone, childrenByBone, [], expandedPaths, new HashSet<int>());

            for (var p = 0; p < expandedPaths.Count; p++)
            {
                var path = expandedPaths[p];
                var joints = new List<SpringBoneJointDefinition>(path.Count);
                ushort combinedMask = 0;

                foreach (var bIdx in path)
                {
                    var bone = doc.Bones[bIdx];
                    var rb = dynamicByBone[bIdx];
                    combinedMask |= rb.CollisionGroupMask;

                    var hitRadius = Math.Clamp(rb.ShapeSize.X * scale, 0.005f, 0.25f);
                    var drag = Math.Clamp(0.25f + (rb.LinearDamping * 0.45f) + (rb.AngularDamping * 0.25f), 0.15f, 0.92f);
                    var stiffness = jointStiffnessByBone.TryGetValue(bIdx, out var js) ? js : 0.65f;

                    joints.Add(new SpringBoneJointDefinition
                    {
                        BoneName = bone.Name,
                        HitRadius = hitRadius,
                        Stiffness = stiffness,
                        DragForce = drag,
                        GravityPower = 1.0f,
                        GravityDirection = new Vector3(0f, -1f, 0f)
                    });
                }

                // In PMX/PMD, CollisionGroupMask bit `g` is 1 when colliding with group `g` (non-collision mask inverted in PMX spec:
                // bit g == 1 means COLLIDE with group g; bit g == 0 means IGNORE group g).
                var linkedGroups = new List<string>();
                for (var g = 0; g < 16; g++)
                {
                    if (activeColliderGroups.Contains(g) && (combinedMask & (1 << g)) != 0)
                        linkedGroups.Add($"mmd_grp_{g}");
                }

                var rootName = doc.Bones[rootBoneIdx].Name;
                chains.Add(new SpringBoneChainDefinition
                {
                    Name = expandedPaths.Count == 1 ? rootName : $"{rootName}_{p}",
                    CenterBoneName = null,
                    Joints = joints,
                    ColliderGroupIds = linkedGroups
                });
            }
        }

        return new SecondaryMotionRigDefinition
        {
            SourceFormat = doc.Format == MmdModelFormat.Pmx ? "MMD PMX" : "MMD PMD",
            Chains = chains,
            Colliders = colliders
        };
    }

    /// <summary>
    /// Builds authoritative humanoid bone overrides using MMD English bone names as fallback when a bone's
    /// Japanese name is custom/non-standard but its English name matches a canonical bone.
    /// </summary>
    public static IReadOnlyDictionary<HumanoidBone, string> BuildEnglishFallbackOverrides(MmdModelDocument doc)
    {
        var overrides = new Dictionary<HumanoidBone, string>();
        foreach (var bone in doc.Bones)
        {
            if (HumanoidBoneMap.TryMatchBoneName(bone.Name, out _))
                continue;

            if (!string.IsNullOrWhiteSpace(bone.NameEnglish) &&
                HumanoidBoneMap.TryMatchBoneName(bone.NameEnglish, out var canonical) &&
                !overrides.ContainsKey(canonical))
            {
                overrides[canonical] = bone.Name;
            }
        }

        return overrides;
    }

    private static void ExpandDynamicPaths(
        int boneIdx,
        Dictionary<int, MmdRigidBody> dynamicByBone,
        Dictionary<int, List<int>> childrenByBone,
        List<int> current,
        List<List<int>> output,
        HashSet<int> visited)
    {
        if (!visited.Add(boneIdx))
            return;

        current.Add(boneIdx);

        var dynamicChildren = childrenByBone.TryGetValue(boneIdx, out var allChildren)
            ? allChildren.Where(c => dynamicByBone.ContainsKey(c)).ToList()
            : [];

        if (dynamicChildren.Count == 0)
        {
            output.Add([.. current]);
        }
        else if (dynamicChildren.Count == 1)
        {
            ExpandDynamicPaths(dynamicChildren[0], dynamicByBone, childrenByBone, current, output, visited);
        }
        else
        {
            ExpandDynamicPaths(dynamicChildren[0], dynamicByBone, childrenByBone, current, output, visited);
            for (var i = 1; i < dynamicChildren.Count; i++)
                ExpandDynamicPaths(dynamicChildren[i], dynamicByBone, childrenByBone, [boneIdx], output, visited);
        }

        current.RemoveAt(current.Count - 1);
    }

    private static Quaternion MmdEulerToGodotQuaternion(Vector3 mmdEulerRad)
    {
        // Convert MMD left-handed ZXY Euler into Godot right-handed rotation (negating X & Y angles for Z-flip handedness)
        var qx = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -mmdEulerRad.X);
        var qy = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -mmdEulerRad.Y);
        var qz = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, mmdEulerRad.Z);
        return Quaternion.Normalize(qy * qx * qz);
    }
}
