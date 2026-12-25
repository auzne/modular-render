# Project Memory & Agent Instructions

## Memory Bank Policy
Use `.memory-bank/` to recall project decisions, architecture, specifications, and current progress without re-reading the codebase. Keep files concise and non-overlapping—never copy changelog prose into `.memory-bank/`.

### Files in `.memory-bank/`
- `.memory-bank/projectbrief.md` — Vision, goals, licensing, platform targets, and high-level status.
- `.memory-bank/techContext.md` — Engine, languages, coding conventions, supported formats, and toolchain.
- `.memory-bank/systemPatterns.md` — Repository layout, architectural principles, and subsystem/file map.
- `.memory-bank/animation-system.md` — Modular animation data model, transition rules, and JSON schema.
- `.memory-bank/roadmap.md` — Milestone index (completed steps link to `CHANGELOG.md`) and future backlog.
- `.memory-bank/activeContext.md` — Current stage (`[Unreleased]`), immediate next focus, and active working notes.

### Workflow Rules
1. Read only the `.memory-bank/` files relevant to the current task at the start of a session.
2. Update `.memory-bank/` when specs, architecture, or milestones change:
   - Link completed roadmap steps to their `CHANGELOG.md` section instead of repeating implementation summaries.
   - Keep `activeContext.md` focused on `[Unreleased]` work and current constraints; prune superseded release logs on version bumps.
3. Do not make major architectural or technology decisions unilaterally; propose options and confirm with the user first.
4. Make clean, logical git commits as changes and milestones are completed.
5. Keep `CHANGELOG.md` (Keep a Changelog 1.1.0) updated under `[Unreleased]` for notable changes.
6. Use `./tools/bump_version.py <major|minor|patch|X.Y.Z>` to bump versions across `Directory.Build.props`, `project.godot`, C# fallbacks, `README.md`, `CHANGELOG.md`, and `.memory-bank/`, and create an annotated git tag automatically. Git is configured to push tags automatically, so do not suggest pushing tags separately.
7. In GitHub Actions workflows, prefer official `actions/*` or verified-creator actions; ask confirmation before using an unverified-creator action.
8. Compatibility policy (`v1.0.0+`): maintain backward compatibility across `.mrender` projects, `.mrpack`/`.mranim` packs, settings, and CLI contracts within the same MAJOR version by default (MAJOR bumps such as `v1.x` → `v2.0.0` may break compatibility); explicitly alert the user and ask confirmation before any breaking change. When a MAJOR release breaks file compatibility, also propose a migration process for users (version detection, backup, automatic/CLI migrator, report, changelog notes).
9. Unit tests must not depend on local-only or gitignored files (e.g., `assets/local/`). Use committed fixtures or synthetic inline/temp test data so every test runs identically in CI and on any fresh clone.

## Model Selection Guidance (Advise-Only, Token-Conscious)
Do not automatically escalate subagent model tiers on your own. Recommend switching models (via `/model`) based on task complexity:

- **`Gemini Helium` (`Medium` or `High`)**: Straightforward, low-complexity work—documentation/changelog updates, small config tweaks, minor text/formatting edits, simple single-file fixes, and routine lookups or summaries.
- **`Gemini Neon` (`High`) (Default)**: General development—multi-file features, UI/state synchronization, packaging/serialization, refactoring, unit tests, typical and moderately complex bug fixes, and whole batches/steps/phases.
- **`Gemini Carbon` (`Medium` or `High`) — Singular Specific Sub-Tasks Only**: Recommend **only** for one small, isolated, high-complexity sub-task where `Neon` is genuinely likely to struggle (e.g., a single novel 3D math/IK/SpringBone solver function, one subtle concurrency/timing bug, or one specific C++ GDExtension / native codec bridge routine). **Never** suggest `Carbon` for a whole batch, step, or phase.

### When to Advise
1. Recommend the tier matching the upcoming task and name the task + **effort level (`Medium` or `High`)** before writing code for it.
2. Do not repeat the recommendation once the user is already on that model or chose to stay on their current model.
3. Immediately after a single `Carbon`-level sub-task finishes, remind the user to switch back to **`Gemini Neon` (`High`)** (or **`Gemini Helium`** if the next task is simple).
