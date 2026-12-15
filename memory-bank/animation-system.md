# Modular Animation System Specification

## Overview
Animations are authored as self-contained modular units combining animation clips and transition metadata. In the Node Graph, users chain these modular animations together without scripting; the engine automatically resolves smooth transitions, neutral-point switches, and crossfades.

## Core Data Model

| Field | Type | Description |
| :--- | :--- | :--- |
| `pack_id` | `string?` | Owning pack identifier (e.g., `builtin`, `parkour_pack`). |
| `group_id` | `string` | Logical **shared global group** identifier (e.g., `locomotion`, `chair_sit`). Animations sharing the same `group_id` — even across different packs — can switch directly via `neutral_points` without `enter`/`exit` transitions (with a UI warning if stances mismatch; creators wanting isolated groups can namespace `group_id`, e.g. `parkour.vault`). |
| `animation_id` | `string` | Unique identifier within the group (e.g., `walk_normal`, `run_fast`). |
| `display_name` | `string?` | Optional human-readable label for UI nodes (defaults to `animation_id`). |
| `inherits_from` | `string?` | Optional base animation reference (`<group_id>:<animation_id>` in the same pack or `<pack_id>/<group_id>:<animation_id>` across packs). Omitted fields inherit from the resolved base; `parameters` merge by name and `tags` merge additively. |
| `id` | `string` | Pack-qualified unique ID: `<pack_id>/<group_id>:<animation_id>` (falls back to `LocalId` `<group_id>:<animation_id>` when `pack_id` is absent). |
| `main` | `ClipRef?` | Core animation clip (`file`, `clip`, and optional cached `duration_seconds` with runtime `IClipMetadataProvider` fallback). Required on standalone animations; optional when `inherits_from` is set. |
| `loop` | `bool` | Whether `main` loops (`true` for walk/idle) or plays once (`false` for jump/open-door). |
| `motion_mode` | `enum` | `root_motion` (animation drives character displacement/rotation) or `in_place` (character follows a user-defined path/transform). |
| `root_velocity_mps` | `float?` | Optional forward root velocity hint (meters/second at `1.0x` speed) for deterministic root-motion preview or synthesized displacement when clips are authored in-place. |
| `neutral_points` | `float[]` | One or more normalized timestamps in `[0.0, 1.0]` within `main` representing optimal phase points for fast intra-group switching (e.g., `[0.0, 0.5]` for left/right foot passing). Users can override the active neutral point per node in the scene graph. |
| `default_blend_seconds` | `float` | Optional short crossfade window (e.g., `0.15s`) to smooth minor pose differences during transitions. Overridable per link/node. |
| `parent_groups` | `string[]` | Explicit list of `group_id`s that this animation can transition from. |
| `entry_stance` | `string?` | Optional base stance/posture tag expected when entering this animation (e.g., `standing`, `sitting`, `laying`, or `any` for posture-preserving partial-body animations), strictly enforced across cross-group bridges. |
| `exit_stance` | `string?` | Optional base stance/posture tag left after `exit` finishes (defaults to `entry_stance` if omitted; `any` preserves the incoming concrete stance). |
| `compatible_body_types` | `string[]` | Optional advisory list of compatible character body types / races (e.g., `["humanoid"]`, `["bird"]`, `["dog"]`). Empty means any; mismatches emit non-blocking suggestions only. |
| `enter` | `ClipRef?` | Optional transition clip played when entering from a parent animation's exited/neutral state (`enter` -> `main`). If empty, transitions directly to `main` at its `neutral_point` (using crossfade blend). |
| `exit` | `ClipRef?` | Optional transition clip played when leaving `main` toward a child animation in a different group. If empty and `enter` exists, `enter` is played in reverse. If both are empty, blends out from the nearest `neutral_point`. |
| `parameters` | `AnimationParameterDefinition[]` | Optional creator-defined typed parameter schemas (`float` with min/max/step/default, `bool`, or `enum` with options/default) resolved onto `CompiledSegment` and interpolated across crossfades. |
| `affected_body_parts` | `BodyPartMask` | Optional `[Flags]` body-part mask (`hips_root`, `spine_torso`, `head`, `face_blendshapes`, `left_arm`, `left_hand`, `right_arm`, `right_hand`, `left_leg`, `right_leg`, plus presets `lower_body`, `upper_body`, `arms_and_hands`, `full_body`). Defaults to `full_body` when omitted; automatically left/right mirrored on `CompiledSegment` when `Mirror = true`. |
| `participants` | `SyncParticipantDefinition[]` | Optional multi-character synchronized animation roles (`role`, `clip`, `relative_offset`, `relative_yaw_degrees`, `contact_bone`) used with timeline `MultiCharacterSyncGroup` locks. |
| `clip_overrides` | `AnimationClipOverride[]` | Optional selective body-part clip overrides (`affected_body_parts`, `clip`, `apply_to_transitions`, `loop`, `speed`) layered deterministically on top of the base animation clip (inheriting and stacking across ancestor chains). |
| `tags` | `string[]` | Search/filter tags (also used to constrain Auto-Connector / Random Bridge paths, e.g., `"casual"`, `"dramatic"`). |

### Per-Node Parameters (Scene Flow Graph)
- **Built-in Universal Parameters**: Available on every animation node in a scene — `speed` (playback multiplier), `loop_count` / `duration`, `neutral_point_override`, `blend_seconds`, `mirror` (flip left/right), and `motion_mode_override`.
- **Creator-Defined Custom Parameters (`v0.4.0`)**: Typed parameter declarations (`parameters` array: `float` slider + SpinBox, `bool` toggle, or `enum` choice) stored in `NodeParameters.CustomParameters` as native JSON primitives and auto-generated in `NodeInspectorPanel` without scripting, driving `ArrayMesh` blendshapes and procedural posture modifiers at runtime.

### Multiple Character Timelines / Layers & Audio Lip-Sync (Implemented in Step 3.1)
- **Multiple Character Timelines (`CharacterTimelineLayer`)**: A single `CharacterTrack` owns an ordered `timelines` list (each backed by its own `SceneFlowGraph`) to composite body-part layers simultaneously (e.g., upper-body `wave_hello` on Timeline `0` over `walk_casual` on Timeline `1`). Legacy single-graph projects seamlessly synthesize `Timeline 0` via `EffectiveTimelines`.
  - **Priority rule (ascending index)**: **Timeline `0` = highest priority** (`0` overrides `1`, `1` overrides `2`, etc.). Newly added timelines append below the lowest-priority timeline and can be reordered/swapped, muted, or removed with full `CommandHistory` Undo/Redo.
  - **Conflict detection**: `TimelineCompiler` checks overlapping active windows across non-muted timelines for intersecting `affected_body_parts` masks and emits `BODY_PART_CONFLICT` warnings in the Diagnostics dock while letting the higher-priority timeline win contested bones during playback and export. Root motion follows the highest-priority active layer including `HipsRoot`.
  - **Audio-Driven Auto Lip-Sync**: `AudioTrackClip` supports `lip_sync_mode` (`auto` | `audio_envelope` | `rhubarb_json` | `off`), `lip_sync_data_path` (Rhubarb JSON `mouthCues`), and `lip_sync_gain`, evaluated deterministically via `RhubarbLipSyncParser` and pure-C# `WavLipSyncAnalyzer` onto VRM/ARKit/Oculus mouth blendshapes (with `Jaw`/`Head` fallback).

### Prop Anchors, Contact IK & Multi-Character Sync (Implemented in Step 3.2)
- **Prop Interaction Anchors (`SceneProp` / `PropAnchor` / `PropSteeringSolver`)**: Spatial `PropAnchor` markers (`local_position`, `local_yaw_degrees`, optional `seat_height_meters`) linked via `NodeParameters.PropAnchorTarget` so `PropSteeringSolver` deterministically steers preceding contiguous `RootMotion` locomotion spans and aligns yaw before stance transitions (`Walk to Chair & Sit`), emitting seated `HipsHeight` Contact IK targets.
- **Height / Contact IK (`ContactIkSolver`)**: Pure-C# zero-iteration seated pelvis height adjustment + analytical 3D 2-bone limb IK (`LeftHand`, `RightHand`, `LeftFoot`, `RightFoot`) applied deterministically in `CompiledTrackPlayer`.
- **Multi-Character Synchronized Animations (`participants` & `MultiCharacterSyncGroup`)**: Animations can declare named `participants` (`role`, `clip`, `relative_offset`, `relative_yaw_degrees`, `contact_bone`), paired with timeline-level `MultiCharacterSyncGroup` locks driving smooth follower spatial alignment and two-pass live midpoint Hand Contact IK across differing character heights.

### Pose Continuity, Body Types & Deterministic Character Physics (Implemented in Steps 3.3–3.5)
- **Automated Pose Continuity Scoring (`PoseContinuityEvaluator` / `GltfPoseContinuityProvider`)**: Evaluates canonical bone angular deltas and normalized hip-height deltas at neutral points and `enter`/`exit` boundaries (scoped by shared `BodyPartMask`) to surface `Smooth` / `Minor Pop` / `Hard Cut` quality badges in the Compatibility Map, Asset Browser, Pack Creator, and Diagnostics (`POSE_CONTINUITY_HARD_CUT`).
- **Advisory Body-Type Suggestions (`body_types` / `compatible_body_types`)**: Freeform user-defined character tags paired with optional animation compatibility tags emit non-blocking `BODY_TYPE_SUGGESTION` Info diagnostics and soft Asset Browser hints.
- **Timed Part Visibility, SpringBone Secondary Motion & XPBD Ragdoll (`CharacterTrack`)**:
  - `hidden_mesh_parts` & `state_cues` (`CharacterStateCue`) deterministically toggle costume/mesh part visibility and master/per-group/per-chain SpringBone physics at any timestamp.
  - `secondary_motion` (`SecondaryMotionSettings`) drives deterministic Verlet `SpringBoneSolver` hair/cloth simulation baked into `BakedBonePoseCache`.
  - `ragdoll_spans` (`CharacterRagdollSpan`) drives deterministic XPBD articulated humanoid `RagdollSolver` spans with inherited bone velocities, directional impulses, muscle tone, floor/prop/scenery collisions, optional smooth recovery blend-out, and SpringBone hair/cloth layered automatically on top.

### Animation Inheritance & Selective Body-Part Clip Overrides (Implemented in Step 5.1)
- **Base Inheritance (`inherits_from` & `AnimationInheritanceResolver`)**: A modular animation may declare `inherits_from` pointing to another animation in the same pack (`<group_id>:<animation_id>`) or another loaded pack (`<pack_id>/<group_id>:<animation_id>`), supporting multi-level chains up to depth `16` with strict cycle detection (`INHERITANCE_CYCLE`), depth guards (`INHERITANCE_DEPTH_EXCEEDED`), and missing-base diagnostics (`MISSING_INHERITANCE_BASE`).
- **Selective Override Semantics**: Omitted fields (`main`, `enter`, `exit`, `loop`, `motion_mode`, `root_velocity_mps`, `affected_body_parts`, `neutral_points`, `default_blend_seconds`, `parent_groups`, `entry_stance`, `exit_stance`, `compatible_body_types`, `participants`) inherit cleanly from the resolved base animation and stay omitted when re-serialized; `parameters` merge by `name` (child overrides same-named or appends new), `tags` merge additively, and inherited `AnimationClipRef`s retain their owning `SourcePackId` for cross-pack asset resolution and `.mrender` bundling.
- **Selective Body-Part Clip Overrides (`clip_overrides`)**: Derived (or standalone) animations may attach ordered `AnimationClipOverride` entries targeting specific `BodyPartMask` regions (with `loop`, `speed`, and `apply_to_transitions`), compiled into mirrored `CompiledClipOverride`s on `CompiledSegment` and composited deterministically with zero per-frame allocations in `CompiledTrackPlayer`. Built-in `builtin_starter/locomotion:hand_hold_walk` inherits directly from `locomotion:walk_casual`.

## Compatibility Graph & Smart Auto-Connector

1. **Animation Compatibility Graph**:
   - Built automatically in `ModularRender.Core` from all loaded packs' `group_id`, `parent_groups`, and `entry_stance` / `exit_stance` metadata.
   - Distinct from a character's **Scene Flow Graph**; viewable interactively in the UI to inspect connections, debug custom packs, and spawn animations directly into a scene.
2. **Incompatible Node Auto-Connector (Shortest-Path & Random Bridge)**:
   - When connecting two animations that are not directly compatible (e.g., `walk` -> `sit`), `ModularRender.Core` queries the Compatibility Graph to bridge them automatically (e.g., `walk` -> `stop` -> `rotate` -> `sit`).
   - Supports **Shortest-Path** mode and a **Random Bridge** mode (defaulting to a smart live bridge with a deterministic `seed`, **Reroll** button, tag constraints, a user-configurable **`max_hops` node parameter** defaulting to `3`, and optional *"reroll on live loop"* for preview while remaining deterministic during timeline scrubbing and video export).
   - **Cycle Prevention**: Auto-connector searches strictly over **simple paths** (no revisiting the same group/animation within a single bridge) bounded by `max_hops`.
   - **Transition-Only / Bridge Animations**: One-shot animations with `loop: false`, `enter: null`, `exit: null`, and `entry_stance != exit_stance` (e.g., `stand_to_sit`) act as first-class bridges in the Compatibility Graph.
   - **State vs. Spatial Separation**: The Compatibility Graph solves stance/group state routing; spatial alignment/facing (such as rotating toward a chair or prop) is handled separately so graph pathfinding stays geometry-independent.
   - Any live smart bridge can optionally be **Expanded into Nodes** to bake the generated intermediate animations into explicit editable nodes in the Scene Flow Graph.

## Portable Bundle Format (`.mranim` / `.mrpack`)
- Unified ZIP-based container format: a single-animation `.mranim` bundle uses the exact same internal manifest layout as a multi-animation `.mrpack` (`manifest.json` + `.glb` clip files + optional preview thumbnail), simplifying local import/export and future community marketplace sharing.

## Transition Resolution Rules

When **Node A** transitions to **Node B**:

1. **Same Group (`A.group_id == B.group_id`) — Intra-Group Variant Switch**
   - Wait until `A.main` reaches its next valid `neutral_point` (or the user's overridden neutral point on the node).
   - Crossfade directly into `B.main` starting at `B`'s matching/overridden `neutral_point` over `blend_seconds`.
   - Skip `A.exit` and `B.enter`.

2. **Different Group (`A.group_id != B.group_id`) — Cross-Group Transition**
   - **Compatibility Check**: Valid if `A.group_id` is in `B.parent_groups`, **or** if `A.exit_stance` matches `B.entry_stance` (with warnings/soft override allowed for advanced users).
   - **Exit Phase (Node A)**:
     - Advance `A.main` to its exit/neutral point (or user-overridden cut point).
     - Play `A.exit` if provided; else if `A.enter` is provided, play `A.enter` in reverse; else hold/blend from `A`'s neutral point.
   - **Enter Phase (Node B)**:
     - Play `B.enter` if provided (with short crossfade from `A`'s final pose), then transition seamlessly into `B.main`.
     - If `B.enter` is empty, crossfade directly into `B.main` at `B`'s `neutral_point` (or user override).

## Example JSON Definition
```json
{
  "schema_version": 1,
  "pack_id": "builtin",
  "group_id": "locomotion",
  "animation_id": "walk_casual",
  "display_name": "Casual Walk",
  "id": "builtin/locomotion:walk_casual",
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
