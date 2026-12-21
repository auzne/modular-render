using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Options controlling how a <see cref="ScenePrefabDocument"/> is applied into a <see cref="SceneProject"/>.
/// </summary>
public sealed record ScenePrefabApplyOptions
{
    public ScenePrefabApplyMode Mode { get; init; } = ScenePrefabApplyMode.Merge;
    public float PlayheadTimeSeconds { get; init; }
    public string? ActiveCharacterTrackId { get; init; }
    public string? FallbackCharacterAssetPath { get; init; } = "characters/humanoid_mannequin.glb";
    public string? FallbackCharacterPackId { get; init; } = "builtin_starter";
    public bool ApplyCharacterTransformIfIncluded { get; init; } = true;
}

/// <summary>
/// Result returned by <see cref="ScenePrefabApplier.BuildApplyPlan"/> containing a single atomic
/// reversible <see cref="CompositeCommand"/> and summary metadata for UI selection &amp; feedback.
/// </summary>
public sealed record ScenePrefabApplyPlan(
    CompositeCommand Command,
    int LightsAdded,
    int PropsAdded,
    int SceneriesAdded,
    int ShotsAdded,
    bool EnvironmentUpdated,
    string? PrimaryCharacterTrackId,
    string? PrimaryShotId,
    string? PrimaryPropId,
    string? PrimaryLightId);

/// <summary>
/// Pure-C# service for capturing reusable <see cref="ScenePrefabDocument"/> bundles from a
/// <see cref="SceneProject"/> and building atomic, Undo/Redo-safe <see cref="CompositeCommand"/>
/// plans to apply Scene Layouts, Shot Presets, and Character Pose Presets into any project.
/// </summary>
public static class ScenePrefabApplier
{
    public static ScenePrefabDocument CaptureSceneLayout(
        SceneProject project,
        string name,
        string? description = null,
        string? category = null,
        IReadOnlyList<string>? tags = null,
        bool includeEnvironment = true,
        bool includeLights = true,
        bool includeCamera = true,
        bool includeProps = true,
        bool includeSceneries = true,
        bool includeEnvironmentShaders = true)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var envShaders = includeEnvironmentShaders
            ? project.GetCustomShadersForTarget(CustomShaderTargetKind.Environment, null).ToArray()
            : [];

        var payload = new SceneLayoutPrefabPayload
        {
            IncludeEnvironment = includeEnvironment,
            EnvironmentTrack = includeEnvironment ? project.EnvironmentTrack : null,
            IncludeLights = includeLights,
            Lights = includeLights ? project.Lights.ToArray() : [],
            IncludeCamera = includeCamera,
            CameraShots = includeCamera ? project.CameraTrack.Shots.ToArray() : [],
            IncludeProps = includeProps,
            Props = includeProps ? project.Props.ToArray() : [],
            IncludeSceneries = includeSceneries,
            Sceneries = includeSceneries ? project.Sceneries.ToArray() : [],
            IncludeEnvironmentShaders = includeEnvironmentShaders && envShaders.Length > 0,
            EnvironmentShaders = envShaders
        };

        return new ScenePrefabDocument
        {
            PrefabId = $"user_prefab_{Guid.NewGuid():N}",
            Name = name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Kind = ScenePrefabKind.SceneLayout,
            Category = string.IsNullOrWhiteSpace(category) ? "Custom Layout" : category.Trim(),
            Tags = NormalizeTags(tags),
            CreatedUtc = DateTime.UtcNow,
            SceneLayout = payload
        };
    }

    public static ScenePrefabDocument CaptureShotPreset(
        SceneProject project,
        CameraShot? sourceShot,
        string name,
        string? description = null,
        string? category = null,
        IReadOnlyList<string>? tags = null,
        bool includeEnvironmentCue = false,
        bool includeLights = false,
        CameraKeyframe? fallbackViewportCamera = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        CameraShot capturedShot;
        if (sourceShot is not null)
        {
            capturedShot = sourceShot with
            {
                StartTime = 0f,
                Label = string.IsNullOrWhiteSpace(sourceShot.Label) ? name.Trim() : sourceShot.Label
            };
        }
        else if (fallbackViewportCamera is not null)
        {
            capturedShot = new CameraShot
            {
                ShotId = "shot_captured_viewport",
                Label = name.Trim(),
                StartTime = 0f,
                DurationSeconds = 3.0f,
                Preset = DirectorShotPreset.ManualKeyframes,
                Keyframes = [fallbackViewportCamera with { LocalTimeSeconds = 0f }]
            };
        }
        else
        {
            capturedShot = new CameraShot
            {
                ShotId = "shot_captured_default",
                Label = name.Trim(),
                StartTime = 0f,
                DurationSeconds = 3.0f,
                Preset = DirectorShotPreset.EstablishingWide
            };
        }

        EnvironmentCue? envCue = null;
        if (includeEnvironmentCue)
        {
            var activeCue = project.EnvironmentTrack.Cues
                .OrderBy(c => c.StartTime)
                .LastOrDefault(c => c.StartTime <= (sourceShot?.StartTime ?? 0f) + 1e-4f);

            envCue = activeCue is not null
                ? activeCue with { StartTime = 0f }
                : new EnvironmentCue
                {
                    CueId = "cue_shot_mood",
                    Label = LookbookPresetCatalog.Get(project.EnvironmentTrack.DefaultPreset).DisplayName,
                    StartTime = 0f,
                    TransitionDurationSeconds = 0.25f,
                    Preset = project.EnvironmentTrack.DefaultPreset,
                    CustomSkyboxPathOverride = project.EnvironmentTrack.CustomSkyboxEnabled
                        ? project.EnvironmentTrack.CustomSkyboxPath
                        : null,
                    CustomSkyboxRotationOverride = project.EnvironmentTrack.CustomSkyboxEnabled &&
                                                   !string.IsNullOrWhiteSpace(project.EnvironmentTrack.CustomSkyboxPath)
                        ? project.EnvironmentTrack.CustomSkyboxRotationDegrees
                        : null,
                    CustomSkyboxEnergyOverride = project.EnvironmentTrack.CustomSkyboxEnabled &&
                                                 !string.IsNullOrWhiteSpace(project.EnvironmentTrack.CustomSkyboxPath)
                        ? project.EnvironmentTrack.CustomSkyboxEnergy
                        : null
                };
        }

        var payload = new ShotPresetPrefabPayload
        {
            Shot = capturedShot,
            IncludeEnvironmentCue = includeEnvironmentCue && envCue is not null,
            EnvironmentCue = envCue,
            IncludeLights = includeLights && project.Lights.Count > 0,
            Lights = includeLights ? project.Lights.ToArray() : []
        };

        return new ScenePrefabDocument
        {
            PrefabId = $"user_prefab_{Guid.NewGuid():N}",
            Name = name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Kind = ScenePrefabKind.ShotPreset,
            Category = string.IsNullOrWhiteSpace(category) ? "Camera Shots" : category.Trim(),
            Tags = NormalizeTags(tags),
            CreatedUtc = DateTime.UtcNow,
            ShotPreset = payload
        };
    }

    public static ScenePrefabDocument CaptureCharacterPosePreset(
        SceneProject project,
        CharacterTrack track,
        string name,
        string? description = null,
        string? category = null,
        IReadOnlyList<string>? tags = null,
        bool includeGraph = true,
        bool includeTransform = false,
        bool includeExpression = true,
        bool includeHiddenMeshParts = false,
        bool includePhysicsSettings = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(track);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        SceneFlowGraphSnapshot? graphSnap = null;
        string? primaryAnimId = null;
        NodeParameters? primaryParams = null;

        if (includeGraph && project.CharacterGraphs.TryGetValue(track.GraphId, out var graph) && graph.Nodes.Count > 0)
        {
            graphSnap = graph.ToSnapshot();
            var entryNode = graph.EntryNodeId is not null && graph.Nodes.TryGetValue(graph.EntryNodeId, out var en)
                ? en
                : graph.Nodes.Values.FirstOrDefault();
            primaryAnimId = entryNode?.AnimationId;
            primaryParams = entryNode?.Parameters;
        }

        var hasGraph = includeGraph && graphSnap is not null && graphSnap.Nodes.Count > 0;

        var payload = new CharacterPosePrefabPayload
        {
            IncludeGraph = hasGraph,
            AnimationId = primaryAnimId,
            NodeParameters = primaryParams,
            GraphSnapshot = graphSnap,
            IncludeTransform = includeTransform,
            Transform = includeTransform ? track.InitialTransform : null,
            IncludeExpression = includeExpression,
            ExpressionSettings = includeExpression ? track.ExpressionSettings : null,
            IncludeHiddenMeshParts = includeHiddenMeshParts,
            HiddenMeshParts = includeHiddenMeshParts ? track.HiddenMeshParts.ToArray() : [],
            IncludePhysicsSettings = includePhysicsSettings,
            SecondaryMotion = includePhysicsSettings ? track.SecondaryMotion : null,
            SoftTissue = includePhysicsSettings ? track.SoftTissue : null,
            ContactPhysics = includePhysicsSettings ? track.ContactPhysics : null,
            WeightKg = includePhysicsSettings ? track.WeightKg : null
        };

        return new ScenePrefabDocument
        {
            PrefabId = $"user_prefab_{Guid.NewGuid():N}",
            Name = name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Kind = ScenePrefabKind.CharacterPosePreset,
            Category = string.IsNullOrWhiteSpace(category) ? "Character Poses" : category.Trim(),
            Tags = NormalizeTags(tags),
            CreatedUtc = DateTime.UtcNow,
            CharacterPose = payload
        };
    }

    public static ScenePrefabApplyPlan BuildApplyPlan(
        SceneProject project,
        ScenePrefabDocument prefab,
        ScenePrefabApplyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(prefab);

        var opts = options ?? new ScenePrefabApplyOptions();
        var errors = prefab.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException($"Cannot apply invalid prefab '{prefab.Name}': {string.Join("; ", errors)}");

        return prefab.Kind switch
        {
            ScenePrefabKind.SceneLayout => BuildSceneLayoutPlan(project, prefab, opts),
            ScenePrefabKind.ShotPreset => BuildShotPresetPlan(project, prefab, opts),
            ScenePrefabKind.CharacterPosePreset => BuildCharacterPosePlan(project, prefab, opts),
            _ => throw new NotSupportedException($"Unsupported prefab kind '{prefab.Kind}'.")
        };
    }

    private static ScenePrefabApplyPlan BuildSceneLayoutPlan(
        SceneProject project,
        ScenePrefabDocument prefab,
        ScenePrefabApplyOptions opts)
    {
        var payload = prefab.SceneLayout!;
        var replace = opts.Mode == ScenePrefabApplyMode.ReplaceMatchingSections;
        var commands = new List<IEditCommand>();

        var lightsAdded = 0;
        var propsAdded = 0;
        var sceneriesAdded = 0;
        var shotsAdded = 0;
        var envUpdated = false;
        string? primaryShotId = null;
        string? primaryPropId = null;
        string? primaryLightId = null;

        var targetCharId = ResolveTargetCharacterId(project, opts.ActiveCharacterTrackId);

        // 1. Environment / Lookbook / Skybox
        if (payload.IncludeEnvironment && payload.EnvironmentTrack is not null)
        {
            commands.Add(new UpdateEnvironmentTrackCommand(project, payload.EnvironmentTrack));
            envUpdated = true;
        }

        // 2. Environment Custom Shaders
        if (payload.IncludeEnvironmentShaders)
        {
            var existingEnvShaders = project.GetCustomShadersForTarget(CustomShaderTargetKind.Environment, null);
            var usedShaderIds = new HashSet<string>(project.CustomShaders.Select(s => s.ShaderId), StringComparer.Ordinal);
            if (replace)
            {
                foreach (var old in existingEnvShaders)
                {
                    commands.Add(new RemoveCustomShaderCommand(project, old.ShaderId));
                    usedShaderIds.Remove(old.ShaderId);
                }
            }

            foreach (var shader in payload.EnvironmentShaders)
            {
                var shaderId = AllocateUniqueId(shader.ShaderId, "shader_env", usedShaderIds);
                commands.Add(new AddCustomShaderCommand(project, shader with
                {
                    ShaderId = shaderId,
                    TargetKind = CustomShaderTargetKind.Environment,
                    TargetId = string.Empty
                }));
            }
        }

        // 3. Placeable Lights
        if (payload.IncludeLights)
        {
            var usedLightIds = new HashSet<string>(project.Lights.Select(l => l.LightId), StringComparer.Ordinal);
            if (replace)
            {
                foreach (var old in project.Lights.ToArray())
                {
                    commands.Add(new RemoveSceneLightCommand(project, old.LightId));
                    usedLightIds.Remove(old.LightId);
                }
            }

            foreach (var light in payload.Lights)
            {
                var lightId = AllocateUniqueId(light.LightId, "light_prefab", usedLightIds);
                commands.Add(new AddSceneLightCommand(project, light with { LightId = lightId }));
                primaryLightId ??= lightId;
                lightsAdded++;
            }
        }

        // 4. Props
        if (payload.IncludeProps)
        {
            var usedPropIds = new HashSet<string>(project.Props.Select(p => p.PropId), StringComparer.Ordinal);
            if (replace)
            {
                foreach (var old in project.Props.ToArray())
                {
                    commands.Add(new RemoveScenePropCommand(project, old.PropId));
                    usedPropIds.Remove(old.PropId);
                }
            }

            foreach (var prop in payload.Props)
            {
                var propId = AllocateUniqueId(prop.PropId, "prop_prefab", usedPropIds);
                commands.Add(new AddScenePropCommand(project, prop with { PropId = propId }));
                primaryPropId ??= propId;
                propsAdded++;
            }
        }

        // 5. Sceneries
        if (payload.IncludeSceneries)
        {
            var usedSceneryIds = new HashSet<string>(project.Sceneries.Select(s => s.SceneryId), StringComparer.Ordinal);
            if (replace)
            {
                foreach (var old in project.Sceneries.ToArray())
                {
                    commands.Add(new RemoveSceneSceneryCommand(project, old.SceneryId));
                    usedSceneryIds.Remove(old.SceneryId);
                }
            }

            foreach (var scenery in payload.Sceneries)
            {
                var sceneryId = AllocateUniqueId(scenery.SceneryId, "scenery_prefab", usedSceneryIds);
                commands.Add(new AddSceneSceneryCommand(project, scenery with { SceneryId = sceneryId }));
                sceneriesAdded++;
            }
        }

        // 6. Camera Shots
        if (payload.IncludeCamera)
        {
            var usedShotIds = new HashSet<string>(project.CameraTrack.Shots.Select(s => s.ShotId), StringComparer.Ordinal);
            var timeShift = 0f;
            if (replace)
            {
                foreach (var old in project.CameraTrack.Shots.ToArray())
                {
                    commands.Add(new RemoveCameraShotCommand(project, old.ShotId));
                    usedShotIds.Remove(old.ShotId);
                }
            }
            else if (project.CameraTrack.Shots.Count > 0)
            {
                // When merging onto an existing camera track, start after existing shots or at playhead.
                var minSourceStart = payload.CameraShots.Count > 0
                    ? payload.CameraShots.Min(s => s.StartTime)
                    : 0f;
                var targetStart = MathF.Max(0f, opts.PlayheadTimeSeconds);
                timeShift = MathF.Max(0f, targetStart - minSourceStart);
            }

            foreach (var shot in payload.CameraShots)
            {
                var shotId = AllocateUniqueId(shot.ShotId, "shot_prefab", usedShotIds);
                var startTime = MathF.Round(MathF.Max(0f, shot.StartTime + timeShift), 2);
                var remappedTarget = RemapTargetCharacter(shot.TargetCharacterTrackId, project, targetCharId);
                var updatedDolly = shot.DollyPath is not null
                    ? shot.DollyPath with
                    {
                        PathId = $"dolly_{shotId}",
                        StartTime = startTime,
                        DurationSeconds = shot.DurationSeconds
                    }
                    : null;

                commands.Add(new AddCameraShotCommand(project, shot with
                {
                    ShotId = shotId,
                    StartTime = startTime,
                    TargetCharacterTrackId = remappedTarget,
                    DollyPath = updatedDolly
                }));
                primaryShotId ??= shotId;
                shotsAdded++;
            }

            if (!project.CameraTrack.Enabled && payload.CameraShots.Count > 0)
                commands.Add(new SetCameraTrackEnabledCommand(project, true));
        }

        var desc = replace
            ? $"Apply scene prefab '{prefab.Name}' (replace)"
            : $"Apply scene prefab '{prefab.Name}'";
        return new ScenePrefabApplyPlan(
            new CompositeCommand(desc, commands),
            LightsAdded: lightsAdded,
            PropsAdded: propsAdded,
            SceneriesAdded: sceneriesAdded,
            ShotsAdded: shotsAdded,
            EnvironmentUpdated: envUpdated,
            PrimaryCharacterTrackId: null,
            PrimaryShotId: primaryShotId,
            PrimaryPropId: primaryPropId,
            PrimaryLightId: primaryLightId);
    }

    private static ScenePrefabApplyPlan BuildShotPresetPlan(
        SceneProject project,
        ScenePrefabDocument prefab,
        ScenePrefabApplyOptions opts)
    {
        var payload = prefab.ShotPreset!;
        var replaceCamera = opts.Mode == ScenePrefabApplyMode.ReplaceCameraTrack;
        var commands = new List<IEditCommand>();

        var usedShotIds = new HashSet<string>(project.CameraTrack.Shots.Select(s => s.ShotId), StringComparer.Ordinal);
        if (replaceCamera)
        {
            foreach (var old in project.CameraTrack.Shots.ToArray())
            {
                commands.Add(new RemoveCameraShotCommand(project, old.ShotId));
                usedShotIds.Remove(old.ShotId);
            }
        }

        var insertStart = replaceCamera ? 0f : MathF.Round(MathF.Max(0f, opts.PlayheadTimeSeconds), 2);
        var shotId = AllocateUniqueId(payload.Shot.ShotId, "shot_preset", usedShotIds);
        var targetCharId = ResolveTargetCharacterId(project, opts.ActiveCharacterTrackId);
        var remappedTarget = RemapTargetCharacter(payload.Shot.TargetCharacterTrackId, project, targetCharId);

        var updatedDolly = payload.Shot.DollyPath is not null
            ? payload.Shot.DollyPath with
            {
                PathId = $"dolly_{shotId}",
                StartTime = insertStart,
                DurationSeconds = payload.Shot.DurationSeconds
            }
            : null;

        commands.Add(new AddCameraShotCommand(project, payload.Shot with
        {
            ShotId = shotId,
            StartTime = insertStart,
            TargetCharacterTrackId = remappedTarget,
            DollyPath = updatedDolly
        }));

        if (!project.CameraTrack.Enabled)
            commands.Add(new SetCameraTrackEnabledCommand(project, true));

        var envUpdated = false;
        if (payload.IncludeEnvironmentCue && payload.EnvironmentCue is not null)
        {
            var usedCueIds = new HashSet<string>(project.EnvironmentTrack.Cues.Select(c => c.CueId), StringComparer.Ordinal);
            var cueId = AllocateUniqueId(payload.EnvironmentCue.CueId, "env_shot_cue", usedCueIds);
            commands.Add(new AddEnvironmentCueCommand(project, payload.EnvironmentCue with
            {
                CueId = cueId,
                StartTime = insertStart
            }));
            envUpdated = true;
        }

        var lightsAdded = 0;
        string? primaryLightId = null;
        if (payload.IncludeLights && payload.Lights.Count > 0)
        {
            var usedLightIds = new HashSet<string>(project.Lights.Select(l => l.LightId), StringComparer.Ordinal);
            foreach (var light in payload.Lights)
            {
                var lightId = AllocateUniqueId(light.LightId, "light_shot", usedLightIds);
                commands.Add(new AddSceneLightCommand(project, light with { LightId = lightId }));
                primaryLightId ??= lightId;
                lightsAdded++;
            }
        }

        var desc = replaceCamera
            ? $"Apply shot preset '{prefab.Name}' (replace camera)"
            : $"Insert shot preset '{prefab.Name}' at {insertStart:0.00}s";

        return new ScenePrefabApplyPlan(
            new CompositeCommand(desc, commands),
            LightsAdded: lightsAdded,
            PropsAdded: 0,
            SceneriesAdded: 0,
            ShotsAdded: 1,
            EnvironmentUpdated: envUpdated,
            PrimaryCharacterTrackId: null,
            PrimaryShotId: shotId,
            PrimaryPropId: null,
            PrimaryLightId: primaryLightId);
    }

    private static ScenePrefabApplyPlan BuildCharacterPosePlan(
        SceneProject project,
        ScenePrefabDocument prefab,
        ScenePrefabApplyOptions opts)
    {
        var payload = prefab.CharacterPose!;
        var commands = new List<IEditCommand>();

        var targetTrack = ResolveTargetCharacterTrack(project, opts.ActiveCharacterTrackId);
        var spawnNew = opts.Mode == ScenePrefabApplyMode.SpawnNewCharacter || targetTrack is null;

        if (spawnNew)
        {
            var usedTrackIds = new HashSet<string>(project.CharacterTracks.Select(t => t.TrackId), StringComparer.Ordinal);
            var usedGraphIds = new HashSet<string>(project.CharacterGraphs.Keys, StringComparer.Ordinal);
            var trackId = AllocateUniqueId("char_pose", "char_pose", usedTrackIds);
            var graphId = AllocateUniqueId($"graph_{trackId}", "graph_pose", usedGraphIds);

            var graph = BuildGraphForPose(graphId, payload);

            var existingCount = project.CharacterTracks.Count;
            var side = existingCount % 2 == 0 ? -1f : 1f;
            var ring = (existingCount + 1) / 2;
            var defaultTransform = new SceneTransform(
                new SceneVec3(existingCount == 0 ? 0f : side * 1.1f * ring, 0f, existingCount == 0 ? 0f : -0.35f * ring),
                yawDegrees: existingCount == 0 ? 0f : (side < 0f ? 20f : -20f),
                scale: 1.0f);

            var newTrack = new CharacterTrack
            {
                TrackId = trackId,
                DisplayName = prefab.Name,
                GraphId = graphId,
                PackId = opts.FallbackCharacterPackId,
                CharacterAssetPath = string.IsNullOrWhiteSpace(opts.FallbackCharacterAssetPath)
                    ? "characters/humanoid_mannequin.glb"
                    : opts.FallbackCharacterAssetPath,
                StartOffsetSeconds = MathF.Round(MathF.Max(0f, opts.PlayheadTimeSeconds), 2),
                InitialTransform = payload.IncludeTransform && payload.Transform is SceneTransform tr
                    ? tr
                    : defaultTransform,
                ExpressionSettings = payload.IncludeExpression && payload.ExpressionSettings is not null
                    ? payload.ExpressionSettings
                    : new CharacterExpressionSettings(),
                HiddenMeshParts = payload.IncludeHiddenMeshParts ? payload.HiddenMeshParts.ToArray() : [],
                SecondaryMotion = payload.IncludePhysicsSettings && payload.SecondaryMotion is not null
                    ? payload.SecondaryMotion
                    : new SecondaryMotionSettings(),
                SoftTissue = payload.IncludePhysicsSettings && payload.SoftTissue is not null
                    ? payload.SoftTissue
                    : new CharacterSoftTissueSettings(),
                ContactPhysics = payload.IncludePhysicsSettings && payload.ContactPhysics is not null
                    ? payload.ContactPhysics
                    : new CharacterContactPhysicsSettings(),
                WeightKg = payload.IncludePhysicsSettings ? payload.WeightKg : null
            };

            commands.Add(new AddCharacterTrackCommand(project, newTrack, graph));
            return new ScenePrefabApplyPlan(
                new CompositeCommand($"Spawn character with pose preset '{prefab.Name}'", commands),
                LightsAdded: 0,
                PropsAdded: 0,
                SceneriesAdded: 0,
                ShotsAdded: 0,
                EnvironmentUpdated: false,
                PrimaryCharacterTrackId: trackId,
                PrimaryShotId: null,
                PrimaryPropId: null,
                PrimaryLightId: null);
        }

        // Apply onto existing active character track
        var updatedTrack = targetTrack!;
        if (payload.IncludeTransform && opts.ApplyCharacterTransformIfIncluded && payload.Transform is SceneTransform newTransform)
            updatedTrack = updatedTrack with { InitialTransform = newTransform };
        if (payload.IncludeExpression && payload.ExpressionSettings is not null)
            updatedTrack = updatedTrack with { ExpressionSettings = payload.ExpressionSettings };
        if (payload.IncludeHiddenMeshParts)
            updatedTrack = updatedTrack with { HiddenMeshParts = payload.HiddenMeshParts.ToArray() };
        if (payload.IncludePhysicsSettings)
        {
            updatedTrack = updatedTrack with
            {
                SecondaryMotion = payload.SecondaryMotion ?? updatedTrack.SecondaryMotion,
                SoftTissue = payload.SoftTissue ?? updatedTrack.SoftTissue,
                ContactPhysics = payload.ContactPhysics ?? updatedTrack.ContactPhysics,
                WeightKg = payload.WeightKg ?? updatedTrack.WeightKg
            };
        }

        if (!ReferenceEquals(updatedTrack, targetTrack))
            commands.Add(new UpdateCharacterTrackCommand(project, updatedTrack));

        if (payload.IncludeGraph && project.CharacterGraphs.TryGetValue(targetTrack!.GraphId, out var existingGraph))
        {
            var newSnapshot = BuildGraphSnapshotForPose(existingGraph.GraphId, payload);
            commands.Add(new ReplaceGraphSnapshotCommand(
                existingGraph,
                newSnapshot,
                $"Apply pose graph '{prefab.Name}'"));
        }

        return new ScenePrefabApplyPlan(
            new CompositeCommand($"Apply pose preset '{prefab.Name}' to '{targetTrack!.DisplayName}'", commands),
            LightsAdded: 0,
            PropsAdded: 0,
            SceneriesAdded: 0,
            ShotsAdded: 0,
            EnvironmentUpdated: false,
            PrimaryCharacterTrackId: targetTrack.TrackId,
            PrimaryShotId: null,
            PrimaryPropId: null,
            PrimaryLightId: null);
    }

    private static SceneFlowGraph BuildGraphForPose(string graphId, CharacterPosePrefabPayload payload)
    {
        if (payload.IncludeGraph)
        {
            var snap = BuildGraphSnapshotForPose(graphId, payload);
            return SceneFlowGraph.FromSnapshot(snap);
        }

        var fallback = new SceneFlowGraph(graphId);
        fallback.AddNode(new SceneFlowNode
        {
            NodeId = "n_pose",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(120f, 40f),
            Parameters = new NodeParameters { DurationSeconds = 2.0f }
        });
        fallback.SetEntryNode("n_pose");
        return fallback;
    }

    private static SceneFlowGraphSnapshot BuildGraphSnapshotForPose(string graphId, CharacterPosePrefabPayload payload)
    {
        if (payload.GraphSnapshot is { Nodes.Count: > 0 } snap)
            return snap with { GraphId = graphId };

        var animId = !string.IsNullOrWhiteSpace(payload.AnimationId)
            ? payload.AnimationId.Trim()
            : "builtin_starter/idle:stand_relaxed";
        var shortLabel = animId.Contains(':') ? animId[(animId.LastIndexOf(':') + 1)..] : animId;

        return new SceneFlowGraphSnapshot
        {
            GraphId = graphId,
            EntryNodeId = "n_pose",
            Nodes =
            [
                new SceneFlowNode
                {
                    NodeId = "n_pose",
                    AnimationId = animId,
                    Label = shortLabel,
                    Position = new GraphPosition(120f, 40f),
                    Parameters = payload.NodeParameters ?? new NodeParameters()
                }
            ],
            Links = []
        };
    }

    private static string? ResolveTargetCharacterId(SceneProject project, string? activeCharacterTrackId)
    {
        if (!string.IsNullOrWhiteSpace(activeCharacterTrackId) &&
            project.TryGetCharacterTrack(activeCharacterTrackId) is not null)
        {
            return activeCharacterTrackId;
        }

        return project.CharacterTracks.FirstOrDefault()?.TrackId;
    }

    private static CharacterTrack? ResolveTargetCharacterTrack(SceneProject project, string? activeCharacterTrackId)
    {
        if (!string.IsNullOrWhiteSpace(activeCharacterTrackId) &&
            project.TryGetCharacterTrack(activeCharacterTrackId) is CharacterTrack active)
        {
            return active;
        }

        return project.CharacterTracks.FirstOrDefault();
    }

    private static string? RemapTargetCharacter(string? shotTargetId, SceneProject project, string? fallbackCharacterId)
    {
        if (!string.IsNullOrWhiteSpace(shotTargetId) && project.TryGetCharacterTrack(shotTargetId) is not null)
            return shotTargetId;

        return fallbackCharacterId;
    }

    private static string AllocateUniqueId(string? preferredId, string fallbackPrefix, HashSet<string> usedIds)
    {
        var baseId = string.IsNullOrWhiteSpace(preferredId) ? fallbackPrefix : preferredId.Trim();
        if (usedIds.Add(baseId))
            return baseId;

        var counter = 2;
        while (true)
        {
            var candidate = $"{baseId}_{counter++}";
            if (usedIds.Add(candidate))
                return candidate;
        }
    }

    private static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
            return [];

        return tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
