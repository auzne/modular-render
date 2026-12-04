#!/usr/bin/env python3
"""
Generates additional CC0 1.0 built-in character models and the `studio-expressive`
modular animation pack for Modular Render (Phase 3 — Step 3.3).

All generated assets are dedicated to the public domain under CC0 1.0 (see ASSETS_LICENSE.md).
"""

from __future__ import annotations

import json
import math
import struct
from pathlib import Path
from typing import Dict, List, Tuple

from generate_starter_pack import (
    BONES,
    BONE_INDEX,
    BinaryBufferBuilder,
    PoseDict,
    append_box,
    build_animation_glb,
    write_glb,
)


def _compute_scaled_world(
    bone_offsets: List[Tuple[str, str | None, Tuple[float, float, float]]],
) -> Dict[str, Tuple[float, float, float]]:
    world: Dict[str, Tuple[float, float, float]] = {}
    for name, parent, offset in bone_offsets:
        if parent is None:
            world[name] = offset
        else:
            px, py, pz = world[parent]
            world[name] = (px + offset[0], py + offset[1], pz + offset[2])
    return world


def build_variant_humanoid_glb(
    output_path: Path,
    scene_name: str,
    bone_offsets: List[Tuple[str, str | None, Tuple[float, float, float]]],
    parts: List[Tuple[str, Tuple[float, float, float], Tuple[float, float, float], int]],
    materials: List[dict],
) -> None:
    world = _compute_scaled_world(bone_offsets)
    buf = BinaryBufferBuilder()

    children_map: Dict[int, List[int]] = {i: [] for i in range(len(bone_offsets))}
    index_map = {name: i for i, (name, _, _) in enumerate(bone_offsets)}
    for idx, (_, parent, _) in enumerate(bone_offsets):
        if parent is not None:
            children_map[index_map[parent]].append(idx)

    nodes: List[dict] = []
    for idx, (name, _, offset) in enumerate(bone_offsets):
        node: dict = {
            "name": name,
            "translation": [float(offset[0]), float(offset[1]), float(offset[2])],
            "rotation": [0.0, 0.0, 0.0, 1.0],
        }
        if children_map[idx]:
            node["children"] = children_map[idx]
        nodes.append(node)

    joint_indices = list(range(len(bone_offsets)))
    primitives: List[dict] = []
    for mat_idx in range(len(materials)):
        positions: List[Tuple[float, float, float]] = []
        normals: List[Tuple[float, float, float]] = []
        joints: List[Tuple[int, int, int, int]] = []
        weights: List[Tuple[float, float, float, float]] = []
        indices: List[int] = []

        for bone_name, local_c, size, p_mat in parts:
            if p_mat != mat_idx:
                continue
            bx, by, bz = world[bone_name]
            append_box(
                positions,
                normals,
                joints,
                weights,
                indices,
                center=(bx + local_c[0], by + local_c[1], bz + local_c[2]),
                size=size,
                bone_idx=index_map[bone_name],
            )

        if not positions:
            continue

        min_pos = [min(p[i] for p in positions) for i in range(3)]
        max_pos = [max(p[i] for p in positions) for i in range(3)]

        pos_acc = buf.add_accessor(
            b"".join(struct.pack("<fff", *p) for p in positions),
            5126, "VEC3", len(positions), 34962, min_pos, max_pos,
        )
        norm_acc = buf.add_accessor(
            b"".join(struct.pack("<fff", *n) for n in normals),
            5126, "VEC3", len(normals), 34962,
        )
        joint_acc = buf.add_accessor(
            b"".join(struct.pack("<HHHH", *j) for j in joints),
            5123, "VEC4", len(joints), 34962,
        )
        weight_acc = buf.add_accessor(
            b"".join(struct.pack("<ffff", *w) for w in weights),
            5126, "VEC4", len(weights), 34962,
        )
        idx_acc = buf.add_accessor(
            b"".join(struct.pack("<H", i) for i in indices),
            5123, "SCALAR", len(indices), 34963, [0], [max(indices)],
        )

        primitives.append(
            {
                "attributes": {
                    "POSITION": pos_acc,
                    "NORMAL": norm_acc,
                    "JOINTS_0": joint_acc,
                    "WEIGHTS_0": weight_acc,
                },
                "indices": idx_acc,
                "material": mat_idx,
            }
        )

    ibm_bytes = bytearray()
    for name, _, _ in bone_offsets:
        wx, wy, wz = world[name]
        ibm_bytes.extend(
            struct.pack(
                "<16f",
                1.0, 0.0, 0.0, 0.0,
                0.0, 1.0, 0.0, 0.0,
                0.0, 0.0, 1.0, 0.0,
                -wx, -wy, -wz, 1.0,
            )
        )
    ibm_acc = buf.add_accessor(bytes(ibm_bytes), 5126, "MAT4", len(bone_offsets))

    mesh_node_idx = len(nodes)
    nodes.append({"name": f"{scene_name}Mesh", "mesh": 0, "skin": 0})
    char_root_idx = len(nodes)
    nodes.append({"name": scene_name, "children": [0, mesh_node_idx]})

    gltf = {
        "asset": {
            "version": "2.0",
            "generator": "modular-render library asset generator (CC0 1.0)",
        },
        "scene": 0,
        "scenes": [{"name": f"{scene_name}Scene", "nodes": [char_root_idx]}],
        "nodes": nodes,
        "meshes": [{"name": f"{scene_name}Mesh", "primitives": primitives}],
        "skins": [
            {
                "name": "HumanoidSkeleton",
                "inverseBindMatrices": ibm_acc,
                "skeleton": 0,
                "joints": joint_indices,
            }
        ],
        "materials": materials,
        "buffers": [{"byteLength": len(buf.data)}],
        "bufferViews": buf.buffer_views,
        "accessors": buf.accessors,
    }
    write_glb(output_path, gltf, bytes(buf.data))


def generate_additional_characters(starter_root: Path) -> None:
    chars_dir = starter_root / "characters"
    chars_dir.mkdir(parents=True, exist_ok=True)

    # 1. Stylized Hero (athletic taller silhouette, cobalt/cream/gold)
    hero_bones: List[Tuple[str, str | None, Tuple[float, float, float]]] = [
        ("Root", None, (0.0, 0.0, 0.0)),
        ("Hips", "Root", (0.0, 1.00, 0.0)),
        ("Spine", "Hips", (0.0, 0.15, 0.0)),
        ("Chest", "Spine", (0.0, 0.26, 0.0)),
        ("Neck", "Chest", (0.0, 0.19, 0.0)),
        ("Head", "Neck", (0.0, 0.10, 0.0)),
        ("LeftShoulder", "Chest", (0.10, 0.15, 0.0)),
        ("LeftUpperArm", "LeftShoulder", (0.12, -0.02, 0.0)),
        ("LeftLowerArm", "LeftUpperArm", (0.0, -0.30, 0.0)),
        ("LeftHand", "LeftLowerArm", (0.0, -0.26, 0.0)),
        ("RightShoulder", "Chest", (-0.10, 0.15, 0.0)),
        ("RightUpperArm", "RightShoulder", (-0.12, -0.02, 0.0)),
        ("RightLowerArm", "RightUpperArm", (0.0, -0.30, 0.0)),
        ("RightHand", "RightLowerArm", (0.0, -0.26, 0.0)),
        ("LeftUpperLeg", "Hips", (0.105, -0.04, 0.0)),
        ("LeftLowerLeg", "LeftUpperLeg", (0.0, -0.46, 0.0)),
        ("LeftFoot", "LeftLowerLeg", (0.0, -0.44, 0.0)),
        ("RightUpperLeg", "Hips", (-0.105, -0.04, 0.0)),
        ("RightLowerLeg", "RightUpperLeg", (0.0, -0.46, 0.0)),
        ("RightFoot", "RightLowerLeg", (0.0, -0.44, 0.0)),
    ]
    hero_parts = [
        ("Hips", (0.0, 0.01, 0.0), (0.27, 0.14, 0.17), 2),
        ("Spine", (0.0, 0.09, 0.0), (0.24, 0.20, 0.16), 0),
        ("Chest", (0.0, 0.09, 0.0), (0.35, 0.22, 0.21), 1),
        ("Chest", (0.0, 0.10, 0.11), (0.16, 0.07, 0.025), 2),
        ("Neck", (0.0, 0.05, 0.0), (0.09, 0.10, 0.09), 0),
        ("Head", (0.0, 0.11, 0.0), (0.20, 0.23, 0.21), 0),
        ("Head", (0.0, 0.17, -0.01), (0.22, 0.09, 0.23), 1),  # stylized hair crest
        ("Head", (0.0, 0.11, 0.11), (0.14, 0.045, 0.02), 2),
        ("LeftShoulder", (0.06, 0.01, 0.0), (0.14, 0.11, 0.12), 1),
        ("LeftUpperArm", (0.0, -0.15, 0.0), (0.095, 0.29, 0.095), 0),
        ("LeftLowerArm", (0.0, -0.13, 0.0), (0.085, 0.25, 0.085), 1),
        ("LeftHand", (0.0, -0.06, 0.01), (0.065, 0.11, 0.08), 2),
        ("RightShoulder", (-0.06, 0.01, 0.0), (0.14, 0.11, 0.12), 1),
        ("RightUpperArm", (0.0, -0.15, 0.0), (0.095, 0.29, 0.095), 0),
        ("RightLowerArm", (0.0, -0.13, 0.0), (0.085, 0.25, 0.085), 1),
        ("RightHand", (0.0, -0.06, 0.01), (0.065, 0.11, 0.08), 2),
        ("LeftUpperLeg", (0.0, -0.23, 0.0), (0.12, 0.45, 0.125), 0),
        ("LeftLowerLeg", (0.0, -0.22, 0.0), (0.10, 0.43, 0.11), 1),
        ("LeftFoot", (0.0, -0.03, 0.06), (0.10, 0.065, 0.22), 2),
        ("RightUpperLeg", (0.0, -0.23, 0.0), (0.12, 0.45, 0.125), 0),
        ("RightLowerLeg", (0.0, -0.22, 0.0), (0.10, 0.43, 0.11), 1),
        ("RightFoot", (0.0, -0.03, 0.06), (0.10, 0.065, 0.22), 2),
    ]
    hero_mats = [
        {"name": "HeroCream", "pbrMetallicRoughness": {"baseColorFactor": [0.92, 0.90, 0.85, 1.0], "metallicFactor": 0.02, "roughnessFactor": 0.55}},
        {"name": "HeroCobalt", "pbrMetallicRoughness": {"baseColorFactor": [0.16, 0.36, 0.72, 1.0], "metallicFactor": 0.10, "roughnessFactor": 0.42}},
        {"name": "HeroGold", "pbrMetallicRoughness": {"baseColorFactor": [0.88, 0.68, 0.22, 1.0], "metallicFactor": 0.35, "roughnessFactor": 0.32}},
    ]
    build_variant_humanoid_glb(chars_dir / "stylized_hero.glb", "StylizedHero", hero_bones, hero_parts, hero_mats)

    # 2. Compact Companion (stylized shorter proportions, warm coral/slate)
    comp_bones: List[Tuple[str, str | None, Tuple[float, float, float]]] = [
        ("Root", None, (0.0, 0.0, 0.0)),
        ("Hips", "Root", (0.0, 0.72, 0.0)),
        ("Spine", "Hips", (0.0, 0.11, 0.0)),
        ("Chest", "Spine", (0.0, 0.18, 0.0)),
        ("Neck", "Chest", (0.0, 0.14, 0.0)),
        ("Head", "Neck", (0.0, 0.08, 0.0)),
        ("LeftShoulder", "Chest", (0.07, 0.11, 0.0)),
        ("LeftUpperArm", "LeftShoulder", (0.09, -0.02, 0.0)),
        ("LeftLowerArm", "LeftUpperArm", (0.0, -0.21, 0.0)),
        ("LeftHand", "LeftLowerArm", (0.0, -0.19, 0.0)),
        ("RightShoulder", "Chest", (-0.07, 0.11, 0.0)),
        ("RightUpperArm", "RightShoulder", (-0.09, -0.02, 0.0)),
        ("RightLowerArm", "RightUpperArm", (0.0, -0.21, 0.0)),
        ("RightHand", "RightLowerArm", (0.0, -0.19, 0.0)),
        ("LeftUpperLeg", "Hips", (0.085, -0.03, 0.0)),
        ("LeftLowerLeg", "LeftUpperLeg", (0.0, -0.33, 0.0)),
        ("LeftFoot", "LeftLowerLeg", (0.0, -0.31, 0.0)),
        ("RightUpperLeg", "Hips", (-0.085, -0.03, 0.0)),
        ("RightLowerLeg", "RightUpperLeg", (0.0, -0.33, 0.0)),
        ("RightFoot", "RightLowerLeg", (0.0, -0.31, 0.0)),
    ]
    comp_parts = [
        ("Hips", (0.0, 0.01, 0.0), (0.23, 0.12, 0.16), 1),
        ("Spine", (0.0, 0.07, 0.0), (0.21, 0.15, 0.15), 1),
        ("Chest", (0.0, 0.07, 0.0), (0.25, 0.17, 0.17), 0),
        ("Neck", (0.0, 0.04, 0.0), (0.08, 0.08, 0.08), 0),
        ("Head", (0.0, 0.13, 0.0), (0.25, 0.25, 0.24), 0),  # expressive larger stylized head
        ("Head", (0.0, 0.13, 0.125), (0.16, 0.06, 0.02), 2),
        ("LeftShoulder", (0.04, 0.0, 0.0), (0.09, 0.08, 0.09), 1),
        ("LeftUpperArm", (0.0, -0.105, 0.0), (0.08, 0.20, 0.08), 0),
        ("LeftLowerArm", (0.0, -0.095, 0.0), (0.07, 0.18, 0.07), 0),
        ("LeftHand", (0.0, -0.05, 0.01), (0.06, 0.09, 0.07), 1),
        ("RightShoulder", (-0.04, 0.0, 0.0), (0.09, 0.08, 0.09), 1),
        ("RightUpperArm", (0.0, -0.105, 0.0), (0.08, 0.20, 0.08), 0),
        ("RightLowerArm", (0.0, -0.095, 0.0), (0.07, 0.18, 0.07), 0),
        ("RightHand", (0.0, -0.05, 0.01), (0.06, 0.09, 0.07), 1),
        ("LeftUpperLeg", (0.0, -0.165, 0.0), (0.10, 0.32, 0.105), 1),
        ("LeftLowerLeg", (0.0, -0.155, 0.0), (0.085, 0.30, 0.09), 0),
        ("LeftFoot", (0.0, -0.025, 0.045), (0.09, 0.055, 0.17), 2),
        ("RightUpperLeg", (0.0, -0.165, 0.0), (0.10, 0.32, 0.105), 1),
        ("RightLowerLeg", (0.0, -0.155, 0.0), (0.085, 0.30, 0.09), 0),
        ("RightFoot", (0.0, -0.025, 0.045), (0.09, 0.055, 0.17), 2),
    ]
    comp_mats = [
        {"name": "CompanionWarm", "pbrMetallicRoughness": {"baseColorFactor": [0.95, 0.87, 0.80, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.62}},
        {"name": "CompanionCoral", "pbrMetallicRoughness": {"baseColorFactor": [0.88, 0.42, 0.36, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.48}},
        {"name": "CompanionSlate", "pbrMetallicRoughness": {"baseColorFactor": [0.16, 0.20, 0.27, 1.0], "metallicFactor": 0.15, "roughnessFactor": 0.30}},
    ]
    build_variant_humanoid_glb(chars_dir / "chibi_companion.glb", "CompactCompanion", comp_bones, comp_parts, comp_mats)

    # 3. Articulated Studio Bot (graphite/amber/cyan geometric mannequin)
    bot_parts = [
        ("Hips", (0.0, 0.01, 0.0), (0.28, 0.15, 0.19), 0),
        ("Spine", (0.0, 0.09, 0.0), (0.21, 0.18, 0.15), 1),
        ("Chest", (0.0, 0.09, 0.0), (0.34, 0.22, 0.22), 0),
        ("Chest", (0.0, 0.10, 0.115), (0.12, 0.08, 0.025), 2),  # glowing cyan core panel
        ("Neck", (0.0, 0.05, 0.0), (0.10, 0.10, 0.10), 1),
        ("Head", (0.0, 0.11, 0.0), (0.22, 0.20, 0.22), 0),
        ("Head", (0.0, 0.12, 0.115), (0.18, 0.06, 0.02), 2),  # cyan optical visor
        ("LeftShoulder", (0.06, 0.02, 0.0), (0.14, 0.12, 0.13), 1),
        ("LeftUpperArm", (0.0, -0.14, 0.0), (0.095, 0.26, 0.095), 0),
        ("LeftLowerArm", (0.0, -0.125, 0.0), (0.085, 0.24, 0.085), 0),
        ("LeftHand", (0.0, -0.06, 0.01), (0.07, 0.11, 0.085), 1),
        ("RightShoulder", (-0.06, 0.02, 0.0), (0.14, 0.12, 0.13), 1),
        ("RightUpperArm", (0.0, -0.14, 0.0), (0.095, 0.26, 0.095), 0),
        ("RightLowerArm", (0.0, -0.125, 0.0), (0.085, 0.24, 0.085), 0),
        ("RightHand", (0.0, -0.06, 0.01), (0.07, 0.11, 0.085), 1),
        ("LeftUpperLeg", (0.0, -0.215, 0.0), (0.125, 0.41, 0.13), 0),
        ("LeftLowerLeg", (0.0, -0.205, 0.0), (0.105, 0.39, 0.115), 0),
        ("LeftFoot", (0.0, -0.03, 0.055), (0.11, 0.07, 0.22), 1),
        ("RightUpperLeg", (0.0, -0.215, 0.0), (0.125, 0.41, 0.13), 0),
        ("RightLowerLeg", (0.0, -0.205, 0.0), (0.105, 0.39, 0.115), 0),
        ("RightFoot", (0.0, -0.03, 0.055), (0.11, 0.07, 0.22), 1),
    ]
    bot_mats = [
        {"name": "BotGraphite", "pbrMetallicRoughness": {"baseColorFactor": [0.24, 0.27, 0.32, 1.0], "metallicFactor": 0.45, "roughnessFactor": 0.38}},
        {"name": "BotAmber", "pbrMetallicRoughness": {"baseColorFactor": [0.90, 0.60, 0.16, 1.0], "metallicFactor": 0.30, "roughnessFactor": 0.35}},
        {"name": "BotCyanCore", "pbrMetallicRoughness": {"baseColorFactor": [0.18, 0.85, 0.94, 1.0], "metallicFactor": 0.10, "roughnessFactor": 0.18}},
    ]
    build_variant_humanoid_glb(chars_dir / "studio_robot.glb", "StudioBot", BONES, bot_parts, bot_mats)

    # Update starter-humanoid manifest.json to declare all 4 built-in CC0 characters cleanly
    manifest_path = starter_root / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["characters"] = [
        {
            "character_id": "humanoid_mannequin",
            "display_name": "Studio Mannequin",
            "file": "characters/humanoid_mannequin.glb",
            "description": "Balanced CC0 humanoid reference mannequin on SkeletonProfileHumanoid.",
            "tags": ["mannequin", "balanced", "starter"],
            "default_scale": 1.0,
        },
        {
            "character_id": "stylized_hero",
            "display_name": "Stylized Hero",
            "file": "characters/stylized_hero.glb",
            "description": "Athletic taller stylized humanoid with cobalt/cream/gold blocking.",
            "tags": ["stylized", "hero", "tall"],
            "default_scale": 1.0,
        },
        {
            "character_id": "chibi_companion",
            "display_name": "Compact Companion",
            "file": "characters/chibi_companion.glb",
            "description": "Compact stylized companion ideal for retargeting and height-compensated IK.",
            "tags": ["stylized", "compact", "companion"],
            "default_scale": 1.0,
        },
        {
            "character_id": "studio_robot",
            "display_name": "Studio Bot",
            "file": "characters/studio_robot.glb",
            "description": "Articulated geometric robotics mannequin with cyan optical visor.",
            "tags": ["robot", "scifi", "metallic"],
            "default_scale": 1.0,
        },
    ]
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


# --- Expressive & Athletic Animation Pose Generators ---

def _env(u: float, ramp: float = 0.22) -> float:
    if u < ramp:
        t = u / ramp
        return t * t * (3.0 - 2.0 * t)
    if u > 1.0 - ramp:
        t = (1.0 - u) / ramp
        return t * t * (3.0 - 2.0 * t)
    return 1.0


def pose_cheer_celebrate(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    e = _env(u, 0.20)
    pump = math.sin(2.0 * math.pi * 2.0 * u)
    return (
        (0.0, 0.025 * abs(pump) * e, 0.0),
        {
            "Spine": (-0.06 * e, 0.0, 0.0),
            "Chest": (-0.08 * e, 0.0, 0.04 * pump * e),
            "Head": (-0.12 * e, 0.0, 0.0),
            "LeftUpperArm": (-2.45 * e + 0.16 * pump * e, 0.0, 0.32 * e),
            "LeftLowerArm": (-0.28 * e - 0.14 * pump * e, 0.0, 0.0),
            "RightUpperArm": (-2.45 * e - 0.16 * pump * e, 0.0, -0.32 * e),
            "RightLowerArm": (-0.28 * e + 0.14 * pump * e, 0.0, 0.0),
        },
    )


def pose_nod_agree(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    e = _env(u, 0.18)
    nod = math.sin(2.0 * math.pi * 2.0 * u)
    return (
        (0.0, 0.0, 0.0),
        {
            "Spine": (0.04 * e, 0.0, 0.0),
            "Neck": (0.10 * nod * e, 0.0, 0.0),
            "Head": (0.28 * nod * e + 0.06 * e, 0.0, 0.0),
        },
    )


def pose_point_forward(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    e = _env(u, 0.24)
    steady = math.sin(2.0 * math.pi * u) * 0.03
    return (
        (0.0, 0.0, 0.0),
        {
            "Spine": (0.04 * e, 0.14 * e, 0.0),
            "Chest": (0.04 * e, 0.12 * e, 0.0),
            "Head": (-0.03 * e, -0.14 * e, 0.0),
            "RightUpperArm": (-1.42 * e + steady * e, 0.08 * e, -0.06 * e),
            "RightLowerArm": (-0.12 * e, 0.0, 0.0),
            "RightHand": (0.06 * e, 0.0, 0.0),
        },
    )


def pose_bow_polite(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    e = _env(u, 0.30)
    return (
        (0.0, -0.04 * e, 0.02 * e),
        {
            "Hips": (0.16 * e, 0.0, 0.0),
            "Spine": (0.34 * e, 0.0, 0.0),
            "Chest": (0.28 * e, 0.0, 0.0),
            "Neck": (0.16 * e, 0.0, 0.0),
            "Head": (0.18 * e, 0.0, 0.0),
            "LeftUpperArm": (0.12 * e, 0.0, 0.08 * e),
            "RightUpperArm": (0.12 * e, 0.0, -0.08 * e),
            "LeftUpperLeg": (-0.16 * e, 0.0, 0.0),
            "RightUpperLeg": (-0.16 * e, 0.0, 0.0),
            "LeftLowerLeg": (0.12 * e, 0.0, 0.0),
            "RightLowerLeg": (0.12 * e, 0.0, 0.0),
        },
    )


def pose_jog_main(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    phase = 2.0 * math.pi * u
    s = math.sin(phase)
    bounce = -0.035 + 0.045 * abs(math.sin(phase))
    l_knee = max(0.0, -s) * 0.92 + 0.14
    r_knee = max(0.0, s) * 0.92 + 0.14
    return (
        (0.0, bounce, 0.0),
        {
            "Hips": (0.08, 0.10 * s, 0.03 * s),
            "Spine": (0.09, -0.10 * s, 0.0),
            "Chest": (0.06, -0.12 * s, 0.0),
            "Head": (-0.08, 0.06 * s, 0.0),
            "LeftUpperLeg": (0.58 * s - 0.10, 0.0, 0.0),
            "LeftLowerLeg": (l_knee, 0.0, 0.0),
            "LeftFoot": (-0.22 * s, 0.0, 0.0),
            "RightUpperLeg": (-0.58 * s - 0.10, 0.0, 0.0),
            "RightLowerLeg": (r_knee, 0.0, 0.0),
            "RightFoot": (0.22 * s, 0.0, 0.0),
            "LeftUpperArm": (-0.52 * s, 0.0, 0.08),
            "LeftLowerArm": (-1.15, 0.0, 0.0),
            "RightUpperArm": (0.52 * s, 0.0, -0.08),
            "RightLowerArm": (-1.15, 0.0, 0.0),
        },
    )


def pose_jog_enter(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    t = u * u * (3.0 - 2.0 * u)
    h, eulers = pose_jog_main(0.0)
    return (
        (h[0] * t, h[1] * t, h[2] * t),
        {k: (v[0] * t, v[1] * t, v[2] * t) for k, v in eulers.items()},
    )


def pose_jog_exit(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    return pose_jog_enter(1.0 - u)


def pose_jump_hop(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    # 0..0.25 crouch anticipation, 0.25..0.72 airborne arc, 0.72..1.0 soft landing
    if u < 0.25:
        t = math.sin((u / 0.25) * math.pi * 0.5)
        hips_y = -0.16 * t
        knee = 0.65 * t
        hip_x = -0.35 * t
        arm_x = 0.45 * t
    elif u < 0.72:
        air_u = (u - 0.25) / 0.47
        arc = math.sin(air_u * math.pi)
        hips_y = -0.16 * (1.0 - arc) + 0.34 * arc
        knee = 0.40 * arc
        hip_x = -0.22 * arc
        arm_x = -1.65 * arc
    else:
        land_u = (u - 0.72) / 0.28
        absorb = math.sin(land_u * math.pi)
        hips_y = -0.14 * absorb
        knee = 0.55 * absorb
        hip_x = -0.28 * absorb
        arm_x = 0.30 * absorb

    return (
        (0.0, hips_y, 0.0),
        {
            "Spine": (-hip_x * 0.5, 0.0, 0.0),
            "LeftUpperLeg": (hip_x, 0.0, 0.0),
            "RightUpperLeg": (hip_x, 0.0, 0.0),
            "LeftLowerLeg": (knee, 0.0, 0.0),
            "RightLowerLeg": (knee, 0.0, 0.0),
            "LeftUpperArm": (arm_x, 0.0, 0.14),
            "RightUpperArm": (arm_x, 0.0, -0.14),
            "LeftLowerArm": (-0.45, 0.0, 0.0),
            "RightLowerArm": (-0.45, 0.0, 0.0),
        },
    )


def pose_sit_talk(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    s = math.sin(2.0 * math.pi * u)
    s2 = math.sin(4.0 * math.pi * u)
    return (
        (0.0, -0.38, -0.02),
        {
            "Hips": (0.04, 0.0, 0.0),
            "Spine": (0.06, 0.04 * s, 0.0),
            "Chest": (0.04, 0.06 * s, 0.0),
            "Head": (0.04 * s2, 0.14 * s, 0.04 * s),
            "LeftUpperLeg": (-1.45, 0.0, 0.06),
            "RightUpperLeg": (-1.45, 0.0, -0.06),
            "LeftLowerLeg": (1.42, 0.0, 0.0),
            "RightLowerLeg": (1.42, 0.0, 0.0),
            "LeftUpperArm": (-0.52 + 0.18 * s, 0.14, 0.16),
            "LeftLowerArm": (-1.05 + 0.24 * s2, 0.0, 0.0),
            "RightUpperArm": (-0.55 - 0.18 * s, -0.14, -0.16),
            "RightLowerArm": (-1.10 - 0.22 * s2, 0.0, 0.0),
        },
    )


def pose_think_ponder(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    breathe = math.sin(2.0 * math.pi * u)
    return (
        (0.0, 0.008 * breathe, 0.0),
        {
            "Spine": (0.04, -0.06, 0.02),
            "Chest": (0.03 + 0.015 * breathe, -0.05, 0.0),
            "Head": (0.10 + 0.03 * breathe, 0.08, -0.08),
            "LeftUpperArm": (-0.32, 0.35, 0.14),
            "LeftLowerArm": (-1.35, 0.0, 0.0),
            "RightUpperArm": (-0.88, -0.32, -0.14),
            "RightLowerArm": (-1.72, 0.0, 0.0),
        },
    )


def generate_expressive_pack(pack_root: Path) -> None:
    clips_dir = pack_root / "clips"
    clips_dir.mkdir(parents=True, exist_ok=True)

    build_animation_glb(clips_dir / "cheer_celebrate.glb", "CheerCelebrate", 1.8, 37, pose_cheer_celebrate)
    build_animation_glb(clips_dir / "nod_agree.glb", "NodAgree", 1.2, 25, pose_nod_agree)
    build_animation_glb(clips_dir / "point_forward.glb", "PointForward", 1.5, 31, pose_point_forward)
    build_animation_glb(clips_dir / "bow_polite.glb", "BowPolite", 1.6, 33, pose_bow_polite)
    build_animation_glb(clips_dir / "jog_relaxed.glb", "JogRelaxed", 0.95, 29, pose_jog_main)
    build_animation_glb(clips_dir / "jog_enter.glb", "JogEnter", 0.32, 13, pose_jog_enter)
    build_animation_glb(clips_dir / "jog_exit.glb", "JogExit", 0.36, 15, pose_jog_exit)
    build_animation_glb(clips_dir / "jump_hop.glb", "JumpHop", 1.1, 33, pose_jump_hop)
    build_animation_glb(clips_dir / "sit_talk.glb", "SitTalk", 2.2, 45, pose_sit_talk)
    build_animation_glb(clips_dir / "think_ponder.glb", "ThinkPonder", 2.4, 41, pose_think_ponder)

    manifest = {
        "schema_version": 1,
        "pack_id": "builtin_expressive",
        "name": "Studio Expressive & Action Pack",
        "version": "1.0.0",
        "author": "modular-render contributors",
        "license": "CC0-1.0",
        "description": "Curated CC0 modular emotes, upper-body gestures, relaxed jog, seated talk, and athletic jump clips.",
        "animations": [
            {
                "schema_version": 1,
                "group_id": "emote",
                "animation_id": "cheer_celebrate",
                "display_name": "Cheer & Celebrate",
                "loop": False,
                "motion_mode": "in_place",
                "affected_body_parts": ["upper_body"],
                "main": {"file": "clips/cheer_celebrate.glb", "clip": "CheerCelebrate", "duration_seconds": 1.8},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.16,
                "parent_groups": ["idle", "locomotion"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["emote", "celebration", "happy", "upper_body"],
                "parameters": [
                    {
                        "name": "pose_intensity",
                        "display_name": "Cheer Energy",
                        "type": "float",
                        "min": 0.5,
                        "max": 1.5,
                        "step": 0.05,
                        "default_float": 1.0,
                    }
                ],
            },
            {
                "schema_version": 1,
                "group_id": "emote",
                "animation_id": "nod_agree",
                "display_name": "Nod & Agree",
                "loop": False,
                "motion_mode": "in_place",
                "affected_body_parts": ["head", "spine_torso"],
                "main": {"file": "clips/nod_agree.glb", "clip": "NodAgree", "duration_seconds": 1.2},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.14,
                "parent_groups": ["idle", "chair_sit"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["emote", "dialogue", "subtle", "head"],
            },
            {
                "schema_version": 1,
                "group_id": "emote",
                "animation_id": "point_forward",
                "display_name": "Point & Direct",
                "loop": False,
                "motion_mode": "in_place",
                "affected_body_parts": ["right_arm", "right_hand", "head", "spine_torso"],
                "main": {"file": "clips/point_forward.glb", "clip": "PointForward", "duration_seconds": 1.5},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.15,
                "parent_groups": ["idle", "locomotion"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["emote", "gesture", "direction"],
            },
            {
                "schema_version": 1,
                "group_id": "emote",
                "animation_id": "bow_polite",
                "display_name": "Polite Bow",
                "loop": False,
                "motion_mode": "in_place",
                "main": {"file": "clips/bow_polite.glb", "clip": "BowPolite", "duration_seconds": 1.6},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.16,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["emote", "formal", "greeting"],
            },
            {
                "schema_version": 1,
                "group_id": "locomotion",
                "animation_id": "jog_relaxed",
                "display_name": "Relaxed Jog",
                "loop": True,
                "motion_mode": "root_motion",
                "root_velocity_mps": 1.95,
                "main": {"file": "clips/jog_relaxed.glb", "clip": "JogRelaxed", "duration_seconds": 0.95},
                "enter": {"file": "clips/jog_enter.glb", "clip": "JogEnter", "duration_seconds": 0.32},
                "exit": {"file": "clips/jog_exit.glb", "clip": "JogExit", "duration_seconds": 0.36},
                "neutral_points": [0.0, 0.5],
                "default_blend_seconds": 0.14,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["locomotion", "athletic", "jog"],
            },
            {
                "schema_version": 1,
                "group_id": "action",
                "animation_id": "jump_hop",
                "display_name": "Standing Hop",
                "loop": False,
                "motion_mode": "in_place",
                "main": {"file": "clips/jump_hop.glb", "clip": "JumpHop", "duration_seconds": 1.1},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.14,
                "parent_groups": ["idle", "locomotion"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["action", "athletic", "jump"],
            },
            {
                "schema_version": 1,
                "group_id": "chair_sit",
                "animation_id": "sit_talk",
                "display_name": "Seated Talk & Gesture",
                "loop": True,
                "motion_mode": "in_place",
                "main": {"file": "clips/sit_talk.glb", "clip": "SitTalk", "duration_seconds": 2.2},
                "neutral_points": [0.0, 0.5],
                "default_blend_seconds": 0.18,
                "parent_groups": ["bridge.stand_to_sit"],
                "entry_stance": "sitting",
                "exit_stance": "sitting",
                "tags": ["seated", "dialogue", "casual"],
            },
            {
                "schema_version": 1,
                "group_id": "idle",
                "animation_id": "think_ponder",
                "display_name": "Thoughtful Pose",
                "loop": True,
                "motion_mode": "in_place",
                "main": {"file": "clips/think_ponder.glb", "clip": "ThinkPonder", "duration_seconds": 2.4},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.18,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["idle", "thinking", "dialogue"],
            },
        ],
    }

    (pack_root / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Generated expressive pack at: {pack_root}")


if __name__ == "__main__":
    repo_root = Path(__file__).resolve().parent.parent
    generate_additional_characters(repo_root / "assets" / "builtin-packs" / "starter-humanoid")
    generate_expressive_pack(repo_root / "assets" / "builtin-packs" / "studio-expressive")
