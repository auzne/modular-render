using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ModularRender.Mcp;

/// <summary>
/// Zero-dependency Model Context Protocol (MCP) JSON-RPC 2.0 server communicating over newline-delimited
/// <c>stdio</c>. Supports <c>initialize</c>, <c>ping</c>, <c>tools/list</c>, <c>tools/call</c>,
/// <c>resources/list</c>, <c>resources/read</c>, <c>prompts/list</c>, and <c>prompts/get</c>.
/// </summary>
public sealed class McpServer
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

            // Notifications (no "id") receive no response per JSON-RPC 2.0.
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
            instructions = "Modular Render MCP Server: inspect animation packs, author or edit .mrender scenes, run deterministic TimelineCompiler diagnostics, and invoke headless --render or --export-3d."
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

            "create_project" => _toolkit.CreateProject(
                GetReqString(args, "output_path"),
                GetOptString(args, "name") ?? "Untitled AI Scene",
                GetOptInt(args, "frame_rate") ?? 30,
                GetOptString(args, "lookbook"),
                GetOptBool(args, "self_contained") ?? false),

            "inspect_project" => _toolkit.InspectProject(
                GetReqString(args, "project_path")),

            "check_project_health" => _toolkit.CheckProjectHealth(
                GetReqString(args, "project_path")),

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
                GetOptString(args, "save_path")),

            "add_animation_sequence" => _toolkit.AddAnimationSequence(
                GetReqString(args, "project_path"),
                GetReqString(args, "track_id"),
                GetReqStringList(args, "animation_ids"),
                GetOptBool(args, "auto_bridge") ?? true,
                GetOptFloat(args, "speed") ?? 1f,
                GetOptInt(args, "loop_count"),
                GetOptString(args, "travel_direction"),
                GetOptString(args, "save_path")),

            "add_camera_shot" => _toolkit.AddCameraShot(
                GetReqString(args, "project_path"),
                GetOptFloat(args, "start_time") ?? 0f,
                GetOptFloat(args, "duration_seconds") ?? 3f,
                GetOptString(args, "preset"),
                GetOptString(args, "target_character_track_id"),
                GetOptString(args, "label"),
                GetOptFloat(args, "fov_degrees"),
                GetOptString(args, "save_path")),

            "add_prop" => _toolkit.AddProp(
                GetReqString(args, "project_path"),
                GetOptString(args, "display_name"),
                GetOptString(args, "kind"),
                GetOptFloat(args, "x") ?? 0f,
                GetOptFloat(args, "y") ?? 0f,
                GetOptFloat(args, "z") ?? 0f,
                GetOptFloat(args, "yaw_degrees") ?? 0f,
                GetOptFloat(args, "scale") ?? 1f,
                GetOptString(args, "save_path")),

            "add_light" => _toolkit.AddLight(
                GetReqString(args, "project_path"),
                GetOptString(args, "display_name"),
                GetOptString(args, "kind"),
                GetOptFloat(args, "x") ?? 1.8f,
                GetOptFloat(args, "y") ?? 2.4f,
                GetOptFloat(args, "z") ?? 1.8f,
                GetOptFloat(args, "energy"),
                GetOptString(args, "save_path")),

            "set_lookbook" => _toolkit.SetLookbook(
                GetReqString(args, "project_path"),
                GetReqString(args, "preset"),
                GetOptFloat(args, "add_cue_at_time"),
                GetOptFloat(args, "transition_seconds") ?? 0.5f,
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
                GetOptInt(args, "timeout_seconds") ?? 600),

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
                GetOptInt(args, "timeout_seconds") ?? 300),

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
                                   "then call create_project, add_character, add_animation_sequence (with auto_bridge: true), " +
                                   "add_camera_shot, and compile_project to verify zero errors."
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
                            text = $"Inspect '{GetOptString(args, "project_path") ?? "scene.mrender"}' with inspect_project and compile_project. " +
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
                                   "If valid, run render_scene with dry_run: true to inspect the exact command, then execute render_scene or export_3d_scene."
                        }
                    }
                }
            },
            _ => throw new KeyNotFoundException($"Unknown prompt '{name}'.")
        };
    }

    private static object[] BuildResourceDefinitions() =>
    [
        new
        {
            uri = "mrender://packs",
            name = "Loaded Animation Packs",
            description = "JSON catalog of all loaded built-in and user modular animation packs, characters, stances, and tags.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://lookbooks",
            name = "Lookbooks, Film LUTs & Scene Prefabs",
            description = "Built-in Lookbook lighting/shading presets, color grading LUTs, and reusable Scene Prefabs.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://workspace/projects",
            name = "Workspace .mrender Projects",
            description = "List of .mrender project archives discovered inside the configured workspace root.",
            mimeType = "application/json"
        }
    ];

    private static object[] BuildPromptDefinitions() =>
    [
        new
        {
            name = "author-scene",
            description = "Step-by-step instructions to create, animate, light, and compile a new .mrender scene.",
            arguments = new object[]
            {
                new { name = "output_path", description = "Target .mrender path inside the workspace.", required = false }
            }
        },
        new
        {
            name = "diagnose-scene",
            description = "Inspect and compile a .mrender scene to analyze duration, graph transitions, and diagnostics.",
            arguments = new object[]
            {
                new { name = "project_path", description = "Path to the .mrender or .json project.", required = true }
            }
        },
        new
        {
            name = "render-scene",
            description = "Compile-check a scene and invoke headless video render or 3D export.",
            arguments = new object[]
            {
                new { name = "project_path", description = "Path to the .mrender project.", required = true }
            }
        }
    ];

    public static object[] BuildToolDefinitions() =>
    [
        Tool("list_packs", "Inspect loaded animation packs, characters, modular animations, stances, and tags.",
            new Dictionary<string, object>
            {
                ["pack_id"] = Prop("string", "Optional substring filter on pack_id."),
                ["tag"] = Prop("string", "Optional animation tag filter."),
                ["stance"] = Prop("string", "Optional entry or exit stance filter (e.g. standing, sitting).")
            }),
        Tool("find_animation_path", "Find a compatible transition path between two modular animations using AutoConnector.",
            new Dictionary<string, object>
            {
                ["from_animation_id"] = Prop("string", "Source animation ID."),
                ["to_animation_id"] = Prop("string", "Target animation ID."),
                ["mode"] = Prop("string", "shortest_path (default) or random_bridge."),
                ["max_hops"] = Prop("integer", "Maximum intermediate bridge animations (0..8, default 3)."),
                ["seed"] = Prop("integer", "Deterministic RNG seed for random_bridge mode.")
            },
            ["from_animation_id", "to_animation_id"]),
        Tool("list_lookbooks_and_prefabs", "List built-in Lookbook presets, Film LUTs, and reusable Scene Prefabs.",
            new Dictionary<string, object>()),
        Tool("create_project", "Create a new Modular Render .mrender archive (or standalone .json project).",
            new Dictionary<string, object>
            {
                ["output_path"] = Prop("string", "Destination file path (.mrender or .json)."),
                ["name"] = Prop("string", "Scene title."),
                ["frame_rate"] = Prop("integer", "Frames per second (1..240, default 30)."),
                ["lookbook"] = Prop("string", "Optional Lookbook preset (soft_studio_pbr, golden_hour_rim, high_contrast_noir, anime_cel, clay)."),
                ["self_contained"] = Prop("boolean", "Bundle all packs into the .mrender archive.")
            },
            ["output_path"]),
        Tool("inspect_project", "Read and summarize an existing .mrender or .json scene (characters, graphs, shots, props, lights, markers).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to the .mrender or .json project.")
            },
            ["project_path"]),
        Tool("check_project_health", "Run Project Doctor diagnostics on a .mrender or .json project to detect missing packs, broken asset/skybox/LUT paths, compile errors, and scene issues.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to the .mrender or .json project.")
            },
            ["project_path"]),
        Tool("auto_direct_cameras", "Generate a deterministic multi-shot Smart Storyboard camera track from character animations, dialogue clips, and timeline beat markers.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["replace_existing"] = Prop("boolean", "Replace existing camera shots if true (default false)."),
                ["min_shot_seconds"] = Prop("number", "Minimum shot duration in seconds (default 1.5)."),
                ["max_shot_seconds"] = Prop("number", "Maximum shot duration in seconds (default 4.5)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_character", "Add a humanoid character track and SceneFlowGraph to a project.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Character display name."),
                ["character_id"] = Prop("string", "Optional pack-qualified character ID (from list_packs)."),
                ["track_id"] = Prop("string", "Optional explicit track_id."),
                ["x"] = Prop("number", "World X position in meters."),
                ["y"] = Prop("number", "World Y position in meters."),
                ["z"] = Prop("number", "World Z position in meters."),
                ["yaw_degrees"] = Prop("number", "Initial facing yaw in degrees."),
                ["scale"] = Prop("number", "Uniform character scale (default 1.0)."),
                ["save_path"] = Prop("string", "Optional alternate output path (defaults to overwriting project_path).")
            },
            ["project_path", "display_name"]),
        Tool("add_animation_sequence", "Append modular animations to a character's SceneFlowGraph with optional automatic stance bridging.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["animation_ids"] = new { type = "array", items = new { type = "string" }, description = "Ordered list of animation IDs to append." },
                ["auto_bridge"] = Prop("boolean", "Automatically insert AutoConnector bridge clips when stances differ (default true)."),
                ["speed"] = Prop("number", "Playback speed multiplier (0.1..5.0, default 1.0)."),
                ["loop_count"] = Prop("integer", "Optional loop count override."),
                ["travel_direction"] = Prop("string", "Optional locomotion direction (forward, up_slope, down_slope, straight_up, straight_down, backward)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id", "animation_ids"]),
        Tool("add_camera_shot", "Add a Director Assist or manual CameraShot to a project's camera track.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["start_time"] = Prop("number", "Shot start time in seconds."),
                ["duration_seconds"] = Prop("number", "Shot duration in seconds."),
                ["preset"] = Prop("string", "Director preset (establishing_wide, medium_tracking, over_the_shoulder, close_up_portrait, hero_orbit, manual_keyframes)."),
                ["target_character_track_id"] = Prop("string", "Optional character track_id to frame."),
                ["label"] = Prop("string", "Optional shot label."),
                ["fov_degrees"] = Prop("number", "Optional vertical FOV override in degrees."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_prop", "Add a built-in studio prop (chair, table, couch, bed, cushion, liquid_surface, particle_emitter, sph_liquid_volume).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Optional prop name."),
                ["kind"] = Prop("string", "Prop preset kind (default chair)."),
                ["x"] = Prop("number", "World X position."),
                ["y"] = Prop("number", "World Y position."),
                ["z"] = Prop("number", "World Z position."),
                ["yaw_degrees"] = Prop("number", "Yaw rotation in degrees."),
                ["scale"] = Prop("number", "Uniform scale."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_light", "Add a placeable studio light (point, spot, area) to the scene.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Optional light name."),
                ["kind"] = Prop("string", "Light kind: point, spot, or area."),
                ["x"] = Prop("number", "World X position."),
                ["y"] = Prop("number", "World Y position."),
                ["z"] = Prop("number", "World Z position."),
                ["energy"] = Prop("number", "Optional light intensity/energy."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("set_lookbook", "Set the scene's default Lookbook preset or add a timed EnvironmentCue transition.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["preset"] = Prop("string", "Lookbook preset (soft_studio_pbr, golden_hour_rim, high_contrast_noir, anime_cel, clay)."),
                ["add_cue_at_time"] = Prop("number", "Optional timestamp in seconds to insert an EnvironmentCue instead of changing default."),
                ["transition_seconds"] = Prop("number", "Transition blend duration for cues (default 0.5)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "preset"]),
        Tool("add_marker", "Add a timeline beat or director note marker at a specific timestamp.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["time_seconds"] = Prop("number", "Timestamp in seconds."),
                ["label"] = Prop("string", "Marker label."),
                ["notes"] = Prop("string", "Optional notes."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "label"]),
        Tool("apply_prefab", "Apply a built-in Scene Prefab (lighting setup, shot preset, or layout) to a project.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["prefab_id"] = Prop("string", "Prefab ID from list_lookbooks_and_prefabs."),
                ["mode"] = Prop("string", "merge (default), replace, or insert_at_playhead."),
                ["playhead_seconds"] = Prop("number", "Timestamp for insert_at_playhead mode."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "prefab_id"]),
        Tool("compile_project", "Run deterministic TimelineCompiler diagnostics, check body-part conflicts, and optionally sample world state at a timestamp.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to .mrender or .json project."),
                ["evaluate_at_seconds"] = Prop("number", "Optional explicit timestamp in seconds to evaluate character/camera/lookbook state.")
            },
            ["project_path"]),
        Tool("render_scene", "Validate and invoke headless --render (Godot real-time or Blender Cycles) to export video or PNG/EXR sequences.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to .mrender project archive."),
                ["output_path"] = Prop("string", "Output video file (.mp4/.webm/.mkv) or image sequence directory."),
                ["format"] = Prop("string", "Optional explicit format (mp4, webm, mkv, png, exr)."),
                ["width"] = Prop("integer", "Render width in pixels (default 1280)."),
                ["height"] = Prop("integer", "Render height in pixels (default 720)."),
                ["fps"] = Prop("integer", "Output frame rate (default 30)."),
                ["engine"] = Prop("string", "godot (default) or cycles."),
                ["lookbook"] = Prop("string", "Optional Lookbook preset override."),
                ["encoder"] = Prop("string", "Optional encoder backend (auto, cpu, nvenc, vaapi, amf, qsv, videotoolbox)."),
                ["cycles_preset"] = Prop("string", "Optional Cycles preset (draft, balanced, cinematic)."),
                ["samples"] = Prop("integer", "Optional Cycles sample count."),
                ["start_seconds"] = Prop("number", "Optional start time."),
                ["end_seconds"] = Prop("number", "Optional end time."),
                ["dry_run"] = Prop("boolean", "Validate arguments and return the exact headless command without running it."),
                ["timeout_seconds"] = Prop("integer", "Max execution time in seconds (default 600).")
            },
            ["project_path", "output_path"]),
        Tool("export_3d_scene", "Validate and invoke headless --export-3d to export animated glTF/GLB, OpenUSD (.usda/.usdz), or Binary FBX.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to .mrender project archive."),
                ["output_path"] = Prop("string", "Destination 3D file (.glb, .gltf, .usda, .usdz, .fbx)."),
                ["format"] = Prop("string", "Optional format override (glb, gltf, usda, usdz, fbx)."),
                ["preset"] = Prop("string", "Target preset (generic, blender, unreal, unity)."),
                ["backend"] = Prop("string", "native (default) or blender."),
                ["fps"] = Prop("integer", "Baked animation sample rate (default 30)."),
                ["write_sidecar"] = Prop("boolean", "Also emit *.mrscene.json sidecar manifest."),
                ["start_seconds"] = Prop("number", "Optional start time."),
                ["end_seconds"] = Prop("number", "Optional end time."),
                ["dry_run"] = Prop("boolean", "Validate arguments and return the exact command without running it."),
                ["timeout_seconds"] = Prop("integer", "Max execution time in seconds (default 300).")
            },
            ["project_path", "output_path"])
    ];

    private static object Tool(
        string name,
        string description,
        Dictionary<string, object> properties,
        string[]? required = null) =>
        new
        {
            name,
            description,
            inputSchema = new
            {
                type = "object",
                properties,
                required = required ?? Array.Empty<string>()
            }
        };

    private static object Prop(string type, string description) => new { type, description };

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
        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(key, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Missing required string array argument '{key}'.");
        }

        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!);
        }

        if (list.Count == 0)
            throw new ArgumentException($"Array argument '{key}' must contain at least one non-empty string.");
        return list;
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

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.11.0";
    }
}
