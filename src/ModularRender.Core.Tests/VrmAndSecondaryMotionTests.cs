using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class VrmAndSecondaryMotionTests
{
    [Fact]
    public void VrmMetadataParser_ParsesVrm10_Humanoid_Expressions_MToon_And_SpringBone()
    {
        const string gltfJson = """
        {
          "asset": { "version": "2.0" },
          "nodes": [
            { "name": "J_Bip_C_Hips" },
            { "name": "J_Bip_C_Head", "children": [2, 3] },
            { "name": "Hair_L_0", "children": [4] },
            { "name": "Hair_R_0" },
            { "name": "Hair_L_1" },
            { "name": "FaceMeshNode", "mesh": 0 }
          ],
          "meshes": [
            {
              "name": "FaceMesh",
              "extras": { "targetNames": ["Fcl_MTH_A", "Fcl_EYE_Close", "Fcl_ALL_Joy"] }
            }
          ],
          "materials": [
            {
              "name": "MToon_Hair",
              "doubleSided": true,
              "extensions": {
                "VRMC_materials_mtoon": {
                  "shadeColorFactor": [0.4, 0.3, 0.5],
                  "shadingShiftFactor": -0.1,
                  "shadingToonyFactor": 0.85,
                  "outlineWidthMode": "worldCoordinates",
                  "outlineWidthFactor": 0.006,
                  "outlineColorFactor": [0.05, 0.05, 0.1]
                }
              }
            }
          ],
          "extensions": {
            "VRMC_vrm": {
              "specVersion": "1.0",
              "meta": {
                "name": "Studio VRM Hero",
                "authors": ["Alice", "Bob"],
                "licenseUrl": "https://vrm.dev/licenses/1.0/"
              },
              "humanoid": {
                "humanBones": {
                  "hips": { "node": 0 },
                  "head": { "node": 1 }
                }
              },
              "expressions": {
                "preset": {
                  "aa": { "morphTargetBinds": [{ "node": 5, "index": 0, "weight": 0.9 }] },
                  "blink": { "isBinary": true, "morphTargetBinds": [{ "node": 5, "index": 1, "weight": 1.0 }] },
                  "happy": { "morphTargetBinds": [{ "node": 5, "index": 2, "weight": 1.0 }] }
                }
              }
            },
            "VRMC_springBone": {
              "specVersion": "1.0",
              "colliders": [
                { "node": 1, "shape": { "sphere": { "offset": [0, 0.05, 0], "radius": 0.11 } } },
                { "node": 1, "shape": { "capsule": { "offset": [0, 0, 0], "tail": [0, 0.15, 0], "radius": 0.08 } } }
              ],
              "colliderGroups": [
                { "name": "HeadGroup", "colliders": [0, 1] }
              ],
              "springs": [
                {
                  "name": "HairLeft",
                  "center": 0,
                  "joints": [
                    { "node": 2, "hitRadius": 0.02, "stiffness": 1.2, "gravityPower": 0.8, "gravityDir": [0, -1, 0], "dragForce": 0.35 },
                    { "node": 4, "hitRadius": 0.02, "stiffness": 0.9, "gravityPower": 1.0, "gravityDir": [0, -1, 0], "dragForce": 0.4 }
                  ],
                  "colliderGroups": [0]
                }
              ]
            }
          }
        }
        """;

        var glbBytes = BuildMinimalGlb(gltfJson);
        using var stream = new MemoryStream(glbBytes);
        var extractedJson = VrmMetadataParser.ExtractGltfJson(stream);
        Assert.NotNull(extractedJson);

        var ok = VrmMetadataParser.TryParseGltfJson(extractedJson!, out var meta);
        Assert.True(ok);
        Assert.NotNull(meta);
        Assert.Equal(VrmVersion.Vrm10, meta!.Version);
        Assert.Equal("Studio VRM Hero", meta.Title);
        Assert.Equal("Alice, Bob", meta.Author);
        Assert.Equal("J_Bip_C_Hips", meta.AuthoritativeHumanoidBones[HumanoidBone.Hips]);
        Assert.Equal("J_Bip_C_Head", meta.AuthoritativeHumanoidBones[HumanoidBone.Head]);

        Assert.Equal(3, meta.Expressions.Count);
        var aa = meta.Expressions.Single(e => e.CanonicalPresetName == "aa");
        Assert.Single(aa.MorphTargetBinds);
        Assert.Equal("FaceMesh", aa.MorphTargetBinds[0].MeshName);
        Assert.Equal("Fcl_MTH_A", aa.MorphTargetBinds[0].MorphTargetName);
        Assert.Equal(0.9f, aa.MorphTargetBinds[0].Weight, precision: 3);

        Assert.Single(meta.MToonMaterials);
        Assert.Equal("MToon_Hair", meta.MToonMaterials[0].MaterialName);
        Assert.True(meta.MToonMaterials[0].OutlineEnabled);
        Assert.True(meta.MToonMaterials[0].DoubleSided);

        Assert.True(meta.SecondaryMotionRig.HasSimulationData);
        Assert.Single(meta.SecondaryMotionRig.Chains);
        Assert.Equal("J_Bip_C_Hips", meta.SecondaryMotionRig.Chains[0].CenterBoneName);
        Assert.Equal(2, meta.SecondaryMotionRig.Chains[0].Joints.Count);
        Assert.Equal(2, meta.SecondaryMotionRig.Colliders.Count);
        Assert.Contains(meta.SecondaryMotionRig.Colliders, c => c.Shape == SpringColliderShape.Sphere);
        Assert.Contains(meta.SecondaryMotionRig.Colliders, c => c.Shape == SpringColliderShape.Capsule);
    }

    [Fact]
    public void VrmMetadataParser_ParsesVrm0x_ExpandsRootSpringChains_AndNormalizesExpressions()
    {
        const string gltfJson = """
        {
          "asset": { "version": "2.0" },
          "nodes": [
            { "name": "Custom_Pelvis" },
            { "name": "Custom_Head", "children": [2] },
            { "name": "Ponytail_0", "children": [3] },
            { "name": "Ponytail_1", "children": [4] },
            { "name": "Ponytail_2" }
          ],
          "meshes": [
            { "name": "Body", "extras": { "targetNames": ["Mouth_A", "JoyFace"] } }
          ],
          "extensions": {
            "VRM": {
              "specVersion": "0.0",
              "meta": { "title": "Legacy VRM0", "author": "Creator0", "licenseName": "CC0" },
              "humanoid": {
                "humanBones": [
                  { "bone": "hips", "node": 0 },
                  { "bone": "head", "node": 1 }
                ]
              },
              "blendShapeMaster": {
                "blendShapeGroups": [
                  { "name": "A", "presetName": "a", "binds": [{ "mesh": 0, "index": 0, "weight": 80 }] },
                  { "name": "Joy", "presetName": "joy", "binds": [{ "mesh": 0, "index": 1, "weight": 100 }] }
                ]
              },
              "secondaryAnimation": {
                "colliderGroups": [
                  {
                    "node": 1,
                    "colliders": [{ "offset": { "x": 0.05, "y": 0.02, "z": 0.0 }, "radius": 0.1 }]
                  }
                ],
                "boneGroups": [
                  {
                    "comment": "Ponytail",
                    "stiffiness": 1.1,
                    "gravityPower": 0.7,
                    "gravityDir": { "x": 0, "y": -1, "z": 0 },
                    "dragForce": 0.4,
                    "center": -1,
                    "hitRadius": 0.025,
                    "bones": [2],
                    "colliderGroups": [0]
                  }
                ]
              },
              "materialProperties": [
                {
                  "name": "HairMat",
                  "shader": "VRM/MToon",
                  "floatProperties": { "_OutlineWidthMode": 1, "_OutlineWidth": 0.4, "_CullMode": 0 },
                  "vectorProperties": { "_ShadeColor": [0.5, 0.5, 0.6, 1.0], "_OutlineColor": [0.1, 0.1, 0.1, 1.0] }
                }
              ]
            }
          }
        }
        """;

        var ok = VrmMetadataParser.TryParseGltfJson(gltfJson, out var meta);
        Assert.True(ok);
        Assert.NotNull(meta);
        Assert.Equal(VrmVersion.Vrm0x, meta!.Version);
        Assert.Equal("Legacy VRM0", meta.Title);
        Assert.Equal("Custom_Pelvis", meta.AuthoritativeHumanoidBones[HumanoidBone.Hips]);

        // VRM 0.x preset names normalized to VRM 1.0 canonical names ("a" -> "aa", "joy" -> "happy")
        var aa = meta.Expressions.Single(e => e.CanonicalPresetName == "aa");
        Assert.Equal(0.8f, aa.MorphTargetBinds[0].Weight, precision: 3);
        Assert.Contains(meta.Expressions, e => e.CanonicalPresetName == "happy");

        // Root bone [2] expanded into 3-joint chain Ponytail_0 -> Ponytail_1 -> Ponytail_2
        Assert.Single(meta.SecondaryMotionRig.Chains);
        Assert.Equal(["Ponytail_0", "Ponytail_1", "Ponytail_2"], meta.SecondaryMotionRig.Chains[0].Joints.Select(j => j.BoneName).ToArray());
        Assert.Single(meta.SecondaryMotionRig.Colliders);
        // VRM 0.x X offset flipped to glTF right-handed space
        Assert.Equal(-0.05f, meta.SecondaryMotionRig.Colliders[0].LocalOffset.X, precision: 4);

        Assert.Single(meta.MToonMaterials);
        Assert.True(meta.MToonMaterials[0].OutlineEnabled);
        Assert.True(meta.MToonMaterials[0].DoubleSided);
    }

    [Fact]
    public void HumanoidBoneMap_AuthoritativeOverrides_TakePrecedenceOverHeuristics()
    {
        string[] rawBones = ["Node_001", "Node_002", "LeftUpperArm", "Head"];
        var overrides = new Dictionary<HumanoidBone, string>
        {
            [HumanoidBone.Hips] = "Node_001",
            [HumanoidBone.Head] = "Node_002"
        };

        var mapping = HumanoidBoneMap.BuildMapping("VrmChar", "char.vrm", "VRM 1.0", rawBones, overrides);
        Assert.Equal("Node_001", mapping.MappedBones[HumanoidBone.Hips]);
        Assert.Equal("Node_002", mapping.MappedBones[HumanoidBone.Head]);
        // Non-overridden bones still resolve heuristically
        Assert.Equal("LeftUpperArm", mapping.MappedBones[HumanoidBone.LeftUpperArm]);
    }

    [Fact]
    public void SpringBoneSolver_BakeTimeline_IsDeterministic_RespondsToGravity_AndResolvesSphereAndCapsuleColliders()
    {
        var rigDef = new SecondaryMotionRigDefinition
        {
            SourceFormat = "Test",
            Colliders =
            [
                new SpringColliderDefinition
                {
                    GroupId = "head_cols",
                    BoneName = "Head",
                    Shape = SpringColliderShape.Sphere,
                    LocalOffset = new Vector3(0.06f, -0.05f, 0f),
                    Radius = 0.08f
                },
                new SpringColliderDefinition
                {
                    GroupId = "head_cols",
                    BoneName = "Head",
                    Shape = SpringColliderShape.Capsule,
                    LocalOffset = new Vector3(0.06f, -0.10f, 0f),
                    LocalTailOffset = new Vector3(0.06f, -0.25f, 0f),
                    Radius = 0.07f
                }
            ],
            Chains =
            [
                new SpringBoneChainDefinition
                {
                    Name = "SideHair",
                    Joints =
                    [
                        new SpringBoneJointDefinition
                        {
                            BoneName = "Hair_0",
                            HitRadius = 0.02f,
                            Stiffness = 0.4f,
                            DragForce = 0.35f,
                            GravityPower = 2.0f,
                            GravityDirection = new Vector3(0f, -1f, 0f)
                        },
                        new SpringBoneJointDefinition
                        {
                            BoneName = "Hair_1",
                            HitRadius = 0.02f,
                            Stiffness = 0.4f,
                            DragForce = 0.35f,
                            GravityPower = 2.0f,
                            GravityDirection = new Vector3(0f, -1f, 0f)
                        }
                    ],
                    ColliderGroupIds = ["head_cols"]
                }
            ]
        };

        var settings = new SecondaryMotionSettings
        {
            Enabled = true,
            GravityScale = 1.0f,
            StiffnessScale = 1.0f,
            DragScale = 1.0f,
            WindVelocity = new SceneVec3(1.5f, 0f, 0f),
            WindTurbulence = 0.4f,
            SimulationFps = 60,
            WarmupSeconds = 0.2f
        };

        var skelA = CreateHairTestSkeleton();
        var solverA = new SpringBoneSolver();
        var cacheA = solverA.BakeTimeline("test_key", rigDef, skelA, settings, durationSeconds: 1.0f, t =>
        {
            skelA.ResetPoses();
            skelA.RootPosition = new Vector3(MathF.Sin(t * 4f) * 0.25f, 0f, 0f);
        });

        var skelB = CreateHairTestSkeleton();
        var solverB = new SpringBoneSolver();
        var cacheB = solverB.BakeTimeline("test_key", rigDef, skelB, settings, durationSeconds: 1.0f, t =>
        {
            skelB.ResetPoses();
            skelB.RootPosition = new Vector3(MathF.Sin(t * 4f) * 0.25f, 0f, 0f);
        });

        Assert.Equal(61, cacheA.FrameCount);
        Assert.Equal(2, cacheA.BoneCount);

        // 1. Exact determinism across repeated bakes
        for (var f = 0; f < cacheA.FrameCount; f++)
        {
            for (var b = 0; b < cacheA.BoneCount; b++)
            {
                var qA = cacheA.GetFrameBoneRotation(f, b);
                var qB = cacheB.GetFrameBoneRotation(f, b);
                Assert.True(MathF.Abs(Quaternion.Dot(qA, qB)) > 0.99999f, $"Non-deterministic rotation at frame {f}, bone {b}");
            }
        }

        // 2. Gravity + wind actually deflected the hair away from rest identity
        var midRot = new Quaternion[2];
        Assert.True(cacheA.SamplePose(0.5083f, midRot, Span<Vector3>.Empty, out var hasPos));
        Assert.False(hasPos);
        var angleFromRest = 2f * MathF.Acos(Math.Clamp(MathF.Abs(midRot[0].W), 0f, 1f));
        Assert.True(angleFromRest > 0.05f, $"Expected hair deflection > 0.05 rad, got {angleFromRest}");

        // 3. Verify collider push-out keeps simulated Hair_1 outside sphere collider at final frame
        var finalRot = new Quaternion[2];
        cacheA.SamplePose(1.0f, finalRot, Span<Vector3>.Empty, out _);
        skelA.ResetPoses();
        skelA.RootPosition = new Vector3(MathF.Sin(4f) * 0.25f, 0f, 0f);
        skelA.SetBoneLocalPoseRotation(skelA.FindBone("Hair_0"), finalRot[0]);
        skelA.SetBoneLocalPoseRotation(skelA.FindBone("Hair_1"), finalRot[1]);

        var headPos = skelA.GetBoneWorldPosition(skelA.FindBone("Head"));
        var sphereCenter = headPos + new Vector3(0.06f, -0.05f, 0f);
        var hair1Pos = skelA.GetBoneWorldPosition(skelA.FindBone("Hair_1"));
        var distToSphere = Vector3.Distance(hair1Pos, sphereCenter);
        Assert.True(distToSphere >= 0.095f, $"Expected Hair_1 outside sphere+hitRadius (~0.10m), got {distToSphere:F4}m");
    }

    [Fact]
    public void BakedBonePoseCache_InterpolatesRotationsAndOptionalPositions_ForRagdollReuse()
    {
        var builder = new BakedBonePoseCacheBuilder(
            cacheKey: "ragdoll_test",
            sampleFps: 10f,
            startTimeSeconds: 0f,
            frameCount: 3,
            boneNames: ["Hips"],
            includePositions: true);

        builder.SetBoneRotation(0, 0, Quaternion.Identity);
        builder.SetBonePosition(0, 0, new Vector3(0f, 1.0f, 0f));

        builder.SetBoneRotation(1, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f));
        builder.SetBonePosition(1, 0, new Vector3(0f, 0.5f, 0f));

        builder.SetBoneRotation(2, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f));
        builder.SetBonePosition(2, 0, new Vector3(0f, 0.1f, 0f));

        var cache = builder.Build();
        Assert.True(cache.HasPositions);

        var rots = new Quaternion[1];
        var pos = new Vector3[1];
        Assert.True(cache.SamplePose(0.05f, rots, pos, out var wrotePos));
        Assert.True(wrotePos);
        Assert.Equal(0.75f, pos[0].Y, precision: 3);

        var expectedHalfRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.25f);
        Assert.True(MathF.Abs(Quaternion.Dot(rots[0], expectedHalfRot)) > 0.999f);
    }

    private static byte[] BuildMinimalGlb(string json)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var paddedLen = (jsonBytes.Length + 3) & ~3;
        var totalLen = 12 + 8 + paddedLen;
        using var ms = new MemoryStream(totalLen);
        using var bw = new BinaryWriter(ms);
        bw.Write(0x46546C67u); // "glTF"
        bw.Write(2u);          // version 2
        bw.Write((uint)totalLen);
        bw.Write((uint)paddedLen);
        bw.Write(0x4E4F534Au); // "JSON"
        bw.Write(jsonBytes);
        for (var i = jsonBytes.Length; i < paddedLen; i++)
            bw.Write((byte)' ');
        return ms.ToArray();
    }

    private static InMemorySpringSkeleton CreateHairTestSkeleton()
    {
        var skel = new InMemorySpringSkeleton();
        var head = skel.AddBone("Head", -1, new Vector3(0f, 1.5f, 0f));
        // Hair sticks out sideways (+X) at rest, then gravity + wind + collider act on it.
        var hair0 = skel.AddBone("Hair_0", head, new Vector3(0.08f, 0.05f, 0f));
        var hair1 = skel.AddBone("Hair_1", hair0, new Vector3(0.12f, 0f, 0f));
        skel.AddBone("Hair_Tip", hair1, new Vector3(0.12f, 0f, 0f));
        return skel;
    }

    private sealed class InMemorySpringSkeleton : ISpringBoneSkeletonAdapter
    {
        private readonly List<BoneNode> _bones = [];
        public Vector3 RootPosition { get; set; } = Vector3.Zero;
        public Quaternion RootRotation { get; set; } = Quaternion.Identity;
        public float WorldScale { get; set; } = 1.0f;

        public int AddBone(string name, int parent, Vector3 localRestPos)
        {
            var idx = _bones.Count;
            _bones.Add(new BoneNode(name, parent, localRestPos));
            if (parent >= 0)
                _bones[parent].Children.Add(idx);
            return idx;
        }

        public void ResetPoses()
        {
            foreach (var b in _bones)
                b.PoseRotation = Quaternion.Identity;
        }

        public int FindBone(string boneName) =>
            _bones.FindIndex(b => string.Equals(b.Name, boneName, StringComparison.OrdinalIgnoreCase));

        public int GetBoneParent(int boneIndex) => _bones[boneIndex].Parent;
        public IReadOnlyList<int> GetBoneChildren(int boneIndex) => _bones[boneIndex].Children;
        public Vector3 GetBoneLocalRestPosition(int boneIndex) => _bones[boneIndex].LocalRestPosition;
        public Quaternion GetBoneLocalRestRotation(int boneIndex) => Quaternion.Identity;
        public Quaternion GetBoneLocalPoseRotation(int boneIndex) => _bones[boneIndex].PoseRotation;
        public Vector3 GetRootWorldPosition() => RootPosition;
        public Quaternion GetRootWorldRotation() => RootRotation;
        public float GetWorldScale() => WorldScale;

        public void SetBoneLocalPoseRotation(int boneIndex, Quaternion localRotation) =>
            _bones[boneIndex].PoseRotation = Quaternion.Normalize(localRotation);

        public Vector3 GetBoneWorldPosition(int boneIndex)
        {
            ComputeWorld(boneIndex, out var pos, out _);
            return pos;
        }

        public Quaternion GetBoneWorldRotation(int boneIndex)
        {
            ComputeWorld(boneIndex, out _, out var rot);
            return rot;
        }

        private void ComputeWorld(int boneIndex, out Vector3 worldPos, out Quaternion worldRot)
        {
            var b = _bones[boneIndex];
            if (b.Parent < 0)
            {
                worldPos = RootPosition + Vector3.Transform(b.LocalRestPosition * WorldScale, RootRotation);
                worldRot = Quaternion.Normalize(RootRotation * b.PoseRotation);
                return;
            }

            ComputeWorld(b.Parent, out var pPos, out var pRot);
            worldPos = pPos + Vector3.Transform(b.LocalRestPosition * WorldScale, pRot);
            worldRot = Quaternion.Normalize(pRot * b.PoseRotation);
        }

        private sealed class BoneNode(string name, int parent, Vector3 localRestPosition)
        {
            public string Name { get; } = name;
            public int Parent { get; } = parent;
            public Vector3 LocalRestPosition { get; } = localRestPosition;
            public Quaternion PoseRotation { get; set; } = Quaternion.Identity;
            public List<int> Children { get; } = [];
        }
    }

    [Fact]
    public void SpringBoneSolver_EnforcesMaxAngleRadians_LocksZeroLimitJoints_AndSkipsDisabledChains()
    {
        var rigDef = new SecondaryMotionRigDefinition
        {
            SourceFormat = "Synthetic",
            Chains =
            [
                new SpringBoneChainDefinition
                {
                    Name = "Ear_L01",
                    Category = SecondaryMotionCategorizer.CategoryEarsAndTail,
                    Joints =
                    [
                        new SpringBoneJointDefinition
                        {
                            BoneName = "EarBase",
                            Stiffness = 1.5f,
                            DragForce = 0.5f,
                            GravityPower = 1.0f,
                            MaxAngleRadians = 0f // locked!
                        },
                        new SpringBoneJointDefinition
                        {
                            BoneName = "EarTip",
                            Stiffness = 1.5f,
                            DragForce = 0.5f,
                            GravityPower = 1.0f,
                            MaxAngleRadians = 0.2618f // 15 deg hard limit
                        }
                    ]
                },
                new SpringBoneChainDefinition
                {
                    Name = "HairA1",
                    Category = SecondaryMotionCategorizer.CategoryHair,
                    Joints =
                    [
                        new SpringBoneJointDefinition
                        {
                            BoneName = "Hair_0",
                            Stiffness = 0.8f,
                            DragForce = 0.4f,
                            GravityPower = 0.5f,
                            MaxAngleRadians = 0.35f
                        }
                    ]
                }
            ]
        };

        InMemorySpringSkeleton BuildSkel()
        {
            var s = new InMemorySpringSkeleton();
            var head = s.AddBone("Head", -1, new Vector3(0f, 1.5f, 0f));
            var earBase = s.AddBone("EarBase", head, new Vector3(0.08f, 0.12f, 0f));
            var earTip = s.AddBone("EarTip", earBase, new Vector3(0.02f, 0.12f, 0f));
            s.AddBone("EarEnd", earTip, new Vector3(0.01f, 0.10f, 0f));
            var hair0 = s.AddBone("Hair_0", head, new Vector3(0f, -0.05f, -0.08f));
            s.AddBone("Hair_End", hair0, new Vector3(0f, -0.20f, 0f));
            return s;
        }

        // 1. Both chains enabled under strong wind: EarBase stays locked (0 deg), EarTip clamps <= 15 deg.
        var allOnSettings = new SecondaryMotionSettings
        {
            Enabled = true,
            WindVelocity = new SceneVec3(6.0f, -2.0f, 0f),
            SimulationFps = 60,
            WarmupSeconds = 0.2f
        };
        var skelAll = BuildSkel();
        var solverAll = new SpringBoneSolver();
        var cacheAll = solverAll.BakeTimeline("k_all", rigDef, skelAll, allOnSettings, 0.4f, _ => skelAll.ResetPoses());
        Assert.Equal(3, cacheAll.BoneCount);

        var rots = new Quaternion[cacheAll.BoneCount];
        Assert.True(cacheAll.SamplePose(0.35f, rots, default, out _));
        // EarBase (slot 0) must stay exactly identity (0 deg deflection)
        Assert.True(MathF.Abs(Quaternion.Dot(rots[0], Quaternion.Identity)) > 0.9999f);
        // EarTip (slot 1) angle must never exceed 15 deg (+ tiny float epsilon)
        var earTipAngle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(rots[1].W), 0f, 1f));
        Assert.True(earTipAngle <= 0.263f, $"Expected EarTip angle <= 15 deg (0.262 rad), got {earTipAngle:F4} rad.");

        // 2. Disabling Ear_L01 changes fingerprint and excludes its bones from the baked cache while HairA1 still bakes!
        var earDisabledSettings = allOnSettings with { DisabledChains = ["Ear_L01"] };
        Assert.NotEqual(allOnSettings.ComputeFingerprint(), earDisabledSettings.ComputeFingerprint());

        var skelFiltered = BuildSkel();
        var solverFiltered = new SpringBoneSolver();
        var cacheFiltered = solverFiltered.BakeTimeline("k_filt", rigDef, skelFiltered, earDisabledSettings, 0.4f, _ => skelFiltered.ResetPoses());
        Assert.Equal(1, cacheFiltered.BoneCount);
        var reloadedFilter = cacheFiltered.BoneNames[0];
        Assert.Equal("Hair_0", reloadedFilter);
    }

    [Fact]
    public void CharacterStateCues_ToggleMeshPartsAndTimedPhysicsChains_DeterministicallyWithUndoRedoAndJson()
    {
        var project = new SceneProject("cue_proj", "Cue Test", 30);
        var track = new CharacterTrack
        {
            TrackId = "c1",
            DisplayName = "Actor",
            GraphId = "g1",
            HiddenMeshParts = ["Hat"],
            SecondaryMotion = new SecondaryMotionSettings { Enabled = true }
        };
        project.AddCharacterTrack(track, new ModularRender.Core.SceneGraph.SceneFlowGraph("g1"));

        var history = new ModularRender.Core.Commands.CommandHistory();
        var cue1 = new CharacterStateCue
        {
            CueId = "cc1",
            StartTime = 1.0f,
            Label = "Hat On, Jacket Off",
            ShowMeshParts = ["Hat"],
            HideMeshParts = ["Jacket"]
        };
        var cue2 = new CharacterStateCue
        {
            CueId = "cc2",
            StartTime = 2.0f,
            Label = "Hair Physics Off",
            DisablePhysicsChains = ["HairA1"]
        };
        var cue3 = new CharacterStateCue
        {
            CueId = "cc3",
            StartTime = 3.0f,
            Label = "Hair Physics On",
            EnablePhysicsChains = ["HairA1"]
        };

        history.Execute(new AddCharacterStateCueCommand(project, "c1", cue1), allowMerge: false);
        history.Execute(new AddCharacterStateCueCommand(project, "c1", cue2), allowMerge: false);
        history.Execute(new AddCharacterStateCueCommand(project, "c1", cue3), allowMerge: false);

        // JSON round-trip preserves HiddenMeshParts & StateCues
        var json = project.ToJson();
        var roundTripped = SceneProject.FromJson(json);
        var rtTrack = roundTripped.TryGetCharacterTrack("c1")!;
        Assert.Equal(["Hat"], rtTrack.HiddenMeshParts);
        Assert.Equal(3, rtTrack.StateCues.Count);

        // Deterministic evaluation at any timestamp (forward or scrubbed backwards)
        var s0 = CharacterStateCueEvaluator.EvaluateAtTime(rtTrack, 0.5f);
        Assert.True(s0.IsMeshPartHidden("Hat"));
        Assert.False(s0.IsMeshPartHidden("Jacket"));
        Assert.True(s0.IsPhysicsChainActive("HairA1"));

        var s1 = CharacterStateCueEvaluator.EvaluateAtTime(rtTrack, 1.5f);
        Assert.False(s1.IsMeshPartHidden("Hat"));
        Assert.True(s1.IsMeshPartHidden("Jacket"));
        Assert.True(s1.IsPhysicsChainActive("HairA1"));

        var s2 = CharacterStateCueEvaluator.EvaluateAtTime(rtTrack, 2.5f);
        Assert.False(s2.IsMeshPartHidden("Hat"));
        Assert.True(s2.IsMeshPartHidden("Jacket"));
        Assert.False(s2.IsPhysicsChainActive("HairA1"));

        var s3 = CharacterStateCueEvaluator.EvaluateAtTime(rtTrack, 3.5f);
        Assert.True(s3.IsPhysicsChainActive("HairA1"));

        // Timed SpringBone bake: active at 1.0s (deflected), disabled at 2.5s (identity), re-enabled at 3.5s (deflected)
        var rigDef = new SecondaryMotionRigDefinition
        {
            SourceFormat = "Synthetic",
            Chains =
            [
                new SpringBoneChainDefinition
                {
                    Name = "HairA1",
                    Joints =
                    [
                        new SpringBoneJointDefinition
                        {
                            BoneName = "Hair_0",
                            Stiffness = 0.6f,
                            DragForce = 0.35f,
                            GravityPower = 0.3f
                        }
                    ]
                }
            ]
        };
        var skel = new InMemorySpringSkeleton();
        var head = skel.AddBone("Head", -1, new Vector3(0f, 1.5f, 0f));
        var hair0 = skel.AddBone("Hair_0", head, new Vector3(0f, -0.05f, -0.08f));
        skel.AddBone("Hair_End", hair0, new Vector3(0f, -0.25f, 0f));

        var settings = new SecondaryMotionSettings
        {
            Enabled = true,
            WindVelocity = new SceneVec3(4.5f, 0f, 0f),
            SimulationFps = 60,
            WarmupSeconds = 0.1f
        };
        var solver = new SpringBoneSolver();
        var baked = solver.BakeTimeline(
            "timed_cue_bake",
            rigDef,
            skel,
            settings,
            durationSeconds: 3.6f,
            applyAnimatedPoseAtTime: _ => skel.ResetPoses(),
            isChainActiveAtTime: (t, chainName) => CharacterStateCueEvaluator.EvaluateAtTime(rtTrack, t).IsPhysicsChainActive(chainName));

        var buf = new Quaternion[1];
        Assert.True(baked.SamplePose(1.0f, buf, default, out _));
        Assert.True(MathF.Abs(Quaternion.Dot(buf[0], Quaternion.Identity)) < 0.995f, "Hair should be deflected by wind at t=1.0s.");

        Assert.True(baked.SamplePose(2.5f, buf, default, out _));
        Assert.True(MathF.Abs(Quaternion.Dot(buf[0], Quaternion.Identity)) > 0.9999f, "Hair should return to rest pose while disabled at t=2.5s.");

        Assert.True(baked.SamplePose(3.5f, buf, default, out _));
        Assert.True(MathF.Abs(Quaternion.Dot(buf[0], Quaternion.Identity)) < 0.995f, "Hair should smoothly resume simulation after t=3.0s.");

        // Undo removes cue3
        history.Undo();
        Assert.Equal(2, project.TryGetCharacterTrack("c1")!.StateCues.Count);
    }
}
