# Graft — development overview for a WPF GUI test tool

## 1. Purpose

Build a GUI (end-to-end) test tool for WPF applications.
The stance matches Playwright (web) and TestComplete (a commercial multi-framework tool),
specialized to WPF.

The target is limited to **WPF applications you develop and whose source you control**
(black-box tests of an existing third-party exe are out of scope. See section 3).

**Initial runtime scope:** WPF on .NET 8 or later. .NET Framework WPF waits until there is real demand (see section 10).

## 2. Survey of existing tools and why Graft is different

### Limits of existing OSS tools

FlaUI, WinAppDriver, TestStack.White, and Appium's Windows driver
**only wrap the standard Windows UI Automation (UIA) COM API**.
That has structural limits:

- UIA needs cross-process COM calls, so walking the tree and reading properties is slow
- UIA is an accessibility API, so custom controls often lack action patterns (`InvokePattern` and similar)
- Detecting state changes falls back to coarse events or polling

These tools use only UIA (a public API), so security software does not normally treat them as suspicious.

### What TestComplete's advantage actually is

The survey found that TestComplete's advantage on .NET/WPF apps comes from a dedicated plugin that
**reaches inside the application process**, separate from UIA
(the Open Applications mechanism).
That is the same idea as the in-process access this project aims at.

### Conclusion: where Graft differs

| Tool                                                      | Access                                                   | Scope                                                  |
| --------------------------------------------------------- | -------------------------------------------------------- | ------------------------------------------------------ |
| FlaUI / WinAppDriver / TestStack.White / Appium (Windows) | UIA (COM) wrapper only                                   | General Windows                                        |
| TestComplete                                              | Per-framework in-process access (closed implementation)  | General plus many frameworks, commercial and expensive |
| **Graft (this project)**                                  | In-process access (embedded in the app under test first) | **WPF only, your own apps, aimed at OSS**              |

No OSS tool implements in-process access, so limiting the scope to WPF and to apps you own
keeps the implementation small while aiming at TestComplete-level accuracy.

## 3. Architecture

### Why the approach changed

The first idea was process injection (start the target exe suspended and inject an agent DLL with
`CreateRemoteThread` + `LoadLibrary`). That was dropped, for the reasons below, in favor of
**embedding the agent in the app before it ships**.

**Problems with process injection**

- `CreateRemoteThread` plus `LoadLibrary` is a typical malware injection technique, so AV/EDR behavior detection is likely to flag it. A signature only softens the SmartScreen warning. It does not stop behavior-based EDR
- A new OSS project has no accumulated trust, so it is especially likely to be flagged
- Matching architecture (x86/x64/ARM64) and handling an uninitialized CLR added uncertainty and complexity

**Why embedding first is better**

- The app itself references a test NuGet package and opens its own pipe server at startup, so nothing enters the process from outside
- There is no structural opening for AV/EDR process-injection detection (you do not have to explain the technique and ask people to allow it)
- The native layer (a C++ injector and bootstrap DLL) goes away. The implementation is C# only. The build pipeline and the maintenance cost drop

**Tradeoff (an accepted constraint)**

- It cannot test a target whose source you do not control (a third-party app, a black-box test). That is the same stance as Playwright and Cypress testing your own web app, and it matches specializing Graft to WPF
- A mechanism that keeps the agent out of production builds is required (below)

### Flow

1. The app references a per-framework package (`Graft.Instrumentation.Wpf` or
   `Graft.Instrumentation.Avalonia`). The shared core `Graft.Instrumentation` is an indirect dependency
2. At startup (`OnStartup` or the same place) it calls `Agent.Start()`
   (the API exists only in a `GRAFT_TEST` compile. Details below)
3. Only when `GRAFT_ENABLE=1` is set at run time does the agent open a named pipe server on `GRAFT_PIPE_NAME`
4. The controller (`Graft.Core`) connects to the pipe, handshakes with `GRAFT_CONNECT_TOKEN`, and starts sending commands
5. By default the target process exits when the test finishes (session reuse is opt-in)

```
[controller: Graft.Core / Graft.McpServer]
   │ named pipe
   │  4-byte length prefix + JSON envelope
   │  (binary is a following frame)
   ▼
[agent inside the app: Graft.Instrumentation.* (.NET 8+)]
   ├─ visual tree walker
   ├─ IElementAdapter (Wpf / Avalonia are separate packages)
   ├─ SendInput P/Invoke (input injection)
   └─ named pipe server (same-user ACL)
```

The process-injection layer (injector, bootstrap DLL) is unnecessary, so it was removed from the architecture diagram.

### Keeping the agent out of production builds (decided)

If startup code for the agent is left in a release build, a production app exposes a named pipe that can run commands. That is a serious security hole.
The source of truth is the following (`#if DEBUG` alone, or a run-time flag alone, is not the policy).

- **Compile time:** outside the dedicated symbol `GRAFT_TEST`, `Agent.Start`, `WpfGraft.Use`, and `WpfControlActions` are removed
- **Analyzer:** the only check is whether the preprocessor symbol `GRAFT_TEST` is defined (no Configuration name, and no relaxation of an `#if` wrap). Calling or referencing `Agent.Start`, `WpfGraft.Use`, or `WpfControlActions` (including method-group and delegate references) in a compile that lacks the symbol is a build error.
  The analyzer is imported automatically through `Graft.Instrumentation.Wpf` / `.Avalonia`
- **Run time:** the pipe stays down unless `GRAFT_ENABLE=1`
- **Reference:** the NuGet `Graft.props` / `Graft.targets` are the main path.
  The enablement source of truth is the property `GraftTest=true` (`/p:GraftTest=true` or the csproj).
  Samples also offer a convenience configuration named `GraftTest` (the targets set `GraftTest=true`).
  There is no automatic tie to the Debug configuration. `GRAFT_TEST` is added to `DefineConstants`.
  The required analyzer rule is `GRAFT001` (calls and delegate references to `Agent.Start`, `WpfGraft.Use`, or `WpfControlActions` outside `GRAFT_TEST` → error). Further rules come later.
  The README carries a copy-and-paste example. A permanent reference is allowed, but the compile, analyzer, and run-time gates above are the minimum.
  `PrivateAssets` alone is not the source of truth for keeping the agent out of production

### Connection and process lifetime (decided)

- The runner generates the pipe name and passes it as `GRAFT_PIPE_NAME` (avoids collisions when tests run in parallel)
- The pipe ACL is the same user only. After connect, the handshake is the protocol version plus `GRAFT_CONNECT_TOKEN`
- **One client at a time.** Extra connections are refused. Reconnect plus handshake after a disconnect is allowed
- The public main path is **Launch** (Core sets the environment variables and starts the process). `Application.ConnectAsync(pipeName, token, timeout)` is documented for already-running processes as the low-level `AgentConnection` API
- The default is launch then exit. Session reuse is an opt-in tied to the fixture lifetime

### Semantic tree and selectors (decided)

- The visual tree is normalized to a shared JSON schema (`IElementAdapter`)
- The public selector is a **scored composite key** (the highest score at or above a threshold. A tie is `element.ambiguous`).
  Current weights (`SelectorWeights`): automationId=100, name=60, controlType=60, near path=20, threshold=60.
  automationId / name / controlType are a **hard gate** when specified (a mismatch scores 0). Points are added only on a match.
  So `GetByName` / `GetByControlType` alone can reach the threshold (Phase 27 F02 raised the initial provisional weights name=40 / controlType=15).
  Ambiguity when used alone is "more than one candidate at or above the threshold → `element.ambiguous`"
  A shorthand API also offers the automationId-then-name equivalent
- The in-session `runtimeId` is the ordinal from one `getTree` walk. Tests and the wire use the public selector
- An element action sends the public selector on the existing params as optional fields: `automationId`, `name`, `controlType`, `nearAutomationId`, `nth`. A params object that sets only `automationId` stays valid. Drag's other element uses `toAutomationId`, `toName`, `toControlType`, `toNearAutomationId`, and `toNth`
- Core polls `getTree` for the wait, the per-call heal, and the failure report, then sends that call's healed selector. The agent does not heal. It resolves the live tree once, in `getTree` order, with the same weights and hard gates, and acts on that element. An element with no automation id can be acted on. `child`, `sibling`, `has`, and `hasText` are not sent. Screenshot uses these same fields. `ProtocolVersion.Current` stays 1
- Scoring lives in `Graft.Protocol`. Callers keep writing `Graft.Core.Selectors.Selector`, which maps onto those wire fields. The code change is #172
- Relational filters (`Selector.Has` / `Selector.HasText` / `Selector.Filter` and `ElementQuery.Filter` / `Has` / `HasText` / `First` / `Last`) and multi-element reads/assertions (`CountAsync`, `GetAllAsync`, `GetAllNamesAsync`, `GetAllValuesAsync`, `ExpectCountAsync`) are evaluated on the Core side over `getTree`. Actions disambiguate the matched node into a plain public selector before sending it over the wire. Scenario JSON adds `expectCount` (`count` >= 0) and MCP adds `graft_expect_count`, both using the existing Q145 `target` conventions
- Scenario JSON and MCP place that selector in a nested `target` (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`). The top-level `automationId` stays the short form. The same side sets one of them. A required element step sets exactly one. Drag's other element uses `toAutomationId` or `to` with the same fields, and the two sides are independent. `expectName`'s `name` stays the expected display name. A `screenshot` with neither clips the window. `waitForWindow` and `waitForWindowClosed` keep `automationId` as a window id. No `child`/`sibling`/`has`/`hasText`. The scenario document `v` stays 1. The code change is #140
- Phase 1 required nodes: `runtimeId`, `controlType`, `name`, `automationId`, `bounds`,
  `enabled`, `visible`, `focused`, `children`
  (pattern support, current value, and selector candidates were added early but were not Phase 1 exit criteria)
- The external source of truth for `bounds` is **logical coordinates (DIP) in the target window's client area**.
  Physical and screen conversion stays inside the agent (diagnostic and Inspector extension fields may expose it)
- GetTree has a default cap (depth 25 / 2,000 nodes). Past the cap it truncates and sets `truncated: true`.
  `GraftSession.GetTreeAsync(depth, maxNodes)` accepts `depth >= 0` and `maxNodes > 0` (default 25 / 2,000).
  MCP `graft_get_tree` enforces `depth` 0 to 25 and `maxNodes` 1 to 2,000 (default 25 / 2,000).
  The agent clamps client-requested `getTree` limits to `GetTreeOptions.MaxAllowedDepth = 100` and `MaxAllowedNodes = 50,000`.
  Internal live element resolution uses `ResolveMaxDepth = 512` and `ResolveMaxNodes = 100,000`
- General `HwndHost` controls (such as WinForms and native Win32 child HWNDs) remain outside the WPF visual tree and are not walked (`getTree` shows the host element only).
  `WebView2` (`Microsoft.Web.WebView2.Wpf.WebView2`) is supported via reflection-based CDP subtree merging as specified in section 12 ([#93](https://github.com/YUKIKEDA/Graft/issues/93))
- A virtualized list's default is the realized visual tree. `ScrollIntoView` / a realize API are separate
- Windows: the API and schema are multi-window from the start (`windowId` / switch target).
  Phase 1 implementation may start from the main window. **The implementation was finished in Phase 7** (details: Q72 onward)
- Tree diff starts **on the Core side only** (the agent returns a capped full tree).
  `treeDiff` on a failure report is diagnostic (`added` / `removed` / `changed`. `changed.fields` names the changed attributes. `before` / `after` are snapshots without children).
  The baseline is the getTree used by the previous successful action. It is omitted when there is no baseline, or when `GraftSession.IncludeTreeDiff == false`. Switching the target window drops the baseline.
  Identity is a unique `automationId` in the tree. When it is missing or duplicated, the path from the parent is used (a nameless node is `#ControlType@siblingIndex`). `runtimeId` is not used in the diff. Bounds within 0.01 DIP count as equal. JSON Patch is deferred
- Soft assert: `Check` on `GraftSession.SoftAssert()` stores `GraftException`, and `DisposeAsync` throws `expect.failed` once. The aggregate report's `failures` holds each `FailureReport`. Expect outside `Check` still fails immediately. Scenario / MCP have no soft step

### Input, waits, and threads (decided)

- Logical actions are normalized to shared pattern names. Inside the adapter they are tried in the order **native API → Peer/Provider → SendInput**
- Common types have a map (Button→invoke, TextBox→setValue, and so on). An unknown type uses a Peer pattern when one exists, otherwise SendInput. There is no whitelist.
  Callers register `invoke` / `setValue` / `toggle` per control type with `WpfControlActions`.
  The registration closest to the runtime type wins. A handler that returns `true` finishes the action. `false` continues with the built-in order above.
  Disabled or hidden elements are not passed to a handler. Telerik, DevExpress, and Syncfusion implementations are not shipped
- Phase 1 exit criteria for logical actions: `invoke` / `setValue`. Then `toggle` and key input.
  `scrollIntoView` / `select` / `expand` and `collapse` are **Phase 5** (details: Q66).
  Tree `selected` / `expanded` and state Expect are **Phase 6** (details: Q67 onward)
- `setValue`: prefer a native assignment (replace). On failure, clear and SendInput.
  `append` is later. `typeHuman` is `TypeHumanAsync(text, delay)` (wire `typeHuman`, `delayMs`).
  It SendInputs one Unicode scalar at a time. The gap is waited on the agent's request thread so UI debounce can run between characters.
  Existing text is not cleared. `SetValueAsync` / `SendKeysAsync` stay immediate
- Human-paced mouse actions: `moveHuman` / `clickHuman` / `doubleClickHuman` / `dragHuman` / `wheelHuman` (issue #252).
  Target resolution and window activation run on the UI thread; the `SendInput` interpolation and sleep loop runs on the agent request thread so intermediate `MouseMove` / `DragOver` / `ToolTipService` / wheel events process in real time, followed by a `ContextIdle` flush.
  Trajectories are deterministic (`easeInOut` default or `linear`, optional quadratic Bezier `curvature`). `dragHuman` releases `LeftUp` in a best-effort `finally` block on failure.
  Existing immediate mouse actions (`invoke`, `rightClick`, `doubleClick`, `hover`, `drag`, `clickAt`, `wheel`) are unchanged
- SendInput click point: the Peer's clickable point, otherwise the center of the bounds. An offset is optional
- DPI and coordinate conversion are centralized in the agent. Callers see only logical coordinates
- Actions that walk the tree, use a pattern, or take a screenshot are **marshalled to the UI dispatcher and waited on synchronously** (except async WebView2 CDP subtree and action calls, which await off the UI dispatcher as specified in section 12).
  The action pipeline is serial
- An action waits by default until it is actionable (visible, enabled, and hittable)
- Opt-in stability and occlusion checks (issue #253): wire `waitForStable` samples element screen bounds across consecutive frames off the UI thread and optionally runs `VisualTreeHelper.HitTest` at the element center, failing with `element.notActionable` (`animating` or `occluded by <Type(id)>`) on timeout. Callers enable automatic pre-action checks via `WaitOptions.RequireStable` / `WaitOptions.RequireUnoccluded` or call `WaitForStableAsync` explicitly
- Opt-in adorner highlight overlay (issue #258): wire `highlight` and `clearHighlight` attach a non-hit-testable `HighlightAdorner` (`IsHitTestVisible = false`) with bounding box, subtle pointer marker, and optional caption label onto the element's `AdornerLayer`. Auto-removes after `durationMs` or on `clearHighlight`. `TimelineOptions.AutoHighlight` enables automatic target highlighting during timeline capture (off by default)
- File drag-and-drop simulation (issue #257): wire `dropFiles` constructs a `DataObject(DataFormats.FileDrop, paths)` and raises `PreviewDragEnter` / `DragEnter` / `PreviewDragOver` / `DragOver` / `PreviewDrop` / `Drop` on the resolved element or nearest `AllowDrop` ancestor (failing with `element.notActionable` if none accepts drops). MCP `graft_drop_files` and `graft_run_scenario` enforce `McpPathPolicy` on every path
- Business expectations belong on an Expect step. Events first, otherwise polling
- Default timeouts: 5s before an action / 10s for Expect / 30s for launch plus handshake (Options can override)
- Wait / Expect live **on the Core side**. The agent sticks to atomic state reads and actions

### Wire protocol (decided)

- Framing: 4-byte length prefix + body (JSON for now)
- Envelope: request `{ v, id, method, params }` / response `{ v, id, ok, result|error }`
- Protocol version `v` is an integer (initially `1`). Handshake requires an exact match. A mismatch fails. Version negotiation is deferred
- `error`: `{ code, message, details? }`. Initially documented codes:
  `handshake.rejected`, `protocol.versionMismatch`, `element.notFound`, `element.ambiguous`,
  `element.notActionable`, `action.timeout`, `action.failed`, `window.notFound`,
  `pipe.disconnected`, `expect.failed`, `selector.invalid`
  (Expect codes issued by Core use the same vocabulary). A diagnostic report is not attached on every call
- Initially synchronous, serial, and single-client. Server push notifications are deferred
- Optional additive methods (such as `paste` in section 12) keep `ProtocolVersion.Current` at `1`
- Binary such as a screenshot: a raw binary frame immediately after the JSON meta frame
- MessagePack: add a measurement hook and evaluate against a provisional threshold (GetTree p95 50ms / body 512KB).
  Do not switch immediately. Screenshots are already a raw frame, so they are out of that evaluation. Multi-language bindings and gRPC are outside v1

## 4. Technology stack

| Layer                                        | Language                              | Notes                                                                                 |
| -------------------------------------------- | ------------------------------------- | ------------------------------------------------------------------------------------- |
| Agent (visual tree walk, input, pipe server) | C# (.NET 8 or later)                  | `Graft.Instrumentation` plus a per-framework package                                  |
| Controller (SDK for a test runner)           | C#                                    | The action model is framework-independent. Samples and TestUtilities start from xUnit |
| Protocol                                     | Named pipe + length prefix + JSON     | Local only. MessagePack is considered after measurement                               |
| Input injection                              | C# calls `SendInput` through P/Invoke | Fallback when a pattern fails                                                         |

**The native (C++) layer is gone.** The whole project can be implemented in C# only.

## 5. Proposed layout (updated)

```
Graft/
├── src/
│   ├── Graft.Instrumentation/            # shared core (pipe, Agent, Input, shared contracts)
│   │   ├── Pipe/
│   │   ├── Input/
│   │   └── Agent.cs
│   │
│   ├── Graft.Instrumentation.Wpf/        # WPF adapter (imports the analyzer)
│   │   ├── WpfGraft.cs
│   │   └── WpfElement*.cs
│   │
│   ├── Graft.Instrumentation.Avalonia/   # Avalonia adapter (imports the analyzer)
│   │   └── AvaloniaElementAdapter.cs
│   │
│   ├── Graft.Instrumentation.Analyzer/   # GRAFT001: errors on Agent.Start, WpfGraft.Use, and WpfControlActions outside GRAFT_TEST
│   │
│   ├── Graft.Protocol/                   # shared schema (wire, tree, and similar)
│   │
│   ├── Graft.Core/                       # action model, fluent API, scenario (JSON), waits, self-heal
│   │   ├── Selectors/
│   │   ├── Elements/
│   │   ├── Scenario/                     # declarative JSON (the exchange format)
│   │   └── Application.cs                # Launch / low-level Connect
│   │
│   ├── Graft.McpServer/                  # Phase 3: MCP host (a thin wrapper over Core)
│   │
│   └── Graft.TestUtilities/              # xUnit first. NUnit/MSTest later
│
├── tools/
│   ├── Graft.SmokeClient/                # M0: manual Handshake + GetTree console
│   └── Graft.Inspector/                  # FlaUInspect equivalent (future)
│
├── tests/
│   ├── Graft.Instrumentation.Tests/
│   ├── Graft.Core.Tests/
│   └── sample-apps/
│       ├── SampleWpfApp/
│       └── SampleAvaloniaApp/
│
├── Graft.slnx
├── Directory.Build.props
└── README.md
```

### Layout notes (updated)

- The native layer (`native/`) was dropped. The project is one `.slnx` (do not commit a `.sln`)
- Instrumentation is split into **a shared core plus a per-framework package** (so dependencies do not leak)
- The analyzer is imported automatically through the Wpf/Avalonia packages
- `Graft.props` / `Graft.targets` ship in the NuGet package as build help for callers (`GraftTest=true` entry)
- `Graft.Protocol` is the shared schema referenced by both the agent and the controller
- Fluent, Scenario (JSON), and MCP all compile to the same internal action model (none of them is the only source of truth)
- Scenario starts inside `Graft.Core`. Only MCP is split into `Graft.McpServer`
- Selector self-heal is **on the Core side**. Instrumentation returns the current tree and hints
- `Graft.TestUtilities` is for xUnit. `GraftAppFixture` launches and disposes per collection. The serializing `[CollectionDefinition(DisableParallelization = true)]` lives in the test assembly (the attribute is not inherited). SendInput across assemblies still uses `dotnet test -m:1`
- NuGet publishes every `Graft.*` package (9 packages total in `.github/workflows/pack.yml`) at the same version (first is 0.1.0. Before 1.0 the public API may break). The wire-compatibility source of truth is `ProtocolVersion.Current` (exact integer match). Library packages multi-target `net8.0;net10.0` (`net8.0-windows;net10.0-windows` for `Graft.Instrumentation.Wpf`), `Graft.Instrumentation.Analyzer` stays on `netstandard2.0`, `Graft.McpServer` stays on `net8.0` with `RollForward=Major`, and `Directory.Build.props` sets `TreatWarningsAsErrors=true`. Published Instrumentation / WPF pack the stripped `Release` assemblies under `lib/<tfm>/` (with `Lib.Harmony` kept private) and place the `GraftTest` assemblies plus matching `0Harmony.dll` under `grafttest/<tfm>/`, swapped in by `buildTransitive` targets only when `GraftTest=true` (`net10.0` / `net10.0-windows` when `TargetFrameworkVersion` >= 10.0, otherwise `net8.0` / `net8.0-windows`). GRAFT001 goes in `analyzers/dotnet/cs` of the same nupkg (a ProjectReference dependency would drop analyzers from the nuspec). `Graft.McpServer` packs as the `graft-mcp` .NET tool (`PackAsTool=true`, `IncludeSymbols=false`, so no `.snupkg` is emitted). Publish is a `v*` tag and NuGet.org
- Documentation packages `Graft.Docs` (zero native dependencies) and `Graft.Docs.Skia` (optional SkiaSharp renderer) stay separate from `Graft.Core` and the instrumentation packages. See section 11

## 6. Product name

**Graft** (a graft, as in joining a branch to a tree). The name was adopted because the technique embeds code in the app and connects to its inside
(it was first named for the nuance of process "injection", and it was kept after the switch to embedding first
because the core idea, connecting to the target, is the same).
The word alone does not say "GUI test tool", so README, package description, and CLI help
always carry a tagline such as
"Graft — In-process UI testing for WPF".

## 7. Recommended build order (updated)

### Milestone acceptance

| ID     | Acceptance (this is "done")                                                                                                                                                                                                                                                                          | Not included / later                                        |
| ------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------- |
| **M0** | SampleWpfApp (.NET 8) + Instrumentation.Wpf. No Start API outside `GRAFT_TEST` / `GRAFT001` error. Pipe starts behind the environment-variable gate. `tools/Graft.SmokeClient` launches the sample and reads SampleButton name/bounds through Handshake + GetTree (a manual Connect is also allowed) | props/targets convenience, screenshot, invoke, Core Launch  |
| **M1** | M0 plus a window PNG screenshot (meta+raw) plus a button click confirmed with `invoke` (TextBlock changes). `Graft.props`/`targets` (`GraftTest=true`)                                                                                                                                               | setValue may be added during M1. Core Launch / xUnit are M2 |
| **M2** | M1 plus one green xUnit test that launches through `Graft.Core` (the main path does not need SmokeClient)                                                                                                                                                                                            | Avalonia, Scenario, MCP, self-heal                          |

**SampleWpfApp (at M0):** a Button (`AutomationId=SampleButton`) + a TextBox + a TextBlock that changes on click.

**First repository slice:** the M0 projects + a `Directory.Build.props` base + a tests folder.
Do not create empty skeletons for Core / Avalonia / McpServer and similar.

### Work order

1. **M0:** Directory.Build.props → SampleWpfApp → Protocol + Instrumentation(+Wpf) → Analyzer (`GRAFT001`) → SmokeClient (Launch is the canonical demo)
2. **M1:** Screenshot + `invoke` + props/targets. Then `setValue` / `toggle` / keys
3. **M2:** Core Launch, waits, scored selectors, error codes + one xUnit test
4. Phase 2 onward (failure diagnosis, Scenario JSON, MCP, self-heal)

## 8. Letting an LLM write, fix, and check tests

### Background

End-to-end tests are generally brittle and expensive to maintain.
This project assumes an LLM can write tests, fix them when they fail, and read the results.
The aim is to cut the cost of hand-editing selectors and test code on every UI change.

### Features to add

1. **Screenshots**
   - Capture the target window in-process and return it on the pipe
   - Default: a whole-window PNG. JPEG/quality and an element crop are optional APIs

2. **A structured failure report**
   - Required minimum: failed step, expected, actual, whether it timed out, target selector
   - Attached by default: the last N action log entries, the tree at failure (a diff is allowed), a screenshot reference
   - Self-heal candidates and detailed environment info stay optional until Phase 4

3. **A declarative test format**
   - The exchange format is **JSON** (the contract is a JSON Schema). YAML is deferred
   - The fluent API, Scenario, and MCP all compile to the same internal action model
   - The implementation lives in `Graft.Core` (not a separate `Graft.Scenario` project at the start)

4. **An MCP-style conversational interface**
   - A thin wrapper that exposes Phase 1–2 (`Graft.McpServer`)

5. **Self-healing selectors**
   - The logic is in Core. Instrumentation only returns the current tree and stable hints

### Relationship to Avalonia Headless

Avalonia's official Headless Testing Platform is for **control and layout tests** with the window and rendering replaced.
It complements Graft's real-process E2E.
Graft does not provide or integrate a headless backend. Support for an app running headless can be added later if there is demand.

### CI and the runtime environment

An interactive Windows session is the basic assumption.
Graft does not provide a virtual display. A pure Session 0 / off-screen-only mode is out of the initial scope.

GitHub Actions:

- Host (required gate): `.github/workflows/ci.yml` (`windows-latest`). CSharpier, build, and tests that do not launch an app.
- Full-solution E2E: `.github/workflows/ui.yml`. Self-hosted (interactive logon, screen not locked, labels `windows` + `interactive`). Repository variable `GRAFT_ENABLE_UI_CI=true` enables `main` push and manual runs. It does not run on a fork PR because the repository is public. Steps are in `CONTRIBUTING.md`.

### Implementation phases and priority

| Phase      | Contents                                                     | Role                                                                                                                     |
| ---------- | ------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------ |
| Phase 1    | Instrumentation itself + screenshot + atomic action commands | Foundation. Wait/Expect are Core                                                                                         |
| Phase 2    | Structured failure diagnosis + declarative JSON scenarios    | The core an LLM can use. The action model is gathered in Core                                                            |
| Phase 3    | `Graft.McpServer`                                            | A thin public layer over Phase 1–2                                                                                       |
| Phase 4    | Self-healing selectors                                       | Accuracy is refined on the Core side                                                                                     |
| Phase 5    | Remaining WPF actions (scroll / select / expand)             | Fill action holes, including virtualization                                                                              |
| Phase 6    | Tree state (`selected` / `expanded`) + Expect                | Diagnosis and LLM. State checks for Phase 5 actions                                                                      |
| Phase 7    | Windows and modals (list/switch/wait/open)                   | WPF coverage. The window side of the competitive gap                                                                     |
| Phase 8    | DataGrid row-centered MVP + `checked`                        | Complex host UI. Cell read/write is the next phase                                                                       |
| Phase 9    | DataGrid cell read/write (Text column MVP)                   | Host plus (row, col). OS dialogs are next                                                                                |
| Phase 10   | OpenFile dialog seam (policy + MVP)                          | Arm + Harmony `CommonItemDialog.RunDialog`                                                                               |
| Phase 11   | SaveFile dialog seam (same shape as OpenFile)                | Arm + the same RunDialog patch (Save only)                                                                               |
| Phase 12   | OpenFolder dialog seam (same shape)                          | Arm + the same RunDialog (`FolderName`)                                                                                  |
| Phase 13   | MessageBox seam (runtime MVP)                                | Arm + Harmony `MessageBox.Show`                                                                                          |
| Phase 14   | Key chord / special keys (`pressKeys`)                       | `PressAsync`. Avalonia moves later                                                                                       |
| Phase 15   | Public Screenshot (Session / Scenario / MCP)                 | Promote the existing wire. Element clip is not included                                                                  |
| Phase 16   | Right-click + ContextMenu / MenuItem                         | `RightClickAsync` + the open menu on the tree                                                                            |
| Phase 17   | TabControl selection (`select` extended)                     | Existing `SelectAsync(index)`. Slider and similar are next                                                               |
| Phase 18   | Slider value (`setValue` extended)                           | Invariant double → `Slider.Value`. Multi-select is next                                                                  |
| Phase 19   | ListBox multi-select (`selectMany`)                          | Replace semantics. DataGrid multi-row is not included                                                                    |
| Phase 20   | Menu bar (existing `invoke`)                                 | Top level plus one submenu. The open submenu is on the tree                                                              |
| Phase 21   | DataGrid column key + CheckBox column                        | Header `columnKey`. Multi-row select is next                                                                             |
| Phase 22   | DataGrid multi-row select (`selectMany` extended)            | Extended + FullRow. Next is the gap review                                                                               |
| Phase 23   | Competitive scenario matrix (WPF Must review)                | Docs only. Must fixed. Avalonia is after Must                                                                            |
| Phase 24   | Waits / Expect / screen changes and progress                 | Stronger Wait/Expect + value + a progress sample                                                                         |
| Phase 25   | Advanced mouse                                               | dbl/hover/drag/clickAt/wheel (SendInput)                                                                                 |
| Phase 26   | Menu depth                                                   | `SelectMenuAsync` / ContextMenu submenu / U04                                                                            |
| Phase 27   | Find, paths, and key selection                               | GetByName/relative/Select key/SelectTree                                                                                 |
| Phase 28   | Remaining DataGrid                                           | Template/cell select/row key/sort/row CRUD                                                                               |
| Phase 29a  | Input, toggle, and key holes                                 | V03/V05/T03/T04/K03/K04                                                                                                  |
| Phase 29b  | List and other UI holes                                      | L04/L06/C01/C03–C06                                                                                                      |
| Phase 31   | SendInput parallelism                                        | X04. Done with the canonical `-m:1` (mutex dropped)                                                                      |
| Phase 32   | Frame navigation (H02)                                       | Frame only. No dedicated DSL                                                                                             |
| Phase 33   | Action timeline (D06)                                        | PNG sequence + HTML. Must. No GIF/FFmpeg                                                                                 |
| Phase 34   | SampleTodoApp (canonical caller guide)                       | MVVM/DI/theme + real JSON E2E                                                                                            |
| Phase 35   | Element-clipped screenshot (P02)                             | Must. Window clip + popup RTB + ToolTip node. An open overlay is composited on the host                                  |

## 9. Open questions

- Wording of the `GRAFT001` message, and what to verify when a symbol propagates across multi-targeting
- Concrete MSBuild fragments for `Graft.props` / `Graft.targets` (how they land in the samples)
- Concrete rows of the common-type map (WPF type names)
- Measured tuning of selector weights, and the final fields of the `details` schema
- Item key and display-name forms of scroll/select (the next candidate after index as the source of truth)
- Driving a real OS common dialog through UIA (rejected by policy. A separate discussion if it is ever needed)
- WPF competitive gap (source of truth: [`docs/competitive-gap.md`](competitive-gap.md). Must is fixed → Phase 24+)
- Inspector is optional (an in-house app can often use `getTree` instead)
- The measured-log format used to evaluate MessagePack
- Whether to support .NET Framework WPF (only after demand is clear)
- Multi-language bindings / gRPC (outside v1. Revisit after the action model is stable)
- (Reference, rejected) AV/EDR and code-signing problems of process injection were effectively removed by switching to embedding first
- **Test parallelism and SendInput:** `SampleUiCollection` / `McpUiCollection` serialize only inside an assembly. Running `dotnet test Graft.slnx` in parallel can launch SampleWpfApp from Core, Sample, and MCP at once, and SendInput (click / keys / chord / rightClick) can flake on focus fights (examples: `ello` left after PressKeys, SendKeys that misses, a ContextMenu that never opens so the MenuItem wait times out). **Source of truth: `dotnet test Graft.slnx -m:1`** (or run the UI projects in order). A cross-process mutex prototype was dropped because it could not hold the foreground

## 10. Decision log

Items agreed while grilling the design. If this section and the body disagree, this section and the body that has already been updated win.

| ID   | Decision                                                                                                                                                                                                                                                                                                  |
| ---- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Q1   | Initial runtime is .NET 8+ WPF/Avalonia only. .NET Framework WPF waits for demand                                                                                                                                                                                                                         |
| Q2   | Instrumentation splits into a shared core plus `.Wpf` / `.Avalonia`                                                                                                                                                                                                                                       |
| Q3   | Enablement is `GRAFT_TEST` (compile) + an analyzer error + a run-time opt-in                                                                                                                                                                                                                              |
| Q4   | The run-time opt-in is an environment variable (the runner sets it)                                                                                                                                                                                                                                       |
| Q5   | The runner generates the pipe name and passes `GRAFT_PIPE_NAME`                                                                                                                                                                                                                                           |
| Q6   | Process lifetime defaults to launch then exit. Reuse is opt-in                                                                                                                                                                                                                                            |
| Q7   | The public selector is a composite key. `runtimeId` is an internal handle                                                                                                                                                                                                                                 |
| Q8   | Fluent / Scenario / MCP compile to the same internal action model. There is no single source of truth among them                                                                                                                                                                                          |
| Q9   | The declarative scenario source of truth is JSON. YAML is deferred                                                                                                                                                                                                                                        |
| Q10  | Scenario lives in Core. Only MCP is split into `Graft.McpServer`                                                                                                                                                                                                                                          |
| Q11  | Self-heal is Core. Instrumentation provides the tree and hints                                                                                                                                                                                                                                            |
| Q12  | A conditional reference is recommended. A permanent reference is allowed. Analyzer + symbol + environment variable are the minimum                                                                                                                                                                        |
| Q13  | Multi-window is designed into the API from the start. Phase 1 implementation starts from the main window                                                                                                                                                                                                  |
| Q14  | UI actions are marshalled to the dispatcher, synchronous and serial                                                                                                                                                                                                                                       |
| Q15  | Actionable wait plus Expect as the source of truth. Events first, otherwise polling                                                                                                                                                                                                                       |
| Q16  | Framing is a 4-byte length prefix plus a body                                                                                                                                                                                                                                                             |
| Q17  | The default screenshot is a window PNG. JPEG and crop are optional                                                                                                                                                                                                                                        |
| Q18  | Binary is a raw frame after the JSON meta frame                                                                                                                                                                                                                                                           |
| Q19  | Pipe ACL is the same user. Handshake is version + CONNECT_TOKEN                                                                                                                                                                                                                                           |
| Q20  | Shared envelope `{v,id,method,params}` / `{v,id,ok,result\|error}`                                                                                                                                                                                                                                        |
| Q21  | Outside `GRAFT_TEST`, the Start API is removed and a call is an analyzer error. Do not key off DEBUG                                                                                                                                                                                                      |
| Q22  | Failure diagnosis is a required minimum plus standard attachments by default. Self-heal candidates are optional in Phase 4                                                                                                                                                                                |
| Q23  | Virtualization defaults to the realized tree. Realize and scroll APIs are separate                                                                                                                                                                                                                        |
| Q24  | The Phase 1 agent stops at atomic actions. Wait/Expect are Core                                                                                                                                                                                                                                           |
| Q25  | Phase 1 required tree fields are set B. Pattern, value, and selector candidates are outside the exit criteria                                                                                                                                                                                             |
| Q26  | Default timeouts: action 5s / Expect 10s / launch+handshake 30s                                                                                                                                                                                                                                           |
| Q27  | CI assumes an interactive session. Hosted Actions are format/build/unit (`ci.yml`). Full-solution E2E is self-hosted `ui.yml` (`GRAFT_ENABLE_UI_CI`). Graft does not provide a virtual display                                                                                                            |
| Q28  | Complementary to Avalonia Headless. Graft is real-process E2E. Headless support waits for demand                                                                                                                                                                                                          |
| Q29  | Environment variables: `GRAFT_ENABLE` / `GRAFT_PIPE_NAME` / `GRAFT_CONNECT_TOKEN`                                                                                                                                                                                                                         |
| Q30  | The main path is Launch. `Connect` is a low-level API                                                                                                                                                                                                                                                     |
| Q31  | MessagePack is considered after measurement. Multi-language bindings and gRPC are outside v1                                                                                                                                                                                                              |
| Q32  | Core is framework-independent. TestUtilities and samples start from xUnit                                                                                                                                                                                                                                 |
| Q33  | The analyzer is imported automatically from Instrumentation.Wpf / .Avalonia                                                                                                                                                                                                                               |
| Q34  | Record this decision in section 10 and reflect it in the layout, the build order, and the body                                                                                                                                                                                                            |
| Q35  | The analyzer checks the `GRAFT_TEST` symbol only. No Configuration or `#if` relaxation                                                                                                                                                                                                                    |
| Q36  | `Graft.props`/`targets` are the main path (`GraftTest=true`). The README also has a copy example                                                                                                                                                                                                          |
| Q37  | GetTree has a default cap plus `truncated` plus depth/maxNodes/origin                                                                                                                                                                                                                                     |
| Q38  | Default 25/2,000. Expanded 50/10,000                                                                                                                                                                                                                                                                      |
| Q39  | Tree diff starts on the Core side only. An agent-side diff is deferred                                                                                                                                                                                                                                    |
| Q40  | Logical actions are native → Peer → SendInput                                                                                                                                                                                                                                                             |
| Q41  | Phase 1 exit is `invoke`+`setValue`. Toggle and keys are next. scroll/select/expand are later                                                                                                                                                                                                             |
| Q42  | MessagePack is evaluated with measurement and a provisional threshold. Do not switch immediately                                                                                                                                                                                                          |
| Q43  | Single client. Reconnect plus handshake is allowed                                                                                                                                                                                                                                                        |
| Q44  | External coordinates are logical DIP in the window client area. Conversion stays in the agent                                                                                                                                                                                                             |
| Q45  | Selectors are scored plus a threshold. A tie is ambiguous. Shorthands are separate                                                                                                                                                                                                                        |
| Q46  | `error` is `{code,message,details?}`. Stable codes are documented                                                                                                                                                                                                                                         |
| Q47  | `v` is an integer. Handshake is an exact match. Version negotiation is deferred                                                                                                                                                                                                                           |
| Q48  | Reflect Q35 onward into the body and sections 9 and 10 immediately                                                                                                                                                                                                                                        |
| Q49  | Selector weights: automationId=100, name=60, controlType=60, near path=20, threshold=60 (Phase 27 F02 changed the initial name=40 / controlType=15. name and controlType are hard gates)                                                                                                                  |
| Q50  | Initial stable error-code set (handshake/protocol/element/action/window/pipe/expect/selector). PR #306 removed unused `agent.notEnabled`                                                                                                                                                                                                       |
| Q51  | setValue prefers a native replace, then clear+SendInput on failure. append/typeHuman come later                                                                                                                                                                                                           |
| Q52  | A SendInput click uses the Peer point, then the center. An offset is optional                                                                                                                                                                                                                             |
| Q53  | The default tree diff is diagnostic. JSON Patch is deferred                                                                                                                                                                                                                                               |
| Q54  | The only required analyzer rule is GRAFT001 Error. Further rules come later                                                                                                                                                                                                                               |
| Q55  | `GraftTest=true` is the source of truth. `Configuration=GraftTest` is a sample convenience. No Debug tie                                                                                                                                                                                                  |
| Q56  | Common types use a map. Unknown types go Peer then SendInput. No whitelist                                                                                                                                                                                                                                |
| Q57  | After Q49 onward is reflected, tighten the first implementation milestone acceptance                                                                                                                                                                                                                      |
| Q58  | Split milestones into M0/M1/M2                                                                                                                                                                                                                                                                            |
| Q59  | M0 includes GRAFT_TEST + environment variables + the analyzer. props/targets are M1                                                                                                                                                                                                                       |
| Q60  | The M0 manual client is `tools/Graft.SmokeClient`                                                                                                                                                                                                                                                         |
| Q61  | Ask a few more questions tied directly to M0, then close and implement                                                                                                                                                                                                                                    |
| Q62  | SmokeClient supports both Launch and Connect. The M0 demo source of truth is Launch                                                                                                                                                                                                                       |
| Q63  | The sample is a Button + a TextBox + a TextBlock that changes on click                                                                                                                                                                                                                                    |
| Q64  | Start with the M0 set + Directory.Build.props + a tests base. Do not create empty skeletons                                                                                                                                                                                                               |
| Q65  | Implementation starts from gitignore and templates. M0 proceeds batch by batch                                                                                                                                                                                                       |
| Q66  | Phase 5: scrollIntoView / select / expand and collapse.                                                                                                                                                                                                                  |
| Q67  | Phase 6: `selected`/`expanded` on TreeNode as `bool?` (null or omitted when not applicable). Protocol stays v1                                                                                                                                                                                            |
| Q68  | selected is selection hosts only (item nodes). expanded is expand targets (TreeViewItem/Expander). checked is separate                                                                                                                                                                                    |
| Q69  | ExpectSelectedAsync / ExpectExpandedAsync. null is expect.failed. Scenario/MCP follow thinly                                                                                                                                                                                                              |
| Q70  | Phase 6 acceptance is a realized ListBox item plus a TreeViewItem. Combo item Expect is outside the exit criteria                                                                                                                                                                                         |
| Q71  | The next candidate at the end of Phase 6 was Avalonia then Inspector, but Q72 put WPF coverage first                                                                                                                                                                                                      |
| Q72  | Phase 7: multi-window + WPF modals. Avalonia/Inspector come after WPF coverage.                                                                                                                                                                                          |
| Q73  | A window has an in-session `windowId`. List/Switch. Meta: title/automationId/isModal/isActive. The default target switches                                                                                                                                                                                |
| Q74  | Opening ShowDialog is `InvokeOpeningWindow` (BeginInvoke + wait to appear, auto Switch by default). A plain Invoke is unsupported                                                                                                                                                                         |
| Q75  | WaitForWindow takes a title and/or an automationId. A merged tree of every window and an OS-dialog implementation are not included                                                                                                                                                                        |
| Q76  | After Phase 7, next is the OS dialog policy or complex UI. Avalonia then Inspector stay toward the end                                                                                                                                                                                                    |
| Q77  | Phase 8: DataGrid **row-centered MVP** plus `checked` in the last batch of the same phase.                                                                                                                                                                               |
| Q78  | The API is the existing `scrollIntoView` / `select` (host plus index). No new wire. The sample is FullRow+Single only                                                                                                                                                                                     |
| Q79  | The tree is a realized `DataGridRow` plus `selected`. The row has a stable automationId. Cell coordinates, edit, and sort are not included                                                                                                                                                                |
| Q80  | The public surface is a thin E2E of existing scenario steps. There is no DataGrid-specific MCP tool                                                                                                                                                                                                       |
| Q81  | After Phase 8, next is DataGrid **cell read/write**. OS dialogs, Avalonia, and Inspector are later still                                                                                                                                                                                                  |
| Q82  | Phase 9: DataGrid **cell read/write** (Text column).                                                                                                                                                                                                                     |
| Q83  | The address is host plus (rowIndex, columnIndex). API: GetCellText / SetCellValue / ExpectCellText plus the same wire names                                                                                                                                                                               |
| Q84  | Write is BeginEdit → value → CommitEdit. Columns are DataGridTextColumn only. DataGridCell is not on the tree                                                                                                                                                                                             |
| Q85  | The sample stays FullRow+Single with an editable Text column. Scenario/MCP follow thinly                                                                                                                                                                                                                  |
| Q86  | After Phase 9, next is the **OS common-dialog policy**. Column keys and other column kinds come later                                                                                                                                                                                                     |
| Q87  | Phase 10: OpenFile **runtime seam** (policy+MVP). No real OS UIA.                                                                                                                                                                                                       |
| Q88  | The app keeps a plain `OpenFileDialog`. Harmony replaces `CommonItemDialog.RunDialog`. Application code has no Graft API                                                                                                                                                                                  |
| Q89  | Arm ahead of time (single path OK / Cancel, once). Unarmed calls use the real dialog. Open with `waitForNewWindow:false`. PR #286 added `ArmOpenFileAsync(IReadOnlyList<string> paths)` (MCP `graft_arm_open_files`) for `Multiselect` dialogs                                                                                             |
| Q90  | After Phase 10, next is the **SaveFile seam**. Avalonia / Inspector stay behind                                                                                                                                                                                                                           |
| Q91  | Phase 11: SaveFile **runtime seam** (same shape as OpenFile).                                                                                                                                                                                                           |
| Q92  | A plain `SaveFileDialog`. The same `CommonItemDialog.RunDialog` patch. `DialogArm.SaveFile` is independent of `DialogArm.OpenFile`                                                                                                                                                                       |
| Q93  | `ArmSaveFile` / `ArmSaveFileCancel`, once, `waitForNewWindow:false`. Scenario/MCP follow thinly                                                                                                                                                                                                           |
| Q94  | After Phase 11, next is the **Folder seam**. Avalonia / Inspector stay behind                                                                                                                                                                                                                             |
| Q95  | Phase 12: OpenFolder **runtime seam** (same shape as Open/Save).                                                                                                                                                                                                        |
| Q96  | A plain `OpenFolderDialog`. The same `RunDialog` patch. The result is `FolderName`. `DialogArm.OpenFolder` is independent of the file arms                                                                                                                                                               |
| Q97  | `ArmOpenFolder` / `ArmOpenFolderCancel`, once, `waitForNewWindow:false`. Scenario/MCP follow thinly                                                                                                                                                                                                       |
| Q98  | After Phase 12, next is the **MessageBox seam**. Avalonia / Inspector stay behind                                                                                                                                                                                                                         |
| Q99  | Phase 13: MessageBox **runtime seam**.                                                                                                                                                                                                                                  |
| Q100 | A plain `MessageBox.Show`. Harmony replaces the main overloads. Application code has no Graft API                                                                                                                                                                                                         |
| Q101 | `ArmMessageBox(result)` (OK/Cancel/Yes/No/None), once, `waitForNewWindow:false`. Scenario/MCP. PR #286 added `GetLastMessageBoxAsync()` returning `MessageBoxCapture` (`text`/`caption`/`button`/`icon`; wire `getLastMessageBox`, MCP `graft_get_last_message_box`)                                                                       |
| Q102 | After Phase 13 the original next step was Avalonia, but filling the WPF competitive gap comes first (Q103)                                                                                                                                                                                                |
| Q103 | Avalonia moves back. Phase 14 is a **key chord**. Then Screenshot → right-click/Menu → … → Avalonia                                                                                                                                                                                                       |
| Q104 | `PressAsync` / wire `pressKeys`. `sendKeys` stays literal. One call is one chord, with focus                                                                                                                                                                                                              |
| Q105 | DSL: `Control`/`Alt`/`Shift` + `A`–`Z`/`0`–`9`/Enter/Tab/Escape/Backspace/Delete/Insert/Home/End/PageUp/PageDown/Space/Arrow* (navigation keys added in PR #307)                                                                                                                                                                           |
| Q106 | Sample E2E: TextBox SetValue → Control+A → Delete → Expect empty.                                                                                                                                                                                                       |
| Q107 | Phase 15 is a **public Screenshot**. The fluent return is a `Screenshot` of meta+bytes plus `SaveAsync`                                                                                                                                                                                                   |
| Q108 | The target is the current target window only. Scenario requires a path. MCP makes the path optional (temp when omitted)                                                                                                                                                                                   |
| Q109 | E2E: fluent PNG signature+size / scenario writes a path. Image diff and element clip are not included.                                                                                                                                                                             |
| Q110 | Phase 16: `RightClickAsync` plus the open ContextMenu on the tree. MenuItem uses the existing `invoke`                                                                                                                                                                                                    |
| Q111 | Implementation is a SendInput right-click plus flush. The caller waits. The menu bar and submenus are not included.                                                                                                                                                                |
| Q112 | Phase 17 is **TabControl** only. Extend the existing `SelectAsync(index)`. ExpectSelected + StatusText.                                                                                                                                                                            |
| Q113 | Scenario uses the existing `select`. No MCP change. Slider / multi-select / header addressing are not included                                                                                                                                                                                            |
| Q114 | Phase 18 is **Slider only**. Existing `SetValueAsync` / `setValue`. InvariantCulture double → `Slider.Value`.                                                                                                                                                                      |
| Q115 | Verification is the StatusText side effect only (no tree `value`). Scenario uses the existing `setValue`. No MCP change. Multi-select is not included                                                                                                                                                     |
| Q116 | Phase 19: ListBox only. New `SelectManyAsync` / wire `selectMany` (replace, empty indexes = clear).                                                                                                                                                                                |
| Q117 | The sample is a separate `SampleMultiList` (Extended). Single is an error. ExpectSelected + StatusText. Scenario/MCP follow thinly                                                                                                                                                                        |
| Q118 | Phase 20: menu bar. Existing `invoke` only. Top level plus one submenu. The open submenu is on the tree.                                                                                                                                                                           |
| Q119 | Sample File→Ping. Scenario uses the existing `invoke`. No MCP change. Arbitrary depth, a path DSL, and a new wire are not included                                                                                                                                                                        |
| Q120 | Phase 21: the column key is the Header (Ordinal). Wire `column` xor `columnKey`. CheckBox is `"True"`/`"False"`.                                                                                                                                                                   |
| Q121 | SampleGrid gains an Active CheckBox column. Scenario/MCP follow thinly. Multi-row select and Template columns are not included                                                                                                                                                                            |
| Q122 | Phase 22: DataGrid multi-row select (`selectMany` extended) — grilling starts                                                                                                                                                                                                                             |
| Q123 | Phase 22: extend the existing `selectMany` to DataGrid rows. Replace, empty clears, Single errors. FullRow only.                                                                                                                                                                   |
| Q124 | The sample is a separate `SampleMultiGrid` (Extended). ExpectSelected + StatusText + empty-clear fluent. Scenario follows thinly. No new MCP tool                                                                                                                                                         |
| Q125 | Before Avalonia, make the competitive scenario matrix the source of truth. FlaUI-class actions and checks. Avalonia is forbidden until Must is done. `docs/competitive-gap.md`                                                                                                   |
| Q126 | Phase 23 is docs only. Must is fixed after the table review. Screen changes and progress (appear/disappear) are Must candidates. Split the implementation across provisional Phase 24+                                                                                                                    |
| Q127 | Must fixed: the proposed id set plus X04. K05/V06/W12/A08/P02 are optional. Inspector is optional. Update `docs/competitive-gap.md`                                                                                                                                                                       |
| Q128 | Phase 24: Expect* extensions + WaitFor/Gone + WaitForWindowClosed + TreeNode.value.                                                                                                                                                                                                |
| Q129 | Sample: progress window → the next panel in the same window. No Frame. Scenario/MCP follow thinly. No dedicated W11 API                                                                                                                                                                                   |
| Q130 | Phase 25: DoubleClick/Hover/Drag (element to element)/ClickAt (DIP)/Wheel. SendInput.                                                                                                                                                                                              |
| Q131 | Hover is a move plus a short dwell. Waiting for a ToolTip is Phase 29b. The sample has one Mouse section. Scenario/MCP follow thinly                                                                                                                                                                      |
| Q132 | Phase 26: `SelectMenuAsync` path DSL (AutomationId/`/`). Wire `selectMenu`. ContextMenu comes after RightClick. U04=`element.notActionable`.                                                                                                                                       |
| Q133 | Phase 27: GetByName/ControlType, Child/Sibling/Nth, SelectAsync(key), SelectTreeAsync.                                                                                                                                                                                             |
| Q134 | Phase 28: Template/SelectCell/SelectRow/ClickColumnHeader/AddRow/DeleteSelectedRows. G09 is the sort UI only.                                                                                                                                                                      |
| Q135 | Phase 29a: Password Set / RichText plain text / Radio and Toggle checked / ExpectFocused / F+NumPad (Win excluded). 29b=L04/L06/C01/C03–C06.                                                                                                                                       |
| Q136 | Phase 29b: DatePicker yyyy-MM-dd / ComboBox Expand / ListView GridView read / ExpectToolTip / ToolBar and StatusBar sample / Popup merged while open / Hyperlink Click.                                                                                                            |
| Q137 | Phase 31: the whole-solution source of truth is `-m:1`. The named-mutex prototype was dropped because it could not hold the foreground.                                                                                                                                            |
| Q138 | Roadmap: H02 → action timeline (D06) → Avalonia. X04 is Done with `-m:1`. Finish one framework first                                                                                                                                                                                                      |
| Q139 | H02: Frame only, no dedicated DSL, sample + WaitFor/Expect. NavigationWindow is outside this Must.                                                                                                                                                                                 |
| Q140 | D06: Core option, Always/OnFailure, Dispose+Save, one frame after each action, PNG+HTML (pace and captions), no image NuGet/FFmpeg. Must.                                                                                                                                          |
| Q141 | Before Avalonia, make SampleTodoApp the canonical caller guide. MVVM+DI+theme+real JSON. R3/ObservableCollections.                                                                                                                                                                 |
| Q142 | `LaunchOptions.Environment` is general (optional). SampleTodo's data directory is UI/OpenFolder (`settings.json`). E2E uses ArmOpenFolder. One story. R3 (CommunityToolkit.Mvvm is not used). No demo seed                                                                                                |
| Q143 | P02 is promoted to Must (Phase 35). Avalonia is blocked again. `element.ScreenshotAsync`. Window RTB intersection clip + popup root RTB. An open ToolTip is a child node. An open overlay is composited onto element and window screenshots. Wire optional automationId/runtimeId. |
| Q144 | Wire element target is the public selector on the existing params (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`; drag also `toName`, `toControlType`, `toNearAutomationId`, `toNth`). Core polls getTree for the wait, the per-call heal, and the failure report, then sends the healed selector. The agent does not heal: one live walk, getTree order, same weights. No `child`/`sibling`. Screenshot uses the same fields. `runtimeId` stays a walk ordinal, not a wire target. `ProtocolVersion.Current` stays 1. Scoring moves to Protocol; `Selector` stays in Core. Supersedes the screenshot wire target in Q143. Code is #172. |
| Q145 | Scenario JSON and MCP nest the public selector in `target` (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`). Top-level `automationId` stays the short form. The same side sets one of them. A required element step sets exactly one. Drag's other side is `toAutomationId` or `to`, and the sides are independent. `expectName.name` stays the expected display name. A screenshot with neither clips the window. `waitForWindow` / `waitForWindowClosed` keep window `automationId` and do not gain `target`. No `child`/`sibling`. Scenario `v` stays 1. Code is #140. |
| Q146 | Documentation screenshot capture uses an atomic pixel-space contract on `screenshot` (`ProtocolVersion.Current` stays `1`). The agent measures optional `targets` in the same UI dispatcher frame as `RenderTargetBitmap.Render` and returns `dpiX`, `dpiY`, `pixelWidth`, `pixelHeight`, and `bounds` in exact output PNG pixels. The agent never draws annotations inside the app under test. Design issue #209, implementation #210. |
| Q147 | Screenshot options add optional `paddingPx` (element clips only, clamped to rendered bitmap bounds, shifting returned `bounds` by the crop origin) and `background` (`"transparent"`, `"theme"`, or `"white"`). `"transparent"` is the recommended default for documentation and composite captures so dark themes and rounded corners have no white halo. Prerequisite Composite fix is #192; implementation is #210. |
| Q148 | Split documentation annotations into `Graft.Docs` (zero native dependencies, cross-platform: fluent builder on `Graft.Core.GraftSession` and `Graft.Core.Screenshot`, SVG overlay generator, sidecar `.graft.json`, `AnnotationTheme`, auto-placement) and optional `Graft.Docs.Skia` (depends on `Graft.Docs` and `SkiaSharp`: `IAnnotationRenderer` baking PNGs with CJK/Unicode font fallback and pixel-level `Solid`/`Blur`/`Pixelate` redaction). `Graft.Core` and `Graft.Docs` never reference `SkiaSharp`. Issues #211 and #212. |
| Q149 | Sidecar `.graft.json` uses integer version `v: 1` so Sphinx, MkDocs, Docusaurus, and localization pipelines can read element bounds and regenerate localized labels without re-capturing screenshots. Additive optional fields stay on `v: 1`; breaking renames or coordinate-space changes bump `v` to `2`. Design issue #209. |
| Q150 | Extend Scenario JSON `screenshot` (`v` stays `1`) and MCP `graft_screenshot` with optional `paddingPx`, `background`, `format` (`"png"`, `"svg"`, `"bakedPng"`), `sidecarPath`, and `annotations[]`. Existing steps stay backward-compatible. `graft_screenshot` validates both `path` and `sidecarPath` through `McpPathPolicy`. `bakedPng` uses a registered `IAnnotationRenderer` so `Graft.Core` and `Graft.McpServer` do not depend unconditionally on `SkiaSharp`. Issue #213. |
| Q151 | Additive window geometry wire methods `resizeWindow`, `moveWindow`, and `setWindowState` (`ProtocolVersion.Current` stays `1`) accept an optional `windowId` (defaulting to the current target window). DIP resize and move restore a non-normal window to `WindowState.Normal`, call `UpdateLayout`, and flush `ContextIdle`. Invalid dimensions (`<= 0` or non-finite) and unknown states fail with `action.failed`. Exposed via `GraftSession`, Scenario JSON (`v` stays `1`), and MCP (`graft_resize_window`, `graft_move_window`, `graft_set_window_state`). Issue #256. |
| Q152 | Passive app runtime diagnostics capture WPF `PresentationTraceSources.DataBindingSource` errors plus `DispatcherUnhandledException` and `AppDomain.UnhandledException` into a bounded ring buffer (default 256) without swallowing exceptions. Additive wire methods `getDiagnostics` and `clearDiagnostics` (`ProtocolVersion.Current` stays `1`) return/reset `AppDiagnosticEntry` records. `GraftSession` exposes `GetDiagnosticsAsync`, `ClearDiagnosticsAsync`, `ExpectNoBindingErrorsAsync`, `ExpectNoUnhandledExceptionsAsync`, and `IncludeAppDiagnostics` (default `true`, attaching `appDiagnostics` to `FailureReport`). Exposed via Scenario JSON (`expectNoBindingErrors`) and MCP (`graft_get_diagnostics`). Issue #254. |
| Q153 | Structured logical test steps (`GraftSession.BeginStep` and `GraftSession.StepAsync`, supporting nesting) group `OperationTimeline` frames in `timeline.json` (`steps[]` with `id`, `name`, `parentId`, `status`, `durationMs`, `startFrameIndex`, `endFrameIndex`) and render collapsible `<details>` step groups with jump navigation in the self-contained HTML viewer. Failures inside active steps record `FailureReport.stepPath` (outermost to innermost). Scenario JSON (`v` stays `1`) adds the recursive `group` action (`name` + `steps[]`). Issue #259. |
| Q154 | Deterministic clock seam `GraftClock` (`TimeProvider` subclass in `Graft.Instrumentation`) compiles to a zero-overhead `TimeProvider.System` passthrough (`GraftClock.Current`) in non-`GRAFT_TEST` builds. Under `GRAFT_TEST`, additive wire methods `setFixedTime` (ISO-8601 UTC), `advanceTime` (`deltaMs >= 0`, firing due `ITimer` callbacks deterministically in order), and `resetClock` (`ProtocolVersion.Current` stays `1`) return `action.failed` on negative delta, invalid timestamp, or unregistered clock. Exposed via `GraftSession`, Scenario JSON (`setFixedTime`, `advanceTime`), and MCP (`graft_set_fixed_time`, `graft_advance_time`). Issue #260. |
| Q155 | Clipboard paste (`#116` / V06) runs in-process on the WPF UI thread (`IElementPaster` / `WpfElementPaster`) via `ApplicationCommands.Paste` (with `TextBoxBase.Paste()` / `PasswordBox.Paste()` fallback) and no `SendInput`, restoring the original clipboard `IDataObject` by default (`PasteOptions.RestoreClipboard = true`). Additive wire method `paste` (`PasteParams` inheriting `ElementTargetParams`) keeps `ProtocolVersion.Current` at `1`. Exposed via `ElementQuery.PasteAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default)`, `AgentConnection.PasteAsync`, Scenario JSON (`paste`), and MCP (`graft_paste`), with optional `redact` and mandatory redaction for `PasswordBox` targets. See section 12. |
| Q156 | Transient notification wait (`#117` / W12) is a Core-side composite helper `ElementQuery.WaitForTransientAsync(TransientWaitOptions? options = null, CancellationToken cancellationToken = default)` built on existing `getTree` polling with no new wire method. It waits for appearance, captures the matched `TreeNode`, and waits for disappearance by default. Exposed via Scenario JSON (`waitForTransient`), MCP (`graft_wait_for_transient`), a recipe in `docs/graft-core.md`, and a sample test. See section 12. |
| Q157 | Screenshot expect and pixel diff (`#119` / P03) keeps `Graft.Core` free of `SkiaSharp` by using a minimal pure-managed PNG codec over `System.IO.Compression.ZLibStream` with decompression-bomb and dimension caps. `ExpectScreenshotAsync` on `GraftSession` and `ElementQuery` uses strict defaults (`ChannelTolerance = 0`, `MaxDiffPixelRatio = 0.0`), supports optional tolerance, pixel cap, `MaskRegions` (`ScreenshotMaskRegion`), and baseline updates (`UpdateBaseline` / case-insensitive `GRAFT_UPDATE_SNAPSHOTS`), writes `<baselineFileNameWithoutExt>.actual.png` and `<baselineFileNameWithoutExt>.diff.png` on mismatch, and throws `GraftException` (`GraftErrorCodes.ExpectFailed`, `"expect.failed"`). Exposed via Scenario JSON (`expectScreenshot`, canonicalized by `McpPathPolicy.CanonicalizeScenario`) and MCP (`graft_expect_screenshot`, validated by `McpPathPolicy`). See section 12. |
| Q158 | WebView2 CDP support (`#93`) detects `Microsoft.Web.WebView2.Wpf.WebView2` by reflection in `Graft.Instrumentation.Wpf` (zero new NuGet dependency, no TCP `--remote-debugging-port` listener) through an internal `IWebView2CdpBridge`, while general `HwndHost` controls stay outside the visual tree. `AgentPipeServer` (`AgentPipeDispatch.cs` / `HandleConnectionAsync`) awaits default-implemented async methods on `IUiTreeProvider`, `IElementInvoker`, and `IElementValueSetter` so CDP calls never block the UI dispatcher. Merged DOM `TreeNode`s use agent-local synthetic `int` `RuntimeId` mappings (keeping `TreeNode.RuntimeId` as `int`, Q144 selector-based wire targeting, and `ProtocolVersion.Current == 1`), omit `<input type="password">` values, translate CSS bounds to window-relative DIPs, execute `invoke` and `setValue` safely via `Runtime.callFunctionOn` JSON arguments, and degrade gracefully when `CoreWebView2` is null or CDP fails. See section 12. |
| Q159 | Publish `DocsScenarioAnnotationWriter` in `Graft.Docs` (zero `SkiaSharp` dependency in `Graft.Docs` and `Graft.Core`) and share it from `Graft.McpServer` instead of duplicating annotation compilation in `McpScenarioAnnotationWriter` and `McpScreenshotAnnotationHelper`. Add `Selector`-based overloads (`Highlight`, `Callout`, `NumberedStep`, `Arrow`, `Redact`) and `WithPaddingPx(int? paddingPx)` on `SessionScreenshotAnnotator`, using the same selector-key deduplication as `ScenarioRunner.BuildScreenshotCaptureOptions`. Issue #378. See section 13. |
| Q160 | Add optional `description` metadata on `ScenarioDocument`, `ScenarioOperation` (init-only property inherited by `GroupOperation` and all leaf operations), and `docs/scenario.schema.json` (`v` stays `1`). Add `GraftSession.BeginStep(string name, string? description)` and `GraftSession.StepAsync(string name, string? description, Func<Task> action)`, store `Description` in `StepTracker`, include `description` in `OperationTimeline` (`timeline.json` and safe `textContent` rendering in HTML), and add `FailureReport.StepDescription` (`stepDescription`, omitted when null). Keep `stepPath` entries as name-only strings. Issue #379. See section 13. |
| Q161 | Add versioned (`v: 1`) structured scenario results: `ScenarioRunResult`, `ScenarioStepResult`, `ScenarioStepArtifacts`, `ScenarioRunError`, and `ScenarioRunResultJson`. `GroupOperation` emits its own `ScenarioStepResult` entry with nested `steps[]`, while `totalSteps`, `passedSteps`, and `failedSteps` count leaf operations. Keep `ScenarioRunner.RunAsync` returning `Task`, add `ScenarioRunner.RunWithResultAsync(...)` (capturing `GraftException` failures while preserving `OperationCanceledException` and `ArgumentNullException`), and add `ScenarioRunResult.ThrowIfFailed()`. `ScenarioRunOptions.ResultOutputPath` writes JSON in `finally` for both entry points (`RunAsync` does not mask a primary failure; `RunWithResultAsync` throws `GraftException(GraftErrorCodes.ActionFailed, ...)` on write failure). MCP `graft_run_scenario` adds optional `resultPath` (checked with `McpPathPolicy.EnsureAllowed`) and returns the structured payload while preserving `name` and `operations`. Never emit unredacted secrets or environment variable values. Issue #380. See section 13. |
| Q162 | Add optional fixed capture `dpi` (`double?`, finite, bounded to `[24.0, 960.0]`) on `ScreenshotParams` (`ProtocolVersion.Current` stays `1`), `ScreenshotOptions` (`#if GRAFT_TEST`), `ScreenshotCaptureOptions`, `ScreenshotExpectOptions` (via `CaptureOptions`), `SessionScreenshotAnnotator.WithDpi`, `ScreenshotOperation`, `ExpectScreenshotOperation`, `docs/scenario.schema.json`, and MCP `graft_screenshot` / `graft_expect_screenshot`. Invalid `dpi` maps by layer: wire `GraftErrorCodes.SelectorInvalid` (`"selector.invalid"`), direct `WpfScreenshotProvider` `GraftErrorCodes.ActionFailed` (`"action.failed"`), Core/Docs `ArgumentOutOfRangeException`, and Scenario/MCP `action.failed`. `WpfScreenshotProvider` applies the effective DPI consistently across `RenderVisual`, element clip plus `paddingPx`, `Composite`, `ApplyBackground`, atomic `targets` to `bounds` mapping, and `ScreenshotResult.DpiX`/`DpiY` in one UI dispatcher frame, keeping `MaxBitmapDimensionPx = 16_384` and `MaxBitmapBufferBytes = 256 MiB`. Omitted `dpi` preserves `VisualTreeHelper.GetDpi`. Issue #381. See section 13. |
| Q163 | Add zero-dependency reflection-based Harmony patches in `Graft.Instrumentation.Wpf` (no new NuGet dependencies, lazy `AppDomain.CurrentDomain.AssemblyLoad` subscription outside `WpfGraft`'s `Gate` lock, idempotent once-per-method patching, no double-consumption across overloads) hooking `Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialog` (`CommonOpenFileDialog` with `IsFolderPicker`/`Multiselect`, `CommonSaveFileDialog`) and `System.Windows.Forms.FolderBrowserDialog` / `OpenFileDialog` / `SaveFileDialog` via `CommonDialog.RunDialog` into `DialogArm`. Add public `DialogHookResult` and `WpfDialogHooks` (`GRAFT_TEST` builds only, all 7 public methods protected by `GRAFT001` like `WpfControlActions`, `Clear()` unpatches `Register*` patches and clears the handler table, called from `WpfGraft.ResetForTests()`) for custom pickers. `ProtocolVersion.Current` stays `1`. Issue #382. See section 13. |
| Q164 | Add optional `environment` (`IReadOnlyDictionary<string, string>?`) on `LaunchOperation`, `ScenarioRunOptions`, `docs/scenario.schema.json` (`launch.environment`, `v` stays `1`), `ScenarioJson`, `ScenarioRunner` (merging `LaunchOperation.Environment` with `ScenarioRunOptions.Environment` taking precedence case-insensitively on Windows), and MCP `graft_launch` / `graft_run_scenario`. Reject empty or whitespace-only keys, non-string values, case-insensitive duplicate keys within a single map, and reserved `GRAFT_ENABLE` / `GRAFT_PIPE_NAME` / `GRAFT_CONNECT_TOKEN` keys. Never emit environment variable values in `OperationLog`, `FailureReport`, `ScenarioRunResult`, or MCP responses. Issue #383. See section 13. |
| Q165 | Raise default `getTree` limits from `25` / `2000` to `50` / `4000` (`GetTreeOptions.DefaultMaxDepth`, `GetTreeOptions.DefaultMaxNodes`, `AgentConnection.DefaultTreeDepth`, and `AgentConnection.DefaultTreeMaxNodes`; `GraftAtomicTools.MaxGetTreeDepth` and `GraftAtomicTools.MaxGetTreeMaxNodes` alias them), set `JsonSerializerOptions.MaxDepth = 256` on `JsonMessageCodec.Options`, `FailureReportJson.Options`, and `ToolResults.JsonOptions`, and pass `new JsonDocumentOptions { MaxDepth = 256 }` to `JsonNode.Parse` in `ToolResults.Error` (or use `JsonSerializer.SerializeToNode(report, FailureReportJson.Options)`) so trees up to `GetTreeOptions.MaxAllowedDepth = 100` round-trip without throwing `JsonException`. `ProtocolVersion.Current` stays `1`. Issue #386. See section 14. |
| Q166 | Add best-effort `TryActivateWindow` (`window.Activate()`, best-effort `InputInjector.SetForegroundWindow`, and `WpfDispatch.Idle`, never throwing on OS foreground lock denial) to `WpfWindowHost.SwitchWindow`, `WpfElementInvoker.InvokeOnUiThread`, and `WpfElementInvoker.BeginInvoke`. Keep `WpfInputInjection.ActivateWindow` strict for `SendInput` paths. Add additive wire methods `activateWindow` (`WindowIdParams`) and `getDialogArms` (`EmptyParams`, returning `PendingDialogArmsResult`) with `ProtocolVersion.Current == 1`, a default interface method `ActivateWindow` on `IWindowCatalog`, Core `ActivateWindowAsync` / `GetPendingDialogArmsAsync` / `ExpectDialogConsumedAsync`, Scenario `activateWindow`, and MCP `graft_activate_window` / `graft_get_dialog_arms`. `getDialogArms` reads static `DialogArm.*.HasPendingArm` and `MessageBoxArm.HasPendingArm` directly in `AgentPipeDispatch.cs` (`AgentBackend` is a sealed class, not an interface). Issue #387. See section 14. |
| Q167 | Add graceful shutdown on `GraftSession.DisposeAsync()` via additive wire method `shutdown` (`EmptyParams`, `ProtocolVersion.Current == 1`, default interface method `RequestShutdown` on `IWindowCatalog`) scheduling non-blocking `BeginInvoke` to close all open WPF `Window` instances so both `.exe` and `dotnet run` `.csproj` launches run closing handlers. Add `LaunchOptions.GracefulShutdown` (default `true`) and `LaunchOptions.ShutdownTimeout` (default `5s`, `TimeSpan.Zero` kills immediately), exposed in Scenario `launch` (`gracefulShutdown`, `shutdownTimeoutSeconds`) and MCP `graft_launch`. Fall back to `_process.CloseMainWindow()` if the `shutdown` RPC fails or is unavailable, wait up to remaining `ShutdownTimeout`, and then fall back to `TryKill(_process)`. Issue #388. See section 14. |
| Q168 | Extend `WpfVisualTreeWalker.ResolveName` for `ButtonBase` (plus headered controls and item containers from Q169): `AutomationProperties.Name`, direct string or `AccessText` content/header, visible child `TextBlock`/`AccessText` text (skipping non-visible visuals and `PasswordBox`), static `element.ToolTip` text (string or `ToolTip.Content`, avoiding raw CLR type names and `PasswordBox`) for icon-only `ButtonBase` controls only, then `element.Name`. `ProtocolVersion.Current` stays `1`. Issue #389. See section 14. |
| Q169 | Share a single visible-text extraction helper across `WpfElementChooser.ResolveItemDisplayName`, `WpfElementChooser.ResolveTabItemKey`, `WpfTreeSelector.FindTreeItem`, and `WpfVisualTreeWalker.ResolveName` (item containers only): `AutomationProperties.Name`, direct string or `AccessText` content/header, `ItemsControl.DisplayMemberPath`, visible `TextBlock`/`AccessText` in the realized container visual tree (with cycle guard, depth/node caps, visibility skip, and `PasswordBox` skip), then `item as string` or overridden-only `ToString()`. Keep `AutomationId`-first matching in `WpfTreeSelector` with display-text fallback (`GraftErrorCodes.ElementAmbiguous` on ties). `ProtocolVersion.Current` stays `1`. Issue #390. See section 14. |
| Q170 | Add optional root-level `waitOptions` (`{ actionTimeoutMs?, expectTimeoutMs?, pollIntervalMs? }`, positive 32-bit integers) on Scenario JSON (`ScenarioDocument.WaitOptions` as `ScenarioWaitOptions?`, preserved by `McpPathPolicy.CanonicalizeScenario`), `ScenarioRunOptions.WaitOptions`, and per-step `timeoutMs` on wait, expect, and element-action operations via `TimedScenarioOperation` (keeping `WaitForStableOperation.TimeoutMs`, `LaunchOperation.Timeout`, and `WaitForTransientOperation.{AppearTimeoutMs, DisappearTimeoutMs}` unchanged and excluding `launch`, `waitForTransient`, `group`, and non-waiting immediate session actions). Precedence: per-step `timeoutMs` > `ScenarioRunOptions.WaitOptions` > Scenario JSON root `waitOptions` > `WaitOptions` defaults. Add `ElementQuery.WithWaitOptions(WaitOptions)`, `ElementQuery.WithTimeout(TimeSpan)`, and source/binary-compatible `GraftSession.WaitForWindowAsync(TimeSpan timeout, ...)` / `WaitForWindowClosedAsync(TimeSpan timeout, ...)`. Add no fixed `sleep` or `delay` step. `ScenarioDocument.CurrentVersion` and `ProtocolVersion.Current` stay `1`. Issue #399. See section 15. |
| Q171 | Extends Q145 by exposing `has`, `hasText`, `child`, and `descendant` on `Selector` (removing `[JsonIgnore]` from `Has`/`HasText`, adding `Selector.Child`, `Selector.Descendant`, `Selector.MaxNestingDepth = 8`, and `ElementQuery.Descendant`, with `child` XOR `descendant` mutual exclusion) in Scenario JSON `$defs.target` and MCP `target` (and drag `to`), while keeping wire `SelectorQuery` flat (Q144) and `screenshot.annotations[]` wire-only (`$defs.wireTarget` / `ScreenshotTargetRegistry.Validate`). Add virtualized `DataGrid` row matching: `DataGridRowMatchModes` (`"exact"` default, `"contains"`, ordinal) on `selectRow`, and `row` XOR `rowWhere` (`DataGridRowWhereParams`: `columnKey`, `value`, `match?`) on `getCellText`, `setCellValue`, `selectCell`, and `expectCellText` across Protocol, default interface methods on `IDataGridOperator` / `IElementCellAccessor`, shared `WpfDataGridCells.ResolveRowByCondition`, `Graft.Core` (`DataGridRowCondition`), Scenario JSON, and MCP (`rowWhere` on `ListView` returns `action.failed`). `ProtocolVersion.Current` and `ScenarioDocument.CurrentVersion` stay `1`. Issue #400. See section 15. |
| Q172 | Extend `drag` and `dragHuman` backward-compatibly (`ProtocolVersion.Current == 1`, `ScenarioDocument.CurrentVersion == 1`): add `MouseButtons.Middle = "middle"` (also aligned on `clickHuman`), `DragPointOrigins` (`"center"` default, `"topLeft"`, `"ratio"`), optional destination (`to` / `toAutomationId` omitted = same-element drag), `fromOffsetX`/`fromOffsetY`/`toOffsetX`/`toOffsetY` (`"ratio"` in `[0.0, 1.0]` clamping `1.0` to the last interior pixel, viewport-checked), and optional `modifiers` (`"Control"`/`"Ctrl"` normalized to `"Control"`, `"Shift"`, `"Alt"` via `KeyChordParser.NormalizeModifiers`). Guarantee best-effort mouse button up and reverse-order modifier key up in `finally` in `InputInjector.DragCore` and `DragHumanCore`. Expose via default interface methods on `IElementInvoker`, `DragOptions` and unambiguous `ElementQuery`/`AgentConnection` overloads, Scenario JSON, and MCP (`graft_drag`, `graft_drag_human`, `graft_click_human`). Issue #401. See section 15. |
| Q173 | Extend documentation annotations backward-compatibly (`ProtocolVersion.Current`, `ScenarioDocument.CurrentVersion`, and `SidecarDocument.CurrentVersion` stay `1`): add `HighlightBorderPlacement` (`Center` default, `Inside`, `Outside`) and finite non-negative `BorderOffsetPx` (`0.0` default) on `AnnotationTheme` and `AnnotationSpec` with shared `HighlightGeometry` parity across `SvgRenderer` and `SkiaAnnotationRenderer`. Add unified targeting (`automationId` XOR `target` XOR `targets` multi-element union XOR explicit `rect` via `ScreenshotRect`; and independent `from*`/`to*` sides on `arrow`) across `Graft.Core`, `Graft.Docs`, `Graft.Docs.Skia`, Scenario JSON (referencing `$defs.wireTarget` for selector arrays), sidecar `.graft.json`, and MCP `graft_screenshot`. Add `ScenarioScreenshotTargetMap` and a default interface method on `IScenarioAnnotationWriter` so existing writers compile unchanged. Issue #406. See section 16. |
| Q174 | Add pure-managed screenshot cropping and outer canvas padding in deterministic order (`Capture -> Crop -> Outer canvas padding -> Layout and render`) reusing `Graft.Core.Imaging.PngCodec` (`MaxDimension = 16_384`, `MaxTotalPixels = 67_108_864` / 256 MiB RGBA buffer) so `Graft.Core` and `Graft.Docs` stay strictly free of `SkiaSharp`. Add `CanvasPadding` (uniform or four-side non-negative integers), `canvasBackground` (CSS color, default `"transparent"`, Porter-Duff `source-over` compositing with no-op fast path when uncropped and unpadded), and `ScreenshotCropSpec` (explicit pixel rect `{ x, y, width, height }`, element union `{ targets, paddingPx? }`, or `{ mode: "annotations", paddingPx? }`). Shift `Bounds`, explicit annotation `Rect`s, and obstacles by `(-cropX + padLeft, -cropY + padTop)` so `png`, `svg`, `bakedPng`, sidecar `.graft.json` (`v: 1` additive `image.crop` / `image.canvasPadding` / `image.canvasBackground`), and MCP `graft_screenshot` results share one coordinate space. Issue #407. See section 16. |
| Q175 | Add sub-numbered string badge labels (`step` XOR `label`, rendering 1-2 character glyphs as circles when they fit and 3+ character or wide CJK strings as rounded horizontal pills), four `CalloutStyle` variants (`Leader` default, `Speech` single continuous bubble-plus-tail path, `Tag` compact box with short directional pointer, `Plain` border box with no leader or tail), and theme plus per-annotation `AnnotationStyle` overrides (`BorderColor`, `StrokeWidth`, `FillColor`, `TextColor`, `FontSize`, `FontWeight`, `Padding`, `CornerRadius`) with unified CSS color and font-weight handling (including CJK fallback weight) across `SvgRenderer` and `SkiaAnnotationRenderer`. Expose `theme`, `calloutStyle`, badge `label`, and per-annotation `style` in `Graft.Docs`, Scenario JSON (`v: 1`), sidecar `.graft.json` (`v: 1`), and MCP `graft_screenshot`. Issue #408. See section 16. |
| Q176 | Add strict collision-free auto-layout for callouts and badges backed by automatic same-frame leaf UI obstacle capture: add optional `includeObstacles` (`bool?`, default `false`) on `ScreenshotParams` / `ScreenshotOptions` and optional `obstacles` (`IReadOnlyList<ScreenshotElementBounds>?`) on `ScreenshotResult` (`ProtocolVersion.Current` stays `1`), collecting visible leaf interactive and display WPF elements in `WpfScreenshotProvider` (excluding layout containers and `>= 50%` backdrop shapes, deduplicated, capped at `512`, aligned with `dpi` and `Composite`). Add `AnnotationLayoutMode` (`Strict` default, `BestEffort`), `AnnotationLayoutException` (mapped to `GraftErrorCodes.ActionFailed` in `DocsScenarioAnnotationWriter`), explicit `Avoid` obstacles, and shared `CalloutLayoutEngine.ComputeLayout(AnnotatedScreenshot)` avoiding leaf obstacles, targets, highlight outer footprints, redacts, arrow shaft corridors (inflated segment-vs-rect intersection), and placed badges and callouts while preserving the 7-argument `PlaceCallout` overload. Issue #409. See section 16. |
| Q177 | User documentation and root `README.md` are English-only, matching `docs/language.md` and the removal of Japanese translation files in #436. No Japanese mirror tree is maintained. See section 17. |
| Q178 | User documentation lives under `docs/guide/` in Diataxis 4-quadrant layout (`README.md`, `tutorials/`, `how-to/`, `reference/`, `explanation/`, and `assets/`). Internal records (`docs/design.md`, `docs/roadmap.md`, `docs/conventions.md`, `docs/competitive-gap.md`, `docs/language.md`) stay under `docs/` and are never linked from `docs/guide/` or root `README.md` (`CONTRIBUTING.md` links to them). External user-facing repository files (`SECURITY.md`, `LICENSE`, `docs/scenario.schema.json`) are linked via full GitHub `main` URLs from `docs/guide/`. `docs/graft-core.md` and `docs/graft-msbuild.md` are retired in the final slice, and root `README.md` is slimmed into a concise entry page. See section 17. |
| Q179 | Build the static documentation site with Docusaurus 3 under `website/` using `pnpm` (`Node.js >= 22`). Author pages in plain CommonMark `.md` under `../docs/guide` (no MDX, JSX, or Docusaurus-only `:::` admonitions) so pages render cleanly on GitHub. Enable `@docusaurus/theme-mermaid`, `@easyops-cn/docusaurus-search-local`, dark and light color modes, Prism highlighting (`csharp`, `xml`, `json`, `powershell`, `bash`), and `'throw'` on broken links, anchors, Markdown links, and Markdown images. See section 17. |
| Q180 | Cover all 9 shipped NuGet packages (`Graft.Core`, `Graft.Instrumentation.Wpf`, `Graft.Instrumentation`, `Graft.Instrumentation.Analyzer`, `Graft.Protocol`, `Graft.TestUtilities`, `Graft.Docs`, `Graft.Docs.Skia`, and `Graft.McpServer` / `graft-mcp`), MSBuild `GraftTest` / `GRAFT001`, and Scenario JSON (`docs/scenario.schema.json`). Update sections 5 and 11 so `Graft.Docs`, `Graft.Docs.Skia`, and slices #211 through #213 are no longer marked planned or unshipped. See section 17. |
| Q181 | Write Tutorials and How-to guides from the published NuGet package and `.NET` tool consumer perspective (`dotnet add package`, `dotnet tool install -g Graft.McpServer`). Confine pre-tag and pre-1.0 distribution status notes to one `Status` block on root `README.md` and `docs/guide/README.md`. See section 17. |
| Q182 | Enforce four automated verification gates: (1) `ReferencePagesTests` checking 100% public surface coverage (including `Configuration=GraftTest` builds of `Graft.Instrumentation` and `Graft.Instrumentation.Wpf`, `GraftErrorCodes`, `ProtocolMethods`, `GraftEnvironmentNames`, all 9 package IDs, Scenario JSON actions, `[McpServerTool]` tools, MSBuild `GraftTest` / `GRAFT_TEST`, and `GRAFT001`), (2) `GuideSamplesTests` verifying `<!-- sample: <path>#<region> -->` character-for-character parity with compiled C# sources and validating Scenario JSON blocks via `ScenarioJson.Parse`, (3) `InternalReferencesTests` scanning `docs/guide/**/*.md`, `README.md`, shipped `src/` XML documentation files, and `src/**/*.cs` string literals parsed both with and without `GRAFT_TEST`, plus banning ASCII box-drawing diagrams in user docs and checking static image assets, and (4) `tools/build-docs.ps1` with `website/check-mermaid.mjs` verifying site builds and headless-browser Mermaid `<svg>` rendering. See section 17. |
| Q183 | Draw conceptual, architecture, and sequence diagrams in Mermaid only (no ASCII box-drawing diagrams). Embed reproducible static PNG/SVG visual assets under `docs/guide/assets/` for visual features (Action Timeline, failure report diff, and `Graft.Docs` / `Graft.Docs.Skia` annotations), generated interactively from `SampleWpfApp` via `tools/generate-doc-assets.ps1`. Hosted non-interactive CI checks file existence, PNG/SVG headers, and links without launching WPF. See section 17. |
| Q184 | Deploy the documentation site to GitHub Pages on pushes to `main` (and `workflow_dispatch`) via `.github/workflows/docs.yml` after PR build and Mermaid verification. Build and upload an offline `file://` hash-routed bundle (`GRAFT_SITE_FOR_FILES=1`, `baseUrl: '/'`) as `graft-docs-<version>.zip` (with `index.html` at root) from `.github/workflows/pack.yml` on `v[0-9]+.[0-9]+.[0-9]+` tags. Deliver implementation under tracking issue #438 and sub-issues #439 through #442 after this design PR merges. See section 17. |
| Q185 | Superseding Q177 for the built user documentation site, publish Japanese (`ja`) translations alongside English (`en`) using Docusaurus standard `i18n`. English under `docs/guide/` and root `README.md` remains canonical; code, tests, internal docs, `.agents/`, commits, Issues, and PRs remain English-only. Japanese user documentation lives under `website/i18n/ja/docusaurus-plugin-content-docs/current/` covering all 26 pages (`README.md`, 4 Tutorials, 10 How-to guides, 7 Reference pages, and 4 Explanation pages), with a `localeDropdown` switcher, `@easyops-cn/docusaurus-search-local` `language: ['en', 'ja']`, multi-locale Mermaid checks, and `Graft.Guide.Tests` parity and hygiene gates. See section 17 and `docs/language.md`. |
| Q186 | Auto-generate the four C# API reference pages (`docs/guide/reference/core-api.md`, `instrumentation-api.md`, `docs-annotation-api.md`, and `protocol-and-error-codes.md`) deterministically from compiled assemblies (with `Configuration=GraftTest` for `Graft.Instrumentation` and `Graft.Instrumentation.Wpf`) and shipped XML documentation (`*.xml`) via `tools/Graft.ApiDocGenerator`, rendering syntax-highlighted `csharp` declaration blocks with exact nullability and full structured XML doc tags (`<summary>`, `<typeparam>`, `<param>`, `<returns>`, `<exception>`, `<remarks>`, `<value>`, `<inheritdoc>`, and `<see cref>` cross-links). Keep `packages-and-msbuild.md`, `scenario-json.md`, and `mcp-server.md` hand-authored. Commit the generated Markdown files so they stay readable on GitHub, and enforce exact parity against generator output in `Graft.Guide.Tests`. Superseding Q185 for those four generated pages, remove their `website/i18n/ja/` copies so they remain English-only (XML doc source); `tools/build-docs.ps1` transiently stages them into `website/i18n/ja/docusaurus-plugin-content-docs/current/reference/` during site builds and cleans them up afterward so `onBrokenMarkdownLinks: 'throw'` remains strict for relative `.md` links in `ja` (both GitHub Pages and offline `file://` builds). `InternalReferencesTests` enforces 1:1 parity for the 22 hand-authored pages and forbids committed `i18n/ja/` overrides for the 4 generated pages. See section 17. |

## 11. Documentation screenshot and annotation architecture

### Current baseline and motivation

The `screenshot` wire method returns `ScreenshotResult` (`format`, `width`, `height`, `byteLength`, plus optional `pixelWidth`, `pixelHeight`, `dpiX`, `dpiY`, and `bounds`) followed by one raw PNG frame.
`WpfScreenshotProvider.CaptureOnUiThread` renders on the UI dispatcher with `RenderTargetBitmap`, crops element clips with `CroppedBitmap`, and composites open overlays (`ToolTip`, `ContextMenu`, and `Popup`) in `Composite`.

Both capture prerequisites now ship on `main`:

- `Composite` uses `VisualTreeHelper.GetDpi(window)` with DIP-scaled `DrawImage` placements, a transparent `Pbgra32` canvas (no white background fill), and `PopupRoot` host detection (PR [#282](https://github.com/YUKIKEDA/Graft/pull/282), [#192](https://github.com/YUKIKEDA/Graft/issues/192)).
- `ScreenshotResult` and `Graft.Core.Screenshot` carry `pixelWidth`, `pixelHeight`, `dpiX`, `dpiY`, and optional `bounds`, and requests accept optional `targets`, `paddingPx`, and `background` (PR [#313](https://github.com/YUKIKEDA/Graft/pull/313), [#210](https://github.com/YUKIKEDA/Graft/issues/210)).

Graft owns the in-process WPF visual tree, `UpdateLayout` flush, and scored selector resolution.
Reading bounds in a separate `getTree` call risks coordinate drift across DPI scales, window chrome offsets, and layout changes between dispatcher frames.
Measuring element bounds inside the same capture pass removes that drift.

### Atomic pixel-space coordinate contract

All new request and response fields are optional.
Existing callers keep working unchanged, and `ProtocolVersion.Current` stays `1`.

**Wire request (`screenshot` params)**

- Existing optional selector fields (`automationId`, `name`, `controlType`, `nearAutomationId`, and `nth`) still select an element clip. When omitted, Graft captures the target window and its open overlays.
- `targets` (optional array): selectors to measure in the same UI dispatcher pass as `RenderTargetBitmap.Render`. Each entry accepts an optional caller `id` and the same public selector fields. `child`, `sibling`, and `runtimeId` are not sent.
- `paddingPx` (optional non-negative integer): expands an element clip outward in rendered bitmap pixels. The crop rectangle clamps to `[0, bitmapPixelWidth]` and `[0, bitmapPixelHeight]`. For window captures, `paddingPx` is ignored because the bitmap already ends at the window bounds.
- `background` (optional string): `"transparent"`, `"theme"`, or `"white"`.
  - `"transparent"` leaves the destination bitmap alpha-clear so rounded corners and drop shadows work on light and dark pages.
  - `"theme"` fills with the target window's resolved `Background` brush when available, or leaves the canvas transparent otherwise.
  - `"white"` fills with solid white for print or legacy output.
  - For documentation and composite captures, `"transparent"` is the recommended default.

**Wire response (`ScreenshotResult`)**

Existing fields remain: `format` (`"png"`), `width`, `height`, and `byteLength`.
The atomic contract adds optional fields:

- `pixelWidth` and `pixelHeight`: exact integer pixel dimensions of the encoded PNG. They remove any DIP-versus-pixel ambiguity.
- `dpiX` and `dpiY`: actual horizontal and vertical DPI from `VisualTreeHelper.GetDpi`. `Composite` preserves this DPI instead of hardcoding `96`.
- `bounds` (optional array): resolved bounding boxes for `targets` (and, when set, the clipped element itself), each with `{ id?, automationId?, x, y, width, height }` in exact PNG pixel coordinates.

**Alignment and boundary rules**

1. Run `UpdateLayout`, `RenderTargetBitmap.Render`, `TransformToVisual`, DPI scaling (`dip * dpiScale`), crop subtraction, and `paddingPx` clamping synchronously in the same UI dispatcher frame.
2. When compositing multiple layers (window plus open `Popup`, `ToolTip`, or `ContextMenu`), transform every layer into one shared DPI coordinate space before computing the union rectangle and creating `RenderTargetBitmap(destW, destH, dpiX, dpiY, PixelFormats.Pbgra32)`.
3. Shift every returned target box by the final crop origin `(-cropX, -cropY)` and clamp it to `[0, pixelWidth]` and `[0, pixelHeight]`. Origin `(0, 0)` is always the top-left pixel of the output PNG.
4. Return `element.notFound` or `element.ambiguous` if an explicitly requested target selector fails to resolve. If a target resolves but does not intersect the cropped output PNG, omit it from `bounds`.
5. Target alignment tolerance is `<= 1 px` at 100%, 125%, 150%, and 200% DPI scales for both single-layer and `Composite` captures.
6. The agent never draws documentation annotations inside the app under test. `Graft.Core` stays free of image-encoding and native graphics dependencies. It only adds `DpiX`, `DpiY`, `PixelWidth`, `PixelHeight`, and `Bounds` to `Graft.Core.Screenshot` while keeping the existing 4-argument constructor compatible.

### Package separation

| Package                   | Native dependencies | Responsibility                                                                                                                          |
| ------------------------- | ------------------- | --------------------------------------------------------------------------------------------------------------------------------------- |
| `Graft.Instrumentation.Wpf` | WPF only (Windows) | Captures PNG bytes, preserves DPI, applies `paddingPx` and `background`, and measures `bounds` in one UI dispatcher frame.              |
| `Graft.Core`              | None                | Sends screenshot options and carries metadata (`PixelWidth`, `PixelHeight`, `DpiX`, `DpiY`, `Bounds`) on `Graft.Core.Screenshot`.       |
| `Graft.Docs`              | None (cross-platform) | Fluent annotation builder, auto-placement heuristic, `AnnotationTheme`, standalone SVG overlay generator, and sidecar `.graft.json`. |
| `Graft.Docs.Skia`         | `SkiaSharp` (optional) | Implements `IAnnotationRenderer` to bake annotations, CJK/Unicode text, and pixel-level redaction into self-contained PNG files. |

**`Graft.Docs` (zero native dependencies)**

- References `Graft.Core` and runs on both Windows and Linux with no native binaries.
- Exposes fluent extension methods on `Graft.Core.GraftSession` and `Graft.Core.Screenshot` (note: `Graft.Instrumentation.Screenshot.ScreenshotCapture` is an internal `#if GRAFT_TEST` agent type, so the public builder attaches to Core types).
- Supports five annotation types: `highlight`, `callout`, `badge` (numbered step), `arrow`, and `redact`.
- Uses a heuristic auto-placement pass so callout labels avoid overlapping highlighted elements and clipping outside image edges.
- Accepts `AnnotationTheme` tokens (accent color, stroke width, font family, badge radius, and spotlight dim color) so teams match their brand docs.
- Writes two pure-managed outputs:
  - Standalone SVG (1.1 or 2.0) that links or embeds the PNG and adds vector highlights, badges, arrows, callouts, and opaque redaction boxes.
  - Versioned sidecar `.graft.json` (see below).

**`Graft.Docs.Skia` (optional baked PNG renderer)**

- References `Graft.Docs` and `SkiaSharp`. Neither `Graft.Core` nor `Graft.Docs` ever references `SkiaSharp`.
- Scopes `SkiaSharp.NativeAssets.Win32` and `SkiaSharp.NativeAssets.Linux` strictly to `Graft.Docs.Skia` so CI runs cleanly on Windows and Linux.
- Produces self-contained PNG files for destinations that reject or strip SVG overlays (GitHub README, Word, PDF, Confluence, and Zendesk).
- Renders rounded highlight boxes, dim-spotlight masks, numbered badges, arrows, and callout bubbles with CJK and Unicode font fallback.
- Implements pixel-level redaction modes: `Solid`, `Blur`, and `Pixelate`. Each mode overwrites the underlying PNG pixels inside the redacted rectangle so secrets cannot be recovered from the output image.

**Redaction security boundary**

An SVG overlay `redact` box hides pixels only visually in the SVG layer.
If the PNG is linked externally or embedded unmodified inside the SVG, the original pixels remain recoverable.
Use `Graft.Docs.Skia` baked PNG output whenever screenshots contain secrets or personal data that must not be recoverable.

### Sidecar JSON schema (v: 1)

Graft writes an optional sidecar file (`<image>.graft.json`, or an explicit `sidecarPath`) next to the screenshot.
The top-level integer field `v` is `1`, matching the integer versioning used by the wire protocol and `docs/scenario.schema.json`.

Doc toolchains (Sphinx, MkDocs, Docusaurus) and localization scripts can read element bounding boxes and annotation definitions from this file and render localized callout labels without re-launching the app under test or re-capturing PNGs.

```json
{
  "v": 1,
  "image": {
    "path": "settings-dialog.png",
    "format": "png",
    "pixelWidth": 1200,
    "pixelHeight": 800,
    "dpiX": 144,
    "dpiY": 144,
    "background": "transparent"
  },
  "bounds": [
    { "id": "save", "automationId": "SaveButton", "x": 960, "y": 710, "width": 180, "height": 54 },
    { "id": "token", "automationId": "ApiTokenBox", "x": 320, "y": 240, "width": 640, "height": 48 }
  ],
  "theme": {
    "accentColor": "#2563EB",
    "strokeWidth": 3,
    "fontFamily": "Segoe UI",
    "badgeRadius": 14
  },
  "annotations": [
    { "type": "redact", "targetId": "token", "mode": "Pixelate" },
    { "type": "highlight", "targetId": "save" },
    { "type": "badge", "targetId": "save", "step": 1 },
    { "type": "callout", "targetId": "save", "label": "Save changes", "placement": "top" }
  ]
}
```

Versioning rules:

- Optional additive fields remain on `v: 1`.
- Breaking field renames, removals, or coordinate-space changes bump `v` to `2`.
- All coordinates in `bounds` are integers in the output PNG's pixel space with origin `(0, 0)` at the top-left corner.

### Scenario JSON and MCP integration

**Scenario JSON (`docs/scenario.schema.json`)**

The scenario document version `v` stays `1`.
The `screenshot` step gains optional fields while keeping existing steps (`action`, `path`, and optional `automationId` XOR `target`) unchanged:

- `paddingPx`: non-negative integer for element clips.
- `background`: `"transparent"`, `"theme"`, or `"white"`.
- `format`: `"png"` (default), `"svg"`, or `"bakedPng"`.
- `sidecarPath`: optional path for the `v: 1` sidecar JSON.
- `annotations`: optional array of annotation entries (`highlight`, `callout`, `badge`, `arrow`, and `redact`). Each entry selects its target with `automationId` XOR `target` (matching Q145). `arrow` specifies both source and destination selectors.

`ScenarioSchemaSyncTests` verifies parity between `docs/scenario.schema.json` and the parser and runner.

**MCP (`Graft.McpServer`)**

`graft_screenshot` exposes the same optional parameters (`paddingPx`, `background`, `format`, `sidecarPath`, and `annotations`).
It validates both `path` and `sidecarPath` through `McpPathPolicy` so writes stay inside the allowed roots.
The JSON tool result returns `pixelWidth`, `pixelHeight`, `dpiX`, `dpiY`, `bounds`, and the written output paths.

**Renderer registration**

`Graft.Core` and `Graft.McpServer` must not take an unconditional dependency on `SkiaSharp`.
Requesting `format: "bakedPng"` invokes a registered `IAnnotationRenderer` (provided by `Graft.Docs.Skia`).
When no renderer is registered, the step returns an explicit error instead of silently writing an unannotated PNG.

### Follow-up implementation slices

All five implementation slices (#192, #210, #211, #212, and #213) ship on `main`.

1. [#192](https://github.com/YUKIKEDA/Graft/issues/192) (PR [#282](https://github.com/YUKIKEDA/Graft/pull/282), shipped): fixed `Composite` origin, DPI, white background fill, and `PopupRoot` host detection.
2. [#210](https://github.com/YUKIKEDA/Graft/issues/210) (PR [#313](https://github.com/YUKIKEDA/Graft/pull/313), shipped): added atomic pixel-space `bounds`, `dpiX`/`dpiY`, `pixelWidth`/`pixelHeight`, `paddingPx`, and `background` to the `screenshot` protocol and `WpfScreenshotProvider`.
3. [#211](https://github.com/YUKIKEDA/Graft/issues/211): add `Graft.Docs` with fluent builder, auto-placement, SVG overlay generator, and `v: 1` sidecar JSON.
4. [#212](https://github.com/YUKIKEDA/Graft/issues/212): add optional `Graft.Docs.Skia` baked PNG renderer with pixel-level redaction and CJK font fallback.
5. [#213](https://github.com/YUKIKEDA/Graft/issues/213): extend Scenario JSON `screenshot` and MCP `graft_screenshot` with annotations and sidecar outputs.

## 12. Optional feature contracts (paste, transient wait, screenshot diff, and WebView2 CDP)

This section specifies the public APIs, wire and schema contracts, dependency boundaries, and test strategies for four optional WPF capabilities: clipboard paste (#116), transient notification wait (#117), screenshot expect and pixel diff (#119), and WebView2 CDP subtree integration (#93).

### Clipboard paste (#116 / V06)

**Public Core API**

- `ElementQuery.PasteAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default)` (relying on session `WaitOptions`, matching `SetValueAsync`, `SendKeysAsync`, and `TypeHumanAsync`).
- `PasteOptions` in `Graft.Core`: `bool RestoreClipboard { get; init; } = true`, `bool Redact { get; init; } = false`.
- `AgentConnection.PasteAsync(SelectorQuery target, string text, bool restoreClipboard = true, CancellationToken cancellationToken = default)` and `AgentConnection.PasteAsync(string automationId, string text, bool restoreClipboard = true, CancellationToken cancellationToken = default)` (following `AgentConnection` and `AgentConnection.SelectorOverloads.cs` conventions).
- `FailureSteps.Paste` for failure reports and timeline entries.
- Redaction: when `PasteOptions.Redact` (or Scenario/MCP `redact`) is `true`, or when the resolved target has `ControlType == "PasswordBox"`, the pasted text is masked (`OperationLog.RedactedValue`) in operation logs, timelines, failure reports (and scrubbed from exception messages), and MCP `graft_paste` output.

**Execution model**

- Runs in-process on the WPF UI thread via `IElementPaster` on `AgentBackend` and `WpfElementPaster` in `Graft.Instrumentation.Wpf`.
- Does not use `SendInput`, so it works reliably without foreground window focus.
- Sequence on the UI thread:
  1. Snapshot the current clipboard `IDataObject` on a best-effort basis using bounded retries for transient Win32 clipboard lock errors.
  2. Call `Clipboard.SetText(text)` (with the same bounded clipboard-lock retry).
  3. Focus the resolved target element.
  4. Execute `ApplicationCommands.Paste` against the target element, falling back to `TextBoxBase.Paste()` or `PasswordBox.Paste()` if needed.
  5. Restore the previous clipboard contents in a `finally` block by default (`PasteOptions.RestoreClipboard = true`).
- Returns `action.failed` when the target is not editable or paste-capable, or when clipboard access still fails after bounded retries.
- Clipboard caveats: best-effort restore cannot guarantee round-tripping of delayed-rendering (`WM_RENDERFORMAT`) or non-serializable process-private `IDataObject` formats. Because the Windows clipboard is shared per desktop session, the pasted text is briefly visible to other processes in the same session (such as clipboard managers) between `Clipboard.SetText` and restore.

**Wire protocol**

- Additive method `paste` (`ProtocolMethods.Paste`); `ProtocolVersion.Current` stays `1`.
- `PasteParams`: inherits `ElementTargetParams` (Q144: `automationId` / `name` / `controlType` / `nearAutomationId` / `nth`, plus optional `runtimeId` not sent by Core), required `text` (using `NullAsEmptyStringConverter` like `SetValueParams` and `SendKeysParams`: JSON `null` is coerced to `""`, while an omitted `text` property is rejected as `selector.invalid`), and optional `restoreClipboard` (defaults to `true`).

**Scenario JSON and MCP**

- Scenario JSON (`v: 1`): additive `paste` action accepting `automationId` XOR `target`, `text`, optional `restoreClipboard` (defaults to `true`), and optional `redact` (defaults to `false`).
- MCP (`Graft.McpServer`): `graft_paste` tool exposing the same parameters (`text`, `automationId` XOR `target`, optional `restoreClipboard`, optional `redact`) and applying mandatory `PasswordBox` redaction to tool output and diagnostics.

### Transient notification wait (#117 / W12)

**Public Core API**

- `TransientWaitOptions` in `Graft.Core`: `WaitOptions? Appear { get; init; } = null`, `WaitOptions? Disappear { get; init; } = null`, `bool ExpectDisappear { get; init; } = true`, and `Func<TreeNode, bool>? Predicate { get; init; } = null`.
- `ElementQuery.WaitForTransientAsync(TransientWaitOptions? options = null, CancellationToken cancellationToken = default)` returning `Task<TreeNode>`.
- Returns the captured `TreeNode` from the appearance phase so callers can assert toast text or attributes after the element has vanished.

**Semantics**

- Composite Core-side helper built purely on existing `getTree` polling (**no new wire method**).
- Phase 1 waits for the selector (and optional `Predicate`) to appear using `Appear` (falling back to session `WaitOptions`) and captures the matched `TreeNode`.
- Phase 2 waits for the element to disappear using `Disappear` (falling back to session `WaitOptions`) when `ExpectDisappear` is `true` (default).
- Throws `GraftException` (`action.timeout`) with `FailureSteps.WaitForTransient` and phase context (appear versus disappear) if either wait times out.

**Scenario JSON, MCP, and documentation**

- Scenario JSON (`v: 1`): additive `waitForTransient` action accepting `automationId` XOR `target`, optional `appearTimeoutMs`, `disappearTimeoutMs`, `expectDisappear` (defaults to `true`), `expectedName`, and `expectedNameContains`.
- MCP (`Graft.McpServer`): `graft_wait_for_transient` tool accepting the same input parameters (`automationId` XOR `target`, optional `appearTimeoutMs`, `disappearTimeoutMs`, `expectDisappear` default `true`, `expectedName`, `expectedNameContains`) and returning JSON metadata (`name`, `automationId`, `runtimeId`, `controlType`, and `disappeared`).
- Documentation: add a concise recipe in `docs/graft-core.md` and a sample test demonstrating transient toast verification.

### Screenshot expect and pixel diff (#119 / P03)

**Dependency boundary**

- **`Graft.Core` stays strictly free of `SkiaSharp`** and native graphics packages.
- Implement a minimal pure-managed PNG decoder and encoder inside `Graft.Core` using `System.IO.Compression.ZLibStream`, supporting 8-bit RGB, RGBA, Grayscale, and GrayscaleAlpha PNGs and scanline filters 0–4 (covering all PNGs produced by WPF's `PngBitmapEncoder`).
- Decompression-bomb and dimension caps: reject PNGs whose width or height exceeds `16,384` px or whose total pixel count exceeds `67,108,864` (64 MP), and bound the decompressed scanline buffer strictly to `height * (1 + width * bytesPerPixel)` bytes.
- Non-goals remain unchanged: video recording (P04) and full-desktop capture (P05) stay out of scope.

**Public Core API**

- `GraftSession.ExpectScreenshotAsync(string baselinePath, ScreenshotExpectOptions? options = null, CancellationToken cancellationToken = default)`
- `ElementQuery.ExpectScreenshotAsync(string baselinePath, ScreenshotExpectOptions? options = null, CancellationToken cancellationToken = default)`
- `ScreenshotMaskRegion(int X, int Y, int Width, int Height)` in `Graft.Core` (matching `ScreenshotElementBounds`'s integer pixel space and avoiding collisions with `Graft.Docs` layout types).
- Returns `ScreenshotDiffResult` with `Matched`, `Width`, `Height`, `DiffPixelCount`, `TotalPixelCount`, `DiffPixelRatio`, `BaselinePath`, `ActualPath`, `DiffPath`, and `BaselineUpdated`.

**Defaults and options (`ScreenshotExpectOptions`)**

- Strict defaults: `ChannelTolerance = 0` (`0`–`255` per-channel max absolute difference), `MaxDiffPixelRatio = 0.0` (`0.0`–`1.0`), `MaxDiffPixels = null` (optional absolute mismatched pixel cap `>= 0`). Reject `NaN`, `Infinity`, or out-of-range values for `ChannelTolerance`, `MaxDiffPixelRatio`, and `MaxDiffPixels`.
- `MaskRegions`: optional list of pixel-space rectangles (`ScreenshotMaskRegion`) excluded from comparison and shown neutralized in diff output.
- `UpdateBaseline`: `bool` (defaults to `false`; also enabled when environment variable `GRAFT_UPDATE_SNAPSHOTS` is `"1"` or `"true"`, case-insensitive). When enabled, creates or overwrites `baselinePath` and returns matched with `BaselineUpdated = true`.
- `DiffOutputDirectory`: optional directory for mismatch artifacts. When omitted, defaults deterministically to the sibling directory containing `baselinePath`.
- `CaptureOptions`: optional `ScreenshotCaptureOptions` (`PaddingPx`, `Background`, and related capture fields).

**Failure behavior**

- On a missing baseline (when not updating), a dimension mismatch, or a diff exceeding the configured threshold:
  - Writes `<baselineFileNameWithoutExt>.actual.png` and, when dimensions match, writes `<baselineFileNameWithoutExt>.diff.png` highlighting mismatched pixels in magenta/red over the dimmed actual image inside `DiffOutputDirectory` (or the sibling directory of `baselinePath` by default).
  - Throws `GraftException` (`GraftErrorCodes.ExpectFailed`, `"expect.failed"`, `FailureSteps.ExpectScreenshot`) with diff pixel count, ratio, dimensions, and artifact paths.

**Scenario JSON and MCP**

- Scenario JSON (`v: 1`): additive `expectScreenshot` action accepting `baselinePath`, optional `automationId` XOR `target` (omitting both captures the full target window), `channelTolerance`, `maxDiffPixelRatio`, `maxDiffPixels`, `maskRegions` (`[{ "x": int, "y": int, "width": int, "height": int }]`), `updateBaseline`, `diffOutputDir`, `paddingPx`, and `background`.
- MCP (`Graft.McpServer`):
  - `graft_expect_screenshot` tool exposing the same parameters, validating both `baselinePath` and `diffOutputDir` through `McpPathPolicy` so file access stays confined to allowed roots. `updateBaseline: true` is permitted only when `baselinePath` passes `McpPathPolicy`.
  - `McpPathPolicy.CanonicalizeScenario` (`CanonicalizeOperations`, including nested `group` steps) MUST also validate and canonicalize `expectScreenshot` (`baselinePath` and optional `diffOutputDir`) for `graft_run_scenario`.

### WebView2 CDP subtree and basic actions (#93)

**Scope and dependency boundary**

- Scope is **WebView2 only** (`Microsoft.Web.WebView2.Wpf.WebView2` via `CoreWebView2.CallDevToolsProtocolMethodAsync`). General `HwndHost` controls (WinForms and native Win32 child windows) remain outside the WPF visual tree.
- In-process `CoreWebView2.CallDevToolsProtocolMethodAsync` avoids opening a TCP `--remote-debugging-port` listener.
- **Zero new NuGet dependency in `Graft.Instrumentation.Wpf`**. Detect `WebView2` at runtime by reflection (`Type.FullName == "Microsoft.Web.WebView2.Wpf.WebView2"`), inspect `CoreWebView2`, and call `CallDevToolsProtocolMethodAsync(string methodName, string parametersAsJson)` behind an internal `IWebView2CdpBridge` abstraction so unit tests can inject a mock bridge without the WebView2 Runtime.

**Deadlock-free async integration**

- `IUiTreeProvider`, `IElementInvoker`, and `IElementValueSetter` gain default-implemented async methods (`GetTreeAsync`, `InvokeAsync`, `SetValueAsync`) called by `AgentPipeServer` (`AgentPipeDispatch.cs` / `AgentPipeServer.HandleConnectionAsync`).
- `WpfUiTreeProvider` walks the WPF visual tree synchronously on the UI `Dispatcher`, records discovered `WebView2` hosts and their window-relative DIP bounds, and awaits CDP calls off the UI dispatcher lock so `CoreWebView2` callbacks never deadlock.

**DOM-to-`TreeNode` mapping**

- Synthetic `RuntimeId`: the agent maintains a session-local `int` synthetic ID table (for example, negative `int` IDs allocated per walk/session) mapping `int syntheticRuntimeId -> (hostWebView2, backendNodeId)`. This keeps `TreeNode.RuntimeId` (`int`), `ElementTargetParams.RuntimeId` (`int?`), and `ProtocolVersion.Current == 1` intact.
- Q144 selector-based targeting: Core continues sending standard selector-based `ElementTargetParams` (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`) — never raw `runtimeId` over the wire. The agent resolves selectors against the merged WPF + WebView2 tree using the same scoring rules and hard gates, and routes matched synthetic WebView2 `int` IDs through the agent-local table to the WebView2 CDP bridge for `invoke` and `setValue`.
- `AutomationId`: HTML `id` attribute when non-empty, otherwise non-empty `data-testid`.
- `Name`: `aria-label`, falling back to accessible text, `innerText`, `value`, `alt`, or `title`.
- `ControlType`: mapped from ARIA `role` or HTML tag to match WPF control types (`button` → `Button`, `<input type="text"|...>` / `<textarea>` → `TextBox`, `<input type="password">` → `PasswordBox`, `<input type="checkbox">` → `CheckBox`, `<input type="radio">` → `RadioButton`, `a` → `Hyperlink`, `select` → `ComboBox`, and similar).
- Password privacy: `<input type="password">` values are omitted from `TreeNode.Value` (and `Name`) in `getTree`, matching `WpfVisualTreeWalker.cs` where `PasswordBox` values are intentionally omitted.
- `Bounds`: DOM `getBoundingClientRect()` (CSS pixels) translated into window-relative DIPs using the `WebView2` host's bounding box; respects `GetTreeOptions.MaxDepth` and `MaxNodes`.
- Graceful degradation: an uninitialized `CoreWebView2` (`null`) or a CDP error leaves the host node in the WPF tree without failing `getTree`, recording diagnostic context when appropriate.

**Basic actions**

- Safe JS execution: pass values and actions via CDP `Runtime.callFunctionOn` with JSON-serialized `arguments` (never raw JavaScript string interpolation).
- `invoke`: resolves the selector against the merged tree, maps the matched synthetic WebView2 `int` ID to `(hostWebView2, backendNodeId)`, and triggers a CDP click (`DOM.focus` + `Input.dispatchMouseEvent` or `Runtime.callFunctionOn` invoking `.click()`).
- `setValue`: resolves the selector to `(hostWebView2, backendNodeId)`, focuses the node via `DOM.focus`, sets its value on editable DOM nodes via `Runtime.callFunctionOn` with JSON-serialized `arguments`, and dispatches `input` and `change` events.

**Verification strategy**

- CI-safe unit tests in `Graft.Instrumentation.Wpf.Tests` / `Graft.Instrumentation.Tests` using a mock `IWebView2CdpBridge` covering tree merging, bounds translation, selector resolution, `invoke` and `setValue`, and graceful `null` `CoreWebView2` fallback.
- Optional real WebView2 E2E test skipped automatically when the WebView2 Runtime is unavailable.

### Follow-up implementation issues

1. [#116](https://github.com/YUKIKEDA/Graft/issues/116): implement clipboard paste (`PasteAsync`, wire `paste`, Scenario `paste`, MCP `graft_paste`).
2. [#117](https://github.com/YUKIKEDA/Graft/issues/117): implement transient notification wait (`WaitForTransientAsync`, Scenario `waitForTransient`, MCP `graft_wait_for_transient`, docs recipe, and sample test).
3. [#119](https://github.com/YUKIKEDA/Graft/issues/119): implement pure-managed PNG codec and screenshot pixel diff (`ExpectScreenshotAsync`, Scenario `expectScreenshot`, MCP `graft_expect_screenshot`).
4. [#93](https://github.com/YUKIKEDA/Graft/issues/93): implement reflection-based WebView2 CDP subtree merging and basic actions (`invoke` / `setValue`) with mock-CDP unit tests.

## 13. Ergonomics, determinism, and extensibility contracts (docs writer, step descriptions, scenario results, fixed DPI, dialog hooks, and environment variables)

This section specifies the public APIs, JSON schemas, wire contracts, security rules, and failure behavior for six follow-up capabilities: the shared docs annotation writer and selector overloads (#378), optional description metadata (#379), structured scenario execution results (#380), fixed capture DPI (#381), third-party dialog interception (#382), and launch environment variables (#383).

### Public scenario annotation writer and annotator selectors (#378)

**Shared writer in `Graft.Docs`**

- Add public `DocsScenarioAnnotationWriter` in `Graft.Docs` implementing `IScenarioAnnotationWriter`.
- `Graft.Docs` and `Graft.Core` keep zero dependency on `SkiaSharp`. Expose constructor `public DocsScenarioAnnotationWriter(IAnnotationRenderer? annotationRenderer = null)` so callers can supply an optional renderer for `format: "bakedPng"`.
- `Graft.McpServer` (`GraftRunScenarioTool` and `GraftAtomicTools.Screenshot`) delegates annotation compilation, target ID resolution, and SVG/sidecar/baked PNG output writing to `Graft.Docs` so `McpScenarioAnnotationWriter` and `McpScreenshotAnnotationHelper` do not duplicate logic already needed by non-MCP callers.

**Target resolution and validation**

- Resolve target IDs with the same selector-key deduplication rules as `ScenarioRunner.BuildScreenshotCaptureOptions` (`$"{query.AutomationId}\0{query.Name}\0{query.ControlType}\0{query.NearAutomationId}\0{query.Nth}"`), assigning the selector's `AutomationId` when unique or a collision-free fallback (`target-<index>`) when omitted or duplicated.
- Throw `GraftException` with `GraftErrorCodes.ActionFailed` when:
  - `annotations` is non-empty and `format` is `"png"`.
  - `format` is `"bakedPng"` and no `IAnnotationRenderer` is registered.
  - An annotation entry omits a required field (`type`, `label` for `callout`, positive `step` for `badge`, or source/destination selectors for `arrow`), or passes an unsupported `type`, `placement`, or `mode`.
- Existing `McpPathPolicy.EnsureAllowed` checks on `path` and `sidecarPath` stay in `Graft.McpServer`.

**`SessionScreenshotAnnotator` additions**

- Add `Selector` overloads alongside existing `string automationId` overloads for `Highlight`, `Callout`, `NumberedStep`, `Arrow`, and `Redact`. Keep existing `string` overloads unchanged.
- Reject `selector.HasFilter` (`Selector.Has`/`HasText`, marked `[JsonIgnore]` and unable to cross the wire) and empty selectors with `ArgumentException`. For valid wire selectors, reuse the same selector-key deduplication helper used by `ScenarioRunner.BuildScreenshotCaptureOptions` so duplicate selectors share one target ID and distinct selectors without `AutomationId` never collide.
- Add `WithPaddingPx(int? paddingPx)` forwarding `PaddingPx` into `ScreenshotCaptureOptions`. Throw `ArgumentOutOfRangeException` when `paddingPx` is negative.

### Optional description metadata on scenarios, groups, and steps (#379)

**Scenario model and schema**

- Keep `ScenarioDocument.CurrentVersion` at `1`.
- Add optional `string? Description { get; init; }` to `ScenarioDocument` and as an init-only property on `ScenarioOperation` so `GroupOperation` and every leaf operation inherit it without breaking positional record constructors.
- Preserve `Description` when `McpPathPolicy.CanonicalizeScenario` copies `ScenarioDocument` and when `CanonicalizeOperations` clones operations with `with`.
- Update `docs/scenario.schema.json` to accept optional `description` on the root document and on every step object, including `group`.
- Validation rule in `ScenarioJson`: if a JSON object contains the `description` property, its value must be a non-empty, non-whitespace string. Reject `null`, non-strings, `""`, and whitespace-only values.

**Core step tracking and diagnostics**

- Keep existing `GraftSession.BeginStep(string name)` and `GraftSession.StepAsync(string name, Func<Task> action)` overloads unchanged.
- Add `GraftSession.BeginStep(string name, string? description)` and `GraftSession.StepAsync(string name, string? description, Func<Task> action)`. When `description` is non-null, reject empty or whitespace-only values.
- `ScenarioRunner` passes `group.Description` into `session.StepAsync` when executing a `GroupOperation`.
- Store `Description` on `StepTracker.StepRecord` and `StepTracker.TimelineStepSnapshot`. Add `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` on `StepTracker.TimelineStepSnapshot.Description` because `OperationTimeline.CreateJsonOptions()` does not set `DefaultIgnoreCondition = WhenWritingNull`.
- `OperationTimeline`:
  - Emit `description` on each `timeline.json` `steps[]` object when non-null.
  - Render `description` in the self-contained HTML viewer using `textContent` (never `innerHTML`) so arbitrary text cannot inject HTML or script.
- `FailureReport`:
  - Add `StepDescription` (`[JsonPropertyName("stepDescription")]`, `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`).
  - Keep `stepPath` entries as name-only strings ordered from outermost to innermost active step.
  - Populate `stepDescription` from the innermost active step's description only (leave null when the innermost active step has no description, even if an outer step has one).
  - Preserve both `StepPath` and `StepDescription` when `GraftAtomicTools.ScrubReport` (`src/Graft.McpServer/Tools/GraftAtomicTools.cs`) rebuilds `FailureReport`.

### Structured scenario execution result and JSON export (#380)

**Result schema (`v: 1`)**

Add immutable result types in `Graft.Core.Scenario`:

- `ScenarioRunResult`: `v` (`1`), `name` (`string?`), `description` (`string?`), `status` (`"passed"` or `"failed"`), `startedAt` (`DateTimeOffset`), `finishedAt` (`DateTimeOffset`), `durationMs` (`double`), `totalSteps` (`int`), `passedSteps` (`int`), `failedSteps` (`int`), `steps` (`IReadOnlyList<ScenarioStepResult>`), and `error` (`ScenarioRunError?`). `totalSteps`, `passedSteps`, and `failedSteps` count leaf (non-`group`) operations.
- `ScenarioStepResult`: `action` (`string`), `name` (`string?`), `description` (`string?`), `groupPath` (`IReadOnlyList<string>?`, outermost to innermost enclosing group names), `status` (`"passed"` or `"failed"`), `durationMs` (`double`), `steps` (`IReadOnlyList<ScenarioStepResult>?`, omitted when null), `artifacts` (`ScenarioStepArtifacts?`), and `error` (`ScenarioRunError?`). `GroupOperation` emits its own `ScenarioStepResult` entry (`action: "group"`, `name`, optional `description`, `status`, `durationMs`, and nested `steps[]`).
- `ScenarioStepArtifacts`: optional output paths (`screenshotPath`, `sidecarPath`, `baselinePath`, `actualPath`, `diffPath`), omitted when null.
- `ScenarioRunError`: `code` (`string`), `message` (`string`), and optional `report` (`FailureReport?`).
- `ScenarioRunResultJson`: deterministic `System.Text.Json` serialization helper (camelCase property names, null omission, `v: 1`).
- Add `ScenarioRunResult.ThrowIfFailed()`, which throws `GraftException` carrying the recorded `code`, `message`, and `report` when `status` is `"failed"`.

**Runner entry points and output file**

- Keep `ScenarioRunner.RunAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)` returning `Task` and throwing `GraftException` on failure.
- Add `ScenarioRunner.RunWithResultAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)` returning `Task<ScenarioRunResult>`.
  - Captures `GraftException` failures (validation, launch, and step execution) into `ScenarioRunResult` with `status: "failed"` and `error` populated.
  - Does not swallow `OperationCanceledException` or argument validation exceptions such as `ArgumentNullException`.
- Add `string? ResultOutputPath { get; init; }` to `ScenarioRunOptions`.
  - Write the serialized `v: 1` `ScenarioRunResult` JSON inside a `finally` block for both `RunAsync` and `RunWithResultAsync`, creating missing parent directories.
  - Write the file even when a step fails. In `RunAsync`, a write failure throws `GraftException(GraftErrorCodes.ActionFailed, ...)` if the scenario succeeded and is best-effort (never masks the primary exception) if the scenario failed. In `RunWithResultAsync`, a `ResultOutputPath` write failure throws `GraftException(GraftErrorCodes.ActionFailed, ...)` (with `InnerException`) so broken output paths are never silently ignored.

**MCP `graft_run_scenario`**

- Add optional `resultPath` parameter, validated with `McpPathPolicy.EnsureAllowed(resultPath, "resultPath")`.
- Execute via `ScenarioRunner.RunWithResultAsync` (passing `ResultOutputPath` when `resultPath` is provided).
- On success, return the structured `v: 1` result payload while preserving existing top-level `name` and `operations` (top-level operation count).
- On failure, keep `IsError = true` and include `code`, `message`, optional `report`, and the structured result fields so callers can inspect completed steps and artifacts.

**Secret safety**

- Never emit unredacted secrets (`PasswordBox` text, `redact: true` paste values) or `launch.environment` values in `ScenarioRunResult`, exported JSON files, or MCP responses.

### Fixed capture DPI override (#381)

**Contract and validation**

- Keep `ProtocolVersion.Current` at `1` and `ScenarioDocument.CurrentVersion` at `1`.
- Add optional `dpi` (`double?`) on:
  - Wire: `ScreenshotParams.Dpi` (`[JsonPropertyName("dpi")]`, omitted when null).
  - Agent: `ScreenshotOptions.Dpi` (`#if GRAFT_TEST`).
  - Core: `ScreenshotCaptureOptions.Dpi`. `ScreenshotExpectOptions` uses it through `CaptureOptions`.
  - Docs: `SessionScreenshotAnnotator.WithDpi(double? dpi)`.
  - Scenario: `ScreenshotOperation.Dpi`, `ExpectScreenshotOperation.Dpi`, and `docs/scenario.schema.json`.
  - MCP: `graft_screenshot` and `graft_expect_screenshot`.
- Validation: when `dpi` is provided, it must be finite (`double.IsFinite`) and within `[24.0, 960.0]` inclusive. Reject `NaN`, `Infinity`, values below `24.0`, and values above `960.0` at each layer:
  - Wire (`RequestParamsReader.ReadScreenshotOptions` / `JsonMessageCodec` / `AgentPipeDispatch`): invalid `params.dpi` throws `InvalidParamsException`, mapped to `GraftErrorCodes.SelectorInvalid` (`"selector.invalid"`), matching existing `paddingPx` and `background` validation. Direct in-process calls to `WpfScreenshotProvider` with invalid `Dpi` throw `ElementActionException(GraftErrorCodes.ActionFailed, ...)`.
  - Core (`AgentConnection.ValidateScreenshotCaptureOptions` and `ScreenshotExpectEvaluator`): invalid `Dpi` throws `ArgumentOutOfRangeException` (matching `PaddingPx`).
  - Docs (`SessionScreenshotAnnotator.WithDpi(double? dpi)`): invalid non-null `dpi` throws `ArgumentOutOfRangeException` (matching `WithPaddingPx`).
  - Scenario JSON (`ScenarioJson`) and MCP (`graft_screenshot` / `graft_expect_screenshot`): invalid `dpi` throws `GraftException(GraftErrorCodes.ActionFailed, ...)` or returns `ToolResults.Error(GraftErrorCodes.ActionFailed, ...)`.

**Single-frame rendering semantics**

- When `dpi` is omitted (`null`), preserve `VisualTreeHelper.GetDpi(visual)`.
- When `dpi` is set, compute `scale = effectiveDpi / 96.0` (one WPF DIP is 1/96 inch) and apply `effectiveDpi` to both X and Y axes.
- In `WpfScreenshotProvider`, use the resolved effective DPI consistently in one UI dispatcher frame across:
  1. `RenderVisual`.
  2. Element crop and `paddingPx` calculation.
  3. `Composite` multi-layer composition (transform every layer into the shared effective DPI coordinate space before computing the union rectangle and allocating `RenderTargetBitmap`).
  4. `ApplyBackground`.
  5. Atomic `targets` to `bounds` mapping.
  6. `ScreenshotResult.DpiX` and `ScreenshotResult.DpiY`.
- Output `pixelWidth`, `pixelHeight`, `dpiX`, `dpiY`, and `bounds` match the encoded PNG pixels within `<= 1 px`.
- `ExpectScreenshotAsync` compares against the effective-DPI capture when `CaptureOptions.Dpi` is set.
- Existing safety limits remain enforced at the effective DPI: `MaxBitmapDimensionPx = 16_384` and `MaxBitmapBufferBytes = 256L * 1024 * 1024` (256 MiB).

### Third-party folder and file dialog interception (#382)

**Zero-dependency reflection patches**

- Keep `ProtocolVersion.Current` at `1` and reuse existing `DialogArm.OpenFile`, `DialogArm.SaveFile`, and `DialogArm.OpenFolder` state (no new wire methods).
- Add no new NuGet dependency to `Graft.Instrumentation.Wpf` (reuse the private `Lib.Harmony` dependency).
- Resolve and patch optional dialog types by reflection only:
  - `Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialog` (covering `CommonOpenFileDialog` with `IsFolderPicker` routing to `DialogArm.OpenFolder`, file mode including `Multiselect` routing to `DialogArm.OpenFile`, and `CommonSaveFileDialog` routing to `DialogArm.SaveFile`).
  - `System.Windows.Forms.FolderBrowserDialog`, `System.Windows.Forms.OpenFileDialog`, and `System.Windows.Forms.SaveFileDialog` via `System.Windows.Forms.CommonDialog.RunDialog(IntPtr)` (and concrete overrides when defined), routing to `DialogArm.OpenFolder`, `DialogArm.OpenFile`, and `DialogArm.SaveFile`.
- Verify target type and member signatures before patching. Never throw during `WpfGraft.Use()` when an optional assembly is absent or exposes an incompatible version.
- Leave unarmed calls running the real dialog unchanged.

**Lazy loading and idempotency**

- Patch assemblies that are already loaded during `WpfGraft.Use()` and subscribe once to `AppDomain.CurrentDomain.AssemblyLoad` for assemblies loaded later.
- Skip dynamic assemblies (`assembly.IsDynamic`).
- Avoid re-entrant deadlocks: `WpfGraft.Use()` must invoke Harmony patching and `AppDomain.CurrentDomain.AssemblyLoad` subscription outside `lock (Gate)` (relying on each patcher's own idempotent lock) to avoid lock-order deadlock with CLR assembly load callbacks. Keep the `AssemblyLoad` handler free of nested assembly loads.
- Patch each resolved `MethodBase` at most once (idempotent tracking via `HarmonyPatchOnce` or a per-`MethodBase` registry).
- Prevent double-consumption across inheritance or overloads: use a per-thread re-entrancy guard when an overridden dialog method invokes its base `RunDialog`, so one armed result is consumed at most once.

**Public `WpfDialogHooks` extensibility API**

- Add `DialogHookResult` and `WpfDialogHooks` in `namespace Graft.Instrumentation.Wpf` for custom and third-party pickers not covered by built-in reflection patches (compiled only under `GRAFT_TEST`).
- Match `WpfControlActions` packaging and safety: exclude both types from non-`GRAFT_TEST` builds (`Graft.Instrumentation.Wpf.csproj`), protect `WpfDialogHooks` under `GRAFT001`, and call `WpfDialogHooks.Clear()` automatically from `WpfGraft.ResetForTests()`.
- Register `WpfDialogHooks` in `src/Graft.Instrumentation.Analyzer/AgentStartRequiresGraftTestAnalyzer.cs`: add `WpfDialogHooksType` (`Graft.Instrumentation.Wpf.WpfDialogHooks`) to `ProtectedApiContext` and guard all 7 public methods (`RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear`) alongside `WpfControlActions`.
- Exact public signatures:

```csharp
public readonly record struct DialogHookResult(bool Canceled, IReadOnlyList<string> Paths)
{
    public string? Path => Paths.Count > 0 ? Paths[0] : null;
}

public static class WpfDialogHooks
{
    public static void RegisterOpenFolder(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static void RegisterOpenFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static void RegisterSaveFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static bool TryConsumeOpenFolder(out string[] paths, out bool canceled);
    public static bool TryConsumeOpenFile(out string[] paths, out bool canceled);
    public static bool TryConsumeSaveFile(out string? path, out bool canceled);
    public static void Clear();
}
```

- Behavior of `WpfDialogHooks`:
  - `DialogHookResult` delivers empty `Paths` and `Path == null` when `Canceled == true`, and at least one non-empty path when `Canceled == false`.
  - `targetMethod` must be non-null (throws `ArgumentNullException`). `applyResult` receives the nullable dialog instance (`null` for static factory methods) and `DialogHookResult`, populates instance properties as needed, and returns the stubbed return value (ignored for `void` methods, assigned to Harmony `ref object? __result` otherwise).
  - `RegisterOpenFolder` and `RegisterOpenFile` consume `DialogArm.OpenFolder` and `DialogArm.OpenFile` via `TryConsumePaths`; `RegisterSaveFile` consumes `DialogArm.SaveFile` via `TryConsume` (wrapped as a single-element `Paths` list).
  - When no arm is pending, the prefix returns `true` and executes the real dialog untouched. A re-entrancy guard prevents double-consumption across delegating overloads and base calls.
  - `Clear()` unpatches patches registered via `WpfDialogHooks.Register*` and clears the handler table (built-in Harmony patches stay installed). `WpfGraft.ResetForTests()` calls `WpfDialogHooks.Clear()` automatically.

### Environment variables in scenario launch, options, and MCP (#383)

**API and schema additions**

- Keep `ScenarioDocument.CurrentVersion` at `1` and `ProtocolVersion.Current` at `1`.
- Add optional `IReadOnlyDictionary<string, string>? Environment { get; init; }` to `LaunchOperation` (JSON `launch.environment`, added to `docs/scenario.schema.json`) and to `ScenarioRunOptions`.
- Add optional `environment` parameter (`Dictionary<string, string>?` / JSON object) to MCP `graft_launch` and `graft_run_scenario`.

**Validation and merge precedence**

- Reuse `AppProcessLauncher`'s reserved-key list: `GraftEnvironmentNames.Enable` (`GRAFT_ENABLE`), `GraftEnvironmentNames.PipeName` (`GRAFT_PIPE_NAME`), and `GraftEnvironmentNames.ConnectToken` (`GRAFT_CONNECT_TOKEN`), compared with `StringComparer.OrdinalIgnoreCase`.
- Validate at `ScenarioJson`, `ScenarioRunner`, and MCP `graft_launch` / `graft_run_scenario`:
  - Reject empty or whitespace-only keys with `GraftErrorCodes.ActionFailed`.
  - Reject case-insensitive duplicate keys (`StringComparer.OrdinalIgnoreCase`) within a single `launch.environment` JSON object or a single `ScenarioRunOptions.Environment` / MCP `environment` map (`GraftException(GraftErrorCodes.ActionFailed, ...)` / `ArgumentException`).
  - Reject non-string JSON values (including `null`, numbers, booleans, arrays, and objects) and `null` dictionary values with `GraftErrorCodes.ActionFailed`.
  - Reject reserved `GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, and `GRAFT_CONNECT_TOKEN` keys case-insensitively with `GraftErrorCodes.ActionFailed` instead of silently dropping them.
- Merge order in `ScenarioRunner`: start from `LaunchOperation.Environment`, then overlay `ScenarioRunOptions.Environment` using `StringComparer.OrdinalIgnoreCase` (Windows environment semantics) so across layers runtime options win on case-insensitive key collisions. Pass the merged dictionary to `LaunchOptions.Environment`.

**Secret safety**

- Never emit environment variable values in `OperationLog`, `FailureReport`, `ScenarioRunResult`, exception messages, or MCP responses. Validation errors may name the offending key only.

### Follow-up implementation issues

1. [#378](https://github.com/YUKIKEDA/Graft/issues/378): publish `DocsScenarioAnnotationWriter` in `Graft.Docs`, share it from `Graft.McpServer`, and add `Selector` overloads plus `WithPaddingPx` on `SessionScreenshotAnnotator`.
2. [#379](https://github.com/YUKIKEDA/Graft/issues/379): add optional `description` metadata to scenarios, groups, `GraftSession` steps, `StepTracker`, `OperationTimeline` (`textContent` HTML rendering), and `FailureReport.StepDescription`.
3. [#380](https://github.com/YUKIKEDA/Graft/issues/380): add `v: 1` `ScenarioRunResult`, `ScenarioRunner.RunWithResultAsync`, `ScenarioRunOptions.ResultOutputPath`, and MCP `graft_run_scenario` `resultPath` and structured output.
4. [#381](https://github.com/YUKIKEDA/Graft/issues/381): add optional bounded fixed capture `dpi` (`[24.0, 960.0]`) across protocol, agent, Core, Docs, Scenario, and MCP.
5. [#382](https://github.com/YUKIKEDA/Graft/issues/382): add reflection-based WindowsAPICodePack and WinForms dialog patches plus `WpfDialogHooks` (`GRAFT_TEST` and `GRAFT001`).
6. [#383](https://github.com/YUKIKEDA/Graft/issues/383): add validated, redacted `environment` support on `LaunchOperation`, `ScenarioRunOptions`, `ScenarioJson`, `ScenarioRunner`, and MCP `graft_launch` / `graft_run_scenario`.

## 14. Tree depth, window activation, graceful shutdown, and WPF display-text contracts

This section specifies the defaults, wire contracts, lifecycle semantics, error handling, and WPF text extraction rules for five usability fixes: deeper default trees and JSON `MaxDepth` (#386), best-effort window activation and pending dialog arm checks (#387), graceful shutdown with timeout kill fallback (#388), icon button `Name` resolution (#389), and display-text resolution for list, tab, and tree items (#390). All additions keep `ProtocolVersion.Current` at `1` and `ScenarioDocument.CurrentVersion` at `1`.

### Tree depth limits and JSON serializer MaxDepth (#386)

**Default limits**

- Raise `GetTreeOptions.DefaultMaxDepth` (`src/Graft.Instrumentation/Tree/GetTreeOptions.cs`) and `AgentConnection.DefaultTreeDepth` (`src/Graft.Core/AgentConnection.cs`) from `25` to `50`.
- Raise `GetTreeOptions.DefaultMaxNodes` and `AgentConnection.DefaultTreeMaxNodes` from `2000` to `4000`.
- Keep `GetTreeOptions.MaxAllowedDepth` at `100` and `GetTreeOptions.MaxAllowedNodes` at `50_000`.
- `GraftAtomicTools.MaxGetTreeDepth` and `GraftAtomicTools.MaxGetTreeMaxNodes` (`src/Graft.McpServer/Tools/GraftAtomicTools.cs`) already alias `AgentConnection.DefaultTreeDepth` and `AgentConnection.DefaultTreeMaxNodes`, so MCP ceilings rise to `50` and `4000` automatically. Update tests that assert the previous `25` and `2000` defaults (such as `McpAtomicToolsErrorTests.cs`).

**JSON serializer MaxDepth**

- Set `MaxDepth = 256` on:
  - `JsonMessageCodec.Options` (`src/Graft.Protocol/Framing/JsonMessageCodec.cs`)
  - `FailureReportJson.Options` (`src/Graft.Core/Diagnostics/FailureReportJson.cs`)
  - `ToolResults.JsonOptions` (`src/Graft.McpServer/Tools/ToolResults.cs`)
- In `ToolResults.Error` (`src/Graft.McpServer/Tools/ToolResults.cs:33`), pass `new JsonDocumentOptions { MaxDepth = 256 }` to `JsonNode.Parse(FailureReportJson.Serialize(report), documentOptions: new JsonDocumentOptions { MaxDepth = 256 })` (or switch to `JsonSerializer.SerializeToNode(report, FailureReportJson.Options)`). Default `JsonDocumentOptions` uses `MaxDepth = 64`, so without this option `ToolResults.Error` throws `JsonException` on depth-50 trees even after `FailureReportJson.Serialize` succeeds.
- Other `SerializeToNode` and `JsonDocument.Parse` call sites under `src/` already align or do not parse `FailureReport` or `TreeNode`: `GraftAtomicTools.Windows.cs:35` and `GraftAtomicTools.Actions.cs:426` already pass `JsonMessageCodec.Options` to `JsonSerializer.SerializeToNode`, while `ScenarioJson.cs:216`, `WebView2CdpActions.cs:393,461`, and `WebView2DomMapper.cs:80` parse scenario or CDP payloads rather than `FailureReport` or `TreeNode`.
- Each `TreeNode` consumes two JSON nesting levels (the node object and its `children` array). The default .NET `MaxDepth` of `64` rejects trees deeper than about 30 levels even though `GetTreeOptions.MaxAllowedDepth` is `100`. Setting `MaxDepth = 256` lets a depth-100 tree plus envelope and failure-report wrappers serialize and deserialize cleanly while still bounding pathological nesting.

### Window activation and pending dialog arm checks (#387)

**Best-effort activation helper**

- Add a non-throwing helper `TryActivateWindow(Window window)` (alongside `WpfInputInjection.ActivateWindow`, which stays strict and continues to throw `ElementActionException(GraftErrorCodes.ActionFailed, ...)` for `SendInput` paths so pointer and keyboard injection never target an unfocused window):
  1. Return immediately if `window` is null or its dispatcher has started or finished shutting down.
  2. If `window.WindowState == WindowState.Minimized`, set `window.WindowState = WindowState.Normal`.
  3. Wrap `window.Activate()`, `new WindowInteropHelper(window).EnsureHandle()`, and `InputInjector.SetForegroundWindow(...)` in a defensive `try/catch` that catches `InvalidOperationException` (closing or unshown windows) and ignores a `false` return from `SetForegroundWindow` (OS foreground lock denial in non-interactive CI), keeping `TryActivateWindow` strictly non-throwing.
  4. Call `WpfDispatch.Idle(window)`.
- Invoke `TryActivateWindow` from:
  - `WpfWindowHost.SwitchWindow(int windowId)`: update `_target` and `_targetWindowId` under `_gate`, then run `TryActivateWindow(window)` outside `_gate` so `WpfDispatch.Idle` cannot introduce re-entrant lock coupling (matching `InvokeGeometryOnUi`).
  - `WpfElementInvoker.InvokeOnUiThread(ElementSelector)`: call `TryActivateWindow` on the enclosing window (`Window.GetWindow(element) ?? Application.Current?.MainWindow`, or for a `Hyperlink`, the window enclosing `WpfElementResolve.FindEnclosingFrameworkElement(hyperlink)`) right before `InvokeValidatedTarget(target)`.
  - `WpfElementInvoker.BeginInvoke(ElementSelector)`: call `TryActivateWindow` inside the queued `dispatcher.BeginInvoke` callback after `ValidateInvokeTarget(target)` and before `InvokeValidatedTarget(target)`, so activation runs immediately before active-window-guarded commands such as Livet `InvokeActionOnlyWhenWindowIsActive` execute.

**Wire methods and backend seams**

- Keep `ProtocolVersion.Current` at `1`.
- Add constants in `ProtocolMethods` and entries in `ProtocolMethodCatalog.ParamTypes`:
  - `ProtocolMethods.ActivateWindow = "activateWindow"` with params type `WindowIdParams` (`{ "windowId"?: int }`). Omitting `windowId` targets the current target window. Returns an empty `ok: true` response (`result` omitted). Add an optional `windowId` reader in `RequestParamsReader` (keeping `ReadWindowId` strict via `RequireInt` for `switchWindow`), and update the XML doc on `WindowIdParams` (`src/Graft.Protocol/Messages/WindowIdParams.cs`) to cover both `switchWindow` and `activateWindow`.
  - `ProtocolMethods.GetDialogArms = "getDialogArms"` with params type `EmptyParams` (`{}`). Returns a `PendingDialogArmsResult` DTO (`Graft.Protocol.Messages`):

```json
{
  "openFile": false,
  "saveFile": false,
  "openFolder": false,
  "messageBox": false,
  "pendingCount": 0
}
```

- `openFile`, `saveFile`, and `openFolder` report `DialogArm.OpenFile.HasPendingArm`, `DialogArm.SaveFile.HasPendingArm`, and `DialogArm.OpenFolder.HasPendingArm` (`src/Graft.Instrumentation/Dialogs/DialogArm.cs`). `messageBox` reports `MessageBoxArm.HasPendingArm` (`src/Graft.Instrumentation/Dialogs/MessageBoxArm.cs`). `pendingCount` is the sum of the four booleans (`0` to `4`).
- `AgentPipeServer` (`src/Graft.Instrumentation/Pipe/AgentPipeDispatch.cs`) reads those static properties directly for `getDialogArms`, matching `armOpenFile`, `armSaveFile`, `armOpenFolder`, `armMessageBox`, and `getLastMessageBox`. `AgentBackend` is a `sealed class` (not an interface), so no new backend slot is added.
- Add default interface method `void ActivateWindow(int? windowId = null)` on `IWindowCatalog` (`src/Graft.Instrumentation/Windows/IWindowCatalog.cs`) throwing `ElementActionException(GraftErrorCodes.ActionFailed, ...)` by default so existing test doubles (`ShutdownAwareWindowCatalog`, `WindowFake`) keep compiling without edits. `WpfWindowHost` implements `ActivateWindow(int? windowId)` by resolving the window under `_gate` (throwing `ElementResolveException(GraftErrorCodes.WindowNotFound, ...)` if unknown or closed) and running `TryActivateWindow` outside `_gate`.

**Error handling by layer**

- `activateWindow`:
  - Unknown or closed `windowId`: `GraftErrorCodes.WindowNotFound` (`"window.notFound"`).
  - Non-integer `windowId` or non-object `params`: `InvalidParamsException` mapped to `GraftErrorCodes.SelectorInvalid` (`"selector.invalid"`).
  - Missing `WindowCatalog`: `GraftErrorCodes.ActionFailed` (`"action.failed"`).
  - OS foreground lock denial (`SetForegroundWindow` returns `false`): succeeds without error.
- `getDialogArms`: uses `MapAllFailed`, returning `GraftErrorCodes.ActionFailed` on unexpected failures.
- `GraftSession.ExpectDialogConsumedAsync`: calls `GetPendingDialogArmsAsync`; when `pendingCount > 0`, throws `GraftException` with `GraftErrorCodes.ExpectFailed` (`"expect.failed"`) listing every unconsumed dialog kind (`openFile`, `saveFile`, `openFolder`, `messageBox`) and attaches a failure report using `FailureSteps.ExpectDialogConsumed` (`"expectDialogConsumed"`).

**Core, Scenario, and MCP surface**

- `AgentConnection`: add `ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)` and `GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)`.
- `GraftSession`: add `ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)`, `GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)`, and `ExpectDialogConsumedAsync(CancellationToken cancellationToken = default)`.
- `FailureSteps`: add `ActivateWindow = ProtocolMethods.ActivateWindow`, `GetDialogArms = ProtocolMethods.GetDialogArms`, and `ExpectDialogConsumed = "expectDialogConsumed"`.
- Scenario JSON (`ScenarioDocument.CurrentVersion == 1`): add `ScenarioActions.ActivateWindow = FailureSteps.ActivateWindow` and `ActivateWindowOperation(int? WindowId = null)` accepting optional integer `windowId`.
- MCP: add `graft_activate_window` (optional `windowId`) and `graft_get_dialog_arms` (no parameters; returns `openFile`, `saveFile`, `openFolder`, `messageBox`, and `pendingCount`).

### Graceful shutdown with timeout kill fallback (#388)

**Wire method and backend seam**

- Keep `ProtocolVersion.Current` at `1`.
- Add `ProtocolMethods.Shutdown = "shutdown"` with `ProtocolMethodCatalog.ParamTypes` entry `EmptyParams` (`{}`). Use `MapAllFailed` in `AgentPipeDispatch` as the error mapper (returning `GraftErrorCodes.ActionFailed` on unexpected failures). Returns an empty `ok: true` response immediately after queueing close work on the UI dispatcher so the RPC does not block on `Window.Closing`, confirmation dialogs, or `Application.Exit`.
- Add default interface method `void RequestShutdown()` on `IWindowCatalog` throwing `ElementActionException(GraftErrorCodes.ActionFailed, ...)` by default so existing test doubles keep compiling.
- `WpfWindowHost.RequestShutdown()` gets `Application.Current?.Dispatcher`, returns immediately when shutdown has already started or finished, and calls `dispatcher.BeginInvoke(..., DispatcherPriority.Normal)` to snapshot `Application.Current.Windows.OfType<Window>().ToList()` and invoke `window.Close()` on each open window (ignoring `InvalidOperationException` if a window closes mid-iteration). This closes both direct `.exe` launches and `dotnet run` `.csproj` launches cleanly without relying on Win32 main-window handles.

**Options and validation**

- `LaunchOptions` (`src/Graft.Core/LaunchOptions.cs`):
  - Add `public static TimeSpan DefaultShutdownTimeout { get; } = TimeSpan.FromSeconds(5);`.
  - Add `public bool GracefulShutdown { get; init; } = true;`.
  - Add `public TimeSpan ShutdownTimeout { get; init; } = DefaultShutdownTimeout;`.
  - `TimeSpan.Zero` or `GracefulShutdown = false` skips `shutdown` and `CloseMainWindow` and calls `TryKill(_process)` immediately.
- `LaunchOperation` (`src/Graft.Core/Scenario/Operations/Session/LaunchOperation.cs`): add optional `bool GracefulShutdown = true` and `TimeSpan? ShutdownTimeout = null` mapped from Scenario `launch` properties `gracefulShutdown` (boolean) and `shutdownTimeoutSeconds` (finite number `>= 0` and `<= AgentConnection.MaxTimeout.TotalSeconds`). `ScenarioRunner.ToLaunchOptions` uses `launch.ShutdownTimeout ?? LaunchOptions.DefaultShutdownTimeout`.
- MCP `graft_launch` (`GraftAtomicTools.Launch`): add optional `bool gracefulShutdown = true` and `double? shutdownTimeoutSeconds = null` (defaulting to `LaunchOptions.DefaultShutdownTimeout` when omitted).
- Validation for negative or out-of-range (`> AgentConnection.MaxTimeout`) shutdown timeout:
  - Core (`Application.LaunchAsync`): throws `ArgumentOutOfRangeException`.
  - Scenario (`ScenarioJson`): throws `GraftException(GraftErrorCodes.ActionFailed, ...)`.
  - MCP (`graft_launch`): returns `ToolResults.Error(GraftErrorCodes.ActionFailed, ...)`.
- Preserve the existing internal constructor signature `GraftSession(Process, AgentConnection, TimelineOptions)` by adding a new overload for shutdown options instead of mutating it in place, because `tests/Graft.McpServer.Tests/McpExpectScreenshotTests.cs` reflects it by exact parameter types (`[typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)]`).

**`GraftSession.DisposeAsync()` sequence**

Use a guarded `TryHasExited(Process process)` helper (catching `InvalidOperationException` and returning `true` for unstarted or unassociated `Process` instances, matching `GraftSession.TryKill`) in steps 3 and 5 so `DisposeAsync` never throws before disposing `_connection` and existing test doubles (`new GraftSession(new Process(), connection)`) keep working cleanly.

1. Guard idempotency with `Interlocked.Exchange(ref _disposed, 1)`.
2. Finalize `_timeline` if present, capturing any exception in `primary`.
3. If `GracefulShutdown` is `true`, `ShutdownTimeout > TimeSpan.Zero`, and `!TryHasExited(_process)`:
   - Start a stopwatch for `ShutdownTimeout`.
   - Send `AgentConnection.ShutdownAsync(...)` bounded by the remaining timeout. Track `shutdownSent = true` when the RPC succeeds; catch any exception and leave `shutdownSent = false`.
4. Dispose `_connection` (closing the named pipe), recording the first exception in `primary` if `primary` is still null.
5. If `GracefulShutdown` is `true`, `ShutdownTimeout > TimeSpan.Zero`, and `!TryHasExited(_process)`:
   - Compute `remaining = ShutdownTimeout - stopwatch.Elapsed`.
   - If `remaining > TimeSpan.Zero`:
     - If `!shutdownSent`, call `_process.CloseMainWindow()` on a best-effort basis (catching exceptions when no main window handle exists or the process exits concurrently).
     - Await process exit via `WaitForExitAsync` up to `remaining` (catching `OperationCanceledException` when the timeout expires so execution always proceeds to `finally`).
   - If `remaining <= TimeSpan.Zero`, skip `_process.CloseMainWindow()` and proceed straight to `finally`.
6. In `finally`, call `TryKill(_process)` (a no-op when the process has already exited or is unstarted) and `_process.Dispose()`.
7. If `primary` is non-null, rethrow it via `ExceptionDispatchInfo.Capture(primary).Throw()`.

### Icon button Name resolution (#389)

**Fallback order in `WpfVisualTreeWalker.ResolveName`**

- Keep `ProtocolVersion.Current` at `1`.
- Preserve existing precedence for `AutomationProperties.GetName(element)`, `Window.Title`, `AccessText`, `TextBlock`, `TextBox`, and direct string or `AccessText` `Header` / `Content` (including `StripAccessKey` on controls whose default templates set `RecognizesAccessKey=True`).
- Apply child-text extraction only to `ButtonBase`, `HeaderedContentControl` / `HeaderedItemsControl` headers, and item containers covered in #390 so layout containers such as `Grid`, `StackPanel`, and `Window` do not concatenate unrelated descendant labels into a single container `Name`. For `HeaderedContentControl` and `HeaderedItemsControl` (such as `GroupBox`, `Expander`, `MenuItem`, `TabItem`, and `TreeViewItem`), inspect only the `Header` value or header presenter subtree, never body `Content` or child `Items`.
- Fallback order for `ButtonBase`:
  1. `AutomationProperties.GetName(element)` when non-empty.
  2. Direct `string` or `AccessText` `Content` (with `StripAccessKey`).
  3. Visible descendant `TextBlock` and `AccessText` text inside the button's visual subtree, extracted by the shared visible-text helper defined in #390.
  4. Static `element.ToolTip` text when steps 1 to 3 yield empty or whitespace-only text (icon-only `ButtonBase` only). Accept `string`, `AccessText`, `TextBlock`, `ToolTip` wrapping those, or `ContentControl` unwrapping to those. Do not reuse `WpfVisualTreeWalker.ReadToolTipContent`'s raw `Convert.ToString` fallback on arbitrary objects, and skip `PasswordBox`, non-visible visuals, and un-overridden `object.ToString()` CLR type names (including `ValueType.ToString()` on structs).
  5. `element.Name` when non-empty, or `string.Empty`.

**Shared visible-text extraction guards**

The helper shared by #389 and #390 enforces all of the following guards:

- Skip any visual with `Visibility != Visibility.Visible` (do not descend into `Hidden` or `Collapsed` subtrees).
- Skip `PasswordBox` and all of its descendants so `PasswordBox.Password` and template children are never surfaced.
- Track visited `DependencyObject` instances with `HashSet<DependencyObject>(ReferenceEqualityComparer.Instance)` to prevent cycles.
- Bound traversal to a maximum depth of `16` and a maximum of `128` visited nodes per element.
- Apply `StripAccessKey` when reading `AccessText`.
- Trim each non-empty text segment and join multiple distinct segments with a single space (`" "`).
- Never return un-overridden CLR type names (including custom `struct` types that inherit `System.ValueType.ToString()`). Call `ToString()` only when `method` from `type.GetMethod(nameof(object.ToString), BindingFlags.Public | BindingFlags.Instance, binder: null, types: Type.EmptyTypes, modifiers: null)` satisfies `method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)`.

### Display-text resolution for list, tab, and tree items (#390)

**Shared helper and call sites**

- Keep `ProtocolVersion.Current` at `1` and `ScenarioDocument.CurrentVersion` at `1`.
- Add one internal visible-text helper in `Graft.Instrumentation.Wpf` that enforces the guards from #389. It may share dotted `DisplayMemberPath` segment-traversal logic with `WpfDataGridCells.FormatComboItem`, while keeping `WpfDataGridCells.FormatComboItem`'s existing DataGrid behavior intact (including its `Convert.ToString` fallback) unless callers are intentionally updated.
- Call this helper from:
  - `WpfElementChooser.ResolveItemDisplayName(FrameworkElement? container, object? item)` (`ComboBox`, `ListBox`, `ListView`, and other `Selector` controls)
  - `WpfElementChooser.ResolveTabItemKey(TabItem? tabItem, object? item)` (`TabControl` and `TabItem`)
  - `WpfTreeSelector.FindTreeItem(ItemsControl parent, string segment, string path)` (`TreeView` and `TreeViewItem`)
  - `WpfVisualTreeWalker.ResolveName(FrameworkElement element)` for item containers (`ListBoxItem`, `ListViewItem`, `ComboBoxItem`, `TabItem`, and `TreeViewItem`) and `HeaderedContentControl` / `HeaderedItemsControl` headers (not arbitrary layout panels). For item containers, resolve `owner` via `ItemsControl.ItemsControlFromItemContainer(element)` and `item` via `owner.ItemContainerGenerator.ItemFromContainer(element)` when `owner is not null`; fall back to `element.DataContext` when `owner` is null or `item == DependencyProperty.UnsetValue`.

**Resolution order**

For an item `(ItemsControl? owner, FrameworkElement? container, object? item)`:

1. `AutomationProperties.GetName(container)` when `container` is non-null and non-empty (or `AutomationProperties.GetName(item as DependencyObject)` when `container` is null).
2. Direct `string` or `AccessText` on `Header` (`HeaderedContentControl` / `HeaderedItemsControl`, including `TabItem` and `TreeViewItem`) or `Content` (`ContentControl`, including `ListBoxItem`, `ListViewItem`, and `ComboBoxItem`), keeping existing `StripAccessKey` rules.
3. `owner?.DisplayMemberPath` when non-empty and `item` is non-null. Walk dotted property segments via reflection and format the resolved non-null value only if it is a `string` or a type that passes the #389 `ToString()` override predicate (`method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)`, which allows built-in primitives and enums while rejecting un-overridden `class` and `struct` CLR type names and hiding `new ToString()` methods). If a segment is missing or resolves to null, continue to step 4.
4. Visible `TextBlock` and `AccessText` text from the realized `container` visual tree using the #389 guards (skip non-visible visuals, skip `PasswordBox`, cycle guard, depth cap `16`, node cap `128`). For `HeaderedContentControl` and `HeaderedItemsControl`, walk only the `Header` / header presenter subtree so body `Content` and child `Items` are never concatenated into the item's label.
5. `item as string`, or `item.ToString()` only when the runtime type passes the #389 override predicate (`method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)`). Never return un-overridden CLR type names.
6. Otherwise `string.Empty`.

**Tree and selector matching semantics**

- `WpfTreeSelector.FindTreeItem` runs two ordinal matching passes over sibling `TreeViewItem` containers under `parent`:
  1. Match `AutomationProperties.GetAutomationId(container)` (same contract as `WpfItemContainers.FindUniqueContainer<TreeViewItem>`). Return on 1 match; throw `ElementResolveException(GraftErrorCodes.ElementAmbiguous, ...)` on 2 or more matches.
  2. Only when pass 1 finds 0 matches, match resolved display text from the shared helper (passing `parent` as `owner` and `parent.Items[i]` as `item`). Return on 1 match; throw `ElementResolveException(GraftErrorCodes.ElementNotFound, ...)` on 0 matches; throw `ElementResolveException(GraftErrorCodes.ElementAmbiguous, ...)` on 2 or more matches.
- Re-realize virtualized containers if recycled during duplicate checks, matching `WpfItemContainers.FindUniqueContainer<TContainer>`.
- `ComboBox`, `ListBox`, `ListView`, and `TabControl` continue exact ordinal matching on the resolved display text, throwing `GraftErrorCodes.ElementNotFound` on 0 matches and `GraftErrorCodes.ElementAmbiguous` on ties.

### Follow-up implementation issues

1. [#386](https://github.com/YUKIKEDA/Graft/issues/386): raise default tree limits to `50` / `4000`, set `JsonSerializerOptions.MaxDepth = 256` in `JsonMessageCodec`, `FailureReportJson`, and `ToolResults`, and pass `new JsonDocumentOptions { MaxDepth = 256 }` (or use `SerializeToNode`) in `ToolResults.Error`.
2. [#387](https://github.com/YUKIKEDA/Graft/issues/387): add best-effort `TryActivateWindow` on switch/invoke, wire methods `activateWindow` and `getDialogArms`, Core `ActivateWindowAsync` / `GetPendingDialogArmsAsync` / `ExpectDialogConsumedAsync`, Scenario `activateWindow`, and MCP `graft_activate_window` / `graft_get_dialog_arms`.
3. [#388](https://github.com/YUKIKEDA/Graft/issues/388): add wire method `shutdown`, `LaunchOptions.GracefulShutdown` / `ShutdownTimeout`, Scenario `launch` fields, MCP `graft_launch` parameters, and graceful `GraftSession.DisposeAsync()` with `CloseMainWindow` and `TryKill` fallback.
4. [#389](https://github.com/YUKIKEDA/Graft/issues/389): resolve `ButtonBase` `Name` from visible child `TextBlock`/`AccessText` text and icon-only static `ToolTip` fallback in `WpfVisualTreeWalker.ResolveName`.
5. [#390](https://github.com/YUKIKEDA/Graft/issues/390): share visible-text extraction (`DisplayMemberPath`, `DataTemplate` visuals, overridden-only `ToString()`) across `ComboBox`, `ListBox`, `ListView`, `TabControl`, `TreeView`, and `getTree` item containers.

## 15. Timeout overrides, selector filtering, DataGrid rowWhere, and extended drag contracts

This section specifies the public APIs, Scenario JSON schema, additive wire contracts, validation rules, and WPF execution semantics for three ergonomics additions: condition-based timeout overrides (#399), selector filtering in Scenario and MCP plus virtualized `DataGrid` `rowWhere` targeting (#400), and extended drag with right/middle buttons, same-element DIP/ratio coordinates, and modifier keys (#401). All additions keep `ProtocolVersion.Current` at `1` and `ScenarioDocument.CurrentVersion` at `1`.

### Scenario and Core timeout overrides (#399)

**No fixed sleep step**

Graft does not add a fixed `sleep` or `delay` step in Scenario JSON, `Graft.Core`, or MCP. Every timeout in this contract bounds a condition-based wait or polling loop.

**Scenario JSON root `waitOptions` and precedence**

- Add optional root property `waitOptions` to `docs/scenario.schema.json` and `ScenarioJson.AllowedRootProperties`.
- `waitOptions` is a closed JSON object (`additionalProperties: false`) with optional positive 32-bit integer fields (`1` to `int.MaxValue`):
  - `actionTimeoutMs`: default pre-action wait budget in milliseconds.
  - `expectTimeoutMs`: default wait and expect polling budget in milliseconds.
  - `pollIntervalMs`: delay between tree polls in milliseconds.
- Represent parsed root options as `public sealed record ScenarioWaitOptions(TimeSpan? ActionTimeout = null, TimeSpan? ExpectTimeout = null, TimeSpan? PollInterval = null)` in `Graft.Core.Scenario`, exposed via `public ScenarioWaitOptions? WaitOptions { get; init; }` on `ScenarioDocument`.
- Preserve `WaitOptions` when `McpPathPolicy.CanonicalizeScenario` (`src/Graft.McpServer/Security/McpPathPolicy.cs`) copies `ScenarioDocument`.
- Add `public WaitOptions? WaitOptions { get; init; }` to `ScenarioRunOptions` (`src/Graft.Core/Scenario/ScenarioRunOptions.cs`).
- Apply the resolved `WaitOptions` to `holder.Session.WaitOptions` right after `LaunchOperation` completes in `ScenarioRunner`.
- Precedence order (highest to lowest):
  1. Per-step `timeoutMs` (or existing step-specific budgets: `launch.timeoutSeconds`, `waitForTransient.appearTimeoutMs`, `waitForTransient.disappearTimeoutMs`, and `waitForStable.timeoutMs`).
  2. `ScenarioRunOptions.WaitOptions` when non-null (caller runtime override, matching `ScenarioRunOptions.AppPath` and `ScenarioRunOptions.Environment`). It replaces Scenario JSON root `waitOptions` as a whole and keeps `WaitOptions`' existing `<= TimeSpan.Zero` fallback semantics (`ResolvedActionTimeout`, `ResolvedExpectTimeout`, `ResolvedPollInterval`), matching `GraftSession.WaitOptions` and `ElementQuery.WithWaitOptions(WaitOptions)`.
  3. Scenario JSON root `waitOptions` (each non-null property overrides the matching `WaitOptions` default; omitted properties fall back to `WaitOptions` defaults).
  4. `WaitOptions` defaults (`ActionTimeout = 5s`, `ExpectTimeout = 10s`, `PollInterval = 100ms`).

**Per-step `timeoutMs` on Scenario operations**

- Add `public abstract record TimedScenarioOperation(string Action) : ScenarioOperation(Action)` with init-only `public int? TimeoutMs { get; init; }`. Every leaf operation that accepts `timeoutMs` (except `WaitForStableOperation`, which already defines positional `int? TimeoutMs = null` and remains a direct subclass of `ScenarioOperation` so no `CS0108` member hiding occurs) inherits from `TimedScenarioOperation`, preserving all existing positional record constructors and keeping `TimeoutMs` unrepresentable on non-waiting steps.
- `ScenarioJson.AllowedStepProperties` and `docs/scenario.schema.json` allow optional `timeoutMs` (positive 32-bit integer `1` to `int.MaxValue`) on:
  - Wait steps: `waitFor`, `waitForStable` (existing), `waitForWindow`, `waitForWindowClosed`, and `invokeOpeningWindow` (applies to both the pre-action wait and the new-window wait).
  - Expect steps: `expectName`, `expectNameContains`, `expectNameMatches`, `expectSelected`, `expectExpanded`, `expectChecked`, `expectEnabled`, `expectVisible`, `expectFocused`, `expectValue`, `expectToolTip`, `expectGone`, `expectCount`, `expectCellText`, and `expectScreenshot` (applies to element-target presence wait; accepted without polling when no element target is set).
  - Element action steps: `invoke`, `rightClick`, `doubleClick`, `hover`, `drag`, `clickAt`, `wheel`, `moveHuman`, `clickHuman`, `doubleClickHuman`, `dragHuman`, `wheelHuman`, `setValue`, `toggle`, `sendKeys`, `typeHuman`, `pressKeys`, `paste`, `screenshot` (applies to element-clip presence wait; accepted without polling when capturing the whole window), `scrollIntoView`, `select`, `selectMany`, `selectMenu`, `selectTree`, `expand`, `collapse`, `highlight`, `dropFiles`, `getCellText`, `setCellValue`, `selectCell`, `selectRow`, `clickColumnHeader`, `addRow`, and `deleteSelectedRows`.
- Exclude `timeoutMs` from:
  - `launch` (uses `timeoutSeconds` and `shutdownTimeoutSeconds`).
  - `waitForTransient` (uses per-phase `appearTimeoutMs` and `disappearTimeoutMs`).
  - `group` (logical container only; keeps timeout budgets explicit on leaf steps).
  - Non-waiting immediate session actions: `clearHighlight`, `expectNoBindingErrors`, `listWindows`, `switchWindow`, `resizeWindow`, `moveWindow`, `setWindowState`, `activateWindow` (#387), `armOpenFile`, `armOpenFileCancel`, `armSaveFile`, `armSaveFileCancel`, `armOpenFolder`, `armOpenFolderCancel`, `armMessageBox`, `setFixedTime`, and `advanceTime`.
- Reject `timeoutMs` on excluded steps as an unknown property in `ScenarioJson` (`GraftErrorCodes.ActionFailed`) and `docs/scenario.schema.json`. Validate programmatic `ScenarioDocument` instances in `ScenarioRunner` so any non-null `ScenarioWaitOptions` field that is `<= TimeSpan.Zero` or `> TimeSpan.FromMilliseconds(int.MaxValue)` and any `TimeoutMs <= 0` throw `GraftException(GraftErrorCodes.ActionFailed, ...)`. By contrast, `ScenarioRunOptions.WaitOptions` keeps `WaitOptions`' existing `<= TimeSpan.Zero` fallback semantics (`ResolvedActionTimeout`, `ResolvedExpectTimeout`, `ResolvedPollInterval`) rather than throwing on non-positive `TimeSpan` fields.
- `McpPathPolicy.CanonicalizeOperations` clones operations with `with`, so `TimeoutMs` is preserved automatically on rewritten steps (`screenshot`, `expectScreenshot`, `dropFiles`).

**Core C# APIs and MCP**

- Add internal `SessionContext.WithWaitOptions(WaitOptions waitOptions)` (`src/Graft.Core/SessionContext.cs`) sharing all session collaborators with the supplied `WaitOptions`.
- Add two immutable query methods on `ElementQuery` (`src/Graft.Core/ElementQuery.cs`), preserving `_selector` and `_relativeSteps`:
  - `public ElementQuery WithWaitOptions(WaitOptions waitOptions)`: throws `ArgumentNullException` when `waitOptions` is null; returns a new `ElementQuery` bound to `waitOptions` and keeps `WaitOptions`' existing `<= TimeSpan.Zero` fallback semantics (`ResolvedActionTimeout`, `ResolvedExpectTimeout`, `ResolvedPollInterval`).
  - `public ElementQuery WithTimeout(TimeSpan timeout)`: validates `timeout > TimeSpan.Zero && timeout <= AgentConnection.MaxTimeout` (throwing `ArgumentOutOfRangeException` otherwise); returns a new `ElementQuery` whose `WaitOptions` copies current `PollInterval`, `RequireStable`, `RequireUnoccluded`, `StableFrames`, `StabilitySampleInterval`, and `StabilityTolerance`, and sets both `ActionTimeout = timeout` and `ExpectTimeout = timeout`.
- Keep existing `GraftSession.WaitForWindowAsync` and `GraftSession.WaitForWindowClosedAsync` signatures unchanged for binary and source compatibility, and add unambiguous timeout overloads with required `TimeSpan timeout` first:
  - `public Task<WindowInfo> WaitForWindowAsync(TimeSpan timeout, string? title = null, string? automationId = null, bool switchTo = true, CancellationToken cancellationToken = default)`
  - `public Task WaitForWindowClosedAsync(TimeSpan timeout, string? title = null, string? automationId = null, CancellationToken cancellationToken = default)`
  - Validate `timeout > TimeSpan.Zero && timeout <= AgentConnection.MaxTimeout` (throwing `ArgumentOutOfRangeException` otherwise). Putting the required `TimeSpan` first prevents C# overload ambiguity on existing calls such as `WaitForWindowAsync(title: "Dialog")` while allowing both `WaitForWindowAsync(TimeSpan.FromSeconds(20), title: "Dialog")` and `WaitForWindowAsync(title: "Dialog", timeout: TimeSpan.FromSeconds(20))`.
- MCP `graft_run_scenario` (`src/Graft.McpServer/Tools/GraftRunScenarioTool.cs`) honors root `waitOptions` and per-step `timeoutMs` automatically through `ScenarioJson` and `ScenarioRunner`.

### Selector filtering in Scenario and MCP, and virtualized DataGrid rowWhere (#400)

**Part A: General selector filtering in Scenario JSON and MCP**

- Keep `ProtocolVersion.Current` at `1` and wire `SelectorQuery` / `ElementTargetParams` flat (Q144). Core evaluates filtered and chained selectors over `getTree` and disambiguates the matched node to flat wire fields via `ElementQuery.TargetFor` and `ElementQuery.ResolveDragDestination`.
- Extend `Selector` (`src/Graft.Core/Selectors/Selector.cs`):
  - Remove `[JsonIgnore]` from `Has` (`Selector?`) and `HasText` (`string?`).
  - Add `public Selector? Child { get; init; }` (direct child narrowing, matching `ElementQuery.Child`).
  - Add `public Selector? Descendant { get; init; }` (strict descendant narrowing across the matched element's subtree, covering real WPF templates where `Border`, `ContentPresenter`, and `Grid` sit between a `ListBoxItem` or `DataGridRow` and inner controls).
  - Add `public const int MaxNestingDepth = 8;`.
  - Update `internal bool HasFilter => Has is not null || HasText is not null || Child is not null || Descendant is not null;`, and carry `Child` and `Descendant` in `WithNth` and `Filter`.
- Add `public ElementQuery Descendant(Selector selector)` on `ElementQuery` (with `DescendantStep(Selector)` and `FailureReportRelativeStep` `kind: "descendant"`).
- Add optional `Child` (`[JsonPropertyName("child")]`) and `Descendant` (`[JsonPropertyName("descendant")]`) to `FailureReportSelector` (`src/Graft.Core/Diagnostics/FailureReportSelector.cs`) and preserve them in `FromSelector` and `ToSelector`.
- Validation and evaluation rules in `TreeSelector` (`src/Graft.Core/Selectors/TreeSelector.cs`):
  - Every `Selector` node in top-level, `Has`, Scenario JSON, and MCP contexts must specify at least one base match criterion (`AutomationId`, `Name`, `ControlType`, or `NearAutomationId`) so `SelectorScoring` can reach `SelectorWeights.Threshold`. (`ValidateRelativeSelector` continues allowing `Nth`-only for C# `ElementQuery.Child`.)
  - `HasText`, when non-null, must be non-empty and non-whitespace. It performs an ordinal substring match against own or descendant `Name` or `Value`.
  - `Child` and `Descendant` are mutually exclusive on the same `Selector` object. Setting both fails with `GraftErrorCodes.SelectorInvalid` in Core/MCP and `GraftErrorCodes.ActionFailed` in `ScenarioJson`.
  - Total nesting depth across `Has`, `Child`, and `Descendant` is capped at `Selector.MaxNestingDepth` (`8`; root selector is depth `0`, each hop into `Has`, `Child`, or `Descendant` adds `1`). Depth greater than `8` fails with `GraftErrorCodes.SelectorInvalid` in Core/MCP and `GraftErrorCodes.ActionFailed` in `ScenarioJson`.
  - Evaluation order on a `Selector`: resolve the outer node's base criteria, `Has`, `HasText`, and `Nth` to produce `parents`; if `Child` is set, narrow to matching direct children via `ResolveChildren` and recursively evaluate any nested `Child`/`Descendant`; if `Descendant` is set, search strict descendants (`parent.Children` subtrees, excluding `parent`) via `FindBestTies` and recursively evaluate any nested `Child`/`Descendant`, deduplicating matches in tree order.
  - `SelectorHealer.TryGetAutoHeal` continues returning `false` whenever `failedSelector.HasFilter` is `true` so relational predicates are never dropped.
- Screenshot annotations boundary:
  - Atomic same-frame `screenshot.targets` travel on the wire as flat `SelectorQuery` values, so `ScreenshotTargetRegistry.Validate` (`src/Graft.Core/Scenario/ScreenshotTargetRegistry.cs`) continues rejecting `selector.HasFilter` (now covering `Has`, `HasText`, `Child`, and `Descendant`).
  - Top-level `screenshot` and `expectScreenshot` clip targets still support full `Selector` filtering because Core resolves the clipped element via `getTree` before sending the flat wire query.
- Scenario JSON (`docs/scenario.schema.json`, `ScenarioJson`, `ScenarioSchemaSyncTests`):
  - Extend `$defs.target` to the 9 non-`[JsonIgnore]` `Selector` properties (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`, `has`, `hasText`, `child`, `descendant`), with `has`, `child`, and `descendant` referencing `#/$defs/target` and `not: { required: ["child", "descendant"] }`. This stays synchronized with `ScenarioSchemaSyncTests.ParserAllowlists_MatchSchema`.
  - Add `$defs.wireTarget` (the 5 flat fields only) and reference it from `screenshot.annotations[]` (`target`, `from`, `to`). `ScenarioJson.CompileScreenshotAnnotation` and `McpScreenshotAnnotationHelper` reject filtered selectors on annotations.
- MCP (`Graft.McpServer`):
  - `ModelContextProtocol` 2.2.0 (`McpServerTool.Create`) exports recursive `Selector` parameters using valid JSON Pointer `$ref` entries; existing `Selector? target` / `Selector? to` tool signatures unlock `has`, `hasText`, `child`, and `descendant` across atomic MCP tools automatically.
  - Update `McpSelectors.RequireObject` (`src/Graft.McpServer/Tools/McpSelectors.cs`) to recursively validate `Has`, `HasText`, `Child`, `Descendant`, `child` XOR `descendant`, non-whitespace `HasText`, and `Selector.MaxNestingDepth` (throwing `GraftErrorCodes.SelectorInvalid`), and update `McpSelectors.ToSummary` to include those fields when set.
  - Update `McpSelectorsTests.Selector_JsonSerialization_OmitsCoreOnlyFilters` to assert the updated Q171 JSON serialization behavior while confirming wire `SelectorQuery` remains flat.

**Part B: Virtualized `DataGrid` text-condition row targeting**

- Add `DataGridRowMatchModes` in `Graft.Protocol`:
  - `public const string Exact = "exact";` (default, `StringComparison.Ordinal` equality).
  - `public const string Contains = "contains";` (`StringComparison.Ordinal` substring).
  - `public static IReadOnlyList<string> All { get; }` and `public static bool IsValid(string? value)`.
  - `value` may be empty (`""`) for `"exact"`, and must be non-empty (`value.Length > 0`) for `"contains"`.
- Additive wire DTOs (`ProtocolVersion.Current` stays `1`):
  - Add `DataGridRowWhereParams` (`Graft.Protocol.Messages`): `[JsonPropertyName("columnKey")] string? ColumnKey`, `[JsonPropertyName("value")] string? Value`, `[JsonPropertyName("match")] string? Match`.
  - Extend `SelectRowParams` (`src/Graft.Protocol/Messages/SelectRowParams.cs`) with optional `[JsonPropertyName("match")] public string? Match { get; init; }`.
  - Extend `CellParams` (`src/Graft.Protocol/Messages/CellParams.cs`, shared by `getCellText`, `setCellValue`, and `selectCell`) with optional `[JsonPropertyName("rowWhere")] public DataGridRowWhereParams? RowWhere { get; init; }`.
- Wire parsing (`src/Graft.Instrumentation/Pipe/RequestParamsReader.cs`):
  - `ReadSelectRow`: validate optional `match` (defaults to `"exact"`; unknown match mode or empty `value` with `"contains"` throws `InvalidParamsException` mapped to `GraftErrorCodes.SelectorInvalid`).
  - `ReadCellCore`: enforce `params.row` XOR `params.rowWhere` (setting both or neither throws `InvalidParamsException` mapped to `GraftErrorCodes.SelectorInvalid`). When `rowWhere` is set, validate non-whitespace `columnKey`, non-null `value` (non-empty for `"contains"`), and valid `match`. Keep `column` XOR `columnKey` validation unchanged.
- Instrumentation contracts (`#if GRAFT_TEST`) and backward compatibility:
  - Add `public sealed record DataGridRowCondition(string ColumnKey, string Value, string MatchMode = DataGridRowMatchModes.Exact)` in `Graft.Instrumentation.Actions`.
  - Add default interface methods so existing test doubles (`CellFake`, `GridFake` in `tests/Graft.Instrumentation.Tests/Support/RecordingServices.cs`) continue compiling unchanged:
    - `IDataGridOperator.SelectRow(ElementSelector selector, string columnKey, string value, string matchMode)` (delegates `"exact"` to the existing 3-argument `SelectRow`; otherwise throws `ElementActionException(GraftErrorCodes.ActionFailed, ...)`).
    - `IDataGridOperator.SelectCell(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)` (throws `ActionFailed` by default).
    - `IElementCellAccessor.GetCellText(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)` (throws `ActionFailed` by default).
    - `IElementCellAccessor.SetCellValue(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey, string value)` (throws `ActionFailed` by default).
  - Update `AgentPipeDispatch.cs` to dispatch `selectRow` with `matchMode` and `getCellText`/`setCellValue`/`selectCell` with either `row` or `rowWhere`.
- WPF virtualization-safe resolution (`Graft.Instrumentation.Wpf`):
  - Extract `WpfDataGridCells.ResolveRowByCondition(DataGrid dataGrid, string columnKey, string value, string matchMode)` and `WpfDataGridCells.ReadCellDisplayText(DataGridColumn column, FrameworkElement content)` and share them across `WpfDataGridOperator` (`SelectRow`, `SelectCell`) and `WpfDataGridCellAccessor` (`GetCellText`, `SetCellValue`):
    1. Resolve `matchColumnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column: null, columnKey)`.
    2. Scan rows `0 .. dataGrid.Items.Count - 1`, skipping `CollectionView.NewItemPlaceholder`.
    3. Scroll and realize each row (`WpfElementScroller.ScrollListItem`, `dataGrid.ScrollIntoView(item, matchColumn)`, `UpdateLayout`, `WpfDispatch.Idle`) and read display text via `ReadCellDisplayText` (supporting `Text`, `CheckBox`, `ComboBox`, `Hyperlink`, and `Template` columns).
    4. Match with `StringComparison.Ordinal` (`Equals` for `"exact"`, `Contains` for `"contains"`).
    5. Throw `ElementActionException(GraftErrorCodes.ElementNotFound, ...)` on `0` matches, throw `ElementActionException(GraftErrorCodes.ElementAmbiguous, ...)` on `2` or more matches, and return the unique matched row index on `1` match.
  - When `GetCellText` receives `rowWhere` for a `ListView` (`GridView`), throw `ElementActionException(GraftErrorCodes.ActionFailed, "rowWhere requires a DataGrid (got ListView).")`.
- Core C# API (`Graft.Core`):
  - Add public `public sealed record DataGridRowCondition(string ColumnKey, string Value, string Match = DataGridRowMatchModes.Exact)` in `namespace Graft.Core`. Validate on Core entry points (`ArgumentException` on blank `ColumnKey` or empty `Value` with `"contains"`, `ArgumentNullException` on null `rowWhere` or `Value`, `ArgumentOutOfRangeException` on unknown `Match`).
  - Preserve all existing `AgentConnection` and `ElementQuery` DataGrid signatures and add additive overloads:
    - `SelectRowAsync(string columnKey, string value, string match, CancellationToken cancellationToken = default)` (and matching `AgentConnection` overloads).
    - `GetCellTextAsync`, `SetCellValueAsync` (with and without `bool redact`), `SelectCellAsync`, and `ExpectCellTextAsync` accepting `DataGridRowCondition rowWhere` plus either `int column` or `string columnKey`.
  - `ElementQuery.ExpectCellTextAsync` (`src/Graft.Core/ElementQuery.DataGrid.cs`) with `rowWhere` splits polling errors into retriable and fail-fast categories:
    - Retriable until `ExpectTimeout` expires (throwing `GraftErrorCodes.ActionTimeout`): `GraftErrorCodes.ElementNotFound`, resetting cached `host = null` on each miss. This covers a host element not yet present or re-rendered, no row yet matching `rowWhere` (`ResolveRowByCondition` returning `0` matches), and a missing `columnKey` or out-of-range `column`. `WpfDataGridCells.ResolveColumnIndex` keeps returning `GraftErrorCodes.ElementNotFound` for backward compatibility and for `AutoGenerateColumns` grids whose columns populate asynchronously, so Core does not string-match wire error messages.
    - Fail fast immediately (not swallowed by the polling catch clause; attach a `FailureReport` via `CreateFailureAsync` when `ex.Report is null`): `GraftErrorCodes.ActionFailed` from `getCellText` on the `rowWhere` path, plus `GraftErrorCodes.ElementAmbiguous`, `GraftErrorCodes.SelectorInvalid`, and `GraftErrorCodes.ElementNotActionable`. Failing fast on `ActionFailed` covers `ListView` + `rowWhere`, non-`DataGrid` targets, unsupported `DataGridColumn` subtypes, and backends without `rowWhere` support instead of timing out as `GraftErrorCodes.ActionTimeout`. Legacy index-based `ExpectCellTextAsync(int row, ...)` keeps its existing catch behavior.
    - Mismatch at timeout: if the cell was read and its text still differs when `ExpectTimeout` expires, throw `GraftErrorCodes.ExpectFailed` with expected and actual text.
- Scenario JSON (`v: 1`) and MCP (`Graft.McpServer`):
  - Add `$defs.rowWhere` in `docs/scenario.schema.json` (`columnKey` required non-empty string, `value` required string, optional `match` enum `["exact", "contains"]`).
  - Extend `selectRow` with optional `match` (`SelectRowOperation` adds `string Match = DataGridRowMatchModes.Exact`).
  - Extend `getCellText`, `setCellValue`, `selectCell`, and `expectCellText` with optional `rowWhere` (`row` XOR `rowWhere` in schema `oneOf`, `ScenarioJson`, and `ScenarioRunner.ValidateOperationsCore`). Update `GetCellTextOperation`, `SetCellValueOperation`, `SelectCellOperation`, and `ExpectCellTextOperation` to use `int? Row` plus optional `DataGridRowCondition? RowWhere = null`.
  - Extend `GraftAtomicTools.DataGrid.cs`:
    - `graft_select_row`: add optional `string match = DataGridRowMatchModes.Exact`.
    - `graft_get_cell_text`, `graft_set_cell_value`, `graft_select_cell`, and `graft_expect_cell_text`: make `row` optional (`int? row = null`), add optional `DataGridRowWhereParams? rowWhere = null` (enforcing `row` XOR `rowWhere` with `GraftErrorCodes.SelectorInvalid`), and move required `string value` (`SetCellValue`) and `string text` (`ExpectCellText`) before optional `row` to satisfy C# optional-parameter rules (updating positional direct calls in `tests/Graft.McpServer.Tests/McpAtomicToolsErrorTests.cs` and `tests/Graft.McpServer.Tests/McpSecretRedactionTests.cs`).

### Extended drag: buttons, same-element DIP/ratio points, and modifiers (#401)

**Protocol types and additive wire fields**

- Keep `ProtocolVersion.Current` at `1` and `ScenarioDocument.CurrentVersion` at `1`.
- Extend `MouseButtons` (`src/Graft.Protocol/MouseButtons.cs`):
  - Add `public const string Middle = "middle";`.
  - Add `public static IReadOnlyList<string> All { get; } = [Left, Right, Middle];` and `public static bool IsValid(string? value)`.
  - Align `clickHuman` validation across `RequestParamsReader.ReadClickHuman`, `AgentConnection.ClickHumanAsync`, `ElementQuery.ClickHumanAsync`, `ScenarioJson.CompileClickHuman`, `docs/scenario.schema.json`, `ScenarioSchemaSyncTests`, and `GraftAtomicTools.ClickHuman` so `"middle"` works consistently on `clickHuman`, `drag`, and `dragHuman`.
- Add `DragPointOrigins` in `Graft.Protocol`:
  - `Center = "center"` (default), `TopLeft = "topLeft"`, `Ratio = "ratio"`, `All`, and `IsValid(string?)`.
- Add `KeyChordParser.NormalizeModifiers(IReadOnlyList<string>? modifiers)` in `src/Graft.Protocol/KeyChordParser.cs`:
  - Returns an empty list for `null` or empty input.
  - Accepts `"Control"`, `"Ctrl"` (alias normalized to `"Control"`), `"Shift"`, and `"Alt"` case-insensitively.
  - Throws `ArgumentException` for null/whitespace entries, unknown modifiers (including `"Win"` and `"Meta"`, excluded per Q135), or duplicate modifiers after normalization (such as `["Ctrl", "Control"]` or `["Shift", "shift"]`).
- Extend `DragParams` (`src/Graft.Protocol/Messages/DragParams.cs`) and `DragHumanParams` (`src/Graft.Protocol/Messages/DragHumanParams.cs`) with optional fields:
  - `button` (`string?`): `"left"` (default), `"right"`, or `"middle"`.
  - `modifiers` (`IReadOnlyList<string>?`): canonical or alias modifier tokens.
  - `origin` (`string?`): `"center"` (default), `"topLeft"`, or `"ratio"`.
  - `fromOffsetX`, `fromOffsetY`, `toOffsetX`, `toOffsetY` (`double?`).
- Same-element drag on the wire: destination fields (`toAutomationId`, `toName`, `toControlType`, `toNearAutomationId`, `toNth`, `toRuntimeId`) become optional. When all destination fields are omitted, the agent drags from the start point to the end point on the same resolved source element. Setting `toNth` or `toRuntimeId` without any base destination criterion (`toAutomationId`, `toName`, `toControlType`, or `toNearAutomationId`) throws `InvalidParamsException` (`GraftErrorCodes.SelectorInvalid`).

**Coordinate validation and error mapping**

- Every provided coordinate (`fromOffsetX`, `fromOffsetY`, `toOffsetX`, `toOffsetY`) must be finite (`double.IsFinite`).
- Rules by `origin` (omitted defaults to `"center"`):
  - `"center"`: any subset of coordinates may be set; an omitted axis defaults to `0.0` DIP offset from the element's clickable point or visible center.
  - `"topLeft"`: if either `fromOffsetX` or `fromOffsetY` is set, both must be set and `>= 0.0` (same for `toOffsetX` and `toOffsetY`). Omitting both on a side uses that element's default clickable point or visible center.
  - `"ratio"`: if either `fromOffsetX` or `fromOffsetY` is set, both must be set and within `[0.0, 1.0]` inclusive (same for `toOffsetX` and `toOffsetY`). Omitting both on a side uses that element's default clickable point or visible center.
- Error mapping by layer:
  - Wire (`RequestParamsReader.ReadDrag` / `ReadDragHuman`): orphan `toNth` or orphan `toRuntimeId` (set without a base destination criterion) throws `InvalidParamsException` (`selector.invalid`); invalid `button`, `modifiers`, `origin`, non-finite/out-of-range coordinates, or partial `topLeft`/`ratio` pairs throw `ElementActionException(GraftErrorCodes.ActionFailed, ...)` (matching `ReadClickAt` and `ReadClickHuman`).
  - Core (`ElementQuery` / `AgentConnection`): `ArgumentException` or `ArgumentOutOfRangeException`.
  - Scenario (`ScenarioJson` / `ScenarioRunner`): `GraftException(GraftErrorCodes.ActionFailed, ...)`.
  - MCP (`graft_drag` / `graft_drag_human` / `graft_click_human`): `ToolResults.Error(GraftErrorCodes.ActionFailed, ...)`.

**Input injection, guaranteed cleanup, and WPF coordinate mapping**

- `NativeMethods` (`src/Graft.Instrumentation/Input/NativeMethods.cs`): add `MouseEventFMiddleDown = 0x0020` and `MouseEventFMiddleUp = 0x0040`.
- `KeyChordVirtualKeys` (`src/Graft.Instrumentation/Input/KeyChordVirtualKeys.cs`): add `ResolveModifiers(IReadOnlyList<string> modifiers)` mapping `"Control"` to `VkControl`, `"Shift"` to `VkShift`, and `"Alt"` to `VkMenu`.
- `InputInjector` (`src/Graft.Instrumentation/Input/InputInjector.cs`):
  - Update `ResolveButtonFlags` to support `MouseButtons.Middle`.
  - Extend `DragCore` and `DragHumanCore` (preserving existing public `Drag` and `DragHuman` signatures as left-button, no-modifier delegates) so step 1 runs before entering `try`, and steps 2 through 6 execute inside a single `try { ... } finally { ... }` block:
    1. Move cursor to start point (`MoveTo` or start-trajectory `MoveHumanCore`).
    2. Inside `try`, press modifier virtual keys in order, incrementing `pressedModCount` after each injected key-down event so a `SendInput` failure on a later modifier or on button-down still enters `finally` with the exact count of pressed modifiers.
    3. Press the configured mouse button (`downFlag`), setting `buttonDownSent = true`.
    4. Move to destination (`DragCore` 30 ms dwells or `DragHumanCore` `holdMs` plus eased trajectory).
    5. Release the mouse button (`upFlag`), setting `buttonDownSent = false`.
    6. Release modifiers in reverse (LIFO) order, decrementing `pressedModCount` after each injected key-up event (reaching `0` when all succeed).
    7. In `finally`, issue best-effort mouse button up if `buttonDownSent` is still `true`, and then issue best-effort reverse-order modifier key-up events for the remaining `pressedModCount` pressed modifiers (`i = pressedModCount - 1` down to `0`). Wrap each cleanup send in its own `try/catch` so cleanup never masks the primary exception or `Agent.ShutdownToken` cancellation.
- `IElementInvoker` (`src/Graft.Instrumentation/Actions/IElementInvoker.cs`):
  - Add `DragPointSpec(double X, double Y, string Origin = DragPointOrigins.Center)` and `DragActionOptions(string Button = MouseButtons.Left, IReadOnlyList<string>? Modifiers = null, DragPointSpec? FromPoint = null, DragPointSpec? ToPoint = null)` (`#if GRAFT_TEST`).
  - Add default interface methods `Drag(ElementSelector from, ElementSelector? to, DragActionOptions options)` and `DragHuman(ElementSelector from, ElementSelector? to, HumanMouseMotion motion, int moveDurationMs, int holdMs, DragActionOptions options)` that delegate plain left element-to-element drags to the existing 2-argument `Drag` / 5-argument `DragHuman` methods and throw `ElementActionException(GraftErrorCodes.ActionFailed, ...)` otherwise. Existing test doubles (`RecordingElementInvoker`, `AsyncOnlyInvoker`, `SyncOnlyInvoker`, `FakeElementInvoker`) keep compiling and passing unchanged.
- `WpfInputInjection` (`src/Graft.Instrumentation.Wpf/WpfInputInjection.cs`) and `WpfElementInvoker`:
  - When `to` is `null`, reuse the resolved source element (`toElement = fromElement`), compute `EnsureVisibleViewportRect` once (`allowScroll: true`), and resolve both start and end screen points against that visible rect without a redundant scroll.
  - Point computation per `origin`:
    - `"center"`: use `ResolveClickScreenPoint(element, offsetX, offsetY)` (clickable point or visible bounds center plus DIP offset).
    - `"topLeft"`: require `element.ActualWidth > 0 && element.ActualHeight > 0` (else `GraftErrorCodes.ActionFailed`), convert `new Point(x, y)` via `element.PointToScreen(...)`, and enforce `IsPointWithinVisibleRect(rootVisual, visibleRect, targetPoint)` (else `GraftErrorCodes.ElementNotActionable`).
    - `"ratio"`: require `element.ActualWidth > 0 && element.ActualHeight > 0`, compute `localX = Math.Min(x * element.ActualWidth, Math.Max(0.0, element.ActualWidth - (1.0 / dpi.DpiScaleX)))` and `localY = Math.Min(y * element.ActualHeight, Math.Max(0.0, element.ActualHeight - (1.0 / dpi.DpiScaleY)))` so interior ratios map accurately while `1.0` lands on the last interior physical pixel rather than 1 px outside the control, convert via `element.PointToScreen(...)`, and enforce `IsPointWithinVisibleRect` (else `GraftErrorCodes.ElementNotActionable`).

**Core, Scenario, and MCP surface**

- Add `DragOptions` in `Graft.Core`:

```csharp
public sealed record DragOptions
{
    public static DragOptions Default { get; } = new();
    public string Button { get; init; } = MouseButtons.Left;
    public IReadOnlyList<string>? Modifiers { get; init; }
    public string Origin { get; init; } = DragPointOrigins.Center;
    public double? FromOffsetX { get; init; }
    public double? FromOffsetY { get; init; }
    public double? ToOffsetX { get; init; }
    public double? ToOffsetY { get; init; }

    public static DragOptions ByCenterOffset(double fromOffsetX, double fromOffsetY, double toOffsetX, double toOffsetY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
    public static DragOptions ByTopLeft(double fromX, double fromY, double toX, double toY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
    public static DragOptions ByRatio(double fromX, double fromY, double toX, double toY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
}
```

- Preserve all existing `AgentConnection` and `ElementQuery` `DragAsync` and `DragHumanAsync` signatures, and add unambiguous overloads:
  - Same-element drag:
    - `ElementQuery.DragAsync(DragOptions options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
  - Element-to-element drag with options:
    - `ElementQuery.DragAsync(string toAutomationId, DragOptions? options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragAsync(Selector to, DragOptions? options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(string toAutomationId, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(Selector to, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
  - Matching `AgentConnection.DragAsync(SelectorQuery target, SelectorQuery? to, DragOptions? options, CancellationToken cancellationToken = default)` and `DragHumanAsync(SelectorQuery target, SelectorQuery? to, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)` (plus `string` shorthands in `AgentConnection.SelectorOverloads.cs`).
- Scenario JSON (`docs/scenario.schema.json`, `ScenarioJson`, `ScenarioRunner`):
  - `drag` and `dragHuman` make `to` / `toAutomationId` optional (still mutually exclusive when provided; omitting both targets the source element) and add optional `button`, `modifiers`, `origin`, `fromOffsetX`, `fromOffsetY`, `toOffsetX`, and `toOffsetY`.
  - Update `DragOperation` and `DragHumanOperation` backward-compatibly (`Selector? To = null` and defaulted optional properties) and update `ScenarioSchemaSyncTests` to validate `MouseButtons.All` across `clickHuman`, `drag`, and `dragHuman`.
- MCP (`GraftAtomicTools.Actions.cs` and `GraftAtomicTools.MouseHuman.cs`):
  - `graft_drag` and `graft_drag_human` make `toAutomationId` / `to` optional (adding `McpSelectors.OptionalSide` alongside `McpSelectors.RequireSide`) and expose optional `button`, `modifiers`, `origin`, `fromOffsetX`, `fromOffsetY`, `toOffsetX`, and `toOffsetY`.
  - `graft_click_human` accepts `"middle"` alongside `"left"` and `"right"`.

### Follow-up implementation issues

1. [#399](https://github.com/YUKIKEDA/Graft/issues/399): add Scenario JSON root `waitOptions` (`ScenarioWaitOptions`), `ScenarioRunOptions.WaitOptions`, per-step `timeoutMs` (`TimedScenarioOperation`), `ElementQuery.WithWaitOptions` / `WithTimeout`, and `GraftSession.WaitForWindowAsync` / `WaitForWindowClosedAsync` timeout overloads.
2. [#400](https://github.com/YUKIKEDA/Graft/issues/400): expose `has`, `hasText`, `child`, and `descendant` on Scenario JSON and MCP `target` (keeping wire `SelectorQuery` flat and screenshot annotations wire-only), plus virtualized `DataGrid` `selectRow.match` and `rowWhere` across Protocol, WPF, Core, Scenario JSON, and MCP.
3. [#401](https://github.com/YUKIKEDA/Graft/issues/401): add `MouseButtons.Middle` (aligned with `clickHuman`), `DragPointOrigins` (`"center"`, `"topLeft"`, `"ratio"`), same-element drag, `KeyChordParser.NormalizeModifiers`, guaranteed `finally` release in `InputInjector`, `IElementInvoker` default interface methods, `DragOptions`, Scenario JSON, and MCP drag extensions.

## 16. Annotation border placement, targeting, crop, canvas padding, styling, and strict auto-layout contracts

This section specifies the public APIs, geometry rules, pure-managed image processing pipeline, JSON schemas, additive wire fields, and collision-free layout contracts for four documentation annotation additions: highlight border placement and unified targeting (#406), pure-managed screenshot crop and outer canvas padding (#407), string badge labels, callout variants, and rich styling (#408), and strict collision-free auto-layout with automatic leaf UI obstacle capture (#409). All additions keep `ProtocolVersion.Current` at `1`, `ScenarioDocument.CurrentVersion` at `1`, and `SidecarDocument.CurrentVersion` at `1`. They remain compatible with fixed capture `dpi` (#381), per-step `timeoutMs` (#399), and wire-only annotation selectors (`$defs.wireTarget`, #400).

### Highlight border placement and unified multi-target or pixel-rect targeting (#406)

**Highlight border placement and offset**

- Add `public enum HighlightBorderPlacement` in `Graft.Docs` with values `Center` (`"center"`, default), `Inside` (`"inside"`), and `Outside` (`"outside"`).
- Add optional defaults on `AnnotationTheme` (`src/Graft.Docs/AnnotationTheme.cs`, serialized as lowercase JSON strings with `JsonIgnoreCondition.WhenWritingNull` and rejected on unknown values in `SidecarJson.Deserialize`):
  - `HighlightBorderPlacement? HighlightBorderPlacement { get; init; }` (`null` resolves to `HighlightBorderPlacement.Center`).
  - `double? HighlightBorderOffsetPx { get; init; }` (`null` resolves to `0.0`).
- Add optional per-annotation overrides on `AnnotationSpec` (`BorderPlacement`, `BorderOffsetPx`), `SidecarAnnotation` (`borderPlacement`, `borderOffsetPx`, omitted when null), `ScreenshotAnnotationSpec` (init-only `BorderPlacement`, `BorderOffsetPx`), and `McpScreenshotAnnotation`.
- Validation: `BorderOffsetPx` must be finite and non-negative (`double.IsFinite(v) && v >= 0.0`). Invalid placement or offset throws `ArgumentOutOfRangeException` in `Graft.Docs`, and `GraftException(GraftErrorCodes.ActionFailed, ...)` in `ScenarioJson`, `DocsScenarioAnnotationWriter`, and MCP `graft_screenshot`.
- Exact geometry shared across `SvgRenderer` and `SkiaAnnotationRenderer` via an internal `HighlightGeometry.Compute(PixelRect target, double strokeWidth, double cornerRadius, HighlightBorderPlacement placement, double offsetPx)` helper in `Graft.Docs` (visible to `Graft.Docs.Skia` via existing `InternalsVisibleTo`). Both SVG `<rect>` and Skia `DrawRoundRect` center strokes on the rectangle path, so for target `(x, y, w, h)`, stroke width `sw > 0`, corner radius `r >= 0`, and offset `d >= 0`:
  - `Center`: expand outward by `delta = d`. Path rect is `(x - d, y - d, w + 2d, h + 2d)`. Path corner radius is `r > 0 ? r + d : 0`. Outer visual footprint is `(x - d - sw/2, y - d - sw/2, w + 2d + sw, h + 2d + sw)`. At `d = 0`, this matches existing rendering byte-for-byte.
  - `Outside`: place the stroke's inner edge at distance `d` outside the target so zero target pixels are covered. Path centerline expands by `delta = d + sw/2`, giving path rect `(x - delta, y - delta, w + 2*delta, h + 2*delta)` and path corner radius `r > 0 ? r + delta : 0`. Outer visual footprint is `(x - d - sw, y - d - sw, w + 2*(d + sw), h + 2*(d + sw))`.
  - `Inside`: place the stroke's outer edge at distance `d` inside the target so zero pixels spill outside. Let available interior be `availW = w - 2d`, `availH = h - 2d`. If `availW <= 0 || availH <= 0`, skip drawing. If `availW <= sw || availH <= sw`, fill `(x + d, y + d, availW, availH)` with the border color using corner radius `Math.Max(0, r - d)`. Otherwise draw the stroke on `(x + d + sw/2, y + d + sw/2, availW - sw, availH - sw)` with corner radius `Math.Max(0, r - d - sw/2)`. Outer visual footprint stays `(x, y, w, h)`.
- In `SkiaAnnotationRenderer.DrawHighlights`, compute `HighlightGeometry.Compute` before drawing and let the canvas clip edges instead of clamping the target rectangle first, so `Outside` strokes align with SVG within `<= 1 px`.
- Spotlight cutouts (`spotlight: true`) continue cutting out the target rectangle `(x, y, w, h)` with `cornerRadius`, while the highlight border draws on top of the dim overlay so the frame stays bright.

**Unified targeting: single element, multi-element union, and explicit pixel rect**

- Add `public readonly record struct ScreenshotRect(int X, int Y, int Width, int Height)` in `Graft.Core` (`X >= 0`, `Y >= 0`, `Width > 0`, `Height > 0`). Explicit pixel rectangles are expressed in captured PNG pixel coordinates with origin `(0, 0)` at top-left, matching `ScreenshotElementBounds`, `SidecarBounds`, and `ScreenshotMaskRegion`.
- Every annotation target slot supports exactly one of three forms:
  1. Single element: `automationId` XOR `target` (wire-only selector).
  2. Multi-element union: `targets` (non-empty array of `>= 1` wire-only selectors). All selectors register through `ScreenshotTargetRegistry` (deduplicated) and resolve atomically in the same UI dispatcher frame. The resolved annotation rectangle is the minimal bounding box enclosing every member's bounds (`minX`, `minY`, `maxRight - minX`, `maxBottom - minY`, using 64-bit arithmetic). If any constituent target is absent from captured `Screenshot.Bounds`, fail fast instead of rendering a partial union.
  3. Explicit pixel rectangle: `rect: { x, y, width, height }`. At capture-space validation time, verify `X >= 0 && Y >= 0 && Width > 0 && Height > 0 && (long)X + Width <= capturedWidth && (long)Y + Height <= capturedHeight`, throwing `ArgumentOutOfRangeException` in `Graft.Docs` or `GraftException(GraftErrorCodes.ActionFailed, ...)` in Scenario and MCP when out of range.
- Mutual exclusion rules:
  - Non-arrow annotations (`highlight`, `callout`, `badge`, `redact`): exactly one of `automationId`, `target`, `targets`, or `rect`.
  - `arrow` annotations: source side accepts exactly one of `fromAutomationId`, `from`, `fromTargets`, or `fromRect`; destination side accepts exactly one of `toAutomationId`, `to`, `toTargets`, or `toRect`. Source and destination sides are independent.
- Wire-selector boundary (aligned with Q171): every element in `targets`, `fromTargets`, and `toTargets` must pass `ScreenshotTargetRegistry.Validate` (rejecting Core-only `Has`, `HasText`, `Child`, and `Descendant` filters). In `docs/scenario.schema.json`, `targets`, `fromTargets`, and `toTargets` reference `#/$defs/wireTarget` (or flat wire selector properties before #400 lands).

**Core, Docs, Sidecar, Scenario, and MCP contracts**

- `AnnotationSpec` (`src/Graft.Docs/AnnotationTypes.cs`): keep `TargetId`, `FromTargetId`, and `ToTargetId` unchanged and add optional `IReadOnlyList<string>? TargetIds`, `ScreenshotRect? Rect`, `IReadOnlyList<string>? FromTargetIds`, `ScreenshotRect? FromRect`, `IReadOnlyList<string>? ToTargetIds`, `ScreenshotRect? ToRect`, `HighlightBorderPlacement? BorderPlacement`, and `double? BorderOffsetPx`.
- `AnnotatedScreenshot`: add `PixelRect ResolveBounds(AnnotationSpec)` (and source/destination helpers for `arrow`) returning the single bound, the union of `TargetIds`, or the explicit `Rect`. Keep individual element bounds in `Bounds` unchanged (no synthetic union rows). For SVG `data-graft-target`, emit `TargetId`, comma-joined `TargetIds`, or `$"{r.X},{r.Y},{r.Width},{r.Height}"`.
- `SidecarAnnotation` (`v: 1` additive): keep `targetId`, `fromTargetId`, and `toTargetId` and add optional `targetIds`, `rect`, `fromTargetIds`, `fromRect`, `toTargetIds`, `toRect`, `borderPlacement`, and `borderOffsetPx` (all omitted when null). Existing single-target sidecar JSON stays identical.
- C# fluent API (`Graft.Docs`):
  - Keep every existing method signature on `AnnotatedScreenshotBuilder` and `SessionScreenshotAnnotator` unchanged.
  - Add `HighlightOptions` (`bool Spotlight = false`, `HighlightBorderPlacement? BorderPlacement = null`, `double? BorderOffsetPx = null`; extended with `AnnotationStyle? Style` in #408).
  - Add discriminated target structs `AnnotationTarget` (for `AnnotatedScreenshotBuilder`: `FromId(string)`, `Union(IReadOnlyList<string>)`, `Union(params string[])`, `FromRect(ScreenshotRect)`) and `CaptureTarget` (for `SessionScreenshotAnnotator`: `FromAutomationId(string)`, `FromSelector(Selector)`, `Union(IReadOnlyList<Selector>)`, `Union(params string[])`, `FromRect(ScreenshotRect)`), preventing a 3x3 overload explosion on `Arrow` while exposing single, union, and pixel-rect overloads cleanly across `Highlight`, `Callout`, `NumberedStep`, `Arrow`, and `Redact`.
- `ScreenshotAnnotationSpec` (`src/Graft.Core/Scenario/ScreenshotAnnotationSpec.cs`): keep the existing 9-parameter positional constructor unchanged and add init-only properties `Targets`, `Rect`, `FromTargets`, `FromRect`, `ToTargets`, `ToRect`, `BorderPlacement`, and `BorderOffsetPx`.
- `IScenarioAnnotationWriter` (`src/Graft.Core/Scenario/IScenarioAnnotationWriter.cs`): add `ScenarioAnnotationTargets` and `ScenarioScreenshotTargetMap` in `Graft.Core.Scenario`, and add a backward-compatible default interface method `WriteAsync(Screenshot, ScreenshotOperation, string, string?, ScenarioScreenshotTargetMap, CancellationToken)` delegating to the existing dictionary overload. `ScenarioRunner` calls the `ScenarioScreenshotTargetMap` overload and `DocsScenarioAnnotationWriter` implements both, so existing custom writers keep compiling unchanged.
- Scenario JSON (`docs/scenario.schema.json`, `ScenarioJson`, `ScenarioSchemaSyncTests`) and MCP (`McpScreenshotAnnotation`, `McpScreenshotAnnotationHelper`, `GraftAtomicTools.Screenshot`): add `$defs.pixelRect`, update `$defs.screenshotAnnotation` with `targets`/`rect`/`fromTargets`/`fromRect`/`toTargets`/`toRect` and `highlight.{borderPlacement, borderOffsetPx}`, and enforce mutual exclusion in both JSON Schema `oneOf` and C# validation.

### Pure-managed screenshot crop and outer canvas padding (#407)

**Zero-`SkiaSharp` invariant and deterministic pipeline**

- **`Graft.Core` and `Graft.Docs` must never reference `SkiaSharp` or any native imaging package.**
- Reuse the pure-managed `Graft.Core.Imaging.PngCodec` (`src/Graft.Core/Imaging/PngCodec.cs`, already visible to `Graft.Docs` via `InternalsVisibleTo`) for all pixel cropping and canvas padding. Enforce the existing safety bounds `PngCodec.MaxDimension` (`16_384` px per axis) and `PngCodec.MaxTotalPixels` (`67_108_864L`, equivalent to `256 MiB` of RGBA32 pixels, matching `WpfScreenshotProvider`).
- Execute every annotated or transformed screenshot in four deterministic stages:
  1. **Capture**: agent captures PNG bytes and atomic pixel-space `Bounds` (plus optional `Obstacles` from #409) in one UI dispatcher frame, honoring existing `Target` clip, `PaddingPx`, `Background`, and `Dpi` (#381).
  2. **Crop (`crop`)**: resolve `(cropX, cropY, cropW, cropH)` in captured PNG pixel space, decode PNG via `PngCodec.Decode`, and extract the cropped RGBA32 sub-image.
  3. **Outer canvas padding (`canvasPadding` + `canvasBackground`)**: compute `outW = cropW + padLeft + padRight` and `outH = cropH + padTop + padBottom`, check dimension and pixel-count caps, fill the output buffer with parsed `canvasBackground` (default `"transparent"` = RGBA `(0, 0, 0, 0)`), composite the cropped RGBA32 pixels at `(padLeft, padTop)` using Porter-Duff `source-over` blending (verbatim byte copy fast path when `canvasBackground` alpha is `0` or source pixel alpha is `255`), and encode via `PngCodec.EncodeRgba`.
  4. **Coordinate shift, layout, and rendering**: shift `Bounds`, explicit annotation `ScreenshotRect`s, and obstacles by `(-cropX + padLeft, -cropY + padTop)`, then run annotation layout and rendering (`png`, linked or embedded `svg`, `bakedPng`, and sidecar `.graft.json`) on that single transformed `Screenshot`.
- **No-op fast path**: when `crop` is `null` and `canvasPadding` is `null` or all zero (`CanvasPadding.IsZero`), skip `PngCodec.Decode` and `PngCodec.EncodeRgba` completely and preserve original `Screenshot.PngBytes` untouched. This avoids re-encoding overhead and keeps existing stub-PNG unit tests in `Graft.Docs.Tests` working unchanged.

**Crop specification (`ScreenshotCropSpec`)**

Add `public sealed record ScreenshotCropSpec` in `Graft.Core` supporting three mutually exclusive modes:

1. **Explicit pixel rectangle** (`{ "x": int, "y": int, "width": int, "height": int }`): `x >= 0`, `y >= 0`, `width >= 1`, `height >= 1`. Must lie within `[0, capturedWidth] x [0, capturedHeight]`; out-of-bounds rectangles fail fast (`ArgumentOutOfRangeException` in `Graft.Docs` / `GraftException(GraftErrorCodes.ActionFailed, ...)` in Scenario and MCP).
2. **Element union crop** (`{ "targets": [...], "paddingPx"?: int }`): `targets` is a non-empty list of wire-only `Selector` values (validated with `ScreenshotTargetRegistry.Validate`, referencing `$defs.wireTarget` in schema); `paddingPx` is an optional non-negative integer (default `0`). Computes the union bounding box of all resolved targets, expands all four sides by `paddingPx` using 64-bit arithmetic, and clamps to `[0, capturedWidth] x [0, capturedHeight]`. Fails fast if any target is missing from `Bounds` or the clamped rectangle is empty.
3. **Annotation auto-crop** (`{ "mode": "annotations", "paddingPx"?: int }`): `paddingPx` is an optional non-negative integer (default `0`). Requires at least one annotation (rejects empty or missing `annotations`). Computes the minimal bounding box enclosing every annotation's resolved target rectangle (including single targets, multi-target unions, explicit rects, arrow `from` and `to` boxes, and the outer highlight stroke footprint for `Outside` or offset `Center` highlights), expands by `paddingPx`, and clamps to `[0, capturedWidth] x [0, capturedHeight]`.

- Coordinate-shift failure rules after crop:
  - If any target or explicit `Rect` referenced by an annotation has zero intersection with the resolved crop rectangle, fail fast (`ArgumentOutOfRangeException` in `Graft.Docs` / `GraftException(GraftErrorCodes.ActionFailed, ...)` in Scenario and MCP). Partially intersecting targets clamp to the cropped region before adding `(padLeft, padTop)`.
  - Unreferenced bounds and auto-captured UI obstacles (#409) outside the crop rectangle are dropped; partially overlapping obstacles clamp to `[padLeft, padLeft + cropW] x [padTop, padTop + cropH]`.

**Outer canvas padding (`CanvasPadding` and `canvasBackground`)**

- Add `public readonly record struct CanvasPadding(int Top, int Right, int Bottom, int Left)` in `Graft.Core` with `Zero`, `Uniform(int all)`, and `IsZero`. Every side must be `>= 0`.
- Scenario JSON and MCP accept `canvasPadding` as either a non-negative integer (uniform all four sides) or an object `{ "top"?: int, "right"?: int, "bottom"?: int, "left"?: int }` (`additionalProperties: false`, omitted sides default to `0`).
- `canvasBackground` is an optional CSS color string defaulting to `"transparent"`. Parse with the shared CSS color parser (`"transparent"`, `#RGB`, `#RGBA`, `#RRGGBB`, `#RRGGBBAA`, `rgb(...)`, `rgba(...)`); reject malformed strings (`ArgumentException` in Core/Docs, `GraftException(GraftErrorCodes.ActionFailed, ...)` in Scenario and MCP).

**Core, Docs, Sidecar, Scenario, and MCP integration**

- `AnnotatedScreenshotBuilder`: add `WithCrop(ScreenshotRect)`, `WithCropTargets(IReadOnlyList<string>, int paddingPx = 0)`, `WithCropToAnnotations(int paddingPx = 0)`, and `WithCanvasPadding(CanvasPadding, string? canvasBackground = null)` (plus uniform `int padding` overload). Execute the crop and padding transform inside `Build()` so `AnnotatedScreenshot.Screenshot`, `AnnotatedScreenshot.Bounds`, `ToSvg`, `ToSidecar`, and `RenderBakedPng` all observe the transformed image and coordinates.
- `SessionScreenshotAnnotator`: add `WithCrop(ScreenshotCropSpec)` (plus `ScreenshotRect`, `IReadOnlyList<Selector>`, and `WithCropToAnnotations` helpers) and `WithCanvasPadding(CanvasPadding, string? canvasBackground = null)`. Register `crop.targets` selectors in the same `ScreenshotTargetRegistry` so they resolve in the same UI dispatcher frame.
- `ScreenshotOperation`: add init-only `ScreenshotCropSpec? Crop`, `CanvasPadding? CanvasPadding`, and `string? CanvasBackground`. `McpPathPolicy.CanonicalizeScenario` preserves all three automatically via `with` cloning.
- `ScenarioRunner` and `DocsScenarioAnnotationWriter`:
  - Plain `format: "png"` steps with `crop` (rect or targets) or non-zero `canvasPadding` and no annotations succeed cleanly (even without a Skia renderer). `crop.mode == "annotations"` without annotations fails with `GraftErrorCodes.ActionFailed`.
  - Add `ScenarioScreenshotTargetMap.CropTargetIds` so `ScenarioRunner.BuildScreenshotCaptureOptions` registers `crop.targets` selectors atomically.
- Sidecar JSON (`v: 1` additive): `SidecarImage` reports final post-crop, post-padding `pixelWidth` and `pixelHeight`, and adds optional `Crop` (`ScreenshotRect?`), `CanvasPadding` (`CanvasPadding?`), and `CanvasBackground` (`string?`, emitted only when `CanvasPadding` is non-zero), all omitted when null.
- MCP `graft_screenshot`: add optional `crop`, `canvasPadding`, and `canvasBackground` parameters. Return the **post-crop, post-padding** `width`, `height`, `pixelWidth`, `pixelHeight`, `byteLength`, and shifted `bounds` in the JSON tool result (expose the transformed `Screenshot` from `DocsScenarioAnnotationWriter` so `GraftAtomicTools.Screenshot` never reports stale pre-crop dimensions or bounds).

### String badge labels, callout variants, and rich annotation styling (#408)

**Sub-numbered and string badge labels**

- Keep integer `Step` (`>= 1`) backward-compatible on `AnnotationSpec`, `SidecarAnnotation`, `ScreenshotAnnotationSpec`, `McpScreenshotAnnotation`, `AnnotatedScreenshotBuilder.NumberedStep`, and `SessionScreenshotAnnotator.NumberedStep`.
- Reuse `Label` (`string?`) on `badge` entries for arbitrary non-whitespace step identifiers such as `"7-1"`, `"1-a"`, and `"A-2"`.
- Mutual exclusion: every `badge` must specify **`step` XOR `label`** (never both, never neither). Reject empty, whitespace-only, or XML-control-character labels (`ArgumentException` in `Graft.Docs`; `GraftException(GraftErrorCodes.ActionFailed, ...)` in Scenario and MCP).
- Add `Badge` overloads on `AnnotatedScreenshotBuilder` and `SessionScreenshotAnnotator` accepting `string label` (for single, union, and pixel-rect targets, plus optional `AnnotationStyle? style = null`).
- Circle versus pill rendering rule shared by `SvgRenderer` and `SkiaAnnotationRenderer`:
  - Measure text element count with `StringInfo.LengthInTextElements` and estimated advance width with the shared text-width estimator (accounting for wide CJK glyphs `1.05 * fontSize` and bold weight factor `1.06`).
  - Let `diameter = 2 * badgeRadius` and horizontal padding `hPad = Math.Max(8.0, badgeRadius * 0.65)` (or overridden `style.Padding` horizontal padding).
  - If `textElementCount <= 2` and `estimatedTextWidth + (2 * 4.0) <= diameter`: render as a **circle** of radius `badgeRadius` (width = height = `diameter`), preserving existing rendering for `"1"` through `"99"`.
  - If `textElementCount >= 3` or `estimatedTextWidth + (2 * 4.0) > diameter`: render as a **horizontal pill** (rounded rectangle with height `diameter`, corner radius `badgeRadius`, and width `Math.Max(diameter + hPad, estimatedTextWidth + (2 * hPad))`) so `"7-1"`, `"100"`, and wide CJK badges never clip.

**Callout style variants (`CalloutStyle`)**

- Add `public enum CalloutStyle` in `Graft.Docs`:
  - `Leader` (`"leader"`, default): existing straight leader line from anchor `(AnchorX, AnchorY)` to the rounded rectangle bubble.
  - `Speech` (`"speech"`): single continuous SVG `<path>` / Skia `SKPath` combining the rounded rectangle body and a triangular tail pointing to `(AnchorX, AnchorY)` on the target, stroked and filled as one closed contour with no interior seam between tail and bubble. Tail base width is `Math.Min(16.0, sideLength * 0.35)`, clamped away from corner radii `[cornerRadius + 2.0, sideLength - cornerRadius - 2.0]`.
  - `Tag` (`"tag"`): compact label box (default padding `(4, 8, 4, 8)`) with a short directional pointer triangle (`6 px` height, `10 px` base) attached directly to the target-facing edge as one closed path and no long leader line.
  - `Plain` (`"plain"`): styled rounded rectangle box with no leader line and no pointer tail.
- Configurable on both `AnnotationTheme.CalloutStyle` (`CalloutStyle?`, defaults to `Leader`) and per-annotation `AnnotationSpec.CalloutStyle` (`CalloutStyle?`), serialized as lowercase `"calloutStyle"` (`"leader"`, `"speech"`, `"tag"`, `"plain"`) in Scenario JSON, sidecar `.graft.json`, and MCP `graft_screenshot`.

**Theme and per-annotation styling (`AnnotationStyle`, `AnnotationPadding`, `AnnotationTheme`)**

- Add `public readonly record struct AnnotationPadding(double Top, double Right, double Bottom, double Left)` in `Graft.Docs` (finite non-negative sides, `Uniform(double all)`). Scenario JSON and MCP accept either a non-negative number or `{ "top"?: number, "right"?: number, "bottom"?: number, "left"?: number }` (`additionalProperties: false`, omitted sides default to `0`).
- Add `public sealed record AnnotationStyle` in `Graft.Docs` with all-nullable per-annotation overrides (omitted/null inherits from `AnnotationTheme`):
  - `BorderColor` (`string?`, CSS color): highlight stroke, callout border and leader, arrow stroke and head, badge ring stroke.
  - `StrokeWidth` (`double?`, finite `> 0`): border, leader, arrow, and badge ring stroke width.
  - `FillColor` (`string?`, CSS color including `rgba(...)`, `#RRGGBBAA`, `"transparent"`, `"none"`): optional highlight interior tint (default `"none"`), callout background, badge background, and solid redaction fill (opaque in Skia destructive solid redaction).
  - `TextColor` (`string?`, CSS color): callout text, badge text, and arrow label text.
  - `FontSize` (`double?`, finite `> 0`): callout text (default `14.0`), badge text (default `Math.Max(11.0, badgeRadius * 1.05)`), arrow label (default `13.0`).
  - `FontWeight` (`string?`): `"normal"`, `"bold"`, or integer `100` to `900` inclusive (JSON accepts string `"normal"`/`"bold"`/`"100"`-`"900"` or integer `100`-`900`, normalized to canonical string). Reject values outside this set.
  - `Padding` (`AnnotationPadding?`): internal padding for callout boxes and badge pills.
  - `CornerRadius` (`double?`, finite `>= 0`): corner radius for highlights and callouts.
- Extend `AnnotationTheme` (`src/Graft.Docs/AnnotationTheme.cs`, all additive nullable properties with `WhenWritingNull` so `AnnotationTheme.Default` JSON stays unchanged):
  - `HighlightFillColor` (`string?`, default `null` / none), `CalloutStyle` (`CalloutStyle?`, default `Leader`), `CalloutBorderColor` (`string?`, falls back to `AccentColor`), `CalloutFontSize` (`double?`, default `14.0`), `CalloutFontWeight` (`string?`, default `"normal"`), `CalloutPadding` (`AnnotationPadding?`, default `(8, 10, 8, 10)` or `(4, 8, 4, 8)` for `Tag`), `BadgeFillColor` (`string?`, falls back to `AccentColor`), `BadgeBorderColor` (`string?`, falls back to `BadgeTextColor`), `BadgeFontSize` (`double?`), `BadgeFontWeight` (`string?`, default `"bold"`), `ArrowFontSize` (`double?`, default `13.0`), `ArrowFontWeight` (`string?`, default `"normal"`).
- Token resolution precedence: per-annotation `AnnotationStyle.*` > annotation-specific `AnnotationTheme.*` > generic `AnnotationTheme.*` (`AccentColor`, `StrokeWidth`, `CornerRadius`) > built-in defaults.
- **SVG and Skia rendering parity**:
  - Share one CSS color parser (`AnnotationColorParser` in `Graft.Docs`, visible to `Graft.Docs.Skia`) supporting `"transparent"`, `"none"`, `#RGB`, `#RGBA`, `#RRGGBB`, `#RRGGBBAA`, `rgb(...)`, and `rgba(...)`, rejecting invalid colors consistently in both renderers.
  - Map `FontWeight` to SVG `font-weight` and in Skia to `new SKFontStyle(numericWeight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)` (`"normal"` = `400`, `"bold"` = `700`), passing that `SKFontStyle` to both `SKTypeface.FromFamilyName(fontFamily, fontStyle)` and `SKFontManager.Default.MatchCharacter(fontFamily, fontStyle, null, rune.Value)` so CJK and Unicode fallback glyphs honor bold and numeric weights.
  - Share path-generation math for `Speech` and `Tag` callouts and pill sizing for badges in `Graft.Docs` so `SvgRenderer` and `SkiaAnnotationRenderer` produce matching coordinates and geometry.
- **Core, Sidecar, Scenario, and MCP exposure**:
  - Add Core scenario DTOs `ScreenshotPaddingSpec`, `ScreenshotAnnotationStyleSpec`, and `ScreenshotThemeSpec` in `Graft.Core.Scenario` (keeping `Graft.Core` free of any reference to `Graft.Docs`).
  - Add init-only `Theme` (`ScreenshotThemeSpec?`) on `ScreenshotOperation` and init-only `CalloutStyle` (`string?`) and `Style` (`ScreenshotAnnotationStyleSpec?`) on `ScreenshotAnnotationSpec`.
  - Add optional `calloutStyle` and `style` on `SidecarAnnotation` (`v: 1` additive).
  - Expose `theme`, `calloutStyle`, badge `label`, and per-annotation `style` in `docs/scenario.schema.json`, `ScenarioJson`, `DocsScenarioAnnotationWriter`, `McpScreenshotAnnotation`, `McpScreenshotAnnotationHelper`, and MCP `graft_screenshot`.

### Strict collision-free auto-layout and automatic leaf UI obstacle capture (#409)

**Automatic same-frame leaf UI obstacle capture (Protocol `v: 1` additive)**

- Wire DTOs (`src/Graft.Protocol/Messages/`, `ProtocolVersion.Current` stays `1`):
  - `ScreenshotParams`: add optional `[JsonPropertyName("includeObstacles")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? IncludeObstacles { get; set; }` (defaults to `false` when omitted).
  - `ScreenshotResult`: add optional `[JsonPropertyName("obstacles")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<ScreenshotElementBounds>? Obstacles { get; init; }` (omitted when null or empty).
- Agent (`src/Graft.Instrumentation/`):
  - Add `public bool IncludeObstacles { get; init; }` to `ScreenshotOptions` (`#if GRAFT_TEST`).
  - Update `RequestParamsReader.ReadScreenshotOptions` to propagate `parsed.IncludeObstacles == true` and guard the `ScreenshotOptions.Default` shortcut accordingly.
- WPF (`src/Graft.Instrumentation.Wpf/WpfScreenshotProvider.cs`):
  - When `options.IncludeObstacles` is `true`, collect leaf UI obstacles synchronously in the **exact same UI dispatcher frame** as `RenderTargetBitmap.Render` and `bounds`, mapping every obstacle through the exact same `EffectiveDpi` (supporting `#381` fixed `Dpi`), element crop, or `Composite` layer union coordinate transform (`MapDipBoundsToOutput` / `MapScreenRectToOutput`).
  - Deterministic `CollectLeafObstacles` filter:
    1. Walk the captured root visual tree (window plus open overlays captured in `Composite`, or the clipped element subtree) with a `ReferenceEqualityComparer` cycle guard.
    2. Skip any subtree where `Visibility != Visibility.Visible`, `Opacity <= 0`, `ActualWidth <= 0`, or `ActualHeight <= 0`. Never read `PasswordBox.Password` (only record its visible bounding box so callouts do not cover the input).
    3. Accept atomic interactive controls (`ButtonBase`, `TextBoxBase`, `PasswordBox`, `ComboBox`, `DatePicker`, `Calendar`, `Slider`, `ProgressBar`, `MenuItem`, `TabItem`, `ListBoxItem`, `ListViewItem`, `TreeViewItem`, `DataGridCell`, `DataGridColumnHeader`) and do not descend into internal template parts of atomic leaf controls (`ButtonBase`, `TextBoxBase`, `PasswordBox`, `ComboBox`, `DatePicker`, `Slider`, `ProgressBar`, `DataGridCell`).
    4. Accept visible display leaf visuals not already covered by an accepted atomic ancestor: `TextBlock`, `AccessText`, `Label`, `Image`, and filled or stroked `System.Windows.Shapes.Shape` instances.
    5. Explicitly exclude layout, decorator, and container controls (never emit the container itself; descend into its children): `Window`, `Page`, `UserControl`, `Panel` subclasses (`Grid`, `StackPanel`, `DockPanel`, `WrapPanel`, `Canvas`, `VirtualizingPanel`), `Border`, `Decorator`, `Viewbox`, `AdornerDecorator`, `ContentPresenter`, `ItemsPresenter`, `ScrollViewer`, `ScrollContentPresenter`, `GridSplitter`, `GroupBox`, `Expander`, `ItemsControl` containers (`ListBox`, `ListView`, `TreeView`, `TabControl`, `Menu`, `ToolBar`, `StatusBar`, `DataGrid`), and generic `ContentControl`.
    6. Exclude backdrop elements whose mapped pixel area covers `>= 50%` of the captured output area so wallpaper images or background panels never block the entire canvas.
    7. Drop elements outside the output viewport or smaller than `1x1` px, deduplicate identical `(X, Y, Width, Height)` rectangles, and cap deterministically at `MaxObstacles = 512` in visual-tree preorder traversal.
- Core (`src/Graft.Core/`):
  - Add `public bool IncludeObstacles { get; init; }` on `ScreenshotCaptureOptions` and forward it in `AgentConnection.ScreenshotCoreAsync` (including it in `hasOptions`).
  - Add `public IReadOnlyList<ScreenshotElementBounds> Obstacles { get; }` on `Screenshot` with a new backward-compatible constructor overload (preserving existing 4-argument and 9-argument constructors). Forward `meta.Obstacles` in `GraftSession.ScreenshotAsync` and `ElementQuery.ScreenshotAsync`.
  - Plain `GraftSession.ScreenshotAsync()` without annotations keeps `IncludeObstacles = false` so existing captures incur zero extra work or payload size.

**Obstacle set and explicit `Avoid` API**

- Add `Avoid` methods so callers can protect additional regions or elements beyond auto-captured leaf UI obstacles:
  - `AnnotatedScreenshotBuilder`: `Avoid(string targetOrAutomationId)`, `Avoid(ScreenshotRect rect)`.
  - `SessionScreenshotAnnotator`: `Avoid(string automationId)`, `Avoid(Selector selector)`, `Avoid(ScreenshotRect rect)`, plus `WithAutoObstacles(bool enabled = true)`.
  - `ScreenshotOperation`, Scenario JSON (`screenshot.avoid`, `screenshot.autoObstacles`), and MCP `graft_screenshot` (`avoid`, `autoObstacles`): `avoid` accepts an array of `$defs.wireTarget` or `$defs.pixelRect` items; `autoObstacles` defaults to `true` whenever `annotations` contains at least one `callout` or `badge`, and `false` otherwise.
- `SessionScreenshotAnnotator` and `ScenarioRunner.BuildScreenshotCaptureOptions` set `ScreenshotCaptureOptions.IncludeObstacles = true` automatically when `autoObstacles` resolves to `true`.
- All auto-captured and explicit `Avoid` obstacles undergo the exact same `crop` and `canvasPadding` coordinate shift (`(-cropX + padLeft, -cropY + padTop)`) from #407.
- Complete obstacle set consulted during placement of every callout and badge:
  1. Shifted auto-captured leaf UI obstacles.
  2. Shifted explicit `Avoid` obstacles.
  3. All annotation target rectangles (single, union, and explicit `Rect`, including the annotation's own target so a callout or badge never covers its target).
  4. All highlight frame outer visual footprints from #406 (including `Outside` strokes, `BorderOffsetPx`, and `StrokeWidth`).
  5. All `redact` rectangles.
  6. All `arrow` shaft corridors, modeled as inflated line segments `(x1, y1, x2, y2, halfWidth = (strokeWidth / 2.0) + 2.0)` checked via exact segment-vs-AABB intersection rather than a coarse diagonal bounding box, plus each arrow's optional label rectangle.
  7. Every already-placed `badge` bounding box (including ring stroke width) and every already-placed `callout` bubble rectangle (including border stroke width and pointer clearance).

**Unified deterministic multi-candidate layout (`CalloutLayoutEngine.ComputeLayout`)**

- Add `CalloutLayoutEngine.ComputeLayout(AnnotatedScreenshot document)` returning an immutable `AnnotationLayoutPlan` containing resolved placements for every `badge` and every `callout`. Both `SvgRenderer` and `SkiaAnnotationRenderer` consume `ComputeLayout` so SVG and baked PNG layouts are identical.
- Placement order: place all `badge` annotations first (compact elements that anchor closely to their targets), then place all `callout` annotations in declaration order. Each placed badge or callout immediately enters the obstacle set for all subsequent annotations.
- Anchor base rectangle: if a badge or callout targets an element or rect that also has an `Outside` or offset `Center` highlight, measure anchor points and candidate gaps from that highlight's outer visual footprint so badges, callouts, and leaders clear the border cleanly.
- Valid candidate criterion:
  1. Completely inside `[edgeMargin, canvasWidth - edgeMargin] x [edgeMargin, canvasHeight - edgeMargin]` (`edgeMargin = Math.Min(4.0, Math.Max(0.0, (dim - size) / 2.0))`, zero clipping).
  2. `OverlapArea(candidate, obstacle) == 0` for every rectangle obstacle (items 1-5 and 7 above).
  3. Zero intersection with every arrow shaft corridor segment (item 6 above).
- Deterministic candidate search priority for **badges**:
  1. Outside corners around the anchor base rect with `gap = 2 px` clearance (top-left, top-right, bottom-left, bottom-right, aligned horizontally and vertically).
  2. Outside edge midpoints (top-center, left-center, right-center, bottom-center).
  3. Symmetric edge slide offsets (`+-12, +-24, +-36 px`) and expanding distance rings (`gap = 2, 8, 16, 28, 44 px`), including outer `canvasPadding` margins.
- Deterministic candidate search priority for **callouts**:
  1. Preferred side order: when an explicit side (`Top`, `Bottom`, `Left`, `Right`) is requested, search that side strictly so explicit placement requests are never silently flipped; when `Auto` is requested, search `[Top, Bottom, Right, Left]` first.
  2. Along each allowed side across expanding gap rings (`[12, 24, 40, 64, 96, 140]` px for `Leader`/`Speech`/`Plain`; `[6, 12]` px for `Tag`): try centered (`offset = 0`), symmetric slide offsets (`+-16, +-32, ...` px) to canvas edges, and canvas-aligned slots inside outer `canvasPadding` margins.
  3. For `Auto` (on `Leader`, `Speech`, and `Plain`), search diagonal corner slots (top-right, top-left, bottom-right, bottom-left) across the same gap rings.
  4. For `Auto` (on `Leader` and `Plain`), scan the four outer canvas-perimeter and `canvasPadding` margin bands at `16 px` stride ordered by shortest distance to the target anchor.
  5. Within the first tier that yields valid candidates, break ties by preferring zero leader-vs-callout/badge crossings, then shortest distance from the target anchor.

**`AnnotationLayoutMode` (`Strict` default, `BestEffort` opt-out) and error handling**

- Add `public enum AnnotationLayoutMode` in `Graft.Docs`:
  - `Strict` (`"strict"`, **default**): if any callout or badge has zero valid collision-free candidates, throw `AnnotationLayoutException`.
  - `BestEffort` (`"bestEffort"`): opt-out fallback choosing the minimum-penalty candidate (weighted clip area, obstacle overlap, highlight overlap, callout/badge overlap, and arrow corridor intersection) without throwing.
- Add `public sealed class AnnotationLayoutException : InvalidOperationException` in `Graft.Docs` with diagnostic properties:
  - `int AnnotationIndex`
  - `string AnnotationType` (`"callout"` or `"badge"`)
  - `string? TargetId`
  - `string? Label`
  - `PixelRect CanvasBounds`
  - `IReadOnlyList<PixelRect> BlockingObstacles` (intersecting obstacles, capped to a concise diagnostic list)
  - Actionable message identifying the failed annotation, canvas size, blocking obstacle count, and concrete remediations (such as adding `canvasPadding`, switching `placement` to `"auto"`, or opting into `BestEffort`).
- Layer error mapping:
  - `Graft.Docs` (`AnnotatedScreenshot.ToSvg`, `CalloutLayoutEngine.ComputeLayout`) and `Graft.Docs.Skia` (`SkiaAnnotationRenderer.RenderPng`): throw `AnnotationLayoutException`.
  - `DocsScenarioAnnotationWriter` (Scenario runner and MCP `graft_screenshot`): catch `AnnotationLayoutException` and throw `new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex)` so Scenario runs and MCP calls stop with `action.failed` and the full diagnostic message.
- Expose `WithLayoutMode(AnnotationLayoutMode)` on `AnnotatedScreenshotBuilder` and `SessionScreenshotAnnotator`, `LayoutMode` (`"strict"` | `"bestEffort"`) on `ScreenshotOperation`, Scenario JSON (`docs/scenario.schema.json`), sidecar JSON (optional `layoutMode` when non-default), and MCP `graft_screenshot`.
- Backward compatibility for existing low-level callers and tests:
  - Preserve the existing 7-argument `CalloutLayoutEngine.PlaceCallout(...)` signature with `BestEffort` clamping semantics for existing direct unit-test callers (such as 8x8 canvas and overflow tests), and add an overload accepting `AnnotationLayoutMode` (defaulting to `Strict` in `ComputeLayout`).
  - Existing high-level `Graft.Docs.Tests` and `Graft.Docs.Skia.Tests` cases that intentionally force overlap on cramped canvases explicitly opt into `AnnotationLayoutMode.BestEffort` during #409 implementation.

### Follow-up implementation issues

1. [#406](https://github.com/YUKIKEDA/Graft/issues/406): add `HighlightBorderPlacement` (`Center`, `Inside`, `Outside`) with `BorderOffsetPx`, shared `HighlightGeometry`, `ScreenshotRect`, unified single/multi-target union/pixel-rect targeting across all annotation types, `ScenarioScreenshotTargetMap` with a default interface method on `IScenarioAnnotationWriter`, Scenario JSON, sidecar JSON, and MCP support.
2. [#407](https://github.com/YUKIKEDA/Graft/issues/407): add pure-managed screenshot cropping (`ScreenshotCropSpec`: pixel rect, target union, annotation auto-crop) and outer canvas padding (`CanvasPadding` + `canvasBackground`) on top of `Graft.Core.Imaging.PngCodec` (zero `SkiaSharp` in `Graft.Core` and `Graft.Docs`), coordinate shifting, sidecar metadata, Scenario JSON, and post-transform MCP `graft_screenshot` results.
3. [#408](https://github.com/YUKIKEDA/Graft/issues/408): add sub-numbered string badge labels (`step` XOR `label`, circle and auto-pill geometry), `CalloutStyle` variants (`Leader`, `Speech`, `Tag`, `Plain`), `AnnotationPadding`, `AnnotationStyle`, `AnnotationTheme` extensions, unified CSS color and font-weight handling (with Skia CJK fallback weight), Scenario JSON, sidecar JSON, and MCP exposure.
4. [#409](https://github.com/YUKIKEDA/Graft/issues/409): add additive wire `includeObstacles`/`obstacles` with same-frame WPF leaf UI obstacle collection in `WpfScreenshotProvider`, explicit `Avoid` obstacles, unified `CalloutLayoutEngine.ComputeLayout` for badges and callouts, `AnnotationLayoutMode.Strict` default with `AnnotationLayoutException` (`GraftErrorCodes.ActionFailed` in Scenario/MCP), and `BestEffort` opt-out.

## 17. User documentation site, automated verification gates, and publishing architecture

This section specifies the layout, static site toolchain, automated CI verification gates, reproducible visual asset pipeline, and publishing workflows for Graft's user documentation (`Q177` through `Q186`). It keeps documentation accurate against shipped APIs, Scenario JSON schemas, MCP tools, MSBuild targets, and XML docs without requiring launched-app UI tests on hosted CI.

### Goals, language, and boundary with internal docs

- **Language:** Canonical user documentation under `docs/guide/` and root `README.md` are English-only, matching `docs/language.md`. Japanese (`ja`) translations for the built Docusaurus site live under `website/i18n/ja/docusaurus-plugin-content-docs/current/` (with localized UI labels under `website/i18n/ja/`), covering all 22 hand-authored pages (`README.md`, 4 Tutorials, 10 How-to guides, the 3 hand-authored Reference pages `packages-and-msbuild.md`, `scenario-json.md`, and `mcp-server.md`, and 4 Explanation pages) while keeping API identifiers, code blocks, and sample references verbatim (`Q185`, `Q186`). The 4 auto-generated C# API reference pages (`core-api.md`, `instrumentation-api.md`, `docs-annotation-api.md`, and `protocol-and-error-codes.md`) remain English-only (sourced from XML doc comments) and are not committed under `website/i18n/ja/`; `tools/build-docs.ps1` transiently stages them into `website/i18n/ja/docusaurus-plugin-content-docs/current/reference/` during site builds and cleans them up afterward so Docusaurus keeps `onBrokenMarkdownLinks: 'throw'` strict for relative `.md` links in `ja`.
- **Directory boundary:**
  - User-facing pages live under `docs/guide/` and are built into the static site under `website/`.
  - Internal records (`docs/design.md`, `docs/roadmap.md`, `docs/conventions.md`, `docs/competitive-gap.md`, and `docs/language.md`) stay under `docs/`. User-facing pages and root `README.md` never link to internal records; `CONTRIBUTING.md` links to them for contributors.
  - External user-facing repository files (`SECURITY.md`, `LICENSE`, and `docs/scenario.schema.json`) are linked from `docs/guide/` via full GitHub `main` branch URLs so links work both on GitHub and in the built site.
- **Legacy caller notes and root `README.md`:**
  - Migrate all content from `docs/graft-core.md` and `docs/graft-msbuild.md` into `docs/guide/`, then delete both legacy files in the final slice and update references in `AGENTS.md`, `CONTRIBUTING.md`, and `.agents/rules/design-docs.md`.
  - Slim root `README.md` into a concise entry page covering what Graft does, a minimal install and usage example, one `Status` block, and links to `docs/guide/README.md`.

### Diataxis organization and page inventory

Each page serves exactly one Diataxis mode and owns each fact in one home; other pages link to it instead of duplicating details. Tutorials and How-to guides are written for consumers installing published NuGet packages (`dotnet add package`) and the `.NET` tool (`dotnet tool install -g Graft.McpServer`). Pre-tag and pre-1.0 status notes appear only in a single `Status` block on root `README.md` and `docs/guide/README.md`.

Coverage spans all 9 shipped packages (`Graft.Core`, `Graft.Instrumentation.Wpf`, `Graft.Instrumentation`, `Graft.Instrumentation.Analyzer`, `Graft.Protocol`, `Graft.TestUtilities`, `Graft.Docs`, `Graft.Docs.Skia`, and `Graft.McpServer` / `graft-mcp`), MSBuild `GraftTest` / `GRAFT001`, and Scenario JSON (`docs/scenario.schema.json`).

| Folder | Count | Pages |
| --- | --- | --- |
| `docs/guide/` | 1 | `README.md` (entry page, single `Status` block, role-based and goal-based reading paths, full page index) |
| `docs/guide/tutorials/` | 4 | `test-your-first-wpf-app.md`, `test-dialogs-windows-and-grids.md`, `run-declarative-scenarios-and-mcp.md`, `capture-annotated-documentation-screenshots.md` |
| `docs/guide/how-to/` | 10 | `configure-msbuild-and-keep-production-clean.md`, `select-and-filter-elements.md`, `interact-with-controls-and-input.md`, `work-with-datagrid-and-virtualized-lists.md`, `handle-windows-popups-and-os-dialogs.md`, `control-time-waits-and-transients.md`, `diagnose-failures-and-record-timelines.md`, `reuse-sessions-and-serialize-ui-tests.md`, `extend-custom-controls-and-connect-to-running-apps.md`, `set-up-ci-for-wpf-ui-tests.md` |
| `docs/guide/reference/` | 7 | `packages-and-msbuild.md`, `core-api.md`, `instrumentation-api.md`, `docs-annotation-api.md`, `scenario-json.md`, `mcp-server.md`, `protocol-and-error-codes.md` |
| `docs/guide/explanation/` | 4 | `overview-and-in-process-architecture.md`, `production-safety-and-three-gate-model.md`, `visual-tree-selectors-and-action-dispatch.md`, `determinism-diagnostics-and-visual-annotations.md` |

### Static site toolchain and offline release bundle

- **Location and runtime:** `website/` contains a Docusaurus 3 project managed with `pnpm` (`package.json` sets `engines.node >= 22`, committed `pnpm-lock.yaml`). `tools/build-docs.ps1` resolves `pnpm` on `PATH` and falls back to `corepack pnpm`; `build.ps1` accepts an optional `-SkipDocs` switch hook where wired.
- **GitHub-compatible Markdown:** Pages under `../docs/guide` use plain CommonMark with GitHub tables and fenced code blocks. MDX, JSX, and Docusaurus-only `:::` admonitions are disallowed so every file renders cleanly when browsed directly on GitHub.
- **Plugins, themes, and strict link checking:**
  - `@docusaurus/theme-mermaid` for Mermaid diagram rendering.
  - `@easyops-cn/docusaurus-search-local` for offline-capable bilingual site search (`language: ['en', 'ja']`) on the hosted GitHub Pages build.
  - Docusaurus `i18n` configured for `defaultLocale: 'en'` and `locales: ['en', 'ja']` with a `localeDropdown` navbar switcher.
  - Dark and light color modes respecting user preference.
  - Prism `additionalLanguages`: `csharp`, `json`, `powershell`, and `bash`.
  - Strict validation: `onBrokenLinks: 'throw'`, `onBrokenAnchors: 'throw'`, `markdown.hooks.onBrokenMarkdownLinks: 'throw'`, and `markdown.hooks.onBrokenMarkdownImages: 'throw'`.
- **Two build targets:**
  - **GitHub Pages build (default):** `baseUrl: '/Graft/'`, trailing slashes enabled, local search enabled, emitting English at `/Graft/` and Japanese at `/Graft/ja/`.
  - **Offline file build (`GRAFT_SITE_FOR_FILES=1`):** `baseUrl: '/'` with Docusaurus hash routing (`experimental_router: 'hash'`) and local search disabled so the extracted archive opens directly via `file://` (`index.html` for English and `ja/index.html` for Japanese). Packaged as `graft-docs-<version>.zip` with `index.html` at the archive root.

### Automated verification gates

Add a non-UI xUnit test project `tests/Graft.Guide.Tests` wired into `Graft.slnx`, `build.ps1`, and `.github/workflows/ci.yml`. Together with `tools/build-docs.ps1` and `website/check-mermaid.mjs`, four automated gates verify every change:

1. **API generation freshness and reference coverage (`ReferencePagesTests` + `tools/Graft.ApiDocGenerator`):**
   - `tools/Graft.ApiDocGenerator` deterministically generates the four C# API reference pages (`core-api.md`, `instrumentation-api.md`, `docs-annotation-api.md`, and `protocol-and-error-codes.md`) from compiled assemblies (with `Configuration=GraftTest` for `Graft.Instrumentation` and `Graft.Instrumentation.Wpf`) and shipped XML documentation (`*.xml`). Output renders syntax-highlighted `csharp` declaration blocks with exact nullability and full structured XML doc sections (`<summary>`, `<typeparam>`, `<param>`, `<returns>`, `<exception>`, `<remarks>`, `<value>`, `<inheritdoc>`, and `<see cref>` cross-links). The generated Markdown files are committed under `docs/guide/reference/` so they remain readable on GitHub, and `ReferencePagesTests` asserts exact parity with `ApiDocGenerator.GenerateAll()`.
   - Uses reflection, JSON schema parsing, and assembly metadata to verify 100% coverage in `docs/guide/reference/`:
     - All 9 shipped package IDs.
     - All exported public top-level types, public methods, and public properties of the 8 library assemblies, compiling `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` with `Configuration=GraftTest` so agent-only APIs are inspected too.
     - All constants in `GraftErrorCodes`, `ProtocolMethods`, and `GraftEnvironmentNames`.
     - All scenario actions in `docs/scenario.schema.json` and `ScenarioActions`.
     - All `[McpServerTool]` tools exposed by `Graft.McpServer`.
     - MSBuild properties and symbols (`GraftTest`, `GRAFT_TEST`) and analyzer rule `GRAFT001`.
2. **Compiled sample parity (`GuideSamplesTests`):**
   - Every `csharp`, `cs`, or `c#` fenced code block in `README.md`, `docs/guide/tutorials/`, `docs/guide/how-to/`, the 3 hand-authored pages in `docs/guide/reference/` (`packages-and-msbuild.md`, `scenario-json.md`, and `mcp-server.md`), `docs/guide/explanation/`, and `website/i18n/ja/docusaurus-plugin-content-docs/current/` must carry an `<!-- sample: <repo-relative-path>#<region> -->` (or whole-file `<!-- sample: <repo-relative-path> -->`) HTML comment immediately above its opening fence. The 4 auto-generated C# API reference pages are excluded because their `csharp` fences are generated API declaration headers.
   - Strips snippet markers (`// <snippet:name>` and `// </snippet:name>`) and shared leading indentation, then asserts character-for-character equality with the compiled C# source file under `tests/Graft.Guide.Tests/Snippets/` or sample projects.
   - Validates Scenario JSON sample blocks by passing them through `ScenarioJson.Parse`.
3. **Internal identifier, diagram, and asset hygiene (`InternalReferencesTests`):**
   - Scans `docs/guide/**/*.md`, `website/i18n/ja/docusaurus-plugin-content-docs/current/**/*.md`, root `README.md`, shipped `src/` XML documentation files (`*.xml`), and `src/**/*.cs` string literals parsed with Roslyn under both `CSharpParseOptions.Default` and `CSharpParseOptions.Default.WithPreprocessorSymbols("GRAFT_TEST")`.
  - Asserts exact 1:1 relative `.md` path parity between the 22 hand-authored pages under `docs/guide/` and `website/i18n/ja/docusaurus-plugin-content-docs/current/`, and asserts that none of the 4 auto-generated C# API reference pages (`core-api.md`, `instrumentation-api.md`, `docs-annotation-api.md`, `protocol-and-error-codes.md`) have overrides under `website/i18n/ja/`.
   - Fails on internal-only identifiers: design section markers (`§`, `design <N>`, `project.md`), Grill decision IDs (`Q<N>`), development phase labels (`Phase <N>`), competitive-gap matrix IDs (`docs/competitive-gap.md` codes), Issue/PR numbers (`#<N>`), and xUnit test names (`Part1_Part2_Part3`).
   - Slice 1 removes the 6 existing internal-ID XML doc mentions across `src/Graft.Core/Screenshot.cs`, `src/Graft.Instrumentation.Analyzer/AgentStartRequiresGraftTestAnalyzer.cs`, `src/Graft.Instrumentation.Wpf/WpfDataGridOperator.cs`, `src/Graft.Protocol/ProtocolVersion.cs`, and `src/Graft.Protocol/SelectorWeights.cs`.
   - Bans ASCII box-drawing diagrams in `docs/guide/**/*.md` and root `README.md` (diagrams use Mermaid).
   - Verifies that every static image linked from `docs/guide/**/*.md` exists under `docs/guide/assets/` and carries a valid PNG signature or SVG root element, without launching WPF on hosted CI.
4. **Site build and Mermaid rendering (`tools/build-docs.ps1` + `website/check-mermaid.mjs`):**
   - Builds both the GitHub Pages output and the `GRAFT_SITE_FOR_FILES=1` offline output.
   - Opens every generated page across both `en` (`build/sitemap.xml`) and `ja` (`build/ja/sitemap.xml`) in headless Chromium, Edge, or Chrome and confirms that every Mermaid code block renders an `<svg>` element without error.

### Visual assets and `SampleWpfApp` dogfooding

- Conceptual, architecture, lifecycle, and protocol diagrams use Mermaid exclusively.
- Visual output pages (Action Timeline HTML viewer, failure report diff output, and `Graft.Docs` / `Graft.Docs.Skia` annotated captures) embed static PNG or SVG images stored under `docs/guide/assets/`.
- `tools/generate-doc-assets.ps1` runs on an interactive Windows desktop session and drives `SampleWpfApp` with fixed DPI using `Graft.Core`, `Graft.Docs`, `Graft.Docs.Skia`, and `TimelineOptions` to regenerate those assets deterministically.
- Non-interactive hosted CI never launches `SampleWpfApp`; it verifies asset presence, file headers, and Markdown image links via `Graft.Guide.Tests` and Docusaurus's `onBrokenMarkdownImages: 'throw'`.

### CI, GitHub Pages deployment, and tagged release artifacts

- **`.github/workflows/docs.yml`:**
  - Runs on pull requests touching documentation/site/public-API paths, pushes to `main`, and `workflow_dispatch`.
  - Uses commit-pinned actions.
  - Builds `website/` for GitHub Pages and runs `website/check-mermaid.mjs`.
  - Deploys to GitHub Pages only on pushes to `main` (and `workflow_dispatch`), in a separate deploy job with least-privilege `pages: write` and `id-token: write` permissions.
- **`.github/workflows/pack.yml`:**
  - Adds a `docs` job triggered on `v[0-9]+.[0-9]+.[0-9]+` tags (and `workflow_dispatch`).
  - Builds the site with `GRAFT_SITE_FOR_FILES=1`, validates `index.html` exists at the archive root, and uploads `graft-docs-<version>.zip` as a workflow artifact alongside the NuGet packages.

### Follow-up implementation issues

- Tracking issue: [#438](https://github.com/YUKIKEDA/Graft/issues/438) (`docs(guide): build Diataxis user documentation site with automated verification gates`)
  1. [#439](https://github.com/YUKIKEDA/Graft/issues/439): scaffold Docusaurus site under `website/`, add `tools/build-docs.ps1` and `tests/Graft.Guide.Tests`, clean up the 6 internal-ID XML doc mentions in `src/`, and add `.github/workflows/docs.yml` and the `pack.yml` `docs` job.
  2. [#440](https://github.com/YUKIKEDA/Graft/issues/440): add all 7 Reference pages, compiled/parsed reference snippets, and strict 100% coverage enforcement in `ReferencePagesTests`.
  3. [#441](https://github.com/YUKIKEDA/Graft/issues/441): add compilable guide samples, `tools/generate-doc-assets.ps1`, all 4 Tutorials, all 10 How-to guides, and visual assets under `docs/guide/assets/`.
  4. [#442](https://github.com/YUKIKEDA/Graft/issues/442): add all 4 Explanation pages with Mermaid diagrams, finish `docs/guide/README.md`, slim root `README.md`, delete `docs/graft-core.md` and `docs/graft-msbuild.md`, and enforce `InternalReferencesTests` across all user-facing docs.
