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
