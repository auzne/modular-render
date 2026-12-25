#!/usr/bin/env python3
"""
Deterministic generator for Modular Render's CI golden-frame visual regression scene
(`golden_scene.mrender`).

Zero external pack dependencies: exercises the full 3D rendering and shader pipeline at 320x180:
  - Lookbook Studio PBR environment (`golden_hour_rim`) + sky + floor + directional 3-point lighting
  - Post-FX 3D Color Grading LUT (`teal_and_orange`) + smooth cinema vignette + bloom/exposure
  - Built-in procedural 3D Props (`table`, `chair`, `couch`)
  - Custom placed Point & Spot lights (`SceneLight`)
  - Custom `.gdshader` spatial Next-Pass Fresnel Rim shader on a 3D prop + full-screen `canvas_item` post-process
  - Deterministic manual keyframe camera + BeatPulse audio-reactive FOV, bloom, and shader uniform modulation
"""

from __future__ import annotations

import json
import sys
import zipfile
from pathlib import Path

FRESNEL_RIM_SHADER = """shader_type spatial;
render_mode blend_add, depth_draw_never, unshaded, cull_back;

uniform vec4 rim_color : source_color = vec4(0.18, 0.88, 1.0, 0.90);
uniform float rim_power : hint_range(0.5, 8.0, 0.1) = 2.4;
uniform float rim_intensity : hint_range(0.0, 4.0, 0.05) = 0.90;
uniform float u_time = 0.0;

void fragment() {
    float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float fresnel = pow(1.0 - ndotv, rim_power);
    ALBEDO = rim_color.rgb * rim_intensity;
    ALPHA = clamp(fresnel * rim_color.a, 0.0, 1.0);
}
"""

POST_GRADE_SHADER = """shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
uniform float vignette_strength : hint_range(0.0, 1.5, 0.05) = 0.22;
uniform float vignette_softness : hint_range(0.1, 1.5, 0.05) = 0.70;
uniform float saturation : hint_range(0.0, 2.0, 0.05) = 1.08;
uniform float u_audio_beat = 0.0;

void fragment() {
    vec4 col = texture(screen_texture, SCREEN_UV);
    vec3 rgb = col.rgb;
    float luma = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
    rgb = mix(vec3(luma), rgb, saturation + (u_audio_beat * 0.08));
    vec2 centered = SCREEN_UV - vec2(0.5);
    float vig = smoothstep(0.76, 0.76 - vignette_softness, length(centered));
    rgb *= mix(1.0 - clamp(vignette_strength, 0.0, 1.0), 1.0, vig);
    COLOR = vec4(clamp(rgb, 0.0, 1.0), col.a);
}
"""


def build_golden_project() -> dict:
    return {
        "schema_version": 1,
        "project_id": "ci_golden_visual_regression",
        "name": "CI Golden Visual Regression",
        "frame_rate": 10,
        "duration_override_seconds": 0.5,
        "character_tracks": [],
        "character_graphs": [],
        "camera_track": {
            "track_id": "camera_main",
            "enabled": True,
            "shots": [
                {
                    "shot_id": "shot_golden_cam",
                    "label": "Golden Hero Frame",
                    "start_time": 0.0,
                    "duration_seconds": 0.5,
                    "preset": "manual_keyframes",
                    "fov_degrees_override": 46.0,
                    "depth_of_field_enabled": False,
                    "keyframes": [
                        {
                            "local_time_seconds": 0.0,
                            "position": {"x": 2.45, "y": 1.85, "z": 3.25},
                            "look_at_target": {"x": 0.0, "y": 0.68, "z": -0.15},
                            "fov_degrees": 46.0,
                            "roll_degrees": 0.0,
                            "interpolation": "hold",
                        }
                    ],
                    "fov_audio_reactive": {
                        "Mode": "BeatPulse",
                        "MinOutput": 0.0,
                        "MaxOutput": -3.5,
                        "Threshold": 0.0,
                        "BeatDecaySeconds": 0.25,
                        "Enabled": True,
                    },
                }
            ],
        },
        "environment_track": {
            "track_id": "environment_main",
            "default_preset": "golden_hour_rim",
            "cues": [],
            "post_fx": {
                "lut_preset": "teal_and_orange",
                "lut_intensity": 0.55,
                "exposure_override": 1.05,
                "bloom_intensity_override": 0.35,
                "bloom_threshold": 0.90,
                "vignette_intensity": 0.24,
                "vignette_softness": 0.50,
                "bloom_audio_reactive": {
                    "Mode": "BeatPulse",
                    "MinOutput": 0.0,
                    "MaxOutput": 0.30,
                    "Threshold": 0.0,
                    "BeatDecaySeconds": 0.25,
                    "Enabled": True,
                },
            },
        },
        "audio_tracks": [],
        "props": [
            {
                "prop_id": "prop_table",
                "display_name": "Golden Table",
                "kind": "table",
                "transform": {
                    "position": {"x": 0.0, "y": 0.0, "z": 0.0},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 18.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.62, "g": 0.42, "b": 0.26, "a": 1.0},
                "visible": True,
            },
            {
                "prop_id": "prop_chair",
                "display_name": "Accent Chair",
                "kind": "chair",
                "transform": {
                    "position": {"x": -1.15, "y": 0.0, "z": 0.45},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 52.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.80, "g": 0.24, "b": 0.22, "a": 1.0},
                "visible": True,
            },
            {
                "prop_id": "prop_couch",
                "display_name": "Studio Couch",
                "kind": "couch",
                "transform": {
                    "position": {"x": 0.15, "y": 0.0, "z": -1.45},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": -12.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.22, "g": 0.44, "b": 0.56, "a": 1.0},
                "visible": True,
            },
        ],
        "sceneries": [],
        "sync_groups": [],
        "timeline_markers": [
            {
                "marker_id": "beat_0",
                "time_seconds": 0.0,
                "label": "Golden Beat",
            }
        ],
        "lights": [
            {
                "light_id": "light_cyan_point",
                "display_name": "Cyan Fill Point",
                "kind": "point",
                "enabled": True,
                "transform": {
                    "position": {"x": 1.25, "y": 1.55, "z": 1.15},
                    "pitch_degrees": 0.0,
                    "yaw_degrees": 0.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 0.18, "g": 0.85, "b": 1.0, "a": 1.0},
                "energy": 4.2,
                "range": 10.0,
                "attenuation": 1.2,
                "cast_shadows": False,
            },
            {
                "light_id": "light_warm_spot",
                "display_name": "Warm Key Spot",
                "kind": "spot",
                "enabled": True,
                "transform": {
                    "position": {"x": -1.7, "y": 2.5, "z": 1.6},
                    "pitch_degrees": -42.0,
                    "yaw_degrees": -40.0,
                    "roll_degrees": 0.0,
                    "scale": 1.0,
                },
                "color": {"r": 1.0, "g": 0.80, "b": 0.45, "a": 1.0},
                "energy": 5.5,
                "range": 14.0,
                "attenuation": 1.1,
                "cast_shadows": True,
                "spot_angle_degrees": 38.0,
                "spot_attenuation": 1.2,
            },
        ],
        "custom_shaders": [
            {
                "shader_id": "shader_table_rim",
                "display_name": "Table Cyan Rim",
                "target_kind": "prop",
                "target_id": "prop_table",
                "pass_mode": "next_pass_overlay",
                "enabled": True,
                "inline_shader_code": FRESNEL_RIM_SHADER,
                "uniform_values": {
                    "rim_intensity": {"type": "float", "float_value": 0.90},
                },
                "audio_reactive_uniforms": {
                    "rim_intensity": {
                        "Mode": "BeatPulse",
                        "MinOutput": 0.0,
                        "MaxOutput": 0.65,
                        "Threshold": 0.0,
                        "BeatDecaySeconds": 0.25,
                        "Enabled": True,
                    }
                },
            },
            {
                "shader_id": "shader_post_grade",
                "display_name": "Golden Post Grade",
                "target_kind": "environment",
                "target_id": "environment",
                "pass_mode": "post_process_screen",
                "enabled": True,
                "inline_shader_code": POST_GRADE_SHADER,
                "uniform_values": {
                    "vignette_strength": {"type": "float", "float_value": 0.22},
                    "saturation": {"type": "float", "float_value": 1.08},
                },
            },
        ],
    }


def build_package_manifest() -> dict:
    return {
        "schema_version": 1,
        "format": "mrender",
        "bundle_mode": "reference_builtins_embed_custom",
        "saved_utc": "2026-12-25T18:00:00Z",
        "pack_references": [],
        "embedded_assets": [],
    }


def main() -> None:
    out_path = (
        Path(sys.argv[1]).resolve()
        if len(sys.argv) > 1
        else Path(__file__).resolve().parent / "golden_scene.mrender"
    )
    out_path.parent.mkdir(parents=True, exist_ok=True)

    project_json = json.dumps(build_golden_project(), indent=2) + "\n"
    manifest_json = json.dumps(build_package_manifest(), indent=2) + "\n"

    with zipfile.ZipFile(out_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("project.json", project_json)
        zf.writestr("package_manifest.json", manifest_json)

    print(f"Generated golden scene archive at: {out_path} ({out_path.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
