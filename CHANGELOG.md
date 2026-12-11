# Changelog

All notable changes to the `modular-render` GitHub Pages website (`github/pages` branch) will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this branch adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- **Static Project Website (`src/index.html`, `src/styles.css`, `src/.nojekyll`)**: Added a minimal Bootstrap 5 static landing page for `modular-render` with flat solid colors (no gradients, no emojis), direct links to the repository and latest release, headless CLI usage example, stack/platform overview, licensing summary, and flat-square `shields.io` repository badges (latest release, stars, forks, total commits, last commit on `master`, CI status, and license).
- **Lazy-Loaded Client-Side Localization (`src/i18n.js`, `src/locales/pt-br.json`)**: Added vanilla JavaScript localization with English hardcoded directly in `src/index.html` as the default (zero translation download unless another language is selected), on-demand loading and in-memory caching for Brazilian Portuguese (`pt-BR`), footer language selector at the lower end of the page, and dual persistence in both the `?lang=` query parameter and `localStorage`.
- **Branch Documentation & Git Configuration (`README.md`, `AGENTS.md`, `CHANGELOG.md`, `.gitattributes`, `.editorconfig`)**: Documented the `github/pages` branch layout, local preview workflow, commit conventions, changelog policy, and cross-platform LF line-ending rules matching the `master` branch.

### Changed
- **Repository Root & Asset Directories (`index.html`, `.nojekyll`, `css/styles.css`, `js/i18n.js`, `locales/pt-br.json`)**: Moved static site files from `src/` to the repository root and organized stylesheets and scripts into `css/` and `js/`.
