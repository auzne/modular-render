using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.Mcp;

/// <summary>
/// High-level, pure-C# AI &amp; automation SDK over <c>ModularRender.Core</c> powering both the
/// <c>ModularRender.Mcp</c> Model Context Protocol server and its direct CLI subcommands.
/// </summary>
public sealed class ModularRenderToolkit
{
    public ModularRenderToolkit(ToolkitEnvironment environment)
    {
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    public ToolkitEnvironment Environment { get; }

    // --- 1. Pack & Compatibility Inspection ---

    public object ListPacks(string? packIdFilter = null, string? tagFilter = null, string? stanceFilter = null)
    {
        var ctx = Environment.LoadPacks();
        var packsOut = new List<object>();

        foreach (var pack in ctx.Library.Packs.Values.OrderBy(p => p.PackId, StringComparer.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(packIdFilter) &&
                !pack.PackId.Contains(packIdFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var anims = pack.GetNormalizedAnimations()
                .Select(a => ctx.Library.Animations.TryGetValue(a.Id, out var resolved) ? resolved : a)
                .Where(a =>
                    (string.IsNullOrWhiteSpace(tagFilter) ||
                     a.Tags.Any(t => string.Equals(t, tagFilter.Trim(), StringComparison.OrdinalIgnoreCase))) &&
                    (string.IsNullOrWhiteSpace(stanceFilter) ||
                     string.Equals(a.EntryStance, stanceFilter.Trim(), StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(a.EffectiveExitStance, stanceFilter.Trim(), StringComparison.OrdinalIgnoreCase)))
                .Select(a => new
                {
                    id = a.Id,
                    name = a.DisplayName ?? a.AnimationId,
                    group_id = a.GroupId,
                    entry_stance = a.EntryStance,
                    exit_stance = a.EffectiveExitStance,
                    motion_mode = a.MotionMode.ToString(),
                    clip_file = a.Main?.File,
                    default_blend_seconds = a.DefaultBlendSeconds,
                    tags = a.Tags,
                    compatible_body_types = a.CompatibleBodyTypes,
                    inherits_from = a.InheritsFrom
                })
                .ToArray();

            var characters = pack.Characters.Select(c => new
            {
                character_id = c.CharacterId,
                qualified_id = $"{pack.PackId}/{c.CharacterId}",
                name = c.DisplayName,
                file = c.File,
                body_types = c.BodyTypes
            }).ToArray();

            packsOut.Add(new
            {
                pack_id = pack.PackId,
                name = pack.Name,
                version = pack.Version,
                author = pack.Author,
                is_builtin = ctx.BuiltinPackIds.Contains(pack.PackId),
                character_count = characters.Length,
                animation_count = anims.Length,
                characters,
                animations = anims
            });
        }

        return new
        {
            pack_count = packsOut.Count,
            total_animations = ctx.Library.Animations.Count,
            warnings = ctx.Warnings,
            packs = packsOut
        };
    }

    public object FindAnimationPath(
        string fromAnimationId,
        string toAnimationId,
        string? mode = null,
        int maxHops = 3,
        int seed = 0)
    {
        var ctx = Environment.LoadPacks();
        var parsedMode = string.Equals(mode, "random_bridge", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(mode, "random", StringComparison.OrdinalIgnoreCase)
            ? AutoConnectMode.RandomBridge
            : AutoConnectMode.ShortestPath;

        var result = AutoConnector.FindPath(
            ctx.CompatibilityGraph,
            fromAnimationId,
            toAnimationId,
            new AutoConnectOptions
            {
                Mode = parsedMode,
                MaxHops = Math.Clamp(maxHops, 0, 8),
                Seed = seed
            });

        return new
        {
            success = result.IsSuccess,
            is_direct = result.IsDirect,
            path_animation_ids = result.PathAnimationIds,
            intermediate_animation_ids = result.IntermediateAnimationIds,
            total_cost = result.TotalCost,
            failure_reason = result.FailureReason
        };
    }

    public object ListLookbooksAndPrefabs()
    {
        return new
        {
            lookbooks = LookbookPresetCatalog.AllPresets.Select(p => new
            {
                id = p.Id.ToString(),
                display_name = p.DisplayName,
                tier = p.Tier.ToString(),
                summary = p.ShortSummary
            }).ToArray(),
            film_luts = BuiltInLutCatalog.AllPresets.Select(l => new
            {
                id = l.ToString(),
                display_name = BuiltInLutCatalog.GetDisplayName(l)
            }).ToArray(),
            prefabs = GetAvailablePrefabs().Select(p => new
            {
                prefab_id = p.PrefabId,
                name = p.Name,
                kind = p.Kind.ToString(),
                category = p.Category,
                description = p.Description,
                tags = p.Tags
            }).ToArray()
        };
    }

    // --- 2. Project Creation, Inspection & Authoring ---

    public object CreateProject(
        string outputPath,
        string name = "Untitled AI Scene",
        int frameRate = 30,
        string? lookbookPreset = null,
        bool selfContained = false)
    {
        var fullOut = Environment.ResolveWorkspacePath(outputPath);
        var projectId = $"proj_{Guid.NewGuid().ToString("N")[..10]}";
        var project = new SceneProject(projectId, string.IsNullOrWhiteSpace(name) ? "Untitled AI Scene" : name.Trim(), Math.Clamp(frameRate, 1, 240));

        if (!string.IsNullOrWhiteSpace(lookbookPreset) && TryParseLookbook(lookbookPreset, out var parsedLb))
            project.SetEnvironmentTrack(project.EnvironmentTrack with { DefaultPreset = parsedLb });

        var ctx = Environment.LoadPacks();
        var saved = SaveProject(project, fullOut, ctx, selfContained);

        return new
        {
            saved_path = fullOut,
            project_id = project.ProjectId,
            name = project.Name,
            frame_rate = project.FrameRate,
            lookbook = project.EnvironmentTrack.DefaultPreset.ToString(),
            warnings = saved.Warnings
        };
    }

    public object InspectProject(string projectPath)
    {
        var fullPath = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullPath, ctx);

        return new
        {
            source_path = fullPath,
            project_id = project.ProjectId,
            name = project.Name,
            frame_rate = project.FrameRate,
            duration_override_seconds = project.DurationOverrideSeconds,
            lookbook = project.EnvironmentTrack.DefaultPreset.ToString(),
            environment_cues = project.EnvironmentTrack.Cues.Select(c => new
            {
                cue_id = c.CueId,
                start_time = c.StartTime,
                preset = c.Preset.ToString(),
                transition_duration_seconds = c.TransitionDurationSeconds
            }).ToArray(),
            characters = project.CharacterTracks.Select(c =>
            {
                project.CharacterGraphs.TryGetValue(c.GraphId, out var graph);
                return new
                {
                    track_id = c.TrackId,
                    display_name = c.DisplayName,
                    graph_id = c.GraphId,
                    character_asset_path = c.CharacterAssetPath,
                    pack_id = c.PackId,
                    position = new[] { c.InitialTransform.Position.X, c.InitialTransform.Position.Y, c.InitialTransform.Position.Z },
                    yaw_degrees = c.InitialTransform.YawDegrees,
                    scale = c.InitialTransform.Scale,
                    visible = c.Visible,
                    node_count = graph?.Nodes.Count ?? 0,
                    entry_node_id = graph?.EntryNodeId,
                    nodes = graph?.Nodes.Values.Select(n => new
                    {
                        node_id = n.NodeId,
                        animation_id = n.AnimationId,
                        label = n.Label,
                        speed = n.Parameters.Speed,
                        loop_count = n.Parameters.LoopCount,
                        travel_direction = n.Parameters.TravelDirection.ToString()
                    }).ToArray() ?? [],
                    links = graph?.Links.Values.Select(l => new
                    {
                        link_id = l.LinkId,
                        from_node_id = l.FromNodeId,
                        to_node_id = l.ToNodeId
                    }).ToArray() ?? []
                };
            }).ToArray(),
            camera_shots = project.CameraTrack.Shots.Select(s => new
            {
                shot_id = s.ShotId,
                label = s.Label,
                start_time = s.StartTime,
                duration_seconds = s.DurationSeconds,
                preset = s.Preset.ToString(),
                target_character_track_id = s.TargetCharacterTrackId
            }).ToArray(),
            props = project.Props.Select(p => new
            {
                prop_id = p.PropId,
                display_name = p.DisplayName,
                kind = p.Kind.ToString(),
                position = new[] { p.Transform.Position.X, p.Transform.Position.Y, p.Transform.Position.Z },
                yaw_degrees = p.Transform.YawDegrees,
                scale = p.Transform.Scale,
                anchors = p.Anchors.Select(a => a.AnchorId).ToArray()
            }).ToArray(),
            sceneries = project.Sceneries.Select(s => new
            {
                scenery_id = s.SceneryId,
                display_name = s.DisplayName,
                asset_path = s.AssetPath
            }).ToArray(),
            lights = project.Lights.Select(l => new
            {
                light_id = l.LightId,
                display_name = l.DisplayName,
                kind = l.Kind.ToString(),
                enabled = l.Enabled,
                energy = l.Energy,
                position = new[] { l.Transform.Position.X, l.Transform.Position.Y, l.Transform.Position.Z }
            }).ToArray(),
            audio_tracks = project.AudioTracks.Select(a => new
            {
                track_id = a.TrackId,
                name = a.Name,
                role = a.Role.ToString(),
                clip_count = a.Clips.Count
            }).ToArray(),
            timeline_markers = project.TimelineMarkers.Select(m => new
            {
                marker_id = m.MarkerId,
                time_seconds = m.TimeSeconds,
                label = m.Label,
                notes = m.Notes
            }).ToArray(),
            plugin_properties_count = project.PluginProperties.Count
        };
    }

    public object CheckProjectHealth(string projectPath)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);
        var report = ProjectHealthChecker.Inspect(project, ctx.Library, ctx.AssetResolver, fullIn);

        return new
        {
            project_id = report.ProjectId,
            project_name = report.ProjectName,
            is_healthy = report.IsHealthy,
            total_duration_seconds = report.TotalDurationSeconds,
            total_tracked_files = report.TotalTrackedFiles,
            missing_file_count = report.MissingFileCount,
            error_count = report.ErrorCount,
            warning_count = report.WarningCount,
            missing_pack_ids = report.MissingPackIds,
            issues = report.Issues.Select(i => new
            {
                severity = i.Severity.ToString().ToLowerInvariant(),
                code = i.Code,
                category = i.Category,
                message = i.Message,
                target = i.TargetPathOrId,
                suggested_fix = i.SuggestedFix
            }).ToArray()
        };
    }

    public object AutoDirectCameras(
        string projectPath,
        bool replaceExisting = false,
        float minShotSeconds = 1.5f,
        float maxShotSeconds = 4.5f,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);
        var compiled = TimelineCompiler.Compile(project, ctx.Library);

        var generated = SmartStoryboardGenerator.GenerateShots(
            project,
            compiled,
            new SmartStoryboardOptions
            {
                MinShotDurationSeconds = minShotSeconds,
                MaxShotDurationSeconds = maxShotSeconds
            });

        if (replaceExisting)
        {
            foreach (var existing in project.CameraTrack.Shots.ToArray())
                project.RemoveCameraShot(existing.ShotId);
        }

        if (replaceExisting || project.CameraTrack.Shots.Count == 0)
        {
            foreach (var shot in generated)
                project.AddCameraShot(shot);
            SaveProject(project, fullOut, ctx);
        }

        return new
        {
            saved_path = fullOut,
            applied = replaceExisting || project.CameraTrack.Shots.Count == generated.Count,
            shot_count = generated.Count,
            shots = generated.Select(s => new
            {
                shot_id = s.ShotId,
                label = s.Label,
                start_time = s.StartTime,
                duration_seconds = s.DurationSeconds,
                preset = s.Preset.ToString(),
                target_character_track_id = s.TargetCharacterTrackId
            }).ToArray()
        };
    }

    public object AddCharacter(
        string projectPath,
        string displayName,
        string? characterQualifiedId = null,
        string? trackId = null,
        float x = 0f,
        float y = 0f,
        float z = 0f,
        float yawDegrees = 0f,
        float scale = 1f,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var resolvedTrackId = string.IsNullOrWhiteSpace(trackId)
            ? $"char_{project.CharacterTracks.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}"
            : trackId.Trim();
        var graphId = $"graph_{resolvedTrackId}";

        string? assetPath = null;
        string? packId = null;
        var allChars = ctx.Library.GetAllCharacters();
        PackCharacterAsset? chosen = null;

        if (!string.IsNullOrWhiteSpace(characterQualifiedId))
        {
            chosen = allChars.FirstOrDefault(c =>
                string.Equals(c.Id, characterQualifiedId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Entry.CharacterId, characterQualifiedId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        chosen ??= allChars.FirstOrDefault();
        if (chosen is not null)
        {
            assetPath = chosen.Entry.File;
            packId = chosen.PackId;
        }

        var track = new CharacterTrack
        {
            TrackId = resolvedTrackId,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? resolvedTrackId : displayName.Trim(),
            GraphId = graphId,
            CharacterAssetPath = assetPath ?? "characters/humanoid_mannequin.glb",
            PackId = packId,
            InitialTransform = new SceneTransform(new SceneVec3(x, y, z), yawDegrees, Math.Max(0.05f, scale))
        };

        var graph = new SceneFlowGraph(graphId);
        project.AddCharacterTrack(track, graph);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            graph_id = track.GraphId,
            display_name = track.DisplayName,
            pack_id = track.PackId,
            character_asset_path = track.CharacterAssetPath
        };
    }

    public object AddAnimationSequence(
        string projectPath,
        string trackId,
        IReadOnlyList<string> animationIds,
        bool autoBridge = true,
        float speed = 1f,
        int? loopCount = null,
        string? travelDirection = null,
        string? savePath = null)
    {
        if (animationIds is null || animationIds.Count == 0)
            throw new ArgumentException("At least one animation_id is required.", nameof(animationIds));

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        if (!project.CharacterGraphs.TryGetValue(track.GraphId, out var graph))
        {
            graph = new SceneFlowGraph(track.GraphId);
            project.RegisterGraph(graph);
        }

        var parsedTravel = ParseTravelDirection(travelDirection);
        var clampedSpeed = Math.Clamp(speed, 0.1f, 5f);

        // Find current tail node (if graph already has nodes)
        string? previousNodeId = FindTailNodeId(graph);
        string? previousAnimId = previousNodeId is not null && graph.Nodes.TryGetValue(previousNodeId, out var prevNode)
            ? prevNode.AnimationId
            : null;

        var addedNodeIds = new List<string>();
        var insertedBridgeIds = new List<string>();
        var yCursor = graph.Nodes.Count * 170f;

        foreach (var rawAnimId in animationIds)
        {
            var animId = rawAnimId.Trim();
            if (!ctx.Library.Animations.ContainsKey(animId))
                throw new KeyNotFoundException($"Animation '{animId}' was not found in loaded packs.");

            // Optionally insert AutoConnector bridge animations when transitioning from previous node
            if (autoBridge && !string.IsNullOrWhiteSpace(previousAnimId))
            {
                var path = AutoConnector.FindPath(ctx.CompatibilityGraph, previousAnimId, animId);
                if (path.IsSuccess && !path.IsDirect && path.IntermediateAnimationIds.Count > 0)
                {
                    foreach (var bridgeAnimId in path.IntermediateAnimationIds)
                    {
                        var bridgeNodeId = $"node_{graph.Nodes.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
                        graph.AddNode(new SceneFlowNode
                        {
                            NodeId = bridgeNodeId,
                            AnimationId = bridgeAnimId,
                            Label = "Auto Bridge",
                            Position = new GraphPosition(0f, yCursor)
                        });
                        yCursor += 170f;

                        if (previousNodeId is not null)
                        {
                            graph.AddLink(new SceneFlowLink
                            {
                                LinkId = $"link_{Guid.NewGuid().ToString("N")[..8]}",
                                FromNodeId = previousNodeId,
                                ToNodeId = bridgeNodeId
                            });
                        }

                        previousNodeId = bridgeNodeId;
                        previousAnimId = bridgeAnimId;
                        addedNodeIds.Add(bridgeNodeId);
                        insertedBridgeIds.Add(bridgeAnimId);
                    }
                }
            }

            var nodeId = $"node_{graph.Nodes.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
            graph.AddNode(new SceneFlowNode
            {
                NodeId = nodeId,
                AnimationId = animId,
                Position = new GraphPosition(0f, yCursor),
                Parameters = new NodeParameters
                {
                    Speed = clampedSpeed,
                    LoopCount = loopCount,
                    TravelDirection = parsedTravel
                }
            });
            yCursor += 170f;

            if (graph.EntryNodeId is null)
                graph.SetEntryNode(nodeId);

            if (previousNodeId is not null)
            {
                graph.AddLink(new SceneFlowLink
                {
                    LinkId = $"link_{Guid.NewGuid().ToString("N")[..8]}",
                    FromNodeId = previousNodeId,
                    ToNodeId = nodeId
                });
            }

            previousNodeId = nodeId;
            previousAnimId = animId;
            addedNodeIds.Add(nodeId);
        }

        SaveProject(project, fullOut, ctx);
        var compiled = TimelineCompiler.Compile(project, ctx.Library, ctx.CompatibilityGraph);

        return new
        {
            saved_path = fullOut,
            track_id = trackId,
            added_node_ids = addedNodeIds,
            inserted_bridge_animations = insertedBridgeIds,
            total_duration_seconds = compiled.TotalDuration,
            error_count = compiled.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error),
            warning_count = compiled.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning)
        };
    }

    public object AddCameraShot(
        string projectPath,
        float startTime,
        float durationSeconds,
        string? preset = null,
        string? targetCharacterTrackId = null,
        string? label = null,
        float? fovDegrees = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedPreset = ParseDirectorPreset(preset);
        var targetId = !string.IsNullOrWhiteSpace(targetCharacterTrackId)
            ? targetCharacterTrackId.Trim()
            : project.CharacterTracks.FirstOrDefault()?.TrackId;

        var shot = new CameraShot
        {
            ShotId = $"shot_{project.CameraTrack.Shots.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            Label = string.IsNullOrWhiteSpace(label) ? parsedPreset.ToString() : label.Trim(),
            StartTime = Math.Max(0f, startTime),
            DurationSeconds = Math.Max(0.2f, durationSeconds),
            Preset = parsedPreset,
            TargetCharacterTrackId = targetId,
            FovDegreesOverride = fovDegrees
        };

        project.AddCameraShot(shot);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            shot_id = shot.ShotId,
            preset = shot.Preset.ToString(),
            start_time = shot.StartTime,
            duration_seconds = shot.DurationSeconds,
            target_character_track_id = shot.TargetCharacterTrackId
        };
    }

    public object AddProp(
        string projectPath,
        string? displayName = null,
        string? kind = null,
        float x = 0f,
        float y = 0f,
        float z = 0f,
        float yawDegrees = 0f,
        float scale = 1f,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedKind = ParsePropKind(kind);
        var propId = $"prop_{project.Props.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
        var prop = SceneProp.CreatePreset(
            propId,
            parsedKind,
            new SceneTransform(new SceneVec3(x, y, z), yawDegrees, Math.Max(0.05f, scale)),
            string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim());

        project.AddProp(prop);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            prop_id = prop.PropId,
            display_name = prop.DisplayName,
            kind = prop.Kind.ToString()
        };
    }

    public object AddLight(
        string projectPath,
        string? displayName = null,
        string? kind = null,
        float x = 1.8f,
        float y = 2.4f,
        float z = 1.8f,
        float? energy = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedKind = ParseLightKind(kind);
        var lightId = $"light_{project.Lights.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
        var light = SceneLight.CreatePreset(
            lightId,
            parsedKind,
            new SceneVec3(x, y, z),
            string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim());

        if (energy is float e && float.IsFinite(e) && e >= 0f)
            light = light with { Energy = e };

        project.AddLight(light);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            light_id = light.LightId,
            display_name = light.DisplayName,
            kind = light.Kind.ToString(),
            energy = light.Energy
        };
    }

    public object SetLookbook(
        string projectPath,
        string preset,
        float? addCueAtTimeSeconds = null,
        float transitionSeconds = 0.5f,
        string? savePath = null)
    {
        if (!TryParseLookbook(preset, out var parsedLb))
            throw new ArgumentException($"Unsupported Lookbook preset '{preset}'.", nameof(preset));

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        if (addCueAtTimeSeconds is float t)
        {
            var cue = new EnvironmentCue
            {
                CueId = $"env_cue_{project.EnvironmentTrack.Cues.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
                StartTime = Math.Max(0f, t),
                Preset = parsedLb,
                TransitionDurationSeconds = Math.Max(0f, transitionSeconds)
            };
            project.AddEnvironmentCue(cue);
        }
        else
        {
            project.SetEnvironmentTrack(project.EnvironmentTrack with { DefaultPreset = parsedLb });
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            lookbook = parsedLb.ToString(),
            added_cue_at = addCueAtTimeSeconds
        };
    }

    public object AddMarker(
        string projectPath,
        float timeSeconds,
        string label,
        string? notes = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var marker = new TimelineMarker
        {
            MarkerId = $"marker_{project.TimelineMarkers.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            TimeSeconds = Math.Max(0f, timeSeconds),
            Label = string.IsNullOrWhiteSpace(label) ? "Marker" : label.Trim(),
            Notes = notes
        };
        project.AddTimelineMarker(marker);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            marker_id = marker.MarkerId,
            time_seconds = marker.TimeSeconds,
            label = marker.Label
        };
    }

    private static IReadOnlyList<ScenePrefabDocument> GetAvailablePrefabs()
    {
        var list = new List<ScenePrefabDocument>(BuiltInScenePrefabs.All);
        var userStorePath = AppPaths.GetConfigFilePath("scene_prefabs.json");
        if (File.Exists(userStorePath))
        {
            var userLib = new UserScenePrefabLibrary(userStorePath);
            list.AddRange(userLib.Entries);
        }
        return list;
    }

    public object ApplyPrefab(
        string projectPath,
        string prefabId,
        string? mode = null,
        float playheadSeconds = 0f,
        string? savePath = null)
    {
        ScenePrefabDocument? prefab = null;
        if (ScenePrefabDocument.IsPrefabFilePath(prefabId))
        {
            var resolvedPrefabPath = Environment.ResolveWorkspacePath(prefabId);
            if (File.Exists(resolvedPrefabPath))
                prefab = ScenePrefabDocument.FromJson(File.ReadAllText(resolvedPrefabPath));
        }
        else
        {
            prefab = GetAvailablePrefabs().FirstOrDefault(p =>
                string.Equals(p.PrefabId, prefabId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (prefab is null)
            throw new KeyNotFoundException($"Prefab '{prefabId}' was not found in installed user/community prefabs or as a .mrprefab.json file.");

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var applyMode = string.Equals(mode, "replace", StringComparison.OrdinalIgnoreCase)
            ? ScenePrefabApplyMode.ReplaceMatchingSections
            : string.Equals(mode, "insert_at_playhead", StringComparison.OrdinalIgnoreCase)
                ? ScenePrefabApplyMode.InsertAtPlayhead
                : ScenePrefabApplyMode.Merge;

        var plan = ScenePrefabApplier.BuildApplyPlan(project, prefab, new ScenePrefabApplyOptions
        {
            Mode = applyMode,
            PlayheadTimeSeconds = Math.Max(0f, playheadSeconds),
            ActiveCharacterTrackId = project.CharacterTracks.FirstOrDefault()?.TrackId
        });
        plan.Command.Execute();
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            prefab_id = prefab.PrefabId,
            lights_added = plan.LightsAdded,
            props_added = plan.PropsAdded,
            sceneries_added = plan.SceneriesAdded,
            shots_added = plan.ShotsAdded,
            environment_updated = plan.EnvironmentUpdated
        };
    }

    // --- 3. Deterministic Compilation & Diagnostics ---

    public object CompileProject(string projectPath, float? evaluateAtSeconds = null)
    {
        var fullPath = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullPath, ctx);
        var compiled = TimelineCompiler.Compile(project, ctx.Library, ctx.CompatibilityGraph);

        var errors = compiled.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        var warnings = compiled.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).ToArray();

        object? sampleOut = null;
        if (evaluateAtSeconds is float evalTime)
        {
            var sample = compiled.Evaluate(Math.Max(0f, evalTime));
            sampleOut = new
            {
                time_seconds = sample.TimeSeconds,
                active_lookbook = sample.Environment.ActivePreset.ToString(),
                active_camera_shot_id = sample.Camera.ActiveShotId,
                characters = sample.CharacterStates.Select(ch => new
                {
                    track_id = ch.TrackId,
                    display_name = ch.DisplayName,
                    world_position = new[] { ch.WorldTransform.Position.X, ch.WorldTransform.Position.Y, ch.WorldTransform.Position.Z },
                    world_yaw_degrees = ch.WorldTransform.YawDegrees,
                    active_animation_id = ch.PoseSample?.Primary?.Segment.AnimationId
                }).ToArray()
            };
        }

        var conflicts = compiled.CharacterTracks.SelectMany(ct => ct.BodyPartConflicts).ToArray();

        return new
        {
            source_path = fullPath,
            project_name = project.Name,
            is_valid = errors.Length == 0,
            total_duration_seconds = compiled.TotalDuration,
            frame_rate = project.FrameRate,
            estimated_frame_count = (int)MathF.Ceiling(compiled.TotalDuration * project.FrameRate),
            error_count = errors.Length,
            warning_count = warnings.Length,
            diagnostics = compiled.Diagnostics.Select(d => new
            {
                severity = d.Severity.ToString(),
                code = d.Code,
                message = d.Message,
                node_id = d.NodeId,
                link_id = d.LinkId
            }).ToArray(),
            body_part_conflicts = conflicts.Select(c => new
            {
                character_track_id = c.CharacterTrackId,
                higher_layer = c.HigherLayerName,
                lower_layer = c.LowerLayerName,
                start_time = c.StartTime,
                end_time = c.EndTime,
                conflicting_parts = c.ConflictingParts.ToString()
            }).ToArray(),
            characters = compiled.CharacterTracks.Select(ch => new
            {
                track_id = ch.Track.TrackId,
                display_name = ch.Track.DisplayName,
                duration_seconds = ch.EndTime,
                layer_count = ch.Layers.Count,
                segment_count = ch.CompiledGraphTrack.Segments.Count
            }).ToArray(),
            evaluation_sample = sampleOut
        };
    }

    // --- 4. Headless Render & 3D Scene Export ---

    public HeadlessExecutionResult InvokeRender(
        string projectPath,
        string outputPath,
        string? format = null,
        int? width = null,
        int? height = null,
        int? fps = null,
        string? engine = null,
        string? lookbook = null,
        string? encoder = null,
        string? cyclesPreset = null,
        int? samples = null,
        float? startSeconds = null,
        float? endSeconds = null,
        bool dryRun = false,
        int timeoutSeconds = 600)
    {
        var fullProject = Environment.ResolveWorkspacePath(projectPath);
        var fullOutput = Environment.ResolveWorkspacePath(outputPath);

        var appArgs = HeadlessProcessRunner.BuildRenderAppArguments(
            fullProject, fullOutput, format, width, height, fps, engine, lookbook, encoder, cyclesPreset, samples, startSeconds, endSeconds);

        var parsed = CliRenderArguments.Parse(appArgs);
        if (!parsed.IsValid)
        {
            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: dryRun,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArgs,
                CommandLinePreview: string.Join(' ', appArgs),
                StdOut: string.Empty,
                StdErr: "Invalid render arguments.",
                ValidationErrors: parsed.Errors,
                CompileDiagnostics: []);
        }

        var compileDiag = CollectCompileErrorStrings(fullProject);
        return HeadlessProcessRunner.Execute(Environment, appArgs, dryRun, timeoutSeconds, compileDiag);
    }

    public HeadlessExecutionResult InvokeExport3D(
        string projectPath,
        string outputPath,
        string? format = null,
        string? preset = null,
        string? backend = null,
        int? fps = null,
        bool writeSidecar = false,
        float? startSeconds = null,
        float? endSeconds = null,
        bool dryRun = false,
        int timeoutSeconds = 300)
    {
        var fullProject = Environment.ResolveWorkspacePath(projectPath);
        var fullOutput = Environment.ResolveWorkspacePath(outputPath);

        var appArgs = HeadlessProcessRunner.BuildExport3DAppArguments(
            fullProject, fullOutput, format, preset, backend, fps, writeSidecar, startSeconds, endSeconds);

        var parsed = CliExport3DArguments.Parse(appArgs);
        if (!parsed.IsValid)
        {
            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: dryRun,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArgs,
                CommandLinePreview: string.Join(' ', appArgs),
                StdOut: string.Empty,
                StdErr: "Invalid export-3d arguments.",
                ValidationErrors: parsed.Errors,
                CompileDiagnostics: []);
        }

        var compileDiag = CollectCompileErrorStrings(fullProject);
        return HeadlessProcessRunner.Execute(Environment, appArgs, dryRun, timeoutSeconds, compileDiag);
    }

    // --- Helpers ---

    private IReadOnlyList<string> CollectCompileErrorStrings(string fullProjectPath)
    {
        if (!File.Exists(fullProjectPath))
            return [$"Project file does not exist: '{fullProjectPath}'."];

        try
        {
            var ctx = Environment.LoadPacks();
            var project = LoadProject(fullProjectPath, ctx);
            var compiled = TimelineCompiler.Compile(project, ctx.Library, ctx.CompatibilityGraph);
            return compiled.Diagnostics
                .Select(d => $"[{d.Severity}] {d.Code}: {d.Message}")
                .ToArray();
        }
        catch (Exception ex)
        {
            return [$"Failed to compile project: {ex.Message}"];
        }
    }

    private static SceneProject LoadProject(string fullPath, LoadedPackContext ctx)
    {
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Project file not found: '{fullPath}'.", fullPath);

        if (fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return SceneProject.FromJson(File.ReadAllText(fullPath));

        var loaded = ProjectPackager.LoadFromArchive(fullPath, ctx.Library, ctx.AssetResolver);
        if (!loaded.IsSuccess || loaded.Project is null)
            throw new InvalidDataException($"Failed to load .mrender archive '{fullPath}': {string.Join("; ", loaded.Errors)}");

        return loaded.Project;
    }

    private static ProjectSaveResult SaveProject(
        SceneProject project,
        string fullOutputPath,
        LoadedPackContext ctx,
        bool selfContained = false)
    {
        if (fullOutputPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            File.WriteAllText(fullOutputPath, project.ToJson());
            return new ProjectSaveResult
            {
                OutputPath = fullOutputPath,
                BundleMode = ProjectBundleMode.ReferenceBuiltinsEmbedCustom,
                PackageManifest = new ProjectPackageManifest()
            };
        }

        return ProjectPackager.SaveToArchive(
            project,
            fullOutputPath,
            ctx.Library,
            ctx.AssetResolver,
            new ProjectSaveOptions
            {
                BundleMode = selfContained
                    ? ProjectBundleMode.SelfContainedBundleAll
                    : ProjectBundleMode.ReferenceBuiltinsEmbedCustom,
                BuiltinPackIds = ctx.BuiltinPackIds
            });
    }

    private static string? FindTailNodeId(SceneFlowGraph graph)
    {
        if (graph.Nodes.Count == 0)
            return null;

        var outgoing = new HashSet<string>(graph.Links.Values.Select(l => l.FromNodeId), StringComparer.Ordinal);
        return graph.Nodes.Values
            .OrderByDescending(n => n.Position.Y)
            .FirstOrDefault(n => !outgoing.Contains(n.NodeId))?.NodeId
            ?? graph.Nodes.Keys.Last();
    }

    private static bool TryParseLookbook(string raw, out LookbookPresetId preset)
    {
        var norm = raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        switch (norm)
        {
            case "soft_studio_pbr":
            case "softstudiopbr":
            case "pbr":
                preset = LookbookPresetId.SoftStudioPbr;
                return true;
            case "golden_hour_rim":
            case "goldenhourrim":
            case "golden_hour":
                preset = LookbookPresetId.GoldenHourRim;
                return true;
            case "high_contrast_noir":
            case "highcontrastnoir":
            case "noir":
                preset = LookbookPresetId.HighContrastNoir;
                return true;
            case "anime_cel_ink_outlines":
            case "animecelinkoutlines":
            case "anime_cel":
            case "anime":
            case "stylized":
                preset = LookbookPresetId.AnimeCelInkOutlines;
                return true;
            case "clay_mannequin":
            case "claymannequin":
            case "clay":
                preset = LookbookPresetId.ClayMannequin;
                return true;
            default:
                preset = LookbookPresetId.SoftStudioPbr;
                return false;
        }
    }

    private static DirectorShotPreset ParseDirectorPreset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return DirectorShotPreset.EstablishingWide;

        var norm = raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        return norm switch
        {
            "manual" or "manual_keyframes" or "manualkeyframes" => DirectorShotPreset.ManualKeyframes,
            "medium" or "medium_tracking" or "mediumtracking" => DirectorShotPreset.MediumTracking,
            "ots" or "over_the_shoulder" or "overtheshoulder" => DirectorShotPreset.OverTheShoulder,
            "closeup" or "close_up" or "close_up_portrait" or "closeupportrait" => DirectorShotPreset.CloseUpPortrait,
            "orbit" or "hero_orbit" or "heroorbit" => DirectorShotPreset.HeroOrbit,
            "dolly" or "dolly_path" or "dollypath" => DirectorShotPreset.DollyPath,
            _ => DirectorShotPreset.EstablishingWide
        };
    }

    private static ScenePropKind ParsePropKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ScenePropKind.Chair;

        var norm = raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        return norm switch
        {
            "stool" => ScenePropKind.Stool,
            "table" => ScenePropKind.Table,
            "door" => ScenePropKind.Door,
            "couch" => ScenePropKind.Couch,
            "bed" => ScenePropKind.Bed,
            "cushion" => ScenePropKind.Cushion,
            "liquid_surface" or "water" => ScenePropKind.LiquidSurface,
            "particle_emitter" or "vfx" or "particles" => ScenePropKind.ParticleEmitter,
            "sph_liquid_volume" or "sph" or "sph_liquid" => ScenePropKind.SphLiquidVolume,
            _ => ScenePropKind.Chair
        };
    }

    private static SceneLightKind ParseLightKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return SceneLightKind.Point;

        return raw.Trim().ToLowerInvariant() switch
        {
            "spot" or "spotlight" => SceneLightKind.Spot,
            "area" or "softbox" => SceneLightKind.Area,
            _ => SceneLightKind.Point
        };
    }

    private static LocomotionTravelDirection ParseTravelDirection(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return LocomotionTravelDirection.Forward;

        var norm = raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        return norm switch
        {
            "up_slope" or "upslope" or "up" => LocomotionTravelDirection.UpSlope,
            "down_slope" or "downslope" or "down" => LocomotionTravelDirection.DownSlope,
            "straight_up" or "straightup" => LocomotionTravelDirection.StraightUp,
            "straight_down" or "straightdown" => LocomotionTravelDirection.StraightDown,
            "backward" or "back" => LocomotionTravelDirection.Backward,
            "custom" or "custom_slope" => LocomotionTravelDirection.CustomSlope,
            _ => LocomotionTravelDirection.Forward
        };
    }
}
