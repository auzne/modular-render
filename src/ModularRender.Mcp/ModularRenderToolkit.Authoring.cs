using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Mcp;

public sealed partial class ModularRenderToolkit
{
    // --- Character, Layers, Animations, Physics, Expressions & Splines ---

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
        string? savePath = null,
        string? customAssetPath = null,
        bool? footLockingEnabled = null,
        float groundHeight = 0f,
        float? weightKg = null)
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

        if (!string.IsNullOrWhiteSpace(customAssetPath))
        {
            assetPath = Environment.ResolveWorkspacePath(customAssetPath);
            packId = null;
        }
        else
        {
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
        }

        FootLockingSettings? footLocking = footLockingEnabled.HasValue
            ? new FootLockingSettings
            {
                Enabled = footLockingEnabled.Value,
                GroundHeight = float.IsFinite(groundHeight) ? groundHeight : 0f
            }
            : null;

        var track = new CharacterTrack
        {
            TrackId = resolvedTrackId,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? resolvedTrackId : displayName.Trim(),
            GraphId = graphId,
            CharacterAssetPath = assetPath ?? "characters/humanoid_mannequin.glb",
            PackId = packId,
            InitialTransform = new SceneTransform(new SceneVec3(x, y, z), yawDegrees, Math.Max(0.05f, scale)),
            WeightKg = weightKg,
            FootLocking = footLocking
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
            character_asset_path = track.CharacterAssetPath,
            foot_locking_enabled = track.FootLocking?.Enabled ?? false
        };
    }

    public object AddCharacterLayer(
        string projectPath,
        string trackId,
        string name,
        float startOffsetSeconds = 0f,
        bool loopLayer = false,
        bool muted = false,
        int? insertIndex = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        var suffix = Guid.NewGuid().ToString("N")[..5];
        var layerId = $"{track.TrackId}_tl{track.EffectiveTimelines.Count}_{suffix}";
        var graphId = $"graph_{layerId}";

        var layer = new CharacterTimelineLayer
        {
            LayerId = layerId,
            Name = string.IsNullOrWhiteSpace(name) ? $"Layer {track.EffectiveTimelines.Count}" : name.Trim(),
            GraphId = graphId,
            StartOffsetSeconds = Math.Max(0f, startOffsetSeconds),
            LoopLayer = loopLayer,
            Muted = muted
        };

        project.AddCharacterTimelineLayer(track.TrackId, layer, new SceneFlowGraph(graphId), insertIndex);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            layer_id = layer.LayerId,
            graph_id = layer.GraphId,
            name = layer.Name,
            layer_count = project.TryGetCharacterTrack(track.TrackId)!.EffectiveTimelines.Count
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
        string? savePath = null,
        string? layerId = null,
        bool mirror = false,
        float? blendSeconds = null,
        string? propAnchorTarget = null)
    {
        if (animationIds is null || animationIds.Count == 0)
            throw new ArgumentException("At least one animation_id is required.", nameof(animationIds));

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var graph = project.GetGraphForLayer(trackId, layerId);
        var parsedTravel = ParseTravelDirection(travelDirection);
        var clampedSpeed = Math.Clamp(speed, 0.1f, 5f);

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

            PropAnchorTarget? parsedAnchor = null;
            if (!string.IsNullOrWhiteSpace(propAnchorTarget))
            {
                var trimmedAnchor = propAnchorTarget.Trim();
                var sepIdx = trimmedAnchor.IndexOf(':');
                var pId = sepIdx > 0 ? trimmedAnchor[..sepIdx].Trim() : trimmedAnchor;
                var aId = sepIdx > 0 ? trimmedAnchor[(sepIdx + 1)..].Trim() : (project.TryGetProp(pId)?.Anchors.FirstOrDefault()?.AnchorId ?? "seat");
                if (!string.IsNullOrWhiteSpace(pId) && !string.IsNullOrWhiteSpace(aId))
                    parsedAnchor = new PropAnchorTarget { PropId = pId, AnchorId = aId };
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
                    Mirror = mirror,
                    BlendSecondsOverride = blendSeconds,
                    TravelDirection = parsedTravel,
                    PropAnchorTarget = parsedAnchor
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
            layer_id = layerId,
            added_node_ids = addedNodeIds,
            inserted_bridge_animations = insertedBridgeIds,
            total_duration_seconds = compiled.TotalDuration,
            error_count = compiled.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error),
            warning_count = compiled.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning)
        };
    }

    public object ConfigureCharacterFootLocking(
        string projectPath,
        string trackId,
        bool enabled = true,
        float? groundHeight = null,
        float? footSoleOffset = null,
        float? liftHeightThreshold = null,
        float? lockSpeedThreshold = null,
        float? blendSeconds = null,
        bool? clampFloorPenetration = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        var current = track.FootLocking ?? new FootLockingSettings();
        var updated = current with
        {
            Enabled = enabled,
            GroundHeight = groundHeight ?? current.GroundHeight,
            FootSoleOffset = footSoleOffset ?? current.FootSoleOffset,
            LiftHeightThreshold = liftHeightThreshold is float lt ? Math.Clamp(lt, 0.005f, 1f) : current.LiftHeightThreshold,
            LockSpeedThreshold = lockSpeedThreshold is float ls ? Math.Clamp(ls, 0.01f, 5f) : current.LockSpeedThreshold,
            BlendSeconds = blendSeconds is float bs ? Math.Clamp(bs, 0.01f, 2f) : current.BlendSeconds,
            ClampFloorPenetration = clampFloorPenetration ?? current.ClampFloorPenetration
        };

        project.UpdateCharacterTrack(track with { FootLocking = updated });
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            foot_locking = new
            {
                enabled = updated.Enabled,
                ground_height = updated.GroundHeight,
                foot_sole_offset = updated.FootSoleOffset,
                lift_height_threshold = updated.LiftHeightThreshold,
                lock_speed_threshold = updated.LockSpeedThreshold,
                blend_seconds = updated.BlendSeconds,
                clamp_floor_penetration = updated.ClampFloorPenetration
            }
        };
    }

    public object ConfigureCharacterPhysics(
        string projectPath,
        string trackId,
        bool? springBoneEnabled = null,
        bool? contactPhysicsEnabled = null,
        string? contactReactionMode = null,
        float? massKg = null,
        float? impactMultiplier = null,
        bool? softTissueEnabled = null,
        string? softTissuePreset = null,
        string? softTissueFallbackMode = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        var sm = track.SecondaryMotion ?? new SecondaryMotionSettings();
        if (springBoneEnabled.HasValue)
            sm = sm with { Enabled = springBoneEnabled.Value };

        var cp = track.ContactPhysics ?? new CharacterContactPhysicsSettings();
        if (contactPhysicsEnabled.HasValue)
            cp = cp with { Enabled = contactPhysicsEnabled.Value };
        if (!string.IsNullOrWhiteSpace(contactReactionMode))
        {
            cp = cp with
            {
                ReactionMode = contactReactionMode.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
                {
                    "active_recoil_only" => ContactPhysicsReactionMode.ActiveRecoilOnly,
                    "full_ragdoll_on_impact" => ContactPhysicsReactionMode.FullRagdollOnImpact,
                    "kinematic_only" => ContactPhysicsReactionMode.KinematicOnly,
                    _ => ContactPhysicsReactionMode.ThreeTier
                }
            };
        }
        if (massKg is float m && float.IsFinite(m))
            cp = cp with { MassKg = Math.Clamp(m, 10f, 500f) };
        if (impactMultiplier is float im && float.IsFinite(im))
            cp = cp with { ImpactMultiplier = Math.Clamp(im, 0.1f, 5f) };

        var st = track.SoftTissue ?? new CharacterSoftTissueSettings();
        if (!string.IsNullOrWhiteSpace(softTissuePreset))
        {
            var presetEnum = softTissuePreset.Trim().ToLowerInvariant() switch
            {
                "firm" => SoftTissuePreset.Firm,
                "soft" => SoftTissuePreset.Soft,
                "stylized" => SoftTissuePreset.Stylized,
                "subtle" => SoftTissuePreset.Subtle,
                _ => SoftTissuePreset.Natural
            };
            st = CharacterSoftTissueSettings.CreatePreset(presetEnum);
        }
        if (softTissueEnabled.HasValue)
            st = st with { Enabled = softTissueEnabled.Value };
        if (!string.IsNullOrWhiteSpace(softTissueFallbackMode))
        {
            st = st with
            {
                BonelessFallbackMode = softTissueFallbackMode.Trim().ToLowerInvariant() switch
                {
                    "off" => SoftTissueFallbackMode.Off,
                    "force" => SoftTissueFallbackMode.Force,
                    _ => SoftTissueFallbackMode.Auto
                }
            };
        }

        project.UpdateCharacterTrack(track with
        {
            SecondaryMotion = sm,
            ContactPhysics = cp,
            SoftTissue = st,
            WeightKg = massKg ?? track.WeightKg
        });
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            spring_bone_enabled = sm.Enabled,
            contact_physics = new
            {
                enabled = cp.Enabled,
                reaction_mode = cp.ReactionMode.ToString(),
                mass_kg = cp.MassKg,
                impact_multiplier = cp.ImpactMultiplier
            },
            soft_tissue = new
            {
                enabled = st.Enabled,
                fallback_mode = st.BonelessFallbackMode.ToString(),
                global_intensity = st.GlobalIntensity
            }
        };
    }

    public object AddRagdollSpan(
        string projectPath,
        string trackId,
        float startTime,
        float durationSeconds = 3f,
        bool holdUntilEnd = false,
        float blendOutSeconds = 0.35f,
        float muscleStiffness = 0f,
        float impulseX = 0f,
        float impulseY = 0f,
        float impulseZ = 0f,
        string? impulseTarget = null,
        string? label = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        var parsedTarget = (impulseTarget ?? "torso").Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "full_body" => RagdollImpulseTarget.FullBody,
            "head" => RagdollImpulseTarget.Head,
            "hips" => RagdollImpulseTarget.Hips,
            _ => RagdollImpulseTarget.Torso
        };

        var span = new CharacterRagdollSpan
        {
            SpanId = $"ragdoll_{track.RagdollSpans.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            Label = string.IsNullOrWhiteSpace(label) ? "Ragdoll" : label.Trim(),
            StartTime = Math.Max(0f, startTime),
            DurationSeconds = Math.Max(0.1f, durationSeconds),
            HoldUntilEnd = holdUntilEnd,
            BlendOutSeconds = Math.Clamp(blendOutSeconds, 0f, 10f),
            MuscleStiffness = Math.Clamp(muscleStiffness, 0f, 1f),
            ImpulseVelocity = new SceneVec3(impulseX, impulseY, impulseZ),
            ImpulseTarget = parsedTarget
        };

        project.AddCharacterRagdollSpan(track.TrackId, span);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            span_id = span.SpanId,
            start_time = span.StartTime,
            duration_seconds = span.DurationSeconds,
            hold_until_end = span.HoldUntilEnd
        };
    }

    public object AddExpressionCue(
        string projectPath,
        string trackId,
        float? startTime = null,
        string? expression = null,
        float intensity = 1f,
        float transitionSeconds = 0.25f,
        bool? autoBlinkEnabled = null,
        float? blinkOverride = null,
        string? lookAtMode = null,
        string? lookAtTargetId = null,
        float? lookAtX = null,
        float? lookAtY = null,
        float? lookAtZ = null,
        string? label = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        FacialExpressionPreset? parsedExpr = null;
        if (!string.IsNullOrWhiteSpace(expression))
            parsedExpr = ParseFacialExpression(expression);

        EyeLookAtTargetKind? parsedLookAt = null;
        if (!string.IsNullOrWhiteSpace(lookAtMode))
            parsedLookAt = ParseEyeLookAtMode(lookAtMode);

        SceneVec3? worldPt = lookAtX.HasValue || lookAtY.HasValue || lookAtZ.HasValue
            ? new SceneVec3(lookAtX ?? 0f, lookAtY ?? 1.5f, lookAtZ ?? 0f)
            : null;

        if (!startTime.HasValue)
        {
            var settings = track.ExpressionSettings ?? new CharacterExpressionSettings();
            var nextSettings = settings with
            {
                DefaultExpression = parsedExpr ?? settings.DefaultExpression,
                DefaultIntensity = Math.Clamp(intensity, 0f, 1f),
                AutoBlinkEnabled = autoBlinkEnabled ?? settings.AutoBlinkEnabled,
                DefaultLookAtMode = parsedLookAt ?? settings.DefaultLookAtMode,
                DefaultLookAtTargetId = lookAtTargetId ?? settings.DefaultLookAtTargetId,
                DefaultLookAtWorldPoint = worldPt ?? settings.DefaultLookAtWorldPoint
            };
            project.UpdateCharacterTrack(track with { ExpressionSettings = nextSettings });
            SaveProject(project, fullOut, ctx);

            return new
            {
                saved_path = fullOut,
                track_id = track.TrackId,
                updated_baseline = true,
                default_expression = nextSettings.DefaultExpression.ToString(),
                auto_blink_enabled = nextSettings.AutoBlinkEnabled,
                default_look_at_mode = nextSettings.DefaultLookAtMode.ToString()
            };
        }

        var cue = new CharacterExpressionCue
        {
            CueId = $"expr_{track.ExpressionCues.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            StartTime = Math.Max(0f, startTime.Value),
            Label = label,
            TransitionSeconds = Math.Clamp(transitionSeconds, 0f, 10f),
            Expression = parsedExpr,
            Intensity = Math.Clamp(intensity, 0f, 1f),
            BlinkOverride = blinkOverride is float bo ? Math.Clamp(bo, 0f, 1f) : null,
            AutoBlinkEnabledOverride = autoBlinkEnabled,
            LookAtMode = parsedLookAt,
            LookAtTargetId = lookAtTargetId,
            LookAtWorldPoint = worldPt
        };

        project.AddCharacterExpressionCue(track.TrackId, cue);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            cue_id = cue.CueId,
            start_time = cue.StartTime,
            expression = cue.Expression?.ToString(),
            look_at_mode = cue.LookAtMode?.ToString()
        };
    }

    public object AddCharacterStateCue(
        string projectPath,
        string trackId,
        float startTime,
        IReadOnlyList<string>? showMeshParts = null,
        IReadOnlyList<string>? hideMeshParts = null,
        bool? physicsEnabled = null,
        IReadOnlyList<string>? enablePhysicsChains = null,
        IReadOnlyList<string>? disablePhysicsChains = null,
        string? label = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var track = project.TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' was not found in project.");

        var cue = new CharacterStateCue
        {
            CueId = $"state_{track.StateCues.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            StartTime = Math.Max(0f, startTime),
            Label = string.IsNullOrWhiteSpace(label) ? "Part / Physics Cue" : label.Trim(),
            ShowMeshParts = showMeshParts ?? [],
            HideMeshParts = hideMeshParts ?? [],
            PhysicsEnabled = physicsEnabled,
            EnablePhysicsChains = enablePhysicsChains ?? [],
            DisablePhysicsChains = disablePhysicsChains ?? []
        };

        project.AddCharacterStateCue(track.TrackId, cue);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            track_id = track.TrackId,
            cue_id = cue.CueId,
            start_time = cue.StartTime
        };
    }

    public object AddPathSpline(
        string projectPath,
        string ownerKind,
        string ownerId,
        IReadOnlyList<SceneVec3> waypointPositions,
        float startTime = 0f,
        float durationSeconds = 4f,
        string? curveKind = null,
        string? easing = null,
        string? loopMode = null,
        bool orientToPath = true,
        bool closedLoop = false,
        string? label = null,
        string? savePath = null)
    {
        if (waypointPositions is null || waypointPositions.Count < 2)
            throw new ArgumentException("At least 2 waypoints are required for a path spline.", nameof(waypointPositions));

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedCurve = (curveKind ?? "catmull_rom").Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "cubic_bezier" or "bezier" => PathSplineCurveKind.CubicBezier,
            "linear" => PathSplineCurveKind.Linear,
            _ => PathSplineCurveKind.CatmullRom
        };

        var parsedEasing = (easing ?? "ease_in_out").Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "linear" => PathEasingKind.Linear,
            "ease_in" => PathEasingKind.EaseIn,
            "ease_out" => PathEasingKind.EaseOut,
            "smoother_step" => PathEasingKind.SmootherStep,
            _ => PathEasingKind.EaseInOut
        };

        var parsedLoop = (loopMode ?? "hold_end").Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "loop" => PathLoopMode.Loop,
            "ping_pong" => PathLoopMode.PingPong,
            _ => PathLoopMode.HoldEnd
        };

        var spline = new MotionPathSpline
        {
            PathId = $"path_{Guid.NewGuid().ToString("N")[..6]}",
            Label = string.IsNullOrWhiteSpace(label) ? "Motion Path" : label.Trim(),
            StartTime = Math.Max(0f, startTime),
            DurationSeconds = Math.Max(0.1f, durationSeconds),
            CurveKind = parsedCurve,
            Easing = parsedEasing,
            LoopMode = parsedLoop,
            OrientToPath = orientToPath,
            ClosedLoop = closedLoop,
            Waypoints = waypointPositions.Select(p => new PathSplineWaypoint { Position = p }).ToArray()
        };

        var normKind = ownerKind.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        switch (normKind)
        {
            case "character":
            {
                var track = project.TryGetCharacterTrack(ownerId)
                    ?? throw new KeyNotFoundException($"CharacterTrack '{ownerId}' was not found.");
                project.UpdateCharacterTrack(track with { PathSplines = track.PathSplines.Append(spline).ToArray() });
                break;
            }
            case "prop":
            {
                var prop = project.TryGetProp(ownerId)
                    ?? throw new KeyNotFoundException($"SceneProp '{ownerId}' was not found.");
                project.UpdateProp(prop with { PathSplines = prop.PathSplines.Append(spline).ToArray() });
                break;
            }
            case "camera_shot":
            case "shot":
            {
                var shot = project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))
                    ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' was not found.");
                project.UpdateCameraShot(shot with
                {
                    Preset = DirectorShotPreset.DollyPath,
                    DollyPath = spline with { StartTime = shot.StartTime, DurationSeconds = shot.DurationSeconds }
                });
                break;
            }
            default:
                throw new ArgumentException($"Unsupported owner_kind '{ownerKind}'. Expected: character, prop, or camera_shot.", nameof(ownerKind));
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            owner_kind = normKind,
            owner_id = ownerId,
            path_id = spline.PathId,
            waypoint_count = spline.Waypoints.Count
        };
    }

    // --- Cameras, Props, Sceneries, Lights, Audio, Post-FX, Shaders & Audio-Reactive ---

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

    public object AddCameraShot(
        string projectPath,
        float startTime,
        float durationSeconds,
        string? preset = null,
        string? targetCharacterTrackId = null,
        string? label = null,
        float? fovDegrees = null,
        string? savePath = null,
        string? framing = null,
        bool depthOfFieldEnabled = false,
        float? distanceOverride = null,
        float? orbitSpeedDegreesPerSecond = null)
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
            Framing = ParseFraming(framing),
            TargetCharacterTrackId = targetId,
            FovDegreesOverride = fovDegrees,
            DepthOfFieldEnabled = depthOfFieldEnabled,
            DistanceOverride = distanceOverride,
            OrbitSpeedDegreesPerSecond = orbitSpeedDegreesPerSecond ?? 28f
        };

        project.AddCameraShot(shot);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            shot_id = shot.ShotId,
            preset = shot.Preset.ToString(),
            framing = shot.Framing.ToString(),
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
        string? savePath = null,
        string? customAssetPath = null,
        string? particlePreset = null,
        string? liquidPreset = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedKind = !string.IsNullOrWhiteSpace(customAssetPath) && string.IsNullOrWhiteSpace(kind)
            ? ScenePropKind.CustomMesh
            : ParsePropKind(kind);

        var propId = $"prop_{project.Props.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
        var transform = new SceneTransform(new SceneVec3(x, y, z), yawDegrees, Math.Max(0.05f, scale));
        var prop = SceneProp.CreatePreset(
            propId,
            parsedKind,
            transform,
            string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim());

        if (!string.IsNullOrWhiteSpace(customAssetPath))
        {
            var resolvedAsset = Environment.ResolveWorkspacePath(customAssetPath);
            prop = prop with { Kind = ScenePropKind.CustomMesh, CustomAssetPath = resolvedAsset };
        }

        if (prop.Kind == ScenePropKind.ParticleEmitter && !string.IsNullOrWhiteSpace(particlePreset))
        {
            var pPreset = particlePreset.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
            {
                "rain" => ParticleVfxPreset.Rain,
                "snow" => ParticleVfxPreset.Snow,
                "sparks" => ParticleVfxPreset.Sparks,
                "fog" or "smoke" or "fog_smoke_cards" => ParticleVfxPreset.FogSmokeCards,
                _ => ParticleVfxPreset.DustMotes
            };
            prop = prop with { ParticleEmitter = ParticleEmitterSettings.FromPreset(pPreset) };
        }

        if (prop.Kind == ScenePropKind.LiquidSurface && !string.IsNullOrWhiteSpace(liquidPreset))
        {
            var lPreset = liquidPreset.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
            {
                "ocean" or "ocean_waves" => LiquidSurfacePreset.OceanWaves,
                "calm_pond" or "pond" => LiquidSurfacePreset.CalmPond,
                "stylized" or "stylized_anime" or "stylized_anime_water" => LiquidSurfacePreset.StylizedAnimeWater,
                "lava" or "magma" or "lava_magma" => LiquidSurfacePreset.LavaMagma,
                _ => LiquidSurfacePreset.ClearPool
            };
            prop = prop with { LiquidSurface = LiquidSurfaceSettings.FromPreset(lPreset) };
        }

        if (prop.Kind == ScenePropKind.SphLiquidVolume && !string.IsNullOrWhiteSpace(liquidPreset))
        {
            var sPreset = liquidPreset.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
            {
                "interactive_pool" or "pool" => SphLiquidPreset.InteractivePool,
                "fountain" or "fountain_stream" => SphLiquidPreset.FountainStream,
                "molten_magma" or "magma" or "lava" => SphLiquidPreset.MoltenMagma,
                _ => SphLiquidPreset.DamBreakSplash
            };
            prop = prop with { SphLiquid = SphLiquidSettings.FromPreset(sPreset) };
        }

        project.AddProp(prop);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            prop_id = prop.PropId,
            display_name = prop.DisplayName,
            kind = prop.Kind.ToString(),
            custom_asset_path = prop.CustomAssetPath
        };
    }

    public object AddScenery(
        string projectPath,
        string assetPath,
        string? displayName = null,
        float x = 0f,
        float y = 0f,
        float z = 0f,
        float yawDegrees = 0f,
        float scale = 1f,
        bool hideReferenceFloor = true,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var fullAsset = Environment.ResolveWorkspacePath(assetPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var sceneryId = $"scenery_{project.Sceneries.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
        var scenery = new SceneScenery
        {
            SceneryId = sceneryId,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(fullAsset) : displayName.Trim(),
            AssetPath = fullAsset,
            Transform = new SceneTransform(new SceneVec3(x, y, z), yawDegrees, Math.Max(0.05f, scale)),
            HideReferenceFloor = hideReferenceFloor
        };

        project.AddScenery(scenery);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            scenery_id = scenery.SceneryId,
            display_name = scenery.DisplayName,
            asset_path = scenery.AssetPath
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
        string? savePath = null,
        string? colorHex = null,
        float? range = null,
        bool? castShadows = null,
        float? spotAngleDegrees = null,
        float? areaWidth = null,
        float? areaHeight = null)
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
            light = light with { Energy = Math.Clamp(e, 0f, 500f) };
        if (TryParseHexColor(colorHex, out var parsedColor))
            light = light with { Color = parsedColor };
        if (range is float r && float.IsFinite(r))
            light = light with { Range = Math.Clamp(r, 0.2f, 500f) };
        if (castShadows.HasValue)
            light = light with { CastShadows = castShadows.Value };
        if (spotAngleDegrees is float sa && float.IsFinite(sa))
            light = light with { SpotAngleDegrees = Math.Clamp(sa, 2f, 89f) };
        if (areaWidth is float aw && float.IsFinite(aw))
            light = light with { AreaWidth = Math.Clamp(aw, 0.1f, 50f) };
        if (areaHeight is float ah && float.IsFinite(ah))
            light = light with { AreaHeight = Math.Clamp(ah, 0.1f, 50f) };

        project.AddLight(light);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            light_id = light.LightId,
            display_name = light.DisplayName,
            kind = light.Kind.ToString(),
            energy = light.Energy,
            range = light.Range
        };
    }

    public object AddLightCue(
        string projectPath,
        string lightId,
        float startTime,
        float transitionSeconds = 0.35f,
        bool? enabled = null,
        float? energy = null,
        string? colorHex = null,
        float? range = null,
        float? spotAngleDegrees = null,
        string? label = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var light = project.TryGetLight(lightId)
            ?? throw new KeyNotFoundException($"SceneLight '{lightId}' was not found.");

        SceneColor? parsedColor = TryParseHexColor(colorHex, out var c) ? c : null;
        var cue = new SceneLightCue
        {
            CueId = SceneLightEvaluator.AllocateCueId(light.Cues),
            StartTime = Math.Max(0f, startTime),
            TransitionSeconds = Math.Max(0f, transitionSeconds),
            Label = label,
            Enabled = enabled,
            Color = parsedColor,
            Energy = energy is float e ? Math.Clamp(e, 0f, 500f) : null,
            Range = range is float r ? Math.Clamp(r, 0.2f, 500f) : null,
            SpotAngleDegrees = spotAngleDegrees is float sa ? Math.Clamp(sa, 2f, 89f) : null
        };

        project.AddLightCue(light.LightId, cue);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            light_id = light.LightId,
            cue_id = cue.CueId,
            start_time = cue.StartTime,
            transition_seconds = cue.TransitionSeconds
        };
    }

    public object AddAudioTrack(
        string projectPath,
        string name,
        string? role = null,
        string? audioFilePath = null,
        float startTime = 0f,
        float? durationSeconds = null,
        float volume = 1f,
        string? targetCharacterTrackId = null,
        string? lipSyncMode = null,
        string? lipSyncDataPath = null,
        string? trackId = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedRole = (role ?? "music").Trim().ToLowerInvariant() switch
        {
            "dialogue" or "voice" => AudioBusRole.Dialogue,
            "sfx" => AudioBusRole.Sfx,
            "ambience" or "ambient" => AudioBusRole.Ambience,
            _ => AudioBusRole.Music
        };

        var resolvedTrackId = string.IsNullOrWhiteSpace(trackId)
            ? $"audio_{project.AudioTracks.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}"
            : trackId.Trim();

        var existingTrack = project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, resolvedTrackId, StringComparison.Ordinal));
        if (existingTrack is null)
        {
            var newTrack = new AudioTrack
            {
                TrackId = resolvedTrackId,
                Name = string.IsNullOrWhiteSpace(name) ? resolvedTrackId : name.Trim(),
                Role = parsedRole,
                Volume = Math.Clamp(volume, 0f, 4f)
            };
            project.AddAudioTrack(newTrack);
        }

        string? addedClipId = null;
        if (!string.IsNullOrWhiteSpace(audioFilePath))
        {
            var resolvedAudio = Environment.ResolveWorkspacePath(audioFilePath);
            var resolvedLipSync = string.IsNullOrWhiteSpace(lipSyncDataPath)
                ? null
                : Environment.ResolveWorkspacePath(lipSyncDataPath);

            var effectiveDuration = durationSeconds ?? 0f;
            if (effectiveDuration <= 0f && File.Exists(resolvedAudio) &&
                resolvedAudio.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) &&
                AudioWaveformExtractor.TryExtractFromWavFile(resolvedAudio, out var wf, out _) &&
                wf is not null && wf.DurationSeconds > 0f)
            {
                effectiveDuration = wf.DurationSeconds;
            }
            if (effectiveDuration <= 0f)
                effectiveDuration = 3.0f;

            var parsedLipSync = (lipSyncMode ?? "auto").Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
            {
                "off" or "disabled" or "none" => LipSyncMode.Off,
                "rhubarb" or "rhubarb_json" => LipSyncMode.RhubarbJson,
                "wav" or "wav_envelope" or "audio_envelope" => LipSyncMode.AudioEnvelope,
                _ => LipSyncMode.Auto
            };

            addedClipId = $"aclip_{Guid.NewGuid().ToString("N")[..6]}";
            var clip = new AudioTrackClip
            {
                ClipId = addedClipId,
                Label = Path.GetFileNameWithoutExtension(resolvedAudio),
                AssetPath = resolvedAudio,
                StartTime = Math.Max(0f, startTime),
                DurationSeconds = Math.Max(0.05f, effectiveDuration),
                Volume = Math.Clamp(volume, 0f, 4f),
                TargetCharacterTrackId = string.IsNullOrWhiteSpace(targetCharacterTrackId) ? null : targetCharacterTrackId.Trim(),
                LipSyncMode = parsedLipSync,
                LipSyncDataPath = resolvedLipSync
            };

            project.AddAudioClip(resolvedTrackId, clip);
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            track_id = resolvedTrackId,
            role = parsedRole.ToString(),
            clip_id = addedClipId
        };
    }

    public object ConfigurePostFx(
        string projectPath,
        string? lutPreset = null,
        string? lutFilePath = null,
        float? lutIntensity = null,
        float? exposure = null,
        float? bloomIntensity = null,
        float? bloomThreshold = null,
        float? vignetteIntensity = null,
        float? vignetteSoftness = null,
        bool? dofEnabled = null,
        float? dofBlurAmount = null,
        float? dofFocusDistance = null,
        string? customSkyboxPath = null,
        float? customSkyboxRotationDegrees = null,
        float? customSkyboxEnergy = null,
        float? addKeyframeAtTimeSeconds = null,
        string? keyframeLabel = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        string? addedKeyframeId = null;
        if (addKeyframeAtTimeSeconds is float kfTime)
        {
            var kf = new PostFxKeyframe
            {
                KeyframeId = $"pfx_{Guid.NewGuid().ToString("N")[..6]}",
                TimeSeconds = Math.Max(0f, kfTime),
                Label = keyframeLabel,
                Exposure = exposure,
                BloomIntensity = bloomIntensity,
                BloomThreshold = bloomThreshold,
                VignetteIntensity = vignetteIntensity,
                VignetteSoftness = vignetteSoftness,
                DofEnabled = dofEnabled,
                DofBlurAmount = dofBlurAmount,
                DofFocusDistance = dofFocusDistance,
                LutIntensity = lutIntensity
            };
            project.AddPostFxKeyframe(kf);
            addedKeyframeId = kf.KeyframeId;
        }
        else
        {
            var env = project.EnvironmentTrack;
            var postFx = env.PostFx ?? new EnvironmentPostFxSettings();

            var nextLutPreset = postFx.LutPreset;
            var nextLutPath = postFx.LutFilePath;
            if (!string.IsNullOrWhiteSpace(lutFilePath))
            {
                nextLutPath = Environment.ResolveWorkspacePath(lutFilePath);
                nextLutPreset = BuiltInLutPresetId.CustomCubeFile;
            }
            else if (!string.IsNullOrWhiteSpace(lutPreset))
            {
                nextLutPreset = ParseLutPreset(lutPreset);
            }

            var nextPostFx = postFx with
            {
                LutPreset = nextLutPreset,
                LutFilePath = nextLutPath,
                LutIntensity = lutIntensity is float li ? Math.Clamp(li, 0f, 1f) : postFx.LutIntensity,
                ExposureOverride = exposure ?? postFx.ExposureOverride,
                BloomIntensityOverride = bloomIntensity ?? postFx.BloomIntensityOverride,
                BloomThreshold = bloomThreshold is float bt ? Math.Clamp(bt, 0f, 6f) : postFx.BloomThreshold,
                VignetteIntensity = vignetteIntensity is float vi ? Math.Clamp(vi, 0f, 1f) : postFx.VignetteIntensity,
                VignetteSoftness = vignetteSoftness is float vs ? Math.Clamp(vs, 0.05f, 1f) : postFx.VignetteSoftness,
                DofEnabledOverride = dofEnabled ?? postFx.DofEnabledOverride,
                DofBlurAmount = dofBlurAmount is float db ? Math.Clamp(db, 0f, 0.5f) : postFx.DofBlurAmount,
                DofFocusDistanceOverride = dofFocusDistance ?? postFx.DofFocusDistanceOverride
            };

            var nextEnv = env with
            {
                PostFx = nextPostFx,
                CustomSkyboxPath = !string.IsNullOrWhiteSpace(customSkyboxPath)
                    ? Environment.ResolveWorkspacePath(customSkyboxPath)
                    : env.CustomSkyboxPath,
                CustomSkyboxRotationDegrees = customSkyboxRotationDegrees ?? env.CustomSkyboxRotationDegrees,
                CustomSkyboxEnergy = customSkyboxEnergy is float se ? Math.Clamp(se, 0f, 20f) : env.CustomSkyboxEnergy
            };

            project.SetEnvironmentTrack(nextEnv);
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            added_keyframe_id = addedKeyframeId,
            lut_preset = project.EnvironmentTrack.PostFx.LutPreset.ToString(),
            lut_intensity = project.EnvironmentTrack.PostFx.LutIntensity,
            custom_skybox_path = project.EnvironmentTrack.CustomSkyboxPath,
            keyframe_count = project.EnvironmentTrack.PostFx.Keyframes.Count
        };
    }

    public object AddCustomShader(
        string projectPath,
        string targetKind,
        string? targetId = null,
        string? templateId = null,
        string? shaderFilePath = null,
        string? inlineShaderCode = null,
        string? passMode = null,
        string? displayName = null,
        string? targetMeshPart = null,
        IReadOnlyDictionary<string, float>? floatUniforms = null,
        IReadOnlyDictionary<string, string>? colorUniforms = null,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var parsedTargetKind = targetKind.Trim().ToLowerInvariant() switch
        {
            "prop" => CustomShaderTargetKind.Prop,
            "scenery" => CustomShaderTargetKind.Scenery,
            "environment" or "screen" or "post_process" => CustomShaderTargetKind.Environment,
            _ => CustomShaderTargetKind.Character
        };

        BuiltInShaderTemplate? template = null;
        if (!string.IsNullOrWhiteSpace(templateId))
        {
            template = BuiltInCustomShaderTemplates.All.FirstOrDefault(t =>
                string.Equals(t.TemplateId, templateId.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Built-in shader template '{templateId}' was not found.");
        }

        var resolvedFilePath = string.IsNullOrWhiteSpace(shaderFilePath)
            ? null
            : Environment.ResolveWorkspacePath(shaderFilePath);

        var resolvedCode = !string.IsNullOrWhiteSpace(inlineShaderCode)
            ? inlineShaderCode
            : template?.ShaderCode;

        if (string.IsNullOrWhiteSpace(resolvedFilePath) && string.IsNullOrWhiteSpace(resolvedCode))
            throw new ArgumentException("Specify template_id, shader_file_path, or inline_shader_code.");

        var resolvedPassMode = parsedTargetKind == CustomShaderTargetKind.Environment
            ? CustomShaderPassMode.PostProcessScreen
            : !string.IsNullOrWhiteSpace(passMode)
                ? passMode.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
                {
                    "material_override" => CustomShaderPassMode.MaterialOverride,
                    "post_process_screen" => CustomShaderPassMode.PostProcessScreen,
                    _ => CustomShaderPassMode.NextPassOverlay
                }
                : template?.DefaultPassMode ?? CustomShaderPassMode.NextPassOverlay;

        var uniforms = new Dictionary<string, ShaderUniformValue>(StringComparer.Ordinal);
        if (floatUniforms is not null)
        {
            foreach (var (k, v) in floatUniforms)
            {
                if (!string.IsNullOrWhiteSpace(k) && float.IsFinite(v))
                    uniforms[k.Trim()] = ShaderUniformValue.FromFloat(v);
            }
        }
        if (colorUniforms is not null)
        {
            foreach (var (k, hex) in colorUniforms)
            {
                if (!string.IsNullOrWhiteSpace(k) && TryParseHexColor(hex, out var col))
                    uniforms[k.Trim()] = ShaderUniformValue.FromColor(col.R, col.G, col.B, col.A);
            }
        }

        var shader = new CustomShaderAttachment
        {
            ShaderId = $"shader_{project.CustomShaders.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}",
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? template?.DisplayName ?? Path.GetFileNameWithoutExtension(resolvedFilePath ?? "Custom Shader")
                : displayName.Trim(),
            TargetKind = parsedTargetKind,
            TargetId = parsedTargetKind == CustomShaderTargetKind.Environment ? "environment" : (targetId ?? string.Empty).Trim(),
            TargetMeshPart = string.IsNullOrWhiteSpace(targetMeshPart) ? null : targetMeshPart.Trim(),
            PassMode = resolvedPassMode,
            ShaderFilePath = resolvedFilePath,
            InlineShaderCode = resolvedCode,
            UniformValues = uniforms
        };

        var validationErrors = shader.Validate();
        if (validationErrors.Count > 0)
            throw new ArgumentException(string.Join("; ", validationErrors));

        project.AddCustomShader(shader);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            shader_id = shader.ShaderId,
            display_name = shader.DisplayName,
            target_kind = shader.TargetKind.ToString(),
            target_id = shader.TargetId,
            pass_mode = shader.PassMode.ToString(),
            uniform_count = shader.UniformValues.Count
        };
    }

    public object ConfigureAudioReactive(
        string projectPath,
        string targetKind,
        string? targetId = null,
        string? uniformName = null,
        bool enabled = true,
        string? mode = null,
        string? audioTrackId = null,
        float minOutput = 0f,
        float maxOutput = 1f,
        float threshold = 0.05f,
        float gain = 1f,
        float windowSeconds = 0.06f,
        float beatDecaySeconds = 0.18f,
        float curveExponent = 1f,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var binding = new AudioReactiveBinding
        {
            BindingId = $"ar_{Guid.NewGuid().ToString("N")[..6]}",
            AudioTrackId = audioTrackId?.Trim() ?? string.Empty,
            Mode = ParseAudioReactiveMode(mode),
            MinOutput = minOutput,
            MaxOutput = maxOutput,
            Threshold = Math.Clamp(threshold, 0f, 0.99f),
            Gain = Math.Clamp(gain, 0f, 20f),
            WindowSeconds = Math.Clamp(windowSeconds, 0.005f, 1f),
            BeatDecaySeconds = Math.Clamp(beatDecaySeconds, 0.01f, 5f),
            CurveExponent = Math.Clamp(curveExponent, 0.1f, 8f),
            Enabled = enabled
        };

        var normKind = targetKind.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        switch (normKind)
        {
            case "light":
            {
                var light = project.TryGetLight(targetId ?? string.Empty)
                    ?? throw new KeyNotFoundException($"SceneLight '{targetId}' was not found.");
                project.UpdateLight(light with { AudioReactive = binding });
                break;
            }
            case "post_fx_bloom":
            case "bloom":
            {
                var env = project.EnvironmentTrack;
                project.SetEnvironmentTrack(env with { PostFx = (env.PostFx ?? new EnvironmentPostFxSettings()) with { BloomAudioReactive = binding } });
                break;
            }
            case "post_fx_exposure":
            case "exposure":
            {
                var env = project.EnvironmentTrack;
                project.SetEnvironmentTrack(env with { PostFx = (env.PostFx ?? new EnvironmentPostFxSettings()) with { ExposureAudioReactive = binding } });
                break;
            }
            case "camera_shot_fov":
            case "camera_shot":
            {
                var shot = project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, targetId, StringComparison.Ordinal))
                    ?? throw new KeyNotFoundException($"CameraShot '{targetId}' was not found.");
                project.UpdateCameraShot(shot with { FovAudioReactive = binding });
                break;
            }
            case "camera_track_fov":
            case "camera_track":
            {
                var snap = project.ToSnapshot();
                project = SceneProject.FromSnapshot(snap with
                {
                    CameraTrack = snap.CameraTrack with { FovAudioReactive = binding }
                });
                break;
            }
            case "shader_uniform":
            case "custom_shader":
            {
                if (string.IsNullOrWhiteSpace(uniformName))
                    throw new ArgumentException("uniform_name is required when target_kind is shader_uniform.", nameof(uniformName));
                var shader = project.TryGetCustomShader(targetId ?? string.Empty)
                    ?? throw new KeyNotFoundException($"CustomShaderAttachment '{targetId}' was not found.");
                var nextMap = new Dictionary<string, AudioReactiveBinding>(shader.AudioReactiveUniforms, StringComparer.Ordinal)
                {
                    [uniformName.Trim()] = binding
                };
                project.UpdateCustomShader(shader with { AudioReactiveUniforms = nextMap });
                break;
            }
            default:
                throw new ArgumentException(
                    $"Unsupported target_kind '{targetKind}'. Expected: light, post_fx_bloom, post_fx_exposure, camera_shot_fov, camera_track_fov, or shader_uniform.",
                    nameof(targetKind));
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            target_kind = normKind,
            target_id = targetId,
            uniform_name = uniformName,
            binding = FormatAudioReactive(binding)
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

    private static FacialExpressionPreset ParseFacialExpression(string raw)
    {
        return raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "happy" => FacialExpressionPreset.Happy,
            "angry" => FacialExpressionPreset.Angry,
            "sad" => FacialExpressionPreset.Sad,
            "surprised" => FacialExpressionPreset.Surprised,
            "relaxed" => FacialExpressionPreset.Relaxed,
            "wink_left" => FacialExpressionPreset.WinkLeft,
            "wink_right" => FacialExpressionPreset.WinkRight,
            _ => FacialExpressionPreset.Neutral
        };
    }

    private static EyeLookAtTargetKind ParseEyeLookAtMode(string raw)
    {
        return raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "camera" => EyeLookAtTargetKind.Camera,
            "character" => EyeLookAtTargetKind.Character,
            "prop" => EyeLookAtTargetKind.Prop,
            "world_point" or "point" => EyeLookAtTargetKind.WorldPoint,
            _ => EyeLookAtTargetKind.None
        };
    }

    private static BuiltInLutPresetId ParseLutPreset(string raw)
    {
        return raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "teal_and_orange" => BuiltInLutPresetId.TealAndOrange,
            "kodak_warm_film" => BuiltInLutPresetId.KodakWarmFilm,
            "fuji_cool_anime" => BuiltInLutPresetId.FujiCoolAnime,
            "bleach_bypass" => BuiltInLutPresetId.BleachBypass,
            "vintage_sepia" => BuiltInLutPresetId.VintageSepia,
            "cyberpunk_neon" => BuiltInLutPresetId.CyberpunkNeon,
            "custom_cube_file" => BuiltInLutPresetId.CustomCubeFile,
            _ => BuiltInLutPresetId.None
        };
    }
}
