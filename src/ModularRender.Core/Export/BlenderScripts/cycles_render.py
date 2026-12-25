"""Modular Render: Headless Blender Cycles photorealistic offline render bridge."""

import json
import math
import os
import sys

import bpy

FRAME_MARKER_PREFIX = "[MR_CYCLES_FRAME]"
DEVICE_MARKER_PREFIX = "[MR_CYCLES_DEVICE]"
BLEND_SAVED_MARKER_PREFIX = "[MR_CYCLES_BLEND]"
DEFAULT_CONFIG_JSON = "{}"

_LIGHT_KIND_BY_INT = {0: "directional", 1: "point", 2: "spot", 3: "area"}
_PRESET_BY_INT = {
    0: "softstudiopbr",
    1: "goldenhourrim",
    2: "highcontrastnoir",
    3: "animecelinkoutlines",
    4: "claymannequin",
}


def load_config(argv: list[str]) -> dict[str, object]:
    if "--" not in argv:
        raise RuntimeError(
            "Expected -- --config <config_json> or "
            "-- <input_glb> <sidecar_json> <output_dir> [save_blend_path]"
        )

    args = argv[argv.index("--") + 1 :]
    if len(args) >= 2 and args[0] == "--config":
        with open(os.path.abspath(args[1]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) == 1 and args[0].lower().endswith(".json"):
        with open(os.path.abspath(args[0]), "r", encoding="utf-8") as handle:
            return dict(json.load(handle))
    if len(args) >= 3:
        cfg = dict(json.loads(DEFAULT_CONFIG_JSON))
        cfg["input_glb"] = args[0]
        cfg["sidecar_path"] = args[1]
        cfg["output_dir"] = args[2]
        if len(args) >= 4 and args[3].strip():
            cfg["save_blend_path"] = args[3].strip()
        return cfg

    raise RuntimeError(
        "Expected -- --config <config_json> or "
        "-- <input_glb> <sidecar_json> <output_dir> [save_blend_path]"
    )


def configure_cycles_device(scene, pref: str) -> str:
    if pref == "CPU":
        scene.cycles.device = "CPU"
        return "CPU"
    try:
        addon = bpy.context.preferences.addons.get("cycles")
        if addon is None:
            scene.cycles.device = "CPU"
            return "CPU"
        prefs = addon.preferences
        candidates = (
            ["OPTIX", "CUDA", "HIP", "ONEAPI", "METAL"]
            if pref == "AUTO"
            else [pref]
        )
        for backend in candidates:
            try:
                prefs.compute_device_type = backend
                if hasattr(prefs, "refresh_devices"):
                    prefs.refresh_devices()
                prefs.get_devices()
                gpu_found = False
                for dev in prefs.devices:
                    is_target_gpu = getattr(dev, "type", "CPU") == backend
                    dev.use = is_target_gpu
                    if is_target_gpu:
                        gpu_found = True
                if gpu_found:
                    scene.cycles.device = "GPU"
                    return backend
            except Exception:
                continue
    except Exception:
        pass
    scene.cycles.device = "CPU"
    return "CPU"


def find_light_object(target_name: str):
    exact = next(
        (o for o in bpy.data.objects if o.type == "LIGHT" and o.name == target_name),
        None,
    )
    if exact is not None:
        return exact
    lowered = target_name.lower()
    return next(
        (o for o in bpy.data.objects if o.type == "LIGHT" and lowered in o.name.lower()),
        None,
    )


def read_rgb(
    data: dict[str, object],
    key_pascal: str,
    key_snake: str,
    fallback: tuple[float, float, float],
) -> tuple[float, float, float]:
    c = data.get(key_pascal) or data.get(key_snake)
    if not isinstance(c, dict):
        return fallback
    return (
        float(c.get("R", c.get("r", fallback[0]))),
        float(c.get("G", c.get("g", fallback[1]))),
        float(c.get("B", c.get("b", fallback[2]))),
    )


def build_cycles_liquid_material(
    scene,
    base_frame: int,
    frame_count: int,
    mat_name: str,
    col_rgb: tuple[float, float, float],
    roughness: float,
    ior: float,
    transmission: float,
    emission_strength: float,
    wave_freq: float,
    wave_amp: float,
    wave_speed: float,
):
    mat = bpy.data.materials.new(mat_name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        return mat
    bsdf.inputs["Base Color"].default_value = (col_rgb[0], col_rgb[1], col_rgb[2], 1.0)
    bsdf.inputs["Roughness"].default_value = max(0.01, min(1.0, roughness))
    if "IOR" in bsdf.inputs:
        bsdf.inputs["IOR"].default_value = max(1.0, min(2.5, ior))
    for trans_key in ("Transmission Weight", "Transmission"):
        if trans_key in bsdf.inputs:
            bsdf.inputs[trans_key].default_value = max(0.0, min(1.0, transmission))
            break
    if emission_strength > 0.001:
        for em_key in ("Emission Color", "Emission"):
            if em_key in bsdf.inputs:
                bsdf.inputs[em_key].default_value = (
                    col_rgb[0],
                    col_rgb[1],
                    col_rgb[2],
                    1.0,
                )
                break
        if "Emission Strength" in bsdf.inputs:
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    if wave_amp > 0.0005:
        tc = nt.nodes.new("ShaderNodeTexCoord")
        noise = nt.nodes.new("ShaderNodeTexNoise")
        noise.noise_dimensions = "4D"
        noise.inputs["Scale"].default_value = max(0.5, wave_freq * 1.4)
        noise.inputs["Detail"].default_value = 5.0
        noise.inputs["Roughness"].default_value = 0.45
        bump = nt.nodes.new("ShaderNodeBump")
        bump.inputs["Strength"].default_value = min(1.0, wave_amp * 4.5)
        bump.inputs["Distance"].default_value = max(0.02, wave_amp)
        nt.links.new(tc.outputs["Object"], noise.inputs["Vector"])
        nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
        nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
        noise.inputs["W"].default_value = 0.0
        noise.inputs["W"].keyframe_insert(data_path="default_value", frame=base_frame)
        end_w = (
            (max(1, frame_count - 1) / max(1.0, float(scene.render.fps)))
            * max(0.1, wave_speed)
            * 0.45
        )
        noise.inputs["W"].default_value = end_w
        noise.inputs["W"].keyframe_insert(
            data_path="default_value",
            frame=base_frame + max(1, frame_count - 1),
        )
    return mat


def collect_descendant_meshes(root_obj) -> list[object]:
    meshes = []
    stack = [root_obj]
    while stack:
        cur = stack.pop()
        if cur.type == "MESH":
            meshes.append(cur)
        stack.extend(cur.children)
    return meshes


def _mr_hash01(seed_u: int, idx_u: int, ch_u: int) -> float:
    h = (
        seed_u
        ^ ((idx_u * 0x9E3779B9) & 0xFFFFFFFF)
        ^ ((ch_u * 0x85EBCA6B) & 0xFFFFFFFF)
    ) & 0xFFFFFFFF
    h = (h ^ (h >> 16)) & 0xFFFFFFFF
    h = (h * 0x7FEB352D) & 0xFFFFFFFF
    h = (h ^ (h >> 15)) & 0xFFFFFFFF
    h = (h * 0x846CA68B) & 0xFFFFFFFF
    h = (h ^ (h >> 16)) & 0xFFFFFFFF
    return (h & 0x00FFFFFF) / 16777216.0


def _mr_smoothstep(e0: float, e1: float, x: float) -> float:
    if e1 <= e0:
        return 1.0 if x >= e1 else 0.0
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def _mr_build_particle_material(
    mat_name: str,
    emission_strength: float,
    opacity: float,
    additive: bool,
):
    mat = bpy.data.materials.new(mat_name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out_n = nt.nodes.new("ShaderNodeOutputMaterial")
    attr_n = nt.nodes.new("ShaderNodeAttribute")
    attr_n.attribute_name = "Col"
    trans_n = nt.nodes.new("ShaderNodeBsdfTransparent")
    em_n = nt.nodes.new("ShaderNodeEmission")
    em_n.inputs["Strength"].default_value = max(0.25, 1.0 + float(emission_strength))
    nt.links.new(attr_n.outputs["Color"], em_n.inputs["Color"])
    if additive:
        add_n = nt.nodes.new("ShaderNodeAddShader")
        mul_n = nt.nodes.new("ShaderNodeMath")
        mul_n.operation = "MULTIPLY"
        mul_n.inputs[1].default_value = max(0.05, min(1.0, float(opacity)))
        nt.links.new(attr_n.outputs["Alpha"], mul_n.inputs[0])
        mix_em = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(mul_n.outputs["Value"], mix_em.inputs["Fac"])
        nt.links.new(trans_n.outputs["BSDF"], mix_em.inputs[1])
        nt.links.new(em_n.outputs["Emission"], mix_em.inputs[2])
        nt.links.new(trans_n.outputs["BSDF"], add_n.inputs[0])
        nt.links.new(mix_em.outputs["Shader"], add_n.inputs[1])
        nt.links.new(add_n.outputs["Shader"], out_n.inputs["Surface"])
    else:
        mix_n = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(attr_n.outputs["Alpha"], mix_n.inputs["Fac"])
        nt.links.new(trans_n.outputs["BSDF"], mix_n.inputs[1])
        nt.links.new(em_n.outputs["Emission"], mix_n.inputs[2])
        nt.links.new(mix_n.outputs["Shader"], out_n.inputs["Surface"])
    return mat


def _mr_update_particle_mesh(rt: dict[str, object], t_sec: float) -> None:
    ps = rt["settings"]
    mesh = rt["mesh"]
    count = max(1, min(2000, int(ps.get("particle_count", ps.get("ParticleCount", 180)))))
    start_t = max(
        0.0, float(ps.get("start_time_seconds", ps.get("StartTimeSeconds", 0.0)))
    )
    end_t = ps.get("end_time_seconds", ps.get("EndTimeSeconds", None))
    loop_on = bool(ps.get("loop", ps.get("Loop", True)))
    prewarm = bool(ps.get("prewarm", ps.get("Prewarm", True)))
    elapsed = t_sec - start_t
    verts = []
    faces = []
    vcols = []
    if elapsed >= 0.0:
        seed_u = int(ps.get("seed", ps.get("Seed", 1337))) & 0xFFFFFFFF
        base_life = max(
            0.05, float(ps.get("lifetime_seconds", ps.get("LifetimeSeconds", 4.5)))
        )
        life_rand = max(
            0.0,
            min(
                0.85,
                float(ps.get("lifetime_randomness", ps.get("LifetimeRandomness", 0.35))),
            ),
        )
        size_base = max(
            0.002, float(ps.get("particle_size", ps.get("ParticleSize", 0.055)))
        )
        size_rand = max(
            0.0,
            min(0.9, float(ps.get("size_randomness", ps.get("SizeRandomness", 0.45)))),
        )
        s_scale = float(ps.get("start_scale", ps.get("StartScale", 0.7)))
        e_scale = float(ps.get("end_scale", ps.get("EndScale", 1.1)))
        stretch = max(0.2, float(ps.get("stretch_factor", ps.get("StretchFactor", 1.0))))
        opacity = max(0.0, min(1.0, float(ps.get("opacity", ps.get("Opacity", 0.75)))))
        fade_in_f = float(ps.get("fade_in_fraction", ps.get("FadeInFraction", 0.2)))
        fade_out_f = float(ps.get("fade_out_fraction", ps.get("FadeOutFraction", 0.25)))
        em_sz = ps.get("emitter_size", ps.get("EmitterSize", {})) or {}
        ex = max(0.02, float(em_sz.get("x", em_sz.get("X", 4.0))))
        ey = max(0.02, float(em_sz.get("y", em_sz.get("Y", 2.6))))
        ez = max(0.02, float(em_sz.get("z", em_sz.get("Z", 4.0))))
        bv = ps.get("base_velocity", ps.get("BaseVelocity", {})) or {}
        bvx = float(bv.get("x", bv.get("X", 0.0)))
        bvy = float(bv.get("y", bv.get("Y", 0.08)))
        bvz = float(bv.get("z", bv.get("Z", 0.0)))
        spread = max(
            0.0, float(ps.get("velocity_spread", ps.get("VelocitySpread", 0.16)))
        )
        grav = float(ps.get("gravity", ps.get("Gravity", 0.0)))
        wd = ps.get("wind", ps.get("Wind", {})) or {}
        ax = float(wd.get("x", wd.get("X", 0.0)))
        ay = grav + float(wd.get("y", wd.get("Y", 0.0)))
        az = float(wd.get("z", wd.get("Z", 0.0)))
        turb_s = max(
            0.0,
            float(ps.get("turbulence_strength", ps.get("TurbulenceStrength", 0.2))),
        )
        turb_f = max(
            0.05,
            float(ps.get("turbulence_frequency", ps.get("TurbulenceFrequency", 0.85))),
        )
        floor_col = bool(ps.get("floor_collision", ps.get("FloorCollision", False)))
        floor_bnc = bool(ps.get("floor_bounce", ps.get("FloorBounce", False)))
        floor_y = float(ps.get("floor_y", ps.get("FloorY", 0.0)))
        rest = max(
            0.0,
            min(
                0.95,
                float(ps.get("bounce_restitution", ps.get("BounceRestitution", 0.4))),
            ),
        )
        shape_str = str(
            ps.get("emitter_shape", ps.get("EmitterShape", "box_volume"))
        ).lower()
        rshape_str = str(
            ps.get("render_shape", ps.get("RenderShape", "soft_circle"))
        ).lower()
        is_streak = "streak" in rshape_str
        sc = ps.get("start_color", ps.get("StartColor", {})) or {}
        ec = ps.get("end_color", ps.get("EndColor", {})) or {}
        sc_rgba = (
            float(sc.get("r", sc.get("R", 1.0))),
            float(sc.get("g", sc.get("G", 1.0))),
            float(sc.get("b", sc.get("B", 1.0))),
            float(sc.get("a", sc.get("A", 1.0))),
        )
        ec_rgba = (
            float(ec.get("r", ec.get("R", 1.0))),
            float(ec.get("g", ec.get("G", 1.0))),
            float(ec.get("b", ec.get("B", 1.0))),
            float(ec.get("a", ec.get("A", 0.5))),
        )
        for i in range(count):
            phase = ((i + _mr_hash01(seed_u, i, 0)) / count) % 1.0
            life = max(
                0.05,
                base_life * (1.0 + (_mr_hash01(seed_u, i, 1) * 2.0 - 1.0) * life_rand),
            )
            if loop_on:
                shifted = elapsed + phase * life if prewarm else elapsed - phase * life
                if shifted < 0.0:
                    continue
                cyc_i = int(math.floor(shifted / life))
                age = shifted - cyc_i * life
                cyc = (cyc_i + 1024) & 0xFFFFFFFF
                if end_t is not None and (t_sec - age) > float(end_t) + 1e-4:
                    continue
            else:
                spawn_t = start_t + (0.0 if prewarm else phase * min(life * 0.5, 1.5))
                if end_t is not None and spawn_t > float(end_t) + 1e-4:
                    continue
                age = t_sec - spawn_t
                if age < 0.0 or age > life:
                    continue
                cyc = 0
            u = max(0.0, min(1.0, age / life))
            r0 = _mr_hash01(seed_u, i, cyc * 17 + 3)
            r1 = _mr_hash01(seed_u, i, cyc * 17 + 4)
            r2 = _mr_hash01(seed_u, i, cyc * 17 + 5)
            r3 = _mr_hash01(seed_u, i, cyc * 17 + 6)
            r4 = _mr_hash01(seed_u, i, cyc * 17 + 7)
            r5 = _mr_hash01(seed_u, i, cyc * 17 + 8)
            r6 = _mr_hash01(seed_u, i, cyc * 17 + 9)
            r7 = _mr_hash01(seed_u, i, cyc * 17 + 10)
            if "sphere" in shape_str:
                zu = r0 * 2.0 - 1.0
                th = r1 * math.tau
                rr = math.sqrt(max(0.0, 1.0 - zu * zu))
                rs = (max(0.0, min(1.0, r2))) ** (1.0 / 3.0)
                px = rr * math.cos(th) * (ex * 0.5) * rs
                py = (ey * 0.5) + zu * (ey * 0.5) * rs
                pz = rr * math.sin(th) * (ez * 0.5) * rs
            elif "cone" in shape_str:
                ang = r0 * math.tau
                rad = math.sqrt(max(0.0, min(1.0, r1)))
                px = math.cos(ang) * (ex * 0.5) * rad
                py = r2 * (ey * 0.4)
                pz = math.sin(ang) * (ez * 0.5) * rad
            else:
                px, py, pz = (r0 - 0.5) * ex, r1 * ey, (r2 - 0.5) * ez
            if "cone" in shape_str:
                ang = r3 * math.tau
                rad = math.sqrt(max(0.0, min(1.0, r4))) * spread
                vx = bvx + math.cos(ang) * rad
                vy = bvy * (0.65 + 0.70 * r5)
                vz = bvz + math.sin(ang) * rad
            else:
                zu = r3 * 2.0 - 1.0
                th = r4 * math.tau
                rr = math.sqrt(max(0.0, 1.0 - zu * zu))
                sp = spread * (0.35 + 0.65 * r5)
                vx = bvx + rr * math.cos(th) * sp
                vy = bvy + zu * sp
                vz = bvz + rr * math.sin(th) * sp
            x = px + vx * age + 0.5 * ax * age * age
            y = py + vy * age + 0.5 * ay * age * age
            z = pz + vz * age + 0.5 * az * age * age
            cvx, cvy, cvz = vx + ax * age, vy + ay * age, vz + az * age
            if turb_s > 1e-5:
                wt = turb_f * math.tau * age
                ramp = min(1.0, age / 0.25)
                x += math.sin(wt + r6 * math.tau) * turb_s * ramp
                y += math.cos(wt * 0.83 + r7 * math.tau) * (turb_s * 0.45) * ramp
                z += math.cos(wt * 0.91 + (r6 + r7) * math.pi) * turb_s * ramp
            if floor_col and y < floor_y:
                if not floor_bnc or rest <= 0.01:
                    continue
                y = floor_y + abs(floor_y - y) * rest
                cvy = abs(cvy) * rest
            fi = _mr_smoothstep(0.0, fade_in_f, u) if fade_in_f > 1e-4 else 1.0
            fo = (
                1.0 - _mr_smoothstep(1.0 - fade_out_f, 1.0, u)
                if fade_out_f > 1e-4
                else 1.0
            )
            cr = sc_rgba[0] + (ec_rgba[0] - sc_rgba[0]) * u
            cg = sc_rgba[1] + (ec_rgba[1] - sc_rgba[1]) * u
            cb = sc_rgba[2] + (ec_rgba[2] - sc_rgba[2]) * u
            ca = max(
                0.0,
                min(1.0, (sc_rgba[3] + (ec_rgba[3] - sc_rgba[3]) * u) * fi * fo * opacity),
            )
            if ca <= 0.004:
                continue
            sz = max(
                0.002,
                size_base
                * (1.0 + (r6 * 2.0 - 1.0) * size_rand)
                * (s_scale + (e_scale - s_scale) * u),
            )
            hw = sz * 0.5
            hh = max(hw, sz * stretch * 0.5) if is_streak else hw
            bx, by, bz = x, -z, y
            if is_streak:
                ux, uy, uz = cvx, -cvz, cvy
                ulen = math.sqrt(ux * ux + uy * uy + uz * uz)
                if ulen > 1e-5:
                    ux, uy, uz = ux / ulen, uy / ulen, uz / ulen
                else:
                    ux, uy, uz = 0.0, 0.0, 1.0
                ref = (1.0, 0.0, 0.0) if abs(ux) < 0.9 else (0.0, 1.0, 0.0)
                rx = ref[1] * uz - ref[2] * uy
                ry = ref[2] * ux - ref[0] * uz
                rz = ref[0] * uy - ref[1] * ux
                rlen = math.sqrt(rx * rx + ry * ry + rz * rz) or 1.0
                rx, ry, rz = rx / rlen, ry / rlen, rz / rlen
                fx = uy * rz - uz * ry
                fy = uz * rx - ux * rz
                fz = ux * ry - uy * rx
            else:
                rx, ry, rz = 1.0, 0.0, 0.0
                fx, fy, fz = 0.0, 1.0, 0.0
                ux, uy, uz = 0.0, 0.0, 1.0
            for ax_r in ((rx, ry, rz), (fx, fy, fz)):
                bidx = len(verts)
                verts.append(
                    (
                        bx - ax_r[0] * hw - ux * hh,
                        by - ax_r[1] * hw - uy * hh,
                        bz - ax_r[2] * hw - uz * hh,
                    )
                )
                verts.append(
                    (
                        bx + ax_r[0] * hw - ux * hh,
                        by + ax_r[1] * hw - uy * hh,
                        bz + ax_r[2] * hw - uz * hh,
                    )
                )
                verts.append(
                    (
                        bx + ax_r[0] * hw + ux * hh,
                        by + ax_r[1] * hw + uy * hh,
                        bz + ax_r[2] * hw + uz * hh,
                    )
                )
                verts.append(
                    (
                        bx - ax_r[0] * hw + ux * hh,
                        by - ax_r[1] * hw + uy * hh,
                        bz - ax_r[2] * hw + uz * hh,
                    )
                )
                faces.append((bidx, bidx + 1, bidx + 2, bidx + 3))
                vcols.extend(((cr, cg, cb, ca),) * 4)
    mesh.clear_geometry()
    if verts:
        mesh.from_pydata(verts, [], faces)
        mesh.update()
        col_attr = mesh.color_attributes.get("Col") or mesh.color_attributes.new(
            name="Col", type="FLOAT_COLOR", domain="CORNER"
        )
        for idx_c, rgba in enumerate(vcols):
            if idx_c < len(col_attr.data):
                col_attr.data[idx_c].color = rgba


def setup_camera(scene, sidecar: dict[str, object], base_frame: int, use_dof: bool, dof_fstop: float) -> None:
    cam_obj = next(
        (o for o in bpy.data.objects if o.type == "CAMERA" and "MainCamera" in o.name),
        None,
    )
    if cam_obj is None:
        cam_obj = next((o for o in bpy.data.objects if o.type == "CAMERA"), None)
    if cam_obj is None:
        cam_data = bpy.data.cameras.new("MainCamera")
        cam_obj = bpy.data.objects.new("MainCamera", cam_data)
        scene.collection.objects.link(cam_obj)
        cam_obj.location = (0.0, -4.0, 1.5)
        cam_obj.rotation_euler = (math.radians(85.0), 0.0, 0.0)
    scene.camera = cam_obj
    cam_data = cam_obj.data
    cam_data.sensor_fit = "VERTICAL"
    cam_data.lens_unit = "FOV"
    cam_data.dof.aperture_fstop = dof_fstop

    for cf in sidecar.get("camera_frames", []):
        f_num = base_frame + int(cf.get("frame", 0))
        fov_deg = max(5.0, min(160.0, float(cf.get("fov_degrees", 45.0))))
        cam_data.angle = math.radians(fov_deg)
        cam_data.clip_start = max(0.005, float(cf.get("near_clip", 0.05)))
        cam_data.clip_end = max(10.0, float(cf.get("far_clip", 500.0)))
        cam_data.keyframe_insert(data_path="lens", frame=f_num)
        cam_data.keyframe_insert(data_path="clip_start", frame=f_num)
        cam_data.keyframe_insert(data_path="clip_end", frame=f_num)
        if use_dof:
            dof_on = bool(cf.get("dof_enabled", False))
            focus_dist = max(0.1, float(cf.get("focus_distance", 4.0)))
            cam_data.dof.use_dof = dof_on
            cam_data.dof.focus_distance = focus_dist
            cam_data.dof.keyframe_insert(data_path="use_dof", frame=f_num)
            cam_data.dof.keyframe_insert(data_path="focus_distance", frame=f_num)
        else:
            cam_data.dof.use_dof = False


def setup_lights(scene, sidecar: dict[str, object], env_meta: dict[str, object], base_frame: int) -> None:
    shadows_enabled = bool(
        env_meta.get("ShadowsEnabled", env_meta.get("shadows_enabled", True))
    )
    for light_entry in sidecar.get("lights", []):
        lname = str(light_entry.get("name", ""))
        lobj = find_light_object(lname)
        if lobj is None:
            continue
        ldata = lobj.data
        raw_kind = light_entry.get("kind", 0)
        lkind = (
            _LIGHT_KIND_BY_INT.get(raw_kind, str(raw_kind).lower())
            if isinstance(raw_kind, int)
            else str(raw_kind).lower()
        )
        default_casts = bool(light_entry.get("casts_shadows", False))
        shadow_radius = max(0.0, float(light_entry.get("shadow_radius", 0.15)))
        if lkind == "point":
            ldata.type = "POINT"
            if hasattr(ldata, "shadow_soft_size"):
                ldata.shadow_soft_size = shadow_radius
        elif lkind == "spot":
            ldata.type = "SPOT"
            if hasattr(ldata, "shadow_soft_size"):
                ldata.shadow_soft_size = shadow_radius
            if hasattr(ldata, "spot_size"):
                ldata.spot_size = math.radians(
                    max(4.0, min(178.0, float(light_entry.get("spot_angle_degrees", 38.0)) * 2.0))
                )
            if hasattr(ldata, "spot_blend"):
                ldata.spot_blend = 0.28
        elif lkind == "area":
            ldata.type = "AREA"
            if hasattr(ldata, "shape"):
                ldata.shape = "RECTANGLE"
            if hasattr(ldata, "size"):
                ldata.size = max(0.05, float(light_entry.get("area_width", 1.5)))
            if hasattr(ldata, "size_y"):
                ldata.size_y = max(0.05, float(light_entry.get("area_height", 1.0)))
        else:
            ldata.type = "SUN"
            if hasattr(ldata, "angle"):
                ldata.angle = math.radians(
                    2.2 if (default_casts and shadows_enabled) else 14.0
                )
        if hasattr(ldata, "use_shadow"):
            ldata.use_shadow = (
                default_casts
                if lkind != "directional"
                else (default_casts and shadows_enabled)
            )
        energy_scale = (
            2.8 if lkind == "directional" else (95.0 if lkind == "area" else 65.0)
        )
        for lf in light_entry.get("frames", []):
            f_num = base_frame + int(lf.get("frame", 0))
            col = lf.get("color") or {}
            r = float(col.get("R", col.get("r", 1.0)))
            g = float(col.get("G", col.get("g", 1.0)))
            b = float(col.get("B", col.get("b", 1.0)))
            lf_enabled = bool(lf.get("enabled", True))
            energy = (
                (max(0.0, float(lf.get("energy", 1.0))) * energy_scale)
                if lf_enabled
                else 0.0
            )
            ldata.color = (r, g, b)
            ldata.energy = energy
            ldata.keyframe_insert(data_path="color", frame=f_num)
            ldata.keyframe_insert(data_path="energy", frame=f_num)
            lf_shadows = lf.get("casts_shadows", None)
            if lf_shadows is not None and hasattr(ldata, "use_shadow"):
                ldata.use_shadow = bool(lf_shadows)
                ldata.keyframe_insert(data_path="use_shadow", frame=f_num)
            lf_spot = lf.get("spot_angle_degrees", None)
            if lkind == "spot" and lf_spot is not None and hasattr(ldata, "spot_size"):
                ldata.spot_size = math.radians(
                    max(4.0, min(178.0, float(lf_spot) * 2.0))
                )
                ldata.keyframe_insert(data_path="spot_size", frame=f_num)


def setup_world_sky(scene, env_meta: dict[str, object]) -> tuple[float, float, str]:
    sky_top = read_rgb(env_meta, "SkyTopColor", "sky_top_color", (0.18, 0.24, 0.36))
    sky_horizon = read_rgb(
        env_meta, "SkyHorizonColor", "sky_horizon_color", (0.45, 0.50, 0.58)
    )
    sky_ground = read_rgb(env_meta, "GroundColor", "ground_color", (0.12, 0.13, 0.15))
    ambient_energy = max(
        0.05, float(env_meta.get("AmbientEnergy", env_meta.get("ambient_energy", 0.65)))
    )
    lookbook_exposure = max(
        0.05, float(env_meta.get("Exposure", env_meta.get("exposure", 1.0)))
    )
    lookbook_contrast = float(env_meta.get("Contrast", env_meta.get("contrast", 1.0)))
    active_preset_raw = env_meta.get(
        "ActivePreset", env_meta.get("active_preset", "SoftStudioPbr")
    )
    active_preset = (
        _PRESET_BY_INT.get(
            active_preset_raw, str(active_preset_raw).lower().replace("_", "")
        )
        if isinstance(active_preset_raw, int)
        else str(active_preset_raw).lower().replace("_", "")
    )

    world = bpy.data.worlds.new("ModularRenderWorld")
    scene.world = world
    world.use_nodes = True
    wnodes = world.node_tree.nodes
    wlinks = world.node_tree.links
    wnodes.clear()
    custom_skybox_path = str(
        env_meta.get("CustomSkyboxPath", env_meta.get("custom_skybox_path", "")) or ""
    ).strip()
    custom_skybox_rot = float(
        env_meta.get(
            "CustomSkyboxRotationDegrees",
            env_meta.get("custom_skybox_rotation_degrees", 0.0),
        )
        or 0.0
    )
    custom_skybox_energy = max(
        0.0,
        float(
            env_meta.get("CustomSkyboxEnergy", env_meta.get("custom_skybox_energy", 1.0))
            or 1.0
        ),
    )
    n_bg = wnodes.new("ShaderNodeBackground")
    n_out = wnodes.new("ShaderNodeOutputWorld")
    used_hdri = False
    if custom_skybox_path and os.path.isfile(custom_skybox_path):
        try:
            n_tc = wnodes.new("ShaderNodeTexCoord")
            n_mapping = wnodes.new("ShaderNodeMapping")
            n_mapping.inputs["Rotation"].default_value = (
                0.0,
                0.0,
                math.radians(custom_skybox_rot),
            )
            n_env = wnodes.new("ShaderNodeTexEnvironment")
            n_env.image = bpy.data.images.load(
                os.path.abspath(custom_skybox_path), check_existing=True
            )
            n_bg.inputs["Strength"].default_value = ambient_energy * custom_skybox_energy
            wlinks.new(n_tc.outputs["Generated"], n_mapping.inputs["Vector"])
            wlinks.new(n_mapping.outputs["Vector"], n_env.inputs["Vector"])
            wlinks.new(n_env.outputs["Color"], n_bg.inputs["Color"])
            wlinks.new(n_bg.outputs["Background"], n_out.inputs["Surface"])
            used_hdri = True
        except Exception as sky_ex:
            print("Warning: Failed to load custom HDRI skybox: " + str(sky_ex), flush=True)
    if not used_hdri:
        n_texcoord = wnodes.new("ShaderNodeTexCoord")
        n_sep = wnodes.new("ShaderNodeSeparateXYZ")
        n_map = wnodes.new("ShaderNodeMapRange")
        n_map.inputs["From Min"].default_value = -0.35
        n_map.inputs["From Max"].default_value = 0.85
        n_ramp = wnodes.new("ShaderNodeValToRGB")
        n_ramp.color_ramp.interpolation = "LINEAR"
        n_ramp.color_ramp.elements[0].position = 0.0
        n_ramp.color_ramp.elements[0].color = (
            sky_ground[0],
            sky_ground[1],
            sky_ground[2],
            1.0,
        )
        mid_el = n_ramp.color_ramp.elements.new(0.45)
        mid_el.color = (sky_horizon[0], sky_horizon[1], sky_horizon[2], 1.0)
        n_ramp.color_ramp.elements[2].position = 1.0
        n_ramp.color_ramp.elements[2].color = (sky_top[0], sky_top[1], sky_top[2], 1.0)
        n_bg.inputs["Strength"].default_value = ambient_energy * 0.85
        wlinks.new(n_texcoord.outputs["Generated"], n_sep.inputs["Vector"])
        wlinks.new(n_sep.outputs["Z"], n_map.inputs["Value"])
        wlinks.new(n_map.outputs["Result"], n_ramp.inputs["Fac"])
        wlinks.new(n_ramp.outputs["Color"], n_bg.inputs["Color"])
        wlinks.new(n_bg.outputs["Background"], n_out.inputs["Surface"])

    return lookbook_exposure, lookbook_contrast, active_preset


def setup_liquids(scene, sidecar: dict[str, object], base_frame: int, frame_count: int) -> None:
    for lp in sidecar.get("liquid_props", []):
        lp_kind = str(lp.get("Kind", lp.get("kind", ""))).lower()
        lp_name = str(lp.get("Name", lp.get("name", "Liquid")))
        if lp_kind in ("liquidsurface", "liquid_surface"):
            ls = lp.get("LiquidSurface") or lp.get("liquid_surface") or {}
            col = read_rgb(ls, "ShallowColor", "shallow_color", (0.24, 0.76, 0.88))
            rough = float(ls.get("Roughness", ls.get("roughness", 0.08)))
            ior = float(ls.get("RefractionIor", ls.get("refraction_ior", 1.333)))
            em = float(ls.get("EmissionStrength", ls.get("emission_strength", 0.0)))
            wf = float(ls.get("WaveFrequency", ls.get("wave_frequency", 2.4)))
            wa = float(ls.get("WaveAmplitude", ls.get("wave_amplitude", 0.045)))
            ws = float(ls.get("WaveSpeed", ls.get("wave_speed", 1.45)))
            trans = 0.0 if em > 0.1 else 0.92
            lmat = build_cycles_liquid_material(
                scene,
                base_frame,
                frame_count,
                f"MR_Liquid_{lp_name}",
                col,
                rough,
                ior,
                trans,
                em,
                wf,
                wa,
                ws,
            )
            target_obj = next(
                (o for o in bpy.data.objects if lp_name.lower() in o.name.lower()),
                None,
            )
            if target_obj is not None:
                for m_obj in collect_descendant_meshes(target_obj):
                    m_obj.data.materials.clear()
                    m_obj.data.materials.append(lmat)
        elif lp_kind in ("liquidcache", "liquid_cache"):
            lc = lp.get("LiquidCache") or lp.get("liquid_cache") or {}
            src_path = str(lc.get("SourcePath", lc.get("source_path", ""))).strip()
            if src_path.lower().endswith(".abc") and os.path.isfile(src_path):
                existing_proxy = next(
                    (o for o in bpy.data.objects if lp_name.lower() in o.name.lower()),
                    None,
                )
                proxy_loc = (
                    tuple(existing_proxy.location)
                    if existing_proxy is not None
                    else (0.0, 0.0, 0.0)
                )
                proxy_rot = (
                    tuple(existing_proxy.rotation_euler)
                    if existing_proxy is not None
                    else (0.0, 0.0, 0.0)
                )
                proxy_scl = (
                    tuple(existing_proxy.scale)
                    if existing_proxy is not None
                    else (1.0, 1.0, 1.0)
                )
                if existing_proxy is not None:
                    for m_obj in collect_descendant_meshes(existing_proxy):
                        m_obj.hide_render = True
                        m_obj.hide_viewport = True
                before_objs = set(bpy.data.objects)
                bpy.ops.wm.alembic_import(
                    filepath=os.path.abspath(src_path), set_frame_range=False
                )
                new_objs = [o for o in bpy.data.objects if o not in before_objs]
                mat_preset = str(
                    lc.get("MaterialPreset", lc.get("material_preset", "clear_water"))
                ).lower()
                lmat = None
                if mat_preset not in ("source", "keepsourcematerial"):
                    col = read_rgb(lc, "TintColor", "tint_color", (0.24, 0.74, 0.90))
                    rough = float(lc.get("Roughness", lc.get("roughness", 0.06)))
                    ior = float(lc.get("RefractionIor", lc.get("refraction_ior", 1.333)))
                    em = 2.0 if "lava" in mat_preset else 0.0
                    trans = 0.0 if em > 0.1 else 0.94
                    lmat = build_cycles_liquid_material(
                        scene,
                        base_frame,
                        frame_count,
                        f"MR_LiquidCache_{lp_name}",
                        col,
                        rough,
                        ior,
                        trans,
                        em,
                        0.0,
                        0.0,
                        0.0,
                    )
                abc_parent = bpy.data.objects.new(f"MR_Alembic_{lp_name}", None)
                scene.collection.objects.link(abc_parent)
                abc_parent.location = proxy_loc
                abc_parent.rotation_euler = proxy_rot
                abc_parent.scale = proxy_scl
                for no in new_objs:
                    if no.parent is None:
                        no.parent = abc_parent
                    if lmat is not None and no.type == "MESH":
                        no.data.materials.clear()
                        no.data.materials.append(lmat)


def setup_particles(scene, sidecar: dict[str, object], base_frame: int, fps: int) -> None:
    particle_props = sidecar.get("particle_props", [])
    if not particle_props:
        return

    mr_particle_runtimes = []
    for pp in particle_props:
        pp_id = str(pp.get("PropId", pp.get("prop_id", "vfx")))
        pp_name = str(pp.get("Name", pp.get("name", "Particles")))
        ps = pp.get("Settings") or pp.get("settings") or {}
        parent_obj = next(
            (o for o in bpy.data.objects if pp_name.lower() in o.name.lower()),
            None,
        )
        for snap_o in list(bpy.data.objects):
            if (
                snap_o.type == "MESH"
                and f"particlevfx_{pp_id}".lower() in snap_o.name.lower()
            ):
                snap_o.hide_render = True
                snap_o.hide_viewport = True
        pmesh = bpy.data.meshes.new(f"MR_ParticlesMesh_{pp_id}")
        pobj = bpy.data.objects.new(f"MR_Particles_{pp_id}", pmesh)
        scene.collection.objects.link(pobj)
        if parent_obj is not None:
            pobj.parent = parent_obj
        else:
            tr = pp.get("Transform") or pp.get("transform") or {}
            pos_d = tr.get("position") or tr.get("Position") or {}
            pobj.location = (
                float(pos_d.get("x", pos_d.get("X", 0.0))),
                -float(pos_d.get("z", pos_d.get("Z", 0.0))),
                float(pos_d.get("y", pos_d.get("Y", 0.0))),
            )
        pmat = _mr_build_particle_material(
            f"MR_ParticlesMat_{pp_id}",
            ps.get("emission_strength", ps.get("EmissionStrength", 1.0)),
            ps.get("opacity", ps.get("Opacity", 0.75)),
            bool(ps.get("additive_blend", ps.get("AdditiveBlend", False))),
        )
        pmesh.materials.append(pmat)
        rt = {"obj": pobj, "mesh": pmesh, "settings": ps}
        mr_particle_runtimes.append(rt)
        _mr_update_particle_mesh(rt, float(sidecar.get("start_time_seconds", 0.0)))

    def _mr_on_frame_particles(scn, depsgraph=None) -> None:
        del depsgraph
        t_cur = float(sidecar.get("start_time_seconds", 0.0)) + (
            (scn.frame_current - base_frame) / max(1.0, float(fps))
        )
        for rt in mr_particle_runtimes:
            _mr_update_particle_mesh(rt, t_cur)

    bpy.app.handlers.frame_change_pre.append(_mr_on_frame_particles)
    bpy.app.handlers.render_pre.append(_mr_on_frame_particles)


def setup_post_fx_and_color(
    scene,
    sidecar: dict[str, object],
    base_frame: int,
    desired_vt: str,
    lookbook_exposure: float,
    lookbook_contrast: float,
    active_preset: str,
) -> None:
    if active_preset == "claymannequin":
        clay_mat = bpy.data.materials.new("MR_ClayMannequin")
        clay_mat.use_nodes = True
        bsdf = next(
            (n for n in clay_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"),
            None,
        )
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = (0.76, 0.74, 0.71, 1.0)
            bsdf.inputs["Roughness"].default_value = 0.82
        for obj in bpy.data.objects:
            if (
                obj.type == "MESH"
                and obj.name != "ReferenceFloor"
                and not obj.name.startswith("MR_Particles_")
            ):
                obj.data.materials.clear()
                obj.data.materials.append(clay_mat)

    vt_order = (
        [desired_vt, "Filmic", "Standard"]
        if desired_vt == "AgX"
        else [desired_vt, "Standard"]
    )
    chosen_vt = "Standard"
    for vt in vt_order:
        try:
            scene.view_settings.view_transform = vt
            chosen_vt = vt
            break
        except Exception:
            continue

    scene.view_settings.exposure = max(-4.0, min(4.0, math.log2(lookbook_exposure)))
    post_fx_frames = sidecar.get("post_fx_frames", [])
    if post_fx_frames:
        for pf in post_fx_frames:
            pf_idx = int(pf.get("frame", 0)) + base_frame
            pf_exp = max(0.05, float(pf.get("exposure", lookbook_exposure)))
            scene.view_settings.exposure = max(-4.0, min(4.0, math.log2(pf_exp)))
            scene.view_settings.keyframe_insert(data_path="exposure", frame=pf_idx)
        max_bloom = max(
            (float(pf.get("bloom_intensity", 0.0)) for pf in post_fx_frames),
            default=0.0,
        )
        max_vig = max(
            (float(pf.get("vignette_intensity", 0.0)) for pf in post_fx_frames),
            default=0.0,
        )
        if max_bloom > 0.05 or max_vig > 0.01:
            try:
                scene.use_nodes = True
                ct = scene.node_tree
                c_rl = next(
                    (n for n in ct.nodes if n.type == "R_LAYERS"), None
                ) or ct.nodes.new("CompositorNodeRLayers")
                c_out = next(
                    (n for n in ct.nodes if n.type == "COMPOSITE"), None
                ) or ct.nodes.new("CompositorNodeComposite")
                cur_sock = c_rl.outputs["Image"]
                if max_bloom > 0.05:
                    c_glare = ct.nodes.new("CompositorNodeGlare")
                    c_glare.glare_type = "FOG_GLOW"
                    c_glare.quality = "HIGH"
                    c_glare.threshold = float(
                        post_fx_frames[0].get("bloom_threshold", 0.95)
                    )
                    c_glare.mix = max(-1.0, min(1.0, (max_bloom * 0.45) - 0.65))
                    ct.links.new(cur_sock, c_glare.inputs["Image"])
                    cur_sock = c_glare.outputs["Image"]
                if max_vig > 0.01:
                    c_mask = ct.nodes.new("CompositorNodeEllipseMask")
                    c_mask.width = 0.82
                    c_mask.height = 0.82
                    c_blur = ct.nodes.new("CompositorNodeBlur")
                    c_blur.use_relative = True
                    c_blur.factor_x = 28.0
                    c_blur.factor_y = 28.0
                    c_mix = ct.nodes.new("CompositorNodeMixRGB")
                    c_mix.blend_type = "MULTIPLY"
                    ct.links.new(c_mask.outputs["Mask"], c_blur.inputs["Image"])
                    ct.links.new(cur_sock, c_mix.inputs[1])
                    ct.links.new(c_blur.outputs["Image"], c_mix.inputs[2])
                    for pf in post_fx_frames:
                        pf_idx = int(pf.get("frame", 0)) + base_frame
                        c_mix.inputs["Fac"].default_value = max(
                            0.0, min(1.0, float(pf.get("vignette_intensity", 0.0)))
                        )
                        c_mix.inputs["Fac"].keyframe_insert(
                            data_path="default_value", frame=pf_idx
                        )
                    cur_sock = c_mix.outputs["Image"]
                ct.links.new(cur_sock, c_out.inputs["Image"])
            except Exception as comp_ex:
                print(
                    "Warning: Cycles Post-FX compositor setup skipped: " + str(comp_ex),
                    flush=True,
                )

    if lookbook_contrast >= 1.15 or active_preset == "highcontrastnoir":
        for look_name in (
            f"{chosen_vt} - High Contrast",
            "High Contrast",
            "AgX - Medium High Contrast",
            "None",
        ):
            try:
                scene.view_settings.look = look_name
                break
            except Exception:
                continue


def main() -> None:
    config = load_config(sys.argv)

    input_glb = os.path.abspath(str(config.get("input_glb", "")))
    sidecar_path = os.path.abspath(str(config.get("sidecar_path", "")))
    output_dir = os.path.abspath(str(config.get("output_dir", "")))
    raw_save_blend = str(config.get("save_blend_path", "") or "").strip()
    save_blend_path = os.path.abspath(raw_save_blend) if raw_save_blend else ""
    if not input_glb or not sidecar_path or not output_dir:
        raise RuntimeError("input_glb, sidecar_path, and output_dir are required.")

    width = max(16, min(7680, int(config.get("width", 1920))))
    height = max(16, min(4320, int(config.get("height", 1080))))
    fps = max(1, min(240, int(config.get("fps", 30))))
    samples = max(1, min(16384, int(config.get("samples", 64))))
    adaptive = bool(config.get("use_adaptive_sampling", True))
    adaptive_threshold = max(
        0.0001, min(1.0, float(config.get("adaptive_threshold", 0.01)))
    )
    max_bounces = max(0, min(64, int(config.get("max_bounces", 8))))
    diffuse_bounces = max(0, min(64, int(config.get("diffuse_bounces", 4))))
    glossy_bounces = max(0, min(64, int(config.get("glossy_bounces", 4))))
    transmission_bounces = max(0, min(64, int(config.get("transmission_bounces", 6))))
    transparent_bounces = max(
        0, min(64, int(config.get("transparent_max_bounces", 8)))
    )
    use_dof = bool(config.get("use_depth_of_field", True))
    dof_fstop = max(0.1, min(128.0, float(config.get("dof_fstop", 2.8))))
    use_motion_blur = bool(config.get("use_motion_blur", False))
    motion_shutter = max(0.01, min(2.0, float(config.get("motion_blur_shutter", 0.5))))
    transparent_bg = bool(config.get("transparent_background", False))
    device_pref = str(config.get("device", "AUTO")).strip().upper()
    denoiser_pref = str(config.get("denoiser", "OPENIMAGEDENOISE")).strip().upper()
    denoising_prefilter = (
        str(config.get("denoising_prefilter", "FAST" if samples <= 128 else "ACCURATE"))
        .strip()
        .upper()
    )
    desired_vt = str(config.get("color_management", "AgX")).strip()
    output_format = str(config.get("output_format", "PNG")).strip().upper()
    png_compression = max(0, min(100, int(config.get("png_compression", 15))))
    raw_prefix = str(config.get("output_filename_prefix", "frame_"))
    output_prefix = (
        raw_prefix.replace("\0", "").replace("\r", "").replace("\n", "") or "frame_"
    )

    os.makedirs(output_dir, exist_ok=True)
    with open(sidecar_path, "r", encoding="utf-8") as handle:
        sidecar = json.load(handle)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = fps
    scene.render.fps_base = 1.0
    scene.frame_start = 1

    bpy.ops.import_scene.gltf(filepath=input_glb)

    frame_count = max(1, int(sidecar.get("frame_count", 1)))
    base_frame = 1
    scene.frame_start = base_frame
    scene.frame_end = base_frame + frame_count - 1
    scene.frame_set(base_frame)

    scene.render.engine = "CYCLES"
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = transparent_bg
    scene.render.use_motion_blur = use_motion_blur
    scene.render.motion_blur_shutter = motion_shutter

    scene.cycles.samples = samples
    scene.cycles.use_adaptive_sampling = adaptive
    scene.cycles.adaptive_threshold = adaptive_threshold
    scene.cycles.max_bounces = max_bounces
    scene.cycles.diffuse_bounces = diffuse_bounces
    scene.cycles.glossy_bounces = glossy_bounces
    scene.cycles.transmission_bounces = transmission_bounces
    scene.cycles.transparent_max_bounces = transparent_bounces
    scene.cycles.sample_clamp_indirect = 10.0
    if hasattr(scene.render, "use_persistent_data"):
        scene.render.use_persistent_data = True

    resolved_device = configure_cycles_device(scene, device_pref)
    if resolved_device != "CPU" and hasattr(scene.cycles, "use_auto_tile"):
        if scene.render.resolution_x * scene.render.resolution_y <= 3840 * 2160:
            scene.cycles.use_auto_tile = False
    print(f"{DEVICE_MARKER_PREFIX} {resolved_device}", flush=True)

    if denoiser_pref == "NONE":
        scene.cycles.use_denoising = False
    else:
        scene.cycles.use_denoising = True
        try:
            if denoiser_pref == "OPTIX" and resolved_device == "OPTIX":
                scene.cycles.denoiser = "OPTIX"
            else:
                scene.cycles.denoiser = "OPENIMAGEDENOISE"
        except Exception:
            try:
                scene.cycles.denoiser = "OPENIMAGEDENOISE"
            except Exception:
                scene.cycles.use_denoising = False
        try:
            if hasattr(scene.cycles, "denoising_use_gpu"):
                scene.cycles.denoising_use_gpu = resolved_device != "CPU"
            if hasattr(scene.cycles, "denoising_input_passes"):
                scene.cycles.denoising_input_passes = "RGB_ALBEDO_NORMAL"
            if hasattr(scene.cycles, "denoising_prefilter"):
                scene.cycles.denoising_prefilter = denoising_prefilter
        except Exception:
            pass

    setup_camera(scene, sidecar, base_frame, use_dof, dof_fstop)
    env_meta = sidecar.get("environment") or {}
    setup_lights(scene, sidecar, env_meta, base_frame)
    lookbook_exposure, lookbook_contrast, active_preset = setup_world_sky(scene, env_meta)
    setup_liquids(scene, sidecar, base_frame, frame_count)
    setup_particles(scene, sidecar, base_frame, fps)
    setup_post_fx_and_color(
        scene,
        sidecar,
        base_frame,
        desired_vt,
        lookbook_exposure,
        lookbook_contrast,
        active_preset,
    )

    if output_format == "OPEN_EXR":
        scene.render.image_settings.file_format = "OPEN_EXR"
        scene.render.image_settings.color_mode = (
            "RGBA" if scene.render.film_transparent else "RGB"
        )
        scene.render.image_settings.color_depth = "16"
        scene.render.image_settings.exr_codec = "ZIP"
    else:
        scene.render.image_settings.file_format = "PNG"
        scene.render.image_settings.color_mode = (
            "RGBA" if scene.render.film_transparent else "RGB"
        )
        scene.render.image_settings.color_depth = "8"
        scene.render.image_settings.compression = png_compression
    scene.render.use_file_extension = True
    scene.render.filepath = os.path.join(output_dir, f"{output_prefix}######")

    if save_blend_path:
        os.makedirs(os.path.dirname(save_blend_path) or ".", exist_ok=True)
        try:
            bpy.ops.file.pack_all()
        except Exception:
            pass
        bpy.ops.wm.save_as_mainfile(filepath=save_blend_path)
        print(f"{BLEND_SAVED_MARKER_PREFIX} {save_blend_path}", flush=True)

    completed_frames = 0

    def on_frame_rendered(scn, depsgraph=None) -> None:
        nonlocal completed_frames
        del scn, depsgraph
        completed_frames += 1
        print(f"{FRAME_MARKER_PREFIX} {completed_frames}/{frame_count}", flush=True)

    bpy.app.handlers.render_post.append(on_frame_rendered)
    bpy.ops.render.render(animation=True)


if __name__ == "__main__":
    main()
