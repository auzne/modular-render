#!/usr/bin/env python3
"""Bump the Modular Render SemVer version across all project files, CHANGELOG, and .memory-bank.

Examples:
    ./tools/bump_version.py minor            # 0.14.0 -> 0.15.0 (commits + annotated tag v0.15.0)
    ./tools/bump_version.py patch            # 0.14.0 -> 0.14.1 (commits + annotated tag v0.14.1)
    ./tools/bump_version.py major            # 0.14.0 -> 1.0.0  (commits + annotated tag v1.0.0)
    ./tools/bump_version.py 0.15.0 --dry-run # preview changes without writing or committing
    ./tools/bump_version.py minor --no-commit
"""

from __future__ import annotations

import argparse
import datetime as dt
import re
import subprocess
import sys
from pathlib import Path

SEMVER_RE = re.compile(r"^(\d+)\.(\d+)\.(\d+)$")

REPO_ROOT = Path(__file__).resolve().parent.parent

DIRECTORY_BUILD_PROPS = REPO_ROOT / "Directory.Build.props"
PROJECT_GODOT = REPO_ROOT / "src/ModularRender.App/project.godot"
MAIN_WORKSPACE = REPO_ROOT / "src/ModularRender.App/scripts/MainWorkspace.cs"
APP_SETTINGS_OVERLAY = REPO_ROOT / "src/ModularRender.App/scripts/UI/AppSettingsOverlay.cs"
NATIVE_CMAKE = REPO_ROOT / "src/native/CMakeLists.txt"
MCP_SERVER = REPO_ROOT / "src/ModularRender.Mcp/McpServer.cs"
MCP_PROGRAM = REPO_ROOT / "src/ModularRender.Mcp/Program.cs"
CHANGELOG = REPO_ROOT / "CHANGELOG.md"
README = REPO_ROOT / "README.md"
ACTIVE_CONTEXT = REPO_ROOT / ".memory-bank/activeContext.md"
PROJECT_BRIEF = REPO_ROOT / ".memory-bank/projectbrief.md"
ROADMAP = REPO_ROOT / ".memory-bank/roadmap.md"

MANAGED_FILES = [
    DIRECTORY_BUILD_PROPS,
    PROJECT_GODOT,
    MAIN_WORKSPACE,
    APP_SETTINGS_OVERLAY,
    NATIVE_CMAKE,
    MCP_SERVER,
    MCP_PROGRAM,
    CHANGELOG,
    README,
    ACTIVE_CONTEXT,
    PROJECT_BRIEF,
    ROADMAP,
]


def parse_semver(version: str) -> tuple[int, int, int]:
    match = SEMVER_RE.match(version.strip())
    if not match:
        raise ValueError(f"Invalid SemVer version '{version}'. Expected MAJOR.MINOR.PATCH (e.g. 0.15.0).")
    return int(match.group(1)), int(match.group(2)), int(match.group(3))


def read_current_version() -> str:
    text = PROJECT_GODOT.read_text(encoding="utf-8")
    match = re.search(r'^config/version="(\d+\.\d+\.\d+)"$', text, flags=re.MULTILINE)
    if not match:
        raise RuntimeError(f"Could not find config/version=\"X.Y.Z\" in {PROJECT_GODOT}")
    return match.group(1)


def compute_next_version(current: str, target: str) -> tuple[str, str]:
    major, minor, patch = parse_semver(current)
    lowered = target.strip().lower()
    if lowered == "major":
        return f"{major + 1}.0.0", "major"
    if lowered == "minor":
        return f"{major}.{minor + 1}.0", "minor"
    if lowered == "patch":
        return f"{major}.{minor}.{patch + 1}", "patch"

    cleaned = target.lstrip("vV")
    new_major, new_minor, new_patch = parse_semver(cleaned)
    if (new_major, new_minor, new_patch) == (major, minor, patch):
        raise ValueError(f"Target version '{cleaned}' is identical to current version '{current}'.")

    if new_major > major:
        bump_kind = "major"
    elif new_major == major and new_minor > minor:
        bump_kind = "minor"
    else:
        bump_kind = "patch"
    return f"{new_major}.{new_minor}.{new_patch}", bump_kind


def replace_exact(text: str, pattern: str, replacement: str, label: str, expected_min: int = 1) -> str:
    new_text, count = re.subn(pattern, replacement, text, flags=re.MULTILINE)
    if count < expected_min:
        raise RuntimeError(f"Expected at least {expected_min} match(es) for {label}, found {count}.")
    return new_text


def update_directory_build_props(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'(<Version>){re.escape(old_ver)}(</Version>)',
        rf"\g<1>{new_ver}\g<2>",
        "Directory.Build.props <Version>",
    )


def update_project_godot(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'^config/version="{re.escape(old_ver)}"$',
        f'config/version="{new_ver}"',
        "project.godot config/version",
    )


def update_main_workspace(text: str, old_ver: str, new_ver: str) -> str:
    text = replace_exact(
        text,
        rf'(private string _appVersion = "){re.escape(old_ver)}(";)',
        rf"\g<1>{new_ver}\g<2>",
        "MainWorkspace._appVersion",
    )
    text = replace_exact(
        text,
        rf'(ProjectSettings\.GetSetting\("application/config/version",\s*"){re.escape(old_ver)}("\))',
        rf"\g<1>{new_ver}\g<2>",
        "MainWorkspace ProjectSettings fallback version",
    )
    return text


def update_app_settings_overlay(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'(_appVersion = string\.IsNullOrWhiteSpace\(appVersion\) \? "){re.escape(old_ver)}(" : appVersion;)',
        rf"\g<1>{new_ver}\g<2>",
        "AppSettingsOverlay fallback version",
    )


def update_native_cmake(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'(project\(modular_render_native VERSION ){re.escape(old_ver)}( LANGUAGES CXX\))',
        rf"\g<1>{new_ver}\g<2>",
        "src/native/CMakeLists.txt VERSION",
    )


def update_mcp_fallback(text: str, old_ver: str, new_ver: str, label: str) -> str:
    return replace_exact(
        text,
        rf'(GetName\(\)\.Version\?\.ToString\(3\) \?\? "){re.escape(old_ver)}(";)',
        rf"\g<1>{new_ver}\g<2>",
        label,
    )


def update_readme(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'(\*\*Current Status:\*\*\s*\*\*v){re.escape(old_ver)}(\b)',
        rf"\g<1>{new_ver}\g<2>",
        "README.md Current Status version",
    )


def update_project_brief(text: str, old_ver: str, new_ver: str) -> str:
    return replace_exact(
        text,
        rf'(## Status\s*\n\*\*[^*\n]*\(`v){re.escape(old_ver)}(`\)\*\*)',
        rf"\g<1>{new_ver}\g<2>",
        ".memory-bank/projectbrief.md Status version",
    )


def update_active_context(text: str, old_ver: str, new_ver: str) -> str:
    # 1. Update Current Stage header: **Phase 3 Complete (`v0.14.0` + `[Unreleased]` ...)**: -> **Phase 3 Complete (`v0.15.0`)**:
    text = replace_exact(
        text,
        rf'(## Current Stage\s*\n\*\*[^*\n(]+\()`v{re.escape(old_ver)}`[^)]*(\)\*\*:)',
        rf"\g<1>`v{new_ver}`\g<2>",
        ".memory-bank/activeContext.md Current Stage header",
    )
    # 2. Promote top [Unreleased] bullet to vNEW if present.
    text = re.sub(
        r"^- \*\*`?\[Unreleased\]`?(\s*\(|\*\*:)",
        f"- **v{new_ver}\\1",
        text,
        count=1,
        flags=re.MULTILINE,
    )
    return text


def changelog_version_anchor(version: str, release_date: str) -> str:
    """Compute the GitHub Markdown heading anchor for `## [X.Y.Z] - YYYY-MM-DD`."""
    raw = f"{version} - {release_date}".strip().lower()
    return re.sub(r"[^a-z0-9 \-]", "", raw).replace(" ", "-")


def update_roadmap(text: str, new_ver: str, release_date: str) -> str:
    """Promote any `[Unreleased]` CHANGELOG links and range labels in roadmap.md to `v{new_ver}`."""
    anchor = changelog_version_anchor(new_ver, release_date)
    text = re.sub(
        r"\[`?\[?Unreleased\]?`?\]\(\.\./CHANGELOG\.md#unreleased\)",
        f"[`v{new_ver}`](../CHANGELOG.md#{anchor})",
        text,
        flags=re.IGNORECASE,
    )
    text = re.sub(
        r"([–-])Unreleased(\)\*)",
        rf"\g<1>v{new_ver}\g<2>",
        text,
    )
    return text


def update_changelog(text: str, new_ver: str, release_date: str, allow_empty: bool) -> str:
    if re.search(rf"^## \[{re.escape(new_ver)}\]", text, flags=re.MULTILINE):
        raise RuntimeError(f"CHANGELOG.md already contains a section for [{new_ver}].")

    unreleased_match = re.search(r"^## \[Unreleased\][ \t]*$", text, flags=re.MULTILINE)
    if not unreleased_match:
        raise RuntimeError("Could not find '## [Unreleased]' heading in CHANGELOG.md.")

    after_unreleased = text[unreleased_match.end():]
    next_release = re.search(r"^## \[\d+\.\d+\.\d+\]", after_unreleased, flags=re.MULTILINE)
    unreleased_body = after_unreleased[: next_release.start()] if next_release else after_unreleased
    if not allow_empty and not unreleased_body.strip():
        raise RuntimeError(
            "CHANGELOG.md has nothing under '## [Unreleased]'. "
            "Add release notes first or re-run with --allow-empty-changelog."
        )

    remainder = after_unreleased.lstrip("\r\n")
    insertion = f"## [Unreleased]\n\n## [{new_ver}] - {release_date}\n\n"
    return text[: unreleased_match.start()] + insertion + remainder


def run_git(args: list[str], capture: bool = False) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["git", *args],
        cwd=REPO_ROOT,
        check=True,
        text=True,
        capture_output=capture,
    )


def ensure_clean_worktree() -> None:
    status = run_git(["status", "--porcelain"], capture=True).stdout.strip()
    if status:
        raise RuntimeError(
            "Working tree has uncommitted changes:\n"
            f"{status}\n\n"
            "Commit or stash them first, or re-run with --allow-dirty / --no-commit."
        )


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(
        description="Bump Modular Render version across Directory.Build.props, project.godot, C# fallbacks, README, CHANGELOG, and .memory-bank."
    )
    parser.add_argument(
        "target",
        help="Bump type ('major', 'minor', 'patch') or explicit SemVer version (e.g. '0.15.0').",
    )
    parser.add_argument(
        "--date",
        default=dt.date.today().isoformat(),
        help="Release date for CHANGELOG.md in YYYY-MM-DD format (default: today).",
    )
    parser.add_argument(
        "--dry-run",
        action="store_true",
        help="Preview version bump and modified files without writing files or running git.",
    )
    parser.add_argument(
        "--no-commit",
        action="store_true",
        help="Write file updates without creating a git commit or tag.",
    )
    parser.add_argument(
        "--no-tag",
        action="store_true",
        help="Skip creating an annotated git tag vX.Y.Z.",
    )
    parser.add_argument(
        "--allow-dirty",
        action="store_true",
        help="Allow committing even when unrelated uncommitted changes exist.",
    )
    parser.add_argument(
        "--allow-empty-changelog",
        action="store_true",
        help="Allow bumping even if CHANGELOG.md [Unreleased] is empty.",
    )
    args = parser.parse_args(argv)

    try:
        current_ver = read_current_version()
        new_ver, bump_kind = compute_next_version(current_ver, args.target)
        should_tag = not args.no_tag

        if not args.dry_run and not args.no_commit and not args.allow_dirty:
            ensure_clean_worktree()

        if should_tag and not args.dry_run and not args.no_commit:
            existing_tags = run_git(["tag", "--list", f"v{new_ver}"], capture=True).stdout.strip()
            if existing_tags:
                raise RuntimeError(f"Git tag 'v{new_ver}' already exists.")

        updates: dict[Path, str] = {
            DIRECTORY_BUILD_PROPS: update_directory_build_props(
                DIRECTORY_BUILD_PROPS.read_text(encoding="utf-8"), current_ver, new_ver
            ),
            PROJECT_GODOT: update_project_godot(PROJECT_GODOT.read_text(encoding="utf-8"), current_ver, new_ver),
            MAIN_WORKSPACE: update_main_workspace(MAIN_WORKSPACE.read_text(encoding="utf-8"), current_ver, new_ver),
            APP_SETTINGS_OVERLAY: update_app_settings_overlay(
                APP_SETTINGS_OVERLAY.read_text(encoding="utf-8"), current_ver, new_ver
            ),
            NATIVE_CMAKE: update_native_cmake(NATIVE_CMAKE.read_text(encoding="utf-8"), current_ver, new_ver),
            MCP_SERVER: update_mcp_fallback(
                MCP_SERVER.read_text(encoding="utf-8"), current_ver, new_ver, "McpServer fallback version"
            ),
            MCP_PROGRAM: update_mcp_fallback(
                MCP_PROGRAM.read_text(encoding="utf-8"), current_ver, new_ver, "Program fallback version"
            ),
            README: update_readme(README.read_text(encoding="utf-8"), current_ver, new_ver),
            PROJECT_BRIEF: update_project_brief(PROJECT_BRIEF.read_text(encoding="utf-8"), current_ver, new_ver),
            ACTIVE_CONTEXT: update_active_context(ACTIVE_CONTEXT.read_text(encoding="utf-8"), current_ver, new_ver),
            CHANGELOG: update_changelog(
                CHANGELOG.read_text(encoding="utf-8"), new_ver, args.date, allow_empty=args.allow_empty_changelog
            ),
        }

        if ROADMAP.exists():
            roadmap_old = ROADMAP.read_text(encoding="utf-8")
            roadmap_new = update_roadmap(roadmap_old, new_ver, args.date)
            if roadmap_new != roadmap_old:
                updates[ROADMAP] = roadmap_new

        changed_files = [path for path in MANAGED_FILES if path in updates]

        print(f"Version bump ({bump_kind}): {current_ver} -> {new_ver} (date: {args.date})")
        for path in changed_files:
            rel = path.relative_to(REPO_ROOT)
            print(f"  - {rel}")

        if args.dry_run:
            print(f"[dry-run] Would commit: chore(release): bump version to {new_ver}")
            if should_tag:
                print(f"[dry-run] Would create annotated tag: v{new_ver}")
            else:
                print("[dry-run] Would not create a git tag (--no-tag specified).")
            return 0

        for path, content in updates.items():
            path.write_text(content, encoding="utf-8")

        if args.no_commit:
            print("Files updated (--no-commit specified; skipping git commit and tag).")
            return 0

        rel_paths = [str(p.relative_to(REPO_ROOT)) for p in changed_files]
        run_git(["add", "--", *rel_paths])
        run_git(["commit", "-m", f"chore(release): bump version to {new_ver}"])
        print(f"Committed: chore(release): bump version to {new_ver}")

        if should_tag:
            run_git(["tag", "-a", f"v{new_ver}", "-m", f"Release v{new_ver}"])
            print(f"Created annotated tag: v{new_ver}")

        return 0

    except Exception as exc:
        print(f"Error: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
