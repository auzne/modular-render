using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Mcp;

/// <summary>
/// High-level, pure-C# AI &amp; automation SDK over <c>ModularRender.Core</c> powering both the
/// <c>ModularRender.Mcp</c> Model Context Protocol server and its direct CLI subcommands.
/// </summary>
public sealed partial class ModularRenderToolkit
{
    public ModularRenderToolkit(ToolkitEnvironment environment)
    {
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    public ToolkitEnvironment Environment { get; }

    // --- 1. Pack, Preset, Shader & Ecosystem Inspection ---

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
                    affected_body_parts = a.AffectedBodyParts.ToString(),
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
            }).ToArray(),
            shader_templates = BuiltInCustomShaderTemplates.All.Select(t => new
            {
                template_id = t.TemplateId,
                display_name = t.DisplayName,
                default_pass_mode = t.DefaultPassMode.ToString(),
                is_environment_post_process = t.IsEnvironmentPostProcess
            }).ToArray(),
            particle_presets = Enum.GetNames<ParticleVfxPreset>(),
            liquid_surface_presets = Enum.GetNames<LiquidSurfacePreset>(),
            sph_liquid_presets = Enum.GetNames<SphLiquidPreset>(),
            expression_presets = Enum.GetNames<FacialExpressionPreset>(),
            audio_reactive_modes = Enum.GetNames<AudioReactiveMode>()
        };
    }

    public object ListShaderTemplates()
    {
        var templates = BuiltInCustomShaderTemplates.All.Select(t =>
        {
            var parsed = GdShaderUniformParser.Parse(t.ShaderCode);
            return new
            {
                template_id = t.TemplateId,
                display_name = t.DisplayName,
                shader_type = parsed.ShaderType,
                default_pass_mode = t.DefaultPassMode.ToString(),
                is_environment_post_process = t.IsEnvironmentPostProcess,
                uniforms = parsed.Uniforms
                    .Where(u => !u.IsEngineScreenTexture)
                    .Select(u => new
                    {
                        name = u.Name,
                        type = u.Type.ToString().ToLowerInvariant(),
                        hint = u.Hint,
                        range_min = u.RangeMin,
                        range_max = u.RangeMax,
                        range_step = u.RangeStep,
                        is_timeline_time = u.IsTimelineTime
                    })
                    .ToArray()
            };
        }).ToArray();

        return new
        {
            template_count = templates.Length,
            builtin_audio_globals = new[] { "u_audio_rms", "u_audio_peak", "u_audio_beat" },
            templates
        };
    }

    public object ListThemes()
    {
        var themesDir = AppPaths.GetUserThemesDirectory();
        var lib = new UserThemeLibrary(themesDir);
        var loaded = lib.LoadAll();

        return new
        {
            themes_directory = themesDir,
            theme_count = loaded.Themes.Count,
            warnings = loaded.Warnings,
            themes = loaded.Themes.Select(t => new
            {
                id = t.Id,
                name = t.Name,
                author = t.Author,
                description = t.Description,
                base_theme_id = t.BaseThemeId,
                is_built_in = t.IsBuiltIn,
                is_light = t.IsLight,
                is_high_contrast = t.IsHighContrast,
                source_file_path = t.SourceFilePath
            }).ToArray()
        };
    }

    public object ListInstalledPlugins()
    {
        var pluginsDir = AppPaths.GetUserPluginsDirectory();
        var trustFile = AppPaths.GetPluginTrustFilePath();
        var trustStore = new PluginTrustStore(trustFile);
        var catalog = new PluginCatalogManager(pluginsDir, trustStore);
        var discovered = catalog.DiscoverPlugins();

        return new
        {
            plugins_directory = pluginsDir,
            plugin_count = discovered.Count,
            plugins = discovered.Select(p => new
            {
                plugin_id = p.PluginId,
                name = p.Manifest?.Name ?? p.PluginId,
                version = p.Manifest?.Version,
                author = p.Manifest?.Author,
                description = p.Manifest?.Description,
                is_assembly_plugin = p.Manifest?.IsAssemblyPlugin ?? false,
                trust_state = p.TrustState.ToString(),
                can_load = p.CanLoad,
                has_high_risk_capabilities = p.HasHighRiskCapabilities,
                capabilities = p.Manifest?.Capabilities ?? [],
                sha256 = p.Fingerprint.BundleSha256Hex,
                validation_errors = p.ValidationErrors,
                warnings = p.Warnings,
                runtime_error = p.RuntimeError
            }).ToArray()
        };
    }

    public object ListMarketplaceState()
    {
        var feedsStore = new MarketplaceFeedStore(AppPaths.GetMarketplaceFeedsFilePath());
        var installedStore = new MarketplaceInstalledStore(AppPaths.GetMarketplaceInstalledFilePath());

        return new
        {
            feed_count = feedsStore.Feeds.Count,
            installed_count = installedStore.Entries.Count,
            feeds = feedsStore.Feeds.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                index_url = f.IndexUrl,
                enabled = f.Enabled,
                is_official = f.IsOfficial
            }).ToArray(),
            installed = installedStore.Entries.Select(e => new
            {
                id = e.Id,
                feed_id = e.FeedId,
                name = e.Name,
                category = e.Category.ToString(),
                version = e.InstalledVersion,
                sha256 = e.Sha256,
                local_path = e.LocalPath,
                installed_utc = e.InstalledUtc
            }).ToArray()
        };
    }

    // --- 2. Project Creation, Inspection, Settings & Removal ---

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

    public object UpdateProjectSettings(
        string projectPath,
        string? name = null,
        int? frameRate = null,
        float? durationOverrideSeconds = null,
        bool clearDurationOverride = false,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var nextName = string.IsNullOrWhiteSpace(name) ? project.Name : name.Trim();
        var nextFps = frameRate is int f ? Math.Clamp(f, 1, 240) : project.FrameRate;
        float? nextDur = clearDurationOverride ? null : (durationOverrideSeconds ?? project.DurationOverrideSeconds);

        project.SetProjectSettings(nextName, nextFps, nextDur);
        SaveProject(project, fullOut, ctx);

        return new
        {
            saved_path = fullOut,
            project_id = project.ProjectId,
            name = project.Name,
            frame_rate = project.FrameRate,
            duration_override_seconds = project.DurationOverrideSeconds
        };
    }

    public object InspectProject(string projectPath)
    {
        var fullPath = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullPath, ctx);
        var postFx = project.EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();

        return new
        {
            source_path = fullPath,
            project_id = project.ProjectId,
            name = project.Name,
            frame_rate = project.FrameRate,
            duration_override_seconds = project.DurationOverrideSeconds,
            lookbook = project.EnvironmentTrack.DefaultPreset.ToString(),
            custom_skybox = string.IsNullOrWhiteSpace(project.EnvironmentTrack.CustomSkyboxPath)
                ? null
                : new
                {
                    path = project.EnvironmentTrack.CustomSkyboxPath,
                    enabled = project.EnvironmentTrack.CustomSkyboxEnabled,
                    rotation_degrees = project.EnvironmentTrack.CustomSkyboxRotationDegrees,
                    energy = project.EnvironmentTrack.CustomSkyboxEnergy
                },
            post_fx = new
            {
                lut_preset = postFx.LutPreset.ToString(),
                lut_file_path = postFx.LutFilePath,
                lut_intensity = postFx.LutIntensity,
                exposure_override = postFx.ExposureOverride,
                bloom_intensity_override = postFx.BloomIntensityOverride,
                bloom_threshold = postFx.BloomThreshold,
                vignette_intensity = postFx.VignetteIntensity,
                vignette_softness = postFx.VignetteSoftness,
                dof_enabled_override = postFx.DofEnabledOverride,
                dof_blur_amount = postFx.DofBlurAmount,
                dof_focus_distance_override = postFx.DofFocusDistanceOverride,
                keyframe_count = postFx.Keyframes.Count,
                bloom_audio_reactive = FormatAudioReactive(postFx.BloomAudioReactive),
                exposure_audio_reactive = FormatAudioReactive(postFx.ExposureAudioReactive)
            },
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
                    weight_kg = c.GetEffectiveWeightKg(),
                    foot_locking = c.FootLocking is null
                        ? null
                        : new
                        {
                            enabled = c.FootLocking.Enabled,
                            ground_height = c.FootLocking.GroundHeight,
                            foot_sole_offset = c.FootLocking.FootSoleOffset,
                            lift_height_threshold = c.FootLocking.LiftHeightThreshold,
                            lock_speed_threshold = c.FootLocking.LockSpeedThreshold,
                            blend_seconds = c.FootLocking.BlendSeconds,
                            clamp_floor_penetration = c.FootLocking.ClampFloorPenetration
                        },
                    contact_physics_enabled = c.ContactPhysics?.Enabled ?? false,
                    soft_tissue_enabled = c.SoftTissue?.Enabled ?? false,
                    spring_bone_enabled = c.SecondaryMotion?.Enabled ?? false,
                    ragdoll_span_count = c.RagdollSpans.Count,
                    state_cue_count = c.StateCues.Count,
                    expression_cue_count = c.ExpressionCues.Count,
                    path_spline_count = c.PathSplines.Count,
                    default_expression = c.ExpressionSettings?.DefaultExpression.ToString(),
                    auto_blink_enabled = c.ExpressionSettings?.AutoBlinkEnabled ?? false,
                    timelines = c.EffectiveTimelines.Select(l => new
                    {
                        layer_id = l.LayerId,
                        name = l.Name,
                        graph_id = l.GraphId,
                        start_offset_seconds = l.StartOffsetSeconds,
                        loop_layer = l.LoopLayer,
                        muted = l.Muted
                    }).ToArray(),
                    node_count = graph?.Nodes.Count ?? 0,
                    entry_node_id = graph?.EntryNodeId,
                    nodes = graph?.Nodes.Values.Select(n => new
                    {
                        node_id = n.NodeId,
                        animation_id = n.AnimationId,
                        label = n.Label,
                        speed = n.Parameters.Speed,
                        loop_count = n.Parameters.LoopCount,
                        mirror = n.Parameters.Mirror,
                        travel_direction = n.Parameters.TravelDirection.ToString(),
                        prop_anchor_target = n.Parameters.PropAnchorTarget
                    }).ToArray() ?? [],
                    links = graph?.Links.Values.Select(l => new
                    {
                        link_id = l.LinkId,
                        from_node_id = l.FromNodeId,
                        to_node_id = l.ToNodeId
                    }).ToArray() ?? []
                };
            }).ToArray(),
            camera_track_fov_audio_reactive = FormatAudioReactive(project.CameraTrack.FovAudioReactive),
            camera_shots = project.CameraTrack.Shots.Select(s => new
            {
                shot_id = s.ShotId,
                label = s.Label,
                start_time = s.StartTime,
                duration_seconds = s.DurationSeconds,
                preset = s.Preset.ToString(),
                framing = s.Framing.ToString(),
                target_character_track_id = s.TargetCharacterTrackId,
                fov_degrees_override = s.FovDegreesOverride,
                depth_of_field_enabled = s.DepthOfFieldEnabled,
                has_dolly_path = s.DollyPath is not null,
                fov_audio_reactive = FormatAudioReactive(s.FovAudioReactive)
            }).ToArray(),
            props = project.Props.Select(p => new
            {
                prop_id = p.PropId,
                display_name = p.DisplayName,
                kind = p.Kind.ToString(),
                custom_asset_path = p.CustomAssetPath,
                position = new[] { p.Transform.Position.X, p.Transform.Position.Y, p.Transform.Position.Z },
                yaw_degrees = p.Transform.YawDegrees,
                scale = p.Transform.Scale,
                visible = p.Visible,
                path_spline_count = p.PathSplines.Count,
                anchors = p.Anchors.Select(a => a.AnchorId).ToArray()
            }).ToArray(),
            sceneries = project.Sceneries.Select(s => new
            {
                scenery_id = s.SceneryId,
                display_name = s.DisplayName,
                asset_path = s.AssetPath,
                visible = s.Visible,
                hide_reference_floor = s.HideReferenceFloor
            }).ToArray(),
            lights = project.Lights.Select(l => new
            {
                light_id = l.LightId,
                display_name = l.DisplayName,
                kind = l.Kind.ToString(),
                enabled = l.Enabled,
                energy = l.Energy,
                range = l.Range,
                position = new[] { l.Transform.Position.X, l.Transform.Position.Y, l.Transform.Position.Z },
                cue_count = l.Cues.Count,
                audio_reactive = FormatAudioReactive(l.AudioReactive)
            }).ToArray(),
            custom_shaders = project.CustomShaders.Select(s => new
            {
                shader_id = s.ShaderId,
                display_name = s.DisplayName,
                target_kind = s.TargetKind.ToString(),
                target_id = s.TargetId,
                target_mesh_part = s.TargetMeshPart,
                pass_mode = s.PassMode.ToString(),
                enabled = s.Enabled,
                shader_file_path = s.ShaderFilePath,
                uniform_override_count = s.UniformValues.Count,
                audio_reactive_uniforms = s.AudioReactiveUniforms.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray()
            }).ToArray(),
            audio_tracks = project.AudioTracks.Select(a => new
            {
                track_id = a.TrackId,
                name = a.Name,
                role = a.Role.ToString(),
                volume = a.Volume,
                muted = a.Muted,
                clip_count = a.Clips.Count,
                clips = a.Clips.Select(cl => new
                {
                    clip_id = cl.ClipId,
                    label = cl.Label,
                    asset_path = cl.AssetPath,
                    start_time = cl.StartTime,
                    duration_seconds = cl.DurationSeconds,
                    target_character_track_id = cl.TargetCharacterTrackId,
                    lip_sync_mode = cl.LipSyncMode.ToString()
                }).ToArray()
            }).ToArray(),
            sync_groups = project.SyncGroups.Select(sg => new
            {
                sync_id = sg.SyncId,
                label = sg.Label,
                animation_id = sg.AnimationId,
                start_time = sg.StartTime,
                duration_seconds = sg.DurationSeconds,
                leader_character_track_id = sg.LeaderCharacterTrackId,
                follower_character_track_id = sg.FollowerCharacterTrackId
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

    public object RemoveSceneObject(
        string projectPath,
        string objectKind,
        string objectId,
        string? savePath = null)
    {
        if (string.IsNullOrWhiteSpace(objectKind))
            throw new ArgumentException("object_kind is required.", nameof(objectKind));
        if (string.IsNullOrWhiteSpace(objectId))
            throw new ArgumentException("object_id is required.", nameof(objectId));

        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var normKind = objectKind.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        var id = objectId.Trim();

        switch (normKind)
        {
            case "character":
                project.RemoveCharacterTrack(id);
                break;
            case "prop":
                project.RemoveProp(id);
                break;
            case "scenery":
                project.RemoveScenery(id);
                break;
            case "light":
                project.RemoveLight(id);
                break;
            case "camera_shot":
            case "shot":
                project.RemoveCameraShot(id);
                break;
            case "custom_shader":
            case "shader":
                project.RemoveCustomShader(id);
                break;
            case "audio_track":
            case "audio":
                project.RemoveAudioTrack(id);
                break;
            case "marker":
            case "timeline_marker":
                project.RemoveTimelineMarker(id);
                break;
            case "environment_cue":
                project.RemoveEnvironmentCue(id);
                break;
            case "post_fx_keyframe":
                project.RemovePostFxKeyframe(id);
                break;
            default:
                throw new ArgumentException(
                    $"Unsupported object_kind '{objectKind}'. Expected: character, prop, scenery, light, camera_shot, custom_shader, audio_track, marker, environment_cue, or post_fx_keyframe.",
                    nameof(objectKind));
        }

        SaveProject(project, fullOut, ctx);
        return new
        {
            saved_path = fullOut,
            removed_kind = normKind,
            removed_id = id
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
                exposure = sample.Environment.Exposure,
                bloom_intensity = sample.Environment.GlowIntensity,
                active_camera_shot_id = sample.Camera.ActiveShotId,
                camera_fov_degrees = sample.Camera.FovDegrees,
                audio_levels = new
                {
                    rms = sample.AudioLevels.Rms,
                    peak = sample.AudioLevels.Peak,
                    beat_pulse = sample.AudioLevels.BeatPulse
                },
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

    // --- Shared Helpers ---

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

    private static object? FormatAudioReactive(AudioReactiveBinding? binding)
    {
        if (binding is null)
            return null;

        return new
        {
            enabled = binding.Enabled,
            mode = binding.Mode.ToString(),
            audio_track_id = binding.AudioTrackId,
            min_output = binding.MinOutput,
            max_output = binding.MaxOutput,
            threshold = binding.Threshold,
            gain = binding.Gain,
            window_seconds = binding.WindowSeconds,
            beat_decay_seconds = binding.BeatDecaySeconds,
            curve_exponent = binding.CurveExponent
        };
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

    private static FramingRuleOfThirds ParseFraming(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return FramingRuleOfThirds.Center;

        return raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "left" or "left_third" or "leftthird" => FramingRuleOfThirds.LeftThird,
            "right" or "right_third" or "rightthird" => FramingRuleOfThirds.RightThird,
            _ => FramingRuleOfThirds.Center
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
            "custom" or "custom_mesh" => ScenePropKind.CustomMesh,
            "liquid_surface" or "water" => ScenePropKind.LiquidSurface,
            "liquid_cache" => ScenePropKind.LiquidCache,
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

    private static AudioReactiveMode ParseAudioReactiveMode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return AudioReactiveMode.RmsEnvelope;

        return raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal) switch
        {
            "peak" or "peak_amplitude" or "peakamplitude" => AudioReactiveMode.PeakAmplitude,
            "beat" or "beat_pulse" or "beatpulse" => AudioReactiveMode.BeatPulse,
            _ => AudioReactiveMode.RmsEnvelope
        };
    }

    private static bool TryParseHexColor(string? hex, out SceneColor color)
    {
        color = new SceneColor(1f, 1f, 1f, 1f);
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        var s = hex.Trim();
        if (s.StartsWith('#'))
            s = s[1..];
        if (s.Length is not (6 or 8))
            return false;

        if (!byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        byte a = 255;
        if (s.Length == 8 && !byte.TryParse(s[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
            return false;

        color = new SceneColor(r / 255f, g / 255f, b / 255f, a / 255f);
        return true;
    }
}
