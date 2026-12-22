#!/usr/bin/env python3
"""
Generates sculpted CC0 1.0 built-in character models (`stylized_hero`, `chibi_companion`,
`studio_robot`) and the polished `studio-expressive` modular animation pack for Modular Render.

All generated assets are dedicated to the public domain under CC0 1.0 (see ASSETS_LICENSE.md).
"""

from __future__ import annotations

import json
import math
from pathlib import Path
from typing import List, Tuple

from generate_starter_pack import (
    BONES,
    CharacterMeshBuilder,
    PoseDict,
    Vec3,
    _gait_leg_angles,
    blend_poses,
    build_animation_glb,
    lerp,
    pose_sit_canonical,
    pose_stand_relaxed,
    smootherstep,
    smoothstep,
    solve_grounded_hips_y,
)


def generate_additional_characters(starter_root: Path) -> None:
    chars_dir = starter_root / "characters"
    chars_dir.mkdir(parents=True, exist_ok=True)

    # 1. Stylized Hero (athletic taller silhouette, sculpted cobalt armor tunic, gold trim, swept hair crest)
    hero_bones: List[Tuple[str, str | None, Vec3]] = [
        ("Root", None, (0.0, 0.0, 0.0)),
        ("Hips", "Root", (0.0, 1.00, 0.0)),
        ("Spine", "Hips", (0.0, 0.15, 0.0)),
        ("Chest", "Spine", (0.0, 0.26, 0.0)),
        ("Neck", "Chest", (0.0, 0.19, 0.0)),
        ("Head", "Neck", (0.0, 0.10, 0.0)),
        ("LeftShoulder", "Chest", (0.095, 0.15, 0.0)),
        ("LeftUpperArm", "LeftShoulder", (0.125, -0.02, 0.0)),
        ("LeftLowerArm", "LeftUpperArm", (0.0, -0.30, 0.0)),
        ("LeftHand", "LeftLowerArm", (0.0, -0.26, 0.0)),
        ("RightShoulder", "Chest", (-0.095, 0.15, 0.0)),
        ("RightUpperArm", "RightShoulder", (-0.125, -0.02, 0.0)),
        ("RightLowerArm", "RightUpperArm", (0.0, -0.30, 0.0)),
        ("RightHand", "RightLowerArm", (0.0, -0.26, 0.0)),
        ("LeftUpperLeg", "Hips", (0.105, -0.04, 0.0)),
        ("LeftLowerLeg", "LeftUpperLeg", (0.0, -0.46, 0.0)),
        ("LeftFoot", "LeftLowerLeg", (0.0, -0.44, 0.0)),
        ("RightUpperLeg", "Hips", (-0.105, -0.04, 0.0)),
        ("RightLowerLeg", "RightUpperLeg", (0.0, -0.46, 0.0)),
        ("RightFoot", "RightLowerLeg", (0.0, -0.44, 0.0)),
    ]
    hero_mats = [
        {"name": "HeroSkinCream", "pbrMetallicRoughness": {"baseColorFactor": [0.95, 0.87, 0.80, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.56}},
        {"name": "HeroCobaltArmor", "pbrMetallicRoughness": {"baseColorFactor": [0.16, 0.36, 0.74, 1.0], "metallicFactor": 0.18, "roughnessFactor": 0.38}},
        {"name": "HeroGoldTrim", "pbrMetallicRoughness": {"baseColorFactor": [0.90, 0.70, 0.24, 1.0], "metallicFactor": 0.45, "roughnessFactor": 0.28}},
        {"name": "HeroNavyHair", "pbrMetallicRoughness": {"baseColorFactor": [0.12, 0.17, 0.32, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.48}},
        {"name": "HeroSlateUndersuit", "pbrMetallicRoughness": {"baseColorFactor": [0.22, 0.26, 0.34, 1.0], "metallicFactor": 0.08, "roughnessFactor": 0.58}},
        {"name": "HeroEyes", "pbrMetallicRoughness": {"baseColorFactor": [0.10, 0.16, 0.34, 1.0], "metallicFactor": 0.15, "roughnessFactor": 0.18}},
    ]
    hb = CharacterMeshBuilder(hero_bones, hero_mats, include_vertex_colors=True)

    # Belt + sculpted hip tassets
    hb.add_loft(
        4, "Hips", (0.0, 0.0, 0.0),
        [(-0.08, 0.115, 0.088, 0.0), (0.0, 0.152, 0.108, 0.004), (0.06, 0.140, 0.100, 0.002), (0.10, 0.122, 0.090, 0.0)],
        seg_u=18,
    )
    hb.add_beveled_box(2, "Hips", (0.0, 0.065, 0.004), (0.285, 0.048, 0.205), bevel=0.012)
    hb.add_beveled_box(2, "Hips", (0.0, 0.065, 0.112), (0.075, 0.058, 0.028), bevel=0.008)  # gold belt buckle
    # Tapered athletic waist & sculpted cobalt breastplate
    hb.add_loft(
        4, "Spine", (0.0, 0.0, 0.0),
        [(-0.02, 0.120, 0.088, 0.0), (0.06, 0.116, 0.085, 0.004), (0.16, 0.136, 0.098, 0.006), (0.24, 0.156, 0.110, 0.004)],
        seg_u=18,
    )
    hb.add_loft(
        1, "Chest", (0.0, 0.0, 0.0),
        [(-0.04, 0.148, 0.106, 0.004), (0.06, 0.184, 0.124, 0.014), (0.15, 0.192, 0.116, 0.008), (0.21, 0.128, 0.088, -0.002)],
        seg_u=18,
    )
    # Gold collar & chest crest
    hb.add_beveled_box(2, "Chest", (0.0, 0.105, 0.124), (0.135, 0.055, 0.026), bevel=0.010)
    hb.add_loft(
        2, "Chest", (0.0, 0.185, 0.0),
        [(-0.015, 0.125, 0.095, 0.0), (0.020, 0.100, 0.085, -0.008)],
        seg_u=16,
    )
    # Neck + sculpted head + swept heroic hair silhouette + face morphs
    hb.add_tapered_capsule(0, "Neck", (0.0, 0.015, 0.0), (0.0, 0.085, 0.0), 0.044, 0.038, seg_u=14)
    hb.add_loft(
        0, "Head", (0.0, 0.0, 0.0),
        [
            (0.000, 0.044, 0.050, 0.010),
            (0.036, 0.075, 0.084, 0.010),
            (0.088, 0.095, 0.104, 0.006),
            (0.145, 0.100, 0.108, 0.000),
            (0.198, 0.090, 0.098, -0.005),
            (0.228, 0.052, 0.058, -0.006),
        ],
        seg_u=18,
    )
    # Sculpted full hair dome + nape coverage + front fringe + swept heroic crest
    hb.add_loft(
        3, "Head", (0.0, 0.0, 0.0),
        [
            (0.065, 0.094, 0.104, -0.026),
            (0.115, 0.108, 0.118, -0.020),
            (0.165, 0.114, 0.122, -0.014),
            (0.212, 0.104, 0.116, -0.012),
            (0.244, 0.064, 0.078, -0.016),
        ],
        seg_u=16,
    )
    hb.add_tapered_capsule(3, "Head", (0.0, 0.210, 0.055), (0.0, 0.255, -0.072), 0.054, 0.024, seg_u=12)
    hb.add_tapered_capsule(3, "Head", (-0.030, 0.192, 0.075), (0.035, 0.156, 0.092), 0.030, 0.016, seg_u=10)  # front hair sweep
    for s in (1.0, -1.0):
        hb.add_tapered_capsule(3, "Head", (s * 0.080, 0.175, 0.020), (s * 0.094, 0.065, -0.005), 0.034, 0.018, seg_u=10)
    hb.add_expressive_face(5, 4, "Head", (0.0, 0.108, 0.006), 0.096, 0.106, 0.104, is_visor=False)

    # Heroic pauldrons, arms, gauntlets, hands
    for side_name, s in (("Left", 1.0), ("Right", -1.0)):
        hb.add_ellipsoid(1, f"{side_name}Shoulder", (s * 0.075, 0.020, 0.0), (0.078, 0.056, 0.072), 14, 10)
        hb.add_ellipsoid(2, f"{side_name}Shoulder", (s * 0.095, 0.038, 0.0), (0.058, 0.024, 0.062), 12, 8)
        hb.add_ellipsoid(4, f"{side_name}UpperArm", (0.0, 0.0, 0.0), (0.052, 0.052, 0.052), 12, 8)
        hb.add_tapered_capsule(4, f"{side_name}UpperArm", (0.0, -0.02, 0.0), (0.0, -0.28, 0.0), 0.050, 0.042, seg_u=14)
        hb.add_ellipsoid(2, f"{side_name}LowerArm", (0.0, 0.0, 0.0), (0.044, 0.042, 0.044), 12, 8)
        hb.add_tapered_capsule(1, f"{side_name}LowerArm", (0.0, -0.02, 0.0), (0.0, -0.24, 0.0), 0.046, 0.036, seg_u=14)
        hb.add_sculpted_hand(2, 4, f"{side_name}Hand", side=s, scale=1.04)

    # Legs, greaves, armored boots
    for side_name in ("Left", "Right"):
        hb.add_ellipsoid(4, f"{side_name}UpperLeg", (0.0, 0.0, 0.0), (0.068, 0.065, 0.068), 12, 8)
        hb.add_tapered_capsule(4, f"{side_name}UpperLeg", (0.0, -0.03, 0.0), (0.0, -0.43, 0.0), 0.068, 0.052, seg_u=14)
        hb.add_ellipsoid(2, f"{side_name}LowerLeg", (0.0, 0.0, 0.010), (0.054, 0.052, 0.056), 12, 8)  # knee guard
        hb.add_tapered_capsule(1, f"{side_name}LowerLeg", (0.0, -0.03, 0.0), (0.0, -0.41, 0.0), 0.055, 0.040, seg_u=14)
        hb.add_sculpted_foot(1, 2, f"{side_name}Foot", ankle_y=0.06, scale=1.06)

    hb.export_glb(chars_dir / "stylized_hero.glb", "StylizedHero")

    # 2. Compact Companion (stylized shorter anime-proportioned character with warm coral hoodie/skirt & twin buns)
    comp_bones: List[Tuple[str, str | None, Vec3]] = [
        ("Root", None, (0.0, 0.0, 0.0)),
        ("Hips", "Root", (0.0, 0.72, 0.0)),
        ("Spine", "Hips", (0.0, 0.11, 0.0)),
        ("Chest", "Spine", (0.0, 0.18, 0.0)),
        ("Neck", "Chest", (0.0, 0.14, 0.0)),
        ("Head", "Neck", (0.0, 0.08, 0.0)),
        ("LeftShoulder", "Chest", (0.068, 0.11, 0.0)),
        ("LeftUpperArm", "LeftShoulder", (0.092, -0.015, 0.0)),
        ("LeftLowerArm", "LeftUpperArm", (0.0, -0.21, 0.0)),
        ("LeftHand", "LeftLowerArm", (0.0, -0.19, 0.0)),
        ("RightShoulder", "Chest", (-0.068, 0.11, 0.0)),
        ("RightUpperArm", "RightShoulder", (-0.092, -0.015, 0.0)),
        ("RightLowerArm", "RightUpperArm", (0.0, -0.21, 0.0)),
        ("RightHand", "RightLowerArm", (0.0, -0.19, 0.0)),
        ("LeftUpperLeg", "Hips", (0.085, -0.03, 0.0)),
        ("LeftLowerLeg", "LeftUpperLeg", (0.0, -0.33, 0.0)),
        ("LeftFoot", "LeftLowerLeg", (0.0, -0.31, 0.0)),
        ("RightUpperLeg", "Hips", (-0.085, -0.03, 0.0)),
        ("RightLowerLeg", "RightUpperLeg", (0.0, -0.33, 0.0)),
        ("RightFoot", "RightLowerLeg", (0.0, -0.31, 0.0)),
    ]
    comp_mats = [
        {"name": "CompanionSkin", "pbrMetallicRoughness": {"baseColorFactor": [0.97, 0.87, 0.80, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.60}},
        {"name": "CompanionCoralTunic", "pbrMetallicRoughness": {"baseColorFactor": [0.89, 0.42, 0.36, 1.0], "metallicFactor": 0.04, "roughnessFactor": 0.50}},
        {"name": "CompanionCreamTrim", "pbrMetallicRoughness": {"baseColorFactor": [0.96, 0.94, 0.90, 1.0], "metallicFactor": 0.02, "roughnessFactor": 0.55}},
        {"name": "CompanionHairChestnut", "pbrMetallicRoughness": {"baseColorFactor": [0.34, 0.21, 0.18, 1.0], "metallicFactor": 0.04, "roughnessFactor": 0.52}},
        {"name": "CompanionSlateBoots", "pbrMetallicRoughness": {"baseColorFactor": [0.19, 0.23, 0.31, 1.0], "metallicFactor": 0.10, "roughnessFactor": 0.38}},
    ]
    cb = CharacterMeshBuilder(comp_bones, comp_mats, include_vertex_colors=True)

    # Flared skirt/tunic bottom around hips
    cb.add_loft(
        1, "Hips", (0.0, 0.0, 0.0),
        [(-0.125, 0.175, 0.155, 0.0), (-0.050, 0.148, 0.125, 0.0), (0.035, 0.124, 0.100, 0.0), (0.080, 0.108, 0.088, 0.0)],
        seg_u=18,
    )
    cb.add_loft(
        2, "Hips", (0.0, -0.115, 0.0),
        [(-0.015, 0.180, 0.160, 0.0), (0.012, 0.174, 0.154, 0.0)],
        seg_u=18,
    )
    # Cozy sweater torso & cream scarf collar
    cb.add_loft(
        1, "Spine", (0.0, 0.0, 0.0),
        [(-0.02, 0.108, 0.086, 0.0), (0.06, 0.105, 0.084, 0.004), (0.14, 0.118, 0.092, 0.006)],
        seg_u=16,
    )
    cb.add_loft(
        1, "Chest", (0.0, 0.0, 0.0),
        [(-0.03, 0.116, 0.092, 0.004), (0.05, 0.132, 0.102, 0.008), (0.12, 0.128, 0.095, 0.004), (0.15, 0.088, 0.072, 0.0)],
        seg_u=16,
    )
    cb.add_ellipsoid(2, "Chest", (0.0, 0.138, 0.005), (0.096, 0.034, 0.086), 16, 8)  # cozy scarf ring
    # Neck + expressive larger anime-proportioned head + sculpted bob & twin buns
    cb.add_tapered_capsule(0, "Neck", (0.0, 0.012, 0.0), (0.0, 0.072, 0.0), 0.038, 0.034, seg_u=12)
    cb.add_loft(
        0, "Head", (0.0, 0.0, 0.0),
        [
            (0.005, 0.050, 0.056, 0.010),
            (0.048, 0.094, 0.100, 0.010),
            (0.108, 0.118, 0.122, 0.006),
            (0.172, 0.120, 0.124, 0.000),
            (0.228, 0.102, 0.108, -0.004),
            (0.258, 0.055, 0.062, -0.006),
        ],
        seg_u=18,
    )
    # Sculpted full hair bob, soft front bangs & twin hair buns
    cb.add_loft(
        3, "Head", (0.0, 0.0, 0.0),
        [
            (0.045, 0.118, 0.124, -0.030),
            (0.110, 0.130, 0.134, -0.022),
            (0.175, 0.134, 0.138, -0.014),
            (0.228, 0.122, 0.128, -0.010),
            (0.268, 0.072, 0.082, -0.010),
        ],
        seg_u=18,
    )
    cb.add_ellipsoid(3, "Head", (0.0, 0.212, 0.076), (0.095, 0.044, 0.045), 14, 8)  # front bangs
    for s in (1.0, -1.0):
        cb.add_ellipsoid(3, "Head", (s * 0.118, 0.218, -0.026), (0.054, 0.054, 0.052), 12, 10)  # twin buns
        cb.add_tapered_capsule(3, "Head", (s * 0.098, 0.185, 0.028), (s * 0.110, 0.048, 0.012), 0.038, 0.022, seg_u=10)
    cb.add_expressive_face(4, 1, "Head", (0.0, 0.122, 0.006), 0.116, 0.122, 0.120, is_visor=False)

    for side_name, s in (("Left", 1.0), ("Right", -1.0)):
        cb.add_ellipsoid(1, f"{side_name}Shoulder", (s * 0.045, 0.0, 0.0), (0.044, 0.042, 0.044), 10, 8)
        cb.add_ellipsoid(1, f"{side_name}UpperArm", (0.0, 0.0, 0.0), (0.040, 0.040, 0.040), 10, 8)
        cb.add_tapered_capsule(1, f"{side_name}UpperArm", (0.0, -0.015, 0.0), (0.0, -0.195, 0.0), 0.040, 0.034, seg_u=12)
        cb.add_ellipsoid(2, f"{side_name}LowerArm", (0.0, 0.0, 0.0), (0.036, 0.035, 0.036), 10, 8)
        cb.add_tapered_capsule(0, f"{side_name}LowerArm", (0.0, -0.015, 0.0), (0.0, -0.175, 0.0), 0.033, 0.026, seg_u=12)
        cb.add_sculpted_hand(0, 2, f"{side_name}Hand", side=s, scale=0.82)

    for side_name in ("Left", "Right"):
        cb.add_ellipsoid(4, f"{side_name}UpperLeg", (0.0, 0.0, 0.0), (0.052, 0.050, 0.052), 10, 8)
        cb.add_tapered_capsule(4, f"{side_name}UpperLeg", (0.0, -0.02, 0.0), (0.0, -0.31, 0.0), 0.052, 0.040, seg_u=12)
        cb.add_ellipsoid(2, f"{side_name}LowerLeg", (0.0, 0.0, 0.0), (0.042, 0.040, 0.042), 10, 8)
        cb.add_tapered_capsule(0, f"{side_name}LowerLeg", (0.0, -0.02, 0.0), (0.0, -0.29, 0.0), 0.040, 0.032, seg_u=12)
        cb.add_sculpted_foot(4, 2, f"{side_name}Foot", ankle_y=0.05, scale=0.85)

    cb.export_glb(chars_dir / "chibi_companion.glb", "CompactCompanion")

    # 3. Articulated Studio Bot (chamfered sci-fi chassis, amber mechanical joints, glowing cyan visor & reactor core)
    bot_mats = [
        {"name": "BotGraphiteArmor", "pbrMetallicRoughness": {"baseColorFactor": [0.25, 0.28, 0.34, 1.0], "metallicFactor": 0.55, "roughnessFactor": 0.34}},
        {"name": "BotAmberJoints", "pbrMetallicRoughness": {"baseColorFactor": [0.92, 0.62, 0.18, 1.0], "metallicFactor": 0.38, "roughnessFactor": 0.32}},
        {"name": "BotCyanOptics", "pbrMetallicRoughness": {"baseColorFactor": [0.18, 0.88, 0.96, 1.0], "metallicFactor": 0.12, "roughnessFactor": 0.16}, "emissiveFactor": [0.10, 0.55, 0.65]},
        {"name": "BotDarkFrame", "pbrMetallicRoughness": {"baseColorFactor": [0.13, 0.15, 0.19, 1.0], "metallicFactor": 0.40, "roughnessFactor": 0.45}},
    ]
    bb = CharacterMeshBuilder(BONES, bot_mats, include_vertex_colors=True)

    # Mech pelvis & spine piston core
    bb.add_beveled_box(0, "Hips", (0.0, 0.015, 0.0), (0.27, 0.14, 0.18), bevel=0.020)
    bb.add_tapered_capsule(3, "Spine", (0.0, -0.02, 0.0), (0.0, 0.22, 0.0), 0.088, 0.098, seg_u=12)
    bb.add_beveled_box(1, "Spine", (0.0, 0.10, 0.0), (0.20, 0.09, 0.14), bevel=0.014)
    # Chamfered armored chest chassis + glowing cyan reactor core
    bb.add_beveled_box(0, "Chest", (0.0, 0.095, 0.005), (0.34, 0.22, 0.22), bevel=0.028)
    bb.add_ellipsoid(2, "Chest", (0.0, 0.100, 0.114), (0.048, 0.048, 0.018), 14, 10)  # cyan reactor
    bb.add_beveled_box(1, "Chest", (0.0, 0.100, -0.112), (0.18, 0.15, 0.045), bevel=0.012)  # backpack thruster housing
    # Mechanical neck & sleek helmet with curved cyan visor + speech grille
    bb.add_tapered_capsule(3, "Neck", (0.0, 0.015, 0.0), (0.0, 0.085, 0.0), 0.044, 0.038, seg_u=12)
    bb.add_beveled_box(0, "Head", (0.0, 0.110, 0.0), (0.21, 0.21, 0.215), bevel=0.038)
    bb.add_beveled_box(1, "Head", (0.0, 0.218, -0.01), (0.036, 0.050, 0.135), bevel=0.008)  # head crest fin
    for s in (1.0, -1.0):
        bb.add_ellipsoid(1, "Head", (s * 0.108, 0.115, 0.0), (0.018, 0.038, 0.038), 10, 8)  # ear audio pods
    bb.add_expressive_face(2, 2, "Head", (0.0, 0.108, 0.005), 0.102, 0.102, 0.106, is_visor=True)

    for side_name, s in (("Left", 1.0), ("Right", -1.0)):
        bb.add_beveled_box(1, f"{side_name}Shoulder", (s * 0.068, 0.020, 0.0), (0.135, 0.105, 0.135), bevel=0.022)
        bb.add_ellipsoid(3, f"{side_name}UpperArm", (0.0, 0.0, 0.0), (0.052, 0.052, 0.052), 12, 8)
        bb.add_tapered_capsule(0, f"{side_name}UpperArm", (0.0, -0.03, 0.0), (0.0, -0.25, 0.0), 0.048, 0.044, seg_u=12)
        bb.add_ellipsoid(1, f"{side_name}LowerArm", (0.0, 0.0, 0.0), (0.045, 0.045, 0.045), 12, 8)
        bb.add_tapered_capsule(0, f"{side_name}LowerArm", (0.0, -0.025, 0.0), (0.0, -0.225, 0.0), 0.046, 0.038, seg_u=12)
        bb.add_sculpted_hand(1, 3, f"{side_name}Hand", side=s, scale=1.02)

    for side_name in ("Left", "Right"):
        bb.add_ellipsoid(3, f"{side_name}UpperLeg", (0.0, 0.0, 0.0), (0.064, 0.062, 0.064), 12, 8)
        bb.add_tapered_capsule(0, f"{side_name}UpperLeg", (0.0, -0.03, 0.0), (0.0, -0.40, 0.0), 0.064, 0.052, seg_u=12)
        bb.add_ellipsoid(1, f"{side_name}LowerLeg", (0.0, 0.0, 0.008), (0.052, 0.050, 0.054), 12, 8)
        bb.add_tapered_capsule(0, f"{side_name}LowerLeg", (0.0, -0.03, 0.0), (0.0, -0.38, 0.0), 0.054, 0.042, seg_u=12)
        bb.add_sculpted_foot(1, 3, f"{side_name}Foot", ankle_y=0.06, scale=1.06)

    bb.export_glb(chars_dir / "studio_robot.glb", "StudioBot")

    # Update starter-humanoid manifest.json to declare all 4 built-in CC0 characters cleanly
    manifest_path = starter_root / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["characters"] = [
        {
            "character_id": "humanoid_mannequin",
            "display_name": "Studio Mannequin",
            "file": "characters/humanoid_mannequin.glb",
            "description": "Sculpted CC0 articulated humanoid studio figure with spherical joints and lip-sync/expression morphs.",
            "tags": ["mannequin", "balanced", "starter"],
            "body_types": ["humanoid"],
            "default_scale": 1.0,
        },
        {
            "character_id": "stylized_hero",
            "display_name": "Stylized Hero",
            "file": "characters/stylized_hero.glb",
            "description": "Athletic taller sculpted hero in cobalt armor, gold trim, swept hair crest, and facial morphs.",
            "tags": ["stylized", "hero", "tall"],
            "body_types": ["humanoid"],
            "default_scale": 1.0,
        },
        {
            "character_id": "chibi_companion",
            "display_name": "Compact Companion",
            "file": "characters/chibi_companion.glb",
            "description": "Compact stylized companion with twin-bun hair, coral tunic, facial morphs, and height-compensated IK.",
            "tags": ["stylized", "compact", "companion"],
            "body_types": ["humanoid"],
            "default_scale": 1.0,
        },
        {
            "character_id": "studio_robot",
            "display_name": "Studio Bot",
            "file": "characters/studio_robot.glb",
            "description": "Articulated chamfered robotics figure with glowing cyan optical visor, chest reactor, and speech morphs.",
            "tags": ["robot", "scifi", "metallic"],
            "body_types": ["humanoid"],
            "default_scale": 1.0,
        },
    ]
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


# --- Polished Expressive & Athletic Animation Pose Generators ---

def _env(u: float, ramp: float = 0.22) -> float:
    if u < ramp:
        return smootherstep(u / ramp)
    if u > 1.0 - ramp:
        return smootherstep((1.0 - u) / ramp)
    return 1.0


def pose_cheer_celebrate(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Joyful double-arm overhead V-victory cheer! Arms raise smoothly OUTWARD (+rz left, -rz right)
    high above the shoulders with enthusiastic rhythmic pumps and zero head/hair clipping.
    """
    e_env = _env(u, 0.22)
    pump = math.sin(2.0 * math.pi * 2.0 * u) * e_env
    _, e = pose_stand_relaxed(0.0)

    e["Spine"] = (-0.02 * e_env, 0.0, 0.02 * pump)
    e["Chest"] = (-0.04 * e_env, 0.0, 0.04 * pump)
    e["Neck"] = (-0.04 * e_env, 0.0, 0.0)
    e["Head"] = (-0.09 * e_env, 0.0, -0.03 * pump)

    # Raise both arms high, outward, and slightly forward (+rx once raised past horizontal!) into an open V
    e["LeftShoulder"] = (0.0, 0.0, lerp(0.04, 0.26, e_env))
    e["LeftUpperArm"] = (
        lerp(0.03, 0.26, e_env) + 0.10 * pump,
        lerp(0.05, -0.10, e_env),
        lerp(0.17, 2.50, e_env) + 0.10 * pump,
    )
    e["LeftLowerArm"] = (lerp(-0.22, -0.25, e_env) - 0.14 * pump, 0.0, lerp(-0.04, 0.16, e_env))

    e["RightShoulder"] = (0.0, 0.0, lerp(-0.04, -0.26, e_env))
    e["RightUpperArm"] = (
        lerp(0.03, 0.26, e_env) - 0.10 * pump,
        lerp(-0.05, 0.10, e_env),
        lerp(-0.17, -2.50, e_env) - 0.10 * pump,
    )
    e["RightLowerArm"] = (lerp(-0.22, -0.25, e_env) + 0.14 * pump, 0.0, lerp(0.04, -0.16, e_env))

    # Subtle energetic knee bounce
    bounce = max(0.0, abs(pump)) * 0.025
    hips_y = solve_grounded_hips_y(e, extra_lift=bounce)
    return (0.0, hips_y, 0.0), e


def pose_nod_agree(u: float) -> Tuple[Vec3, PoseDict]:
    """Warm double-nod (entry_stance: any / exit_stance: any, works both standing and seated)."""
    e_env = _env(u, 0.18)
    nod = math.sin(2.0 * math.pi * 2.0 * u)
    # Emphasize downward dip (+rx) over upward rebound
    dip = (0.14 + 0.18 * nod) * e_env
    return (
        (0.0, 0.0, 0.0),
        {
            "Spine": (0.025 * e_env, 0.0, 0.0),
            "Chest": (0.025 * e_env + 0.02 * nod * e_env, 0.0, 0.0),
            "Neck": (0.08 * e_env + 0.07 * nod * e_env, 0.0, 0.0),
            "Head": (dip, 0.0, 0.0),
        },
    )


def pose_point_forward(u: float) -> Tuple[Vec3, PoseDict]:
    """Crisp directional forward point with Right arm cleanly extended at shoulder height."""
    e_env = _env(u, 0.24)
    steady = math.sin(2.0 * math.pi * u) * 0.025 * e_env
    _, e = pose_stand_relaxed(0.0)

    e["Spine"] = (0.03 * e_env, 0.10 * e_env, 0.0)
    e["Chest"] = (0.03 * e_env, 0.12 * e_env, 0.0)
    e["Head"] = (-0.02 * e_env, -0.16 * e_env, 0.0)

    e["RightShoulder"] = (-0.06 * e_env, -0.05 * e_env, lerp(-0.04, -0.10, e_env))
    e["RightUpperArm"] = (
        lerp(0.03, -1.48, e_env) + steady,
        lerp(-0.05, 0.06, e_env),
        lerp(-0.17, -0.14, e_env),
    )
    e["RightLowerArm"] = (lerp(-0.22, -0.08, e_env), 0.0, lerp(0.04, 0.0, e_env))
    e["RightHand"] = (0.04 * e_env, 0.0, 0.0)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (0.0, hips_y, 0.0), e


def pose_bow_polite(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Poised polite bow: hips hinge slightly back over grounded feet, spine/chest/neck/head
    curve smoothly forward, arms rest neatly forward along the outer thighs (zero clipping!).
    """
    e_env = _env(u, 0.30)
    _, e = pose_stand_relaxed(0.0)

    e["Hips"] = (0.20 * e_env, 0.0, 0.0)
    e["Spine"] = (0.30 * e_env, 0.0, 0.0)
    e["Chest"] = (0.22 * e_env, 0.0, 0.0)
    e["Neck"] = (0.10 * e_env, 0.0, 0.0)
    e["Head"] = (0.12 * e_env, 0.0, 0.0)

    # Counter-rotate upper legs so shins stay vertical and feet stay flat on the floor
    e["LeftUpperLeg"] = (-0.03 - 0.24 * e_env, 0.02, 0.035)
    e["RightUpperLeg"] = (-0.03 - 0.24 * e_env, -0.02, -0.035)
    e["LeftLowerLeg"] = (0.06 + 0.08 * e_env, 0.0, 0.0)
    e["RightLowerLeg"] = (0.06 + 0.08 * e_env, 0.0, 0.0)
    e["LeftFoot"] = (-0.03 - 0.04 * e_env, 0.0, -0.02)
    e["RightFoot"] = (-0.03 - 0.04 * e_env, 0.0, 0.02)

    # Keep arms hanging naturally forward-downward along outer thighs (NOT pinned behind back!)
    e["LeftShoulder"] = (0.05 * e_env, 0.0, 0.05)
    e["LeftUpperArm"] = (lerp(0.03, -0.52, e_env), 0.06, lerp(0.17, 0.19, e_env))
    e["LeftLowerArm"] = (lerp(-0.22, -0.18, e_env), 0.0, -0.04)
    e["RightShoulder"] = (0.05 * e_env, 0.0, -0.05)
    e["RightUpperArm"] = (lerp(0.03, -0.52, e_env), -0.06, lerp(-0.17, -0.19, e_env))
    e["RightLowerArm"] = (lerp(-0.22, -0.18, e_env), 0.0, 0.04)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (0.0, hips_y, -0.05 * e_env), e


def pose_jog_main(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Relaxed jog matching the exact passing-phase convention of walk_casual & run_energetic
    (u=0.0 Left passing, u=0.5 Right passing) for smooth intra-group locomotion switches.
    """
    p = u % 1.0
    a = 2.0 * math.pi * p
    s = math.sin(a)

    l_hip, l_knee, l_foot = _gait_leg_angles(
        p, hip_fwd=0.58, hip_back=0.44,
        swing_knee=1.02, stance_knee=0.22,
        ankle_strike=0.12, ankle_push=0.28,
    )
    r_hip, r_knee, r_foot = _gait_leg_angles(
        p + 0.5, hip_fwd=0.58, hip_back=0.44,
        swing_knee=1.02, stance_knee=0.22,
        ankle_strike=0.12, ankle_push=0.28,
    )

    l_arm_rx = 0.54 * s - 0.02
    r_arm_rx = -0.54 * s - 0.02
    l_elbow_rx = -1.08 - 0.18 * max(0.0, -s)
    r_elbow_rx = -1.08 - 0.18 * max(0.0, s)

    eulers: PoseDict = {
        "Hips": (0.08, -0.09 * s, 0.035 * math.cos(a)),
        "Spine": (0.07, 0.07 * s, -0.02 * math.cos(a)),
        "Chest": (0.05, 0.10 * s, -0.015 * math.cos(a)),
        "Neck": (-0.05, -0.03 * s, 0.0),
        "Head": (-0.07, -0.04 * s, 0.0),
        "LeftShoulder": (0.05 * s, 0.0, 0.05),
        "LeftUpperArm": (l_arm_rx, 0.06, 0.21 + 0.03 * abs(s)),
        "LeftLowerArm": (l_elbow_rx, 0.0, -0.08),
        "LeftHand": (0.0, 0.0, -0.04),
        "RightShoulder": (-0.05 * s, 0.0, -0.05),
        "RightUpperArm": (r_arm_rx, -0.06, -0.21 - 0.03 * abs(s)),
        "RightLowerArm": (r_elbow_rx, 0.0, 0.08),
        "RightHand": (0.0, 0.0, 0.04),
        "LeftUpperLeg": (l_hip, 0.0, 0.032),
        "LeftLowerLeg": (l_knee, 0.0, 0.0),
        "LeftFoot": (l_foot, 0.0, -0.02),
        "RightUpperLeg": (r_hip, 0.0, -0.032),
        "RightLowerLeg": (r_knee, 0.0, 0.0),
        "RightFoot": (r_foot, 0.0, 0.02),
    }
    flight = (abs(math.sin(a)) ** 2) * 0.026
    hips_y = solve_grounded_hips_y(eulers, extra_lift=flight)
    hips_x = -0.016 * math.cos(a)
    return (hips_x, hips_y, 0.0), eulers


def pose_jog_enter(u: float) -> Tuple[Vec3, PoseDict]:
    t = smootherstep(u)
    stand = pose_stand_relaxed(0.0)
    jog0 = pose_jog_main(0.0)
    hips, e = blend_poses(stand, jog0, t)
    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2]), e


def pose_jog_exit(u: float) -> Tuple[Vec3, PoseDict]:
    return pose_jog_enter(1.0 - u)


def pose_jump_hop(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Crisp 4-beat athletic hop:
      0.00..0.24: Grounded crouch anticipation (arms sweep back, knees flex, feet planted)
      0.24..0.68: Explosive push-off & parabolic air arc with athletic knee tuck & outward arm lift
      0.68..0.84: Soft grounded landing absorption
      0.84..1.00: Smooth recovery to exact stand_relaxed(0.0)
    """
    _, e = pose_stand_relaxed(0.0)
    air_lift = 0.0

    if u < 0.24:
        t = smootherstep(u / 0.24)
        e["Spine"] = (0.015 + 0.22 * t, 0.0, 0.0)
        e["Chest"] = (-0.01 + 0.12 * t, 0.0, 0.0)
        e["Head"] = (-0.12 * t, 0.0, 0.0)
        e["LeftUpperLeg"] = (-0.03 - 0.52 * t, 0.02, 0.05)
        e["RightUpperLeg"] = (-0.03 - 0.52 * t, -0.02, -0.05)
        e["LeftLowerLeg"] = (0.06 + 0.88 * t, 0.0, 0.0)
        e["RightLowerLeg"] = (0.06 + 0.88 * t, 0.0, 0.0)
        e["LeftFoot"] = (-0.03 - 0.34 * t, 0.0, -0.02)
        e["RightFoot"] = (-0.03 - 0.34 * t, 0.0, 0.02)
        e["LeftUpperArm"] = (lerp(0.03, 0.62, t), 0.05, lerp(0.17, 0.28, t))
        e["RightUpperArm"] = (lerp(0.03, 0.62, t), -0.05, lerp(-0.17, -0.28, t))
        e["LeftLowerArm"] = (lerp(-0.22, -0.45, t), 0.0, -0.04)
        e["RightLowerArm"] = (lerp(-0.22, -0.45, t), 0.0, 0.04)
    elif u < 0.68:
        air_u = (u - 0.24) / 0.44
        arc = math.sin(air_u * math.pi)
        tuck = math.sin(air_u * math.pi) ** 1.2
        # Smooth blend from crouch at air_u=0 into airborne tuck, then extend slightly before landing
        crouch_rem = max(0.0, 1.0 - air_u * 4.5)
        air_lift = 0.30 * arc
        e["Spine"] = (0.015 + 0.22 * crouch_rem - 0.06 * arc, 0.0, 0.0)
        e["Chest"] = (-0.01 + 0.12 * crouch_rem - 0.06 * arc, 0.0, 0.0)
        e["Head"] = (-0.12 * crouch_rem + 0.05 * arc, 0.0, 0.0)
        e["LeftUpperLeg"] = (-0.03 - 0.52 * crouch_rem - 0.46 * tuck, 0.02, 0.06)
        e["RightUpperLeg"] = (-0.03 - 0.52 * crouch_rem - 0.46 * tuck, -0.02, -0.06)
        e["LeftLowerLeg"] = (0.06 + 0.88 * crouch_rem + 0.82 * tuck, 0.0, 0.0)
        e["RightLowerLeg"] = (0.06 + 0.88 * crouch_rem + 0.82 * tuck, 0.0, 0.0)
        e["LeftFoot"] = (-0.03 - 0.34 * crouch_rem + 0.28 * arc, 0.0, -0.02)
        e["RightFoot"] = (-0.03 - 0.34 * crouch_rem + 0.28 * arc, 0.0, 0.02)
        # Arms lift athletically upward and OUTWARD (not stiff zombie forward!)
        arm_swing = smoothstep(min(1.0, air_u * 3.0)) * (1.0 - 0.35 * max(0.0, (air_u - 0.65) / 0.35))
        e["LeftUpperArm"] = (lerp(0.62, -0.55, arm_swing), 0.08, lerp(0.28, 1.42, arm_swing))
        e["RightUpperArm"] = (lerp(0.62, -0.55, arm_swing), -0.08, lerp(-0.28, -1.42, arm_swing))
        e["LeftLowerArm"] = (lerp(-0.45, -0.68, arm_swing), 0.0, -0.08)
        e["RightLowerArm"] = (lerp(-0.45, -0.68, arm_swing), 0.0, 0.08)
    else:
        land_u = (u - 0.68) / 0.32
        absorb = math.sin(min(1.0, land_u / 0.65) * math.pi) if land_u < 0.65 else 0.0
        # Carry slight residual arm return at the start of landing
        arm_ret = max(0.0, 1.0 - land_u * 3.0)
        e["Spine"] = (0.015 + 0.20 * absorb, 0.0, 0.0)
        e["Chest"] = (-0.01 + 0.10 * absorb, 0.0, 0.0)
        e["Head"] = (-0.08 * absorb, 0.0, 0.0)
        e["LeftUpperLeg"] = (-0.03 - 0.44 * absorb, 0.02, 0.05)
        e["RightUpperLeg"] = (-0.03 - 0.44 * absorb, -0.02, -0.05)
        e["LeftLowerLeg"] = (0.06 + 0.76 * absorb, 0.0, 0.0)
        e["RightLowerLeg"] = (0.06 + 0.76 * absorb, 0.0, 0.0)
        e["LeftFoot"] = (-0.03 - 0.28 * absorb, 0.0, -0.02)
        e["RightFoot"] = (-0.03 - 0.28 * absorb, 0.0, 0.02)
        e["LeftUpperArm"] = (lerp(0.03 + 0.32 * absorb, -0.35, arm_ret), 0.05, lerp(0.17 + 0.14 * absorb, 0.65, arm_ret))
        e["RightUpperArm"] = (lerp(0.03 + 0.32 * absorb, -0.35, arm_ret), -0.05, lerp(-0.17 - 0.14 * absorb, -0.65, arm_ret))
        e["LeftLowerArm"] = (lerp(-0.22 - 0.28 * absorb, -0.60, arm_ret), 0.0, -0.04)
        e["RightLowerArm"] = (lerp(-0.22 - 0.28 * absorb, -0.60, arm_ret), 0.0, 0.04)

    hips_y = solve_grounded_hips_y(e, extra_lift=air_lift)
    return (0.0, hips_y, 0.0), e


def pose_sit_talk(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Expressive seated conversation! Matches sit_idle cleanly at u=0.0, adding lively
    alternating open-palm gestures clear of the torso & lap plus engaging head turns/nods.
    """
    a = 2.0 * math.pi * u
    s = math.sin(a)
    s2 = math.sin(2.0 * a)
    c = (1.0 - math.cos(a)) * 0.5  # 0 at u=0,1; 1 at u=0.5 (guarantees smooth u=0 entry!)

    hips, e = pose_sit_canonical(breath=0.5 * s, head_glance=0.14 * s)
    e["Spine"] = (e["Spine"][0] + 0.03 * c, 0.04 * s, 0.02 * s)
    e["Chest"] = (e["Chest"][0] + 0.03 * c, 0.06 * s, 0.02 * s)
    e["Head"] = (0.04 * s2 * c, 0.14 * s, -0.05 * s)

    # Conversational forearm lifts with clear outward abduction (zero torso clipping!)
    e["LeftUpperArm"] = (-0.42 - 0.14 * max(0.0, s), 0.10, 0.26 + 0.08 * max(0.0, s))
    e["LeftLowerArm"] = (-0.78 - 0.32 * c - 0.18 * s2, 0.0, -0.14)
    e["RightUpperArm"] = (-0.42 - 0.14 * max(0.0, -s), -0.10, -0.26 - 0.08 * max(0.0, -s))
    e["RightLowerArm"] = (-0.78 - 0.32 * c + 0.18 * s2, 0.0, 0.14)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (hips[0], hips_y, hips[2]), e


def pose_think_ponder(u: float) -> Tuple[Vec3, PoseDict]:
    """
    Thoughtful hand-to-chin pose! Right hand rests poised right in front of the chin
    while left arm crosses cleanly under the chest to support the right elbow, with
    subtle contrapposto weight shift and gentle breathing.
    """
    a = 2.0 * math.pi * u
    breathe = math.sin(a)
    _, e = pose_stand_relaxed(0.0)

    # Subtle contrapposto hip shift & contemplative head tilt
    e["Hips"] = (0.02, -0.04, 0.035)
    e["Spine"] = (0.04 + 0.015 * breathe, -0.04, -0.025)
    e["Chest"] = (0.02 + 0.018 * breathe, -0.03, -0.02)
    e["Neck"] = (0.04, 0.04, -0.03)
    e["Head"] = (0.08 + 0.025 * breathe, 0.06, -0.08)

    # Left arm crosses gracefully across lower ribcage (clear in front of torso, +Z!)
    e["LeftShoulder"] = (-0.06, -0.10, 0.06)
    e["LeftUpperArm"] = (-0.42, -0.42, 0.22)
    e["LeftLowerArm"] = (-1.18, 0.55, -0.30)
    e["LeftHand"] = (0.0, 0.0, -0.08)

    # Right arm raises forward & curves inward so RightHand hovers right below/in front of chin!
    e["RightShoulder"] = (-0.08, 0.10, -0.08)
    e["RightUpperArm"] = (-0.82 + 0.02 * breathe, 0.36, -0.14)
    e["RightLowerArm"] = (-1.78 - 0.02 * breathe, -0.35, 0.34)
    e["RightHand"] = (-0.12, 0.0, 0.08)

    # Slight relaxed weight-bearing stance
    e["LeftUpperLeg"] = (-0.06, 0.05, 0.05)
    e["LeftLowerLeg"] = (0.12, 0.0, 0.0)
    e["LeftFoot"] = (-0.06, 0.0, -0.03)
    e["RightUpperLeg"] = (-0.02, -0.02, -0.03)
    e["RightLowerLeg"] = (0.04, 0.0, 0.0)
    e["RightFoot"] = (-0.02, 0.0, 0.02)

    hips_y = solve_grounded_hips_y(e, extra_lift=0.0)
    return (-0.02, hips_y, 0.0), e


def generate_expressive_pack(pack_root: Path) -> None:
    clips_dir = pack_root / "clips"
    clips_dir.mkdir(parents=True, exist_ok=True)

    build_animation_glb(clips_dir / "cheer_celebrate.glb", "CheerCelebrate", 1.8, 41, pose_cheer_celebrate)
    build_animation_glb(clips_dir / "nod_agree.glb", "NodAgree", 1.2, 29, pose_nod_agree)
    build_animation_glb(clips_dir / "point_forward.glb", "PointForward", 1.5, 35, pose_point_forward)
    build_animation_glb(clips_dir / "bow_polite.glb", "BowPolite", 1.6, 37, pose_bow_polite)
    build_animation_glb(clips_dir / "jog_relaxed.glb", "JogRelaxed", 0.92, 33, pose_jog_main)
    build_animation_glb(clips_dir / "jog_enter.glb", "JogEnter", 0.35, 15, pose_jog_enter)
    build_animation_glb(clips_dir / "jog_exit.glb", "JogExit", 0.38, 15, pose_jog_exit)
    build_animation_glb(clips_dir / "jump_hop.glb", "JumpHop", 1.15, 39, pose_jump_hop)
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
                "entry_stance": "any",
                "exit_stance": "any",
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
                "main": {"file": "clips/jog_relaxed.glb", "clip": "JogRelaxed", "duration_seconds": 0.92},
                "enter": {"file": "clips/jog_enter.glb", "clip": "JogEnter", "duration_seconds": 0.35},
                "exit": {"file": "clips/jog_exit.glb", "clip": "JogExit", "duration_seconds": 0.38},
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
                "main": {"file": "clips/jump_hop.glb", "clip": "JumpHop", "duration_seconds": 1.15},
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
    import sys
    assets_root = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (Path(__file__).resolve().parent.parent / "assets")
    generate_additional_characters(assets_root / "builtin-packs" / "starter-humanoid")
    generate_expressive_pack(assets_root / "builtin-packs" / "studio-expressive")
