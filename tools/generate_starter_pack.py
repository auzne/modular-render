#!/usr/bin/env python3
"""
Deterministic CC0 1.0 generator for Modular Render's built-in starter humanoid
and modular animation pack (glTF 2.0 .glb + manifest.json).

Zero third-party dependencies — uses only the Python standard library.
"""

from __future__ import annotations

import json
import math
import os
import struct
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

# Canonical Godot SkeletonProfileHumanoid bone hierarchy:
# (name, parent_name, local_offset_xyz)
# Coordinate system: glTF 2.0 right-handed (+Y up, +Z forward, +X character's left).
BONES: List[Tuple[str, str | None, Tuple[float, float, float]]] = [
    ("Root", None, (0.0, 0.0, 0.0)),
    ("Hips", "Root", (0.0, 0.94, 0.0)),
    ("Spine", "Hips", (0.0, 0.14, 0.0)),
    ("Chest", "Spine", (0.0, 0.24, 0.0)),
    ("Neck", "Chest", (0.0, 0.18, 0.0)),
    ("Head", "Neck", (0.0, 0.10, 0.0)),
    ("LeftShoulder", "Chest", (0.08, 0.14, 0.0)),
    ("LeftUpperArm", "LeftShoulder", (0.11, -0.02, 0.0)),
    ("LeftLowerArm", "LeftUpperArm", (0.0, -0.28, 0.0)),
    ("LeftHand", "LeftLowerArm", (0.0, -0.25, 0.0)),
    ("RightShoulder", "Chest", (-0.08, 0.14, 0.0)),
    ("RightUpperArm", "RightShoulder", (-0.11, -0.02, 0.0)),
    ("RightLowerArm", "RightUpperArm", (0.0, -0.28, 0.0)),
    ("RightHand", "RightLowerArm", (0.0, -0.25, 0.0)),
    ("LeftUpperLeg", "Hips", (0.10, -0.04, 0.0)),
    ("LeftLowerLeg", "LeftUpperLeg", (0.0, -0.43, 0.0)),
    ("LeftFoot", "LeftLowerLeg", (0.0, -0.41, 0.0)),
    ("RightUpperLeg", "Hips", (-0.10, -0.04, 0.0)),
    ("RightLowerLeg", "RightUpperLeg", (0.0, -0.43, 0.0)),
    ("RightFoot", "RightLowerLeg", (0.0, -0.41, 0.0)),
]

BONE_INDEX: Dict[str, int] = {name: i for i, (name, _, _) in enumerate(BONES)}


def compute_world_positions() -> Dict[str, Tuple[float, float, float]]:
    world: Dict[str, Tuple[float, float, float]] = {}
    for name, parent, offset in BONES:
        if parent is None:
            world[name] = offset
        else:
            px, py, pz = world[parent]
            world[name] = (px + offset[0], py + offset[1], pz + offset[2])
    return world


def quat_from_euler_xyz(rx: float, ry: float, rz: float) -> Tuple[float, float, float, float]:
    """Converts Euler angles (radians, XYZ intrinsic order) to unit quaternion (x, y, z, w)."""
    cx, sx = math.cos(rx * 0.5), math.sin(rx * 0.5)
    cy, sy = math.cos(ry * 0.5), math.sin(ry * 0.5)
    cz, sz = math.cos(rz * 0.5), math.sin(rz * 0.5)

    x = sx * cy * cz + cx * sy * sz
    y = cx * sy * cz - sx * cy * sz
    z = cx * cy * sz + sx * sy * cz
    w = cx * cy * cz - sx * sy * sz
    length = math.sqrt(x * x + y * y + z * z + w * w)
    if length < 1e-8:
        return (0.0, 0.0, 0.0, 1.0)
    return (x / length, y / length, z / length, w / length)


def smoothstep(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


class BinaryBufferBuilder:
    def __init__(self) -> None:
        self.data = bytearray()
        self.buffer_views: List[dict] = []
        self.accessors: List[dict] = []

    def _pad4(self) -> None:
        rem = len(self.data) % 4
        if rem:
            self.data.extend(b"\x00" * (4 - rem))

    def add_accessor(
        self,
        raw_bytes: bytes,
        component_type: int,
        accessor_type: str,
        count: int,
        target: int | None = None,
        min_vals: Sequence[float] | None = None,
        max_vals: Sequence[float] | None = None,
    ) -> int:
        self._pad4()
        byte_offset = len(self.data)
        self.data.extend(raw_bytes)
        bv: dict = {
            "buffer": 0,
            "byteOffset": byte_offset,
            "byteLength": len(raw_bytes),
        }
        if target is not None:
            bv["target"] = target
        bv_idx = len(self.buffer_views)
        self.buffer_views.append(bv)

        acc: dict = {
            "bufferView": bv_idx,
            "componentType": component_type,
            "count": count,
            "type": accessor_type,
        }
        if min_vals is not None:
            acc["min"] = list(min_vals)
        if max_vals is not None:
            acc["max"] = list(max_vals)
        acc_idx = len(self.accessors)
        self.accessors.append(acc)
        return acc_idx


def append_box(
    positions: List[Tuple[float, float, float]],
    normals: List[Tuple[float, float, float]],
    joints: List[Tuple[int, int, int, int]],
    weights: List[Tuple[float, float, float, float]],
    indices: List[int],
    center: Tuple[float, float, float],
    size: Tuple[float, float, float],
    bone_idx: int,
) -> None:
    cx, cy, cz = center
    hx, hy, hz = size[0] * 0.5, size[1] * 0.5, size[2] * 0.5

    faces = [
        # +Z front
        ((0.0, 0.0, 1.0), [(-hx, -hy, hz), (hx, -hy, hz), (hx, hy, hz), (-hx, hy, hz)]),
        # -Z back
        ((0.0, 0.0, -1.0), [(hx, -hy, -hz), (-hx, -hy, -hz), (-hx, hy, -hz), (hx, hy, -hz)]),
        # +X left
        ((1.0, 0.0, 0.0), [(hx, -hy, hz), (hx, -hy, -hz), (hx, hy, -hz), (hx, hy, hz)]),
        # -X right
        ((-1.0, 0.0, 0.0), [(-hx, -hy, -hz), (-hx, -hy, hz), (-hx, hy, hz), (-hx, hy, -hz)]),
        # +Y top
        ((0.0, 1.0, 0.0), [(-hx, hy, hz), (hx, hy, hz), (hx, hy, -hz), (-hx, hy, -hz)]),
        # -Y bottom
        ((0.0, -1.0, 0.0), [(-hx, -hy, -hz), (hx, -hy, -hz), (hx, -hy, hz), (-hx, -hy, hz)]),
    ]

    for normal, corners in faces:
        base = len(positions)
        for ox, oy, oz in corners:
            positions.append((cx + ox, cy + oy, cz + oz))
            normals.append(normal)
            joints.append((bone_idx, 0, 0, 0))
            weights.append((1.0, 0.0, 0.0, 0.0))
        indices.extend([base, base + 1, base + 2, base, base + 2, base + 3])


def write_glb(output_path: Path, gltf_dict: dict, binary_payload: bytes) -> None:
    json_bytes = json.dumps(gltf_dict, separators=(",", ":")).encode("utf-8")
    while len(json_bytes) % 4 != 0:
        json_bytes += b" "

    bin_bytes = bytearray(binary_payload)
    while len(bin_bytes) % 4 != 0:
        bin_bytes.append(0)

    total_length = 12 + 8 + len(json_bytes) + 8 + len(bin_bytes)
    header = struct.pack("<III", 0x46546C67, 2, total_length)
    json_chunk = struct.pack("<II", len(json_bytes), 0x4E4F534A) + json_bytes
    bin_chunk = struct.pack("<II", len(bin_bytes), 0x004E4942) + bytes(bin_bytes)

    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_bytes(header + json_chunk + bin_chunk)


def build_skeleton_nodes() -> Tuple[List[dict], List[int]]:
    """Creates glTF node dictionaries for the 20 humanoid bones; returns (nodes, joint_indices)."""
    children_map: Dict[int, List[int]] = {i: [] for i in range(len(BONES))}
    for idx, (_, parent, _) in enumerate(BONES):
        if parent is not None:
            children_map[BONE_INDEX[parent]].append(idx)

    nodes: List[dict] = []
    for idx, (name, _, offset) in enumerate(BONES):
        node: dict = {
            "name": name,
            "translation": [round(offset[0], 5), round(offset[1], 5), round(offset[2], 5)],
            "rotation": [0.0, 0.0, 0.0, 1.0],
        }
        if children_map[idx]:
            node["children"] = children_map[idx]
        nodes.append(node)

    return nodes, list(range(len(BONES)))


def build_humanoid_mannequin_glb(output_path: Path) -> None:
    world = compute_world_positions()
    buf = BinaryBufferBuilder()
    nodes, joint_indices = build_skeleton_nodes()

    # Build 3 material buckets: body (light warm slate), accent (teal), visor (dark navy).
    # Each entry: (bone_name, local_center_from_bone_world, size_xyz, material_idx)
    parts: List[Tuple[str, Tuple[float, float, float], Tuple[float, float, float], int]] = [
        # Torso & head
        ("Hips", (0.0, 0.01, 0.0), (0.26, 0.14, 0.17), 1),
        ("Spine", (0.0, 0.09, 0.0), (0.23, 0.19, 0.16), 0),
        ("Chest", (0.0, 0.08, 0.0), (0.30, 0.20, 0.19), 0),
        ("Chest", (0.0, 0.09, 0.098), (0.14, 0.05, 0.02), 1),  # front chest accent stripe
        ("Neck", (0.0, 0.05, 0.0), (0.09, 0.10, 0.09), 1),
        ("Head", (0.0, 0.11, 0.0), (0.20, 0.22, 0.21), 0),
        ("Head", (0.0, 0.12, 0.108), (0.15, 0.055, 0.02), 2),  # forward-facing visor (+Z)
        # Left arm
        ("LeftShoulder", (0.05, 0.0, 0.0), (0.11, 0.09, 0.10), 1),
        ("LeftUpperArm", (0.0, -0.14, 0.0), (0.09, 0.27, 0.09), 0),
        ("LeftLowerArm", (0.0, -0.125, 0.0), (0.075, 0.24, 0.075), 0),
        ("LeftHand", (0.0, -0.06, 0.01), (0.06, 0.11, 0.08), 1),
        # Right arm
        ("RightShoulder", (-0.05, 0.0, 0.0), (0.11, 0.09, 0.10), 1),
        ("RightUpperArm", (0.0, -0.14, 0.0), (0.09, 0.27, 0.09), 0),
        ("RightLowerArm", (0.0, -0.125, 0.0), (0.075, 0.24, 0.075), 0),
        ("RightHand", (0.0, -0.06, 0.01), (0.06, 0.11, 0.08), 1),
        # Left leg
        ("LeftUpperLeg", (0.0, -0.215, 0.0), (0.115, 0.42, 0.12), 0),
        ("LeftLowerLeg", (0.0, -0.205, 0.0), (0.095, 0.40, 0.10), 0),
        ("LeftFoot", (0.0, -0.03, 0.055), (0.095, 0.06, 0.20), 1),
        # Right leg
        ("RightUpperLeg", (0.0, -0.215, 0.0), (0.115, 0.42, 0.12), 0),
        ("RightLowerLeg", (0.0, -0.205, 0.0), (0.095, 0.40, 0.10), 0),
        ("RightFoot", (0.0, -0.03, 0.055), (0.095, 0.06, 0.20), 1),
    ]

    primitives: List[dict] = []
    for mat_idx in range(3):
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
                bone_idx=BONE_INDEX[bone_name],
            )

        min_pos = [min(p[i] for p in positions) for i in range(3)]
        max_pos = [max(p[i] for p in positions) for i in range(3)]

        pos_bytes = b"".join(struct.pack("<fff", *p) for p in positions)
        norm_bytes = b"".join(struct.pack("<fff", *n) for n in normals)
        joint_bytes = b"".join(struct.pack("<HHHH", *j) for j in joints)
        weight_bytes = b"".join(struct.pack("<ffff", *w) for w in weights)
        idx_bytes = b"".join(struct.pack("<H", i) for i in indices)

        pos_acc = buf.add_accessor(pos_bytes, 5126, "VEC3", len(positions), 34962, min_pos, max_pos)
        norm_acc = buf.add_accessor(norm_bytes, 5126, "VEC3", len(normals), 34962)
        joint_acc = buf.add_accessor(joint_bytes, 5123, "VEC4", len(joints), 34962)
        weight_acc = buf.add_accessor(weight_bytes, 5126, "VEC4", len(weights), 34962)
        idx_acc = buf.add_accessor(idx_bytes, 5123, "SCALAR", len(indices), 34963, [0], [max(indices)])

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

    # Inverse bind matrices (column-major 4x4 translation by -world_pos).
    ibm_bytes = bytearray()
    for name, _, _ in BONES:
        wx, wy, wz = world[name]
        # Column-major: col0, col1, col2, col3
        ibm_bytes.extend(
            struct.pack(
                "<16f",
                1.0, 0.0, 0.0, 0.0,
                0.0, 1.0, 0.0, 0.0,
                0.0, 0.0, 1.0, 0.0,
                -wx, -wy, -wz, 1.0,
            )
        )
    ibm_acc = buf.add_accessor(bytes(ibm_bytes), 5126, "MAT4", len(BONES))

    mesh_node_idx = len(nodes)
    nodes.append(
        {
            "name": "MannequinMesh",
            "mesh": 0,
            "skin": 0,
        }
    )

    # Wrap root skeleton and mesh under a single HumanoidCharacter root node.
    char_root_idx = len(nodes)
    nodes.append(
        {
            "name": "StarterHumanoid",
            "children": [0, mesh_node_idx],
        }
    )

    gltf = {
        "asset": {
            "version": "2.0",
            "generator": "modular-render starter asset generator (CC0 1.0)",
        },
        "scene": 0,
        "scenes": [{"name": "StarterHumanoidScene", "nodes": [char_root_idx]}],
        "nodes": nodes,
        "meshes": [{"name": "MannequinMesh", "primitives": primitives}],
        "skins": [
            {
                "name": "HumanoidSkeleton",
                "inverseBindMatrices": ibm_acc,
                "skeleton": 0,
                "joints": joint_indices,
            }
        ],
        "materials": [
            {
                "name": "MannequinBody",
                "pbrMetallicRoughness": {
                    "baseColorFactor": [0.84, 0.86, 0.90, 1.0],
                    "metallicFactor": 0.05,
                    "roughnessFactor": 0.55,
                },
            },
            {
                "name": "MannequinAccent",
                "pbrMetallicRoughness": {
                    "baseColorFactor": [0.18, 0.56, 0.68, 1.0],
                    "metallicFactor": 0.1,
                    "roughnessFactor": 0.45,
                },
            },
            {
                "name": "MannequinVisor",
                "pbrMetallicRoughness": {
                    "baseColorFactor": [0.08, 0.11, 0.17, 1.0],
                    "metallicFactor": 0.25,
                    "roughnessFactor": 0.2,
                },
            },
        ],
        "buffers": [{"byteLength": len(buf.data)}],
        "bufferViews": buf.buffer_views,
        "accessors": buf.accessors,
    }

    write_glb(output_path, gltf, bytes(buf.data))


PoseDict = Dict[str, Tuple[float, float, float]]


def build_animation_glb(
    output_path: Path,
    clip_name: str,
    duration: float,
    sample_count: int,
    pose_fn,
) -> None:
    """
    Generates a standalone glTF 2.0 .glb containing the canonical humanoid skeleton
    and one named animation clip.
    pose_fn(u: float in [0, 1]) -> (hips_offset_xyz, bone_euler_dict)
    """
    buf = BinaryBufferBuilder()
    nodes, _ = build_skeleton_nodes()

    times = [duration * (i / (sample_count - 1)) for i in range(sample_count)]
    time_bytes = b"".join(struct.pack("<f", t) for t in times)
    time_acc = buf.add_accessor(time_bytes, 5126, "SCALAR", len(times), min_vals=[times[0]], max_vals=[times[-1]])

    hips_rest = BONES[BONE_INDEX["Hips"]][2]
    hips_translations: List[Tuple[float, float, float]] = []
    bone_rotations: Dict[str, List[Tuple[float, float, float, float]]] = {
        name: [] for name, _, _ in BONES
    }

    for i in range(sample_count):
        u = i / (sample_count - 1)
        hips_delta, eulers = pose_fn(u)
        hips_translations.append(
            (hips_rest[0] + hips_delta[0], hips_rest[1] + hips_delta[1], hips_rest[2] + hips_delta[2])
        )
        for name, _, _ in BONES:
            rx, ry, rz = eulers.get(name, (0.0, 0.0, 0.0))
            bone_rotations[name].append(quat_from_euler_xyz(rx, ry, rz))

    channels: List[dict] = []
    samplers: List[dict] = []

    # Always include Hips translation channel.
    hips_t_bytes = b"".join(struct.pack("<fff", *t) for t in hips_translations)
    hips_t_acc = buf.add_accessor(hips_t_bytes, 5126, "VEC3", len(hips_translations))
    samplers.append({"input": time_acc, "interpolation": "LINEAR", "output": hips_t_acc})
    channels.append({"sampler": len(samplers) - 1, "target": {"node": BONE_INDEX["Hips"], "path": "translation"}})

    # Add rotation channels for all non-Root bones so crossfades always have clean pose coverage.
    for name, _, _ in BONES[1:]:
        rots = bone_rotations[name]
        rot_bytes = b"".join(struct.pack("<ffff", *q) for q in rots)
        rot_acc = buf.add_accessor(rot_bytes, 5126, "VEC4", len(rots))
        samplers.append({"input": time_acc, "interpolation": "LINEAR", "output": rot_acc})
        channels.append({"sampler": len(samplers) - 1, "target": {"node": BONE_INDEX[name], "path": "rotation"}})

    gltf = {
        "asset": {
            "version": "2.0",
            "generator": "modular-render starter asset generator (CC0 1.0)",
        },
        "scene": 0,
        "scenes": [{"name": clip_name, "nodes": [0]}],
        "nodes": nodes,
        "animations": [
            {
                "name": clip_name,
                "channels": channels,
                "samplers": samplers,
            }
        ],
        "buffers": [{"byteLength": len(buf.data)}],
        "bufferViews": buf.buffer_views,
        "accessors": buf.accessors,
    }

    write_glb(output_path, gltf, bytes(buf.data))


# --- Procedural CC0 Modular Pose Functions ---

def pose_stand_relaxed(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    a = 2.0 * math.pi * u
    breath = math.sin(a)
    sway = math.sin(a) * 0.03
    return (
        (0.0, 0.008 * breath, 0.0),
        {
            "Hips": (0.0, sway, 0.0),
            "Spine": (0.02 * breath, 0.0, 0.0),
            "Chest": (0.03 * breath, -sway, 0.0),
            "Head": (-0.02 * breath, math.sin(a) * 0.06, 0.0),
            "LeftUpperArm": (0.04, 0.0, -0.10 - 0.02 * breath),
            "LeftLowerArm": (-0.12, 0.0, 0.0),
            "RightUpperArm": (0.04, 0.0, 0.10 + 0.02 * breath),
            "RightLowerArm": (-0.12, 0.0, 0.0),
        },
    )


def walk_pose_at_phase(phase: float, amplitude: float = 1.0) -> Tuple[Tuple[float, float, float], PoseDict]:
    a = 2.0 * math.pi * phase
    s = math.sin(a) * amplitude
    c = math.cos(a) * amplitude
    bob = abs(math.sin(a)) * 0.035 * amplitude
    left_knee = max(0.0, -math.cos(a)) * 0.55 * amplitude
    right_knee = max(0.0, math.cos(a)) * 0.55 * amplitude
    return (
        (0.0, bob - 0.015 * amplitude, 0.0),
        {
            "Hips": (0.04 * amplitude, -0.08 * s, 0.03 * s),
            "Spine": (0.04 * amplitude, 0.06 * s, 0.0),
            "Chest": (0.03 * amplitude, 0.08 * s, 0.0),
            "Head": (-0.04 * amplitude, -0.04 * s, 0.0),
            "LeftUpperLeg": (-0.52 * s, 0.0, 0.0),
            "LeftLowerLeg": (left_knee, 0.0, 0.0),
            "LeftFoot": (-0.2 * left_knee, 0.0, 0.0),
            "RightUpperLeg": (0.52 * s, 0.0, 0.0),
            "RightLowerLeg": (right_knee, 0.0, 0.0),
            "RightFoot": (-0.2 * right_knee, 0.0, 0.0),
            "LeftUpperArm": (0.42 * s, 0.0, -0.10),
            "LeftLowerArm": (-0.25 - 0.15 * max(0.0, -c), 0.0, 0.0),
            "RightUpperArm": (-0.42 * s, 0.0, 0.10),
            "RightLowerArm": (-0.25 - 0.15 * max(0.0, c), 0.0, 0.0),
        },
    )


def run_pose_at_phase(phase: float, amplitude: float = 1.0) -> Tuple[Tuple[float, float, float], PoseDict]:
    a = 2.0 * math.pi * phase
    s = math.sin(a) * amplitude
    bob = abs(math.sin(a)) * 0.065 * amplitude
    left_knee = max(0.0, -math.cos(a)) * 1.15 * amplitude + 0.15 * amplitude
    right_knee = max(0.0, math.cos(a)) * 1.15 * amplitude + 0.15 * amplitude
    return (
        (0.0, bob - 0.03 * amplitude, 0.0),
        {
            "Hips": (0.14 * amplitude, -0.12 * s, 0.04 * s),
            "Spine": (0.12 * amplitude, 0.08 * s, 0.0),
            "Chest": (0.10 * amplitude, 0.12 * s, 0.0),
            "Head": (-0.18 * amplitude, -0.05 * s, 0.0),
            "LeftUpperLeg": (-0.85 * s - 0.10 * amplitude, 0.0, 0.0),
            "LeftLowerLeg": (left_knee, 0.0, 0.0),
            "LeftFoot": (-0.25 * amplitude, 0.0, 0.0),
            "RightUpperLeg": (0.85 * s - 0.10 * amplitude, 0.0, 0.0),
            "RightLowerLeg": (right_knee, 0.0, 0.0),
            "RightFoot": (-0.25 * amplitude, 0.0, 0.0),
            "LeftUpperArm": (0.85 * s, 0.0, -0.16),
            "LeftLowerArm": (-1.15 * amplitude, 0.0, 0.0),
            "RightUpperArm": (-0.85 * s, 0.0, 0.16),
            "RightLowerArm": (-1.15 * amplitude, 0.0, 0.0),
        },
    )


def pose_sit_factor(factor: float, breath: float = 0.0) -> Tuple[Tuple[float, float, float], PoseDict]:
    f = smoothstep(factor)
    return (
        (0.0, -0.38 * f + 0.005 * breath, -0.06 * f),
        {
            "Hips": (0.04 * f, 0.0, 0.0),
            "Spine": (0.05 * f + 0.02 * breath, 0.0, 0.0),
            "Chest": (-0.02 * f + 0.02 * breath, 0.0, 0.0),
            "Head": (0.02 * breath, 0.08 * breath * f, 0.0),
            "LeftUpperLeg": (-1.45 * f, 0.0, 0.04 * f),
            "LeftLowerLeg": (1.42 * f, 0.0, 0.0),
            "LeftFoot": (0.03 * f, 0.0, 0.0),
            "RightUpperLeg": (-1.45 * f, 0.0, -0.04 * f),
            "RightLowerLeg": (1.42 * f, 0.0, 0.0),
            "RightFoot": (0.03 * f, 0.0, 0.0),
            "LeftUpperArm": (-0.42 * f, 0.0, -0.10),
            "LeftLowerArm": (-0.55 * f, 0.0, 0.0),
            "RightUpperArm": (-0.42 * f, 0.0, 0.10),
            "RightLowerArm": (-0.55 * f, 0.0, 0.0),
        },
    )


def pose_wave_hello(u: float) -> Tuple[Tuple[float, float, float], PoseDict]:
    if u < 0.25:
        raise_f = smoothstep(u / 0.25)
        wave = 0.0
    elif u < 0.78:
        raise_f = 1.0
        wave = math.sin(((u - 0.25) / 0.53) * 4.0 * math.pi)
    else:
        raise_f = 1.0 - smoothstep((u - 0.78) / 0.22)
        wave = 0.0

    return (
        (0.0, 0.01 * raise_f, 0.0),
        {
            "Spine": (0.0, -0.06 * raise_f, 0.03 * raise_f),
            "Chest": (-0.03 * raise_f, -0.06 * raise_f, 0.04 * raise_f),
            "Head": (0.0, 0.06 * raise_f, -0.05 * raise_f),
            "LeftUpperArm": (0.04, 0.0, -0.10),
            "LeftLowerArm": (-0.15, 0.0, 0.0),
            "RightUpperArm": (-0.35 * raise_f, 0.0, lerp(0.10, 2.35, raise_f)),
            "RightLowerArm": (-0.15, 0.0, 0.55 * raise_f + 0.35 * wave * raise_f),
            "RightHand": (0.0, 0.0, 0.25 * wave * raise_f),
        },
    )


def generate_starter_pack(pack_root: Path) -> None:
    characters_dir = pack_root / "characters"
    clips_dir = pack_root / "clips"

    build_humanoid_mannequin_glb(characters_dir / "humanoid_mannequin.glb")

    clips_spec = [
        ("stand_relaxed.glb", "StandRelaxed", 2.0, 25, pose_stand_relaxed),
        ("walk_start.glb", "WalkStart", 0.4, 13, lambda u: walk_pose_at_phase(u * 0.25, amplitude=smoothstep(u))),
        ("walk_casual.glb", "WalkCasual", 1.2, 25, lambda u: walk_pose_at_phase(u, amplitude=1.0)),
        ("walk_stop.glb", "WalkStop", 0.45, 13, lambda u: walk_pose_at_phase(u * 0.25, amplitude=1.0 - smoothstep(u))),
        ("run_start.glb", "RunStart", 0.35, 13, lambda u: run_pose_at_phase(u * 0.25, amplitude=smoothstep(u))),
        ("run_energetic.glb", "RunEnergetic", 0.75, 21, lambda u: run_pose_at_phase(u, amplitude=1.0)),
        ("stand_to_sit.glb", "StandToSit", 0.7, 19, lambda u: pose_sit_factor(u)),
        ("sit_to_stand.glb", "SitToStand", 0.7, 19, lambda u: pose_sit_factor(1.0 - u)),
        ("sit_settle.glb", "SitSettle", 0.35, 11, lambda u: pose_sit_factor(1.0, breath=math.sin(u * math.pi) * 0.5)),
        ("sit_idle.glb", "SitIdle", 2.2, 25, lambda u: pose_sit_factor(1.0, breath=math.sin(2.0 * math.pi * u))),
        ("wave_hello.glb", "WaveHello", 1.4, 29, pose_wave_hello),
    ]

    for filename, clip_name, duration, samples, fn in clips_spec:
        build_animation_glb(clips_dir / filename, clip_name, duration, samples, fn)

    manifest = {
        "schema_version": 1,
        "pack_id": "builtin_starter",
        "name": "Starter Humanoid Pack",
        "version": "1.0.0",
        "author": "modular-render contributors",
        "license": "CC0-1.0",
        "description": "Minimal CC0 humanoid mannequin and modular animation set demonstrating intra-group switches, enter/exit transitions, reversed-enter exits, and stance bridges.",
        "animations": [
            {
                "schema_version": 1,
                "group_id": "idle",
                "animation_id": "stand_relaxed",
                "display_name": "Stand (Relaxed)",
                "loop": True,
                "motion_mode": "in_place",
                "main": {"file": "clips/stand_relaxed.glb", "clip": "StandRelaxed", "duration_seconds": 2.0},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.15,
                "parent_groups": ["locomotion", "emote", "bridge.sit_to_stand"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["casual", "idle"],
                "parameters": [
                    {
                        "name": "posture",
                        "display_name": "Posture",
                        "type": "enum",
                        "options": ["relaxed", "neutral", "proud"],
                        "default_enum": "relaxed",
                    },
                    {
                        "name": "head_turn",
                        "display_name": "Head Turn",
                        "type": "float",
                        "min": -25.0,
                        "max": 25.0,
                        "step": 1.0,
                        "default_float": 0.0,
                    },
                ],
            },
            {
                "schema_version": 1,
                "group_id": "locomotion",
                "animation_id": "walk_casual",
                "display_name": "Walk (Casual)",
                "loop": True,
                "motion_mode": "root_motion",
                "root_velocity_mps": 1.15,
                "main": {"file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2},
                "enter": {"file": "clips/walk_start.glb", "clip": "WalkStart", "duration_seconds": 0.4},
                "exit": {"file": "clips/walk_stop.glb", "clip": "WalkStop", "duration_seconds": 0.45},
                "neutral_points": [0.0, 0.5],
                "default_blend_seconds": 0.15,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["casual", "locomotion"],
                "parameters": [
                    {
                        "name": "pose_intensity",
                        "display_name": "Stride Intensity",
                        "type": "float",
                        "min": 0.5,
                        "max": 1.5,
                        "step": 0.05,
                        "default_float": 1.0,
                    },
                    {
                        "name": "torso_lean",
                        "display_name": "Torso Lean",
                        "type": "float",
                        "min": -15.0,
                        "max": 20.0,
                        "step": 1.0,
                        "default_float": 0.0,
                    },
                ],
            },
            {
                "schema_version": 1,
                "group_id": "locomotion",
                "animation_id": "run_energetic",
                "display_name": "Run (Energetic)",
                "loop": True,
                "motion_mode": "root_motion",
                "root_velocity_mps": 2.4,
                "main": {"file": "clips/run_energetic.glb", "clip": "RunEnergetic", "duration_seconds": 0.75},
                "enter": {"file": "clips/run_start.glb", "clip": "RunStart", "duration_seconds": 0.35},
                "neutral_points": [0.0, 0.5],
                "default_blend_seconds": 0.15,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["energetic", "locomotion"],
                "parameters": [
                    {
                        "name": "pose_intensity",
                        "display_name": "Run Intensity",
                        "type": "float",
                        "min": 0.6,
                        "max": 1.5,
                        "step": 0.05,
                        "default_float": 1.0,
                    },
                    {
                        "name": "torso_lean",
                        "display_name": "Torso Lean",
                        "type": "float",
                        "min": -10.0,
                        "max": 25.0,
                        "step": 1.0,
                        "default_float": 0.0,
                    },
                ],
            },
            {
                "schema_version": 1,
                "group_id": "bridge.stand_to_sit",
                "animation_id": "stand_to_sit",
                "display_name": "Stand to Sit",
                "loop": False,
                "motion_mode": "in_place",
                "main": {"file": "clips/stand_to_sit.glb", "clip": "StandToSit", "duration_seconds": 0.7},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.12,
                "parent_groups": ["idle", "locomotion"],
                "entry_stance": "standing",
                "exit_stance": "sitting",
                "tags": ["bridge", "casual"],
            },
            {
                "schema_version": 1,
                "group_id": "bridge.sit_to_stand",
                "animation_id": "sit_to_stand",
                "display_name": "Sit to Stand",
                "loop": False,
                "motion_mode": "in_place",
                "main": {"file": "clips/sit_to_stand.glb", "clip": "SitToStand", "duration_seconds": 0.7},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.12,
                "parent_groups": ["chair_sit"],
                "entry_stance": "sitting",
                "exit_stance": "standing",
                "tags": ["bridge", "casual"],
            },
            {
                "schema_version": 1,
                "group_id": "chair_sit",
                "animation_id": "sit_idle",
                "display_name": "Sit (Idle)",
                "loop": True,
                "motion_mode": "in_place",
                "main": {"file": "clips/sit_idle.glb", "clip": "SitIdle", "duration_seconds": 2.2},
                "enter": {"file": "clips/sit_settle.glb", "clip": "SitSettle", "duration_seconds": 0.35},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.15,
                "parent_groups": ["bridge.stand_to_sit"],
                "entry_stance": "sitting",
                "exit_stance": "sitting",
                "tags": ["casual", "seated"],
                "parameters": [
                    {
                        "name": "posture",
                        "display_name": "Seated Posture",
                        "type": "enum",
                        "options": ["relaxed", "upright", "slouched"],
                        "default_enum": "relaxed",
                    },
                    {
                        "name": "head_turn",
                        "display_name": "Head Turn",
                        "type": "float",
                        "min": -30.0,
                        "max": 30.0,
                        "step": 1.0,
                        "default_float": 0.0,
                    },
                ],
            },
            {
                "schema_version": 1,
                "group_id": "emote",
                "animation_id": "wave_hello",
                "display_name": "Wave Hello",
                "loop": False,
                "motion_mode": "in_place",
                "main": {"file": "clips/wave_hello.glb", "clip": "WaveHello", "duration_seconds": 1.4},
                "neutral_points": [0.0],
                "default_blend_seconds": 0.15,
                "parent_groups": ["idle"],
                "entry_stance": "standing",
                "exit_stance": "standing",
                "tags": ["casual", "friendly", "emote"],
                "parameters": [
                    {
                        "name": "enthusiastic",
                        "display_name": "Enthusiastic",
                        "type": "bool",
                        "default_bool": False,
                    },
                    {
                        "name": "pose_intensity",
                        "display_name": "Wave Amplitude",
                        "type": "float",
                        "min": 0.5,
                        "max": 1.6,
                        "step": 0.05,
                        "default_float": 1.0,
                    },
                ],
            },
        ],
    }

    (pack_root / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Generated starter humanoid pack at: {pack_root}")


if __name__ == "__main__":
    repo_root = Path(__file__).resolve().parent.parent
    generate_starter_pack(repo_root / "assets" / "builtin-packs" / "starter-humanoid")
