# modular-render (GitHub Pages)

Static website source for **[modular-render](https://github.com/auzne/modular-render)**, maintained on the `github/pages` branch.

The application source code, Godot 4.8+ (.NET 11) desktop studio, C++20 GDExtension, MCP server, and documentation live on the [`master`](https://github.com/auzne/modular-render/tree/master) branch (while optional CC0 starter packs, prefabs, props, and scenes live in [`auzne/modular-render-community`](https://github.com/auzne/modular-render-community)). Do not copy application source files or assets from `master` into this branch.

## Links
- **Repository**: https://github.com/auzne/modular-render
- **Community Marketplace (`modular-render-community`)**: https://github.com/auzne/modular-render-community
- **Latest Release**: https://github.com/auzne/modular-render/releases/latest
- **All Releases**: https://github.com/auzne/modular-render/releases
- **Documentation (Wiki)**: https://github.com/auzne/modular-render/wiki
- **Application Changelog (`master`)**: https://github.com/auzne/modular-render/blob/master/CHANGELOG.md
- **Website Changelog (`github/pages`)**: [CHANGELOG.md](CHANGELOG.md)

## Repository Layout
- `index.html` — Single HTML page with hardcoded English (`en`) as the default locale.
- `js/theme.js` — Single-click Light/Dark theme switcher (uses Bootstrap 5 `data-bs-theme`, respects `prefers-color-scheme`, persists in `localStorage`).
- `js/i18n.js` — Lightweight vanilla JS localization loader (lazy-loads non-default languages, persists selection in both `?lang=` query parameter and `localStorage`).
- `locales/pt-br.json` — Brazilian Portuguese (`pt-BR`) translation catalog loaded only when selected.
- `css/styles.css` — Shared flat stylesheet with light and dark CSS custom properties layered on top of Bootstrap 5.
- `.nojekyll` — Disables Jekyll processing when deploying the repository root to GitHub Pages.
- `CHANGELOG.md` — Website changelog following Keep a Changelog 1.1.0.
- `AGENTS.md` — Branch rules, design constraints, commit conventions, and maintenance instructions.
- `.gitattributes` / `.editorconfig` — Cross-platform LF line-ending and formatting rules.
- `LICENSE` — GNU General Public License v3.0 (GPL-3.0).

## Design & Technical Notes
- **Static & Lightweight**: Plain HTML, CSS, and vanilla JavaScript using Bootstrap 5 (via jsDelivr CDN with SRI hashes) as the only external library.
- **Visual Style**: Flat solid colors only — no gradient colors and no emojis.
- **Light & Dark Themes**: Toggleable in a single click from the navigation bar, respecting system color-scheme preference on first load and persisting selection in `localStorage` (`modular-render.theme`).
- **Lazy-Loaded Localization**: English is hardcoded directly in `index.html` so no translation files are downloaded by default. Selecting another language from the footer selection box fetches only that locale's JSON file on demand (`locales/<lang>.json`), caches it in memory, and saves the selection in both the URL query string (`?lang=pt-br` / `?lang=en`) and `localStorage` (`modular-render.lang`).
- **Repository Badges**: Uses flat-square `shields.io` badges for latest release, stars, forks, total commits, last commit on `master`, CI status, and license.

## Local Preview
Serve the repository root over a local HTTP server (required so `fetch()` can load `locales/*.json` without browser `file://` CORS restrictions):

```bash
python -m http.server 8000
```

Then visit `http://localhost:8000/` (English default) or `http://localhost:8000/?lang=pt-br` (Português do Brasil).

## Licensing
This branch is licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
