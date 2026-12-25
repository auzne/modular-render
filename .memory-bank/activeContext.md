# Active Context

## Current Stage
**Phase 8 Active (`v1.14.0` + `[Unreleased]`)**:
- **`[Unreleased]`**:
  - **Live Foot-Locking IK Pass**: Hooked `FootLockingSolver` + `CharacterTrack.FootLocking` into `PhysicsBakeCoordinator`, `CharacterStageController` (Pass 1.5), and `CompiledTrackPlayer` (`ApplyFootLockIkTargets` with foot world-orientation preservation, auto rest ankle-to-sole offset, swing floor clamping, and ragdoll bypass).
  - **Audio-Reactive Post-FX & Shader Uniforms**: Extended `AudioReactiveBinding` across Post-FX Bloom/Glow, Exposure, Camera Shot/Track FOV pulse, per-uniform `.gdshader` bindings (`ShaderUniformAudioModulator`), and automatic `u_audio_rms`/`u_audio_peak`/`u_audio_beat` globals with reusable `AudioReactiveBindingEditor` UI and `en`/`pt-BR` localization; verified with `dotnet build --warnaserror` (`0` warnings/errors), `dotnet test` (`344/344`), and Godot 4.8 headless smoke test.
- For all released versions (`v0.1.0`–`v1.14.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Next Phase 8 roadmap item: **Golden-Frame CI Visual Regression Test** (wire `ImageRegressionComparer` into the Linux `godot-headless-smoke` job to render a tiny synthetic scene `320×180` and fail on visual/shader drift).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.Mcp`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
