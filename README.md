English | [日本語](README.ja.md)

# Graft — In-process UI testing for WPF

[![CI](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml/badge.svg)](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

In-process GUI end-to-end tests for WPF.

Graft embeds an agent in the app under test and reads the visual tree directly. It does not walk UI Automation (UIA) over COM the way FlaUI does. The goal is TestComplete-style Open Applications accuracy, limited to apps you own.

> **Status:** WPF on .NET 8+ works. Packages are **0.1.0** (pre-1.0; the public API may break). Publish to NuGet.org happens on a `v*` tag. Until the first tag is pushed, a `ProjectReference` in this repository works too.

## Why in-process

| Tool                                                      | Access                                   | Target                                     |
| --------------------------------------------------------- | ---------------------------------------- | ------------------------------------------ |
| FlaUI / WinAppDriver / TestStack.White / Appium (Windows) | UIA (COM) wrapper                        | General Windows                            |
| TestComplete                                              | Per-framework in-process access (closed) | Commercial, many frameworks                |
| **Graft**                                                 | Embedded in the app under test           | **Your WPF apps, aimed at OSS**            |

Black-box tests of a third-party exe are out of scope. The stance is the same as Playwright testing your own web app.

Graft does not inject a process (`CreateRemoteThread` + `LoadLibrary`). The app references the test package and opens a named pipe at startup.

## Requirements

- Windows (an interactive desktop session)
- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- Do not lock the screen during UI tests (Session 0 and an off-screen-only mode are not supported)

## Try it in this repository

```powershell
dotnet tool restore
dotnet build Graft.slnx

# Canonical usage example (multi-flow E2E + contracts)
dotnet test tests/sample-apps/SampleWpfApp.Tests

# Optional FlaUI comparison mirror (interactive desktop required)
dotnet test tests/sample-apps/SampleWpfApp.FlaUI.Tests

# Full solution. SendInput flakes when apps launch in parallel, so -m:1 is required
dotnet test Graft.slnx -m:1
```

Samples:

| Project                                       | Role                                                                                    |
| --------------------------------------------- | --------------------------------------------------------------------------------------- |
| `tests/sample-apps/SampleApp.Core`            | Shared domain models, deterministic surrogate solver, CSV codec, and JSONL IPC DTOs     |
| `tests/sample-apps/SampleCliApp`              | External solver CLI (JSONL streaming, cancellation, simulated failure, grandchild mode) |
| `tests/sample-apps/SampleWpfApp`              | Production-grade Surrogate AI Workbench (WPF-UI, AvalonDock, ScottPlot, Helix, WebView2, `HwndHost`) |
| `tests/sample-apps/SampleWpfApp.Tests`        | 6-flow E2E suite, contract tests, and Core/CLI tests (**canonical way to write tests**) |
| `tests/sample-apps/SampleWpfApp.FlaUI.Tests`  | FlaUI (UIA3) mirror for supported workflows                                             |

The API notes are in [`docs/graft-core.md`](docs/graft-core.md).

## Embed Graft in your app

Two sides:

| Side           | Reference                   | What it does                                       |
| -------------- | --------------------------- | -------------------------------------------------- |
| App under test | `Graft.Instrumentation.Wpf` | Starts the agent only when `GRAFT_TEST` is defined |
| E2E project    | `Graft.Core` only           | Drives the app with `Application.LaunchAsync`      |

Published packages share **one version** (pair `Graft.Core` 0.1.0 with `Graft.Instrumentation.Wpf` 0.1.0). Wire compatibility is the integer `ProtocolVersion.Current`, separate from the NuGet version. A mismatch throws `protocol.versionMismatch`. The message includes both package versions and both protocol versions.

| Package                          | Who references it                                                                                                               |
| -------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| `Graft.Instrumentation.Wpf`      | The app under test. Brings `Graft.Instrumentation` and `Graft.Protocol`. The GRAFT001 DLL is packed under `analyzers/dotnet/cs` |
| `Graft.Instrumentation`          | A dependency of the WPF package. A direct reference still includes GRAFT001                                                     |
| `Graft.Instrumentation.Analyzer` | Packed on its own. Apps get it through the packages above                                                                       |
| `Graft.Protocol`                 | Shared wire protocol and tree schema. Referenced automatically by `Graft.Core` and `Graft.Instrumentation.Wpf`                  |
| `Graft.Core`                     | Tests. `Graft.Protocol` comes as a dependency                                                                                   |
| `Graft.TestUtilities`            | Tests (optional). Shared xUnit fixture                                                                                          |
| `Graft.McpServer`                | Packed as the `graft-mcp` .NET tool (`IncludeSymbols=false`) for LLM or agent clients over stdio                                |

```powershell
dotnet add package Graft.Instrumentation.Wpf --version 0.1.0
dotnet add package Graft.Core --version 0.1.0
```

NuGet `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship stripped `Release` assemblies under `lib/` with no agent or Harmony patches (`Lib.Harmony` is `PrivateAssets="all"`). The `GraftTest` assemblies and `0Harmony.dll` are bundled under `grafttest/<tfm>/` and swapped in by `buildTransitive` targets only when `GraftTest=true`. The caller's `#if GRAFT_TEST` and GRAFT001 still follow the consuming project's symbol. A `ProjectReference` in this repository does not put the agent in Debug or Release output. References that need the agent use `Configuration=GraftTest`.

### 1. App under test (WPF)

A NuGet `PackageReference` imports props and targets. A direct reference in this repository looks like this:

```xml
<Import Project="path\to\src\Graft.Instrumentation.Wpf\build\Graft.props" />

<PropertyGroup>
  <TargetFramework>net8.0-windows</TargetFramework>
  <UseWPF>true</UseWPF>
</PropertyGroup>

<ItemGroup>
  <ProjectReference Include="path\to\src\Graft.Instrumentation.Wpf\Graft.Instrumentation.Wpf.csproj" />
</ItemGroup>

<Import Project="path\to\src\Graft.Instrumentation.Wpf\build\Graft.targets" />
```

Startup (`App.xaml.cs` or the same place):

```csharp
protected override void OnStartup(StartupEventArgs e)
{
    base.OnStartup(e);

#if GRAFT_TEST
    Graft.Instrumentation.Wpf.WpfGraft.Use();
    Graft.Instrumentation.Agent.Start();
#endif
}

protected override void OnExit(ExitEventArgs e)
{
#if GRAFT_TEST
    Graft.Instrumentation.Agent.Stop();
#endif
    base.OnExit(e);
}
```

For a type the built-in map does not know, such as a commercial control, register an action with `WpfControlActions`. A handler that returns `true` finishes the action. `false` continues with native, then Peer, then SendInput. The most specific registered type wins. Graft does not ship Telerik, DevExpress, or Syncfusion implementations.

```csharp
#if GRAFT_TEST
Graft.Instrumentation.Wpf.WpfControlActions.RegisterInvoke<MyVendorGrid>(grid =>
{
    grid.CommitEdit();
    return true;
});
#endif
```

Enable it:

```powershell
dotnet build -p:GraftTest=true
# or the sample convenience configuration
dotnet build -c GraftTest
```

`GRAFT_TEST` is defined on the app and on `Graft.Instrumentation` / `Graft.Instrumentation.Wpf` only when `GraftTest=true` (or `-c GraftTest`). Debug and Release references do not include `Agent.Start`, the pipe server, or the WPF Harmony patches. Calling or referencing `Agent.Start`, `WpfGraft.Use`, or `WpfControlActions` (including delegate references) in a compile that lacks `GRAFT_TEST` is analyzer error **GRAFT001**. There is no automatic tie to the Debug configuration.

At run time the pipe stays down unless `GRAFT_ENABLE=1`. `Application.LaunchAsync` sets that variable, including the pipe name and token.

### 2. Test side

The test project references only `Graft.Core`.

```csharp
using Graft.Core;

await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = @"path\to\YourApp.csproj",
        Configuration = "GraftTest",
        Timeout = TimeSpan.FromSeconds(60),
    }
);

await app.GetByAutomationId("SampleButton").InvokeAsync();
await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");
```

A `.csproj` in `AppPath` launches the equivalent of `dotnet run -c GraftTest`. An exe path works too.

### Connect to an already-running process

`Application.LaunchAsync` is the main path. Use `Application.ConnectAsync` when the target process is already running with the agent enabled and you know its pipe name and connect token (for example, when another launcher started the app).

Start the app (built with `GraftTest=true` or `-c GraftTest`) with these environment variables:

```powershell
$env:GRAFT_ENABLE = "1"
$env:GRAFT_PIPE_NAME = "my-app-pipe"
$env:GRAFT_CONNECT_TOKEN = "your-secret-token"
```

Then connect from the test project:

```csharp
using Graft.Core;

await using var connection = await Application.ConnectAsync(
    pipeName: "my-app-pipe",
    token: "your-secret-token",
    timeout: TimeSpan.FromSeconds(10)
);

var tree = await connection.GetTreeAsync();
await connection.InvokeAsync("SampleButton");
```

`ConnectAsync` returns `AgentConnection` (the low-level RPC surface), not `GraftSession`. It does not include `GetBy*`, Wait/Expect polling, self-heal, `treeDiff`, `SoftAssert`, or `Timeline`. The agent accepts one client at a time (same-user ACL), and reconnecting with Handshake is allowed after the previous client disconnects. Disposing `AgentConnection` closes only the pipe; it does not stop the target process.

## Common actions

```csharp
// Find (including relational narrowing)
app.GetByAutomationId("SaveButton");
app.GetByName("OK");
app.GetByControlType("Button");
app.GetByControlType("ListBoxItem").HasText("Buy milk").ChildByName("Delete");

// Act
await app.GetByAutomationId("NameBox").SetValueAsync("hello");
await app.GetByAutomationId("AgreeCheck").ToggleAsync();
await app.GetByAutomationId("ItemList").SelectAsync(0);
await app.GetByAutomationId("ItemList").SelectAsync("Display Name");
await app.GetByAutomationId("FileMenu").SelectMenuAsync("id1/id2/leaf");

// A modal. A plain InvokeAsync that calls ShowDialog can hang
var detail = await app.GetByAutomationId("AddButton").InvokeOpeningWindowAsync();

// OS dialogs stay the app's normal API. The test arms them
await app.ArmOpenFileAsync(@"C:\data\import.json");
_ = await app.GetByAutomationId("ImportButton")
    .InvokeOpeningWindowAsync(waitForNewWindow: false);

// Expect
await app.GetByAutomationId("StatusText").ExpectNameAsync("Saved");
await app.GetByControlType("ListBoxItem").ExpectCountAsync(3);
await app.GetByAutomationId("Row").WaitForAsync();
var toast = await app.GetByAutomationId("ToastBanner").WaitForTransientAsync();
await app.WaitForWindowAsync(automationId: "Main");
await app.ExpectScreenshotAsync(@"baselines\main.png");
```

Default timeouts are 5 seconds before an action, 10 seconds for Expect, and 30 seconds for launch plus handshake (`LaunchOptions` / `WaitOptions` override them).

On failure, `GraftException.Report` carries the step, expected value, selector, recent actions, tree, and a screenshot reference. When a previous action succeeded, it also carries `treeDiff` (added, removed, and changed). Set `GraftSession.IncludeTreeDiff = false` to omit it. If selector resolution fails, Graft retries once only when a trusted alternative exists.

Use `SoftAssert` to collect several Expect results in one run. `Check` stores only `GraftException`. Disposing the scope throws `expect.failed` once. The aggregate report's `failures` holds each `FailureReport`. Outside `Check`, the first failure still stops the test.

```csharp
await using (var soft = app.SoftAssert())
{
    await soft.Check(app.GetByAutomationId("StatusText").ExpectNameAsync("Saved"));
    await soft.Check(app.GetByAutomationId("CountText").ExpectNameAsync("1"));
}
```

`SetValueAsync` and `SendKeysAsync` do not wait between characters. Use `TypeHumanAsync` when a debounce must run during typing. It sends one Unicode scalar at a time and waits only between scalars. The wait is off the UI thread, so a `TextChanged` timer can run between characters. It does not clear existing text.

```csharp
await app.GetByAutomationId("SearchBox").TypeHumanAsync("tokyo", TimeSpan.FromMilliseconds(40));
```

For smooth cursor trajectories, dwell presses, or stepped scrolling without blocking the UI thread, use the human-paced mouse actions: `MoveHumanAsync`, `ClickHumanAsync`, `DoubleClickHumanAsync`, `DragHumanAsync`, and `WheelHumanAsync`. Immediate mouse actions (`InvokeAsync`, `RightClickAsync`, `DoubleClickAsync`, `HoverAsync`, `DragAsync`, `ClickAtAsync`, `WheelAsync`) stay unchanged.

To test WPF `AllowDrop="True"` targets receiving `DataFormats.FileDrop` without driving Windows Explorer, call `DropFilesAsync(paths)` (Scenario `dropFiles`, MCP `graft_drop_files` with `McpPathPolicy` confinement).

To paste text in-process via the clipboard without `SendInput` or foreground window focus, call `PasteAsync(text, options?)` (Scenario `paste`, MCP `graft_paste`). The previous clipboard contents are restored by default (`PasteOptions.RestoreClipboard = true`), and `PasswordBox` targets or `Redact = true` mask the pasted text in logs, timelines, failure reports, and MCP output.

### Action timeline (optional)

```csharp
Timeline = new TimelineOptions
{
    OutputDirectory = timelineDir,
    Retention = TimelineRetention.Always, // or OnFailure
}
```

After dispose, Graft writes `index.html` and `frames/*.png`.

## Architecture

```
[Graft.Core / Graft.McpServer]
   │  named pipe (same-user ACL)
   │  4-byte length prefix + JSON
   ▼
[inside the app: Graft.Instrumentation.Wpf]
   ├─ visual tree walker
   ├─ native API → Peer → SendInput
   └─ pipe server (only when GRAFT_ENABLE=1)
```

Three gates keep the agent out of production:

1. **Compile time:** `Agent.Start`, `WpfGraft.Use`, and `WpfControlActions` do not exist outside `GRAFT_TEST`
2. **Analyzer:** calling or referencing `Agent.Start`, `WpfGraft.Use`, or `WpfControlActions` (including delegate references) without `GRAFT_TEST` is GRAFT001 (error)
3. **Run time:** the pipe stays down unless `GRAFT_ENABLE=1`

### Known limits

- **Under general `HwndHost` (non-WebView2):** the walker follows the WPF visual tree, so WinForms and native Win32 child windows hosted in an `HwndHost` remain visible only as the host element. `WebView2` (`Microsoft.Web.WebView2.Wpf.WebView2`) is supported via reflection-based in-process CDP for DOM subtree merging in `getTree` and basic `invoke` / `setValue` actions when `CoreWebView2` is initialized.
- **SendInput actions:** they inject input into a real desktop, so they need an interactive session and flake when several apps launch in parallel. A run that crosses test projects needs `-m:1`. Inside one test project, a `Graft.TestUtilities` collection can serialize the tests (below).

Shape for a test project that references `Graft.Core` and `Graft.TestUtilities`. Put the `CollectionDefinition` in the test assembly.

```csharp
public sealed class TodoAppFixture : Graft.TestUtilities.GraftAppFixture
{
    protected override Graft.Core.LaunchOptions CreateLaunchOptions() => new()
    {
        AppPath = @"path\to\App.csproj",
        Configuration = "GraftTest",
    };
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TodoAppCollection : ICollectionFixture<TodoAppFixture>
{
    public const string Name = "TodoApp";
}

[Collection(TodoAppCollection.Name)]
public sealed class TodoTests
{
    private readonly Graft.Core.GraftSession _session;

    public TodoTests(TodoAppFixture fixture) => _session = fixture.Session;
}
```

## Other entry points

The same internal action model also backs:

| Entry         | Where                                                                   | Use                                                                                                                   |
| ------------- | ----------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------- |
| Scenario JSON | `ScenarioJson.ParseFile` → `ScenarioRunner.RunAsync`                    | Declarative scenario (supports `group` step blocks). Contract: [`docs/scenario.schema.json`](docs/scenario.schema.json) |
| MCP           | `Graft.McpServer` (`graft-mcp` .NET tool, `src/Graft.McpServer`, stdio) | For an LLM or agent. Atomic tools such as `graft_launch`, `graft_get_diagnostics`, and `graft_advance_time`           |

The MCP server treats the caller (the LLM) as half-trusted. File paths it receives (the `appPath` and `workingDirectory` to launch, `launch.workingDirectory` in a scenario, a scenario file to read, a screenshot destination, `expectScreenshot` baseline and diff directories, and dialog arm paths) must stay **under an allowed root**. The default root is the server's working directory. Add roots with `GRAFT_MCP_ALLOWED_ROOTS` (separated by `Path.PathSeparator`). Set `GRAFT_MCP_ALLOW_ANY_PATH=1` on the server to turn the limit off.

## Repository layout

```
src/
  Graft.Instrumentation/         shared agent (pipe, input, contracts)
  Graft.Instrumentation.Wpf/     WPF adapter + Graft.props/targets
  Graft.Instrumentation.Analyzer GRAFT001
  Graft.Protocol/                shared wire and tree schema
  Graft.Core/                    launch, selectors, Wait/Expect, scenario
  Graft.TestUtilities/           shared xUnit app fixture
  Graft.McpServer/               MCP host (stdio; graft-mcp .NET tool)
tests/sample-apps/               SampleApp.Core / SampleCliApp / SampleWpfApp (+ .Tests / .FlaUI.Tests)
tools/Graft.SmokeClient/         manual Handshake + GetTree check
```

The design source is [`docs/design.md`](docs/design.md). The WPF gap matrix is [`docs/competitive-gap.md`](docs/competitive-gap.md).

## Development

```powershell
dotnet tool restore
dotnet csharpier format .
dotnet build Graft.slnx
dotnet test Graft.slnx -m:1
```

- Formatter: CSharpier
- Commits: Conventional Commits (`type(scope): subject`, subject in English)
- Public API under `src/` needs XML docs
- Test Fact / Theory methods need `summary` + `remarks` (Preconditions / Steps / Expected)
- How to contribute: [CONTRIBUTING.md](CONTRIBUTING.md)

### CI

The **CI** workflow (`windows-latest`) checks format, builds, and runs tests that do not launch an app. Full-solution E2E that uses SendInput needs an interactive Windows session, so the **UI** workflow runs on `main` only when a self-hosted runner is available (it does not run on a fork PR). Graft does not provide a virtual display. Details are in [CONTRIBUTING.md](CONTRIBUTING.md#ci).

## License

[MIT](LICENSE)

Report vulnerabilities through [SECURITY.md](SECURITY.md).
