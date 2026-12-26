# Production safety and three-gate model

Shipping an RPC pipe server or Harmony IL patches inside a production WPF application would expose an unintended control channel and pull test dependencies into customer machines. Graft prevents accidental production exposure through three independent gates across MSBuild, the C# compiler, and runtime startup.

For step-by-step project configuration, see [Configure MSBuild and keep production clean](../how-to/configure-msbuild-and-keep-production-clean.md). For package layout and MSBuild property names, see [Packages and MSBuild](../reference/packages-and-msbuild.md).

## Three independent gates

Each gate catches a different mistake. A build must pass all three before a named pipe ever opens.

```mermaid
flowchart TD
  Start["App build starts"]
  G1{"Gate 1: GraftTest == true?"}
  Stripped["Use lib/<tfm>/ stripped DLLs (no pipe, no Harmony, no Agent.Start)"]
  Swapped["Swap in grafttest/<tfm>/ DLLs + 0Harmony.dll and define GRAFT_TEST"]
  G2{"Gate 2: Analyzer GRAFT001"}
  Err["Build error GRAFT001 on Agent, WpfGraft, WpfControlActions, or WpfDialogHooks"]
  OkBuild["Compilation succeeds"]
  G3{"Gate 3: GRAFT_ENABLE == 1 and valid token?"}
  Noop["Agent.Start() returns immediately (no pipe opened)"]
  Acl["Open same-user named pipe, single client, verify GRAFT_CONNECT_TOKEN on handshake"]

  Start --> G1
  G1 -- "No (Debug, Release)" --> Stripped --> G2
  G1 -- "Yes (GraftTest=true)" --> Swapped --> OkBuild
  G2 -- "Protected API referenced without GRAFT_TEST" --> Err
  G2 -- "No protected API referenced" --> OkBuild
  OkBuild --> G3
  G3 -- "No" --> Noop
  G3 -- "Yes" --> Acl
```

## Gate 1: compile-time opt-in and MSBuild asset swap

Graft never ties test instrumentation to the `Debug` configuration. Normal `Debug` and `Release` builds omit the agent because developers frequently run or share `Debug` binaries outside an automated test runner.

Both `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` separate default and instrumented outputs inside their NuGet packages:

- `lib/<tfm>/` holds stripped `Release` assemblies. `Agent` has no `Start`, `Stop`, `Use`, or `Reset` methods, no pipe server code is compiled in, and `Graft.Instrumentation.Wpf.dll` contains only an internal marker type (`WpfInstrumentationAssembly`).
- `grafttest/<tfm>/` holds the full `GraftTest` assemblies and, for WPF, `0Harmony.dll`. `Lib.Harmony` is marked `PrivateAssets="all"` so `Release` builds never receive it as a transitive NuGet dependency or copy `0Harmony.dll` into output directories.

When the consumer sets `GraftTest=true` (directly or via `-c GraftTest`), packaged `buildTransitive/` targets (`UseGraftTestWpfAssets` and `UseGraftTestWpfReferences`, and the corresponding targets for `Graft.Instrumentation`) define `GRAFT_TEST` and replace the `lib/` compile and runtime assets with `grafttest/` assets.

Switching `GraftTest` on and off inside the same configuration used to confuse incremental builds because `GenerateBuildDependencyFile` does not track custom properties. The packaged targets therefore write `<IntermediateOutputPath>graft.test.state` and register it in `MSBuildAllProjects` so toggling the flag invalidates `*.deps.json` in both directions. Publish targets also mark the WPF assembly `CopyToPublishDirectory=Always` so an older timestamp on either DLL cannot skip replacement during incremental publish.

## Gate 2: Roslyn analyzer `GRAFT001`

Relying only on `#if GRAFT_TEST` fails silently if a developer writes a stray `Agent.Start()` call outside a guard or removes a guard during refactoring. `Graft.Instrumentation.Analyzer` closes that gap at build time and ships inside both `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` under `analyzers/dotnet/cs`.

`AgentStartRequiresGraftTestAnalyzer` checks every syntax tree that does not define `GRAFT_TEST` (it ignores configuration names and syntactic `#if` text). It emits error `GRAFT001` on any invocation, method group, delegate creation, dynamic invocation, or unresolved reference to:

- `Agent.Start`, `Agent.Stop`, `Agent.Use`, or `Agent.Reset`
- `WpfGraft.Use` or `WpfGraft.ResetForTests`
- `WpfControlActions` registration methods (`RegisterInvoke`, `RegisterSetValue`, `RegisterToggle`, `Clear`)
- `WpfDialogHooks` methods (`RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear`)

Because the analyzer inspects unresolved syntax fallback as well, referencing those members against stripped `lib/` assemblies still emits `GRAFT001` rather than only a confusing missing-member error. Expressions inside `nameof(...)` are excluded because they do not call or reference runtime code.

## Gate 3: runtime opt-in, pipe ACL, and token handshake

Even when an app is compiled with `GraftTest=true`, `Agent.Start()` returns immediately without creating a pipe unless `GRAFT_ENABLE` equals `1`. This prevents accidental listeners if a QA build is launched manually by an engineer.

When `GRAFT_ENABLE=1` is set:

1. `Agent.Start()` requires non-blank values in both `GRAFT_PIPE_NAME` and `GRAFT_CONNECT_TOKEN`. It throws `InvalidOperationException` if either is empty so a blank token can never weaken the handshake.
2. The pipe server binds with a Windows access control list (ACL) restricted to the current user SID. Other local users cannot connect.
3. The server accepts one client at a time. Reconnecting with a fresh `handshake` is permitted after the previous client disconnects.
4. No method other than `handshake` executes until the client presents the matching `GRAFT_CONNECT_TOKEN` and `ProtocolVersion.Current`. Failures return `handshake.rejected` or `protocol.versionMismatch`.

`Application.LaunchAsync` generates a random 128-bit hexadecimal token using `RandomNumberGenerator.GetHexString(32, lowercase: true)` on every launch so parallel or sequential test runs never share a static secret.

## Additional boundary for MCP and secrets

When an LLM drives Graft through `Graft.McpServer` (`graft-mcp`), the controller treats caller-supplied paths as half-trusted. `McpPathPolicy` resolves relative paths against the server working directory, follows symbolic links up to 32 hops (`MaxLinkHops`), blocks Windows device prefixes (`\\?\` and `\\.\`) and NTFS alternate data streams, and rejects any path outside `GRAFT_MCP_ALLOWED_ROOTS` (which defaults to the working directory). Setting `GRAFT_MCP_ALLOW_ANY_PATH=1` opts out explicitly.

Secret input protection operates across `Graft.Core`, `Graft.Instrumentation`, and `Graft.McpServer`:

- `LaunchEnvironment` forbids blank keys, null values, case-insensitive duplicates, and reserved agent variables (`GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, `GRAFT_CONNECT_TOKEN`), and environment values are omitted from logs and failure reports.
- Passing `redact: true` to `SetValueAsync`, `SendKeysAsync`, `TypeHumanAsync`, `PasteAsync`, or `SetCellValueAsync` replaces the text with `[redacted]` (`OperationLog.RedactedValue`) in logs, timelines, failure reports, and MCP responses.
- `PasswordBox` targets are redacted automatically even when `redact` is `false`.

## Related pages

- [Configure MSBuild and keep production clean](../how-to/configure-msbuild-and-keep-production-clean.md) walks through verifying `Release` outputs contain no `0Harmony.dll`.
- [MCP server reference](../reference/mcp-server.md) documents `McpPathPolicy` and redaction rules across all 82 tools.
- [Instrumentation API](../reference/instrumentation-api.md) lists all `GRAFT_TEST`-gated types and methods.
