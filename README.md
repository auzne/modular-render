# modular-render (GitHub Pages)

Static website source for **[modular-render](https://github.com/danilo-zambon/modular-render)**, maintained on the `github/pages` branch.

The application source code, Godot 4 (.NET) desktop studio, built-in CC0 packs, and documentation live on the [`master`](https://github.com/danilo-zambon/modular-render/tree/master) branch. Do not copy application source files or assets from `master` into this branch.

## Links
- **Repository**: https://github.com/danilo-zambon/modular-render
- **Latest Release**: https://github.com/danilo-zambon/modular-render/releases/latest
- **All Releases**: https://github.com/danilo-zambon/modular-render/releases
- **Application Changelog (`master`)**: https://github.com/danilo-zambon/modular-render/blob/master/CHANGELOG.md
- **Website Changelog (`github/pages`)**: [CHANGELOG.md](CHANGELOG.md)

## Repository Layout
- `src/index.html` — Single HTML page with hardcoded English (`en`) as the default locale.
- `src/i18n.js` — Lightweight vanilla JS localization loader (lazy-loads non-default languages, persists selection in both `?lang=` query parameter and `localStorage`).
- `src/locales/pt-br.json` — Brazilian Portuguese (`pt-BR`) translation catalog loaded only when selected.
- `src/styles.css` — Shared flat stylesheet layered on top of Bootstrap 5.
- `src/.nojekyll` — Disables Jekyll processing when deploying `src/` to GitHub Pages.
- `CHANGELOG.md` — Website changelog following Keep a Changelog 1.1.0.
- `AGENTS.md` — Branch rules, design constraints, commit conventions, and maintenance instructions.
- `.gitattributes` / `.editorconfig` — Cross-platform LF line-ending and formatting rules.
- `LICENSE` — GNU General Public License v3.0 (GPL-3.0).

## Design & Technical Notes
- **Static & Lightweight**: Plain HTML, CSS, and vanilla JavaScript using Bootstrap 5 (via jsDelivr CDN) as the only external library.
- **Visual Style**: Flat solid colors only — no gradient colors and no emojis.
- **Lazy-Loaded Localization**: English is hardcoded directly in `src/index.html` so no translation files are downloaded by default. Selecting another language from the footer switcher fetches only that locale's JSON file on demand (`src/locales/<lang>.json`), caches it in memory, and saves the selection in both the URL query string (`?lang=pt-br` / `?lang=en`) and `localStorage` (`modular-render.lang`).
- **Repository Badges**: Uses flat-square `shields.io` badges for latest release, stars, forks, total commits, last commit on `master`, CI status, and license.

## Local Preview
Serve `src/` over a local HTTP server (required so `fetch()` can load `locales/*.json` without browser `file://` CORS restrictions):

```bash
python -m http.server --directory src 8000
```

Then visit `http://localhost:8000/` (English default) or `http://localhost:8000/?lang=pt-br` (Português do Brasil).

## Licensing
This branch is licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
