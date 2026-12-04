using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class LayeringAndLipSyncTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln.");
    }

    private static AnimationLibrary CreateLayeredTestLibrary()
    {
        var manifest = new AnimationPackManifest
        {
            PackId = "layer_pack",
            Name = "Layering Test Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk_full",
                    Loop = true,
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 1.2f,
                    AffectedBodyParts = BodyPartMask.FullBody,
                    Main = new AnimationClipRef("walk.glb", "Walk", 1.0f)
                },
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk_lower",
                    Loop = true,
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 1.2f,
                    AffectedBodyParts = BodyPartMask.LowerBody,
                    Main = new AnimationClipRef("walk_lower.glb", "WalkLower", 1.0f)
                },
                new ModularAnimation
                {
                    GroupId = "emote",
                    AnimationId = "wave_right",
                    Loop = false,
                    MotionMode = MotionMode.InPlace,
                    AffectedBodyParts = BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head,
                    Main = new AnimationClipRef("wave.glb", "Wave", 1.5f)
                },
                new ModularAnimation
                {
                    GroupId = "emote",
                    AnimationId = "wave_left",
                    Loop = false,
                    MotionMode = MotionMode.InPlace,
                    AffectedBodyParts = BodyPartMask.LeftArm | BodyPartMask.LeftHand,
                    Main = new AnimationClipRef("wave_left.glb", "WaveLeft", 1.5f)
                }
            ]
        };

        var library = new AnimationLibrary();
        library.RegisterPack(manifest);
        return library;
    }

    // --- 1. BodyPartMask Schema, Serialization & Mirroring ---

    [Fact]
    public void BodyPartMask_DefaultsToFullBodyWhenOmittedInJson()
    {
        const string legacyJson = """
        {
          "schema_version": 1,
          "group_id": "idle",
          "animation_id": "stand",
          "main": { "file": "stand.glb", "clip": "Stand", "duration_seconds": 1.0 }
        }
        """;

        var anim = JsonSerializer.Deserialize<ModularAnimation>(legacyJson);
        Assert.NotNull(anim);
        Assert.Equal(BodyPartMask.FullBody, anim.AffectedBodyParts);
        Assert.Empty(anim.Validate());
    }

    [Fact]
    public void BodyPartMask_RoundTripsArrayTokensPresetsAndMirrorsLeftRight()
    {
        const string json = """
        {
          "schema_version": 1,
          "group_id": "emote",
          "animation_id": "wave",
          "affected_body_parts": ["right_arm", "right_hand", "head"],
          "main": { "file": "wave.glb", "clip": "Wave", "duration_seconds": 1.4 }
        }
        """;

        var anim = JsonSerializer.Deserialize<ModularAnimation>(json);
        Assert.NotNull(anim);
        Assert.Equal(BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head, anim.AffectedBodyParts);

        var reserialized = JsonSerializer.Serialize(anim);
        var roundTripped = JsonSerializer.Deserialize<ModularAnimation>(reserialized);
        Assert.NotNull(roundTripped);
        Assert.Equal(anim.AffectedBodyParts, roundTripped.AffectedBodyParts);

        var mirrored = BodyPartMaskUtility.Mirror(anim.AffectedBodyParts);
        Assert.Equal(BodyPartMask.LeftArm | BodyPartMask.LeftHand | BodyPartMask.Head, mirrored);
        Assert.Equal(BodyPartMask.RightLeg, BodyPartMaskUtility.Mirror(BodyPartMask.LeftLeg));

        // Preset single-string parsing.
        const string presetJson = """
        {
          "schema_version": 1,
          "group_id": "emote",
          "animation_id": "upper_gesture",
          "affected_body_parts": "upper_body",
          "main": { "file": "g.glb", "clip": "G", "duration_seconds": 1.0 }
        }
        """;
        var upper = JsonSerializer.Deserialize<ModularAnimation>(presetJson);
        Assert.NotNull(upper);
        Assert.Equal(BodyPartMask.UpperBody, upper.AffectedBodyParts);

        // Invalid None mask fails validation.
        var emptyMaskAnim = anim with { AffectedBodyParts = BodyPartMask.None };
        Assert.NotEmpty(emptyMaskAnim.Validate());
    }

    [Fact]
    public void SceneGraphCompiler_PropagatesAndMirrorsAffectedBodyPartsOntoSegments()
    {
        var library = CreateLayeredTestLibrary();
        var graph = new SceneFlowGraph("g_mirror");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_wave",
            AnimationId = "layer_pack/emote:wave_right",
            Parameters = new NodeParameters { Mirror = true }
        });
        graph.SetEntryNode("n_wave");

        var compiled = SceneGraphCompiler.Compile(graph, library);
        Assert.False(compiled.HasErrors);
        var seg = Assert.Single(compiled.Segments);
        Assert.Equal(BodyPartMask.LeftArm | BodyPartMask.LeftHand | BodyPartMask.Head, seg.AffectedBodyParts);
    }

    [Fact]
    public void StarterHumanoidPack_WaveHelloIsUpperBodyLayerableAndSampleAudioLoads()
    {
        var repoRoot = FindRepoRoot();
        var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
        var loadResult = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(loadResult.IsSuccess, string.Join("; ", loadResult.Errors));

        var library = new AnimationLibrary();
        library.RegisterPack(loadResult.Manifest!);

        var wave = library.GetAnimation("builtin_starter/emote:wave_hello");
        Assert.Equal(BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head, wave.AffectedBodyParts);

        var walk = library.GetAnimation("builtin_starter/locomotion:walk_casual");
        Assert.Equal(BodyPartMask.FullBody, walk.AffectedBodyParts);

        var resolver = new MultiPackAssetResolver();
        resolver.RegisterDirectoryPack("builtin_starter", starterDir);
        var lipProvider = new FileLipSyncDataProvider(resolver, "builtin_starter");

        Assert.True(lipProvider.TryGetRhubarbTrack("audio/wave_greeting.rhubarb.json", out var rhubarb));
        Assert.NotNull(rhubarb);
        Assert.True(rhubarb.MouthCues.Count >= 8);
        Assert.Equal(LipSyncViseme.D, rhubarb.Evaluate(1.05f).ActiveViseme);

        Assert.True(lipProvider.TryGetAudioEnvelope("audio/wave_greeting.wav", out var wavEnv));
        Assert.NotNull(wavEnv);
        Assert.True(wavEnv.Evaluate(1.05f).IsActive);
        Assert.False(wavEnv.Evaluate(0.02f).IsActive); // leading silence gated cleanly
    }

    // --- 2. Multiple Character Timelines, Undo/Redo, Conflict Detection & Root Motion ---

    [Fact]
    public void CharacterTimelines_AddReorderMuteRemove_SupportUndoRedoAndJsonRoundTrip()
    {
        var project = new SceneProject("proj_layers", "Layered Scene", frameRate: 30);
        var history = new CommandHistory();

        var baseGraph = new SceneFlowGraph("g_base");
        baseGraph.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "layer_pack/locomotion:walk_lower" });
        baseGraph.SetEntryNode("n0");

        history.Execute(new AddCharacterTrackCommand(
            project,
            new CharacterTrack
            {
                TrackId = "hero",
                DisplayName = "Hero",
                GraphId = "g_base",
                StartOffsetSeconds = 0f
            },
            baseGraph));

        // Append a second timeline (appends below lowest priority => index 1).
        var waveGraph = new SceneFlowGraph("g_wave");
        waveGraph.AddNode(new SceneFlowNode { NodeId = "w0", AnimationId = "layer_pack/emote:wave_right" });
        waveGraph.SetEntryNode("w0");

        history.Execute(new AddCharacterTimelineLayerCommand(
            project,
            "hero",
            new CharacterTimelineLayer
            {
                LayerId = "hero_tl1",
                Name = "Wave Overlay",
                GraphId = "g_wave",
                StartOffsetSeconds = 0.5f
            },
            waveGraph));

        var track = project.TryGetCharacterTrack("hero")!;
        Assert.Equal(2, track.EffectiveTimelines.Count);
        Assert.Equal("g_base", track.EffectiveTimelines[0].GraphId);
        Assert.Equal("g_wave", track.EffectiveTimelines[1].GraphId);

        // Reorder Wave Overlay to Timeline 0 (highest priority!).
        history.Execute(new ReorderCharacterTimelineLayerCommand(project, "hero", fromIndex: 1, toIndex: 0));
        track = project.TryGetCharacterTrack("hero")!;
        Assert.Equal("hero_tl1", track.EffectiveTimelines[0].LayerId);
        Assert.Equal("g_wave", track.GraphId); // synced with Timeline 0

        // Mute Timeline 1.
        var lowerLayer = track.EffectiveTimelines[1];
        history.Execute(new UpdateCharacterTimelineLayerCommand(project, "hero", lowerLayer with { Muted = true }));
        Assert.True(project.TryGetTimelineLayer("hero", lowerLayer.LayerId)!.Muted);

        // JSON snapshot round-trip preserves both layers and both graphs.
        var roundTripped = SceneProject.FromJson(project.ToJson());
        var rtTrack = roundTripped.TryGetCharacterTrack("hero")!;
        Assert.Equal(2, rtTrack.EffectiveTimelines.Count);
        Assert.Equal("hero_tl1", rtTrack.EffectiveTimelines[0].LayerId);
        Assert.True(rtTrack.EffectiveTimelines[1].Muted);
        Assert.Equal(2, roundTripped.CharacterGraphs.Count);

        // Undo Mute -> Undo Reorder -> Undo Add Layer cleanly restores single-layer state.
        history.Undo();
        Assert.False(project.TryGetTimelineLayer("hero", lowerLayer.LayerId)!.Muted);
        history.Undo();
        Assert.Equal("g_base", project.TryGetCharacterTrack("hero")!.EffectiveTimelines[0].GraphId);
        history.Undo();
        Assert.Single(project.TryGetCharacterTrack("hero")!.EffectiveTimelines);

        // Cannot remove the last remaining timeline.
        Assert.Throws<InvalidOperationException>(() =>
            project.RemoveCharacterTimelineLayer("hero", project.TryGetCharacterTrack("hero")!.EffectiveTimelines[0].LayerId));

        // Redo restores the 2nd layer and then removing it works with Undo.
        history.Redo();
        Assert.Equal(2, project.TryGetCharacterTrack("hero")!.EffectiveTimelines.Count);
        history.Execute(new RemoveCharacterTimelineLayerCommand(project, "hero", "hero_tl1"));
        Assert.Single(project.TryGetCharacterTrack("hero")!.EffectiveTimelines);
        history.Undo();
        Assert.Equal(2, project.TryGetCharacterTrack("hero")!.EffectiveTimelines.Count);
    }

    [Fact]
    public void TimelineCompiler_DetectsBodyPartConflictsAndPreservesDisjointLayersCleanly()
    {
        var library = CreateLayeredTestLibrary();
        var project = new SceneProject("proj_conflict", "Conflict Check", frameRate: 30);

        // Timeline 0 (highest): Right-arm wave at [0.5s .. 2.0s]
        var waveGraph = new SceneFlowGraph("g_wave");
        waveGraph.AddNode(new SceneFlowNode { NodeId = "n_wave", AnimationId = "layer_pack/emote:wave_right" });
        waveGraph.SetEntryNode("n_wave");

        // Timeline 1 (lower): Full-body walk at [0.0s .. 3.0s] -> overlaps on RightArm | RightHand | Head!
        var fullWalkGraph = new SceneFlowGraph("g_walk_full");
        fullWalkGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "layer_pack/locomotion:walk_full",
            Parameters = new NodeParameters { LoopCount = 3 }
        });
        fullWalkGraph.SetEntryNode("n_walk");

        project.RegisterGraph(waveGraph);
        project.RegisterGraph(fullWalkGraph);
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "actor_conflict",
            DisplayName = "Actor A",
            GraphId = "g_wave",
            Timelines =
            [
                new CharacterTimelineLayer { LayerId = "tl0", Name = "Wave", GraphId = "g_wave", StartOffsetSeconds = 0.5f },
                new CharacterTimelineLayer { LayerId = "tl1", Name = "Walk", GraphId = "g_walk_full", StartOffsetSeconds = 0.0f }
            ]
        });

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);

        var conflictDiag = Assert.Single(compiled.Diagnostics, d => d.Code == "BODY_PART_CONFLICT");
        Assert.Equal(DiagnosticSeverity.Warning, conflictDiag.Severity);
        Assert.Contains("Timeline 0", conflictDiag.Message);
        Assert.Contains("Timeline 1", conflictDiag.Message);
        Assert.Contains("Right Arm", conflictDiag.Message);

        var compiledChar = Assert.Single(compiled.CharacterTracks);
        var conflict = Assert.Single(compiledChar.BodyPartConflicts);
        Assert.Equal(0, conflict.HigherPriorityIndex);
        Assert.Equal(1, conflict.LowerPriorityIndex);
        Assert.Equal(0.5f, conflict.StartTime, 2);
        Assert.Equal(2.0f, conflict.EndTime, 2);
        Assert.Equal(BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head, conflict.ConflictingParts);

        // Verify outside-window overlay semantics + HipsRoot root motion from Timeline 1!
        var beforeWave = compiled.Evaluate(0.25f).CharactersByTrackId["actor_conflict"];
        Assert.False(beforeWave.LayerStates[0].IsContributing); // Wave not started yet -> does not block walk!
        Assert.True(beforeWave.LayerStates[1].IsContributing);
        Assert.True(beforeWave.WorldTransform.Position.Z > 0.25f); // Root motion comes from Timeline 1 walk!

        var duringWave = compiled.Evaluate(1.25f).CharactersByTrackId["actor_conflict"];
        Assert.True(duringWave.LayerStates[0].IsContributing);
        Assert.True(duringWave.LayerStates[1].IsContributing);
        Assert.Equal(1.5f, duringWave.WorldTransform.Position.Z, 2); // 1.2 m/s * 1.25s = 1.50m

        var afterWave = compiled.Evaluate(2.5f).CharactersByTrackId["actor_conflict"];
        Assert.False(afterWave.LayerStates[0].IsContributing); // Wave finished -> walk resumes full body!
        Assert.True(afterWave.LayerStates[1].IsContributing);

        // Now verify disjoint masks (RightArm+RightHand+Head vs LowerBody) produce ZERO conflicts!
        var lowerWalkGraph = new SceneFlowGraph("g_walk_lower");
        lowerWalkGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk_lo",
            AnimationId = "layer_pack/locomotion:walk_lower",
            Parameters = new NodeParameters { LoopCount = 3 }
        });
        lowerWalkGraph.SetEntryNode("n_walk_lo");
        project.RegisterGraph(lowerWalkGraph);
        project.UpdateCharacterTimelineLayer("actor_conflict", new CharacterTimelineLayer
        {
            LayerId = "tl1",
            Name = "Lower Walk",
            GraphId = "g_walk_lower",
            StartOffsetSeconds = 0.0f
        });

        var cleanCompiled = TimelineCompiler.Compile(project, library);
        Assert.DoesNotContain(cleanCompiled.Diagnostics, d => d.Code == "BODY_PART_CONFLICT");
        Assert.Empty(cleanCompiled.CharacterTracks[0].BodyPartConflicts);
    }

    // --- 3. Rhubarb Lip Sync JSON, WAV Analyzer & CompiledTimeline Lip-Sync Integration ---

    [Fact]
    public void RhubarbLipSyncParser_ParsesCuesEvaluatesDeterministicallyAndMapsBlendshapes()
    {
        const string rhubarbJson = """
        {
          "metadata": { "soundFile": "hello.wav", "duration": 1.0 },
          "mouthCues": [
            { "start": 0.00, "end": 0.20, "value": "X" },
            { "start": 0.20, "end": 0.55, "value": "D" },
            { "start": 0.55, "end": 0.85, "value": "F" },
            { "start": 0.85, "end": 1.00, "value": "X" }
          ]
        }
        """;

        var track = RhubarbLipSyncParser.ParseJson(rhubarbJson);
        Assert.Equal("hello.wav", track.SoundFile);
        Assert.Equal(4, track.MouthCues.Count);

        var silence = track.Evaluate(0.10f);
        Assert.Equal(LipSyncViseme.X, silence.ActiveViseme);
        Assert.False(silence.IsActive);

        var wideOpen = track.Evaluate(0.40f);
        Assert.Equal(LipSyncViseme.D, wideOpen.ActiveViseme);
        Assert.True(wideOpen.MouthOpen > 0.8f);
        Assert.Equal(wideOpen.MouthOpen, wideOpen.EvaluateBlendShapeWeight("jawOpen"));
        Assert.Equal(wideOpen.MouthOpen, wideOpen.EvaluateBlendShapeWeight("vrc.v_aa"));

        var pucker = track.Evaluate(0.70f);
        Assert.Equal(LipSyncViseme.F, pucker.ActiveViseme);
        Assert.True(pucker.MouthRound > 0.8f);
        Assert.Equal(pucker.MouthRound, pucker.EvaluateBlendShapeWeight("mouthPucker"));
        Assert.Equal(pucker.MouthRound, pucker.EvaluateBlendShapeWeight("viseme_u"));
        Assert.Null(pucker.EvaluateBlendShapeWeight("blink_left"));

        // Boundary transition ramp between X and D at t=0.215s (halfway through 30ms ramp) is smooth.
        var midRamp = track.Evaluate(0.215f, gain: 1f, transitionSeconds: 0.03f);
        Assert.True(midRamp.MouthOpen > 0.2f && midRamp.MouthOpen < 0.7f);
    }

    [Fact]
    public void WavLipSyncAnalyzer_DistinguishesSilenceLowVowelAndHighFricative()
    {
        const int sr = 16000;
        var samples = new float[sr * 3]; // 3 seconds: [0..1) silence, [1..2) 220Hz loud vowel, [2..3) 3400Hz fricative

        for (var i = sr; i < sr * 2; i++)
        {
            var t = (i - sr) / (float)sr;
            samples[i] = 0.75f * MathF.Sin(2f * MathF.PI * 220f * t);
        }

        for (var i = sr * 2; i < sr * 3; i++)
        {
            var t = (i - (sr * 2)) / (float)sr;
            samples[i] = 0.55f * MathF.Sin(2f * MathF.PI * 3400f * t);
        }

        var wavBytes = WavLipSyncAnalyzer.EncodeMonoPcm16Wav(samples, sr);
        var envelope = WavLipSyncAnalyzer.AnalyzeBytes(wavBytes);

        Assert.Equal(3.0f, envelope.DurationSeconds, 1);

        var silentPose = envelope.Evaluate(0.4f);
        Assert.False(silentPose.IsActive);
        Assert.Equal(LipSyncViseme.X, silentPose.ActiveViseme);

        var vowelPose = envelope.Evaluate(1.5f);
        Assert.True(vowelPose.IsActive);
        Assert.True(vowelPose.MouthOpen > 0.5f);
        Assert.True(vowelPose.ActiveViseme is LipSyncViseme.D or LipSyncViseme.E or LipSyncViseme.F);

        var fricativePose = envelope.Evaluate(2.5f);
        Assert.True(fricativePose.IsActive);
        Assert.True(fricativePose.ActiveViseme is LipSyncViseme.B or LipSyncViseme.G);
        Assert.True(fricativePose.MouthWide > vowelPose.MouthWide);

        // Deterministic repeatability at exact timestamp.
        Assert.Equal(vowelPose, envelope.Evaluate(1.5f));
    }

    [Fact]
    public void CompiledTimeline_EvaluatesAudioLipSyncAndProjectPackagerEmbedsRhubarbJson()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_lipsync_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var wavPath = Path.Combine(tempRoot, "speech.wav");
            var rhubarbPath = Path.Combine(tempRoot, "speech.rhubarb.json");
            var archivePath = Path.Combine(tempRoot, "scene.mrender");

            var tone = Enumerable.Range(0, 16000)
                .Select(i => 0.7f * MathF.Sin(2f * MathF.PI * 200f * (i / 16000f)))
                .ToArray();
            File.WriteAllBytes(wavPath, WavLipSyncAnalyzer.EncodeMonoPcm16Wav(tone, 16000));
            File.WriteAllText(rhubarbPath, """
            {
              "metadata": { "soundFile": "speech.wav", "duration": 1.0 },
              "mouthCues": [
                { "start": 0.0, "end": 0.5, "value": "D" },
                { "start": 0.5, "end": 1.0, "value": "F" }
              ]
            }
            """);

            var library = CreateLayeredTestLibrary();
            var project = new SceneProject("lipsync_proj", "LipSync Test", frameRate: 30);
            var g = new SceneFlowGraph("g_hero");
            g.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "layer_pack/locomotion:walk_full", Parameters = new NodeParameters { LoopCount = 2 } });
            g.SetEntryNode("n0");

            project.AddCharacterTrack(new CharacterTrack { TrackId = "hero", DisplayName = "Hero", GraphId = "g_hero", PackId = "layer_pack" }, g);
            project.AddAudioTrack(new AudioTrack
            {
                TrackId = "aud_dialogue",
                Name = "Dialogue",
                Role = AudioBusRole.Dialogue,
                Clips =
                [
                    new AudioTrackClip
                    {
                        ClipId = "line_1",
                        Label = "Hello",
                        AssetPath = wavPath,
                        StartTime = 0.5f,
                        DurationSeconds = 1.0f,
                        TargetCharacterTrackId = "hero",
                        LipSyncMode = LipSyncMode.Auto,
                        LipSyncDataPath = rhubarbPath,
                        LipSyncGain = 1.0f
                    }
                ]
            });

            var provider = new FileLipSyncDataProvider();
            var compiled = TimelineCompiler.Compile(project, library, lipSyncDataProvider: provider);

            // Before audio clip starts -> no lip-sync.
            Assert.Null(compiled.Evaluate(0.2f).CharactersByTrackId["hero"].LipSyncPose);

            // At t=0.75s (0.25s into clip) -> Rhubarb cue D (wide open).
            var sampleD = compiled.Evaluate(0.75f).CharactersByTrackId["hero"].LipSyncPose;
            Assert.NotNull(sampleD);
            Assert.Equal(LipSyncViseme.D, sampleD.ActiveViseme);

            // At t=1.25s (0.75s into clip) -> Rhubarb cue F (rounded).
            var sampleF = compiled.Evaluate(1.25f).CharactersByTrackId["hero"].LipSyncPose;
            Assert.NotNull(sampleF);
            Assert.Equal(LipSyncViseme.F, sampleF.ActiveViseme);

            // Switch to AudioEnvelope mode -> evaluates WAV directly.
            var origClip = project.AudioTracks[0].Clips[0];
            project.UpdateAudioClip("aud_dialogue", origClip with { LipSyncMode = LipSyncMode.AudioEnvelope });
            var compiledEnv = TimelineCompiler.Compile(project, library, lipSyncDataProvider: provider);
            var envPose = compiledEnv.Evaluate(0.75f).CharactersByTrackId["hero"].LipSyncPose;
            Assert.NotNull(envPose);
            Assert.True(envPose.IsActive);

            // Switch to Off mode -> no lip-sync.
            project.UpdateAudioClip("aud_dialogue", origClip with { LipSyncMode = LipSyncMode.Off });
            var compiledOff = TimelineCompiler.Compile(project, library, lipSyncDataProvider: provider);
            Assert.Null(compiledOff.Evaluate(0.75f).CharactersByTrackId["hero"].LipSyncPose);

            // Restore Auto mode and verify .mrender packaging embeds both WAV and Rhubarb JSON!
            project.UpdateAudioClip("aud_dialogue", origClip);
            var resolver = new MultiPackAssetResolver();
            var saveRes = ProjectPackager.SaveToArchive(project, archivePath, library, resolver);
            Assert.Contains(saveRes.PackageManifest.EmbeddedAssets, a => a.AssetKind == "audio");
            Assert.Contains(saveRes.PackageManifest.EmbeddedAssets, a => a.AssetKind == "lipsync");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
