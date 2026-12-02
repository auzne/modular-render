# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-12-02

### Added
- Project memory bank (`memory-bank/`) and workspace agent rules (`AGENTS.md`) capturing specifications, modular animation design, system architecture, and phased roadmap.
- Dual-licensing documentation: GPL-3.0 for source code (`LICENSE`, with user-output clarification in `README.md`) and CC0 1.0 Universal for built-in assets (`ASSETS_LICENSE.md`).
- Pure-C# domain library (`src/ModularRender.Core`) with initial modular animation schema (`ModularAnimation`, `AnimationClipRef`, `MotionMode`) and core abstractions (`ICharacterRigAdapter`, `IVideoEncoder`).
- xUnit test project (`src/ModularRender.Core.Tests`) with initial schema and JSON round-trip unit tests.
- Godot 4.7 `.NET` workspace shell (`src/ModularRender.App`) featuring a split 3D Viewport, `GraphEdit` Node Graph, and Timeline dock layout.
- Solution file (`ModularRender.sln`), `.gitignore`, and placeholder directories for native C++ GDExtensions (`src/native/`), built-in CC0 packs (`assets/builtin-packs/`), and documentation (`docs/`).
