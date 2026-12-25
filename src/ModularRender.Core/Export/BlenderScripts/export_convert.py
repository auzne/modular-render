"""Modular Render: Headless Blender CLI 3D scene conversion bridge (GLB -> FBX/USD/glTF)."""

import json
import os
import sys

import bpy

DEFAULT_CONFIG_JSON = "{}"


def load_config(argv: list[str]) -> dict[str, object]:
    if "--" not in argv:
        raise RuntimeError("Expected -- --config <config_json> or -- <input_glb> <output_path>")

    args = argv[argv.index("--") + 1 :]
    if len(args) >= 2 and args[0] == "--config":
        with open(os.path.abspath(args[1]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) == 1 and args[0].lower().endswith(".json"):
        with open(os.path.abspath(args[0]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) >= 2:
        cfg = dict(json.loads(DEFAULT_CONFIG_JSON))
        cfg["input_glb"] = args[0]
        cfg["output_path"] = args[1]
        return cfg

    raise RuntimeError("Expected -- --config <config_json> or -- <input_glb> <output_path>")


def main() -> None:
    config = load_config(sys.argv)
    input_glb = os.path.abspath(str(config.get("input_glb", "")))
    output_path = os.path.abspath(str(config.get("output_path", "")))
    if not input_glb or not output_path:
        raise RuntimeError("Both input_glb and output_path must be specified.")

    fps = max(1, min(240, int(config.get("fps", 30))))
    target_format = str(config.get("format", "glb")).strip().lower()
    embed_textures = bool(config.get("embed_textures", True))
    path_mode = str(config.get("path_mode", "COPY" if embed_textures else "AUTO"))
    fbx_scale = float(config.get("fbx_scale", 1.0))

    os.makedirs(os.path.dirname(output_path) or ".", exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = fps
    bpy.ops.import_scene.gltf(filepath=input_glb)

    actions = [a for a in bpy.data.actions if a.frame_range[1] >= a.frame_range[0]]
    if actions:
        bpy.context.scene.frame_start = int(min(a.frame_range[0] for a in actions))
        bpy.context.scene.frame_end = max(
            bpy.context.scene.frame_start,
            int(max(a.frame_range[1] for a in actions)),
        )

    if target_format == "fbx":
        bpy.ops.export_scene.fbx(
            filepath=output_path,
            use_selection=False,
            global_scale=fbx_scale,
            bake_anim=True,
            bake_anim_use_all_bones=True,
            bake_anim_use_nla_strips=False,
            bake_anim_use_all_actions=False,
            bake_anim_force_startend_keying=True,
            add_leaf_bones=False,
            path_mode=path_mode,
            embed_textures=embed_textures,
        )
    elif target_format in ("usda", "usdz"):
        bpy.ops.wm.usd_export(
            filepath=output_path,
            selected_objects_only=False,
            export_animation=True,
            export_materials=True,
            export_textures=True,
            export_armatures=True,
            export_shapekeys=True,
        )
    elif target_format == "gltf":
        bpy.ops.export_scene.gltf(
            filepath=output_path,
            export_format="GLTF_SEPARATE",
            export_animations=True,
        )
    else:
        bpy.ops.export_scene.gltf(
            filepath=output_path,
            export_format="GLB",
            export_animations=True,
        )


if __name__ == "__main__":
    main()
