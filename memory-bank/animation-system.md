# Modular Animation System Specification

## Overview
Animations are authored as self-contained modular units combining animation clips and transition metadata. In the Node Graph, users chain these modular animations together without scripting; the engine automatically resolves smooth transitions, neutral-point switches, and crossfades.

## Core Data Model

| Field | Type | Description |
| :--- | :--- | :--- |
| `group_id` | `string` | Logical group identifier (e.g., `locomotion`, `chair_sit`). Animations in the same group can switch directly between each other without playing `enter`/`exit` transitions (ideal for variants like `walk` <-> `run`). |
| `animation_id` | `string` | Unique identifier within the group (e.g., `walk_normal`, `run_fast`). |
| `id` | `string` | Composite unique ID: `<group_id>:<animation_id>` (or `<pack_id>/<group_id>:<animation_id>` once external/community packs are supported). |
| `main` | `ClipRef` | Core animation clip (e.g., walk cycle). |
| `loop` | `bool` | Whether `main` loops (`true` for walk/idle) or plays once (`false` for jump/open-door). |
| `motion_mode` | `enum` | `root_motion` (animation drives character displacement/rotation) or `in_place` (character follows a user-defined path/transform). |
| `neutral_points` | `float[]` | One or more normalized timestamps in `[0.0, 1.0]` within `main` representing optimal phase points for fast intra-group switching (e.g., `[0.0, 0.5]` for left/right foot passing). Users can override the active neutral point per node in the scene graph. |
| `default_blend_seconds` | `float` | Optional short crossfade window (e.g., `0.15s`) to smooth minor pose differences during transitions. Overridable per link/node. |
| `parent_groups` | `string[]` | Explicit list of `group_id`s that this animation can transition from. |
| `entry_stance` | `string?` | Optional base stance tag expected when entering this animation (e.g., `standing`, `sitting`, `prone`), enabling cross-pack compatibility even when explicit `group_id`s are unknown. |
| `exit_stance` | `string?` | Optional base stance tag left after `exit` finishes (defaults to `entry_stance` if omitted). |
| `enter` | `ClipRef?` | Optional transition clip played when entering from a parent animation's exited/neutral state (`enter` -> `main`). If empty, transitions directly to `main` at its `neutral_point` (using crossfade blend). |
| `exit` | `ClipRef?` | Optional transition clip played when leaving `main` toward a child animation in a different group. If empty and `enter` exists, `enter` is played in reverse. If both are empty, blends out from the nearest `neutral_point`. |

### Future Extension Fields (Phase 2+)
- `layer_mask`: Body mask (`full_body`, `upper_body`, `head_face`, `left_arm`, `right_arm`) for layered animations (e.g., waving or talking while walking).
- `tags`: Search/filter tags for the asset browser and future community marketplace.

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
  "group_id": "locomotion",
  "animation_id": "walk_casual",
  "id": "locomotion:walk_casual",
  "loop": true,
  "motion_mode": "root_motion",
  "main": { "file": "clips/walk_casual.glb", "clip": "WalkCasual" },
  "enter": { "file": "clips/walk_start.glb", "clip": "WalkStart" },
  "exit": { "file": "clips/walk_stop.glb", "clip": "WalkStop" },
  "neutral_points": [0.0, 0.5],
  "default_blend_seconds": 0.15,
  "parent_groups": ["idle", "turn"],
  "entry_stance": "standing",
  "exit_stance": "standing"
}
```
