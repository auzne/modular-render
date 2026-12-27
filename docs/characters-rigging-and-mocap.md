# Characters, Rigging & Mocap

Modular Render supports industry-standard 3D character formats alongside anime/VR/MMD ecosystems and motion-capture workflows — all unified on a single **53-bone humanoid standard**.

---

## 1. Supported Formats Overview

| Category | Formats | Notes |
| :--- | :--- | :--- |
| **Characters & Rigs** | `.glb`, `.gltf`, `.fbx`, `.vrm` (0.x & 1.0), `.pmx` (2.0/2.1), `.pmd` (1.0), `.dae` (COLLADA 1.4.1) | Native parsing — no external converters required. |
| **Motions & Poses** | `.glb`, `.gltf`, `.fbx`, `.vmd`, `.vpd`, `.bvh`, `.mrpose.json` | Pure-C# MMD & BVH parsers; live webcam/video pose-to-BVH bridge. |
| **Props & Scenery** | `.glb`, `.gltf`, `.fbx`, `.dae` | Import as interactive props or static scenery environments. |
| **Liquid Caches** | `.glb` frame sequences, animated `.glb`, `.abc` (Alembic) | Baked Mantaflow/Houdini fluid meshes (see [Physics & VFX](physics-and-vfx.md)). |
| **Color & Shaders** | `.cube` (1D/3D LUTs), `.hdr` / `.exr` (skyboxes), `.gdshader` | Parsed natively with auto-generated inspector controls. |
| **Audio** | `.wav`, plus Rhubarb lip-sync JSON | Visual PCM waveforms, beat detection, and auto lip-sync. |
| **Projects & Bundles** | `.mrender`, `.mrpack`, `.mranim`, `.mrprefab.json`, `.mrbatch.json` | Portable ZIP and JSON studio formats. |

---

## 2. Humanoid Rig Standard

Imported characters are mapped to Godot's **`SkeletonProfileHumanoid`** (**53 canonical bones**, including full **30-bone finger and toe articulation**), enabling animations from any pack to retarget cleanly onto any compatible character.

- **glTF 2.0 (`.glb` / `.gltf`)**: Standard PBR textures, morph targets, and embedded animation clips.
- **Autodesk FBX (`.fbx`)**: Native import via Godot's `FbxDocument` / `ufbx`.
- **VRM 0.x & 1.0 (`.vrm`)**: Automatically parses VRM metadata, **facial expressions**, **MToon** toon shading, and **SpringBone** hair/cloth chains.
- **MMD (`.pmx` 2.0/2.1 & `.pmd` 1.0)**: Native pure-C# binary parser supporting **Shift-JIS** encoding, sibling textures (automatically bundled into `.mrender` archives), **D-bones**, **morph targets**, and **rigid-body SpringBone physics** mapped directly into Modular Render's deterministic physics engine.
- **COLLADA 1.4.1 (`.dae`)**: Native pure-C# XML parser supporting rigged `<skin>` skeletons, `<morph>` facial/body blendshapes, automatic `Z_UP`/`X_UP` → `Y_UP` + unit conversion, external textures (automatically bundled into `.mrender` archives), and static props/scenery.

---

## 3. Importing Assets

### Single Asset Import
Use the **File** menu (or right-click directly in the 3D Viewport to place at cursor):
- **File → Import Character Model (.glb / .gltf / .vrm / .fbx / .pmx / .pmd / .dae)...**
- **File → Import Custom Prop (.glb / .gltf / .fbx / .dae)...**
- **File → Import Scenery (.glb / .gltf / .fbx / .dae)...**
- **File → Import Motion / Pose (.bvh / .vmd / .vpd / .fbx / .glb)...**
- **File → Import Baked Liquid Cache (.glb Sequence / .abc)...**

### Drag-and-Drop
Drag supported files directly onto the studio window (including `.mrpack`, `.mranim`, and `.mrender` archives).

### Recursive Folder Import
Use **File → Import Folder (All Compatible Assets)...** to recursively scan a folder tree (skipping system folders like `.git` and `__MACOSX`) and bulk-import all compatible packs, characters, props, MMD poses/motions, and BVH mocap files at once, with a summary dialog showing every discovered item.

---

## 4. Visual Bone Remapper & Rig Inspection

If a custom character uses non-standard bone names (or an unfamiliar rig convention), open the **Visual Bone Remapper** from the Character Import dialog or the character's rig inspection tools:

- Inspect discovered bones alongside the 53 canonical humanoid slots.
- Auto-analysis (`BoneRemapperAnalyzer`) suggests likely matches automatically.
- Override any bone mapping interactively; overrides are saved **per character** so retargeted animations work consistently across all projects.

### Per-Character Foot-Locking / Ground Contact
Enable **Foot-Locking / Ground Contact** in **Timeline Properties → Character** (`Enabled`, `Ground Height`, `Lift Threshold`) to run the deterministic live **Foot-Locking IK** pass on retargeted motions, preventing foot sliding and floor penetration across viewport playback, renders, and 3D/Cycles exports (see [Physics, Deformation, Liquids & VFX](physics-and-vfx.md#live-foot-locking-ik-pass)).

---

## 5. Clip Trimmer & Loop Slicer

When importing motion clips (`.glb`, `.fbx`, `.vmd`, `.bvh`), use the **Clip Trimmer & Loop Slicer** controls inside the **Motion Import** workflow:

- Set **`trim_start_seconds`** and **`trim_end_seconds`** to isolate a clean action from a longer mocap take.
- Analyze clip motion automatically (`ClipAnalysisSolver`) to identify ideal loop boundaries and neutral points for modular transitions.

---

## 6. BVH Motion Capture (`.bvh`)

Modular Render includes a pure-C# **BioVision Hierarchy (`.bvh`)** parser and writer supporting major mocap libraries out of the box:
- **CMU** Graphics Lab Motion Capture Database
- **Bandai Namco** Research Motion Dataset
- **SFU** Motion Capture Database
- **Mixamo** exports
- **Blender** BVH exports

Imported `.bvh` files can be added straight to your user motion library, trimmed, or packaged into reusable `.mrpack`/`.mranim` packs.

---

## 7. Webcam & Video Pose Capture (Mocap to `.bvh`)

Turn a live webcam feed, an existing video file, or a saved **`.mrpose.json`** pose recording into a portable **`.bvh`** clip via **File → Webcam / Video Pose Capture (Mocap to BVH)...**.

### Input Modes
1. **Live Webcam** — Records 3D body poses directly from your camera (configurable camera index and max duration).
2. **Video File** — Extracts 3D pose sequences from an existing video clip.
3. **Pose JSON File (`.mrpose.json`)** — Converts previously captured pose data directly in pure C# (no Python required).

### Optional Setup (for Live Webcam & Video Modes)
Live webcam and video extraction use an optional Python helper powered by OpenCV and MediaPipe:

```bash
pip install opencv-python mediapipe
```

The dialog automatically probes your Python interpreter (`python3` / `python` / `py`, or a custom path in **Settings**) and reports whether `cv2` and `mediapipe` are ready.

Captured 3D joints are smoothed deterministically using a **One-Euro filter** (`OneEuroFilter3`) before being written out as a standard `.bvh` clip ready for retargeting onto any character.

---

## Related Guides

- [Modular Animations & Scene Flow Graph](modular-animations.md) — Turning imported motions into smart modular animations and `.mrpack`/`.mranim` bundles.
- [Physics, Deformation, Liquids & VFX](physics-and-vfx.md) — Tuning SpringBones, ragdoll, and soft-tissue physics on imported VRM/MMD/glTF rigs.
- [Troubleshooting & FAQ](troubleshooting-and-faq.md) — Help with Python/MediaPipe detection or custom rig issues.
