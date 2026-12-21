# Project Memory & Agent Instructions

## Memory Bank Policy
Use the `.memory-bank/` directory in this repository to record and recall project decisions, architecture, specifications, and current progress without needing to re-read the entire codebase every session.

### Files in `.memory-bank/`
- `.memory-bank/projectbrief.md` — High-level vision, goals, licensing, platform targets, and scope.
- `.memory-bank/animation-system.md` — Modular animation data model, transition rules, and JSON schema.
- `.memory-bank/techContext.md` — Chosen languages, engines/frameworks, file formats, and tooling.
- `.memory-bank/systemPatterns.md` — Repository layout, architecture, and decoupled subsystem design.
- `.memory-bank/roadmap.md` — Phased development plan and milestones.
- `.memory-bank/activeContext.md` — Current focus, open questions, and recent decisions.

### Workflow Rules
1. Read relevant `.memory-bank/` files at the start of a task to restore context.
2. Update the relevant `.memory-bank/` files whenever specifications, architecture, or milestones change.
3. Do not make major architectural or technology decisions unilaterally; propose options and confirm with the user first.
4. Make clean, logical git commits as changes and milestones are completed.
5. Keep `CHANGELOG.md` (following Keep a Changelog 1.1.0 format) updated under `[Unreleased]` for notable changes.
6. Use `./tools/bump_version.py <major|minor|patch|X.Y.Z>` to bump versions across `Directory.Build.props`, `project.godot`, C# fallbacks, `README.md`, `CHANGELOG.md`, and `.memory-bank/` and create an annotated git tag (e.g., `v0.15.0`) automatically for every SemVer release. Git in this repo is configured to send tags along automatically, so do not suggest pushing tags separately.
7. In GitHub Actions workflows, prefer official `actions/*` or verified-creator actions; if using an action from a non-verified creator, ask the user for confirmation first.
8. Compatibility policy (`v1.0.0+`): enforce backward compatibility across `.mrender` projects, `.mrpack`/`.mranim` animation packs, settings, and CLI contracts within the same MAJOR version by default (MAJOR version bumps such as `v1.x` → `v2.0.0` do not need to remain compatible with earlier major versions); whenever a proposed change would break compatibility, explicitly alert the user and ask for confirmation before proceeding.

## Model Selection Guidance (Advise-Only, Token-Conscious)
Do not automatically escalate subagent model tiers on your own. Recommend switching models (via `/model`) based on the task complexity:

- **`Gemini Helium` (`Medium` or `High`)**: Use for straightforward, low-complexity work such as documentation/changelog updates, small config tweaks, minor text or formatting edits, simple single-file fixes, and routine lookups or summaries.
- **`Gemini Neon` (`High`) (Default)**: Use for general development—multi-file features, UI/state synchronization, packaging/serialization, refactoring, unit tests, typical and moderately complex bug fixes, and whole batches/steps/phases.
- **`Gemini Carbon` (`Medium` or `High`) — Singular Specific Sub-Tasks Only**: Recommend **only** for one small, isolated, high-complexity sub-task where `Neon` is genuinely likely to struggle (e.g., a single novel 3D math/IK/SpringBone solver function, one isolated subtle concurrency/timing bug, or one specific C++ GDExtension / native codec bridge routine). **Never** suggest `Carbon` for a whole batch, step, or phase.

### When to Advise
1. Recommend the tier that fits the upcoming task (`Helium` for simpler tasks, `Neon` as the default for usual and complex work, `Carbon` only for a narrow sub-task that genuinely needs extra processing power); when advising a switch, name the task and **effort level (`Medium` or `High`)** before writing code for it.
2. Avoid repeating the recommendation once the user is already on the requested model or has chosen to stay on their current model.
3. Immediately after a single `Carbon`-level sub-task finishes, remind the user to switch back to **`Gemini Neon` (`High`)** (or **`Gemini Helium`** if the next task is simple) before continuing.
