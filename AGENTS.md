# GitHub Pages Branch & Agent Instructions

## Branch Scope & Isolation
This branch (`github/pages`) exists exclusively for developing and hosting the static GitHub Pages website for `modular-render`.

- **Source of Truth**: The application source code, Godot 4 (.NET) desktop studio, built-in packs, and project documentation live on the `master` branch.
- **Do Not Copy `master` Files Here**: Never copy application source files, binaries, packs, or `memory-bank/` files from `master` into `github/pages`. When updating website copy to reflect project changes, inspect `master` read-only (for example via `git show master:README.md` or `git show master:CHANGELOG.md`).
- **Website Root**: All static site files live under `src/` (`src/index.html`, `src/styles.css`, `src/i18n.js`, `src/locales/*.json`, `src/.nojekyll`).

## Website Design & Technical Rules
1. **Simplicity First**: Keep the site static (plain HTML, CSS, and minimal vanilla JS) with **Bootstrap 5** (CDN with SRI hashes) as the only allowed library. Do not introduce build toolchains, bundlers, icon fonts, or extra JS/CSS frameworks without user confirmation.
2. **No Emojis & No Gradients**: Do not use emojis or gradient colors (`linear-gradient`, `radial-gradient`, `conic-gradient`) anywhere in HTML, CSS, JS, or badges. Always use flat styles (such as `style=flat-square`) for `shields.io` badges.
3. **Single-HTML Lazy-Loaded Localization**:
   - English (`en`) is hardcoded directly in `src/index.html` as the default locale — do not duplicate HTML files per language and do not create an `en.json` file.
   - Translatable elements in `src/index.html` use `data-i18n` (plain text), `data-i18n-html` (inline markup such as `<code>` or `<strong>`), or `data-i18n-attr` (`attr:key` pairs for `alt`, `aria-label`, `content`, etc.).
   - Non-default languages live in `src/locales/<lang>.json` (currently `src/locales/pt-br.json`) and are fetched lazily by `src/i18n.js` only when requested, then cached in memory.
   - Keep every locale JSON file in full key parity with the `data-i18n*` attributes in `src/index.html`.
   - Language selection lives in the footer at the lower end of the page and is persisted in both the URL query parameter (`?lang=...`) and `localStorage` (`modular-render.lang`), with URL query taking precedence over `localStorage` on page load.
4. **Repository & Release Links**: Keep repository links (`https://github.com/danilo-zambon/modular-render`), latest release links (`https://github.com/danilo-zambon/modular-render/releases/latest`), and repository statistics badges accurate and pointing to `master` where branch-specific.

## Commit Conventions
Follow **Conventional Commits** matching the `master` branch history:

```text
<type>(<scope>): <imperative lowercase summary>
```

Common types and scopes on this branch:
- `feat(site): ...` — New website sections, pages, or functional additions.
- `feat(i18n): ...` — New languages or localization additions/updates.
- `fix(site): ...` — Broken links, layout issues, accessibility, or copy fixes.
- `style(site): ...` — CSS or markup formatting/visual adjustments without behavior changes.
- `docs(repo): ...` — Updates to `README.md`, `AGENTS.md`, or `CHANGELOG.md`.
- `chore(repo): ...` — Git config (`.gitattributes`, `.editorconfig`, `.gitignore`) or housekeeping.
- `ci(pages): ...` — GitHub Actions workflow changes for Pages deployment.

Guidelines:
- Make clean, logical, focused commits as work is completed.
- Keep subjects concise and written in the imperative mood (e.g., `add`, `move`, `update`, `fix`).

## Changelog Policy
- Maintain `CHANGELOG.md` using [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html).
- Record notable website and branch changes under `## [Unreleased]` using standard sections (`### Added`, `### Changed`, `### Fixed`, `### Removed`).
- Preserve a single blank line between version headings (`## [X.Y.Z] - YYYY-MM-DD` or `## [Unreleased]`) and the first section heading (`### Added`).

## General Workflow Rules
1. Do not make major architectural, visual, or tooling changes unilaterally; propose options and confirm with the user first.
2. Respect `.gitattributes` and `.editorconfig` (UTF-8, LF line endings, 2-space indentation for web/Markdown files).
3. In GitHub Actions workflows, prefer official `actions/*` or verified-creator actions; if using an action from a non-verified creator, ask the user for confirmation first.

## Model Selection Guidance (Advise-Only, Token-Conscious)
Follow the same policy as `master`: default to **`Gemini 4 Neon (High)`** for all normal work on this branch (HTML/CSS/JS updates, localization, documentation, workflows, and fixes), and do not escalate model tiers unless a singular, narrowly-scoped high-complexity task genuinely requires it.
