#!/usr/bin/env python3
"""
Deterministic generator for Modular Render's flagship studio showcase archive
(`assets/examples/starter_demo.mrender`).

Showcases all 4 sculpted built-in CC0 characters and the full studio feature set:
  - Multi-character Scene Flow Graphs with clean vertical grid layout
  - Multi-layer Character Timelines (Priority 0 upper-body overlay + Priority 1 base)
  - Animation Inheritance (`builtin_starter/locomotion:hand_hold_walk` <- `walk_casual`)
  - Cross-pack intra-group locomotion switches (`walk` -> `jog` / `run`) & auto-bridges (`stand_to_sit`, `sit_to_stand`)
  - Per-node custom parameters (`posture`, `head_turn`, `enthusiastic`, `pose_intensity`) & `mirror`
  - Multi-Character Sync Group with height-compensated 2-pass Hand Contact IK
  - Prop Interaction Anchors (`Couch`, `Chair`) + Contact IK + Step 5.2 Deterministic Object Deformation
  - Step 4.6 Interactive Liquid Surface (`ClearPool` Gerstner waves + character-proximity wake ripples)
  - Step 3.5 Deterministic XPBD Ragdoll Span with smooth recovery blend-out
  - Step 4.1 Character-to-Character Contact Physics & Step 4.2 Soft-Tissue Fallback
  - Timed Mesh Part Visibility Cues (`CharacterStateCue`) & Instantaneous Transform Cues (`SceneTransformCue`)
  - Step 4.3 Custom Shaders (NextPass Fresnel Rim Glow + Post-Process Cinematic Vignette)
  - Step 3.1 Audio-Driven Rhubarb Lip-Sync driving built-in facial morph targets
  - Director Assist Camera Shots & Lookbook Studio Preset transitions (`SoftStudioPbr` -> `AnimeCel` -> `GoldenHourRim`)
"""

from __future__ import annotations

import json
import zipfile
from pathlib import Path


FRESNEL_RIM_SHADER = """shader_type spatial;
render_mode blend_add, depth_draw_never, unshaded, cull_back;

uniform vec4 rim_color : source_color = vec4(0.22, 0.86, 1.0, 0.85);
uniform float rim_power : hint_range(0.5, 8.0, 0.1) = 2.8;
uniform float rim_intensity : hint_range(0.0, 4.0, 0.05) = 1.05;
uniform float pulse_speed : hint_range(0.0, 10.0, 0.1) = 2.4;
uniform float u_time = 0.0;

void fragment() {
    float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float fresnel = pow(1.0 - ndotv, rim_power);
    float pulse = pulse_speed > 0.01 ? (0.75 + 0.25 * sin(u_time * pulse_speed)) : 1.0;
    ALBEDO = rim_color.rgb * rim_intensity * pulse;
    ALPHA = clamp(fresnel * rim_color.a, 0.0, 1.0);
}
"""

VIGNETTE_POST_SHADER = """shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
uniform float vignette_strength : hint_range(0.0, 1.5, 0.05) = 0.28;
uniform float vignette_softness : hint_range(0.1, 1.5, 0.05) = 0.72;
uniform float saturation : hint_range(0.0, 2.0, 0.05) = 1.06;
uniform float contrast : hint_range(0.5, 2.0, 0.05) = 1.03;
uniform vec4 tint_color : source_color = vec4(1.0, 0.99, 0.97, 1.0);

void fragment() {
    vec4 col = texture(screen_texture, SCREEN_UV);
    vec3 rgb = col.rgb;
    float luma = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
    rgb = mix(vec3(luma), rgb, saturation);
    rgb = ((rgb - 0.5) * contrast) + 0.5;
    rgb *= tint_color.rgb;
    vec2 centered = SCREEN_UV - vec2(0.5);
    float vig = smoothstep(0.78, 0.78 - vignette_softness, length(centered));
    rgb *= mix(1.0 - clamp(vignette_strength, 0.0, 1.0), 1.0, vig);
    COLOR = vec4(clamp(rgb, 0.0, 1.0), col.a);
}
"""


def vpos(idx: int) -> dict:
    """Clean vertical Scene Flow Graph grid position aligned to 20px snap step."""
    return {"x": 40, "y": 40 + idx * 160}


def build_demo_project() -> dict:
    return {
        "schema_version": 1,
        "project_id": "starter_studio_showcase",
        "name": "Studio Feature Showcase",
        "frame_rate": 30,
        "character_tracks": [
            # 1. Stylized Hero (82 kg) — Multi-layer timelines, Sync leader, Inherited animation, Lip-Sync, Couch Deformation
            {
                "track_id": "char_hero",
                "display_name": "Hero",
                "graph_id": "graph_hero_overlay",
                "timelines": [
                    {
                        "layer_id": "char_hero_tl0",
                        "name": "Greeting Overlay",
                        "graph_id": "graph_hero_overlay",
                        "start_offset_seconds": 1.80,
                        "loop_layer": False,
                        "muted": False,
                    },
                    {
                        "layer_id": "char_hero_tl1",
                        "name": "Main Locomotion & Seat",
                        "graph_id": "graph_hero_base",
                        "start_offset_seconds": 0.0,
                        "loop_layer": False,
                        "muted": False,
                    },
                ],
                "character_asset_path": "characters/stylized_hero.glb",
                "pack_id": "builtin_starter",
                "body_types": ["humanoid"],
                "weight_kg": 82.0,
                "start_offset_seconds": 0.0,
                "loop_track": False,
                "enable_root_motion": True,
                "scale_root_motion_with_character": True,
                "initial_transform": {
                    "position": {"x": -0.31, "y": 0.0, "z": -1.85},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 0.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "tint_color": {"r": 0.24, "g": 0.56, "b": 0.94, "a": 1.0},
                "visible": True,
                "muted": False,
            },
            # 2. Compact Companion (48 kg) — Height-compensated Hand-Hold Sync follower, Transform Cue, Hop & Cheer, Couch Deformation
            {
                "track_id": "char_companion",
                "display_name": "Companion",
                "graph_id": "graph_companion",
                "character_asset_path": "characters/chibi_companion.glb",
                "pack_id": "builtin_starter",
                "body_types": ["humanoid"],
                "weight_kg": 48.0,
                "start_offset_seconds": 0.0,
                "loop_track": False,
                "enable_root_motion": True,
                "scale_root_motion_with_character": True,
                "initial_transform": {
                    "position": {"x": 0.31, "y": 0.0, "z": -1.85},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 0.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "tint_color": {"r": 0.94, "g": 0.48, "b": 0.42, "a": 1.0},
                "visible": True,
                "muted": False,
            },
            # 3. Studio Bot (95 kg) — Contact Physics, XPBD Ragdoll Span + Recovery, Timed Optics State Cues, Fresnel Rim Shader, Pool Ripples
            {
                "track_id": "char_bot",
                "display_name": "Studio Bot",
                "graph_id": "graph_bot",
                "character_asset_path": "characters/studio_robot.glb",
                "pack_id": "builtin_starter",
                "body_types": ["humanoid"],
                "weight_kg": 95.0,
                "start_offset_seconds": 0.0,
                "loop_track": False,
                "enable_root_motion": True,
                "scale_root_motion_with_character": True,
                "initial_transform": {
                    "position": {"x": -3.10, "y": 0.0, "z": 1.65},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 115.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "tint_color": {"r": 0.22, "g": 0.84, "b": 0.92, "a": 1.0},
                "visible": True,
                "muted": False,
                "state_cues": [
                    {
                        "cue_id": "sc_bot_optics_off",
                        "start_time": 6.15,
                        "label": "Optics Power Down",
                        "hide_mesh_parts": ["BotCyanOptics"],
                    },
                    {
                        "cue_id": "sc_bot_optics_on",
                        "start_time": 8.60,
                        "label": "Optics Reboot",
                        "show_mesh_parts": ["BotCyanOptics"],
                    },
                ],
                "ragdoll_spans": [
                    {
                        "span_id": "ragdoll_bot_tumble",
                        "label": "Impact Tumble & Recovery",
                        "start_time": 6.10,
                        "duration_seconds": 3.00,
                        "hold_until_end": False,
                        "blend_out_seconds": 0.65,
                        "enabled": True,
                        "gravity_scale": 1.0,
                        "damping": 0.28,
                        "muscle_stiffness": 0.06,
                        "friction": 0.72,
                        "bounciness": 0.14,
                        "inherit_velocity_scale": 0.85,
                        "impulse_velocity": {"x": -1.65, "y": 1.05, "z": -0.45},
                        "impulse_target": "torso",
                        "simulation_fps": 60,
                        "sub_steps": 4,
                        "collide_with_floor": True,
                        "floor_height": 0.0,
                        "collide_with_props": True,
                        "collide_with_scenery": True,
                        "self_collision": True,
                    }
                ],
                "contact_physics": {
                    "enabled": True,
                    "reaction_mode": "active_recoil_only",
                    "mass_kg": 95.0,
                    "impact_multiplier": 1.15,
                    "recoil_speed_threshold": 1.4,
                    "knockdown_impulse_threshold": 6.0,
                    "recoil_muscle_stiffness": 0.55,
                    "recovery_seconds": 0.45,
                    "ignore_synced_partners": True,
                },
            },
            # 4. Studio Mannequin (70 kg) — Mirrored Walk, Accent Chair Anchor + Deformation + Sit-to-Stand Exit, Contact Physics & Soft-Tissue
            {
                "track_id": "char_mannequin",
                "display_name": "Mannequin",
                "graph_id": "graph_mannequin",
                "character_asset_path": "characters/humanoid_mannequin.glb",
                "pack_id": "builtin_starter",
                "body_types": ["humanoid"],
                "weight_kg": 70.0,
                "start_offset_seconds": 0.0,
                "loop_track": False,
                "enable_root_motion": True,
                "scale_root_motion_with_character": True,
                "initial_transform": {
                    "position": {"x": 2.35, "y": 0.0, "z": 0.25},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": -25.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "tint_color": {"r": 0.36, "g": 0.78, "b": 0.68, "a": 1.0},
                "visible": True,
                "muted": False,
                "transform_cues": [
                    {
                        "cue_id": "tc_mannequin_face_couch",
                        "start_time": 11.20,
                        "label": "Turn Toward Finale",
                        "yaw_degrees": -15.0,
                    }
                ],
                "contact_physics": {
                    "enabled": True,
                    "reaction_mode": "active_recoil_only",
                    "mass_kg": 70.0,
                    "impact_multiplier": 1.0,
                    "recoil_speed_threshold": 1.5,
                    "knockdown_impulse_threshold": 5.5,
                    "recoil_muscle_stiffness": 0.50,
                    "recovery_seconds": 0.45,
                    "ignore_synced_partners": True,
                },
                "soft_tissue": {
                    "enabled": True,
                    "preset": "subtle",
                    "intensity": 0.65,
                    "boneless_fallback_mode": "auto",
                },
            },
        ],
        "character_graphs": [
            # Hero Priority-0 Upper-Body Overlay (Mirrored Left-Hand Wave so Right Hand stays free for Sync Hand-Hold!)
            {
                "schema_version": 1,
                "graph_id": "graph_hero_overlay",
                "entry_node_id": "ho_wave",
                "nodes": [
                    {
                        "node_id": "ho_wave",
                        "animation_id": "builtin_starter/emote:wave_hello",
                        "label": "Left-Hand Wave (Mirrored)",
                        "position": vpos(0),
                        "parameters": {
                            "speed": 1.0,
                            "mirror": True,
                            "custom_parameters": {
                                "enthusiastic": True,
                                "pose_intensity": 1.15,
                            },
                        },
                    },
                ],
                "links": [],
            },
            # Hero Base Graph: Stand -> Hand-Hold Walk (Inherited!) -> Jog (Cross-Pack!) -> Sit Talk (Auto-Bridged onto Couch!) -> Relaxed Sit
            {
                "schema_version": 1,
                "graph_id": "graph_hero_base",
                "entry_node_id": "hb_stand",
                "nodes": [
                    {
                        "node_id": "hb_stand",
                        "animation_id": "builtin_starter/idle:stand_relaxed",
                        "label": "Opening Stand",
                        "position": vpos(0),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 1.2,
                            "mirror": False,
                            "custom_parameters": {
                                "posture": "proud",
                                "head_turn": 8.0,
                            },
                        },
                    },
                    {
                        "node_id": "hb_sync_walk",
                        "animation_id": "builtin_starter/locomotion:hand_hold_walk",
                        "label": "Hand-Hold Walk (Inherited)",
                        "position": vpos(1),
                        "parameters": {
                            "speed": 1.0,
                            "loop_count": 2,
                            "mirror": False,
                            "custom_parameters": {
                                "pose_intensity": 1.0,
                                "torso_lean": 2.0,
                            },
                        },
                    },
                    {
                        "node_id": "hb_jog",
                        "animation_id": "builtin_expressive/locomotion:jog_relaxed",
                        "label": "Jog to Couch",
                        "position": vpos(2),
                        "parameters": {
                            "speed": 1.0,
                            "loop_count": 1,
                            "mirror": False,
                        },
                    },
                    {
                        "node_id": "hb_sit_talk",
                        "animation_id": "builtin_expressive/chair_sit:sit_talk",
                        "label": "Couch Chat",
                        "position": vpos(3),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 4.6,
                            "mirror": False,
                            "prop_anchor_target": {
                                "prop_id": "prop_couch",
                                "anchor_id": "seat_right",
                                "align_yaw": True,
                                "enable_contact_ik": True,
                            },
                        },
                    },
                    {
                        "node_id": "hb_sit_idle",
                        "animation_id": "builtin_starter/chair_sit:sit_idle",
                        "label": "Relaxed Sit",
                        "position": vpos(4),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 4.8,
                            "mirror": False,
                            "custom_parameters": {
                                "posture": "relaxed",
                                "head_turn": -12.0,
                            },
                        },
                    },
                ],
                "links": [
                    {"link_id": "l_hb_1", "from_node_id": "hb_stand", "to_node_id": "hb_sync_walk", "allow_soft_override": False},
                    {"link_id": "l_hb_2", "from_node_id": "hb_sync_walk", "to_node_id": "hb_jog", "allow_soft_override": False},
                    {"link_id": "l_hb_3", "from_node_id": "hb_jog", "to_node_id": "hb_sit_talk", "allow_soft_override": False},
                    {"link_id": "l_hb_4", "from_node_id": "hb_sit_talk", "to_node_id": "hb_sit_idle", "allow_soft_override": False},
                ],
            },
            # Companion Graph: Stand -> Hand-Hold Walk (Synced Follower) -> Jump Hop -> Cheer -> Walk to Couch -> Sit Talk
            {
                "schema_version": 1,
                "graph_id": "graph_companion",
                "entry_node_id": "c_stand",
                "nodes": [
                    {
                        "node_id": "c_stand",
                        "animation_id": "builtin_starter/idle:stand_relaxed",
                        "label": "Stand Ready",
                        "position": vpos(0),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 1.2,
                            "mirror": False,
                            "custom_parameters": {
                                "posture": "relaxed",
                                "head_turn": -10.0,
                            },
                        },
                    },
                    {
                        "node_id": "c_sync_walk",
                        "animation_id": "builtin_starter/locomotion:hand_hold_walk",
                        "label": "Synced Walk",
                        "position": vpos(1),
                        "parameters": {
                            "speed": 1.0,
                            "loop_count": 2,
                            "mirror": False,
                        },
                    },
                    {
                        "node_id": "c_hop",
                        "animation_id": "builtin_expressive/action:jump_hop",
                        "label": "Joyful Hop",
                        "position": vpos(2),
                        "parameters": {"speed": 1.0, "mirror": False},
                    },
                    {
                        "node_id": "c_cheer",
                        "animation_id": "builtin_expressive/emote:cheer_celebrate",
                        "label": "Celebrate",
                        "position": vpos(3),
                        "parameters": {
                            "speed": 1.0,
                            "mirror": False,
                            "custom_parameters": {"pose_intensity": 1.2},
                        },
                    },
                    {
                        "node_id": "c_walk_couch",
                        "animation_id": "builtin_starter/locomotion:walk_casual",
                        "label": "Walk to Couch",
                        "position": vpos(4),
                        "parameters": {"speed": 1.0, "loop_count": 2, "mirror": False},
                    },
                    {
                        "node_id": "c_sit_talk",
                        "animation_id": "builtin_expressive/chair_sit:sit_talk",
                        "label": "Couch Dialogue",
                        "position": vpos(5),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 5.5,
                            "mirror": False,
                            "prop_anchor_target": {
                                "prop_id": "prop_couch",
                                "anchor_id": "seat_left",
                                "align_yaw": True,
                                "enable_contact_ik": True,
                            },
                        },
                    },
                ],
                "links": [
                    {"link_id": "l_c_1", "from_node_id": "c_stand", "to_node_id": "c_sync_walk", "allow_soft_override": False},
                    {"link_id": "l_c_2", "from_node_id": "c_sync_walk", "to_node_id": "c_hop", "allow_soft_override": False},
                    {"link_id": "l_c_3", "from_node_id": "c_hop", "to_node_id": "c_cheer", "allow_soft_override": False},
                    {"link_id": "l_c_4", "from_node_id": "c_cheer", "to_node_id": "c_walk_couch", "allow_soft_override": False},
                    {"link_id": "l_c_5", "from_node_id": "c_walk_couch", "to_node_id": "c_sit_talk", "allow_soft_override": False},
                ],
            },
            # Studio Bot Graph: Think -> Bow -> Energetic Run past Water Pool -> Ragdoll Tumble -> Stand Recovery -> Cheer
            {
                "schema_version": 1,
                "graph_id": "graph_bot",
                "entry_node_id": "b_think",
                "nodes": [
                    {
                        "node_id": "b_think",
                        "animation_id": "builtin_expressive/idle:think_ponder",
                        "label": "Analyze Stage",
                        "position": vpos(0),
                        "parameters": {"speed": 1.0, "duration_seconds": 2.4, "mirror": False},
                    },
                    {
                        "node_id": "b_bow",
                        "animation_id": "builtin_expressive/emote:bow_polite",
                        "label": "Formal Bow",
                        "position": vpos(1),
                        "parameters": {"speed": 1.0, "mirror": False},
                    },
                    {
                        "node_id": "b_run",
                        "animation_id": "builtin_starter/locomotion:run_energetic",
                        "label": "Poolside Dash",
                        "position": vpos(2),
                        "parameters": {
                            "speed": 1.0,
                            "loop_count": 1,
                            "mirror": False,
                            "custom_parameters": {"pose_intensity": 1.1, "torso_lean": 6.0},
                        },
                    },
                    {
                        "node_id": "b_stand",
                        "animation_id": "builtin_starter/idle:stand_relaxed",
                        "label": "Post-Ragdoll Recovery",
                        "position": vpos(3),
                        "parameters": {"speed": 1.0, "duration_seconds": 7.5, "mirror": False},
                    },
                    {
                        "node_id": "b_cheer",
                        "animation_id": "builtin_expressive/emote:cheer_celebrate",
                        "label": "Finale Cheer",
                        "position": vpos(4),
                        "parameters": {"speed": 1.0, "mirror": False},
                    },
                ],
                "links": [
                    {"link_id": "l_b_1", "from_node_id": "b_think", "to_node_id": "b_bow", "allow_soft_override": False},
                    {"link_id": "l_b_2", "from_node_id": "b_bow", "to_node_id": "b_run", "allow_soft_override": False},
                    {"link_id": "l_b_3", "from_node_id": "b_run", "to_node_id": "b_stand", "allow_soft_override": False},
                    {"link_id": "l_b_4", "from_node_id": "b_stand", "to_node_id": "b_cheer", "allow_soft_override": False},
                ],
            },
            # Mannequin Graph: Stand -> Mirrored Walk -> Auto-Bridged Accent Chair Sit -> Auto-Bridged Stand Up -> Cheer
            {
                "schema_version": 1,
                "graph_id": "graph_mannequin",
                "entry_node_id": "m_stand",
                "nodes": [
                    {
                        "node_id": "m_stand",
                        "animation_id": "builtin_starter/idle:stand_relaxed",
                        "label": "Stand",
                        "position": vpos(0),
                        "parameters": {"speed": 1.0, "duration_seconds": 1.8, "mirror": False},
                    },
                    {
                        "node_id": "m_walk",
                        "animation_id": "builtin_starter/locomotion:walk_casual",
                        "label": "Walk (Mirrored)",
                        "position": vpos(1),
                        "parameters": {"speed": 1.0, "loop_count": 1, "mirror": True},
                    },
                    {
                        "node_id": "m_sit",
                        "animation_id": "builtin_starter/chair_sit:sit_idle",
                        "label": "Accent Chair Sit",
                        "position": vpos(2),
                        "parameters": {
                            "speed": 1.0,
                            "duration_seconds": 3.4,
                            "mirror": False,
                            "prop_anchor_target": {
                                "prop_id": "prop_chair",
                                "anchor_id": "seat",
                                "align_yaw": True,
                                "enable_contact_ik": True,
                            },
                            "custom_parameters": {"posture": "upright", "head_turn": 15.0},
                        },
                    },
                    {
                        "node_id": "m_walk_out",
                        "animation_id": "builtin_starter/locomotion:walk_casual",
                        "label": "Stand Up & Step Out",
                        "position": vpos(3),
                        "parameters": {"speed": 1.0, "loop_count": 1, "mirror": False},
                    },
                    {
                        "node_id": "m_point",
                        "animation_id": "builtin_expressive/emote:point_forward",
                        "label": "Point to Finale",
                        "position": vpos(4),
                        "parameters": {"speed": 1.0, "mirror": False},
                    },
                    {
                        "node_id": "m_cheer",
                        "animation_id": "builtin_expressive/emote:cheer_celebrate",
                        "label": "Applaud Finale",
                        "position": vpos(5),
                        "parameters": {"speed": 1.0, "mirror": False},
                    },
                ],
                "links": [
                    {"link_id": "l_m_1", "from_node_id": "m_stand", "to_node_id": "m_walk", "allow_soft_override": False},
                    {"link_id": "l_m_2", "from_node_id": "m_walk", "to_node_id": "m_sit", "allow_soft_override": False},
                    {"link_id": "l_m_3", "from_node_id": "m_sit", "to_node_id": "m_walk_out", "allow_soft_override": False},
                    {"link_id": "l_m_4", "from_node_id": "m_walk_out", "to_node_id": "m_point", "allow_soft_override": False},
                    {"link_id": "l_m_5", "from_node_id": "m_point", "to_node_id": "m_cheer", "allow_soft_override": False},
                ],
            },
        ],
        # Multi-Character Synchronized Hand-Hold Walk (Hero + Companion with height-compensated Hand Contact IK!)
        "sync_groups": [
            {
                "sync_id": "sync_hand_hold",
                "label": "Hero & Companion Hand-Hold",
                "animation_id": "builtin_starter/locomotion:hand_hold_walk",
                "start_time": 1.65,
                "duration_seconds": 2.40,
                "blend_seconds": 0.30,
                "leader_character_track_id": "char_hero",
                "follower_character_track_id": "char_companion",
                "relative_offset": {"x": 0.62, "y": 0.0, "z": 0.0},
                "relative_yaw_degrees": 0.0,
                "enable_hand_contact_ik": True,
                "leader_contact_limb": "right_hand",
                "follower_contact_limb": "left_hand",
                "contact_height_ratio": 0.55,
                "return_to_track_after_sync": True,
            }
        ],
        # Props: Deformable Plush Couch + Deformable Accent Chair + Interactive Liquid Surface Pool
        "props": [
            {
                "prop_id": "prop_couch",
                "display_name": "Plush Studio Couch",
                "kind": "couch",
                "transform": {
                    "position": {"x": 0.0, "y": 0.0, "z": 2.35},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 180.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.28, "g": 0.36, "b": 0.48, "a": 1.0},
                "visible": True,
                "deformation": {
                    "enabled": True,
                    "preset": "plush_couch",
                    "mode": "auto",
                    "softness": 0.68,
                    "max_depth_meters": 0.12,
                    "contact_radius_meters": 0.34,
                    "rim_bulge_ratio": 0.28,
                    "falloff_sharpness": 1.8,
                    "reference_weight_kg": 70.0,
                    "weight_sensitivity": 0.72,
                    "recovery_seconds": 0.32,
                    "mesh_subdivisions": 24,
                    "use_character_weights": True,
                },
                "anchors": [
                    {
                        "anchor_id": "seat_left",
                        "label": "Left Seat",
                        "local_position": {"x": -0.42, "y": 0.0, "z": 0.08},
                        "local_yaw_degrees": 0.0,
                        "seat_height_meters": 0.44,
                    },
                    {
                        "anchor_id": "seat_right",
                        "label": "Right Seat",
                        "local_position": {"x": 0.42, "y": 0.0, "z": 0.08},
                        "local_yaw_degrees": 0.0,
                        "seat_height_meters": 0.44,
                    },
                ],
            },
            {
                "prop_id": "prop_chair",
                "display_name": "Studio Accent Chair",
                "kind": "chair",
                "transform": {
                    "position": {"x": 2.05, "y": 0.0, "z": 1.45},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": -135.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.60, "g": 0.40, "b": 0.25, "a": 1.0},
                "visible": True,
                "deformation": {
                    "enabled": True,
                    "preset": "firm_upholstery",
                    "mode": "auto",
                    "softness": 0.32,
                    "max_depth_meters": 0.05,
                    "contact_radius_meters": 0.28,
                    "rim_bulge_ratio": 0.16,
                    "falloff_sharpness": 2.2,
                    "reference_weight_kg": 70.0,
                    "weight_sensitivity": 0.55,
                    "recovery_seconds": 0.22,
                    "mesh_subdivisions": 16,
                    "use_character_weights": True,
                },
                "anchors": [
                    {
                        "anchor_id": "seat",
                        "label": "Seat",
                        "local_position": {"x": 0.0, "y": 0.0, "z": 0.04},
                        "local_yaw_degrees": 0.0,
                        "seat_height_meters": 0.46,
                    }
                ],
            },
            {
                "prop_id": "prop_pool",
                "display_name": "Reflection Pool",
                "kind": "liquid_surface",
                "transform": {
                    "position": {"x": -1.75, "y": 0.02, "z": 1.15},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 0.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.12, "g": 0.62, "b": 0.78, "a": 0.88},
                "visible": True,
                "liquid_surface": {
                    "preset": "clear_pool",
                    "width_meters": 2.1,
                    "depth_meters": 1.9,
                    "mesh_subdivisions": 48,
                    "wave_amplitude": 0.022,
                    "wave_frequency": 3.4,
                    "wave_speed": 1.4,
                    "wave_steepness": 0.32,
                    "shallow_color": {"r": 0.14, "g": 0.68, "b": 0.80, "a": 0.84},
                    "deep_color": {"r": 0.04, "g": 0.24, "b": 0.42, "a": 0.94},
                    "foam_color": {"r": 0.92, "g": 0.97, "b": 1.0, "a": 0.85},
                    "opacity": 0.84,
                    "roughness": 0.06,
                    "ior": 1.333,
                    "enable_character_ripples": True,
                    "ripple_strength": 0.055,
                    "ripple_radius_meters": 1.25,
                    "ripple_frequency": 10.5,
                    "ripple_speed": 4.2,
                },
            },
        ],
        # Director Assist Cinematic Camera Sequence
        "camera_track": {
            "track_id": "camera_main",
            "enabled": True,
            "shots": [
                {
                    "shot_id": "shot_establish",
                    "label": "Stage Reveal",
                    "start_time": 0.0,
                    "duration_seconds": 2.4,
                    "preset": "establishing_wide",
                    "target_character_track_id": "char_hero",
                    "target_bone": "chest",
                    "framing": "center",
                    "distance_override": 5.8,
                    "height_offset_override": 0.55,
                    "smoothing_seconds": 0.22,
                    "depth_of_field_enabled": False,
                },
                {
                    "shot_id": "shot_sync_track",
                    "label": "Hand-Hold & Wave Track",
                    "start_time": 2.4,
                    "duration_seconds": 3.1,
                    "preset": "medium_tracking",
                    "target_character_track_id": "char_hero",
                    "target_bone": "chest",
                    "framing": "left_third",
                    "smoothing_seconds": 0.20,
                    "depth_of_field_enabled": False,
                },
                {
                    "shot_id": "shot_companion_closeup",
                    "label": "Companion Hop & Cheer",
                    "start_time": 4.8,
                    "duration_seconds": 1.5,
                    "preset": "close_up_portrait",
                    "target_character_track_id": "char_companion",
                    "target_bone": "head",
                    "framing": "right_third",
                    "distance_override": 2.25,
                    "smoothing_seconds": 0.18,
                    "depth_of_field_enabled": True,
                },
                {
                    "shot_id": "shot_bot_ragdoll",
                    "label": "Bot Pool Dash & Ragdoll",
                    "start_time": 6.3,
                    "duration_seconds": 3.4,
                    "preset": "medium_tracking",
                    "target_character_track_id": "char_bot",
                    "target_bone": "hips",
                    "framing": "center",
                    "distance_override": 3.6,
                    "smoothing_seconds": 0.18,
                    "depth_of_field_enabled": False,
                },
                {
                    "shot_id": "shot_golden_finale",
                    "label": "Golden Couch Finale Orbit",
                    "start_time": 9.7,
                    "duration_seconds": 6.0,
                    "preset": "hero_orbit",
                    "target_character_track_id": "char_hero",
                    "target_bone": "chest",
                    "framing": "center",
                    "distance_override": 4.5,
                    "orbit_speed_degrees_per_second": 24.0,
                    "smoothing_seconds": 0.24,
                    "depth_of_field_enabled": True,
                },
            ],
        },
        # Lookbook Studio Preset Choreography (Real-Time PBR -> Anime Cel + Ink -> Golden Hour Rim!)
        "environment_track": {
            "track_id": "environment_main",
            "default_preset": "soft_studio_pbr",
            "cues": [
                {
                    "cue_id": "env_anime_cel",
                    "label": "Anime Cel Showcase",
                    "start_time": 5.5,
                    "transition_duration_seconds": 1.0,
                    "preset": "anime_cel_ink_outlines",
                },
                {
                    "cue_id": "env_golden_finale",
                    "label": "Golden Hour Finale",
                    "start_time": 11.3,
                    "transition_duration_seconds": 1.4,
                    "preset": "golden_hour_rim",
                },
            ],
        },
        # Audio-Driven Rhubarb Lip-Sync driving Hero's sculpted facial BlendShapes (`aa`/`ee`/`ou`)
        "audio_tracks": [
            {
                "track_id": "audio_dialogue",
                "name": "Hero Greeting (Lip-Sync)",
                "role": "dialogue",
                "volume": 0.9,
                "muted": False,
                "solo": False,
                "clips": [
                    {
                        "clip_id": "clip_wave_greeting",
                        "label": "Wave Greeting",
                        "asset_path": "audio/wave_greeting.wav",
                        "start_time": 1.85,
                        "duration_seconds": 1.60,
                        "trim_start_seconds": 0.0,
                        "volume": 1.0,
                        "fade_in_seconds": 0.05,
                        "fade_out_seconds": 0.10,
                        "target_character_track_id": "char_hero",
                        "lip_sync_mode": "rhubarb_json",
                        "lip_sync_data_path": "audio/wave_greeting.rhubarb.json",
                        "lip_sync_gain": 1.15,
                    }
                ],
            }
        ],
        # Custom Shaders (NextPass Fresnel Rim Glow on Studio Bot + subtle Cinematic Vignette post-process)
        "custom_shaders": [
            {
                "shader_id": "shader_bot_rim",
                "display_name": "Bot Cyan Rim Glow",
                "target_kind": "character",
                "target_id": "char_bot",
                "pass_mode": "next_pass_overlay",
                "enabled": True,
                "inline_shader_code": FRESNEL_RIM_SHADER,
                "uniform_values": {
                    "rim_intensity": {"type": "float", "float_value": 1.10},
                    "pulse_speed": {"type": "float", "float_value": 2.4},
                },
            },
            {
                "shader_id": "shader_studio_vignette",
                "display_name": "Subtle Studio Grade",
                "target_kind": "environment",
                "pass_mode": "post_process_screen",
                "enabled": True,
                "inline_shader_code": VIGNETTE_POST_SHADER,
                "uniform_values": {
                    "vignette_strength": {"type": "float", "float_value": 0.26},
                    "saturation": {"type": "float", "float_value": 1.06},
                },
            },
        ],
    }


def build_package_manifest() -> dict:
    return {
        "schema_version": 1,
        "format": "mrender",
        "bundle_mode": "reference_builtins_embed_custom",
        "saved_utc": "2026-12-15T18:00:00Z",
        "pack_references": [
            {
                "pack_id": "builtin_starter",
                "version": "1.0.0",
                "is_builtin": True,
            },
            {
                "pack_id": "builtin_expressive",
                "version": "1.0.0",
                "is_builtin": True,
            },
        ],
        "embedded_assets": [],
    }


def main() -> None:
    import sys
    assets_root = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (Path(__file__).resolve().parent.parent / "assets")
    out_path = assets_root / "examples" / "starter_demo.mrender"
    out_path.parent.mkdir(parents=True, exist_ok=True)

    project_json = json.dumps(build_demo_project(), indent=2) + "\n"
    manifest_json = json.dumps(build_package_manifest(), indent=2) + "\n"

    with zipfile.ZipFile(out_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("project.json", project_json)
        zf.writestr("package_manifest.json", manifest_json)

    print(f"Generated starter demo archive at: {out_path} ({out_path.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
