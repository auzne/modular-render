# Native C++ GDExtension Modules (`modular_render_native`)

This directory hosts the optional C++20 GDExtension library (`modular_render_native`) built via **CMake** against Godot 4's official C GDExtension ABI ([`include/gdextension_interface.h`](include/gdextension_interface.h)).

## Modules Included

1. **Deterministic 3D SPH Liquid Solver (`mr_sph_solver.cpp`)**
   - Weakly-Compressible Smoothed Particle Hydrodynamics (WCSPH) solver with a flat O(N) spatial-hash grid, Poly6/Spiky/Viscosity kernels, box domain boundaries, and up to 32 dynamic spherical actor colliders.
   - Supports deterministic forward/backward timeline scrubbing via explicit-time evaluation (`mr_sph_evaluate_at_time`).
   - Always compiled (zero external library dependencies). When the native binary is absent, `SphLiquidSolverClient` in `ModularRender.Core` automatically falls back to an identical deterministic pure-C# solver.

2. **Optional Native `libav` Video Encoder (`mr_libav_encoder.cpp`)**
   - Conditionally compiled when `pkg-config` detects FFmpeg development libraries (`libavcodec`, `libavformat`, `libavutil`, `libswscale`).
   - Encodes raw RGBA8 frames directly in-process (`sws_scale` RGBA → YUV420P → `avcodec_send_frame` → `av_interleaved_write_frame`) for supported software codecs with zero subprocess piping overhead.
   - Automatically falls back to `FfmpegCliVideoEncoder` for audio muxing, GPU hardware codecs (`NVENC`, `VA-API`, `AMF`, `QSV`, `VideoToolbox`), or builds without `libav` dev headers.

3. **Godot 4 GDExtension Registration (`mr_gdextension_entry.cpp`)**
   - Exports `modular_render_native_init` (referenced by `src/ModularRender.App/addons/modular_render_native/modular_render_native.gdextension`) and registers `MrNativeRuntime` in Godot's `ClassDB` alongside the C ABI (`include/mr_native_api.h`) used by `ModularRender.Core.Native.NativeModuleRuntime`.

## Building Locally

```bash
cmake -S src/native -B src/native/build -DCMAKE_BUILD_TYPE=Release
cmake --build src/native/build --config Release --parallel
```

The compiled shared library is written directly to:
- Linux: `src/ModularRender.App/addons/modular_render_native/bin/linux/libmodular_render_native.so`
- Windows: `src/ModularRender.App/addons/modular_render_native/bin/windows/modular_render_native.dll`
- macOS: `src/ModularRender.App/addons/modular_render_native/bin/macos/libmodular_render_native.dylib`

To force disabling `libav` even when FFmpeg headers are installed:
```bash
cmake -S src/native -B src/native/build -DCMAKE_BUILD_TYPE=Release -DMR_ENABLE_LIBAV=OFF
```

## Running Native C++20 Unit Tests

Standalone ABI tests (`tests/mr_native_tests.cpp`) verify SPH bounded grid allocation, time clamping, null/invalid argument handling, and `libav` config validation:

```bash
ctest --test-dir src/native/build --output-on-failure
```
