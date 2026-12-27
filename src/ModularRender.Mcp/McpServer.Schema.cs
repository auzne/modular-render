using System;
using System.Collections.Generic;

namespace ModularRender.Mcp;

public sealed partial class McpServer
{
    private static object[] BuildResourceDefinitions() =>
    [
        new
        {
            uri = "mrender://packs",
            name = "Loaded Animation Packs",
            description = "JSON catalog of all loaded Community Marketplace, user, and extra modular animation packs, characters, stances, and tags.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://lookbooks",
            name = "Lookbooks, Film LUTs, Prefabs & Presets",
            description = "Built-in Lookbook presets, color grading LUTs, Scene Prefabs, shader templates, particle/liquid/expression presets, and audio-reactive modes.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://shaders",
            name = "Built-In Custom Shader Templates",
            description = "Built-in .gdshader templates with auto-parsed uniform declarations, ranges, and audio-reactive shader globals.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://themes",
            name = "Workspace Themes Catalog",
            description = "Built-in (Dark Studio, Light Studio, High Contrast) and user-defined *.mrtheme.json themes.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://marketplace",
            name = "Community Marketplace Feeds & Installed Assets",
            description = "Configured Community Marketplace feeds and locally installed SHA-256 verified community assets.",
            mimeType = "application/json"
        },
        new
        {
            uri = "mrender://plugins",
            name = "User Plugins & Opt-In Trust State",
            description = "Discovered user plugins, capabilities, SHA-256 bundle fingerprints, and trust states.",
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
            name = "music-video-scene",
            description = "Guided workflow to analyze WAV beats, place beat markers, wire audio-reactive lights/Post-FX/FOV/shaders, and auto-direct cameras.",
            arguments = new object[]
            {
                new { name = "wav_file_path", description = "Path to a workspace .wav music file.", required = false },
                new { name = "output_path", description = "Target .mrender path inside the workspace.", required = false }
            }
        },
        new
        {
            name = "fix-project-health",
            description = "Audit a project with Project Doctor, inspect tracked files, and relink broken asset paths.",
            arguments = new object[]
            {
                new { name = "project_path", description = "Path to the .mrender or .json project.", required = true }
            }
        },
        new
        {
            name = "diagnose-scene",
            description = "Inspect, health-check, and compile a .mrender scene to analyze duration, graph transitions, and diagnostics.",
            arguments = new object[]
            {
                new { name = "project_path", description = "Path to the .mrender or .json project.", required = true }
            }
        },
        new
        {
            name = "render-scene",
            description = "Compile-check a scene and invoke headless video render, 3D export, or golden-frame verification.",
            arguments = new object[]
            {
                new { name = "project_path", description = "Path to the .mrender project.", required = true }
            }
        }
    ];

    public static object[] BuildToolDefinitions() =>
    [
        // --- Catalog & Ecosystem Inspection ---
        Tool("list_packs", "Inspect loaded animation packs, characters, modular animations, stances, body-part masks, and tags.",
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
        Tool("list_lookbooks_and_prefabs", "List built-in Lookbook presets, Film LUTs, Scene Prefabs, shader templates, particle/liquid/expression presets, and audio-reactive modes.",
            new Dictionary<string, object>()),
        Tool("list_shader_templates", "List built-in .gdshader templates with auto-parsed uniform declarations, ranges, and audio-reactive globals.",
            new Dictionary<string, object>()),
        Tool("list_themes", "List built-in (Dark Studio, Light Studio, High Contrast) and user-defined *.mrtheme.json themes.",
            new Dictionary<string, object>()),
        Tool("list_installed_plugins", "Inspect discovered user plugins, capabilities, SHA-256 fingerprints, and opt-in trust states.",
            new Dictionary<string, object>()),
        Tool("list_marketplace_state", "List configured Community Marketplace feeds and locally installed SHA-256 verified community assets.",
            new Dictionary<string, object>()),

        // --- Project Lifecycle, Diagnostics & Repair ---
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
        Tool("update_project_settings", "Update a project's title, frame rate, or explicit duration override.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["name"] = Prop("string", "Optional new project title."),
                ["frame_rate"] = Prop("integer", "Optional new FPS (1..240)."),
                ["duration_override_seconds"] = Prop("number", "Optional explicit duration override in seconds (> 0)."),
                ["clear_duration_override"] = Prop("boolean", "Clear any explicit duration override so duration tracks compiled content."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("inspect_project", "Read and summarize an existing .mrender or .json scene (characters, layers, graphs, Foot-Locking, physics, expressions, shots, props, sceneries, lights, Post-FX, shaders, audio, markers).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to the .mrender or .json project.")
            },
            ["project_path"]),
        Tool("inspect_project_files", "List every resolved file referenced by a project (rigs, props, scenery, shaders, audio, packs, clips) and report missing files.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to the .mrender or .json project.")
            },
            ["project_path"]),
        Tool("check_project_health", "Run Project Doctor diagnostics on a .mrender or .json project to detect missing packs, broken asset/skybox/LUT paths, compile errors, and actionable quick-fix kinds.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to the .mrender or .json project.")
            },
            ["project_path"]),
        Tool("relink_project_asset", "Project Doctor quick-fix: atomically relink every reference to a broken asset, skybox, LUT, shader, texture, audio, or lip-sync path to an existing workspace replacement file.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["broken_path"] = Prop("string", "Missing or broken path reported by check_project_health or inspect_project_files."),
                ["replacement_path"] = Prop("string", "Existing workspace path to relink references to."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "broken_path", "replacement_path"]),
        Tool("remove_scene_object", "Remove a character, prop, scenery, light, camera_shot, custom_shader, audio_track, marker, environment_cue, or post_fx_keyframe from a project by ID.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["object_kind"] = Prop("string", "character, prop, scenery, light, camera_shot, custom_shader, audio_track, marker, environment_cue, or post_fx_keyframe."),
                ["object_id"] = Prop("string", "Exact ID of the object to remove."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "object_kind", "object_id"]),

        // --- Character, Multi-Layer, Animation, Physics, Expressions & Splines ---
        Tool("add_character", "Add a humanoid character track (from an installed pack or local .glb/.fbx/.vrm/.pmx/.dae file) and SceneFlowGraph to a project.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Character display name."),
                ["character_id"] = Prop("string", "Optional pack-qualified character ID (from list_packs)."),
                ["custom_asset_path"] = Prop("string", "Optional workspace path to a custom .glb/.gltf/.fbx/.vrm/.pmx/.pmd/.dae rig."),
                ["track_id"] = Prop("string", "Optional explicit track_id."),
                ["x"] = Prop("number", "World X position in meters."),
                ["y"] = Prop("number", "World Y position in meters."),
                ["z"] = Prop("number", "World Z position in meters."),
                ["yaw_degrees"] = Prop("number", "Initial facing yaw in degrees."),
                ["scale"] = Prop("number", "Uniform character scale (default 1.0)."),
                ["foot_locking_enabled"] = Prop("boolean", "Optional: enable deterministic Foot-Locking IK immediately."),
                ["ground_height"] = Prop("number", "Optional ground plane height in meters for Foot-Locking IK (default 0.0)."),
                ["weight_kg"] = Prop("number", "Optional physical weight in kg (used for deformable props and contact physics)."),
                ["save_path"] = Prop("string", "Optional alternate output path (defaults to overwriting project_path).")
            },
            ["project_path", "display_name"]),
        Tool("add_character_layer", "Add an additional multi-layer animation timeline (and SceneFlowGraph) onto an existing character for body-part masked overlays.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["name"] = Prop("string", "Layer display name (e.g. Upper Body Overlay)."),
                ["start_offset_seconds"] = Prop("number", "Layer start time offset in seconds (default 0)."),
                ["loop_layer"] = Prop("boolean", "Loop this layer (default false)."),
                ["muted"] = Prop("boolean", "Start muted (default false)."),
                ["insert_index"] = Prop("integer", "Optional priority index (0 = highest priority; omit to append)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id", "name"]),
        Tool("add_animation_sequence", "Append modular animations to a character's SceneFlowGraph (or specific layer_id) with optional automatic stance bridging.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["layer_id"] = Prop("string", "Optional specific character timeline layer_id (defaults to primary layer)."),
                ["animation_ids"] = new { type = "array", items = new { type = "string" }, description = "Ordered list of animation IDs to append." },
                ["auto_bridge"] = Prop("boolean", "Automatically insert AutoConnector bridge clips when stances differ (default true)."),
                ["speed"] = Prop("number", "Playback speed multiplier (0.1..5.0, default 1.0)."),
                ["loop_count"] = Prop("integer", "Optional loop count override."),
                ["mirror"] = Prop("boolean", "Mirror left/right pose and body-part mask (default false)."),
                ["blend_seconds"] = Prop("number", "Optional crossfade duration override in seconds."),
                ["travel_direction"] = Prop("string", "Optional locomotion direction (forward, up_slope, down_slope, straight_up, straight_down, backward)."),
                ["prop_anchor_target"] = Prop("string", "Optional prop_id or prop_id:anchor_id target for approach steering & Contact IK."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id", "animation_ids"]),
        Tool("configure_character_foot_locking", "Enable and tune live deterministic Foot-Locking IK & ground contact on a character track.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["enabled"] = Prop("boolean", "Enable or disable live Foot-Locking IK (default true)."),
                ["ground_height"] = Prop("number", "Floor plane Y height in meters (default 0.0)."),
                ["foot_sole_offset"] = Prop("number", "Optional explicit ankle-to-sole vertical offset (0 = auto-detect)."),
                ["lift_height_threshold"] = Prop("number", "Height above ground where foot unlocks into swing (default 0.08)."),
                ["lock_speed_threshold"] = Prop("number", "Max horizontal foot speed to engage stance lock (default 0.25)."),
                ["blend_seconds"] = Prop("number", "Lock/release blend time in seconds (default 0.08)."),
                ["clamp_floor_penetration"] = Prop("boolean", "Clamp swing foot below ground height (default true)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id"]),
        Tool("configure_character_physics", "Configure SpringBone secondary motion, coupled character-to-character Contact Physics, and Soft-Tissue physics on a character track.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["spring_bone_enabled"] = Prop("boolean", "Enable/disable Verlet SpringBone hair/cloth physics."),
                ["contact_physics_enabled"] = Prop("boolean", "Enable/disable character-to-character contact physics."),
                ["contact_reaction_mode"] = Prop("string", "three_tier, active_recoil_only, full_ragdoll_on_impact, or kinematic_only."),
                ["mass_kg"] = Prop("number", "Character physical mass in kg (10..500)."),
                ["impact_multiplier"] = Prop("number", "Strike impulse scale (0.1..5.0)."),
                ["soft_tissue_enabled"] = Prop("boolean", "Enable/disable soft-tissue dynamics."),
                ["soft_tissue_preset"] = Prop("string", "Optional 1-click preset: natural, firm, soft, stylized, or subtle."),
                ["soft_tissue_fallback_mode"] = Prop("string", "Boneless mesh fallback: off, auto, or force."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id"]),
        Tool("add_ragdoll_span", "Add a deterministic XPBD articulated ragdoll span with optional knockback impulse and smooth animation recovery.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["start_time"] = Prop("number", "Ragdoll start time in seconds."),
                ["duration_seconds"] = Prop("number", "Span duration in seconds (default 3.0)."),
                ["hold_until_end"] = Prop("boolean", "Stay in ragdoll until end of scene (default false)."),
                ["blend_out_seconds"] = Prop("number", "Recovery blend duration back to animation (default 0.35)."),
                ["muscle_stiffness"] = Prop("number", "0.0 = limp, 0.1..1.0 = active ragdoll resistance."),
                ["impulse_x"] = Prop("number", "Initial world X knockback impulse (m/s)."),
                ["impulse_y"] = Prop("number", "Initial world Y knockback impulse (m/s)."),
                ["impulse_z"] = Prop("number", "Initial world Z knockback impulse (m/s)."),
                ["impulse_target"] = Prop("string", "full_body, torso (default), head, or hips."),
                ["label"] = Prop("string", "Optional span label."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id"]),
        Tool("add_expression_cue", "Configure baseline facial expression/auto-blink/eye look-at settings (omit start_time) or add a timestamped CharacterExpressionCue.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["start_time"] = Prop("number", "Optional timestamp in seconds; omit to update baseline expression_settings."),
                ["expression"] = Prop("string", "neutral, happy, angry, sad, surprised, relaxed, wink_left, or wink_right."),
                ["intensity"] = Prop("number", "Expression blend intensity (0..1, default 1.0)."),
                ["transition_seconds"] = Prop("number", "Crossfade duration in seconds (default 0.25)."),
                ["auto_blink_enabled"] = Prop("boolean", "Enable/disable deterministic auto-blink."),
                ["blink_override"] = Prop("number", "Optional explicit eye-closure override (0=open, 1=closed)."),
                ["look_at_mode"] = Prop("string", "none, camera, character, prop, or world_point."),
                ["look_at_target_id"] = Prop("string", "Target character track_id or prop_id when look_at_mode is character or prop."),
                ["look_at_x"] = Prop("number", "World X target when look_at_mode is world_point."),
                ["look_at_y"] = Prop("number", "World Y target when look_at_mode is world_point."),
                ["look_at_z"] = Prop("number", "World Z target when look_at_mode is world_point."),
                ["label"] = Prop("string", "Optional cue label."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id"]),
        Tool("add_character_state_cue", "Add a timestamped CharacterStateCue toggling costume/mesh part visibility and/or SpringBone physics chains mid-scene.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["track_id"] = Prop("string", "Target character track_id."),
                ["start_time"] = Prop("number", "Cue timestamp in seconds."),
                ["show_mesh_parts"] = new { type = "array", items = new { type = "string" }, description = "Mesh part names to show." },
                ["hide_mesh_parts"] = new { type = "array", items = new { type = "string" }, description = "Mesh part names to hide." },
                ["physics_enabled"] = Prop("boolean", "Optional global SpringBone toggle."),
                ["enable_physics_chains"] = new { type = "array", items = new { type = "string" }, description = "SpringBone chain names to enable." },
                ["disable_physics_chains"] = new { type = "array", items = new { type = "string" }, description = "SpringBone chain names to disable." },
                ["label"] = Prop("string", "Optional cue label."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "track_id"]),
        Tool("add_path_spline", "Attach a deterministic 3D Catmull-Rom/Cubic-Bezier/Linear MotionPathSpline to a character, prop, or camera_shot (converts shot to DollyPath).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["owner_kind"] = Prop("string", "character, prop, or camera_shot."),
                ["owner_id"] = Prop("string", "Target track_id, prop_id, or shot_id."),
                ["waypoints"] = new { type = "array", description = "At least 2 3D waypoints as [x, y, z] arrays or {x, y, z} objects." },
                ["start_time"] = Prop("number", "Spline start time in seconds (default 0)."),
                ["duration_seconds"] = Prop("number", "Travel duration in seconds (default 4)."),
                ["curve_kind"] = Prop("string", "catmull_rom (default), cubic_bezier, or linear."),
                ["easing"] = Prop("string", "ease_in_out (default), linear, ease_in, ease_out, or smoother_step."),
                ["loop_mode"] = Prop("string", "hold_end (default), loop, or ping_pong."),
                ["orient_to_path"] = Prop("boolean", "Orient character/prop along curve tangent (default true)."),
                ["closed_loop"] = Prop("boolean", "Connect last waypoint back to first (default false)."),
                ["label"] = Prop("string", "Optional spline label."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "owner_kind", "owner_id", "waypoints"]),

        // --- Cameras, Props, Sceneries, Lights, Audio, Post-FX, Shaders & Audio-Reactive ---
        Tool("add_camera_shot", "Add a Director Assist or manual CameraShot to a project's camera track.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["start_time"] = Prop("number", "Shot start time in seconds."),
                ["duration_seconds"] = Prop("number", "Shot duration in seconds."),
                ["preset"] = Prop("string", "Director preset (establishing_wide, medium_tracking, over_the_shoulder, close_up_portrait, hero_orbit, dolly_path, manual_keyframes)."),
                ["framing"] = Prop("string", "Rule-of-thirds framing: center (default), left_third, or right_third."),
                ["target_character_track_id"] = Prop("string", "Optional character track_id to frame."),
                ["label"] = Prop("string", "Optional shot label."),
                ["fov_degrees"] = Prop("number", "Optional vertical FOV override in degrees."),
                ["depth_of_field"] = Prop("boolean", "Enable camera depth of field (default false)."),
                ["distance_override"] = Prop("number", "Optional camera distance override in meters."),
                ["orbit_speed_degrees_per_second"] = Prop("number", "Orbit speed for hero_orbit preset (default 28)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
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
        Tool("add_prop", "Add a simulation prop (liquid_surface, sph_liquid_volume, particle_emitter), furniture prop, or custom mesh prop (.glb/.gltf/.fbx/.dae).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Optional prop name."),
                ["kind"] = Prop("string", "Prop kind: chair, stool, table, door, couch, bed, cushion, custom_mesh, liquid_surface, particle_emitter, sph_liquid_volume."),
                ["custom_asset_path"] = Prop("string", "Optional workspace path to a custom .glb/.gltf/.fbx/.dae prop mesh."),
                ["particle_preset"] = Prop("string", "For particle_emitter: rain, snow, dust_motes, sparks, or fog_smoke_cards."),
                ["liquid_preset"] = Prop("string", "For liquid_surface (clear_pool, ocean_waves, calm_pond, stylized_anime, lava_magma) or sph_liquid_volume (dam_break_splash, interactive_pool, fountain_stream, molten_magma)."),
                ["x"] = Prop("number", "World X position."),
                ["y"] = Prop("number", "World Y position."),
                ["z"] = Prop("number", "World Z position."),
                ["yaw_degrees"] = Prop("number", "Yaw rotation in degrees."),
                ["scale"] = Prop("number", "Uniform scale."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_scenery", "Add a 3D scenery environment mesh (.glb, .gltf, .fbx, or .dae) to a project.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["asset_path"] = Prop("string", "Workspace path to the scenery 3D model."),
                ["display_name"] = Prop("string", "Optional display name."),
                ["x"] = Prop("number", "World X position."),
                ["y"] = Prop("number", "World Y position."),
                ["z"] = Prop("number", "World Z position."),
                ["yaw_degrees"] = Prop("number", "Yaw rotation in degrees."),
                ["scale"] = Prop("number", "Uniform scale."),
                ["hide_reference_floor"] = Prop("boolean", "Hide default studio floor when scenery is visible (default true)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "asset_path"]),
        Tool("add_light", "Add a placeable studio light (point, spot, area) with optional color, range, shadows, spot angle, and softbox size.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["display_name"] = Prop("string", "Optional light name."),
                ["kind"] = Prop("string", "Light kind: point, spot, or area."),
                ["x"] = Prop("number", "World X position."),
                ["y"] = Prop("number", "World Y position."),
                ["z"] = Prop("number", "World Z position."),
                ["energy"] = Prop("number", "Optional light intensity/energy (0..500)."),
                ["color_hex"] = Prop("string", "Optional hex color (e.g. #ffaa66)."),
                ["range"] = Prop("number", "Optional attenuation range in meters."),
                ["cast_shadows"] = Prop("boolean", "Optional shadow toggle."),
                ["spot_angle_degrees"] = Prop("number", "Spot cone half-angle in degrees (2..89)."),
                ["area_width"] = Prop("number", "Area light softbox width in meters."),
                ["area_height"] = Prop("number", "Area light softbox height in meters."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_light_cue", "Add a timed SceneLightCue smoothly animating a light's energy, color, enabled state, range, or spot angle.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["light_id"] = Prop("string", "Target SceneLight light_id."),
                ["start_time"] = Prop("number", "Cue start time in seconds."),
                ["transition_seconds"] = Prop("number", "Smooth blend duration in seconds (default 0.35)."),
                ["enabled"] = Prop("boolean", "Optional enabled toggle."),
                ["energy"] = Prop("number", "Optional target light energy."),
                ["color_hex"] = Prop("string", "Optional target hex color (e.g. #3399ff)."),
                ["range"] = Prop("number", "Optional target range."),
                ["spot_angle_degrees"] = Prop("number", "Optional target spotlight angle."),
                ["label"] = Prop("string", "Optional cue label."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "light_id"]),
        Tool("add_audio_track", "Add an AudioTrack (dialogue, music, sfx, ambience) and optional audio clip (auto-detects .wav duration and supports lip-sync binding).",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["name"] = Prop("string", "Audio track name."),
                ["role"] = Prop("string", "dialogue, music (default), sfx, or ambience."),
                ["track_id"] = Prop("string", "Optional existing track_id to append a clip to, or explicit new track_id."),
                ["audio_file_path"] = Prop("string", "Optional workspace path to a .wav/.ogg/.mp3 audio file."),
                ["start_time"] = Prop("number", "Clip start time in seconds (default 0)."),
                ["duration_seconds"] = Prop("number", "Optional explicit duration (auto-detected for .wav files)."),
                ["volume"] = Prop("number", "Volume multiplier (0..4, default 1.0)."),
                ["target_character_track_id"] = Prop("string", "Optional character track_id for dialogue auto lip-sync."),
                ["lip_sync_mode"] = Prop("string", "auto (default), wav_envelope, rhubarb_json, or off."),
                ["lip_sync_data_path"] = Prop("string", "Optional workspace path to a Rhubarb Lip Sync JSON file."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "name"]),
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
        Tool("configure_post_fx", "Configure Environment Post-FX (built-in or .cube LUT, exposure, bloom, vignette, DOF), custom .hdr/.exr skybox, or add a sparse PostFxKeyframe.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["lut_preset"] = Prop("string", "none, teal_and_orange, kodak_warm_film, fuji_cool_anime, bleach_bypass, vintage_sepia, or cyberpunk_neon."),
                ["lut_file_path"] = Prop("string", "Optional workspace path to a custom .cube LUT file."),
                ["lut_intensity"] = Prop("number", "LUT blend strength (0..1)."),
                ["exposure"] = Prop("number", "Exposure override (0.05..8.0)."),
                ["bloom_intensity"] = Prop("number", "Bloom/glow intensity (0..4.0)."),
                ["bloom_threshold"] = Prop("number", "Bloom threshold (0..6.0)."),
                ["vignette_intensity"] = Prop("number", "Vignette strength (0..1)."),
                ["vignette_softness"] = Prop("number", "Vignette softness (0.05..1)."),
                ["dof_enabled"] = Prop("boolean", "Scene-wide Depth of Field toggle."),
                ["dof_blur_amount"] = Prop("number", "DOF blur amount (0..0.5)."),
                ["dof_focus_distance"] = Prop("number", "DOF focus distance in meters (0.2..200)."),
                ["custom_skybox_path"] = Prop("string", "Optional workspace path to an equirectangular .hdr/.exr skybox."),
                ["custom_skybox_rotation_degrees"] = Prop("number", "Skybox horizontal rotation in degrees."),
                ["custom_skybox_energy"] = Prop("number", "Skybox brightness multiplier (0..20)."),
                ["add_keyframe_at_time"] = Prop("number", "If set, adds a sparse PostFxKeyframe at this timestamp instead of changing baseline Post-FX."),
                ["keyframe_label"] = Prop("string", "Optional label for the PostFxKeyframe."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path"]),
        Tool("add_custom_shader", "Attach a built-in .gdshader template (list_shader_templates), external .gdshader file, or inline shader code to a character, prop, scenery, or environment.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["target_kind"] = Prop("string", "character, prop, scenery, or environment."),
                ["target_id"] = Prop("string", "Target track_id, prop_id, or scenery_id (ignored for environment)."),
                ["template_id"] = Prop("string", "Built-in template ID: fresnel_rim, ink_outline, hologram, liquid_water, post_vignette_grade, post_chromatic_grain, or post_posterize_crt."),
                ["shader_file_path"] = Prop("string", "Optional workspace path to a custom .gdshader file."),
                ["inline_shader_code"] = Prop("string", "Optional inline Godot 4 .gdshader source code."),
                ["pass_mode"] = Prop("string", "next_pass_overlay, material_override, or post_process_screen (required for environment)."),
                ["display_name"] = Prop("string", "Optional display name."),
                ["target_mesh_part"] = Prop("string", "Optional specific mesh part on a character."),
                ["float_uniforms"] = new { type = "object", description = "Optional map of float uniform names to numeric values." },
                ["color_uniforms"] = new { type = "object", description = "Optional map of color uniform names to hex strings (#rrggbb or #rrggbbaa)." },
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "target_kind"]),
        Tool("configure_audio_reactive", "Attach or update a deterministic AudioReactiveBinding (rms_envelope, peak_amplitude, beat_pulse) on a light, post_fx_bloom, post_fx_exposure, camera_shot_fov, camera_track_fov, or shader_uniform.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["target_kind"] = Prop("string", "light, post_fx_bloom, post_fx_exposure, camera_shot_fov, camera_track_fov, or shader_uniform."),
                ["target_id"] = Prop("string", "Required for light (light_id), camera_shot_fov (shot_id), or shader_uniform (shader_id)."),
                ["uniform_name"] = Prop("string", "Required when target_kind is shader_uniform."),
                ["enabled"] = Prop("boolean", "Enable/disable this binding (default true)."),
                ["mode"] = Prop("string", "rms_envelope (default), peak_amplitude, or beat_pulse."),
                ["audio_track_id"] = Prop("string", "Optional AudioTrack track_id (empty = all active audio / timeline beat markers)."),
                ["min_output"] = Prop("number", "Minimum modulation delta/value (default 0.0)."),
                ["max_output"] = Prop("number", "Maximum modulation delta/value (default 1.0)."),
                ["threshold"] = Prop("number", "Noise gate threshold in [0, 0.99] (default 0.05)."),
                ["gain"] = Prop("number", "Input sensitivity gain in [0, 20] (default 1.0)."),
                ["window_seconds"] = Prop("number", "Trailing RMS/peak window in seconds (default 0.06)."),
                ["beat_decay_seconds"] = Prop("number", "Beat pulse decay time in seconds (default 0.18)."),
                ["curve_exponent"] = Prop("number", "Response curve power in [0.1, 8.0] (default 1.0)."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "target_kind"]),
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
        Tool("apply_prefab", "Apply an installed Scene Prefab (by ID from list_lookbooks_and_prefabs or workspace-sandboxed .mrprefab.json path) to a project.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Input .mrender or .json project path."),
                ["prefab_id"] = Prop("string", "Prefab ID or workspace .mrprefab.json path."),
                ["mode"] = Prop("string", "merge (default), replace, or insert_at_playhead."),
                ["playhead_seconds"] = Prop("number", "Timestamp for insert_at_playhead mode."),
                ["save_path"] = Prop("string", "Optional alternate output path.")
            },
            ["project_path", "prefab_id"]),

        // --- Compilation, Audio Analysis, Image QA & Headless Rendering ---
        Tool("compile_project", "Run deterministic TimelineCompiler diagnostics, check body-part conflicts, and optionally sample world/camera/Post-FX/audio state at a timestamp.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to .mrender or .json project."),
                ["evaluate_at_seconds"] = Prop("number", "Optional explicit timestamp in seconds to evaluate character/camera/lookbook/audio state.")
            },
            ["project_path"]),
        Tool("analyze_audio_wav", "Decode a workspace .wav file and deterministically detect duration, peak RMS/amplitude, and rhythmic beat/onset timestamps.",
            new Dictionary<string, object>
            {
                ["wav_file_path"] = Prop("string", "Workspace path to a .wav audio file."),
                ["beat_sensitivity"] = Prop("number", "Beat detector sensitivity in [0, 1] (default 0.5)."),
                ["min_beat_spacing_seconds"] = Prop("number", "Minimum spacing between detected beats in seconds (default 0.25)."),
                ["max_beats"] = Prop("integer", "Maximum number of beat timestamps to return (default 200).")
            },
            ["wav_file_path"]),
        Tool("compare_images", "Run zero-dependency perceptual PNG visual regression comparison (MAE, PSNR dB, 8x8 dHash distance, luma stddev) between expected and actual rendered frames.",
            new Dictionary<string, object>
            {
                ["expected_png_path"] = Prop("string", "Workspace path to the golden/reference PNG."),
                ["actual_png_path"] = Prop("string", "Workspace path to the rendered PNG to validate."),
                ["max_mae"] = Prop("number", "Maximum allowed mean absolute error (0..255, default 6.0)."),
                ["min_psnr_db"] = Prop("number", "Minimum required PSNR in dB (default 28.0)."),
                ["max_dhash"] = Prop("integer", "Maximum allowed 64-bit dHash Hamming distance (default 4)."),
                ["min_luma_stddev"] = Prop("number", "Minimum luma standard deviation to catch flat/blank frames (default 2.0).")
            },
            ["expected_png_path", "actual_png_path"]),
        Tool("create_batch_render_queue", "Generate a portable .mrbatch.json multi-shot, Lookbook-variant, camera-angle-variant, or multi-project render queue.",
            new Dictionary<string, object>
            {
                ["output_queue_path"] = Prop("string", "Destination .mrbatch.json path inside workspace."),
                ["mode"] = Prop("string", "shots, lookbooks, camera_angles, or projects."),
                ["output_directory"] = Prop("string", "Workspace directory for rendered job outputs."),
                ["project_path"] = Prop("string", "Source .mrender project path (required for shots, lookbooks, camera_angles)."),
                ["project_paths"] = new { type = "array", items = new { type = "string" }, description = "List of .mrender project paths (required for projects mode)." },
                ["file_prefix"] = Prop("string", "Optional output filename prefix (default scene)."),
                ["format"] = Prop("string", "mp4 (default), webm, mkv, png, or exr."),
                ["width"] = Prop("integer", "Render width in pixels (default 1280)."),
                ["height"] = Prop("integer", "Render height in pixels (default 720)."),
                ["fps"] = Prop("integer", "Output FPS (default 30)."),
                ["engine"] = Prop("string", "godot (default) or cycles."),
                ["stop_on_error"] = Prop("boolean", "Stop batch queue on first failed job (default false).")
            },
            ["output_queue_path", "mode", "output_directory"]),
        Tool("render_scene", "Validate and invoke headless --render (Godot real-time or Blender Cycles) to export video or PNG/EXR sequences, including chunked --frame-range and CI --no-vsync.",
            new Dictionary<string, object>
            {
                ["project_path"] = Prop("string", "Path to .mrender project archive."),
                ["output_path"] = Prop("string", "Output video file (.mp4/.webm/.mkv) or image sequence prefix."),
                ["format"] = Prop("string", "Optional explicit format (mp4, webm, mkv, png, exr)."),
                ["width"] = Prop("integer", "Render width in pixels (default 1280)."),
                ["height"] = Prop("integer", "Render height in pixels (default 720)."),
                ["fps"] = Prop("integer", "Output frame rate (default 30)."),
                ["engine"] = Prop("string", "godot (default) or cycles."),
                ["lookbook"] = Prop("string", "Optional Lookbook preset override."),
                ["encoder"] = Prop("string", "Optional encoder backend (auto, cpu, nvenc, vaapi, amf, qsv, videotoolbox)."),
                ["codec"] = Prop("string", "Optional FFmpeg codec override (e.g. libx264, libx265, libvpx-vp9)."),
                ["crf"] = Prop("integer", "Optional Constant Rate Factor (0..51, default 18)."),
                ["cycles_preset"] = Prop("string", "Optional Cycles preset (draft, balanced, cinematic)."),
                ["samples"] = Prop("integer", "Optional Cycles sample count."),
                ["cycles_device"] = Prop("string", "Optional Cycles compute device (auto, cpu, optix, cuda, hip, oneapi, metal)."),
                ["denoiser"] = Prop("string", "Optional Cycles denoiser (oidn, optix, none)."),
                ["color_management"] = Prop("string", "Optional Cycles view transform (agx, filmic, standard)."),
                ["transparent_bg"] = Prop("boolean", "Enable transparent film background in Cycles (default false)."),
                ["motion_blur"] = Prop("boolean", "Enable motion blur in Cycles (default false)."),
                ["save_blend_path"] = Prop("string", "Optional workspace path to save a packed .blend copy."),
                ["start_seconds"] = Prop("number", "Optional start time."),
                ["end_seconds"] = Prop("number", "Optional end time."),
                ["frame_range"] = Prop("string", "Optional 1-based inclusive frame slice <start>:<end> (e.g. 1:150) for chunked rendering."),
                ["no_vsync"] = Prop("boolean", "Skip VSync toggling for headless/Xvfb CI environments (default false)."),
                ["dry_run"] = Prop("boolean", "Validate arguments and return the exact headless command without running it."),
                ["timeout_seconds"] = Prop("integer", "Max execution time in seconds (default 600).")
            },
            ["project_path", "output_path"]),
        Tool("render_batch_queue", "Validate and invoke headless --render-batch on a portable .mrbatch.json queue with dry_run support.",
            new Dictionary<string, object>
            {
                ["queue_file_path"] = Prop("string", "Workspace path to the .mrbatch.json queue file."),
                ["stop_on_error"] = Prop("boolean", "Optional override for stop-on-error vs continue-on-error."),
                ["dry_run"] = Prop("boolean", "Validate arguments and return the exact headless command without running it."),
                ["timeout_seconds"] = Prop("integer", "Max execution time in seconds (default 1800).")
            },
            ["queue_file_path"]),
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
                ["include_floor"] = Prop("boolean", "Include studio reference floor mesh (default false)."),
                ["no_characters"] = Prop("boolean", "Exclude characters from export."),
                ["no_props"] = Prop("boolean", "Exclude props from export."),
                ["no_scenery"] = Prop("boolean", "Exclude sceneries from export."),
                ["no_camera"] = Prop("boolean", "Exclude camera from export."),
                ["no_lights"] = Prop("boolean", "Exclude lights from export."),
                ["no_blendshapes"] = Prop("boolean", "Exclude blendshapes from export."),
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
}
