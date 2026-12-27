# Modular Animation System Specification

## Overview
Animations are self-contained modular units combining clip references and transition metadata. Users chain them visually in a character's vertical **Scene Flow Graph**; `ModularRender.Core` resolves transitions, neutral-point switches, bridges, crossfades, and multi-layer compositing deterministically.

## Core Data Model (`ModularAnimation`)

| Field | Type | Description |
| :--- | :--- | :--- |
| `pack_id` | `string?` | Owning pack identifier (e.g., `builtin_starter`, `parkour_pack`). |
| `group_id` | `string` | Shared global group ID (e.g., `locomotion`, `chair_sit`). Same-group clips switch via `neutral_points` even across packs (emitting a warning on stance mismatch; namespace as `pack.group` to isolate). |
| `animation_id` | `string` | Unique identifier within the group (e.g., `walk_casual`). |
| `display_name` | `string?` | Human-readable UI label (defaults to `animation_id`). |
| `inherits_from` | `string?` | Optional base reference (`<group>:<anim>` intra-pack or `<pack>/<group>:<anim>` cross-pack, max depth `16` with cycle/depth guards). Omitted fields inherit; `parameters` merge by name; `tags` union additively. |
| `id` | `string` | Pack-qualified ID `<pack_id>/<group_id>:<animation_id>` (or `<group_id>:<animation_id>` when `pack_id` is absent). |
| `main` | `ClipRef?` | Core clip (`file`, `clip`, optional `duration_seconds` with `IClipMetadataProvider` fallback, optional `trim_start_seconds` / `trim_end_seconds`). Required unless `inherits_from` is set. |
| `enter` / `exit` | `ClipRef?` | Optional transition clips. If `exit` is omitted and `enter` exists, `enter` plays in reverse; if both are omitted, blends from nearest `neutral_point`. |
| `loop` | `bool` | Loops `main` (`true`) or plays once (`false`). |
| `motion_mode` | `enum` | `root_motion` (clip drives displacement/yaw) or `in_place` (follows user transform / `MotionPathSpline`). |
| `root_velocity_mps` | `float?` | Optional forward root velocity hint (m/s at `1.0x`) for synthesized/preview displacement. |
| `neutral_points` | `float[]` | Normalized timestamps in `[0.0, 1.0]` within `main` for intra-group switching (overridable per node). |
| `default_blend_seconds` | `float` | Default crossfade duration (overridable per link/node). |
| `parent_groups` | `string[]` | `group_id`s allowed to transition into this animation. |
| `entry_stance` / `exit_stance` | `string?` | Posture tags (`standing`, `sitting`, `laying`, or posture-preserving `any`) enforced across cross-group bridges (`exit_stance` defaults to `entry_stance`). |
| `compatible_body_types` | `string[]` | Advisory body-type tags (e.g., `["humanoid"]`); mismatches emit non-blocking `BODY_TYPE_SUGGESTION` info diagnostics. |
| `parameters` | `AnimationParameterDefinition[]` | Typed creator-defined parameters (`float`, `bool`, `enum`) stored in `NodeParameters.CustomParameters`, auto-rendered in `NodeInspectorPanel`, and interpolated across crossfades. |
| `affected_body_parts` | `BodyPartMask` | `[Flags]` region mask (`hips_root`, `spine_torso`, `head`, `face_blendshapes`, `left_arm`, `left_hand`, `right_arm`, `right_hand`, `left_leg`, `right_leg`, plus `lower_body`/`upper_body`/`arms_and_hands`/`full_body` presets). Defaults to `full_body`; mirrors L↔R when `Mirror = true`. |
| `clip_overrides` | `AnimationClipOverride[]` | Selective body-part clip overlays (`affected_body_parts`, `clip`, `apply_to_transitions`, `loop`, `speed`) stacked deterministically on top of `main` and inherited across ancestor chains. |
| `participants` | `SyncParticipantDefinition[]` | Multi-character synchronized roles (`role`, `clip`, `relative_offset`, `relative_yaw_degrees`, `contact_bone`) paired with `MultiCharacterSyncGroup`. |
| `tags` | `string[]` | Search/filter tags and Auto-Connector / Random Bridge constraints. |

## Scene Authoring & Compositing Rules
- **Per-Node Universal Parameters**: `speed`, `loop_count`/`duration`, `neutral_point_override`, `blend_seconds`, `mirror`, `motion_mode_override`, `prop_anchor_target`, plus creator-defined `CustomParameters`.
- **Multi-Layer Character Timelines (`CharacterTimelineLayer`)**: Ascending priority (**Timeline `0` = highest priority**). Overlapping non-muted layers with intersecting `affected_body_parts` emit `BODY_PART_CONFLICT` warnings while the higher-priority layer wins contested bones; root motion follows the highest-priority active layer containing `HipsRoot`.
- **Layering Stack (Deterministic Order)**: Base compiled layers + `clip_overrides` → `PropSteeringSolver` & `ContactIkSolver` (seated hips + analytical 2-bone limb IK) / `MultiCharacterSyncGroup` midpoint IK → Live `FootLockingSolver` IK (Pass 1.5, bypassed during active Ragdoll) → Audio lip-sync (`WavLipSyncAnalyzer` / `RhubarbLipSyncParser`) + `FacialExpressionEvaluator` / `EyeLookAtSolver` → `CharacterStateCue` visibility/physics toggles → `BakedBonePoseCache` (coupled Contact Physics / XPBD Ragdoll → Verlet SpringBone hair/cloth → Soft-Tissue oscillator).
- **Pose Continuity Scoring**: `PoseContinuityEvaluator` scores canonical bone-angle and hip-height deltas at boundaries (`Smooth` / `Minor Pop` / `Hard Cut` + `POSE_CONTINUITY_HARD_CUT`).

## Compatibility Graph & Auto-Connector
- **Compatibility Graph**: Built automatically from all loaded packs' `group_id`, `parent_groups`, and `entry_stance`/`exit_stance` (distinct from a character's Scene Flow Graph).
- **Auto-Connector**: Bridges incompatible links via **Shortest-Path** or **Seeded Random Bridge** (simple paths only, bounded by `max_hops` defaulting to `3`, optional tag filters, deterministic seed for scrubbing/export, and **Expand into Nodes**). One-shot clips with `entry_stance != exit_stance` (e.g., `stand_to_sit`) act as first-class bridges. State routing stays separate from spatial orientation/prop steering.

## Transition Resolution Rules (Node A → Node B)
1. **Same Group (`A.group_id == B.group_id`)**: Advance `A.main` to its next valid/overridden `neutral_point`, skip `A.exit`/`B.enter`, and crossfade directly into `B.main` at `B`'s neutral point over `blend_seconds`.
2. **Different Group (`A.group_id != B.group_id`)**:
   - Valid when `A.group_id ∈ B.parent_groups` or `A.exit_stance == B.entry_stance` (soft overrides allowed with warning).
   - **Exit A**: Advance `A.main` to exit/neutral point → play `A.exit` (else reverse `A.enter`, else blend from neutral point).
   - **Enter B**: Play `B.enter` (crossfaded from A's end) → `B.main`; if `B.enter` is omitted, crossfade directly into `B.main` at its neutral point.

## Portable Bundle Format (`.mranim` / `.mrpack`)
Unified ZIP container (`manifest.json` + clip files `.glb`/`.gltf`/`.fbx`/`.vmd`/`.vpd`/`.bvh` + optional preview thumbnail); `.mranim` is a single-animation `.mrpack`.

## Example JSON Definition
```json
{
  "schema_version": 1,
  "pack_id": "builtin_starter",
  "group_id": "locomotion",
  "animation_id": "walk_casual",
  "display_name": "Casual Walk",
  "id": "builtin_starter/locomotion:walk_casual",
  "loop": true,
  "motion_mode": "root_motion",
  "main": { "file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2 },
  "enter": { "file": "clips/walk_start.glb", "clip": "WalkStart", "duration_seconds": 0.4 },
  "exit": { "file": "clips/walk_stop.glb", "clip": "WalkStop", "duration_seconds": 0.45 },
  "neutral_points": [0.0, 0.5],
  "default_blend_seconds": 0.15,
  "parent_groups": ["idle", "turn"],
  "entry_stance": "standing",
  "exit_stance": "standing",
  "tags": ["casual", "everyday"]
}
```
