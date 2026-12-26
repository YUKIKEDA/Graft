# Packages and MSBuild

Graft publishes nine NuGet packages in lockstep at version `0.1.0` under the [MIT License](https://github.com/YUKIKEDA/Graft/blob/main/LICENSE). This page lists each package, the MSBuild properties and targets that control `GRAFT_TEST` builds, analyzer rule `GRAFT001`, and all environment variables across the packages.

See [Documentation home](../README.md) for the documentation index and [Protocol and error codes](protocol-and-error-codes.md) for the wire contract shared by the controller and agent.

## Packages

Every library package enables nullable reference types, emits XML documentation, includes deterministic sources, and packs symbols as `.snupkg` unless noted otherwise.

| Package ID | Target frameworks | Package kind | Symbols (`.snupkg`) | Project and key dependencies | Role |
| --- | --- | --- | --- | --- | --- |
| `Graft.Protocol` | `net8.0`, `net10.0` | Library | Yes | None | Wire message envelopes, method names, error codes, framing, key chord parsing, and selector scoring. |
| `Graft.Core` | `net8.0`, `net10.0` | Library | Yes | `Graft.Protocol` | Framework-independent controller SDK for launching apps, querying elements, running scenarios, and comparing PNG baselines. |
| `Graft.Docs` | `net8.0`, `net10.0` | Library | Yes | `Graft.Core` | Pure-managed screenshot annotation builder, SVG overlay renderer, and sidecar JSON model. |
| `Graft.Docs.Skia` | `net8.0`, `net10.0` | Library | Yes | `Graft.Docs`, `SkiaSharp`, `SkiaSharp.NativeAssets.Win32`, `SkiaSharp.NativeAssets.Linux` | Optional SkiaSharp renderer that produces baked PNG output with pixel-level redaction and CJK font fallback. |
| `Graft.Instrumentation` | `net8.0`, `net10.0` | Library with `buildTransitive/` and analyzer | Yes | `Graft.Protocol`, embedded `Graft.Instrumentation.Analyzer` | Shared in-process agent core, named pipe server, and dialog hooks. |
| `Graft.Instrumentation.Analyzer` | `netstandard2.0` | Roslyn analyzer (`DevelopmentDependency`) | No (`IncludeBuildOutput=false`) | `Microsoft.CodeAnalysis.CSharp` (`PrivateAssets="all"`) | Ships `GRAFT001` under `analyzers/dotnet/cs`. |
| `Graft.Instrumentation.Wpf` | `net8.0-windows`, `net10.0-windows` | WPF library (`UseWPF=true`) with `buildTransitive/` and analyzer | Yes | `Graft.Instrumentation`, private `Lib.Harmony`, embedded `Graft.Instrumentation.Analyzer` | WPF adapter for the in-process agent, visual tree walker, screenshot capture, and Harmony dialog patches. |
| `Graft.McpServer` | `net8.0` (`RollForward=Major`) | .NET tool (`PackAsTool=true`, command `graft-mcp`) | No | `Graft.Core`, `Graft.Docs`, `Microsoft.Extensions.Hosting`, `ModelContextProtocol` | Model Context Protocol host over stdio transport. |
| `Graft.TestUtilities` | `net8.0`, `net10.0` | Library | Yes | `Graft.Core`, `xunit.extensibility.core` | xUnit fixture helpers for running launched-app tests serially per collection. |

For API details of each library, see [Core API](core-api.md), [Instrumentation API](instrumentation-api.md), [Documentation annotation API](docs-annotation-api.md), and [MCP server](mcp-server.md).

## Versioning and protocol compatibility

All nine packages share the lockstep version `0.1.0`. Before `1.0.0`, minor releases may break public APIs.

Always install matching versions of `Graft.Core`, `Graft.Instrumentation`, and `Graft.Instrumentation.Wpf`. During session startup, the controller and agent compare `ProtocolVersion.Current` (currently `1`). A mismatch terminates the `handshake` call with error code `protocol.versionMismatch`. See [Protocol and error codes](protocol-and-error-codes.md) for the full handshake contract.

## MSBuild properties and symbols

Normal `Debug` and `Release` builds do not enable the in-process agent. You must opt in explicitly with `GraftTest` or the `GraftTest` configuration.

| Name | Kind | Default | Behavior |
| --- | --- | --- | --- |
| `Configuration` | MSBuild property | SDK default (`Debug`) | When set to `GraftTest` and `GraftTest` is empty, packaged `.props` files set `GraftTest` to `true`. `Debug` and `Release` never set `GraftTest`. |
| `GraftTest` | MSBuild property | Empty (disabled) | When set to `true`, packaged `.targets` files define `GRAFT_TEST` and swap the `lib/` DLLs for the instrumented `grafttest/` DLLs. |
| `GRAFT_TEST` | Preprocessor symbol | Undefined | Added to `DefineConstants` when `GraftTest` equals `true`. Gates compiled agent APIs and satisfies `GRAFT001`. |
| `GraftEmbedAnalyzer` | Internal MSBuild property | `true` in `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` | Controls packing `Graft.Instrumentation.Analyzer.dll` into `analyzers/dotnet/cs` inside those two NuGet packages. |
| `_GraftInstrumentationTestTfm` | Internal MSBuild property | `net10.0` for `TargetFrameworkVersion >= 10.0`, else `net8.0` | Selects the `grafttest/` subfolder for `Graft.Instrumentation`. |
| `_GraftWpfTestTfm` | Internal MSBuild property | `net10.0-windows` for `TargetFrameworkVersion >= 10.0`, else `net8.0-windows` | Selects the `grafttest/` subfolder for `Graft.Instrumentation.Wpf`. |

Opt in from a consumer `.csproj` with a conditional property group.

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
	<GraftTest>true</GraftTest>
</PropertyGroup>
```

You can also opt in from the command line without changing the project file.

```powershell
dotnet build -p:GraftTest=true
dotnet build -c GraftTest
```

## Package asset layout and swap behavior

Both `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship a stripped assembly in `lib/` and an instrumented assembly in `grafttest/`. NuGet consumes `lib/` by default so `Release` builds omit agent code, pipe servers, Harmony patches, and `0Harmony.dll`.

| Package | `lib/` contents (default builds) | `grafttest/` contents (`GraftTest=true`) |
| --- | --- | --- |
| `Graft.Instrumentation` | Stripped `Graft.Instrumentation.dll` without `Agent.Start` or pipe server logic | `grafttest/net8.0/Graft.Instrumentation.dll` and `grafttest/net10.0/Graft.Instrumentation.dll` |
| `Graft.Instrumentation.Wpf` | Stripped `Graft.Instrumentation.Wpf.dll` containing only the internal marker type `WpfInstrumentationAssembly` | `grafttest/net8.0-windows/` and `grafttest/net10.0-windows/`, each with `Graft.Instrumentation.Wpf.dll` and `0Harmony.dll` |

`Lib.Harmony` is declared with `PrivateAssets="all"` in `Graft.Instrumentation.Wpf.csproj`, so consumer `Release` builds never receive `Lib.Harmony` as a transitive NuGet dependency or copy `0Harmony.dll` to output.

```mermaid
flowchart TD
	Start["Consumer build starts"]
	Check{"GraftTest == true?"}
	Lib["Use lib/<tfm>/ stripped DLLs (no agent, no 0Harmony.dll)"]
	Swap["UseGraftTest* targets swap in grafttest/<tfm>/ DLLs and 0Harmony.dll"]
	Define["Define GRAFT_TEST in DefineConstants"]
	State["Write graft.test.state to invalidate *.deps.json"]

	Start --> Check
	Check -- "No (Debug, Release)" --> Lib --> State
	Check -- "Yes (GraftTest=true)" --> Define --> Swap --> State
```

### Packaged MSBuild files

The repository source files are renamed when packed into `buildTransitive/` so NuGet imports them automatically for direct and transitive consumers.

| Package | Source path | Package path |
| --- | --- | --- |
| `Graft.Instrumentation` | `src/Graft.Instrumentation/build/Graft.Instrumentation.props` | `buildTransitive/Graft.Instrumentation.props` |
| `Graft.Instrumentation` | `src/Graft.Instrumentation/build/Graft.Instrumentation.targets` | `buildTransitive/Graft.Instrumentation.targets` |
| `Graft.Instrumentation.Wpf` | `src/Graft.Instrumentation.Wpf/build/Graft.props` | `buildTransitive/Graft.Instrumentation.Wpf.props` |
| `Graft.Instrumentation.Wpf` | `src/Graft.Instrumentation.Wpf/build/Graft.targets` | `buildTransitive/Graft.Instrumentation.Wpf.targets` |

Within the Graft repository itself, `Graft.Instrumentation.csproj` and `Graft.Instrumentation.Wpf.csproj` import `src/Graft.Instrumentation/build/GraftAgent.props` directly so local builds apply the same `Configuration=GraftTest` and `GRAFT_TEST` rules.

### Swap and invalidation targets

The packaged `.targets` files define the following MSBuild targets.

| Target | Package | Scheduling | Behavior |
| --- | --- | --- | --- |
| `UseGraftTestWpfAssets` | `Graft.Instrumentation.Wpf` | `AfterTargets="ResolvePackageAssets"` | Removes the `lib/` runtime entry from `RuntimeCopyLocalItems`, adds `grafttest/<tfm>/Graft.Instrumentation.Wpf.dll`, and adds `0Harmony.dll` when present. |
| `UseGraftTestWpfReferences` | `Graft.Instrumentation.Wpf` | `BeforeTargets="ResolveAssemblyReferences"` | Replaces the compile-time `Reference` entry with `grafttest/<tfm>/Graft.Instrumentation.Wpf.dll` (`Private="false"`). |
| `_WriteGraftWpfTestState` | `Graft.Instrumentation.Wpf` | `BeforeTargets="GenerateBuildDependencyFile;GeneratePublishDependencyFile"` | Writes `true` or `false` to `<IntermediateOutputPath>graft.test.state` and adds the file to `MSBuildAllProjects` so toggling `GraftTest` invalidates `*.deps.json` in both directions. |
| `_ForceGraftWpfPublishCopy` | `Graft.Instrumentation.Wpf` | `AfterTargets="ComputeResolvedFilesToPublishList"`, `BeforeTargets="_ComputeResolvedFilesToPublishTypes"` | Sets `CopyToPublishDirectory` to `Always` on `Graft.Instrumentation.Wpf.dll` so incremental publish does not skip a swapped DLL with an older timestamp. |
| `PassGraftTestToInstrumentation` | `Graft.Instrumentation.Wpf` | `DependsOnTargets="IncludeTransitiveProjectReferences"`, `BeforeTargets="AssignProjectConfiguration"` | Runs when `GraftTest` equals `true` and `ProjectAssetsFile` exists. Appends `Configuration=GraftTest` to `AdditionalProperties` on direct and transitive `ProjectReference` items whose filename is `Graft.Instrumentation` or `Graft.Instrumentation.Wpf`. |
| `UseGraftTestInstrumentationAssets` | `Graft.Instrumentation` | `AfterTargets="ResolvePackageAssets"` | Replaces the `lib/` runtime entry in `RuntimeCopyLocalItems` with `grafttest/<tfm>/Graft.Instrumentation.dll`. |
| `UseGraftTestInstrumentationReferences` | `Graft.Instrumentation` | `BeforeTargets="ResolveAssemblyReferences"` | Replaces the compile-time `Reference` entry with `grafttest/<tfm>/Graft.Instrumentation.dll` (`Private="false"`). |
| `_WriteGraftInstrumentationTestState` | `Graft.Instrumentation` | `BeforeTargets="GenerateBuildDependencyFile;GeneratePublishDependencyFile"` | Writes `true` or `false` to `<IntermediateOutputPath>graft.test.state` and adds it to `MSBuildAllProjects` to invalidate `*.deps.json`. |
| `_ForceGraftInstrumentationPublishCopy` | `Graft.Instrumentation` | `AfterTargets="ComputeResolvedFilesToPublishList"`, `BeforeTargets="_ComputeResolvedFilesToPublishTypes"` | Sets `CopyToPublishDirectory` to `Always` on `Graft.Instrumentation.dll` for incremental publish correctness. |

### `ProjectReference` forwarding

A non-global `<GraftTest>true</GraftTest>` property inside a consumer `.csproj` does not propagate to referenced projects automatically. `PassGraftTestToInstrumentation` handles this for NuGet consumers that also hold direct or transitive `ProjectReference` items to `Graft.Instrumentation` or `Graft.Instrumentation.Wpf` by setting `AdditionalProperties` to `Configuration=GraftTest`.

Inside `Graft.Instrumentation.Wpf.csproj`, the `ProjectReference` to `Graft.Instrumentation.csproj` also passes `Configuration=GraftTest` when `GraftTest` equals `true` or `Configuration` equals `GraftTest`. That keeps solution builds from mapping the WPF adapter to `GraftTest` while leaving `Graft.Instrumentation` on `Debug`.

When you build in the Graft repository with a direct `ProjectReference` to `Graft.Instrumentation.Wpf`, NuGet `buildTransitive/` targets are not imported. Root `Directory.Build.targets` attaches `Graft.Instrumentation.Analyzer` via `AddGraft001Analyzer` (`BeforeTargets="AssignProjectConfiguration"`), and packs the analyzer DLL into `analyzers/dotnet/cs` via `IncludeGraftAnalyzerInPackage` when `GraftEmbedAnalyzer` equals `true`.

## Analyzer rule `GRAFT001`

`Graft.Instrumentation.Analyzer` ships the Roslyn analyzer `AgentStartRequiresGraftTestAnalyzer`. Both `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` embed the analyzer under `analyzers/dotnet/cs`, so NuGet consumers receive `GRAFT001` without referencing the analyzer package separately.

| Field | Value |
| --- | --- |
| Rule ID | `GRAFT001` |
| Title | `Graft instrumentation API requires GRAFT_TEST` |
| Category | `Graft.Safety` |
| Default severity | `Error` |
| Enabled by default | `true` |
| Message format | `{0} requires the GRAFT_TEST preprocessor symbol. Enable GraftTest=true (or define GRAFT_TEST) for builds that reference it.` |

The analyzer checks only whether the syntax tree containing the diagnostic node defines the `GRAFT_TEST` preprocessor symbol. It does not inspect MSBuild configuration names or parse `#if` conditions syntactically. Calls, method-group references, delegate bindings, and dynamic invocations against protected APIs report `GRAFT001`, including unresolved references compiled against stripped non-`GraftTest` assemblies. Expressions inside `nameof(...)` are excluded.

| Protected type | Protected methods |
| --- | --- |
| `Graft.Instrumentation.Agent` | `Start`, `Stop`, `Use`, `Reset` |
| `Graft.Instrumentation.Wpf.WpfGraft` | `Use`, `ResetForTests` |
| `Graft.Instrumentation.Wpf.WpfControlActions` | All methods when resolved (`RegisterInvoke`, `RegisterSetValue`, `RegisterToggle`, `Clear` for unresolved stripped references) |
| `Graft.Instrumentation.Wpf.WpfDialogHooks` | `RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear` |

## Environment variables

Graft reads six environment variables across the agent, controller, and MCP server.

| Variable | Defining constant | Accepted values | Default | Component | Behavior |
| --- | --- | --- | --- | --- | --- |
| `GRAFT_ENABLE` | `GraftEnvironmentNames.Enable` | `1` | Unset (disabled) | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | `Agent.Start` returns without opening a named pipe unless this variable equals `1` (ordinal comparison). |
| `GRAFT_PIPE_NAME` | `GraftEnvironmentNames.PipeName` | Non-empty pipe name string | Unset | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | Named pipe name the agent listens on. `Agent.Start` throws `InvalidOperationException` if unset or whitespace when `GRAFT_ENABLE=1`. |
| `GRAFT_CONNECT_TOKEN` | `GraftEnvironmentNames.ConnectToken` | Non-empty secret string | Unset | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | Token required during the `handshake` call. `Agent.Start` throws `InvalidOperationException` if unset or whitespace when `GRAFT_ENABLE=1`. |
| `GRAFT_UPDATE_SNAPSHOTS` | `ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable` | `1` or `true` (case-insensitive) | Unset (compare only) | `Graft.Core` | When set, `ExpectScreenshotAsync` creates or overwrites the baseline PNG instead of failing on mismatch. |
| `GRAFT_MCP_ALLOWED_ROOTS` | `McpPathPolicy.AllowedRootsEnvironmentVariable` | Directory paths separated by `Path.PathSeparator` (`;` on Windows) | MCP server current working directory | `Graft.McpServer` | Restricts app launch paths, scenario files, screenshot outputs, baseline paths, drop paths, and armed dialog paths to canonical paths under these roots. Throws `GraftException` (`action.failed`) if set to an empty or whitespace-only list. |
| `GRAFT_MCP_ALLOW_ANY_PATH` | `McpPathPolicy.AllowAnyPathEnvironmentVariable` | `1` | Unset (confinement enabled) | `Graft.McpServer` | Disables allowed-root path confinement when equal to `1`. Windows device paths (`\\?\`, `\\.\`) and NTFS alternate data streams are still rejected. |

## Minimal launch example

The compiled snippet below demonstrates launching an app under test built with `GraftTest=true` and invoking a control through `Graft.Core`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/ReferenceSnippets.cs#launch-basic -->
```csharp
await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = appPath,
        Configuration = LaunchOptions.DefaultConfiguration,
        Timeout = TimeSpan.FromSeconds(60),
    }
);

await app.GetByAutomationId("SampleButton").InvokeAsync();
await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");
```
