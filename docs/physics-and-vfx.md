# Physics, Deformation, Liquids & VFX

Every simulation system in Modular Render is **deterministic**: physics poses, particle positions, waves, and deformations evaluate purely from explicit timeline time `t` using fixed timesteps and seeded randomness. That means scrubbing backward/forward, interactive viewport previews, video exports, 3D scene exports, and offline **Blender Cycles** renders always match frame for frame.

---

## Deterministic Evaluation Pipeline

For every character on the timeline, layers and solvers run in a strict, reproducible order:

```mermaid
flowchart TD
    A["1. Compiled Animation Layers + clip_overrides"] --> B["2. Prop Steering, Contact IK & Multi-Character Sync"]
    B --> C["3. Live Foot-Locking IK Pass (Pass 1.5)"]
    C --> D["4. Audio Lip-Sync, Expressions & Eye Look-At"]
    D --> E["5. Character State Cues (Mesh Visibility / Physics Toggles)"]
    E --> F["6. Baked Bone Physics Cache (Contact Physics / XPBD Ragdoll)"]
    F --> G["7. Verlet SpringBone (Hair / Cloth / MMD Rigid Bodies)"]
    G --> H["8. Soft-Tissue Oscillator (+ Boneless Fallback)"]
```

---

## Live Foot-Locking IK Pass

Prevent retargeted feet from sliding or sinking through the studio floor using the deterministic **`FootLockingSolver`** pass (configured per character in **Timeline Properties → Character → Foot-Locking / Ground Contact**):

- **Controls**: `Enabled`, `Ground Height`, and `Lift Threshold` (persisted per `CharacterTrack` inside `.mrender`).
- **Stance Pinning & Smooth Release**: Detects grounded stance phases, pins horizontal foot drift, preserves planted foot world orientation, auto-detects rest ankle-to-sole offsets, applies forward knee-pole hinting, and clamps swing-phase floor penetration.
- **Pipeline Parity**: Automatically bypasses during active Ragdoll spans and feeds downstream Soft-Tissue and SpringBone passes — matching identically across 3D viewport scrubbing, video/image renders, and 3D/Cycles exports.

---

## 1. SpringBone Hair & Cloth

- Uses a fixed-timestep deterministic **Verlet** solver (`SpringBoneSolver`) cached in `BakedBonePoseCache`.
- Automatically picks up **VRM 0.x/1.0 SpringBone** chains and **MMD `.pmx`/`.pmd`** secondary-motion rigid bodies.
- Can be toggled on or off mid-scene with **Character State Cues** on the Timeline.

---

## 2. XPBD Articulated Ragdoll

Turn a character over to simulated ragdoll physics for any time window using **Ragdoll Spans** on the character track:

- **Timed or Held**: Set `duration_seconds` with a smooth **`blend_out_seconds`** recovery back to animation, or enable **`hold_until_end`** to stay limp through the end of the scene.
- **Velocity Inheritance**: Inherits the character's animated bone velocities at the exact start frame (scalable with `inherit_velocity_scale`).
- **Active-Ragdoll Muscle Stiffness**: `0.0` = completely limp; `0.1–1.0` = semi-active ragdoll resisting collapse toward the underlying animated pose.
- **Knockback Impulses**: Apply an instantaneous world-space impulse vector (`impulse_velocity`) to `Full Body`, `Torso`, `Head`, or `Hips` at the start of the span.
- **Collisions & Tuning**: Collides against the studio floor, props, and scenery with configurable gravity scale, damping, friction, bounciness, and `simulation_fps` (default `60`).

---

## 3. Character-to-Character Contact Physics

Enable coupled multi-character collisions so characters can bump shoulders, shove, strike, recoil, or knock each other down automatically:

| Reaction Mode | Behavior |
| :--- | :--- |
| **`ThreeTier`** *(default)* | Soft bump avoidance at low speeds, localized active-ragdoll recoil on medium hits, and full XPBD knockdown above the impulse threshold. |
| **`ActiveRecoilOnly`** | Bump avoidance and localized recoil with smooth recovery — never collapses into full knockdown. |
| **`FullRagdollOnImpact`** | Immediately triggers full XPBD ragdoll on any contact above the recoil speed threshold. |
| **`KinematicOnly`** | Immovable striker: drives forces into other characters while staying strictly on its own animation. |

Contacts resolve per anatomical region (`FullBody`, `Head`, `Torso`, `Hips`, `Left/Right Arm`, `Left/Right Leg`).

---

## 4. Soft-Tissue / Flesh Physics

Simulate subtle secondary squash-and-stretch dynamics deterministically via `SoftTissueSolver`:

- **Anatomical Regions**: `Breasts`, `Glutes`, `Belly`, `Thighs`, and `Custom`.
- **1-Click Presets**: `Natural`, `Firm`, `Soft`, `Stylized`, and `Subtle`.
- **Automatic Boneless Fallback**: For meshes without dedicated jiggle bones, **`Fallback Mode`** (`Off`, `Auto`, or `Force`) automatically drives matching blendshapes or a deterministic vertex-displacement shader.

---

## 5. Deformable Props & Furniture

Plush furniture props from the **Community Marketplace** (**Couch**, **Bed**, and **Cushion**) — and custom props with deformation enabled — respond physically to character contact and weight:

- **Presets**: `Plush Couch`, `Soft Mattress`, `Memory Foam Cushion`, `Firm Upholstery`, or `Custom`.
- **Realization Modes**:
  - `Auto` — Drives matching contact-zone BlendShapes if present, otherwise applies the deterministic vertex-displacement `.gdshader`.
  - `VertexDisplacementShader` — Always uses vertex displacement.
  - `BlendShapesOnly` — Drives morph targets only without altering materials.
  - `Both` — Drives both BlendShapes and vertex displacement.
- **Explicit Contact Zones**: Define local-space centers, radii, max depths, and optional BlendShape names per prop.
- **Export Parity**: Baked into glTF morph clusters, OpenUSD `points.timeSamples`, FBX, and Blender Cycles renders.

---

## 6. Liquid Surfaces, 3D SPH Liquid Volumes & Baked Liquid Caches

Modular Render supports three complementary liquid workflows:

### Procedural Liquid Surfaces (`LiquidSurface`)
Fast, shader-driven water and magma surfaces evaluated purely from explicit time `t` and live character positions (zero drift on scrub):
- **Presets**: `Clear Pool`, `Ocean Waves`, `Calm Pond`, `Stylized Anime Water`, `Lava / Magma`, or `Custom`.

### Deterministic 3D SPH Liquid Volumes (`SphLiquidVolume` — Native C++ GDExtension)
Interactive 3D fluid droplet simulations solved with Weakly-Compressible Smoothed Particle Hydrodynamics (WCSPH) inside a configurable bounding volume, accelerated by the compiled C++20 GDExtension (`modular_render_native`) with an automatic deterministic C# fallback:
- **Presets**: `Dam Break Splash`, `Interactive Pool`, `Fountain Stream`, `Molten Magma`, or `Custom`.
- **Controls**: Emitter mode (`Dam Break Block`, `Basin Pool`, `Continuous Fountain`), particle count (`32–4096`), domain size, viscosity, gravity, droplet radius, fluid/foam colors, and **Character Collision Splashing** so actors physically splash through the volume.
- **Scrubbing**: Evaluates deterministically from explicit timeline time `t` and seed so forward/backward scrubbing stays identical.

### Imported Baked Liquid Caches (`LiquidCache`)
Import pre-simulated fluid meshes from Blender Mantaflow, Houdini, or similar tools via **File → Import Baked Liquid Cache (.glb Sequence / .abc)...**:
- **Formats**: `.glb` frame sequence, animated `.glb`, or **Alembic (`.abc`)**.
- **Playback Loop Modes**: `Clamp`, `Loop`, `Ping-Pong`, or `Hide Outside Range`.
- **Material Overrides**: `Keep Source Material`, `Clear Water`, `Ocean Water`, `Stylized Water`, or `Molten Lava` (applied consistently in Godot and Blender Cycles).

---

## 7. Deterministic Particle / VFX Emitters

Add lightweight, scrub-exact atmospheric and action particles via **Right-Click Viewport → Add VFX Emitter** (or the Timeline):

- **Presets**: `Rain`, `Snow`, `Dust Motes`, `Sparks`, `Fog / Smoke Cards`, or `Custom`.
- **Emitter Spawn Shapes**: `Box Volume`, `Sphere Volume`, or `Cone Burst`.
- **Particle Render Profiles**: `Soft Circle`, `Velocity Streak`, or `Smoke Puff`.
- **Controls**: Particle count (`1–2000`), deterministic `Seed`, start/end times, `Loop`, `Prewarm`, emitter size, lifetime & randomness, base velocity, velocity spread, and gravity.

Because every particle's state is solved analytically from `t` and `Seed`, you can scrub straight to any frame of a rainstorm or spark burst without waiting for simulation warmup.

---

## Related Guides

- [Timeline & Scene Authoring](timeline-and-scene-authoring.md) — Placing props, anchors, state cues, and VFX on the timeline.
- [Characters, Rigging & Mocap](characters-rigging-and-mocap.md) — How VRM and MMD rigs import their secondary-motion chains.
- [Exporting, CLI Rendering & Packaging](export-and-packaging.md) — How baked physics and caches export to `glTF`, `OpenUSD`, `FBX`, and Blender Cycles.
