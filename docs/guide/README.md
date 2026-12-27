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

## Reference

- [Packages and MSBuild](reference/packages-and-msbuild.md)
- [Core API](reference/core-api.md)
- [Instrumentation API](reference/instrumentation-api.md)
- [Documentation annotation API](reference/docs-annotation-api.md)
- [Scenario JSON](reference/scenario-json.md)
- [MCP server](reference/mcp-server.md)
- [Protocol and error codes](reference/protocol-and-error-codes.md)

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
