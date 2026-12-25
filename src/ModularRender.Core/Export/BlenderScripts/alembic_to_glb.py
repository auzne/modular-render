"""Modular Render: Alembic (.abc) liquid cache -> numbered .glb mesh sequence baker."""

import json
import os
import sys

import bpy

PROGRESS_MARKER_PREFIX = "[MR_ABC_FRAME]"
DEFAULT_CONFIG_JSON = "{}"


def load_config(argv: list[str]) -> dict[str, object]:
    if "--" not in argv:
        raise RuntimeError("Expected -- --config <config_json> or -- <input_abc> <output_dir>")

    args = argv[argv.index("--") + 1 :]
    if len(args) >= 2 and args[0] == "--config":
        with open(os.path.abspath(args[1]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) == 1 and args[0].lower().endswith(".json"):
        with open(os.path.abspath(args[0]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) >= 2:
        cfg = dict(json.loads(DEFAULT_CONFIG_JSON))
        cfg["input_abc"] = args[0]
        cfg["output_dir"] = args[1]
        return cfg

    raise RuntimeError("Expected -- --config <config_json> or -- <input_abc> <output_dir>")


def main() -> None:
    config = load_config(sys.argv)
    input_abc = os.path.abspath(str(config.get("input_abc", "")))
    output_dir = os.path.abspath(str(config.get("output_dir", "")))
    if not input_abc or not output_dir:
        raise RuntimeError("Both input_abc and output_dir must be specified.")

    max_frames = max(1, min(10000, int(config.get("max_frames", 600))))
    raw_prefix = str(config.get("file_prefix", "liquid_"))
    file_prefix = raw_prefix.replace("\0", "").replace("\r", "").replace("\n", "") or "liquid_"

    os.makedirs(output_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    bpy.ops.wm.alembic_import(filepath=input_abc, set_frame_range=True)

    f_start = int(scene.frame_start)
    f_end = min(int(scene.frame_end), f_start + max_frames - 1)
    if f_end < f_start:
        f_end = f_start
    total = (f_end - f_start) + 1

    for offset, frame_num in enumerate(range(f_start, f_end + 1), start=1):
        scene.frame_set(frame_num)
        bpy.context.view_layer.update()
        out_glb = os.path.join(output_dir, f"{file_prefix}{offset:06d}.glb")
        bpy.ops.export_scene.gltf(
            filepath=out_glb,
            export_format="GLB",
            use_selection=False,
            export_apply=True,
            export_animations=False,
            export_normals=True,
            export_materials="EXPORT",
        )
        print(f"{PROGRESS_MARKER_PREFIX} {offset}/{total}", flush=True)


if __name__ == "__main__":
    main()
