using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Rigging;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class BvhAndWebcamMocapTests
{
    private const string SampleCmBvh = """
        HIERARCHY
        ROOT Hips
        {
            OFFSET 0.0 0.0 0.0
            CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
            JOINT LowerBack
            {
                OFFSET 0.0 12.0 0.0
                CHANNELS 3 Zrotation Xrotation Yrotation
                JOINT Chest
                {
                    OFFSET 0.0 24.0 0.0
                    CHANNELS 3 Zrotation Xrotation Yrotation
                    JOINT Neck
                    {
                        OFFSET 0.0 20.0 0.0
                        CHANNELS 3 Zrotation Xrotation Yrotation
                        JOINT Head
                        {
                            OFFSET 0.0 12.0 0.0
                            CHANNELS 3 Zrotation Xrotation Yrotation
                            End Site
                            {
                                OFFSET 0.0 15.0 0.0
                            }
                        }
                    }
                    JOINT lCollar
                    {
                        OFFSET 8.0 15.0 0.0
                        CHANNELS 3 Zrotation Xrotation Yrotation
                        JOINT lShldr
                        {
                            OFFSET 12.0 0.0 0.0
                            CHANNELS 3 Zrotation Xrotation Yrotation
                            JOINT lForeArm
                            {
                                OFFSET 28.0 0.0 0.0
                                CHANNELS 3 Zrotation Xrotation Yrotation
                                End Site
                                {
                                    OFFSET 25.0 0.0 0.0
                                }
                            }
                        }
                    }
                }
            }
            JOINT lThigh
            {
                OFFSET 10.0 -5.0 0.0
                CHANNELS 3 Zrotation Xrotation Yrotation
                JOINT lShin
                {
                    OFFSET 0.0 -42.0 0.0
                    CHANNELS 3 Zrotation Xrotation Yrotation
                    JOINT lFoot
                    {
                        OFFSET 0.0 -42.0 0.0
                        CHANNELS 3 Zrotation Xrotation Yrotation
                        End Site
                        {
                            OFFSET 0.0 -6.0 14.0
                        }
                    }
                }
            }
        }
        MOTION
        Frames: 3
        Frame Time: 0.033333
        10.0 95.0 -20.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0
        10.0 90.0 30.0 10.0 20.0 30.0 0.0 5.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 45.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0
        10.0 95.0 80.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 90.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0
        """;

    [Fact]
    public void BvhParser_ParsesCentimeterCmuHierarchy_AutoScalesToMetersAndResolvesEulerOrder()
    {
        var doc = BvhMotionParser.ParseText(SampleCmBvh, "CMU_Walk");

        Assert.Equal("CMU_Walk", doc.Name);
        Assert.Equal(11, doc.Joints.Count);
        Assert.Equal(36, doc.TotalChannelCount);
        Assert.Equal(3, doc.FrameCount);
        Assert.False(doc.IsPose);
        Assert.False(doc.WasZUpConverted);
        Assert.Equal(0.01f, doc.DetectedScaleToMeters, precision: 4);
        Assert.InRange(doc.SourceHipHeightMeters, 0.90f, 1.00f);
        Assert.InRange(doc.DurationSeconds, 0.06f, 0.07f);

        // Root frame 0 starts at (10, 95, -20) cm -> (0.10, 0.95, -0.20) m
        // Root frame 2 moves +100 cm (+1.0 m) forward in Z
        doc.SampleJointLocalTransformMeters(doc.Root, 0, out var pos0, out var rot0);
        doc.SampleJointLocalTransformMeters(doc.Root, 1, out var pos1, out var rot1);
        doc.SampleJointLocalTransformMeters(doc.Root, 2, out var pos2, out _);

        Assert.Equal(0.10f, pos0.X, precision: 3);
        Assert.Equal(0.95f, pos0.Y, precision: 3);
        Assert.Equal(-0.20f, pos0.Z, precision: 3);
        Assert.Equal(1.00f, pos2.Z - pos0.Z, precision: 3);
        Assert.Equal(-0.05f, pos1.Y - pos0.Y, precision: 3);

        // Frame 0 root rotation is identity
        Assert.True(QuaternionAngleDegrees(rot0, Quaternion.Identity) < 0.01f);

        // Frame 1 root rotation: Zrotation=10, Xrotation=20, Yrotation=30 -> R = Rz(10)*Rx(20)*Ry(30)
        var expected = Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 10f * MathF.PI / 180f) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, 20f * MathF.PI / 180f) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * MathF.PI / 180f));
        Assert.True(QuaternionAngleDegrees(rot1, expected) < 0.05f);

        // lShldr frame 2 has Yrotation = 90 deg
        var lShldr = doc.Joints.Single(j => j.Name == "lShldr");
        doc.SampleJointLocalTransformMeters(lShldr, 2, out _, out var shldrRot2);
        var expectedShldr = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);
        Assert.True(QuaternionAngleDegrees(shldrRot2, expectedShldr) < 0.05f);
    }

    [Fact]
    public void BvhParser_DetectsZUpSkeleton_AndConvertsToYUp()
    {
        const string zUpBvh = """
            HIERARCHY
            ROOT Hips
            {
                OFFSET 0.0 0.0 0.0
                CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
                JOINT Spine
                {
                    OFFSET 0.0 0.0 0.40
                    CHANNELS 3 Zrotation Xrotation Yrotation
                    JOINT Head
                    {
                        OFFSET 0.0 0.0 0.45
                        CHANNELS 3 Zrotation Xrotation Yrotation
                        End Site
                        {
                            OFFSET 0.0 0.0 0.15
                        }
                    }
                }
                JOINT LeftLeg
                {
                    OFFSET 0.10 0.0 -0.90
                    CHANNELS 3 Zrotation Xrotation Yrotation
                    End Site
                    {
                        OFFSET 0.0 0.0 -0.05
                    }
                }
            }
            MOTION
            Frames: 1
            Frame Time: 0.033333
            0.0 0.0 0.95 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0
            """;

        var doc = BvhMotionParser.ParseText(zUpBvh, "ZUpClip");
        Assert.True(doc.WasZUpConverted);
        Assert.True(doc.IsPose);
        Assert.Equal(1.0f, doc.DetectedScaleToMeters, precision: 3);

        var head = doc.Joints.Single(j => j.Name == "Head");
        Assert.True(head.WorldRestPositionMeters.Y > 1.70f);
        Assert.InRange(MathF.Abs(head.WorldRestPositionMeters.Z), 0f, 0.01f);
    }

    [Fact]
    public void BvhWriter_RoundTripsDocumentAndEulerDecompositionAccurately()
    {
        var original = BvhMotionParser.ParseText(SampleCmBvh, "RoundTrip");
        var written = BvhMotionWriter.WriteToString(original);
        var reparsed = BvhMotionParser.ParseText(written, "RoundTrip");

        Assert.Equal(original.Joints.Count, reparsed.Joints.Count);
        Assert.Equal(original.FrameCount, reparsed.FrameCount);
        Assert.Equal(original.TotalChannelCount, reparsed.TotalChannelCount);

        original.SampleJointLocalTransformMeters(original.Root, 1, out var pA, out var qA);
        reparsed.SampleJointLocalTransformMeters(reparsed.Root, 1, out var pB, out var qB);
        Assert.True(Vector3.Distance(pA, pB) < 0.002f);
        Assert.True(QuaternionAngleDegrees(qA, qB) < 0.1f);

        // Verify QuaternionToIntrinsicZxyDegrees across arbitrary angles including gimbal lock
        var testAngles = new (float Z, float X, float Y)[]
        {
            (0f, 0f, 0f),
            (35f, -25f, 60f),
            (-120f, 40f, -75f),
            (45f, 90f, 0f),
            (-30f, -90f, 0f)
        };

        foreach (var (z, x, y) in testAngles)
        {
            var q = Quaternion.Normalize(
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, z * MathF.PI / 180f) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, x * MathF.PI / 180f) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, y * MathF.PI / 180f));
            var (dz, dx, dy) = BvhMotionWriter.QuaternionToIntrinsicZxyDegrees(q);
            var reconstructed = Quaternion.Normalize(
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, dz * MathF.PI / 180f) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, dx * MathF.PI / 180f) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, dy * MathF.PI / 180f));
            Assert.True(QuaternionAngleDegrees(q, reconstructed) < 0.1f,
                $"Mismatch for ({z}, {x}, {y}) -> ({dz:0.##}, {dx:0.##}, {dy:0.##})");
        }
    }

    [Theory]
    [InlineData("LowerBack", HumanoidBone.Spine)]
    [InlineData("lCollar", HumanoidBone.LeftShoulder)]
    [InlineData("rCollar", HumanoidBone.RightShoulder)]
    [InlineData("lShldr", HumanoidBone.LeftUpperArm)]
    [InlineData("rShldr", HumanoidBone.RightUpperArm)]
    [InlineData("lForeArm", HumanoidBone.LeftLowerArm)]
    [InlineData("rForeArm", HumanoidBone.RightLowerArm)]
    [InlineData("lHand", HumanoidBone.LeftHand)]
    [InlineData("rHand", HumanoidBone.RightHand)]
    [InlineData("lThigh", HumanoidBone.LeftUpperLeg)]
    [InlineData("rThigh", HumanoidBone.RightUpperLeg)]
    [InlineData("lShin", HumanoidBone.LeftLowerLeg)]
    [InlineData("rShin", HumanoidBone.RightLowerLeg)]
    [InlineData("lFoot", HumanoidBone.LeftFoot)]
    [InlineData("rFoot", HumanoidBone.RightFoot)]
    [InlineData("lToe", HumanoidBone.LeftToes)]
    [InlineData("rToe", HumanoidBone.RightToes)]
    [InlineData("Neck1", HumanoidBone.Neck)]
    public void HumanoidBoneMap_ResolvesCmuAndBandaiNamcoBvhAliases(string rawName, HumanoidBone expected)
    {
        Assert.True(HumanoidBoneMap.TryMatchBoneName(rawName, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void WebcamPoseSolver_ConvertsStandingAndRaisedArmPosesToAccurateBvh()
    {
        var sequence = new PoseCaptureSequenceDocument
        {
            Name = "RaiseLeftArm",
            CoordinateSpace = "yup_meters",
            Fps = 30f,
            Frames =
            [
                // Frame 0: Canonical T-pose
                BuildSyntheticYupFrame(0.0f, leftArmUp: false),
                // Frame 1: Left arm raised straight up (+Y)
                BuildSyntheticYupFrame(1f / 30f, leftArmUp: true)
            ]
        };

        var bvh = WebcamPoseSolver.ConvertToBvh(
            sequence,
            new WebcamPoseConversionOptions(
                TargetFps: 30f,
                MirrorLeftRight: false,
                RootMotion: false,
                Smoothing: PoseSmoothingPreset.Off));

        Assert.Equal("RaiseLeftArm", bvh.Name);
        Assert.Equal(2, bvh.FrameCount);
        Assert.Equal(17, bvh.Joints.Count);

        var lUpperArm = bvh.Joints.Single(j => j.Name == "LeftUpperArm");
        bvh.SampleJointLocalTransformMeters(lUpperArm, 0, out _, out var qRest);
        bvh.SampleJointLocalTransformMeters(lUpperArm, 1, out _, out var qRaised);

        // In frame 0 (T-pose), LeftUpperArm points along +X -> near-identity rotation
        var dir0 = Vector3.Transform(Vector3.UnitX, qRest);
        Assert.True(dir0.X > 0.95f, $"Expected +X rest arm dir, got {dir0}");

        // In frame 1 (arm raised straight up), LeftUpperArm points along +Y
        var dir1 = Vector3.Transform(Vector3.UnitX, qRaised);
        Assert.True(dir1.Y > 0.95f, $"Expected +Y raised arm dir, got {dir1}");
    }

    [Fact]
    public void WebcamPoseSolver_OneEuroSmoothingReducesHighFrequencyJitter()
    {
        var frames = new List<PoseLandmarkFrame>(20);
        for (var i = 0; i < 20; i++)
        {
            var jitter = (i % 2 == 0 ? 1f : -1f) * 0.08f;
            var frame = BuildSyntheticYupFrame(i / 30f, leftArmUp: false);
            var elbow = frame.Landmarks["left_elbow"];
            frame.Landmarks["left_elbow"] = elbow with { Y = elbow.Y + jitter };
            var wrist = frame.Landmarks["left_wrist"];
            frame.Landmarks["left_wrist"] = wrist with { Y = wrist.Y + jitter * 1.5f };
            frames.Add(frame);
        }

        var seq = new PoseCaptureSequenceDocument
        {
            Name = "JitterTest",
            CoordinateSpace = "yup_meters",
            Fps = 30f,
            Frames = frames
        };

        var rawBvh = WebcamPoseSolver.ConvertToBvh(seq, new WebcamPoseConversionOptions(Smoothing: PoseSmoothingPreset.Off));
        var smoothBvh = WebcamPoseSolver.ConvertToBvh(seq, new WebcamPoseConversionOptions(Smoothing: PoseSmoothingPreset.Smooth));

        var rawArm = rawBvh.Joints.Single(j => j.Name == "LeftUpperArm");
        var smoothArm = smoothBvh.Joints.Single(j => j.Name == "LeftUpperArm");

        var rawDeltaSum = 0f;
        var smoothDeltaSum = 0f;
        for (var f = 1; f < 20; f++)
        {
            rawBvh.SampleJointLocalTransformMeters(rawArm, f - 1, out _, out var rq0);
            rawBvh.SampleJointLocalTransformMeters(rawArm, f, out _, out var rq1);
            rawDeltaSum += QuaternionAngleDegrees(rq0, rq1);

            smoothBvh.SampleJointLocalTransformMeters(smoothArm, f - 1, out _, out var sq0);
            smoothBvh.SampleJointLocalTransformMeters(smoothArm, f, out _, out var sq1);
            smoothDeltaSum += QuaternionAngleDegrees(sq0, sq1);
        }

        Assert.True(smoothDeltaSum < rawDeltaSum * 0.55f,
            $"Expected One-Euro smoothing to cut jitter significantly (raw={rawDeltaSum:0.0} deg, smooth={smoothDeltaSum:0.0} deg)");
    }

    [Fact]
    public void WebcamPoseSolver_MirrorAndInPlaceRootMotionBehaveAsConfigured()
    {
        var frame0 = BuildSyntheticYupFrame(0f, leftArmUp: true);
        frame0.RootOffsetMeters = [0f, 0f, 0f];
        var frame1 = BuildSyntheticYupFrame(0.1f, leftArmUp: true);
        frame1.RootOffsetMeters = [0.6f, 0.1f, 0.8f];

        var seq = new PoseCaptureSequenceDocument
        {
            Name = "MirrorRoot",
            CoordinateSpace = "yup_meters",
            Fps = 30f,
            Frames = [frame0, frame1]
        };

        // Mirror swaps left raised arm -> right raised arm; RootMotion=false keeps X/Z pinned at 0
        var mirroredInPlace = WebcamPoseSolver.ConvertToBvh(seq, new WebcamPoseConversionOptions(
            MirrorLeftRight: true,
            RootMotion: false,
            Smoothing: PoseSmoothingPreset.Off));

        var rArm = mirroredInPlace.Joints.Single(j => j.Name == "RightUpperArm");
        mirroredInPlace.SampleJointLocalTransformMeters(rArm, 0, out _, out var qRightMirrored);
        var rightDir = Vector3.Transform(-Vector3.UnitX, qRightMirrored);
        Assert.True(rightDir.Y > 0.90f, $"Mirrored right arm should point +Y, got {rightDir}");

        mirroredInPlace.SampleJointLocalTransformMeters(mirroredInPlace.Root, 1, out var rootInPlace, out _);
        Assert.Equal(0f, rootInPlace.X, precision: 3);
        Assert.Equal(0f, rootInPlace.Z, precision: 3);

        // RootMotion=true preserves horizontal displacement
        var withRoot = WebcamPoseSolver.ConvertToBvh(seq, new WebcamPoseConversionOptions(
            MirrorLeftRight: false,
            RootMotion: true,
            Smoothing: PoseSmoothingPreset.Off));
        withRoot.SampleJointLocalTransformMeters(withRoot.Root, 1, out var rootMoved, out _);
        Assert.Equal(0.6f, rootMoved.X, precision: 2);
        Assert.Equal(0.8f, rootMoved.Z, precision: 2);
    }

    [Fact]
    public void WebcamMocapBridge_ConvertsPoseJsonFileToBvh_AndParsesProgressLines()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_mocap_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var jsonPath = Path.Combine(tempDir, "sample.mrpose.json");
            var bvhPath = Path.Combine(tempDir, "sample.bvh");

            var doc = new PoseCaptureSequenceDocument
            {
                Name = "WaveClip",
                CoordinateSpace = "yup_meters",
                Fps = 30f,
                Frames =
                [
                    BuildSyntheticYupFrame(0f, leftArmUp: false),
                    BuildSyntheticYupFrame(1f / 30f, leftArmUp: true)
                ]
            };
            File.WriteAllText(jsonPath, WebcamPoseSolver.SerializePoseJson(doc));

            var res = WebcamMocapBridge.ConvertPoseJsonToBvhFile(jsonPath, bvhPath);
            Assert.True(res.IsSuccess, res.Message);
            Assert.True(File.Exists(bvhPath));
            Assert.Equal(2, res.CapturedFrames);
            Assert.NotNull(res.Document);

            // Progress line parser tests
            Assert.True(WebcamMocapBridge.TryParseProgressLine("[MR_MOCAP_FRAME] 45/120 1.50", out var p1));
            Assert.Equal(45, p1.CapturedFrames);
            Assert.Equal(120, p1.TotalFrames);
            Assert.Equal(1.50f, p1.ElapsedSeconds, precision: 2);
            Assert.False(p1.IsFinished);

            Assert.True(WebcamMocapBridge.TryParseProgressLine("[MR_MOCAP_DONE] 120 /tmp/out.mrpose.json", out var p2));
            Assert.True(p2.IsFinished);
            Assert.Equal(120, p2.CapturedFrames);
            Assert.Equal("/tmp/out.mrpose.json", p2.OutputJsonPath);

            var script = WebcamMocapBridge.BuildCaptureScript();
            Assert.Contains("mp.solutions.pose", script);
            Assert.Contains("[MR_MOCAP_DONE]", script);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AssetDirectoryScanner_ClassifiesBvhFilesAsBvhMocap()
    {
        Assert.True(AssetDirectoryScanner.TryClassifyExtension(".bvh", out var kind));
        Assert.Equal(ScannedAssetKind.BvhMocap, kind);
        Assert.True(AssetDirectoryScanner.TryClassifyExtension(".BVH", out var upperKind));
        Assert.Equal(ScannedAssetKind.BvhMocap, upperKind);
        Assert.True(BvhMotionParser.IsBvhFilePath("mocap/cmu_01_01.bvh"));
        Assert.False(BvhMotionParser.IsBvhFilePath("mocap/dance.vmd"));
    }

    private static PoseLandmarkFrame BuildSyntheticYupFrame(float timeSeconds, bool leftArmUp)
    {
        var lShoulder = new Vector3(0.18f, 0.50f, 0f);
        var lElbow = leftArmUp ? lShoulder + new Vector3(0f, 0.28f, 0f) : lShoulder + new Vector3(0.28f, 0f, 0f);
        var lWrist = leftArmUp ? lElbow + new Vector3(0f, 0.25f, 0f) : lElbow + new Vector3(0.25f, 0f, 0f);

        return new PoseLandmarkFrame
        {
            TimeSeconds = timeSeconds,
            Landmarks = new Dictionary<string, PoseLandmark3D>(StringComparer.OrdinalIgnoreCase)
            {
                ["nose"] = new(0f, 0.68f, 0.12f, 1f),
                ["left_ear"] = new(0.08f, 0.68f, 0f, 1f),
                ["right_ear"] = new(-0.08f, 0.68f, 0f, 1f),
                ["left_shoulder"] = new(lShoulder.X, lShoulder.Y, lShoulder.Z, 1f),
                ["right_shoulder"] = new(-0.18f, 0.50f, 0f, 1f),
                ["left_elbow"] = new(lElbow.X, lElbow.Y, lElbow.Z, 1f),
                ["right_elbow"] = new(-0.46f, 0.50f, 0f, 1f),
                ["left_wrist"] = new(lWrist.X, lWrist.Y, lWrist.Z, 1f),
                ["right_wrist"] = new(-0.71f, 0.50f, 0f, 1f),
                ["left_hip"] = new(0.10f, 0f, 0f, 1f),
                ["right_hip"] = new(-0.10f, 0f, 0f, 1f),
                ["left_knee"] = new(0.10f, -0.42f, 0f, 1f),
                ["right_knee"] = new(-0.10f, -0.42f, 0f, 1f),
                ["left_ankle"] = new(0.10f, -0.84f, 0f, 1f),
                ["right_ankle"] = new(-0.10f, -0.84f, 0f, 1f),
                ["left_heel"] = new(0.10f, -0.90f, -0.04f, 1f),
                ["right_heel"] = new(-0.10f, -0.90f, -0.04f, 1f),
                ["left_foot_index"] = new(0.10f, -0.90f, 0.14f, 1f),
                ["right_foot_index"] = new(-0.10f, -0.90f, 0.14f, 1f)
            }
        };
    }

    private static float QuaternionAngleDegrees(Quaternion a, Quaternion b)
    {
        var dot = MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))));
        return 2f * MathF.Acos(dot) * (180f / MathF.PI);
    }
}
