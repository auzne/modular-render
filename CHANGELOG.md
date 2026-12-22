# Changelog

All notable changes to the `modular-render` GitHub Pages website (`github/pages` branch) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this branch adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- **Light & Dark Theme Toggle (`js/theme.js`, `css/styles.css`, `index.html`)**: Added a single-click Light/Dark theme toggle button in the top navigation bar backed by Bootstrap 5.3 `data-bs-theme`, flat CSS custom properties for both themes, zero-flash pre-paint initialization, `prefers-color-scheme` fallback, `localStorage` persistence (`modular-render.theme`), and localized labels/ARIA attributes.
- **Highlights Strip, Rendering Tiers & Documentation Hub (`index.html`, `locales/pt-br.json`)**: Added a concise project highlights strip, a three-tier rendering comparison section (Lightweight / Stylized, Real-Time PBR, Offline Path-Tracing via Blender Cycles), and an 8-card documentation hub linking directly to the `master` `docs/` guides.
- **Static Project Website (`src/index.html`, `src/styles.css`, `src/.nojekyll`)**: Added a minimal Bootstrap 5 static landing page for `modular-render` with flat solid colors (no gradients, no emojis), direct links to the repository and latest release, headless CLI usage example, stack/platform overview, licensing summary, and flat-square `shields.io` repository badges (latest release, stars, forks, total commits, last commit on `master`, CI status, and license).
- **Lazy-Loaded Client-Side Localization (`src/i18n.js`, `src/locales/pt-br.json`)**: Added vanilla JavaScript localization with English hardcoded directly in `src/index.html` as the default (zero translation download unless another language is selected), on-demand loading and in-memory caching for Brazilian Portuguese (`pt-BR`), footer language selector at the lower end of the page, and dual persistence in both the `?lang=` query parameter and `localStorage`.
- **Branch Documentation & Git Configuration (`README.md`, `AGENTS.md`, `CHANGELOG.md`, `.gitattributes`, `.editorconfig`)**: Documented the `github/pages` branch layout, local preview workflow, commit conventions, changelog policy, and cross-platform LF line-ending rules matching the `master` branch.

### Changed
- **Content Sync with `master` v1.6.0 (`index.html`, `locales/pt-br.json`)**: Updated copy, stack table, CLI examples, platforms, and links to reflect the latest `master` releases (Godot 4.8+ / `.NET 11`, `macOS arm64`, `.bvh` mocap & webcam pose capture, liquid surfaces/caches, particle VFX, `.hdr`/`.exr` skyboxes, `.cube` LUTs, `.gdshader` overrides, `glTF`/`OpenUSD`/`FBX` scene export, Blender Cycles bridge, prefabs, batch render queue, Command Palette, right-click viewport creation, multi-object selection & batch editing, directional locomotion, release verification details, and `.memory-bank/roadmap.md` backlog links).
- **Footer Language Selection Box (`index.html`, `js/i18n.js`, `css/styles.css`)**: Replaced the two footer language buttons with a single accessible `<select>` dropdown (`data-lang-select`) while keeping lazy loading, in-memory caching, `?lang=` query precedence, and `localStorage` persistence.
- **Repository Root & Asset Directories (`index.html`, `.nojekyll`, `css/styles.css`, `js/i18n.js`, `locales/pt-br.json`)**: Moved static site files from `src/` to the repository root and organized stylesheets and scripts into `css/` and `js/`.
- **Visual Hierarchy & Styling (`css/styles.css`, `index.html`)**: Refined flat card surfaces, inline monochrome SVG icons, code-tag contrast, table readability, and footer spacing while keeping Bootstrap 5 as the only external library and strictly avoiding gradients and emojis.
