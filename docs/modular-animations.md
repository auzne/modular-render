# Modular Animations & Scene Flow Graph

Modular Render's animation workflow replaces tedious manual blending curves with self-contained **modular animations**. You link actions vertically in a **Scene Flow Graph**, and the compiler automatically handles transition clips, neutral-point switching, stance bridges, crossfades, and multi-layer blending.

> Looking for the low-level JSON schema? See [`.memory-bank/animation-system.md`](../.memory-bank/animation-system.md).

---

## 1. Anatomy of a Modular Animation

Each modular animation bundles one or more clip references with lightweight transition metadata:

| Concept | What It Does |
| :--- | :--- |
| **`group_id`** | Global family name (e.g., `idle`, `locomotion`, `chair_sit`, `emote`). Clips in the same group switch directly at neutral points — even across different packs. |
| **`main` clip** | The core looping or one-shot motion (with optional `trim_start_seconds` / `trim_end_seconds`). |
| **`enter` / `exit` clips** | Optional lead-in and lead-out clips (e.g., `walk_start` / `walk_stop`). If `exit` is missing and `enter` exists, `enter` automatically plays in reverse! |
| **`neutral_points`** | Normalized timestamps (`0.0`–`1.0`) in `main` where the character passes through a clean pose for seamless intra-group switching (e.g., `[0.0, 0.5]` for walk cycles). |
| **`entry_stance` / `exit_stance`** | Posture tags (`standing`, `sitting`, `laying`, or posture-preserving `any`) validated when crossing between groups. |
| **`parent_groups`** | Which groups are explicitly allowed to transition into this animation. |
| **`motion_mode`** | `root_motion` (clip drives forward travel/yaw) or `in_place` (follows the character's transform or a 3D Path Spline). |
| **`affected_body_parts`** | Region mask (`hips_root`, `spine_torso`, `head`, `face_blendshapes`, arms, hands, legs) for multi-layer blending and automatic L↔R mirroring. |
| **`tags` & `compatible_body_types`** | Search/filter tags, Auto-Connector constraints, and advisory body-type hints (e.g., `humanoid`). |

---

## 2. How Transitions Resolve Automatically

When you connect **Node A → Node B** in the Scene Flow Graph:

1. **Same Group (`A.group_id == B.group_id`)**
   - Plays `A.main` to its next valid **neutral point**, skips `A.exit` and `B.enter`, and crossfades directly into `B.main` at `B`'s neutral point over `blend_seconds`.
   - *Example:* `walk_casual → run_energetic` switches smoothly mid-stride without stopping.
2. **Different Group (`A.group_id != B.group_id`)**
   - Checks compatibility: `A.group_id` is in `B.parent_groups`, **or** `A.exit_stance == B.entry_stance`.
   - Advances `A.main` to its exit/neutral point → plays `A.exit` (or reversed `A.enter`, or blends from the neutral point).
   - Plays `B.enter` (if present) → crossfades into `B.main`.

If two nodes have incompatible stances (for example, `standing → sitting`), the **Diagnostics** panel warns you and the **Auto-Connector** can bridge them automatically.

---

## 3. Working in the Scene Flow Graph

Each character timeline layer owns a vertical top-to-bottom **Scene Flow Graph**:

- **Add nodes** from **Asset Browser → Anims** or via the graph context menu.
- **Select, organize & reuse** with snap-to-grid (configurable in Settings), **`Ctrl/Cmd + C / X / V / D / A`** (Copy, Cut, Paste, Duplicate, Select All), and full Undo/Redo (`Ctrl/Cmd + Z` / `Y`).
- **Universal Node Parameters** (in **Node & Transition Inspector**):
  - `Speed`, `Loop Count` or `Duration`
  - `Neutral Point` override & `Blend Seconds`
  - `Mirror` (flips left/right bones and `affected_body_parts` mask)
  - `Motion Mode` override (`root_motion` vs. `in_place`)
  - `Prop Anchor Target` (e.g., walk to a chair anchor and sit)
  - Creator-defined **Custom Parameters** (`float`, `bool`, `enum`), interpolated across crossfades
- **Transition Ghosts (`O`)**: Displays amber/cyan onion-skin silhouettes around transition boundaries directly in the 3D Viewport. Ghosts are automatically hidden during renders and exports.
- **Pose Continuity Scoring**: Evaluates canonical bone-angle and hip-height deltas at every transition (`Smooth`, `Minor Pop`, or `Hard Cut` with a `POSE_CONTINUITY_HARD_CUT` diagnostic).

---

## 4. Compatibility Map & Auto-Connector

Open the **Compatibility Map** (`Map`) panel to inspect the global relationship graph built automatically from all loaded packs (separate from an individual character's Scene Flow Graph):

- **Shortest-Path Bridge**: Automatically finds the shortest valid chain of bridge clips between two incompatible nodes (one-shot clips like `stand_to_sit` where `entry_stance != exit_stance` act as first-class bridges).
- **Seeded Random Bridge**: Generates varied, reproducible transition chains using simple paths bounded by `max_hops` (default `3`), optional tag filters, and a deterministic seed — so scrubbing and final renders always match.
- **Expand into Nodes**: Converts an auto-connected bridge into explicit editable nodes right inside your Scene Flow Graph.

---

## 5. Directional Locomotion (Slopes, Stairs & Vertical Travel)

Any `root_motion` locomotion clip (walk, jog, run) can move a character along a custom travel direction without authoring separate slope clips. In the **Node & Transition Inspector**, configure **Travel Direction**:

- **Forward** (default level travel)
- **Up Slope** / **Down Slope** (defaults to `±30°`, customizable pitch)
- **Straight Up** / **Straight Down** (`±90°` vertical ascent/descent)
- **Backward** (`180°` reversed heading with optional pitch)
- **Custom Slope** (arbitrary elevation pitch `[-90°, +90°]` and heading yaw offset `[-180°, +180°]`)
- Optional **Body Slope Tilt** to align the character's pitch along the incline.

This works deterministically across viewport preview, `PropSteeringSolver`, exported 3D scenes, and Blender Cycles renders.

---

## 6. Multi-Layer Character Timelines & Body-Part Masking

A single character can stack multiple **Timeline Layers** (for example, a walking base layer plus an upper-body wave or facial nod overlay):

- **Priority order**: Ascending index — **Timeline `0` is the highest priority** and overrides lower layers on contested bones.
- **Conflict detection**: When two overlapping, non-muted layers affect the same `affected_body_parts`, Modular Render emits a `BODY_PART_CONFLICT` warning while deterministically keeping the higher-priority layer.
- **Root motion**: Follows the highest-priority active layer that includes `HipsRoot`.
- **Hold behavior**: Base layers hold their boundary pose outside their window by default; overlay layers contribute only while active (customizable per layer).

---

## 7. Animation Inheritance & Multi-Character Sync

- **Animation Inheritance (`inherits_from`)**: A new animation can extend an existing one in the same pack (`<group>:<anim>`) or another pack (`<pack>/<group>:<anim>`). It inherits omitted fields, merges `parameters` by name, unions `tags`, and can layer selective body-part **`clip_overrides`** on top of `main` (up to depth `16` with cycle protection).
- **Multi-Character Sync (`participants`)**: Synchronized clips (like the built-in **Hand-Hold Walk**) define multiple participant roles with relative offsets, yaw angles, and contact bones. Paired with a `MultiCharacterSyncGroup` on the timeline, characters stay aligned with midpoint IK contact resolution.

---

## 8. Official Community CC0 Packs

Modular Render ships strictly as the application without bundled content archives. Official public-domain (**CC0 1.0**) starter packs are available one click away in the **Community Marketplace** ([`auzne/modular-render-community`](https://github.com/auzne/modular-render-community)):

### Starter Humanoid Pack (`builtin_starter`)
- **4 sculpted humanoid characters**: *Studio Mannequin*, *Stylized Hero*, *Compact Companion*, and *Studio Bot* (all with facial/lip-sync morphs and 53-bone humanoid rigs).
- **8 modular animations**: `Stand (Relaxed)`, `Walk (Casual)`, `Run (Energetic)`, `Stand to Sit`, `Sit to Stand`, `Sit (Idle)`, `Wave Hello` (upper-body/head masked), and `Hand-Hold Walk (2-Actor Sync)`.

### Studio Expressive & Action Pack (`builtin_expressive`)
- **8 modular animations**: `Cheer & Celebrate`, `Nod & Agree` (`any` stance), `Point & Direct`, `Polite Bow`, `Relaxed Jog`, `Standing Hop`, `Seated Talk & Gesture`, and `Thoughtful Pose`.

Installed packs appear in **Asset Browser → Packs**, where you can toggle individual packs **Enabled / Disabled** non-destructively for your workspace without uninstalling them.

---

## 9. Creating & Sharing Packs (`.mrpack` / `.mranim`)

Both packs and single shareable animations use the same portable ZIP archive format:

- **`.mrpack`**: Full pack containing `manifest.json`, animation clip files (`.glb`, `.gltf`, `.fbx`, `.vmd`, `.vpd`, `.bvh`), optional characters, and thumbnails.
- **`.mranim`**: Single modular animation bundle (same manifest structure, flattened for standalone sharing).

Use the **Packs** menu in the top bar:
- **Pack Creator & Validator...** — Build, validate, and export custom `.mrpack` / `.mranim` bundles with a guided UI.
- **Import Pack / Animation...** — Install a pack (or simply **drag and drop** `.mrpack`/`.mranim` onto the studio window).
- **Export Selected Animation (.mranim)...** / **Export Active Pack (.mrpack)...** — Package your work for sharing or reuse across projects.

### Minimal Pack Manifest Example

```json
{
  "schema_version": 1,
  "pack_id": "my_custom_pack",
  "name": "My Custom Pack",
  "version": "1.0.0",
  "license": "CC0-1.0",
  "animations": [
    {
      "schema_version": 1,
      "group_id": "locomotion",
      "animation_id": "walk_casual",
      "display_name": "Casual Walk",
      "loop": true,
      "motion_mode": "root_motion",
      "main": { "file": "clips/walk_casual.glb", "clip": "WalkCasual", "duration_seconds": 1.2 },
      "enter": { "file": "clips/walk_start.glb", "clip": "WalkStart", "duration_seconds": 0.45 },
      "exit": { "file": "clips/walk_stop.glb", "clip": "WalkStop", "duration_seconds": 0.45 },
      "neutral_points": [0.0, 0.5],
      "default_blend_seconds": 0.15,
      "parent_groups": ["idle"],
      "entry_stance": "standing",
      "exit_stance": "standing",
      "tags": ["casual", "locomotion"]
    }
  ]
}
```

---

## Related Guides

- [Timeline & Scene Authoring](timeline-and-scene-authoring.md) — Directing cameras, props, splines, audio, and expressions alongside your animation graph.
- [Characters, Rigging & Mocap](characters-rigging-and-mocap.md) — Importing custom clips, trimming loops, remapping bones, and capturing webcam mocap.
- [Physics, Deformation, Liquids & VFX](physics-and-vfx.md) — Secondary motion and physics layers evaluated after your compiled animation.
