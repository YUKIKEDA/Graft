![Graft](docs/guide/assets/graft-icon.svg)

# Graft: In-process UI testing for WPF

[![CI](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml/badge.svg)](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml)
[![Docs](https://github.com/YUKIKEDA/Graft/actions/workflows/docs.yml/badge.svg)](https://github.com/YUKIKEDA/Graft/actions/workflows/docs.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

Graft runs in-process GUI end-to-end tests for WPF applications on .NET 8 and later. You embed an opt-in agent inside the app under test, drive controls over a same-user Windows named pipe, and capture annotated documentation screenshots directly from the WPF visual tree.

> **Status:** Graft packages are pre-1.0 (`0.1.0`) and publish to NuGet.org when a `v*` tag is pushed. Before the first tag is published, build and pack packages locally from the repository or run tests with a `ProjectReference`.

## Why in-process

| Tool | Access | Target |
| --- | --- | --- |
| FlaUI, WinAppDriver, TestStack.White, Appium (Windows) | UI Automation over COM | General Windows executables |
| TestComplete | Per-framework in-process hooks (closed) | Commercial, many frameworks |
| **Graft** | Opt-in package inside the app under test | Your WPF apps, MIT licensed |

Graft does not perform DLL injection (`CreateRemoteThread` + `LoadLibrary`), and black-box testing of third-party executables is out of scope.

## What you get

All nine packages release in lockstep at `0.1.0`.

| Package | Role |
| --- | --- |
| `Graft.Instrumentation.Wpf` | WPF adapter, visual tree walker, Harmony dialog patches, and `buildTransitive/` targets for the app under test. |
| `Graft.Instrumentation` | Shared agent core, named pipe server, and dialog hooks. |
| `Graft.Instrumentation.Analyzer` | Roslyn analyzer (`GRAFT001`), embedded automatically by the instrumentation packages. |
| `Graft.Core` | Controller SDK for launching apps, querying elements, waits, assertions, timelines, and scenario execution. |
| `Graft.TestUtilities` | Optional xUnit fixture for serializing launched-app tests inside one assembly. |
| `Graft.Docs` | Pure-managed screenshot annotation builder, SVG overlay renderer, and `.graft.json` sidecar model. |
| `Graft.Docs.Skia` | Optional SkiaSharp renderer for baked PNG output with pixel-level redaction. |
| `Graft.Protocol` | Shared wire framing, message envelopes, method names, and error codes. |
| `Graft.McpServer` (`graft-mcp`) | Model Context Protocol server over stdio with path confinement and secret redaction. |

## Quick start

1. Install packages in matching versions:

   ```powershell
   dotnet add MyApp/MyApp.csproj package Graft.Instrumentation.Wpf --version 0.1.0
   dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Core --version 0.1.0
   ```

2. Guard agent startup and shutdown inside `#if GRAFT_TEST` in `App.xaml.cs`:

   <!-- sample: tests/Graft.Guide.Tests/Snippets/ReadmeSnippets.cs#app-startup -->
   ```csharp
   #if GRAFT_TEST
           Graft.Instrumentation.Wpf.WpfGraft.Use();
           Graft.Instrumentation.Agent.Start();
   #endif
   ```

   <!-- sample: tests/Graft.Guide.Tests/Snippets/ReadmeSnippets.cs#app-exit -->
   ```csharp
   #if GRAFT_TEST
           Graft.Instrumentation.Agent.Stop();
   #endif
   ```

3. Build the app with `GraftTest=true` (or `-c GraftTest`) and drive it from your test project:

   <!-- sample: tests/Graft.Guide.Tests/Snippets/ReadmeSnippets.cs#first-test -->
   ```csharp
   await using var app = await Application.LaunchAsync(
       new LaunchOptions
       {
           AppPath = @"path\to\MyApp.csproj",
           Configuration = LaunchOptions.DefaultConfiguration,
           Timeout = TimeSpan.FromSeconds(60),
       }
   );

   await app.GetByAutomationId("SampleButton").InvokeAsync();
   await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");
   ```

## Architecture and safety

```mermaid
flowchart LR
  Controller["Test runner (Graft.Core) or graft-mcp"]
  Pipe["Same-user named pipe (4-byte length + UTF-8 JSON)"]
  Agent["Graft.Instrumentation.Wpf (GRAFT_TEST only)"]
  Tree["Visual tree walker and screenshot capture"]
  Dispatch["Action dispatch: native API, AutomationPeer, SendInput"]

  Controller --> Pipe --> Agent
  Agent --> Tree
  Agent --> Dispatch
```

Three independent gates keep the agent out of production binaries:

1. **Compile time:** `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship stripped `Release` assemblies under `lib/` with no pipe server or `0Harmony.dll`, and swap in `grafttest/` only when `GraftTest=true`.
2. **Analyzer:** `GRAFT001` fails the build if protected agent APIs are called or referenced without `GRAFT_TEST`.
3. **Run time:** `Agent.Start()` is a no-op unless `GRAFT_ENABLE=1`, and the pipe restricts connections to the current user with a per-launch handshake token.

## Requirements

- Windows with an unlocked, interactive desktop session (Session 0 and off-screen-only runs are not supported for `SendInput` tests).
- .NET 8 SDK or later.

## Documentation

Read the full user guide in [`docs/guide/README.md`](docs/guide/README.md):

- [Tutorials](docs/guide/README.md#tutorials)
- [How-to guides](docs/guide/README.md#how-to-guides)
- [Reference](docs/guide/README.md#reference)
- [Explanation](docs/guide/README.md#explanation)

## Contributing and security

- Contribution guidelines and local build commands: [CONTRIBUTING.md](CONTRIBUTING.md)
- Vulnerability reports: [SECURITY.md](SECURITY.md)
- License: [MIT](LICENSE)
