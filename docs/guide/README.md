# Graft documentation

Graft runs in-process UI tests for WPF applications on .NET 8 and later. You embed a small agent in the app under test, drive controls over a same-user named pipe, and capture annotated screenshots directly from the WPF visual tree.

> **Status:** Graft packages are pre-1.0 (`0.1.0`) and publish to NuGet.org when a `v*` tag is pushed. Before the first tag is published, build and pack packages locally from the repository or run tests with a `ProjectReference`.

## How the documentation is organized

Each page has one job. Pick the kind that matches what you need right now.

| Kind | Read it when |
| --- | --- |
| Tutorials | You are new and want working tests, scenarios, or annotated captures step by step. |
| How-to guides | You have a specific task such as configuring MSBuild, handling OS dialogs, or debugging failures. |
| Reference | You need the exact name of a package, type, method, property, scenario action, MCP tool, or error code. |
| Explanation | You want to understand the in-process architecture, production safety model, selector scoring, or determinism design. |

## Where to start

| Goal | Start here |
| --- | --- |
| Write your first WPF UI test | [Test your first WPF app](tutorials/test-your-first-wpf-app.md) |
| Keep agent code and `0Harmony.dll` out of `Release` builds | [Configure MSBuild and keep production clean](how-to/configure-msbuild-and-keep-production-clean.md) |
| Run declarative scenarios or connect an LLM over MCP | [Run declarative scenarios and MCP](tutorials/run-declarative-scenarios-and-mcp.md) |
| Capture annotated SVG overlays and redacted PNGs | [Capture annotated documentation screenshots](tutorials/capture-annotated-documentation-screenshots.md) |
| Understand why Graft runs in-process | [Overview and in-process architecture](explanation/overview-and-in-process-architecture.md) |

## Tutorials

- [Test your first WPF app](tutorials/test-your-first-wpf-app.md)
- [Test dialogs, windows, and grids](tutorials/test-dialogs-windows-and-grids.md)
- [Run declarative scenarios and MCP](tutorials/run-declarative-scenarios-and-mcp.md)
- [Capture annotated documentation screenshots](tutorials/capture-annotated-documentation-screenshots.md)

## How-to guides

- [Configure MSBuild and keep production clean](how-to/configure-msbuild-and-keep-production-clean.md)
- [Select and filter elements](how-to/select-and-filter-elements.md)
- [Interact with controls and input](how-to/interact-with-controls-and-input.md)
- [Work with DataGrid and virtualized lists](how-to/work-with-datagrid-and-virtualized-lists.md)
- [Handle windows, popups, and OS dialogs](how-to/handle-windows-popups-and-os-dialogs.md)
- [Control time, waits, and transients](how-to/control-time-waits-and-transients.md)
- [Diagnose failures and record timelines](how-to/diagnose-failures-and-record-timelines.md)
- [Reuse sessions and serialize UI tests](how-to/reuse-sessions-and-serialize-ui-tests.md)
- [Extend custom controls and connect to running apps](how-to/extend-custom-controls-and-connect-to-running-apps.md)
- [Set up CI for WPF UI tests](how-to/set-up-ci-for-wpf-ui-tests.md)

## Reference

- [Packages and MSBuild](reference/packages-and-msbuild.md)
- [Core API](reference/core-api.md)
- [Instrumentation API](reference/instrumentation-api.md)
- [Documentation annotation API](reference/docs-annotation-api.md)
- [Scenario JSON](reference/scenario-json.md)
- [MCP server](reference/mcp-server.md)
- [Protocol and error codes](reference/protocol-and-error-codes.md)

## Explanation

- [Overview and in-process architecture](explanation/overview-and-in-process-architecture.md)
- [Production safety and three-gate model](explanation/production-safety-and-three-gate-model.md)
- [Visual tree, selectors, and action dispatch](explanation/visual-tree-selectors-and-action-dispatch.md)
- [Determinism, diagnostics, and visual annotations](explanation/determinism-diagnostics-and-visual-annotations.md)

## Architecture overview

```mermaid
flowchart LR
  Controller["Test runner (Graft.Core) or graft-mcp"]
  Pipe["Same-user named pipe (length-prefixed JSON)"]
  Agent["Graft.Instrumentation.Wpf (GRAFT_TEST only)"]
  Tree["Visual tree walker and screenshot capture"]
  Dispatch["Action dispatch: native API, AutomationPeer, SendInput"]

  Controller --> Pipe --> Agent
  Agent --> Tree
  Agent --> Dispatch
```

## Elsewhere

- Report security vulnerabilities through [SECURITY.md](https://github.com/YUKIKEDA/Graft/blob/main/SECURITY.md).
- Graft is licensed under the [MIT License](https://github.com/YUKIKEDA/Graft/blob/main/LICENSE).
