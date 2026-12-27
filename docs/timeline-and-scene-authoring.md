# Timeline & Scene Authoring

While the **Scene Flow Graph** describes *what* a character does and how clips flow together, the **Timeline Sequencer** coordinates your whole scene over time: character layers, cameras, lights, props, scenery, VFX, expressions, path splines, Post-FX curves, and audio.

---

## 1. Timeline Sequencer Basics

The Timeline evaluates every track deterministically from an explicit timestamp `t` — scrubbing backward and forward produces the exact same frame every time.

- **Play / Pause**: `Space`
- **Horizontal Zoom**: `Ctrl/Cmd + Scroll` (anchored to the mouse cursor)
- **Horizontal Scroll**: `Shift + Scroll` (flip default wheel behavior via **Settings → Invert Timeline Scroll**)
- **Rename / Delete Selected Item**: `F2` / `Delete`
- **Beat & Timeline Markers**:
  - **`M`** — Add a marker at the playhead
  - **`[`** / **`]`** — Jump to the previous / next marker
  - Toggle **Snap-to-Marker** in the Timeline to align shots, cues, and actions cleanly to beats or script marks.

---

## 2. 3D Viewport Editing & Multi-Selection

### Orbit & Camera Navigation
- Drag to orbit / pan around the scene; press **`F`** to reset the orbit view.
- Press **`C`** to toggle between **Free-Orbit Camera** (authoring) and **Timeline Camera / Director Assist** (final framing preview).
- Adjust **Orbit Sensitivity** and **Invert Y** in **Settings**.

### Blender-Style Viewport Transforms (`G` / `R` / `S`)
Select any character, prop, scenery, or light and transform it directly in 3D:
- **`G`** — Grab / Move
- **`R`** — Rotate (press **`R` again** for free trackball rotation)
- **`S`** — Scale
- Press **`X`**, **`Y`**, or **`Z`** while transforming to lock to an axis.

### Right-Click Create at Cursor
Right-click anywhere in the 3D Viewport to open the **Create at Cursor** menu, anchored to the ground reticle under your mouse:
- **Add Character** (installed Community Marketplace packs, user library, or *Import Character Here...*)
- **Add Prop** (`Liquid Surface`, `3D SPH Liquid Volume`, `Liquid Cache`, installed Community Marketplace / user library props, or *Import Prop Here...*)
- **Add VFX Emitter** (Rain, Snow, Dust Motes, Sparks, Fog/Smoke Cards)
- **Add Light** (Point, Spot, Area)
- **Import Scenery Here...**

### Multi-Object Selection & Batch Editing
- Hold **`Shift`** or **`Ctrl/Cmd`** and click multiple objects in the **3D Viewport** or **Timeline headers** (or use Command Palette select-all commands).
- All selected items share pooled 3D selection highlights and can be moved, rotated, or scaled together with **`G` / `R` / `S`**.
- The **Timeline Properties** dock automatically switches to the **Batch Edit Inspector**, allowing atomic Undo/Redo edits for scale, position offsets, alignment, rotation, visibility, and deletion across all selected objects.

---

## 3. Camera Track & Director Assist

Add camera shots on the **Camera Track** using either manual keyframes or built-in **Director Assist** smart presets that automatically frame a character's `Head`, `Chest`, or `Hips` with smooth intra-shot damping:

| Preset | Best For |
| :--- | :--- |
| **Establishing Wide** | Scene intros and spatial context |
| **Medium Tracking** | Walk cycles, conversations, and general action |
| **Over-the-Shoulder** | Dialogue two-shots (pairs well with Left/Right Third framing) |
| **Close-Up Portrait** | Facial expressions, lip-sync, and telephoto DOF shots |
| **Hero Orbit** | Showcases and dramatic reveals (configurable orbit speed) |
| **Dolly Path** | Curved 3D crane/dolly movement along a **Motion Path Spline** |
| **Manual Keyframes** | Full custom camera placement, FOV, roll, and cuts |

Each shot supports **Rule-of-Thirds** framing (`Center`, `LeftThird`, `RightThird`), **FOV override** (with optional **Audio-Reactive FOV Pulse** on individual shots or the camera track), **Smoothing**, and **Depth of Field** (`Focus Distance` / blur).

### Smart Storyboard Auto-Director
Run **Command Palette (`Ctrl/Cmd + Shift + P`) → Auto-Direct Cameras** (or the `auto_direct_cameras` MCP tool) to automatically generate a deterministic multi-shot camera storyboard from character animation boundaries, dialogue/lip-sync audio clips, and timeline beat markers — fully undoable (`Ctrl/Cmd + Z`) and editable afterward.

---

## 4. 3D Path Splines (Characters, Props & Camera Dolly)

Guide characters (using `in_place` clips or path overrides), props, or `DollyPath` cameras smoothly through 3D space:

- **Curve Types**: `Catmull-Rom`, `Cubic Bezier` (with per-waypoint incoming/outgoing tangents and bank/roll), or `Linear`.
- **Arc-Length Easing**: `Ease In Out`, `Linear`, `Ease In`, `Ease Out`, and `Smoother Step`.
- **Loop Modes**: `Hold End`, `Loop`, or `Ping-Pong`.
- **Camera Dolly Look-At Modes**: `Target Actor`, `Path Tangent`, or `Fixed Point`.
- Toggle gizmo visibility anytime with **View → Show 3D Path Splines** (or via Command Palette).

---

## 5. Character State Cues

Add timestamped **Character State Cues** directly on a character track to change state mid-scene deterministically:
- Toggle individual **mesh / costume part visibility** (e.g., show/hide a jacket, hat, or weapon).
- Toggle **secondary-motion (SpringBone) physics chains** on or off at specific timestamps.
- Unspecified fields inherit cleanly from the baseline track or earlier cues.

---

## 6. Props, Sceneries & Contact IK

### Simulation, Community & Custom Props
- **Simulation Effects**: `Liquid Surface`, `3D SPH Liquid Volume`, `Liquid Cache`, and `Particle Emitter` are built directly into the studio.
- **Studio Furniture & Plush Props**: Official CC0 furniture props (`Chair`, `Stool`, `Table`, `Door`, `Couch`, `Bed`, `Cushion` — with plush deformation presets on couches, beds, and cushions) are available via the **Community Marketplace** (`auzne/modular-render-community`), while legacy parametric furniture props inside existing `.mrender` projects and `.mrprefab.json` files continue to load and render seamlessly.
- **Custom Meshes**: Import any `.glb`, `.gltf`, `.fbx`, or `.dae` (COLLADA 1.4.1) prop or full scenery environment via **File → Import Custom Prop...** / **Import Scenery...**.

### Prop Anchors, Contact IK & Foot-Locking
Props expose spatial **Interaction Anchors** (position, facing yaw, and contact/seat height). Target a prop anchor from a Scene Flow Graph node to enable:
- **Approach Steering** (`PropSteeringSolver`) — e.g., walk cleanly to a chair's front anchor and align yaw before sitting.
- **Contact IK** (`ContactIkSolver`) — adjusts seated hip height and runs analytical 2-bone limb IK so hands and feet meet props naturally across different character heights.
- **Live Foot-Locking IK** (`FootLockingSolver`) — enable per character in **Timeline Properties → Character → Foot-Locking / Ground Contact** (`Enabled`, `Ground Height`, `Lift Threshold`) to pin planted feet and clamp swing floor penetration across viewport playback, renders, and 3D/Cycles exports (see [Physics, Deformation, Liquids & VFX](physics-and-vfx.md#live-foot-locking-ik-pass)).

---

## 7. Audio Tracks, Waveforms & Auto Lip-Sync

Add audio tracks assigned to mixing bus roles: **`Dialogue`**, **`Music`**, **`SFX`**, or **`Ambience`**.

- **PCM Waveforms & Beat Detection**: Audio clips render visual waveforms directly on the Timeline and support automatic onset/beat detection for snapping cuts and cues to music.
- **Audio-Reactive Scene Modulation**: Drive studio lights, Post-FX Bloom/Glow & Exposure, Camera Shot/Track FOV pulse, and custom `.gdshader` uniforms deterministically from your audio tracks and beat markers using `RmsEnvelope`, `PeakAmplitude`, or `BeatPulse` modes (see [Lookbooks, Lighting & Shaders](lighting-lookbooks-and-shaders.md)).
- **Audio-Driven Lip-Sync**:
  - **Built-in WAV Lip-Sync Analyzer** — Generates mouth viseme curves straight from `.wav` dialogue audio (no external tools required).
  - **Rhubarb Lip-Sync Import** — Supports importing external Rhubarb phoneme timing JSON data.
  - Works seamlessly across CC0 starter characters, VRM, glTF, COLLADA, ARKit, and MMD morph targets.

---

## 8. Facial Expressions, Auto-Blink & Eye Look-At

Configure per-character facial acting in **Timeline Properties → Expressions** with timeline cues:

- **8 Cross-Rig Expression Presets**: `Neutral`, `Happy`, `Angry`, `Sad`, `Surprised`, `Relaxed`, `Wink Left`, `Wink Right` — mapped automatically across built-in CC0 rigs, glTF 2.0, VRM 0.x/1.0, ARKit/ReadyPlayerMe, and MMD PMX/PMD morph targets.
- **Deterministic Auto-Blink**: Configurable interval, duration, jitter, and random seed (so blinking is identical during scrubbing and rendering).
- **Eye Look-At & Head Follow**: Aim gaze at **`Camera`**, another **`Character`**, a **`Prop`**, a **`World Point`**, or **`None`**, with adjustable head-follow weight.

---

## 9. Reusable Scene Prefabs & Shot Presets

Speed up scene setup with **Asset Browser → Prefabs**: install the 13 curated official CC0 prefabs from the **Community Marketplace** (`auzne/modular-render-community`) or save your own reusable `.mrprefab.json` templates via **File → Save Scene Prefab / Preset...**.

| Category | Official Community CC0 Prefabs |
| :--- | :--- |
| **Scene Layouts** *(Lookbook + Lights + Props + Camera)* | *Three-Point Portrait Studio*, *Cozy Lounge Interview*, *Dramatic Noir Spotlight*, *Anime Cel Reflection Stage*, *Soft Bedroom Relaxation Set* |
| **Shot Presets** *(Camera framing / dolly)* | *Hero Orbit Showcase*, *Cinematic Portrait Close-Up*, *Sweeping Crane Dolly*, *Over-the-Shoulder Dialogue* |
| **Character Pose Presets** *(Animation + Expression + Gaze)* | *Friendly Greeting Wave*, *Relaxed Seated Conversation*, *Deep Thought / Ponder*, *Celebration Cheer* |

---

## Related Guides

- [Lookbooks, Lighting, Color & Shaders](lighting-lookbooks-and-shaders.md) — Placeable lights, light cues, HDRIs, LUTs, and Post-FX curves.
- [Physics, Deformation, Liquids & VFX](physics-and-vfx.md) — SpringBones, ragdoll spans, contact physics, soft tissue, liquids, and particles.
- [Exporting, CLI Rendering & Packaging](export-and-packaging.md) — Rendering your timeline to video, image sequences, 3D scenes, or Cycles.
