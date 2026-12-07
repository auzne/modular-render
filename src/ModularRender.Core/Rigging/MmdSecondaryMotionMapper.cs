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

        // Collect primary structural MMD joint per dynamic bone (preferring parent-bone / FollowBone anchors over cross-links)
        var primaryJointByBone = new Dictionary<int, (MmdJoint Joint, bool IsParentAnchor)>();
        foreach (var joint in doc.Joints)
        {
            if (joint.RigidBodyIndexB < 0 || joint.RigidBodyIndexB >= doc.RigidBodies.Count)
                continue;

            var rbB = doc.RigidBodies[joint.RigidBodyIndexB];
            if (rbB.BoneIndex < 0 || rbB.BoneIndex >= doc.Bones.Count)
                continue;

            var isParentAnchor = false;
            if (joint.RigidBodyIndexA >= 0 && joint.RigidBodyIndexA < doc.RigidBodies.Count)
            {
                var rbA = doc.RigidBodies[joint.RigidBodyIndexA];
                var boneParentIdx = doc.Bones[rbB.BoneIndex].ParentIndex;
                isParentAnchor = rbA.BoneIndex == boneParentIdx || rbA.Mode == MmdRigidBodyMode.FollowBone;
            }

            if (!primaryJointByBone.TryGetValue(rbB.BoneIndex, out var existing) ||
                (!existing.IsParentAnchor && isParentAnchor))
            {
                primaryJointByBone[rbB.BoneIndex] = (joint, isParentAnchor);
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
                var hasAnyMovableJoint = false;

                for (var idxInPath = 0; idxInPath < path.Count; idxInPath++)
                {
                    var bIdx = path[idxInPath];
                    var bone = doc.Bones[bIdx];
                    var rb = dynamicByBone[bIdx];
                    combinedMask |= rb.CollisionGroupMask;

                    var hasJoint = primaryJointByBone.TryGetValue(bIdx, out var jointInfo);
                    var maxAngleRad = hasJoint
                        ? ComputeMaxRotationLimitRadians(jointInfo.Joint)
                        : 0.5236f; // 30 deg safe cap when no explicit PMX joint constraint exists

                    if (maxAngleRad > 1e-4f)
                        hasAnyMovableJoint = true;

                    var restDirGodot = EstimateBoneRestDirectionGodot(doc, path, idxInPath, rb, childrenByBone, scale);
                    var downness = Math.Clamp(-restDirGodot.Y, 0f, 1f);

                    // MMD bones are already authored in their natural rest pose:
                    // upright/horizontal bones (ears, ornaments) receive near-zero gravity and higher stiffness,
                    // while hanging hair/cloth receive modest gravity strictly weaker than stiffness.
                    var gravityPower = 0.04f + (0.28f * downness);
                    var jointSpringBoost = hasJoint
                        ? ((MathF.Abs(jointInfo.Joint.SpringRotation.X) +
                            MathF.Abs(jointInfo.Joint.SpringRotation.Y) +
                            MathF.Abs(jointInfo.Joint.SpringRotation.Z)) / 3f) * 0.05f
                        : 0f;
                    var dampingStiffnessBoost = rb.AngularDamping > 0.75f ? (rb.AngularDamping - 0.75f) * 2.0f : 0f;
                    var uprightBoost = (1f - downness) * 0.90f;
                    var stiffness = Math.Clamp(1.25f + jointSpringBoost + dampingStiffnessBoost + uprightBoost, 1.0f, 4.0f);

                    var hitRadius = Math.Clamp(rb.ShapeSize.X * scale, 0.005f, 0.25f);
                    var drag = Math.Clamp(0.30f + (rb.LinearDamping * 0.35f) + (rb.AngularDamping * 0.25f), 0.25f, 0.90f);

                    // Per-joint collider group filter (PMX bit g == 1 -> collide with group g; bit g == 0 -> ignore)
                    var jointLinkedGroups = ResolveColliderGroups(rb.CollisionGroupMask, activeColliderGroups);

                    joints.Add(new SpringBoneJointDefinition
                    {
                        BoneName = bone.Name,
                        HitRadius = hitRadius,
                        Stiffness = stiffness,
                        DragForce = drag,
                        GravityPower = gravityPower,
                        GravityDirection = new Vector3(0f, -1f, 0f),
                        MaxAngleRadians = maxAngleRad,
                        ColliderGroupIds = jointLinkedGroups
                    });
                }

                // Skip chains whose joints are all explicitly locked at 0 deg rotation (e.g. translation-only chest/collar)
                if (!hasAnyMovableJoint)
                    continue;

                var linkedGroups = ResolveColliderGroups(combinedMask, activeColliderGroups);
                var rootName = doc.Bones[rootBoneIdx].Name;
                var chainName = expandedPaths.Count == 1 ? rootName : $"{rootName}_{p}";

                chains.Add(new SpringBoneChainDefinition
                {
                    Name = chainName,
                    Category = SecondaryMotionCategorizer.CategorizeChainName(rootName),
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

    private static List<string> ResolveColliderGroups(ushort collisionMask, HashSet<int> activeColliderGroups)
    {
        var linked = new List<string>();
        for (var g = 0; g < 16; g++)
        {
            if (activeColliderGroups.Contains(g) && (collisionMask & (1 << g)) != 0)
                linked.Add($"mmd_grp_{g}");
        }

        return linked;
    }

    private static float ComputeMaxRotationLimitRadians(MmdJoint joint)
    {
        static float AxisFreedom(float min, float max)
        {
            if (!float.IsFinite(min) || !float.IsFinite(max))
                return 0f;

            // Bullet 6-DOF convention: min > max indicates an unconstrained axis -> cap safely at 60 deg.
            if (min > max + 1e-4f)
                return 1.0472f;

            return MathF.Max(MathF.Abs(min), MathF.Abs(max));
        }

        var maxRad = MathF.Max(
            AxisFreedom(joint.RotationLimitMin.X, joint.RotationLimitMax.X),
            MathF.Max(
                AxisFreedom(joint.RotationLimitMin.Y, joint.RotationLimitMax.Y),
                AxisFreedom(joint.RotationLimitMin.Z, joint.RotationLimitMax.Z)));

        return Math.Clamp(maxRad, 0f, 1.2217f); // <= 70 deg hard ceiling
    }

    private static Vector3 EstimateBoneRestDirectionGodot(
        MmdModelDocument doc,
        List<int> path,
        int idxInPath,
        MmdRigidBody rb,
        Dictionary<int, List<int>> childrenByBone,
        float scale)
    {
        var bIdx = path[idxInPath];
        var bonePos = MmdModelDocument.ToGodotPosition(doc.Bones[bIdx].Position, scale);

        if (idxInPath + 1 < path.Count)
        {
            var nextPos = MmdModelDocument.ToGodotPosition(doc.Bones[path[idxInPath + 1]].Position, scale);
            var delta = nextPos - bonePos;
            if (delta.LengthSquared() > 1e-8f)
                return Vector3.Normalize(delta);
        }

        if (childrenByBone.TryGetValue(bIdx, out var children) && children.Count > 0)
        {
            var childPos = MmdModelDocument.ToGodotPosition(doc.Bones[children[0]].Position, scale);
            var delta = childPos - bonePos;
            if (delta.LengthSquared() > 1e-8f)
                return Vector3.Normalize(delta);
        }

        var rbPos = MmdModelDocument.ToGodotPosition(rb.Position, scale);
        var toRb = rbPos - bonePos;
        if (toRb.LengthSquared() > 1e-8f)
            return Vector3.Normalize(toRb);

        var parentIdx = doc.Bones[bIdx].ParentIndex;
        if (parentIdx >= 0 && parentIdx < doc.Bones.Count)
        {
            var parentPos = MmdModelDocument.ToGodotPosition(doc.Bones[parentIdx].Position, scale);
            var fromParent = bonePos - parentPos;
            if (fromParent.LengthSquared() > 1e-8f)
                return Vector3.Normalize(fromParent);
        }

        return new Vector3(0f, -1f, 0f);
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
