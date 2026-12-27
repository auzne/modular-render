# Lookbooks, Lighting, Color Grading & Custom Shaders

Shape the look of any scene in real time — from crisp anime cel-shading and clay blocking to dramatic noir studio PBR, custom HDRI skies, film LUTs, and your own `.gdshader` effects.

---

## 1. Lookbook Studio Presets

Open the **Lookbook** dropdown in the top bar (or use the Command Palette / **`FlipRenderTier`** shortcut) to switch rendering mood, 3-point studio lighting, sky dome, floor finish, toon outlines, and tonemapping in a single click:

| Preset | Tier | Description |
| :--- | :--- | :--- |
| **Soft Studio PBR** | Real-Time PBR | Balanced 3-point studio lighting with neutral cyclorama floor, soft shadows, and AO. |
| **Golden Hour Rim** | Real-Time PBR | Low-angle warm sunset key, violet fill, strong rim light, and long shadows. |
| **High-Contrast Noir** | Real-Time PBR | Dramatic desaturated silver key & rim lighting against a deep dark stage. |
| **Anime Cel + Ink Outlines** | Stylized | Stepped cel shading with crisp ink outlines and bright anime sky (no shadows/AO — very fast). |
| **Clay Mannequin** | Stylized | Fast matte terracotta sculpt clay ideal for silhouette checks and motion blocking on modest GPUs. |

> **Tip:** Lookbook/style switching is **locked while playback is running** to prevent visual stalls mid-frame. Pause playback (`Space`) before changing presets.

---

## 2. Placeable Custom Lights & Light Cues

Add custom studio lights on top of (or alongside) your Lookbook via **Right-Click Viewport → Add Light** or the Timeline:

- **Point** — Omnidirectional practical lamps and glows.
- **Spot** — Focused cones with configurable angle and attenuation.
- **Area** — Softbox panels with configurable width and height.

Each light supports:
- 3D placement and rotation with **`G` / `R`** gizmos (toggle gizmos via **View → Show 3D Light Gizmos**).
- **Timed Light Cues** (`SceneLightCue`) to smoothly animate `enabled`, `color`, `energy`, `cast_shadows`, `range`, or `spot_angle_degrees` over any `transition_seconds` window.
- **Audio-Reactive Modulation**: Bind light intensity deterministically to any audio track or timeline beat markers using **`RmsEnvelope`**, **`PeakAmplitude`**, or **`BeatPulse`** (with per-track audio source selection, sensitivity, smoothing, and min/max clamping).
- Automatic sync across Godot real-time renders, 3D scene sidecars (`*.mrscene.json`), and headless **Blender Cycles**.

---

## 3. Custom HDRI Skyboxes (`.hdr` / `.exr`)

Replace the Lookbook's procedural sky dome with any equirectangular **`.hdr`** or **`.exr`** environment map in **Timeline Properties** (Environment / Post-FX section). HDRI skyboxes are bundled inside `.mrender` archives for portability and carried through to Blender Cycles renders.

---

## 4. Color Grading LUTs (`.cube`)

Grade your entire scene nondestructively using **6 built-in film LUT presets** or any standard Adobe / DaVinci Resolve **`.cube` 1D or 3D LUT** (`2`–`256` size):

| Built-In LUT Preset | Look |
| :--- | :--- |
| **Teal & Orange** | Classic blockbuster warm-skin / cool-shadow split |
| **Kodak Warm Film** | Warm analog film stock tonal curve |
| **Fuji Cool Anime** | Crisp cool-tinted stylized look |
| **Bleach Bypass** | Gritty high-contrast desaturated finish |
| **Vintage Sepia** | Nostalgic warm monochrome toning |
| **Cyberpunk Neon** | High-energy magenta/cyan stylized grade |
| **Custom `.cube` File** | Load any external 1D/3D `.cube` file (automatically embedded on save) |

Blend intensity smoothly from `0%` to `100%` using the LUT Intensity slider or Post-FX keyframes.

---

## 5. Environment Post-FX Curves

Keyframe environment grading smoothly across shots in **Timeline Properties → Post-FX** using sparse **Post-FX Keyframes**:

- **Exposure** *(supports deterministic Audio-Reactive binding)*
- **Bloom** (`Intensity` & `Threshold`, *supports deterministic Audio-Reactive binding*)
- **Vignette** (`Intensity` & `Softness`)
- **Depth of Field** (`Enabled`, `Blur Amount`, `Focus Distance`)
- **LUT Intensity**

Omitted channels automatically hold or interpolate smoothly from neighboring keyframes (with `SmoothStep` interpolation by default). Camera shots and the Camera Track also support deterministic **Audio-Reactive FOV Pulse** bindings using the same `AudioReactiveBindingEditor`.

---

## 6. Custom Shaders (`.gdshader`)

Attach custom Godot 4 **`.gdshader`** files to characters, props, scenery, or the full-screen Environment post-processing stack.

### Supported Pass Modes
- **Material Override** — Replaces the target mesh material (e.g., holograms, animated water).
- **Next-Pass Overlay** — Layers an extra effect on top of the existing material (e.g., outlines, Fresnel rim glow).
- **Post-Process Screen** — Full-screen `canvas_item` shader applied to the entire viewport render (Environment target).

### Built-In Shader Templates

| Template | Target / Mode | What It Does |
| :--- | :--- | :--- |
| **Fresnel Rim Glow** | Object / Next-Pass | Additive glowing rim light with optional pulse speed. |
| **Custom Ink Outline** | Object / Next-Pass | Inverted-hull outline with configurable color and width. |
| **Hologram Scanlines** | Object / Material Override | Translucent Fresnel hologram with scrolling world-space scanlines. |
| **Animated Water / Liquid** | Object / Material Override | Deterministic vertex-wave liquid surface. |
| **Cinematic Vignette & Grade** | Environment / Post-Process | Screen-space saturation, contrast, tint, and vignette. |
| **Chromatic Aberration & Grain** | Environment / Post-Process | Subtle RGB fringe and deterministic film grain. |
| **Stylized Posterize / Scanlines** | Environment / Post-Process | Retro CRT scanlines and color quantization. |

### Auto-Generated Inspector, Deterministic Time & Audio-Reactive Uniforms
- `GdShaderUniformParser` reads your `.gdshader` `uniform` declarations (including `source_color` and `hint_range` annotations) and builds live inspector controls automatically.
- Declare `uniform float u_time = 0.0;` in any custom shader and Modular Render automatically drives it from the exact timeline timestamp `t` so animations scrub and export deterministically.
- **Audio-Reactive Shader Globals & Per-Uniform Bindings**: Declare optional `uniform float u_audio_rms = 0.0;`, `uniform float u_audio_peak = 0.0;`, or `uniform float u_audio_beat = 0.0;` to receive deterministic audio levels automatically, or attach a per-uniform **`AudioReactiveBinding`** (`RmsEnvelope` / `PeakAmplitude` / `BeatPulse`, with source audio track selection) directly inside the **Custom Shader Inspector**.

---

## Related Guides

- [Exporting, CLI Rendering & Packaging](export-and-packaging.md) — Overriding Lookbooks in CLI `--render`, rendering with Blender Cycles, and bundling custom shaders/HDRIs in `.mrender`.
- [Timeline & Scene Authoring](timeline-and-scene-authoring.md) — Directing camera DOF and reusing lighting setups via Scene Prefabs.
