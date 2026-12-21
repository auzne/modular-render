using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ScenePrefabsTests
{
    [Fact]
    public void BuiltInScenePrefabs_AllValidateAndRoundTripJson()
    {
        Assert.True(BuiltInScenePrefabs.All.Count >= 10);
        Assert.Contains(BuiltInScenePrefabs.All, p => p.Kind == ScenePrefabKind.SceneLayout);
        Assert.Contains(BuiltInScenePrefabs.All, p => p.Kind == ScenePrefabKind.ShotPreset);
        Assert.Contains(BuiltInScenePrefabs.All, p => p.Kind == ScenePrefabKind.CharacterPosePreset);

        foreach (var prefab in BuiltInScenePrefabs.All)
        {
            Assert.Empty(prefab.Validate());
            Assert.False(string.IsNullOrWhiteSpace(prefab.BuildContentsSummary()));

            var json = prefab.ToJson();
            var roundTripped = ScenePrefabDocument.FromJson(json);
            Assert.Equal(prefab.PrefabId, roundTripped.PrefabId);
            Assert.Equal(prefab.Name, roundTripped.Name);
            Assert.Equal(prefab.Kind, roundTripped.Kind);
            Assert.Empty(roundTripped.Validate());
        }
    }

    [Fact]
    public void CaptureAndApplySceneLayout_SupportsMergeReplaceAndFullUndoRedo()
    {
        var source = CreateSampleProject("src_layout");
        var captured = ScenePrefabApplier.CaptureSceneLayout(
            source,
            name: "Portrait Stage",
            description: "Key + Chair + Wide Shot",
            category: "Studio",
            tags: ["studio", "portrait", "STUDIO"]);

        Assert.Equal(ScenePrefabKind.SceneLayout, captured.Kind);
        Assert.Equal(2, captured.Tags.Count);
        Assert.Empty(captured.Validate());

        // Target project already has 1 character, 1 light, 1 prop, 1 shot with colliding IDs
        var target = CreateSampleProject("dst_layout");
        var history = new CommandHistory();

        // 1. Merge mode: appends with collision-free IDs
        var mergePlan = ScenePrefabApplier.BuildApplyPlan(target, captured, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.Merge,
            PlayheadTimeSeconds = 2.0f,
            ActiveCharacterTrackId = "char_1"
        });
        history.Execute(mergePlan.Command, allowMerge: false);

        Assert.Equal(2, target.Lights.Count);
        Assert.Equal(2, target.Props.Count);
        Assert.Equal(2, target.CameraTrack.Shots.Count);
        Assert.Single(target.CharacterTracks);
        Assert.All(target.CameraTrack.Shots, s => Assert.Equal("char_1", s.TargetCharacterTrackId));

        // Undo merge restores exact original counts
        Assert.True(history.Undo());
        Assert.Single(target.Lights);
        Assert.Single(target.Props);
        Assert.Single(target.CameraTrack.Shots);

        // 2. ReplaceMatchingSections mode: replaces lights/props/shots while keeping characters intact
        var builtinStage = BuiltInScenePrefabs.TryGetById("builtin_prefab_cozy_lounge")!;
        var replacePlan = ScenePrefabApplier.BuildApplyPlan(target, builtinStage, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.ReplaceMatchingSections,
            ActiveCharacterTrackId = "char_1"
        });
        history.Execute(replacePlan.Command, allowMerge: false);

        Assert.Equal(LookbookPresetId.GoldenHourRim, target.EnvironmentTrack.DefaultPreset);
        Assert.Equal(2, target.Lights.Count);
        Assert.Equal(3, target.Props.Count);
        Assert.Equal(2, target.CameraTrack.Shots.Count);
        Assert.Single(target.CharacterTracks);
        Assert.All(target.CameraTrack.Shots, s => Assert.Equal("char_1", s.TargetCharacterTrackId));

        // Undo replace restores original project cleanly
        Assert.True(history.Undo());
        Assert.Equal(LookbookPresetId.SoftStudioPbr, target.EnvironmentTrack.DefaultPreset);
        Assert.Single(target.Lights);
        Assert.Single(target.Props);
        Assert.Single(target.CameraTrack.Shots);

        // Redo reapplies cleanly
        Assert.True(history.Redo());
        Assert.Equal(LookbookPresetId.GoldenHourRim, target.EnvironmentTrack.DefaultPreset);
        Assert.Equal(3, target.Props.Count);
    }

    [Fact]
    public void ShotPreset_InsertAtPlayheadAndViewportCapture_RemapsTargetAndDollyTiming()
    {
        var project = CreateSampleProject("shot_test");
        var history = new CommandHistory();

        // Insert built-in crane dolly shot at t = 3.5s
        var crane = BuiltInScenePrefabs.TryGetById("builtin_prefab_shot_crane_dolly")!;
        var plan = ScenePrefabApplier.BuildApplyPlan(project, crane, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.InsertAtPlayhead,
            PlayheadTimeSeconds = 3.5f,
            ActiveCharacterTrackId = "char_1"
        });
        history.Execute(plan.Command, allowMerge: false);

        Assert.Equal(2, project.CameraTrack.Shots.Count);
        var inserted = project.CameraTrack.Shots.First(s => string.Equals(s.ShotId, plan.PrimaryShotId, StringComparison.Ordinal));
        Assert.Equal(3.5f, inserted.StartTime, precision: 2);
        Assert.Equal("char_1", inserted.TargetCharacterTrackId);
        Assert.NotNull(inserted.DollyPath);
        Assert.Equal(3.5f, inserted.DollyPath!.StartTime, precision: 2);

        // Capture a viewport camera fallback shot with environment cue + lights
        var capturedViewportShot = ScenePrefabApplier.CaptureShotPreset(
            project,
            sourceShot: null,
            name: "Custom Viewport Angle",
            includeEnvironmentCue: true,
            includeLights: true,
            fallbackViewportCamera: new CameraKeyframe
            {
                Position = new SceneVec3(1f, 2f, 3f),
                LookAtTarget = new SceneVec3(0f, 1f, 0f),
                FovDegrees = 38f
            });

        Assert.Empty(capturedViewportShot.Validate());
        Assert.Equal(DirectorShotPreset.ManualKeyframes, capturedViewportShot.ShotPreset!.Shot.Preset);
        Assert.Single(capturedViewportShot.ShotPreset.Shot.Keyframes);
        Assert.True(capturedViewportShot.ShotPreset.IncludeEnvironmentCue);
        Assert.True(capturedViewportShot.ShotPreset.IncludeLights);

        // Apply with ReplaceCameraTrack
        var replacePlan = ScenePrefabApplier.BuildApplyPlan(project, capturedViewportShot, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.ReplaceCameraTrack,
            ActiveCharacterTrackId = "char_1"
        });
        history.Execute(replacePlan.Command, allowMerge: false);

        Assert.Single(project.CameraTrack.Shots);
        Assert.Single(project.EnvironmentTrack.Cues);
        Assert.Equal(2, project.Lights.Count);

        // Undo both steps cleanly
        Assert.True(history.Undo());
        Assert.Equal(2, project.CameraTrack.Shots.Count);
        Assert.Empty(project.EnvironmentTrack.Cues);
        Assert.Single(project.Lights);

        Assert.True(history.Undo());
        Assert.Single(project.CameraTrack.Shots);
    }

    [Fact]
    public void CharacterPosePreset_ApplyToActiveAndSpawnNew_RestoresGraphAndSettingsOnUndo()
    {
        var project = CreateSampleProject("pose_test");
        var actor = project.TryGetCharacterTrack("char_1")!;
        project.UpdateCharacterTrack(actor with
        {
            InitialTransform = new SceneTransform(new SceneVec3(1.5f, 0f, -0.5f), yawDegrees: 45f, scale: 1.1f),
            ExpressionSettings = new CharacterExpressionSettings
            {
                DefaultExpression = FacialExpressionPreset.Happy,
                DefaultIntensity = 0.9f,
                AutoBlinkEnabled = true,
                DefaultLookAtMode = EyeLookAtTargetKind.Camera
            },
            HiddenMeshParts = ["Cape"],
            WeightKg = 64f
        });

        var capturedPose = ScenePrefabApplier.CaptureCharacterPosePreset(
            project,
            project.TryGetCharacterTrack("char_1")!,
            name: "Happy Hero Pose",
            includeGraph: true,
            includeTransform: true,
            includeExpression: true,
            includeHiddenMeshParts: true,
            includePhysicsSettings: true);

        Assert.Empty(capturedPose.Validate());
        Assert.Equal("builtin_starter/idle:stand_relaxed", capturedPose.CharacterPose!.PrimaryAnimationId);

        // Apply built-in Friendly Greeting pose onto active character
        var history = new CommandHistory();
        var greeting = BuiltInScenePrefabs.TryGetById("builtin_prefab_pose_friendly_greeting")!;
        var applyPlan = ScenePrefabApplier.BuildApplyPlan(project, greeting, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.ApplyToActiveCharacter,
            ActiveCharacterTrackId = "char_1"
        });
        history.Execute(applyPlan.Command, allowMerge: false);

        var updated = project.TryGetCharacterTrack("char_1")!;
        Assert.Equal(FacialExpressionPreset.Happy, updated.ExpressionSettings.DefaultExpression);
        Assert.Equal(0.85f, updated.ExpressionSettings.DefaultIntensity, precision: 2);
        var updatedGraph = project.CharacterGraphs[updated.GraphId];
        Assert.Equal("builtin_starter/emote:wave_hello", updatedGraph.Nodes[updatedGraph.EntryNodeId!].AnimationId);

        // Undo restores original graph and expression settings
        Assert.True(history.Undo());
        var restored = project.TryGetCharacterTrack("char_1")!;
        Assert.Equal(0.9f, restored.ExpressionSettings.DefaultIntensity, precision: 2);
        var restoredGraph = project.CharacterGraphs[restored.GraphId];
        Assert.Equal("builtin_starter/idle:stand_relaxed", restoredGraph.Nodes[restoredGraph.EntryNodeId!].AnimationId);

        // SpawnNewCharacter mode creates a second character track initialized with captured pose
        var spawnPlan = ScenePrefabApplier.BuildApplyPlan(project, capturedPose, new ScenePrefabApplyOptions
        {
            Mode = ScenePrefabApplyMode.SpawnNewCharacter,
            PlayheadTimeSeconds = 1.25f
        });
        history.Execute(spawnPlan.Command, allowMerge: false);

        Assert.Equal(2, project.CharacterTracks.Count);
        var spawned = project.TryGetCharacterTrack(spawnPlan.PrimaryCharacterTrackId!)!;
        Assert.Equal("Happy Hero Pose", spawned.DisplayName);
        Assert.Equal(1.25f, spawned.StartOffsetSeconds, precision: 2);
        Assert.Equal(1.1f, spawned.InitialTransform.Scale, precision: 2);
        Assert.Contains("Cape", spawned.HiddenMeshParts);
        Assert.Equal(64f, spawned.WeightKg);

        Assert.True(history.Undo());
        Assert.Single(project.CharacterTracks);
    }

    [Fact]
    public void UserScenePrefabLibrary_PersistsRenamesDuplicatesAndImportsExportsFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_prefabs_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var storePath = Path.Combine(tempDir, "scene_prefabs.json");
            var exportPath = Path.Combine(tempDir, "exported_studio.mrprefab.json");
            var lib = new UserScenePrefabLibrary(storePath);

            var project = CreateSampleProject("lib_test");
            var layout = ScenePrefabApplier.CaptureSceneLayout(project, "My Studio Bundle");
            var saved = lib.Upsert(layout);
            Assert.Single(lib.Entries);

            Assert.True(lib.Rename(saved.PrefabId, "Renamed Studio Bundle"));
            Assert.Equal("Renamed Studio Bundle", lib.TryGetById(saved.PrefabId)!.Name);

            var copy = lib.Duplicate(saved.PrefabId);
            Assert.NotNull(copy);
            Assert.Equal(2, lib.Entries.Count);

            // Export a built-in prefab and re-import it as a user prefab (should allocate a fresh non-builtin ID)
            lib.ExportToFile("builtin_prefab_studio_3pt", exportPath);
            Assert.True(File.Exists(exportPath));
            Assert.True(ScenePrefabDocument.IsPrefabFilePath(exportPath));

            var imported = lib.ImportFromFile(exportPath);
            Assert.NotEqual("builtin_prefab_studio_3pt", imported.PrefabId);
            Assert.False(imported.IsBuiltIn);
            Assert.Equal(3, lib.Entries.Count);

            // Reload from disk and verify persistence
            var reloaded = new UserScenePrefabLibrary(storePath);
            Assert.Equal(3, reloaded.Entries.Count);
            Assert.Contains(reloaded.Entries, e => e.Name == "Renamed Studio Bundle");

            Assert.True(reloaded.Remove(saved.PrefabId));
            Assert.Equal(2, reloaded.Entries.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ScenePrefabDocument_ValidationRejectsEmptyOrMalformedPayloads()
    {
        var emptyLayout = new ScenePrefabDocument
        {
            PrefabId = "bad_1",
            Name = "Empty Layout",
            Kind = ScenePrefabKind.SceneLayout,
            SceneLayout = new SceneLayoutPrefabPayload()
        };
        Assert.NotEmpty(emptyLayout.Validate());

        var badPose = new ScenePrefabDocument
        {
            PrefabId = "bad_2",
            Name = "Missing Anim",
            Kind = ScenePrefabKind.CharacterPosePreset,
            CharacterPose = new CharacterPosePrefabPayload { IncludeGraph = true, IncludeExpression = false }
        };
        Assert.NotEmpty(badPose.Validate());
    }

    private static SceneProject CreateSampleProject(string projectId)
    {
        var project = new SceneProject(projectId, "Sample Scene", 30);
        var graph = new SceneFlowGraph("graph_1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n0",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Stand",
            Position = new GraphPosition(120f, 40f)
        });
        graph.SetEntryNode("n0");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Hero",
            GraphId = "graph_1"
        }, graph);

        project.AddLight(SceneLight.CreatePreset("light_1", SceneLightKind.Point, new SceneVec3(1f, 2f, 1f), "Main Point"));
        project.AddProp(SceneProp.CreatePreset("prop_1", ScenePropKind.Chair, SceneTransform.Identity, "Chair"));
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_1",
            Label = "Opening",
            StartTime = 0f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.EstablishingWide,
            TargetCharacterTrackId = "char_1"
        });
        project.AddCustomShader(new CustomShaderAttachment
        {
            ShaderId = "shader_env_1",
            DisplayName = "Vignette",
            TargetKind = CustomShaderTargetKind.Environment,
            TargetId = string.Empty,
            PassMode = CustomShaderPassMode.PostProcessScreen,
            InlineShaderCode = "shader_type canvas_item;\nvoid fragment() { COLOR = vec4(1.0); }"
        });

        return project;
    }
}
