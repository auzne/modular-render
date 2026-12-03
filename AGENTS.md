# Project Memory & Agent Instructions

## Memory Bank Policy
Use the `memory-bank/` directory in this repository to record and recall project decisions, architecture, specifications, and current progress without needing to re-read the entire codebase every session.

### Files in `memory-bank/`
- `memory-bank/projectbrief.md` — High-level vision, goals, licensing, platform targets, and scope.
- `memory-bank/animation-system.md` — Modular animation data model, transition rules, and JSON schema.
- `memory-bank/techContext.md` — Chosen languages, engines/frameworks, file formats, and tooling.
- `memory-bank/systemPatterns.md` — Repository layout, architecture, and decoupled subsystem design.
- `memory-bank/roadmap.md` — Phased development plan and milestones.
- `memory-bank/activeContext.md` — Current focus, open questions, and recent decisions.

### Workflow Rules
1. Read relevant `memory-bank/` files at the start of a task to restore context.
2. Update the relevant `memory-bank/` files whenever specifications, architecture, or milestones change.
3. Do not make major architectural or technology decisions unilaterally; propose options and confirm with the user first.
4. Make clean, logical git commits as changes and milestones are completed.
5. Keep `CHANGELOG.md` (following Keep a Changelog 1.1.0 format) updated under `[Unreleased]` for notable changes.

## Model Selection Guidance (Advise-Only)
Do not automatically escalate subagent model tiers on your own; instead, proactively advise the user when switching the active model (via `/model`) would meaningfully improve results:

- **Base Model — `Gemini 4 Neon (High)`**: Default for routine development, well-scoped features, UI adjustments, unit tests, documentation, and straightforward bug fixes.
- **Elevated Model — `Gemini 4 Carbon (Medium)`**: Recommend switching before moderately complex tasks such as multi-file feature integration, intricate UI/state synchronization, non-trivial refactoring, or subtle bug diagnosis.
- **Peak Model — `Gemini 4 Carbon (High)`**: Recommend switching before highly complex or high-stakes tasks such as core architecture design, 3D math/retargeting/IK solvers, animation graph compiler invariants, rendering/export pipelines (FFmpeg/EXR/CLI), or C++ GDExtension work.

### When to Advise
1. At the start of a task (before writing substantial code), assess complexity and—if the task warrants `Gemini 4 Carbon`—clearly state **which effort level (`Medium` or `High`)** you recommend and briefly explain why, letting the user switch via `/model` (or confirm to proceed as-is).
2. Avoid repeating the recommendation once the user is already on the appropriate model or has chosen to continue on the current one.
3. When transitioning from a heavy task back to routine follow-ups (docs, small tweaks, commits), optionally note that switching back to `Gemini 4 Neon (High)` is sufficient.
