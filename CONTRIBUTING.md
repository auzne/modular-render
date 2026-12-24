# Contributing to Modular Render

Thank you for contributing to Modular Render! Please review [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) before opening an issue or pull request.

## Where to Contribute

- **Application Code, Engine & Docs (`auzne/modular-render`)**: Submit bug fixes, features, translations, and documentation here via Pull Request.
- **Community Assets (`auzne/modular-render-community`)**: Submit optional packs, characters, props, animations, scenes, prefabs, shaders, LUTs, themes, skyboxes, and audio to [`auzne/modular-render-community`](https://github.com/auzne/modular-render-community) following its [CONTRIBUTING.md](https://github.com/auzne/modular-render-community/blob/master/CONTRIBUTING.md) and [COMMUNITY_GUIDELINES.md](https://github.com/auzne/modular-render-community/blob/master/COMMUNITY_GUIDELINES.md).

## Content & Legal Requirements

- Content that violates human rights is strictly disallowed.
- Copyrighted or unauthorized third-party code/assets are strictly forbidden.
- Any NSFW community assets must be submitted to `modular-render-community` and explicitly marked with `"nsfw": true`.

## Development & Verification

1. Build the solution:
   ```bash
   dotnet build ModularRender.sln
   ```
2. Run the full unit test suite (including `en.json` ↔ `pt-BR.json` localization parity checks):
   ```bash
   dotnet test ModularRender.sln
   ```
3. Unit tests must not depend on local-only or gitignored files (e.g. `assets/local/`).
4. Keep `CHANGELOG.md` updated under `[Unreleased]` for notable changes.
