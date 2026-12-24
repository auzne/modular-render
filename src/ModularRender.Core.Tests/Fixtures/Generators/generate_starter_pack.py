#!/usr/bin/env python3
"""
Deterministic CC0 1.0 generator for Modular Render's built-in starter humanoid
and modular animation pack (glTF 2.0 .glb + manifest.json).

Zero third-party dependencies — uses only the Python standard library.
"""

from __future__ import annotations

import json
import math
import struct
from pathlib import Path
from typing import Callable, Dict, List, Optional, Sequence, Tuple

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

# Standard VRM / ARKit-compatible facial BlendShape targets embedded on all built-in characters.
MORPH_TARGET_NAMES: List[str] = ["aa", "ee", "ou", "blink", "happy"]

PoseDict = Dict[str, Tuple[float, float, float]]
Vec3 = Tuple[float, float, float]
Quat = Tuple[float, float, float, float]


def compute_world_positions(
    bones: Sequence[Tuple[str, str | None, Vec3]] = BONES,
) -> Dict[str, Vec3]:
    world: Dict[str, Vec3] = {}
    for name, parent, offset in bones:
        if parent is None:
            world[name] = offset
        else:
            px, py, pz = world[parent]
            world[name] = (px + offset[0], py + offset[1], pz + offset[2])
    return world


def quat_from_euler_xyz(rx: float, ry: float, rz: float) -> Quat:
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


def quat_mul(a: Quat, b: Quat) -> Quat:
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    )


def quat_rotate_vec(q: Quat, v: Vec3) -> Vec3:
    qx, qy, qz, qw = q
    vx, vy, vz = v
    tx = 2.0 * (qy * vz - qz * vy)
    ty = 2.0 * (qz * vx - qx * vz)
    tz = 2.0 * (qx * vy - qy * vx)
    return (
        vx + qw * tx + (qy * tz - qz * ty),
        vy + qw * ty + (qz * tx - qx * tz),
        vz + qw * tz + (qx * ty - qy * tx),
    )


def v_add(a: Vec3, b: Vec3) -> Vec3:
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def v_sub(a: Vec3, b: Vec3) -> Vec3:
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def v_norm(v: Vec3) -> Vec3:
    l = math.sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2])
    if l < 1e-8:
        return (0.0, 1.0, 0.0)
    return (v[0] / l, v[1] / l, v[2] / l)


def v_cross(a: Vec3, b: Vec3) -> Vec3:
    return (
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    )


def smoothstep(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def smootherstep(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * t * (t * (t * 6.0 - 15.0) + 10.0)


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def blend_poses(
    pose_a: Tuple[Vec3, PoseDict],
    pose_b: Tuple[Vec3, PoseDict],
    t: float,
) -> Tuple[Vec3, PoseDict]:
    ha, ea = pose_a
    hb, eb = pose_b
    hips = (lerp(ha[0], hb[0], t), lerp(ha[1], hb[1], t), lerp(ha[2], hb[2], t))
    keys = set(ea.keys()) | set(eb.keys())
    out: PoseDict = {}
    for k in keys:
        va = ea.get(k, (0.0, 0.0, 0.0))
        vb = eb.get(k, (0.0, 0.0, 0.0))
        out[k] = (lerp(va[0], vb[0], t), lerp(va[1], vb[1], t), lerp(va[2], vb[2], t))
    return hips, out


def solve_grounded_hips_y(
    eulers: PoseDict,
    extra_lift: float = 0.0,
    sole_offset: float = 0.06,
) -> float:
    """
    Analytical forward kinematics over Hips -> UpperLeg -> LowerLeg -> Foot.
    Returns the exact Hips Y delta (relative to rest Y=0.94) so the lowest foot sole point
    touches `extra_lift` above the floor plane Y=0.
    """
    hips_rest_y = BONES[BONE_INDEX["Hips"]][2][1]
    q_hips = quat_from_euler_xyz(*eulers.get("Hips", (0.0, 0.0, 0.0)))

    min_sole_y = 1e9
    for side in ("Left", "Right"):
        off_u = BONES[BONE_INDEX[f"{side}UpperLeg"]][2]
        off_l = BONES[BONE_INDEX[f"{side}LowerLeg"]][2]
        off_f = BONES[BONE_INDEX[f"{side}Foot"]][2]

        q_u = quat_mul(q_hips, quat_from_euler_xyz(*eulers.get(f"{side}UpperLeg", (0.0, 0.0, 0.0))))
        q_l = quat_mul(q_u, quat_from_euler_xyz(*eulers.get(f"{side}LowerLeg", (0.0, 0.0, 0.0))))
        q_f = quat_mul(q_l, quat_from_euler_xyz(*eulers.get(f"{side}Foot", (0.0, 0.0, 0.0))))

        p_u = v_add((0.0, hips_rest_y, 0.0), quat_rotate_vec(q_hips, off_u))
        p_l = v_add(p_u, quat_rotate_vec(q_u, off_l))
        p_f = v_add(p_l, quat_rotate_vec(q_l, off_f))

        # Check heel and forefoot contact points on the foot sole so pitched feet never dip below Y=0.
        heel = v_add(p_f, quat_rotate_vec(q_f, (0.0, -sole_offset, -0.03)))
        ball = v_add(p_f, quat_rotate_vec(q_f, (0.0, -sole_offset, 0.11)))
        min_sole_y = min(min_sole_y, heel[1], ball[1])

    return extra_lift - min_sole_y


# --- Binary glTF 2.0 Buffer & Sculpted Procedural Mesh Builder ---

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


class _MaterialBucket:
    def __init__(self, include_colors: bool) -> None:
        self.include_colors = include_colors
        self.positions: List[Vec3] = []
        self.normals: List[Vec3] = []
        self.colors: List[Tuple[float, float, float, float]] = []
        self.joints: List[Tuple[int, int, int, int]] = []
        self.weights: List[Tuple[float, float, float, float]] = []
        self.indices: List[int] = []
        self.morphs: Dict[str, List[Vec3]] = {name: [] for name in MORPH_TARGET_NAMES}

    def add_vertex(
        self,
        pos: Vec3,
        norm: Vec3,
        bone_idx: int,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
        morph_deltas: Optional[Dict[str, Vec3]] = None,
        bone2_idx: int = 0,
        weight2: float = 0.0,
    ) -> int:
        idx = len(self.positions)
        self.positions.append(pos)
        self.normals.append(v_norm(norm))
        if self.include_colors:
            self.colors.append(color)
        w1 = max(0.0, 1.0 - weight2)
        self.joints.append((bone_idx, bone2_idx, 0, 0))
        self.weights.append((w1, weight2, 0.0, 0.0))
        for mname in MORPH_TARGET_NAMES:
            if morph_deltas and mname in morph_deltas:
                self.morphs[mname].append(morph_deltas[mname])
            else:
                self.morphs[mname].append((0.0, 0.0, 0.0))
        return idx


class CharacterMeshBuilder:
    """
    Smooth procedural sculpted humanoid mesh builder generating glTF 2.0 primitives with
    smooth vertex normals, articulated joint spheres, optional subtle AO vertex colors,
    and 5 built-in lip-sync/expression morph targets (`aa`, `ee`, `ou`, `blink`, `happy`).
    """

    def __init__(
        self,
        bone_offsets: Sequence[Tuple[str, str | None, Vec3]],
        materials: List[dict],
        include_vertex_colors: bool = False,
    ) -> None:
        self.bone_offsets = list(bone_offsets)
        self.world = compute_world_positions(self.bone_offsets)
        self.bone_index = {name: i for i, (name, _, _) in enumerate(self.bone_offsets)}
        self.materials = materials
        self.include_vertex_colors = include_vertex_colors
        self.buckets = [_MaterialBucket(include_vertex_colors) for _ in range(len(materials))]

    def _shade_color(
        self,
        base_rgba: Tuple[float, float, float, float],
        ny: float,
    ) -> Tuple[float, float, float, float]:
        # Gentle studio ambient-occlusion shading (slightly brighter upward-facing, soft shadow under).
        ao = 0.88 + 0.12 * (0.5 + 0.5 * max(-1.0, min(1.0, ny)))
        return (
            min(1.0, base_rgba[0] * ao),
            min(1.0, base_rgba[1] * ao),
            min(1.0, base_rgba[2] * ao),
            base_rgba[3],
        )

    def add_ellipsoid(
        self,
        mat_idx: int,
        bone_name: str,
        local_center: Vec3,
        radii: Vec3,
        seg_u: int = 14,
        seg_v: int = 10,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
        morph_fn: Optional[Callable[[float, float, float], Dict[str, Vec3]]] = None,
    ) -> None:
        b = self.buckets[mat_idx]
        bi = self.bone_index[bone_name]
        bx, by, bz = self.world[bone_name]
        cx, cy, cz = bx + local_center[0], by + local_center[1], bz + local_center[2]
        rx, ry, rz = radii

        ring_starts: List[int] = []
        for iv in range(seg_v + 1):
            phi = math.pi * (iv / seg_v)  # 0 (top +Y) -> pi (bottom -Y)
            sp = math.sin(phi)
            cp = math.cos(phi)
            ring_starts.append(len(b.positions))
            for iu in range(seg_u + 1):
                theta = 2.0 * math.pi * (iu / seg_u)
                ux = sp * math.cos(theta)
                uy = cp
                uz = sp * math.sin(theta)
                px = cx + rx * ux
                py = cy + ry * uy
                pz = cz + rz * uz
                nx = ux / max(rx, 1e-4)
                ny = uy / max(ry, 1e-4)
                nz = uz / max(rz, 1e-4)
                md = morph_fn(ux, uy, uz) if morph_fn else None
                b.add_vertex((px, py, pz), (nx, ny, nz), bi, self._shade_color(color, uy), md)

        stride = seg_u + 1
        for iv in range(seg_v):
            r0 = ring_starts[iv]
            r1 = ring_starts[iv + 1]
            for iu in range(seg_u):
                a = r0 + iu
                c = r0 + iu + 1
                d = r1 + iu
                e = r1 + iu + 1
                if iv > 0:
                    b.indices.extend([a, c, d])
                if iv < seg_v - 1:
                    b.indices.extend([c, e, d])

    def add_tapered_capsule(
        self,
        mat_idx: int,
        bone_name: str,
        local_p0: Vec3,
        local_p1: Vec3,
        r0: float,
        r1: float,
        seg_u: int = 14,
        cap_rings: int = 4,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        b = self.buckets[mat_idx]
        bi = self.bone_index[bone_name]
        bw = self.world[bone_name]
        p0 = v_add(bw, local_p0)
        p1 = v_add(bw, local_p1)

        axis = v_sub(p1, p0)
        length = math.sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2])
        if length < 1e-5:
            self.add_ellipsoid(mat_idx, bone_name, local_p0, (r0, r0, r0), seg_u, 8, color)
            return

        ax = (axis[0] / length, axis[1] / length, axis[2] / length)
        ref = (0.0, 0.0, 1.0) if abs(ax[2]) < 0.9 else (1.0, 0.0, 0.0)
        t1 = v_norm(v_cross(ref, ax))
        t2 = v_norm(v_cross(ax, t1))

        # Build profile along axis: bottom cap (around p0) -> middle rings -> top cap (around p1)
        profile: List[Tuple[Vec3, float, float]] = []
        # Bottom hemisphere (from south pole at -r0 to equator 0)
        for i in range(cap_rings + 1):
            ang = -math.pi * 0.5 + (math.pi * 0.5) * (i / cap_rings)
            ca, sa = math.cos(ang), math.sin(ang)
            center = (p0[0] + ax[0] * r0 * sa, p0[1] + ax[1] * r0 * sa, p0[2] + ax[2] * r0 * sa)
            profile.append((center, max(1e-4, r0 * ca), sa))
        # Mid-shaft subdivision for smooth shading & subtle muscle curve
        for k in (0.33, 0.67):
            c = (lerp(p0[0], p1[0], k), lerp(p0[1], p1[1], k), lerp(p0[2], p1[2], k))
            rk = lerp(r0, r1, k) * (1.0 + 0.04 * math.sin(k * math.pi))
            profile.append((c, rk, 0.0))
        # Top hemisphere (from equator 0 to north pole +r1)
        for i in range(cap_rings + 1):
            ang = (math.pi * 0.5) * (i / cap_rings)
            ca, sa = math.cos(ang), math.sin(ang)
            center = (p1[0] + ax[0] * r1 * sa, p1[1] + ax[1] * r1 * sa, p1[2] + ax[2] * r1 * sa)
            profile.append((center, max(1e-4, r1 * ca), sa))

        ring_starts: List[int] = []
        for center, rad, axial_n in profile:
            ring_starts.append(len(b.positions))
            radial_n = math.sqrt(max(0.0, 1.0 - axial_n * axial_n))
            for iu in range(seg_u + 1):
                theta = 2.0 * math.pi * (iu / seg_u)
                ct, st = math.cos(theta), math.sin(theta)
                rdir = (
                    t1[0] * ct + t2[0] * st,
                    t1[1] * ct + t2[1] * st,
                    t1[2] * ct + t2[2] * st,
                )
                pos = (center[0] + rdir[0] * rad, center[1] + rdir[1] * rad, center[2] + rdir[2] * rad)
                norm = (
                    rdir[0] * radial_n + ax[0] * axial_n,
                    rdir[1] * radial_n + ax[1] * axial_n,
                    rdir[2] * radial_n + ax[2] * axial_n,
                )
                b.add_vertex(pos, norm, bi, self._shade_color(color, norm[1]))

        for ir in range(len(profile) - 1):
            r_a = ring_starts[ir]
            r_b = ring_starts[ir + 1]
            for iu in range(seg_u):
                v00 = r_a + iu
                v01 = r_a + iu + 1
                v10 = r_b + iu
                v11 = r_b + iu + 1
                b.indices.extend([v00, v10, v01, v01, v10, v11])

    def add_loft(
        self,
        mat_idx: int,
        bone_name: str,
        local_origin: Vec3,
        rings: Sequence[Tuple[float, float, float, float]],
        seg_u: int = 16,
        cap_bottom: bool = True,
        cap_top: bool = True,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        """
        Smooth organic lathe/loft along local Y.
        Each ring is (y_offset, rx, rz, z_shift).
        """
        b = self.buckets[mat_idx]
        bi = self.bone_index[bone_name]
        bx, by, bz = v_add(self.world[bone_name], local_origin)

        # Estimate vertical slope normals per ring
        n_rings = len(rings)
        ring_starts: List[int] = []
        for ir, (ry_off, rx, rz, z_off) in enumerate(rings):
            ir_prev = max(0, ir - 1)
            ir_next = min(n_rings - 1, ir + 1)
            dy = max(1e-4, rings[ir_next][0] - rings[ir_prev][0])
            dr_avg = 0.5 * ((rings[ir_next][1] - rings[ir_prev][1]) + (rings[ir_next][2] - rings[ir_prev][2]))
            ny_slope = -dr_avg / dy

            ring_starts.append(len(b.positions))
            for iu in range(seg_u + 1):
                theta = 2.0 * math.pi * (iu / seg_u)
                ct, st = math.cos(theta), math.sin(theta)
                px = bx + rx * ct
                py = by + ry_off
                pz = bz + z_off + rz * st
                nx = ct / max(rx, 1e-4)
                nz = st / max(rz, 1e-4)
                rlen = math.sqrt(nx * nx + nz * nz)
                norm = (nx / rlen, ny_slope, nz / rlen)
                b.add_vertex((px, py, pz), norm, bi, self._shade_color(color, norm[1]))

        for ir in range(n_rings - 1):
            r0 = ring_starts[ir]
            r1 = ring_starts[ir + 1]
            for iu in range(seg_u):
                a = r0 + iu
                c = r0 + iu + 1
                d = r1 + iu
                e = r1 + iu + 1
                b.indices.extend([a, d, c, c, d, e])

        if cap_bottom:
            y0, _, _, z0 = rings[0]
            center_i = b.add_vertex((bx, by + y0, bz + z0), (0.0, -1.0, 0.0), bi, self._shade_color(color, -1.0))
            r0 = ring_starts[0]
            for iu in range(seg_u):
                b.indices.extend([center_i, r0 + iu + 1, r0 + iu])

        if cap_top:
            yt, _, _, zt = rings[-1]
            center_i = b.add_vertex((bx, by + yt, bz + zt), (0.0, 1.0, 0.0), bi, self._shade_color(color, 1.0))
            rt = ring_starts[-1]
            for iu in range(seg_u):
                b.indices.extend([center_i, rt + iu, rt + iu + 1])

    def add_beveled_box(
        self,
        mat_idx: int,
        bone_name: str,
        local_center: Vec3,
        size: Vec3,
        bevel: float = 0.012,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        """Sleek chamfered box approximated via a 4-ring beveled rounded loft for clean specular highlights."""
        sx, sy, sz = size
        bv = min(bevel, sx * 0.22, sy * 0.22, sz * 0.22)
        hx, hy, hz = sx * 0.5, sy * 0.5, sz * 0.5
        rings = [
            (-hy, hx - bv, hz - bv, 0.0),
            (-hy + bv, hx, hz, 0.0),
            (hy - bv, hx, hz, 0.0),
            (hy, hx - bv, hz - bv, 0.0),
        ]
        self.add_loft(mat_idx, bone_name, local_center, rings, seg_u=8, cap_bottom=True, cap_top=True, color=color)

    def add_expressive_face(
        self,
        mat_eyes: int,
        mat_mouth: int,
        bone_name: str,
        head_center: Vec3,
        head_rx: float,
        head_ry: float,
        head_rz: float,
        is_visor: bool = False,
        eye_color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
        mouth_color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        hx, hy, hz = head_center
        if is_visor:
            # Curved optical visor band with subtle blink/happy expression morphs
            def visor_morph(ux: float, uy: float, uz: float) -> Dict[str, Vec3]:
                return {
                    "blink": (0.0, -uy * 0.022, 0.0),
                    "happy": (0.0, 0.008 * (1.0 - ux * ux) - 0.004 * uy, 0.0),
                }

            self.add_ellipsoid(
                mat_eyes,
                bone_name,
                (hx, hy + head_ry * 0.10, hz + head_rz * 0.84),
                (head_rx * 0.78, head_ry * 0.23, head_rz * 0.28),
                seg_u=16,
                seg_v=8,
                color=eye_color,
                morph_fn=visor_morph,
            )
        else:
            # Left & Right sculpted expressive eyes
            eye_y = hy + head_ry * 0.08
            eye_z = hz + head_rz * 0.88
            eye_dx = head_rx * 0.36
            erx = head_rx * 0.16
            ery = head_ry * 0.15
            erz = head_rz * 0.10

            for side in (-1.0, 1.0):
                def make_eye_morph():
                    def _m(ux: float, uy: float, uz: float) -> Dict[str, Vec3]:
                        return {
                            "blink": (0.0, -uy * ery * 0.88, 0.0),
                            "happy": (0.0, -uy * ery * 0.55 + (1.0 - ux * ux) * ery * 0.38, 0.0),
                        }
                    return _m

                self.add_ellipsoid(
                    mat_eyes,
                    bone_name,
                    (hx + side * eye_dx, eye_y, eye_z),
                    (erx, ery, erz),
                    seg_u=12,
                    seg_v=8,
                    color=eye_color,
                    morph_fn=make_eye_morph(),
                )

        # Expressive Lip-Sync Mouth Strip (drives aa / ee / ou / happy cleanly!)
        m_y = hy - head_ry * 0.42
        m_z = hz + head_rz * 0.86
        mrx = head_rx * 0.22
        mry = head_ry * 0.048
        mrz = head_rz * 0.055

        def mouth_morph(ux: float, uy: float, uz: float) -> Dict[str, Vec3]:
            return {
                "aa": (-ux * mrx * 0.16, uy * mry * 2.5 - mry * 0.9, uz * 0.002),
                "ee": (ux * mrx * 0.48, uy * mry * 0.80, 0.0),
                "ou": (-ux * mrx * 0.42, uy * mry * 1.7 - mry * 0.4, 0.004),
                "happy": (ux * mrx * 0.36, (ux * ux) * mry * 2.0 + mry * 0.30, 0.001),
            }

        self.add_ellipsoid(
            mat_mouth,
            bone_name,
            (hx, m_y, m_z),
            (mrx, mry, mrz),
            seg_u=12,
            seg_v=8,
            color=mouth_color,
            morph_fn=mouth_morph,
        )

    def add_sculpted_hand(
        self,
        mat_hand: int,
        mat_joint: int,
        bone_name: str,
        side: float,
        scale: float = 1.0,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        """Articulated wrist sphere + sculpted palm + tapered fingers + angled thumb (side=+1 Left, -1 Right)."""
        s = scale
        # Wrist joint sphere
        self.add_ellipsoid(mat_joint, bone_name, (0.0, 0.0, 0.0), (0.030 * s, 0.028 * s, 0.030 * s), 10, 8, color)
        # Sculpted palm
        self.add_ellipsoid(mat_hand, bone_name, (0.0, -0.048 * s, 0.006 * s), (0.024 * s, 0.048 * s, 0.038 * s), 12, 8, color)
        # Slightly curled finger cluster
        self.add_tapered_capsule(
            mat_hand, bone_name,
            (0.0, -0.075 * s, 0.008 * s),
            (-side * 0.010 * s, -0.132 * s, 0.014 * s),
            0.022 * s, 0.014 * s, seg_u=10, cap_rings=3, color=color,
        )
        # Thumb pointing slightly forward and inward
        self.add_tapered_capsule(
            mat_hand, bone_name,
            (-side * 0.010 * s, -0.035 * s, 0.030 * s),
            (-side * 0.020 * s, -0.078 * s, 0.056 * s),
            0.014 * s, 0.010 * s, seg_u=8, cap_rings=3, color=color,
        )

    def add_sculpted_foot(
        self,
        mat_shoe: int,
        mat_joint: int,
        bone_name: str,
        ankle_y: float = 0.06,
        scale: float = 1.0,
        color: Tuple[float, float, float, float] = (1.0, 1.0, 1.0, 1.0),
    ) -> None:
        """Ankle sphere + sculpted boot/sneaker whose sole rests cleanly on Y=0."""
        s = scale
        self.add_ellipsoid(mat_joint, bone_name, (0.0, 0.0, 0.0), (0.040 * s, 0.036 * s, 0.042 * s), 12, 8, color)
        sole_y = -ankle_y
        # Heel-to-forefoot rounded sneaker capsule resting at sole_y
        mid_y = sole_y + 0.030 * s
        self.add_tapered_capsule(
            mat_shoe, bone_name,
            (0.0, mid_y, -0.028 * s),
            (0.0, mid_y - 0.004 * s, 0.125 * s),
            0.044 * s, 0.036 * s, seg_u=12, cap_rings=4, color=color,
        )
        # Flat sole pad directly touching Y=0
        self.add_beveled_box(
            mat_joint, bone_name,
            (0.0, sole_y + 0.010 * s, 0.046 * s),
            (0.088 * s, 0.020 * s, 0.210 * s),
            bevel=0.008 * s,
            color=color,
        )

    def export_glb(self, output_path: Path, scene_name: str) -> None:
        buf = BinaryBufferBuilder()
        children_map: Dict[int, List[int]] = {i: [] for i in range(len(self.bone_offsets))}
        for idx, (_, parent, _) in enumerate(self.bone_offsets):
            if parent is not None:
                children_map[self.bone_index[parent]].append(idx)

        nodes: List[dict] = []
        for idx, (name, _, offset) in enumerate(self.bone_offsets):
            node: dict = {
                "name": name,
                "translation": [round(float(offset[0]), 5), round(float(offset[1]), 5), round(float(offset[2]), 5)],
                "rotation": [0.0, 0.0, 0.0, 1.0],
            }
            if children_map[idx]:
                node["children"] = children_map[idx]
            nodes.append(node)

        joint_indices = list(range(len(self.bone_offsets)))
        primitives: List[dict] = []

        for mat_idx, b in enumerate(self.buckets):
            if not b.positions:
                continue

            min_pos = [min(p[i] for p in b.positions) for i in range(3)]
            max_pos = [max(p[i] for p in b.positions) for i in range(3)]

            pos_acc = buf.add_accessor(
                b"".join(struct.pack("<fff", *p) for p in b.positions),
                5126, "VEC3", len(b.positions), 34962, min_pos, max_pos,
            )
            norm_acc = buf.add_accessor(
                b"".join(struct.pack("<fff", *n) for n in b.normals),
                5126, "VEC3", len(b.normals), 34962,
            )
            joint_acc = buf.add_accessor(
                b"".join(struct.pack("<HHHH", *j) for j in b.joints),
                5123, "VEC4", len(b.joints), 34962,
            )
            weight_acc = buf.add_accessor(
                b"".join(struct.pack("<ffff", *w) for w in b.weights),
                5126, "VEC4", len(b.weights), 34962,
            )
            idx_max = max(b.indices)
            if idx_max < 65536:
                idx_acc = buf.add_accessor(
                    b"".join(struct.pack("<H", i) for i in b.indices),
                    5123, "SCALAR", len(b.indices), 34963, [0], [idx_max],
                )
            else:
                idx_acc = buf.add_accessor(
                    b"".join(struct.pack("<I", i) for i in b.indices),
                    5125, "SCALAR", len(b.indices), 34963, [0], [idx_max],
                )

            attrs = {
                "POSITION": pos_acc,
                "NORMAL": norm_acc,
                "JOINTS_0": joint_acc,
                "WEIGHTS_0": weight_acc,
            }
            if b.include_colors and b.colors:
                col_acc = buf.add_accessor(
                    b"".join(struct.pack("<ffff", *c) for c in b.colors),
                    5126, "VEC4", len(b.colors), 34962,
                )
                attrs["COLOR_0"] = col_acc

            # Morph targets (same count on every primitive per glTF 2.0 spec)
            targets: List[dict] = []
            for mname in MORPH_TARGET_NAMES:
                deltas = b.morphs[mname]
                dmin = [min(d[i] for d in deltas) for i in range(3)]
                dmax = [max(d[i] for d in deltas) for i in range(3)]
                d_acc = buf.add_accessor(
                    b"".join(struct.pack("<fff", *d) for d in deltas),
                    5126, "VEC3", len(deltas), 34962, dmin, dmax,
                )
                targets.append({"POSITION": d_acc})

            primitives.append(
                {
                    "attributes": attrs,
                    "indices": idx_acc,
                    "material": mat_idx,
                    "targets": targets,
                }
            )

        ibm_bytes = bytearray()
        for name, _, _ in self.bone_offsets:
            wx, wy, wz = self.world[name]
            ibm_bytes.extend(
                struct.pack(
                    "<16f",
                    1.0, 0.0, 0.0, 0.0,
                    0.0, 1.0, 0.0, 0.0,
                    0.0, 0.0, 1.0, 0.0,
                    -wx, -wy, -wz, 1.0,
                )
            )
        ibm_acc = buf.add_accessor(bytes(ibm_bytes), 5126, "MAT4", len(self.bone_offsets))

        mesh_node_idx = len(nodes)
        nodes.append({"name": f"{scene_name}Mesh", "mesh": 0, "skin": 0})
        char_root_idx = len(nodes)
        nodes.append({"name": scene_name, "children": [0, mesh_node_idx]})

        gltf = {
            "asset": {
                "version": "2.0",
                "generator": "modular-render sculpted CC0 asset generator",
            },
            "scene": 0,
            "scenes": [{"name": f"{scene_name}Scene", "nodes": [char_root_idx]}],
            "nodes": nodes,
            "meshes": [
                {
                    "name": f"{scene_name}Mesh",
                    "primitives": primitives,
                    "weights": [0.0] * len(MORPH_TARGET_NAMES),
                    "extras": {"targetNames": MORPH_TARGET_NAMES},
                }
            ],
            "skins": [
                {
                    "name": "HumanoidSkeleton",
                    "inverseBindMatrices": ibm_acc,
                    "skeleton": 0,
                    "joints": joint_indices,
                }
            ],
            "materials": self.materials,
            "buffers": [{"byteLength": len(buf.data)}],
            "bufferViews": buf.buffer_views,
            "accessors": buf.accessors,
        }
        write_glb(output_path, gltf, bytes(buf.data))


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
    """
    Upgraded CC0 Studio Mannequin: sculpted Bandai/artist-figure silhouette with smooth
    organic torso, articulated joint spheres, sculpted hands/sneakers, and expressive
    lip-sync/blink facial morphs. Kept untextured (no COLOR_0) so Character TintColor works cleanly.
    """
    mats = [
        {
            "name": "MannequinBody",
            "pbrMetallicRoughness": {
                "baseColorFactor": [0.87, 0.89, 0.92, 1.0],
                "metallicFactor": 0.04,
                "roughnessFactor": 0.48,
            },
        },
        {
            "name": "MannequinJoints",
            "pbrMetallicRoughness": {
                "baseColorFactor": [0.22, 0.54, 0.66, 1.0],
                "metallicFactor": 0.14,
                "roughnessFactor": 0.40,
            },
        },
        {
            "name": "MannequinFace",
            "pbrMetallicRoughness": {
                "baseColorFactor": [0.09, 0.12, 0.18, 1.0],
                "metallicFactor": 0.22,
                "roughnessFactor": 0.22,
            },
        },
        {
            "name": "MannequinMouth",
            "pbrMetallicRoughness": {
                "baseColorFactor": [0.20, 0.24, 0.32, 1.0],
                "metallicFactor": 0.05,
                "roughnessFactor": 0.35,
            },
        },
    ]

    mb = CharacterMeshBuilder(BONES, mats, include_vertex_colors=False)

    # Sculpted pelvis / hips
    mb.add_loft(
        1, "Hips", (0.0, 0.0, 0.0),
        [(-0.075, 0.105, 0.080, 0.0), (-0.015, 0.142, 0.102, 0.004), (0.055, 0.130, 0.095, 0.002), (0.095, 0.112, 0.085, 0.0)],
        seg_u=18,
    )
    # Tapered waist / abdomen
    mb.add_loft(
        0, "Spine", (0.0, 0.0, 0.0),
        [(-0.03, 0.112, 0.084, 0.0), (0.04, 0.108, 0.082, 0.004), (0.14, 0.125, 0.092, 0.006), (0.22, 0.142, 0.102, 0.004)],
        seg_u=18,
    )
    # Sculpted ribcage / chest + chest emblem band
    mb.add_loft(
        0, "Chest", (0.0, 0.0, 0.0),
        [(-0.03, 0.138, 0.098, 0.002), (0.05, 0.162, 0.112, 0.012), (0.13, 0.168, 0.106, 0.006), (0.19, 0.115, 0.080, -0.004)],
        seg_u=18,
    )
    mb.add_ellipsoid(1, "Chest", (0.0, 0.085, 0.108), (0.075, 0.022, 0.014), seg_u=12, seg_v=8)

    # Neck & sculpted oval head + face morphs
    mb.add_tapered_capsule(1, "Neck", (0.0, 0.015, 0.0), (0.0, 0.085, 0.0), 0.042, 0.036, seg_u=14)
    mb.add_loft(
        0, "Head", (0.0, 0.0, 0.0),
        [
            (0.000, 0.046, 0.052, 0.008),   # chin base
            (0.035, 0.076, 0.084, 0.010),   # jawline
            (0.085, 0.094, 0.102, 0.006),   # cheeks
            (0.140, 0.098, 0.108, 0.000),   # brow / temples
            (0.192, 0.088, 0.098, -0.004),  # crown
            (0.224, 0.050, 0.056, -0.006),  # top
        ],
        seg_u=18,
    )
    # Subtle sculpted ears
    for s in (1.0, -1.0):
        mb.add_ellipsoid(0, "Head", (s * 0.095, 0.110, -0.006), (0.014, 0.026, 0.018), seg_u=8, seg_v=6)
    mb.add_expressive_face(2, 3, "Head", (0.0, 0.108, 0.005), 0.095, 0.105, 0.102, is_visor=False)

    # Arms (Left=+1, Right=-1)
    for side_name, s in (("Left", 1.0), ("Right", -1.0)):
        mb.add_tapered_capsule(1, f"{side_name}Shoulder", (0.0, 0.0, 0.0), (s * 0.095, -0.015, 0.0), 0.050, 0.052, seg_u=12)
        mb.add_ellipsoid(1, f"{side_name}UpperArm", (0.0, 0.0, 0.0), (0.052, 0.052, 0.052), 12, 8)
        mb.add_tapered_capsule(0, f"{side_name}UpperArm", (0.0, -0.02, 0.0), (0.0, -0.26, 0.0), 0.047, 0.039, seg_u=14)
        mb.add_ellipsoid(1, f"{side_name}LowerArm", (0.0, 0.0, 0.0), (0.039, 0.039, 0.039), 12, 8)
        mb.add_tapered_capsule(0, f"{side_name}LowerArm", (0.0, -0.02, 0.0), (0.0, -0.23, 0.0), 0.039, 0.030, seg_u=14)
        mb.add_sculpted_hand(0, 1, f"{side_name}Hand", side=s, scale=1.0)

    # Legs
    for side_name in ("Left", "Right"):
        mb.add_ellipsoid(1, f"{side_name}UpperLeg", (0.0, 0.0, 0.0), (0.064, 0.062, 0.064), 12, 8)
        mb.add_tapered_capsule(0, f"{side_name}UpperLeg", (0.0, -0.03, 0.0), (0.0, -0.40, 0.0), 0.064, 0.048, seg_u=14)
        mb.add_ellipsoid(1, f"{side_name}LowerLeg", (0.0, 0.0, 0.0), (0.048, 0.048, 0.048), 12, 8)
        mb.add_tapered_capsule(0, f"{side_name}LowerLeg", (0.0, -0.03, 0.0), (0.0, -0.38, 0.0), 0.050, 0.036, seg_u=14)
        mb.add_sculpted_foot(0, 1, f"{side_name}Foot", ankle_y=0.06, scale=1.0)

    mb.export_glb(output_path, "StarterHumanoid")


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
    hips_translations: List[Vec3] = []
    bone_rotations: Dict[str, List[Quat]] = {name: [] for name, _, _ in BONES}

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

    hips_t_bytes = b"".join(struct.pack("<fff", *t) for t in hips_translations)
    hips_t_acc = buf.add_accessor(hips_t_bytes, 5126, "VEC3", len(hips_translations))
    samplers.append({"input": time_acc, "interpolation": "LINEAR", "output": hips_t_acc})
    channels.append({"sampler": len(samplers) - 1, "target": {"node": BONE_INDEX["Hips"], "path": "translation"}})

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


# --- Polished Biomechanical CC0 Modular Pose Functions ---
# Coordinate convention:
#   +X = Character Left, +Y = Up, +Z = Forward
#   Downward limb (0,-L,0):
#     rx < 0 -> swings FORWARD (+Z)   |  rx > 0 -> swings BACKWARD (-Z) / knee bend
#     Left  rz > 0 -> ABDUCTS outward (+X, away from body)
#     Right rz < 0 -> ABDUCTS outward (-X, away from body)
#   Upward spine/head (0,+L,0):
#     rx > 0 -> leans/nods FORWARD (+Z)
#     ry > 0 -> turns LEFT (+X), ry < 0 -> turns RIGHT (-X)
#     rz > 0 -> tilts RIGHT (-X), rz < 0 -> tilts LEFT (+X)


def pose_stand_relaxed(u: float) -> Tuple[Vec3, PoseDict]:
    a = 2.0 * math.pi * u
    breath = math.sin(a)
    sway = math.sin(a) * 0.025
    eulers: PoseDict = {
        "Hips": (0.01, sway, 0.012 * breath),
        "Spine": (0.015 + 0.018 * breath, -sway * 0.4, -0.008 * breath),
        "Chest": (-0.01 + 0.022 * breath, -sway * 0.6, -0.006 * breath),
        "Neck": (-0.01 * breath, 0.0, 0.0),
        "Head": (-0.015 * breath, 0.045 * math.sin(a), 0.012 * math.sin(a * 0.5)),
        # Natural relaxed shoulder drop + clear outward abduction (zero torso/skirt clipping!)
        "LeftShoulder": (0.0, 0.0, 0.04 + 0.012 * breath),
        "LeftUpperArm": (0.03, 0.05, 0.17 + 0.015 * breath),
        "LeftLowerArm": (-0.22 - 0.02 * breath, 0.0, -0.04),
        "LeftHand": (0.0, 0.0, -0.04),
        "RightShoulder": (0.0, 0.0, -0.04 - 0.012 * breath),
        "RightUpperArm": (0.03, -0.05, -0.17 - 0.015 * breath),
        "RightLowerArm": (-0.22 - 0.02 * breath, 0.0, 0.04),
        "RightHand": (0.0, 0.0, 0.04),
        # Soft natural standing knee ease & slight outward stance
        "LeftUpperLeg": (-0.03, 0.02, 0.03),
        "LeftLowerLeg": (0.06, 0.0, 0.0),
        "LeftFoot": (-0.03, 0.0, -0.02),
        "RightUpperLeg": (-0.03, -0.02, -0.03),
        "RightLowerLeg": (0.06, 0.0, 0.0),
        "RightFoot": (-0.03, 0.0, 0.02),
    }
    hips_y = solve_grounded_hips_y(eulers, extra_lift=0.0)
    return (0.006 * breath, hips_y, 0.0), eulers


def _gait_leg_angles(
    phase: float,
    hip_fwd: float,
    hip_back: float,
    swing_knee: float,
    stance_knee: float,
    ankle_strike: float,
    ankle_push: float,
) -> Tuple[float, float, float]:
    """
    Biomechanical single-leg gait angles at phase in [0, 1):
      0.00 = Mid-Swing (passing through vertical, knee flexed to clear ground)
      0.25 = Heel-Strike (leg extended forward, knee nearly straight, ankle dorsiflexed)
      0.50 = Mid-Stance (weight over foot, soft knee cushion, ankle flat)
      0.75 = Toe-Off (leg extended back, pushing off with plantarflexion)
    """
    p = phase % 1.0
    a = 2.0 * math.pi * p
    # Hip pitch: negative = forward, positive = backward
    # sin(a) peaks +1 at 0.25 (heel-strike -> hip_fwd < 0) and -1 at 0.75 (toe-off -> hip_back > 0)
    s = math.sin(a)
    hip_rx = -hip_fwd * max(0.0, s) + hip_back * max(0.0, -s)
    # Add slight second harmonic so swing advances briskly
    hip_rx += -0.04 * math.sin(2.0 * a)

    # Knee flexion (positive = bends backward):
    # Peaks during swing (around p=0.95..0.05 where cos(a) > 0), small loading cushion in stance (p=0.35..0.55)
    swing_wave = max(0.0, math.cos(a - 0.18)) ** 1.35
    stance_cushion = max(0.0, -math.cos(a - 0.25)) ** 1.5
    knee_rx = swing_knee * swing_wave + stance_knee * stance_cushion

    # Foot pitch: dorsiflex (-) at heel-strike (p=0.25), flat at mid-stance (0.50), plantarflex (+) at toe-off (0.75)
    foot_rx = -ankle_strike * max(0.0, s) + ankle_push * max(0.0, -s) - 0.14 * swing_wave
    return hip_rx, knee_rx, foot_rx


def walk_pose_at_phase(phase: float, amplitude: float = 1.0) -> Tuple[Vec3, PoseDict]:
    p = phase % 1.0
    a = 2.0 * math.pi * p
    s = math.sin(a) * amplitude  # +1 at Left heel-strike (0.25), -1 at Right heel-strike (0.75)

    # Left leg at phase p (mid-swing at 0.0, heel-strike at 0.25, mid-stance at 0.5, toe-off at 0.75)
    l_hip, l_knee, l_foot = _gait_leg_angles(
        p, hip_fwd=0.44 * amplitude, hip_back=0.34 * amplitude,
        swing_knee=0.68 * amplitude, stance_knee=0.14 * amplitude,
        ankle_strike=0.14 * amplitude, ankle_push=0.22 * amplitude,
    )
    # Right leg offset by 0.5 cycle
    r_hip, r_knee, r_foot = _gait_leg_angles(
        p + 0.5, hip_fwd=0.44 * amplitude, hip_back=0.34 * amplitude,
        swing_knee=0.68 * amplitude, stance_knee=0.14 * amplitude,
        ankle_strike=0.14 * amplitude, ankle_push=0.22 * amplitude,
    )

    # Opposite arm swing: when Left leg is forward (s > 0), Left arm swings back (+rx) & Right arm swings forward (-rx)
    l_arm_rx = 0.36 * s + 0.03
    r_arm_rx = -0.36 * s + 0.03
    l_elbow_rx = -0.22 - 0.26 * max(0.0, -s)
    r_elbow_rx = -0.22 - 0.26 * max(0.0, s)

    eulers: PoseDict = {
        "Hips": (0.04 * amplitude, -0.07 * s, 0.032 * math.cos(a) * amplitude),
        "Spine": (0.03 * amplitude, 0.05 * s, -0.020 * math.cos(a) * amplitude),
        "Chest": (0.02 * amplitude, 0.08 * s, -0.015 * math.cos(a) * amplitude),
        "Neck": (-0.02 * amplitude, -0.03 * s, 0.0),
        "Head": (-0.03 * amplitude, -0.04 * s, 0.0),
        "LeftShoulder": (0.04 * s, 0.0, 0.04),
        "LeftUpperArm": (l_arm_rx, 0.06, 0.18 + 0.03 * abs(s)),
        "LeftLowerArm": (l_elbow_rx, 0.0, -0.04),
        "LeftHand": (0.0, 0.0, -0.04),
        "RightShoulder": (-0.04 * s, 0.0, -0.04),
        "RightUpperArm": (r_arm_rx, -0.06, -0.18 - 0.03 * abs(s)),
        "RightLowerArm": (r_elbow_rx, 0.0, 0.04),
        "RightHand": (0.0, 0.0, 0.04),
        "LeftUpperLeg": (l_hip, 0.0, 0.035),
        "LeftLowerLeg": (l_knee, 0.0, 0.0),
        "LeftFoot": (l_foot, 0.0, -0.02),
        "RightUpperLeg": (r_hip, 0.0, -0.035),
        "RightLowerLeg": (r_knee, 0.0, 0.0),
        "RightFoot": (r_foot, 0.0, 0.02),
    }
    hips_y = solve_grounded_hips_y(eulers, extra_lift=0.0)
    # Natural lateral weight shift over the stance foot (Right stance at p=0.0 -> -X, Left stance at p=0.5 -> +X)
    hips_x = -0.018 * math.cos(a) * amplitude
    return (hips_x, hips_y, 0.0), eulers


def pose_walk_start(u: float) -> Tuple[Vec3, PoseDict]:
    """Smooth step-off from exact stand_relaxed(0.0) into exact walk_casual(0.0)."""
    t = smootherstep(u)
    stand = pose_stand_relaxed(0.0)
    # Build momentum over a quarter-step then land exactly on walk_pose(0.0)
    walk_target = walk_pose_at_phase(0.0, amplitude=1.0)
    base = blend_poses(stand, walk_target, t)
    # Subtle forward weight transfer lean during initiation
    lean = math.sin(u * math.pi) * 0.04
    hips, e = base
    e["Spine"] = (e["Spine"][0] + lean, e["Spine"][1], e["Spine"][2])
    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2]), e


def pose_walk_stop(u: float) -> Tuple[Vec3, PoseDict]:
    """Smooth deceleration from exact walk_casual(0.0) back to exact stand_relaxed(0.0)."""
    t = smootherstep(u)
    walk_src = walk_pose_at_phase(0.0, amplitude=1.0)
    stand = pose_stand_relaxed(0.0)
    base = blend_poses(walk_src, stand, t)
    hips, e = base
    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2]), e


def run_pose_at_phase(phase: float, amplitude: float = 1.0) -> Tuple[Vec3, PoseDict]:
    """
    Athletic energetic run sharing the EXACT same passing-phase convention as walk_casual
    (u=0.0 Left passing, u=0.5 Right passing) for seamless walk <-> jog <-> run switching.
    """
    p = phase % 1.0
    a = 2.0 * math.pi * p
    s = math.sin(a) * amplitude

    l_hip, l_knee, l_foot = _gait_leg_angles(
        p, hip_fwd=0.76 * amplitude, hip_back=0.56 * amplitude,
        swing_knee=1.32 * amplitude, stance_knee=0.28 * amplitude,
        ankle_strike=0.12 * amplitude, ankle_push=0.34 * amplitude,
    )
    r_hip, r_knee, r_foot = _gait_leg_angles(
        p + 0.5, hip_fwd=0.76 * amplitude, hip_back=0.56 * amplitude,
        swing_knee=1.32 * amplitude, stance_knee=0.28 * amplitude,
        ankle_strike=0.12 * amplitude, ankle_push=0.34 * amplitude,
    )

    l_arm_rx = 0.72 * s - 0.05
    r_arm_rx = -0.72 * s - 0.05
    l_elbow_rx = -1.25 - 0.25 * max(0.0, -s)
    r_elbow_rx = -1.25 - 0.25 * max(0.0, s)

    eulers: PoseDict = {
        "Hips": (0.11 * amplitude, -0.11 * s, 0.04 * math.cos(a) * amplitude),
        "Spine": (0.11 * amplitude, 0.08 * s, -0.02 * math.cos(a) * amplitude),
        "Chest": (0.08 * amplitude, 0.12 * s, -0.02 * math.cos(a) * amplitude),
        "Neck": (-0.08 * amplitude, -0.04 * s, 0.0),
        "Head": (-0.12 * amplitude, -0.05 * s, 0.0),
        "LeftShoulder": (0.06 * s, 0.0, 0.06),
        "LeftUpperArm": (l_arm_rx, 0.08, 0.24 + 0.04 * abs(s)),
        "LeftLowerArm": (l_elbow_rx, 0.0, -0.10),
        "LeftHand": (0.0, 0.0, -0.05),
        "RightShoulder": (-0.06 * s, 0.0, -0.06),
        "RightUpperArm": (r_arm_rx, -0.08, -0.24 - 0.04 * abs(s)),
        "RightLowerArm": (r_elbow_rx, 0.0, 0.10),
        "RightHand": (0.0, 0.0, 0.05),
        "LeftUpperLeg": (l_hip, 0.0, 0.03),
        "LeftLowerLeg": (l_knee, 0.0, 0.0),
        "LeftFoot": (l_foot, 0.0, -0.02),
        "RightUpperLeg": (r_hip, 0.0, -0.03),
        "RightLowerLeg": (r_knee, 0.0, 0.0),
        "RightFoot": (r_foot, 0.0, 0.02),
    }
    # Brief flight lift peaking between push-off and strike (abs(sin(a)) peaks at 0.25/0.75)
    flight = (abs(math.sin(a)) ** 2) * 0.048 * amplitude
    hips_y = solve_grounded_hips_y(eulers, extra_lift=flight)
    hips_x = -0.015 * math.cos(a) * amplitude
    return (hips_x, hips_y, 0.0), eulers


def pose_run_start(u: float) -> Tuple[Vec3, PoseDict]:
    t = smootherstep(u)
    stand = pose_stand_relaxed(0.0)
    run_target = run_pose_at_phase(0.0, amplitude=1.0)
    hips, e = blend_poses(stand, run_target, t)
    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2]), e


def pose_sit_canonical(breath: float = 0.0, head_glance: float = 0.0) -> Tuple[Vec3, PoseDict]:
    """
    Canonical seated pose shared across stand_to_sit(1.0), sit_settle, sit_idle, sit_talk,
    and sit_to_stand(0.0). Thighs horizontal, shins vertical, feet flat on Y=0, forearms
    resting comfortably ABOVE outer thighs with guaranteed arm-torso clearance.
    """
    eulers: PoseDict = {
        "Hips": (0.05, 0.0, 0.0),
        "Spine": (0.04 + 0.018 * breath, 0.0, 0.0),
        "Chest": (-0.02 + 0.020 * breath, 0.0, 0.0),
        "Neck": (-0.01 * breath, head_glance * 0.35, 0.0),
        "Head": (-0.02 + 0.015 * breath, head_glance, 0.018 * head_glance),
        # Arms reach slightly forward & outward so hands rest gracefully above the outer thighs
        "LeftShoulder": (0.03, 0.0, 0.05),
        "LeftUpperArm": (-0.36, 0.06, 0.24),
        "LeftLowerArm": (-0.64, 0.0, -0.12),
        "LeftHand": (0.06, 0.0, -0.06),
        "RightShoulder": (0.03, 0.0, -0.05),
        "RightUpperArm": (-0.36, -0.06, -0.24),
        "RightLowerArm": (-0.64, 0.0, 0.12),
        "RightHand": (0.06, 0.0, 0.06),
        # Horizontal thighs with natural slight outward V, vertical shins, flat feet
        "LeftUpperLeg": (-1.50, 0.03, 0.06),
        "LeftLowerLeg": (1.46, 0.0, 0.0),
        "LeftFoot": (-0.01, 0.0, -0.03),
        "RightUpperLeg": (-1.50, -0.03, -0.06),
        "RightLowerLeg": (1.46, 0.0, 0.0),
        "RightFoot": (-0.01, 0.0, 0.03),
    }
    hips_y = solve_grounded_hips_y(eulers, extra_lift=0.0)
    return (0.0, hips_y, -0.04), eulers


def pose_stand_to_sit(u: float) -> Tuple[Vec3, PoseDict]:
    """Natural human sit-down with forward balance counter-lean before settling onto seat."""
    t = smootherstep(u)
    stand = pose_stand_relaxed(0.0)
    sit = pose_sit_canonical(0.0)
    hips, e = blend_poses(stand, sit, t)

    # Mid-transition counterbalance forward trunk lean so center of mass stays over feet
    lean = math.sin(u * math.pi)
    e["Spine"] = (e["Spine"][0] + 0.24 * lean, e["Spine"][1], e["Spine"][2])
    e["Chest"] = (e["Chest"][0] + 0.12 * lean, e["Chest"][1], e["Chest"][2])
    e["Head"] = (e["Head"][0] - 0.16 * lean, e["Head"][1], e["Head"][2])
    # Arms swing slightly forward for balance with clear outward abduction
    e["LeftUpperArm"] = (e["LeftUpperArm"][0] - 0.18 * lean, e["LeftUpperArm"][1], e["LeftUpperArm"][2] + 0.04 * lean)
    e["RightUpperArm"] = (e["RightUpperArm"][0] - 0.18 * lean, e["RightUpperArm"][1], e["RightUpperArm"][2] - 0.04 * lean)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2] - 0.04 * lean), e


def pose_sit_to_stand(u: float) -> Tuple[Vec3, PoseDict]:
    """Natural human stand-up: lean torso forward over feet first, then push upright."""
    t = smootherstep(u)
    sit = pose_sit_canonical(0.0)
    stand = pose_stand_relaxed(0.0)
    hips, e = blend_poses(sit, stand, t)

    # Strong early forward momentum lean peaking around u=0.35
    lean = math.sin(min(1.0, u / 0.85) * math.pi) if u < 0.85 else 0.0
    e["Spine"] = (e["Spine"][0] + 0.28 * lean, e["Spine"][1], e["Spine"][2])
    e["Chest"] = (e["Chest"][0] + 0.14 * lean, e["Chest"][1], e["Chest"][2])
    e["Head"] = (e["Head"][0] - 0.18 * lean, e["Head"][1], e["Head"][2])
    e["LeftUpperArm"] = (e["LeftUpperArm"][0] - 0.20 * lean, e["LeftUpperArm"][1], e["LeftUpperArm"][2] + 0.05 * lean)
    e["RightUpperArm"] = (e["RightUpperArm"][0] - 0.20 * lean, e["RightUpperArm"][1], e["RightUpperArm"][2] - 0.05 * lean)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2] + 0.04 * lean), e


def pose_wave_hello(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Friendly right-hand wave! Raises RightUpperArm OUTWARD (-rz) and slightly forward (-rx)
    well clear of head/hair/shoulder, with crisp forearm & wrist wave oscillations.
    """
    if u < 0.24:
        raise_f = smootherstep(u / 0.24)
        wave = 0.0
    elif u < 0.78:
        raise_f = 1.0
        wave_u = (u - 0.24) / 0.54
        wave_env = math.sin(wave_u * math.pi)
        wave = math.sin(wave_u * 5.0 * math.pi) * (0.65 + 0.35 * wave_env)
    else:
        raise_f = 1.0 - smootherstep((u - 0.78) / 0.22)
        wave = 0.0

    _, e = pose_stand_relaxed(0.0)
    e["Spine"] = (e["Spine"][0] - 0.02 * raise_f, -0.05 * raise_f, -0.03 * raise_f)
    e["Chest"] = (e["Chest"][0] - 0.03 * raise_f, -0.06 * raise_f, -0.04 * raise_f)
    e["Head"] = (-0.03 * raise_f, 0.05 * raise_f, -0.08 * raise_f)
    # Right arm raises OUTWARD to character's right (-X -> negative rz!) and slightly FORWARD (+rx once raised!)
    e["RightShoulder"] = (0.0, 0.0, lerp(-0.04, -0.20, raise_f))
    e["RightUpperArm"] = (
        lerp(0.03, 0.30, raise_f),
        lerp(-0.05, 0.14, raise_f),
        lerp(-0.17, -2.08, raise_f),
    )
    # Elbow bends upward so hand sits clearly beside & slightly in front of right shoulder
    e["RightLowerArm"] = (
        lerp(-0.22, -0.35, raise_f),
        0.0,
        lerp(0.04, -0.45 + 0.42 * wave, raise_f),
    )
    e["RightHand"] = (0.0, 0.0, lerp(0.04, 0.22 * wave, raise_f))

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (0.008 * raise_f, hips_y, 0.0), e


def generate_starter_pack(pack_root: Path) -> None:
    characters_dir = pack_root / "characters"
    clips_dir = pack_root / "clips"

    build_humanoid_mannequin_glb(characters_dir / "humanoid_mannequin.glb")

    clips_spec = [
        ("stand_relaxed.glb", "StandRelaxed", 2.0, 31, pose_stand_relaxed),
        ("walk_start.glb", "WalkStart", 0.45, 15, pose_walk_start),
        ("walk_casual.glb", "WalkCasual", 1.2, 37, lambda u: walk_pose_at_phase(u, amplitude=1.0)),
        ("walk_stop.glb", "WalkStop", 0.45, 15, pose_walk_stop),
        ("run_start.glb", "RunStart", 0.38, 15, pose_run_start),
        ("run_energetic.glb", "RunEnergetic", 0.72, 29, lambda u: run_pose_at_phase(u, amplitude=1.0)),
        ("stand_to_sit.glb", "StandToSit", 0.80, 25, pose_stand_to_sit),
        ("sit_to_stand.glb", "SitToStand", 0.80, 25, pose_sit_to_stand),
        ("sit_settle.glb", "SitSettle", 0.35, 13, lambda u: pose_sit_canonical(breath=math.sin(u * math.pi) * 0.45)),
        ("sit_idle.glb", "SitIdle", 2.2, 33, lambda u: pose_sit_canonical(breath=math.sin(2.0 * math.pi * u), head_glance=0.07 * math.sin(2.0 * math.pi * u))),
        ("wave_hello.glb", "WaveHello", 1.5, 37, pose_wave_hello),
    ]

    for filename, clip_name, duration, samples, fn in clips_spec:
        build_animation_glb(clips_dir / filename, clip_name, duration, samples, fn)

    # Preserve existing characters list if already generated by generate_library_packs.py
    manifest_path = pack_root / "manifest.json"
    existing_characters = []
    if manifest_path.exists():
        try:
            existing_characters = json.loads(manifest_path.read_text(encoding="utf-8")).get("characters", [])
        except Exception:
            existing_characters = []

    manifest = {
        "schema_version": 1,
        "pack_id": "builtin_starter",
        "name": "Starter Humanoid Pack",
        "version": "1.0.0",
        "author": "modular-render contributors",
        "license": "CC0-1.0",
        "description": "Sculpted CC0 humanoid studio figures and polished modular animation set demonstrating intra-group switches, enter/exit transitions, reversed-enter exits, stance bridges, animation inheritance, and multi-character sync.",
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
                "root_velocity_mps": 1.20,
                "main": {"file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2},
                "enter": {"file": "clips/walk_start.glb", "clip": "WalkStart", "duration_seconds": 0.45},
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
                "root_velocity_mps": 2.60,
                "main": {"file": "clips/run_energetic.glb", "clip": "RunEnergetic", "duration_seconds": 0.72},
                "enter": {"file": "clips/run_start.glb", "clip": "RunStart", "duration_seconds": 0.38},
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
                "main": {"file": "clips/stand_to_sit.glb", "clip": "StandToSit", "duration_seconds": 0.80},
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
                "main": {"file": "clips/sit_to_stand.glb", "clip": "SitToStand", "duration_seconds": 0.80},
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
                "affected_body_parts": ["right_arm", "right_hand", "head"],
                "main": {"file": "clips/wave_hello.glb", "clip": "WaveHello", "duration_seconds": 1.5},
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
            {
                "schema_version": 1,
                "group_id": "locomotion",
                "animation_id": "hand_hold_walk",
                "display_name": "Hand-Hold Walk (2-Actor Sync)",
                "inherits_from": "locomotion:walk_casual",
                "tags": ["sync", "multi_character"],
                "participants": [
                    {
                        "role": "leader",
                        "clip": {"file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2},
                        "relative_offset": {"x": 0.0, "y": 0.0, "z": 0.0},
                        "relative_yaw_degrees": 0.0,
                        "contact_bone": "RightHand",
                    },
                    {
                        "role": "follower",
                        "clip": {"file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2},
                        "relative_offset": {"x": 0.62, "y": 0.0, "z": 0.0},
                        "relative_yaw_degrees": 0.0,
                        "contact_bone": "LeftHand",
                    },
                ],
            },
        ],
    }
    if existing_characters:
        manifest["characters"] = existing_characters

    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")

    # Generate matching sample lip-sync audio & Rhubarb cues for tests and starter demos.
    audio_dir = pack_root / "audio"
    audio_dir.mkdir(parents=True, exist_ok=True)
    rhubarb = {
        "metadata": {"soundFile": "audio/wave_greeting.wav", "duration": 1.60},
        "mouthCues": [
            {"start": 0.00, "end": 0.12, "value": "X"},
            {"start": 0.12, "end": 0.24, "value": "C"},
            {"start": 0.24, "end": 0.36, "value": "H"},
            {"start": 0.36, "end": 0.58, "value": "E"},
            {"start": 0.58, "end": 0.72, "value": "F"},
            {"start": 0.72, "end": 0.84, "value": "X"},
            {"start": 0.84, "end": 0.96, "value": "B"},
            {"start": 0.96, "end": 1.20, "value": "D"},
            {"start": 1.20, "end": 1.38, "value": "C"},
            {"start": 1.38, "end": 1.50, "value": "A"},
            {"start": 1.50, "end": 1.60, "value": "X"},
        ],
    }
    (audio_dir / "wave_greeting.rhubarb.json").write_text(json.dumps(rhubarb, indent=2) + "\n", encoding="utf-8")

    import wave
    sample_rate = 16000
    num_samples = int(sample_rate * 1.60)
    frames = bytearray()
    for i in range(num_samples):
        t = i / sample_rate
        voiced = (0.12 <= t < 0.72) or (0.84 <= t < 1.50)
        sample = int(14000 * math.sin(2.0 * math.pi * 320.0 * t)) if voiced else 0
        frames += struct.pack("<h", sample)
    with wave.open(str(audio_dir / "wave_greeting.wav"), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sample_rate)
        wf.writeframes(bytes(frames))

    print(f"Generated starter humanoid pack at: {pack_root}")


if __name__ == "__main__":
    import sys
    assets_root = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (Path(__file__).resolve().parent.parent / "assets")
    generate_starter_pack(assets_root / "builtin-packs" / "starter-humanoid")
