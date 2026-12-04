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
6. Create an annotated git tag (e.g., `v0.6.0`) whenever bumping a major or minor SemVer release. Git in this repo is configured to send tags along automatically, so do not suggest pushing tags separately.
7. In GitHub Actions workflows, prefer official `actions/*` or verified-creator actions; if using an action from a non-verified creator, ask the user for confirmation first.
8. Early development policy: the project has no external users yet, so do not add backward-compatibility shims or legacy schema fallbacks — prefer clean, direct designs and schemas.

## Model Selection Guidance (Advise-Only, Token-Conscious)
Do not automatically escalate subagent model tiers on your own. Default to **`Gemini 4 Neon (High)`** for nearly all work to conserve token budget, and only recommend switching to **`Gemini 4 Carbon`** (via `/model`) when it is genuinely required:

- **Default Model — `Gemini 4 Neon (High)`**: Use for almost everything—standard and multi-file features, UI/state synchronization, packaging/serialization, refactoring, unit tests, documentation, and typical bug fixes.
- **`Gemini 4 Carbon (Medium)` — Only When Needed**: Recommend only for genuinely demanding tasks where `Neon (High)` is likely to struggle, such as subtle cross-subsystem concurrency/timing bugs, tricky graph-compiler edge cases, or complex rendering/export integration debugging.
- **`Gemini 4 Carbon (High)` — Rare / Peak Complexity Only**: Recommend strictly for the heaviest, highest-stakes engineering tasks such as novel 3D math/retargeting/IK/SpringBone solvers, major greenfield core architecture design, or C++ GDExtension / native FFmpeg & path-tracing bridge internals.

### When to Advise
1. Err on the side of staying on **`Gemini 4 Neon (High)`**; only suggest `Gemini 4 Carbon` when the task genuinely requires it, stating **which effort level (`Medium` or `High`)** and why before writing substantial code.
2. Avoid repeating the recommendation once the user is already on the requested model or has chosen to stay on `Neon (High)`.
3. As soon as a `Carbon`-level task wraps up, remind the user to switch back to **`Gemini 4 Neon (High)`** to preserve tokens.
