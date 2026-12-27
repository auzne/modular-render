using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Mcp;

/// <summary>
/// Zero-dependency Model Context Protocol (MCP) JSON-RPC 2.0 server communicating over newline-delimited
/// <c>stdio</c>. Supports <c>initialize</c>, <c>ping</c>, <c>tools/list</c>, <c>tools/call</c>,
/// <c>resources/list</c>, <c>resources/read</c>, <c>prompts/list</c>, and <c>prompts/get</c>.
/// </summary>
public sealed partial class McpServer
{
    public const string ServerName = "modular-render-mcp";
    public const string DefaultProtocolVersion = "2025-03-26";

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly ModularRenderToolkit _toolkit;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _errorLog;
    private readonly string _serverVersion;

    public McpServer(
        ModularRenderToolkit toolkit,
        TextReader? input = null,
        TextWriter? output = null,
        TextWriter? errorLog = null)
    {
        _toolkit = toolkit ?? throw new ArgumentNullException(nameof(toolkit));
        _input = input ?? Console.In;
        _output = output ?? Console.Out;
        _errorLog = errorLog ?? Console.Error;
        _serverVersion = ResolveAssemblyVersion();
    }

    public int Run()
    {
        while (true)
        {
            var line = _input.ReadLine();
            if (line is null)
                break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            var response = ProcessRequestLine(line);
            if (response is not null)
            {
                _output.WriteLine(response);
                _output.Flush();
            }
        }

        return 0;
    }

    public string? ProcessRequestLine(string jsonLine)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonLine);
        }
        catch (Exception ex)
        {
            return BuildErrorResponse(null, -32700, $"Parse error: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return BuildErrorResponse(null, -32600, "Invalid Request: expected JSON object.");

            var hasId = root.TryGetProperty("id", out var idElem);
            var idNode = hasId ? JsonNode.Parse(idElem.GetRawText()) : null;

            if (!root.TryGetProperty("method", out var methodElem) || methodElem.ValueKind != JsonValueKind.String)
                return hasId ? BuildErrorResponse(idNode, -32600, "Invalid Request: missing 'method'.") : null;

            var method = methodElem.GetString() ?? string.Empty;
            var hasParams = root.TryGetProperty("params", out var paramsElem);

            if (!hasId)
            {
                if (!string.Equals(method, "notifications/initialized", StringComparison.Ordinal) &&
                    !string.Equals(method, "notifications/cancelled", StringComparison.Ordinal))
                {
                    _errorLog.WriteLine($"[modular-render-mcp] Ignored notification '{method}'.");
                }
                return null;
            }

            try
            {
                return method switch
                {
                    "initialize" => BuildSuccessResponse(idNode, HandleInitialize(hasParams ? paramsElem : default)),
                    "ping" => BuildSuccessResponse(idNode, new { }),
                    "tools/list" => BuildSuccessResponse(idNode, new { tools = BuildToolDefinitions() }),
                    "tools/call" => BuildSuccessResponse(idNode, HandleToolCall(hasParams ? paramsElem : default)),
                    "resources/list" => BuildSuccessResponse(idNode, new { resources = BuildResourceDefinitions() }),
                    "resources/read" => BuildSuccessResponse(idNode, HandleResourceRead(hasParams ? paramsElem : default)),
                    "prompts/list" => BuildSuccessResponse(idNode, new { prompts = BuildPromptDefinitions() }),
                    "prompts/get" => BuildSuccessResponse(idNode, HandlePromptGet(hasParams ? paramsElem : default)),
                    _ => BuildErrorResponse(idNode, -32601, $"Method not found: '{method}'.")
                };
            }
            catch (ArgumentException ex)
            {
                return BuildErrorResponse(idNode, -32602, ex.Message);
            }
            catch (Exception ex)
            {
                return BuildErrorResponse(idNode, -32603, ex.Message);
            }
        }
    }

    private object HandleInitialize(JsonElement parameters)
    {
        var negotiatedVersion = DefaultProtocolVersion;
        if (parameters.ValueKind == JsonValueKind.Object &&
            parameters.TryGetProperty("protocolVersion", out var clientVer) &&
            clientVer.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(clientVer.GetString()))
        {
            negotiatedVersion = clientVer.GetString()!;
        }

        return new
        {
            protocolVersion = negotiatedVersion,
            capabilities = new
            {
                tools = new { listChanged = false },
                resources = new { subscribe = false, listChanged = false },
                prompts = new { listChanged = false }
            },
            serverInfo = new
            {
                name = ServerName,
                version = _serverVersion
            },
            instructions = "Modular Render MCP Server: inspect packs/shaders/themes/plugins/marketplace, author and edit .mrender scenes (animations, Foot-Locking IK, physics, ragdoll, expressions, splines, audio-reactive lighting/Post-FX/FOV/shaders, Smart Storyboard), run Project Doctor & relinking, analyze WAV beats, verify renders with compare_images, and invoke headless --render, --render-batch, or --export-3d."
        };
    }

    private object HandleToolCall(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty("name", out var nameElem) ||
            nameElem.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("tools/call requires a string 'name' parameter.");
        }

        var toolName = nameElem.GetString()!;
        var args = parameters.TryGetProperty("arguments", out var argsElem) && argsElem.ValueKind == JsonValueKind.Object
            ? argsElem
            : default;

        try
        {
            var payload = DispatchTool(toolName, args);
            var text = JsonSerializer.Serialize(payload, PrettyJsonOptions);
            return new
            {
                content = new object[]
                {
                    new { type = "text", text }
                },
                isError = false
            };
        }
        catch (Exception ex)
        {
            var errPayload = JsonSerializer.Serialize(new { error = ex.Message, tool = toolName }, PrettyJsonOptions);
            return new
            {
                content = new object[]
                {
                    new { type = "text", text = errPayload }
                },
                isError = true
            };
        }
    }

    private object DispatchTool(string name, JsonElement args)
    {
        return name switch
        {
            "list_packs" => _toolkit.ListPacks(
                GetOptString(args, "pack_id"),
                GetOptString(args, "tag"),
                GetOptString(args, "stance")),

            "find_animation_path" => _toolkit.FindAnimationPath(
                GetReqString(args, "from_animation_id"),
                GetReqString(args, "to_animation_id"),
                GetOptString(args, "mode"),
                GetOptInt(args, "max_hops") ?? 3,
                GetOptInt(args, "seed") ?? 0),

            "list_lookbooks_and_prefabs" => _toolkit.ListLookbooksAndPrefabs(),
            "list_shader_templates" => _toolkit.ListShaderTemplates(),
            "list_themes" => _toolkit.ListThemes(),
            "list_installed_plugins" => _toolkit.ListInstalledPlugins(),
            "list_marketplace_state" => _toolkit.ListMarketplaceState(),

            "create_project" => _toolkit.CreateProject(
                GetReqString(args, "output_path"),
                GetOptString(args, "name") ?? "Untitled AI Scene",
                GetOptInt(args, "frame_rate") ?? 30,
                GetOptString(args, "lookbook"),
                GetOptBool(args, "self_contained") ?? false),

            "update_project_settings" => _toolkit.UpdateProjectSettings(
                GetReqString(args, "project_path"),
                GetOptString(args, "name"),
                GetOptInt(args, "frame_rate"),
                GetOptFloat(args, "duration_override_seconds"),
                GetOptBool(args, "clear_duration_override") ?? false,
                GetOptString(args, "save_path")),

            "inspect_project" => _toolkit.InspectProject(
                GetReqString(args, "project_path")),

            "inspect_project_files" => _toolkit.InspectProjectFiles(
                GetReqString(args, "project_path")),

            "check_project_health" => _toolkit.CheckProjectHealth(
                GetReqString(args, "project_path")),

            "relink_project_asset" => _toolkit.RelinkProjectAsset(
                GetReqString(args, "project_path"),
                GetReqString(args, "broken_path"),
                GetReqString(args, "replacement_path"),
                GetOptString(args, "save_path")),

            "remove_scene_object" => _toolkit.RemoveSceneObject(
                GetReqString(args, "project_path"),
                GetReqString(args, "object_kind"),
                GetReqString(args, "object_id"),
                GetOptString(args, "save_path")),

            "auto_direct_cameras" => _toolkit.AutoDirectCameras(
                GetReqString(args, "project_path"),
                GetOptBool(args, "replace_existing") ?? false,
                GetOptFloat(args, "min_shot_seconds") ?? 1.5f,
                GetOptFloat(args, "max_shot_seconds") ?? 4.5f,
                GetOptString(args, "save_path")),

            "add_character" => _toolkit.AddCharacter(
                GetReqString(args, "project_path"),
                GetReqString(args, "display_name"),
                GetOptString(args, "character_id"),
                GetOptString(args, "track_id"),
                GetOptFloat(args, "x") ?? 0f,
                GetOptFloat(args, "y") ?? 0f,
                GetOptFloat(args, "z") ?? 0f,
                GetOptFloat(args, "yaw_degrees") ?? 0f,
                GetOptFloat(args, "scale") ?? 1f,
                GetOptString(args, "save_path"),
                GetOptString(args, "custom_asset_path"),
                GetOptBool(args, "foot_locking_enabled"),
                GetOptFloat(args, "ground_height") ?? 0f,
                GetOptFloat(args, "weight_kg")),

            "add_character_layer" => _toolkit.AddCharacterLayer(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetReqString(args, "name"),
                GetOptFloat(args, "start_offset_seconds") ?? 0f,
                GetOptBool(args, "loop_layer") ?? false,
                GetOptBool(args, "muted") ?? false,
                GetOptInt(args, "insert_index"),
                GetOptString(args, "save_path")),

            "add_animation_sequence" => _toolkit.AddAnimationSequence(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetReqStringList(args, "animation_ids"),
                GetOptBool(args, "auto_bridge") ?? true,
                GetOptFloat(args, "speed") ?? 1f,
                GetOptInt(args, "loop_count"),
                GetOptString(args, "travel_direction"),
                GetOptString(args, "save_path"),
                GetOptString(args, "layer_id"),
                GetOptBool(args, "mirror") ?? false,
                GetOptFloat(args, "blend_seconds"),
                GetOptString(args, "prop_anchor_target")),

            "configure_character_foot_locking" => _toolkit.ConfigureCharacterFootLocking(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetOptBool(args, "enabled") ?? true,
                GetOptFloat(args, "ground_height"),
                GetOptFloat(args, "foot_sole_offset"),
                GetOptFloat(args, "lift_height_threshold"),
                GetOptFloat(args, "lock_speed_threshold"),
                GetOptFloat(args, "blend_seconds"),
                GetOptBool(args, "clamp_floor_penetration"),
                GetOptString(args, "save_path")),

            "configure_character_physics" => _toolkit.ConfigureCharacterPhysics(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetOptBool(args, "spring_bone_enabled"),
                GetOptBool(args, "contact_physics_enabled"),
                GetOptString(args, "contact_reaction_mode"),
                GetOptFloat(args, "mass_kg"),
                GetOptFloat(args, "impact_multiplier"),
                GetOptBool(args, "soft_tissue_enabled"),
                GetOptString(args, "soft_tissue_preset"),
                GetOptString(args, "soft_tissue_fallback_mode"),
                GetOptString(args, "save_path")),

            "add_ragdoll_span" => _toolkit.AddRagdollSpan(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "duration_seconds") ?? 3f,
                GetOptBool(args, "hold_until_end") ?? false,
                GetOptFloat(args, "blend_out_seconds") ?? 0.35f,
                GetOptFloat(args, "muscle_stiffness") ?? 0f,
                GetOptFloat(args, "impulse_x") ?? 0f,
                GetOptFloat(args, "impulse_y") ?? 0f,
                GetOptFloat(args, "impulse_z") ?? 0f,
                GetOptString(args, "impulse_target"),
                GetOptString(args, "label"),
                GetOptString(args, "save_path")),

            "add_expression_cue" => _toolkit.AddExpressionCue(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetOptFloat(args, "start_time"),
                GetOptString(args, "expression"),
                GetOptFloat(args, "intensity") ?? 1f,
                GetOptFloat(args, "transition_seconds") ?? 0.25f,
                GetOptBool(args, "auto_blink_enabled"),
                GetOptFloat(args, "blink_override"),
                GetOptString(args, "look_at_mode"),
                GetOptString(args, "look_at_target_id"),
                GetOptFloat(args, "look_at_x"),
                GetOptFloat(args, "look_at_y"),
                GetOptFloat(args, "look_at_z"),
                GetOptString(args, "label"),
                GetOptString(args, "save_path")),

            "add_character_state_cue" => _toolkit.AddCharacterStateCue(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptStringList(args, "show_mesh_parts"),
                GetOptStringList(args, "hide_mesh_parts"),
                GetOptBool(args, "physics_enabled"),
                GetOptStringList(args, "enable_physics_chains"),
                GetOptStringList(args, "disable_physics_chains"),
                GetOptString(args, "label"),
                GetOptString(args, "save_path")),

            "add_path_spline" => _toolkit.AddPathSpline(
                GetReqString(args, "project_path"),
                GetReqString(args, "owner_kind"),
                GetReqString(args, "owner_id"),
                GetReqWaypointList(args, "waypoints"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "duration_seconds") ?? 4f,
                GetOptString(args, "curve_kind"),
                GetOptString(args, "easing"),
                GetOptString(args, "loop_mode"),
                GetOptBool(args, "orient_to_path") ?? true,
                GetOptBool(args, "closed_loop") ?? false,
                GetOptString(args, "label"),
                GetOptString(args, "save_path")),

            "add_camera_shot" => _toolkit.AddCameraShot(
                GetReqString(args, "project_path"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "duration_seconds") ?? 3f,
                GetOptString(args, "preset"),
                GetOptString(args, "target_character_track_id"),
                GetOptString(args, "label"),
                GetOptFloat(args, "fov_degrees"),
                GetOptString(args, "save_path"),
                GetOptString(args, "framing"),
                GetOptBool(args, "depth_of_field") ?? false,
                GetOptFloat(args, "distance_override"),
                GetOptFloat(args, "orbit_speed_degrees_per_second")),

            "add_prop" => _toolkit.AddProp(
                GetReqString(args, "project_path"),
                GetOptString(args, "display_name"),
                GetOptString(args, "kind"),
                GetOptFloat(args, "x") ?? 0f,
                GetOptFloat(args, "y") ?? 0f,
                GetOptFloat(args, "z") ?? 0f,
                GetOptFloat(args, "yaw_degrees") ?? 0f,
                GetOptFloat(args, "scale") ?? 1f,
                GetOptString(args, "save_path"),
                GetOptString(args, "custom_asset_path"),
                GetOptString(args, "particle_preset"),
                GetOptString(args, "liquid_preset")),

            "add_scenery" => _toolkit.AddScenery(
                GetReqString(args, "project_path"),
                GetReqString(args, "asset_path"),
                GetOptString(args, "display_name"),
                GetOptFloat(args, "x") ?? 0f,
                GetOptFloat(args, "y") ?? 0f,
                GetOptFloat(args, "z") ?? 0f,
                GetOptFloat(args, "yaw_degrees") ?? 0f,
                GetOptFloat(args, "scale") ?? 1f,
                GetOptBool(args, "hide_reference_floor") ?? true,
                GetOptString(args, "save_path")),

            "add_light" => _toolkit.AddLight(
                GetReqString(args, "project_path"),
                GetOptString(args, "display_name"),
                GetOptString(args, "kind"),
                GetOptFloat(args, "x") ?? 1.8f,
                GetOptFloat(args, "y") ?? 2.4f,
                GetOptFloat(args, "z") ?? 1.8f,
                GetOptFloat(args, "energy"),
                GetOptString(args, "save_path"),
                GetOptString(args, "color_hex"),
                GetOptFloat(args, "range"),
                GetOptBool(args, "cast_shadows"),
                GetOptFloat(args, "spot_angle_degrees"),
                GetOptFloat(args, "area_width"),
                GetOptFloat(args, "area_height")),

            "add_light_cue" => _toolkit.AddLightCue(
                GetReqString(args, "project_path"),
                GetReqString(args, "light_id"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "transition_seconds") ?? 0.35f,
                GetOptBool(args, "enabled"),
                GetOptFloat(args, "energy"),
                GetOptString(args, "color_hex"),
                GetOptFloat(args, "range"),
                GetOptFloat(args, "spot_angle_degrees"),
                GetOptString(args, "label"),
                GetOptString(args, "save_path")),

            "add_audio_track" => _toolkit.AddAudioTrack(
                GetReqString(args, "project_path"),
                GetReqString(args, "name"),
                GetOptString(args, "role"),
                GetOptString(args, "audio_file_path"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "duration_seconds"),
                GetOptFloat(args, "volume") ?? 1f,
                GetOptString(args, "target_character_track_id"),
                GetOptString(args, "lip_sync_mode"),
                GetOptString(args, "lip_sync_data_path"),
                GetOptString(args, "track_id"),
                GetOptString(args, "save_path")),

            "set_lookbook" => _toolkit.SetLookbook(
                GetReqString(args, "project_path"),
                GetReqString(args, "preset"),
                GetOptFloat(args, "add_cue_at_time"),
                GetOptFloat(args, "transition_seconds") ?? 0.5f,
                GetOptString(args, "save_path")),

            "configure_post_fx" => _toolkit.ConfigurePostFx(
                GetReqString(args, "project_path"),
                GetOptString(args, "lut_preset"),
                GetOptString(args, "lut_file_path"),
                GetOptFloat(args, "lut_intensity"),
                GetOptFloat(args, "exposure"),
                GetOptFloat(args, "bloom_intensity"),
                GetOptFloat(args, "bloom_threshold"),
                GetOptFloat(args, "vignette_intensity"),
                GetOptFloat(args, "vignette_softness"),
                GetOptBool(args, "dof_enabled"),
                GetOptFloat(args, "dof_blur_amount"),
                GetOptFloat(args, "dof_focus_distance"),
                GetOptString(args, "custom_skybox_path"),
                GetOptFloat(args, "custom_skybox_rotation_degrees"),
                GetOptFloat(args, "custom_skybox_energy"),
                GetOptFloat(args, "add_keyframe_at_time"),
                GetOptString(args, "keyframe_label"),
                GetOptString(args, "save_path")),

            "add_custom_shader" => _toolkit.AddCustomShader(
                GetReqString(args, "project_path"),
                GetReqString(args, "target_kind"),
                GetOptString(args, "target_id"),
                GetOptString(args, "template_id"),
                GetOptString(args, "shader_file_path"),
                GetOptString(args, "inline_shader_code"),
                GetOptString(args, "pass_mode"),
                GetOptString(args, "display_name"),
                GetOptString(args, "target_mesh_part"),
                GetOptFloatMap(args, "float_uniforms"),
                GetOptStringMap(args, "color_uniforms"),
                GetOptString(args, "save_path")),

            "configure_audio_reactive" => _toolkit.ConfigureAudioReactive(
                GetReqString(args, "project_path"),
                GetReqString(args, "target_kind"),
                GetOptString(args, "target_id"),
                GetOptString(args, "uniform_name"),
                GetOptBool(args, "enabled") ?? true,
                GetOptString(args, "mode"),
                GetOptString(args, "audio_track_id"),
                GetOptFloat(args, "min_output") ?? 0f,
                GetOptFloat(args, "max_output") ?? 1f,
                GetOptFloat(args, "threshold") ?? 0.05f,
                GetOptFloat(args, "gain") ?? 1f,
                GetOptFloat(args, "window_seconds") ?? 0.06f,
                GetOptFloat(args, "beat_decay_seconds") ?? 0.18f,
                GetOptFloat(args, "curve_exponent") ?? 1f,
                GetOptString(args, "save_path")),

            "add_marker" => _toolkit.AddMarker(
                GetReqString(args, "project_path"),
                GetOptFloat(args, "time_seconds") ?? 0f,
                GetReqString(args, "label"),
                GetOptString(args, "notes"),
                GetOptString(args, "save_path")),

            "apply_prefab" => _toolkit.ApplyPrefab(
                GetReqString(args, "project_path"),
                GetReqString(args, "prefab_id"),
                GetOptString(args, "mode"),
                GetOptFloat(args, "playhead_seconds") ?? 0f,
                GetOptString(args, "save_path")),

            "compile_project" => _toolkit.CompileProject(
                GetReqString(args, "project_path"),
                GetOptFloat(args, "evaluate_at_seconds")),

            "analyze_audio_wav" => _toolkit.AnalyzeAudioWav(
                GetReqString(args, "wav_file_path"),
                GetOptFloat(args, "beat_sensitivity") ?? 0.5f,
                GetOptFloat(args, "min_beat_spacing_seconds") ?? 0.25f,
                GetOptInt(args, "max_beats") ?? 200),

            "compare_images" => _toolkit.CompareImages(
                GetReqString(args, "expected_png_path"),
                GetReqString(args, "actual_png_path"),
                GetOptDouble(args, "max_mae"),
                GetOptDouble(args, "min_psnr_db"),
                GetOptInt(args, "max_dhash"),
                GetOptDouble(args, "min_luma_stddev")),

            "create_batch_render_queue" => _toolkit.CreateBatchRenderQueue(
                GetReqString(args, "output_queue_path"),
                GetReqString(args, "mode"),
                GetReqString(args, "output_directory"),
                GetOptString(args, "project_path"),
                GetOptStringList(args, "project_paths"),
                GetOptString(args, "file_prefix"),
                GetOptString(args, "format"),
                GetOptInt(args, "width") ?? 1280,
                GetOptInt(args, "height") ?? 720,
                GetOptInt(args, "fps") ?? 30,
                GetOptString(args, "engine"),
                GetOptBool(args, "stop_on_error") ?? false),

            "render_scene" => _toolkit.InvokeRender(
                GetReqString(args, "project_path"),
                GetReqString(args, "output_path"),
                GetOptString(args, "format"),
                GetOptInt(args, "width"),
                GetOptInt(args, "height"),
                GetOptInt(args, "fps"),
                GetOptString(args, "engine"),
                GetOptString(args, "lookbook"),
                GetOptString(args, "encoder"),
                GetOptString(args, "cycles_preset"),
                GetOptInt(args, "samples"),
                GetOptFloat(args, "start_seconds"),
                GetOptFloat(args, "end_seconds"),
                GetOptBool(args, "dry_run") ?? false,
                GetOptInt(args, "timeout_seconds") ?? 600,
                GetOptString(args, "frame_range"),
                GetOptBool(args, "no_vsync") ?? false,
                GetOptInt(args, "crf"),
                GetOptString(args, "codec"),
                GetOptString(args, "cycles_device"),
                GetOptString(args, "denoiser"),
                GetOptString(args, "color_management"),
                GetOptBool(args, "transparent_bg") ?? false,
                GetOptBool(args, "motion_blur") ?? false,
                GetOptString(args, "save_blend_path")),

            "render_batch_queue" => _toolkit.InvokeBatchRender(
                GetReqString(args, "queue_file_path"),
                GetOptBool(args, "stop_on_error"),
                GetOptBool(args, "dry_run") ?? false,
                GetOptInt(args, "timeout_seconds") ?? 1800),

            "export_3d_scene" => _toolkit.InvokeExport3D(
                GetReqString(args, "project_path"),
                GetReqString(args, "output_path"),
                GetOptString(args, "format"),
                GetOptString(args, "preset"),
                GetOptString(args, "backend"),
                GetOptInt(args, "fps"),
                GetOptBool(args, "write_sidecar") ?? false,
                GetOptFloat(args, "start_seconds"),
                GetOptFloat(args, "end_seconds"),
                GetOptBool(args, "dry_run") ?? false,
                GetOptInt(args, "timeout_seconds") ?? 300,
                GetOptBool(args, "include_floor") ?? false,
                GetOptBool(args, "no_characters") ?? false,
                GetOptBool(args, "no_props") ?? false,
                GetOptBool(args, "no_scenery") ?? false,
                GetOptBool(args, "no_camera") ?? false,
                GetOptBool(args, "no_lights") ?? false,
                GetOptBool(args, "no_blendshapes") ?? false),

            _ => throw new KeyNotFoundException($"Unknown tool '{name}'.")
        };
    }

    private object HandleResourceRead(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty("uri", out var uriElem) ||
            uriElem.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("resources/read requires a string 'uri' parameter.");
        }

        var uri = uriElem.GetString()!;
        object data = uri switch
        {
            "mrender://packs" => _toolkit.ListPacks(),
            "mrender://lookbooks" => _toolkit.ListLookbooksAndPrefabs(),
            "mrender://shaders" => _toolkit.ListShaderTemplates(),
            "mrender://themes" => _toolkit.ListThemes(),
            "mrender://marketplace" => _toolkit.ListMarketplaceState(),
            "mrender://plugins" => _toolkit.ListInstalledPlugins(),
            "mrender://workspace/projects" => new
            {
                workspace_root = _toolkit.Environment.WorkspaceRootFull,
                projects = _toolkit.Environment.DiscoverWorkspaceProjects()
            },
            _ => throw new KeyNotFoundException($"Unknown resource URI '{uri}'.")
        };

        return new
        {
            contents = new object[]
            {
                new
                {
                    uri,
                    mimeType = "application/json",
                    text = JsonSerializer.Serialize(data, PrettyJsonOptions)
                }
            }
        };
    }

    private static object HandlePromptGet(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty("name", out var nameElem) ||
            nameElem.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("prompts/get requires a string 'name' parameter.");
        }

        var name = nameElem.GetString()!;
        var args = parameters.TryGetProperty("arguments", out var argsElem) && argsElem.ValueKind == JsonValueKind.Object
            ? argsElem
            : default;

        return name switch
        {
            "author-scene" => new
            {
                description = "Guided workflow to author a new Modular Render .mrender scene from scratch.",
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = $"Create a Modular Render scene at '{GetOptString(args, "output_path") ?? "scene.mrender"}'. " +
                                   "First call list_packs and list_lookbooks_and_prefabs to inspect available animations and presets, " +
                                   "then call create_project, add_character (with foot_locking_enabled: true), add_animation_sequence (with auto_bridge: true), " +
                                   "auto_direct_cameras (or add_camera_shot), and compile_project to verify zero errors."
                        }
                    }
                }
            },
            "music-video-scene" => new
            {
                description = "Guided workflow to author a beat-synced, audio-reactive scene from a WAV music track.",
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = $"Analyze '{GetOptString(args, "wav_file_path") ?? "music.wav"}' using analyze_audio_wav to extract beat timestamps. " +
                                   $"Create or open '{GetOptString(args, "output_path") ?? "music_video.mrender"}', attach the track via add_audio_track, " +
                                   "drop timeline markers on key beats via add_marker, attach a studio light + custom shader (list_shader_templates), " +
                                   "bind beat_pulse modulation via configure_audio_reactive on lights, post_fx_bloom, camera_track_fov, and shader_uniform, " +
                                   "run auto_direct_cameras, and verify with compile_project."
                        }
                    }
                }
            },
            "fix-project-health" => new
            {
                description = "Run Project Doctor, inspect missing assets, and relink broken files.",
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = $"Run check_project_health and inspect_project_files on '{GetOptString(args, "project_path") ?? "scene.mrender"}'. " +
                                   "Report missing packs (quick_fix_kind: InstallMissingPack) and broken file paths (quick_fix_kind: RelinkFile), " +
                                   "and use relink_project_asset where replacement files exist in the workspace, then re-run check_project_health."
                        }
                    }
                }
            },
            "diagnose-scene" => new
            {
                description = "Inspect and diagnose compilation issues in an existing Modular Render scene.",
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = $"Inspect '{GetOptString(args, "project_path") ?? "scene.mrender"}' with inspect_project, check_project_health, and compile_project. " +
                                   "Summarize total duration, active animations, any BodyPartConflict entries, and all Error/Warning diagnostics with suggested fixes."
                        }
                    }
                }
            },
            "render-scene" => new
            {
                description = "Validate a scene and invoke headless rendering or 3D export.",
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = $"Compile '{GetOptString(args, "project_path") ?? "scene.mrender"}' via compile_project first. " +
                                   "If valid, run render_scene with dry_run: true to inspect the exact command, then execute render_scene or export_3d_scene (and verify frames with compare_images if a golden reference exists)."
                        }
                    }
                }
            },
            _ => throw new KeyNotFoundException($"Unknown prompt '{name}'.")
        };
    }

    private static string BuildSuccessResponse(JsonNode? id, object result)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = JsonSerializer.SerializeToNode(result, WireJsonOptions)
        };
        return obj.ToJsonString(WireJsonOptions);
    }

    private static string BuildErrorResponse(JsonNode? id, int code, string message)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        return obj.ToJsonString(WireJsonOptions);
    }

    private static string GetReqString(JsonElement args, string key)
    {
        var val = GetOptString(args, key);
        if (string.IsNullOrWhiteSpace(val))
            throw new ArgumentException($"Missing required string argument '{key}'.");
        return val;
    }

    private static string? GetOptString(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop))
            return null;
        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }

    private static IReadOnlyList<string> GetReqStringList(JsonElement args, string key)
    {
        var list = GetOptStringList(args, key);
        if (list is null || list.Count == 0)
            throw new ArgumentException($"Missing required non-empty string array argument '{key}'.");
        return list;
    }

    private static IReadOnlyList<string>? GetOptStringList(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(key, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!);
        }
        return list;
    }

    private static IReadOnlyList<SceneVec3> GetReqWaypointList(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(key, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Missing required waypoint array argument '{key}'.");
        }

        var points = new List<SceneVec3>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 3)
            {
                var x = item[0].GetSingle();
                var y = item[1].GetSingle();
                var z = item[2].GetSingle();
                points.Add(new SceneVec3(x, y, z));
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var x = GetOptFloat(item, "x") ?? 0f;
                var y = GetOptFloat(item, "y") ?? 0f;
                var z = GetOptFloat(item, "z") ?? 0f;
                points.Add(new SceneVec3(x, y, z));
            }
        }

        if (points.Count < 2)
            throw new ArgumentException($"Array argument '{key}' must contain at least 2 3D waypoints ([x,y,z] or {{x,y,z}}).");
        return points;
    }

    private static IReadOnlyDictionary<string, float>? GetOptFloatMap(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(key, out var prop) ||
            prop.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var map = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var entry in prop.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetSingle(out var f))
                map[entry.Name] = f;
        }
        return map;
    }

    private static IReadOnlyDictionary<string, string>? GetOptStringMap(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(key, out var prop) ||
            prop.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in prop.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.Value.GetString()))
                map[entry.Name] = entry.Value.GetString()!;
        }
        return map;
    }

    private static int? GetOptInt(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var i))
            return i;
        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static float? GetOptFloat(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetSingle(out var f))
            return f;
        if (prop.ValueKind == JsonValueKind.String &&
            float.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static double? GetOptDouble(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d) && double.IsFinite(d))
            return d;
        if (prop.ValueKind == JsonValueKind.String &&
            double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            double.IsFinite(parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? GetOptBool(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop))
            return null;

        if (prop.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return prop.GetBoolean();
        if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out var b))
            return b;

        return null;
    }

    private static string ResolveAssemblyVersion()
    {
        var ver = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(ver))
        {
            var plusIdx = ver.IndexOf('+');
            return plusIdx > 0 ? ver[..plusIdx] : ver;
        }

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.15.1";
    }
}
