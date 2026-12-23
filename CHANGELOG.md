# Changelog

All notable changes to Graft are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html). Pre-1.0 releases (`0.y.z`) may break the public API on minor version bumps. All published packages share one lockstep version.

## [Unreleased]

### Added

- `Graft.Docs` package with fluent screenshot annotation API, SVG overlay output, and sidecar JSON.
- `Graft.Docs.Skia` package for baked PNG annotation rendering.
- Deterministic `TimeProvider` clock seam (`setFixedTime` / `advanceTime`).
- File drag-and-drop simulation (`dropFiles`, Scenario `dropFiles`, MCP `graft_drop_files`).
- Actionability stability and hit-test occlusion checks before actions.
- Adorner-based element highlight and pointer feedback overlay.
- WPF unhandled exception and data-binding error diagnostics capture.
- Window resize, move, and window-state controls.
- Human-paced mouse actions (`MoveHumanAsync`, `ClickHumanAsync`, `DoubleClickHumanAsync`, `DragHumanAsync`, `WheelHumanAsync`).
- Multi-element assertions and relational locators.
- Atomic pixel-space screenshot bounds, DPI metadata, padding crop, background fill, annotations, and sidecar outputs in Scenario steps and `graft_screenshot`.
- Structured test steps in `OperationTimeline` and `FailureReport`.
- Read/count helpers, `KeyChord` navigation keys, and `GraftAppFixture` reset hooks.
- Central Package Management (`Directory.Packages.props`) with Roslyn pinned to `4.8.0`.
- Root `.gitattributes`, 128x128 NuGet `<PackageIcon>`, rewritten absolute links in NuGet-packed `README.md`, `CHANGELOG.md`, and `THIRD-PARTY-NOTICES.md`.

### Changed

- Split `ElementQuery` and `GraftAtomicTools` into domain partial files.
- Replaced test `<Compile>` links with shared test support projects.
- Updated `Lib.Harmony` from `2.4.2` to `2.4.3`.
- Pinned GitHub Actions to commit SHAs and enabled reproducible symbol packages (`.snupkg`).
- Stripped UTF-8 BOMs from tracked source, project, and tool files.

### Fixed

- Hardened secret redaction for `PasswordBox` and sensitive inputs across logs, timelines, failure reports, and MCP outputs.
- Fixed `GRAFT001` analyzer detection against stripped assemblies and added edge-case coverage.
- Invalidated `deps.json` on `GraftTest` toggles and fixed transitive reference ordering.
- Fixed `ElementQuery` `Nth` fusion, sibling deduplication, filtered drag, and polling behavior.
- Hardened screenshot capture, composite bounds, DPI alignment, viewport clipping, and MCP path confinement.
- Preserved `OneWay` bindings and `RoutedCommand` execution in `Toggler`, and hardened `ComboBox`, `DataGrid`, `Slider`, `TabItem`, `WindowHost`, and `Dispatcher` shutdown handling.
- Ran human-paced mouse actions off the UI thread and validated screenshot and RPC inputs before IPC.

## [0.1.0]

Initial baseline package version (not yet tagged or published to NuGet.org).

### Added

- `Graft.Protocol`: shared named-pipe wire protocol and visual tree schema.
- `Graft.Instrumentation`: shared in-process agent gated by `GRAFT_TEST` and `GRAFT_ENABLE=1`.
- `Graft.Instrumentation.Wpf`: WPF adapter, Harmony patches, and `buildTransitive` MSBuild props/targets.
- `Graft.Instrumentation.Analyzer`: Roslyn analyzer `GRAFT001`.
- `Graft.Core`: launcher, selectors, Wait/Expect assertions, `SoftAssert`, `Timeline`, and Scenario runner.
- `Graft.TestUtilities`: shared xUnit fixture.
- `Graft.McpServer`: `graft-mcp` .NET tool over stdio.
