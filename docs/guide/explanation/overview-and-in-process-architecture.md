# Overview and in-process architecture

Graft embeds an opt-in agent inside a WPF application that you build yourself and drives it from a separate test process over a same-user Windows named pipe. This page explains why Graft uses an in-process design, where its scope ends, and how the controller and agent communicate.

For hands-on setup, start with [Test your first WPF app](../tutorials/test-your-first-wpf-app.md). For wire envelopes, method names, and error codes, see [Protocol and error codes](../reference/protocol-and-error-codes.md).

## Why in-process instead of UIA or DLL injection

WPF UI test tools generally read an application through one of three mechanisms.

| Approach | Examples | How it reaches controls | Tradeoffs |
| --- | --- | --- | --- |
| Out-of-process UIA over COM | FlaUI, WinAppDriver, TestStack.White, Appium (Windows) | Calls Windows UI Automation across process boundaries | Works on third-party executables without changing their build, but depends on AutomationPeer coverage and pays cross-process COM overhead on every tree walk. |
| Closed commercial in-process hooks | TestComplete | Injects proprietary per-framework adapters into the target process | Reaches framework objects directly, but locks tests to a commercial license and closed runtime hooks. |
| DLL injection | Custom `CreateRemoteThread` and `LoadLibrary` runners | Forces an unsigned or external library into a running process | Triggers endpoint security alerts, breaks on hardened processes, and runs outside the target build graph. |
| Opt-in package embedding | Graft | References `Graft.Instrumentation.Wpf` inside the app project and enables it only in `GraftTest` builds | Reads the WPF visual tree and dispatches native control APIs directly on the UI dispatcher, with zero injection and explicit compile-time and runtime gates. |

Graft trades universality for fidelity and safety. Because the agent compiles into your own test build, Graft can inspect open popups, flush the WPF dispatcher, capture same-frame screenshots and element bounds, read data-binding errors, and intercept OS dialogs with Harmony patches inside the same process.

## Scope boundaries

Graft supports WPF applications on .NET 8 and later that you own and rebuild with `Graft.Instrumentation.Wpf`.

Out of scope by design:

- Black-box testing of third-party executables whose source and build pipeline you do not control.
- Process injection into arbitrary running Windows processes.
- Off-screen or Session 0 execution for tests that rely on `SendInput` or foreground window focus.

This boundary matches web tools such as Playwright, which instrument or control an application you own rather than arbitrary desktop software.

## Two-process runtime layout

At runtime, Graft splits responsibility between a controller process and the app under test.

```mermaid
flowchart LR
  subgraph Controller["Controller process"]
    Core["Graft.Core (xUnit, NUnit, MSTest, or CLI)"]
    Mcp["Graft.McpServer (graft-mcp over stdio)"]
  end

  Pipe["Windows named pipe (same-user ACL, 4-byte length + UTF-8 JSON)"]

  subgraph App["App under test (GraftTest build, GRAFT_ENABLE=1)"]
    Agent["Graft.Instrumentation (pipe server and contracts)"]
    Wpf["Graft.Instrumentation.Wpf (visual tree, actions, capture, dialog seams)"]
  end

  Core --> Pipe
  Mcp --> Core
  Pipe --> Agent
  Agent --> Wpf
```

Both processes share `Graft.Protocol`, which defines message envelopes, method names, error codes, framing, key chord parsing, and selector weights.

Every message uses `FrameIO` framing: a 4-byte signed little-endian integer length followed by UTF-8 JSON bytes encoded by `JsonMessageCodec` (`PropertyNamingPolicy = null`, null properties omitted, `MaxDepth = 256`, default frame limit 16 MiB). The `screenshot` method appends a second raw PNG binary frame whose length equals `ScreenshotResult.ByteLength` so image bytes bypass base64 inflation on the wire.

## Launch lifecycle and session entry points

`Application.LaunchAsync` is the primary entry point. It generates a unique pipe name (`graft-<guid>`) and a 128-bit cryptographic connect token when you omit them, sets `GRAFT_ENABLE=1`, `GRAFT_PIPE_NAME`, and `GRAFT_CONNECT_TOKEN` on the child process environment, launches the app, connects to the pipe, and executes `handshake`.

```mermaid
sequenceDiagram
  participant Runner as Test runner (Graft.Core)
  participant App as App under test (Graft.Instrumentation.Wpf)
  Runner->>App: Start process with GRAFT_ENABLE=1, GRAFT_PIPE_NAME, GRAFT_CONNECT_TOKEN
  App->>App: WpfGraft.Use() registers backend and dialog patches
  App->>App: Agent.Start() opens same-user named pipe
  Runner->>App: Connect to named pipe
  Runner->>App: handshake (protocolVersion=1, token)
  App-->>Runner: ok (packageVersion, protocolVersion=1)
  Runner->>App: getTree / invoke / setValue / screenshot
  App-->>Runner: Tree snapshot, action result, or JSON + raw PNG frame
  Runner->>App: DisposeAsync (close pipe and terminate child process)
```

Graft exposes two controller types over this pipe:

- `GraftSession`, returned by `Application.LaunchAsync`, owns the child process and adds fluent queries (`GetByAutomationId`, `GetBy`, relative traversal), polling waits and assertions, single-retry self-healing, `treeDiff`, `FailureReport`, `SoftAssert`, and operation timelines.
- `AgentConnection`, returned by `Application.ConnectAsync`, exposes direct 1-to-1 wire RPC calls against an already-running process. It omits child-process ownership, polling, self-healing, `FailureReport`, and timelines. Disposing an `AgentConnection` closes only the pipe and leaves the target process running.

See [Extend custom controls and connect to running apps](../how-to/extend-custom-controls-and-connect-to-running-apps.md) when you attach to an externally launched process.

## Wire compatibility versus package version

All nine NuGet packages release in lockstep at one version string (for example `0.1.0`), so consumer test projects and apps under test should install matching versions.

On the wire, Graft does not compare semantic version strings during `handshake`. Instead, it checks the integer constant `ProtocolVersion.Current` (currently `1`). This keeps patch releases decoupled from wire negotiation while failing immediately with `protocol.versionMismatch` when an incompatible controller and agent meet. The error message reports both package versions and both protocol integers so mismatches are diagnosed on the first run.

## Related pages

- [Production safety and three-gate model](production-safety-and-three-gate-model.md) explains how the agent stays out of production binaries.
- [Visual tree, selectors, and action dispatch](visual-tree-selectors-and-action-dispatch.md) explains how queries match elements and execute actions.
- [Packages and MSBuild](../reference/packages-and-msbuild.md) lists all nine packages and MSBuild properties.
