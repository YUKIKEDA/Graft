# Graft.Core — caller guide (M2)

## Who does what

| Side                           | Example project           | Package                     | What it does                                                                          |
| ------------------------------ | ------------------------- | --------------------------- | ------------------------------------------------------------------------------------- |
| **App under test (canonical)** | `SampleWpfApp`            | `Graft.Instrumentation.Wpf` | Surrogate AI Workbench (WPF-UI, AvalonDock, ScottPlot, Helix, WebView2, `HwndHost`, R3/DI/MessagePipe). Agent when `GRAFT_TEST` is defined |
| **Shared core / CLI solver**   | `SampleApp.Core` / `SampleCliApp` | —                   | Shared domain models, deterministic surrogate solver, CSV codec, JSONL IPC DTOs, and external solver CLI                                  |
| **E2E (canonical)**            | `SampleWpfApp.Tests`      | **`Graft.Core` only**       | 6 user-flow E2E suites, contract tests, and Core/CLI tests                                                                                |
| **FlaUI mirror**               | `SampleWpfApp.FlaUI.Tests`| `FlaUI.UIA3`                | UIA3 mirror of supported workflows (Graft-only capabilities noted in test remarks)                                                        |

SmokeClient and `Graft.Core.Tests` verify the library itself. **The canonical way to write a product test is `tests/sample-apps/SampleWpfApp.Tests`.**

## App under test (embed)

Build with `GraftTest=true` or `-c GraftTest`, and start the agent only at startup:

```csharp
#if GRAFT_TEST
Graft.Instrumentation.Wpf.WpfGraft.Use();
Graft.Instrumentation.Agent.Start();
#endif
```

(Example: `tests/sample-apps/SampleWpfApp/App.xaml.cs`)

For a control the built-in map does not know, register `WpfControlActions.RegisterInvoke` / `RegisterSetValue` / `RegisterToggle` under the same `#if GRAFT_TEST`. `true` finishes the action. `false` continues with native, then Peer, then SendInput. The registration closest to the runtime type wins. Disabled or hidden elements are not passed to a handler. Telerik, DevExpress, and Syncfusion implementations are not shipped. `WpfGraft.ResetForTests` clears the registrations too.

## Test side (controller)

```csharp
using Graft.Core;

var dataDir = Path.Combine(Path.GetTempPath(), "my-todo-e2e");
Directory.CreateDirectory(dataDir);

var timelineDir = Path.Combine(Path.GetTempPath(), "my-todo-timeline");
await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = @"path\to\SampleWpfApp.csproj",
        Configuration = "GraftTest",
        Timeout = TimeSpan.FromSeconds(90),
        // Optional action timeline. After dispose: index.html / frames/*.png
        Timeline = new TimelineOptions
        {
            OutputDirectory = timelineDir,
            Retention = TimelineRetention.Always,
        },
    }
);

// Settings is a UserControl overlay. Changing the data directory is OpenFolder + ArmOpenFolder
await app.GetByAutomationId("SettingsButton").InvokeAsync();
await app.GetByAutomationId("SettingsView").WaitForAsync();
await app.ArmOpenFolderAsync(dataDir);
_ = await app.GetByAutomationId("SettingsBrowseDataDirectoryButton")
    .InvokeOpeningWindowAsync(waitForNewWindow: false);
await app.GetByAutomationId("SettingsCloseButton").InvokeAsync();
await app.GetByAutomationId("StatusText").ExpectNameAsync("DataDirectoryChanged");

// A modal detail window uses InvokeOpeningWindowAsync (a plain Invoke of ShowDialog can hang)
var detail = await app.GetByAutomationId("AddButton").InvokeOpeningWindowAsync();
await app.GetByAutomationId("DetailTitleBox").SetValueAsync("Graft E2E Task");
await app.GetByAutomationId("DetailSaveButton").InvokeAsync();
await app.WaitForWindowAsync(automationId: "Main");
await app.GetByAutomationId("StatusText").ExpectNameAsync("ItemAdded");
await app.GetByAutomationId("TodoGrid").SelectRowAsync("Title", "Graft E2E Task");
```

The real files live under [`tests/sample-apps/SampleWpfApp.Tests/Flows/`](../tests/sample-apps/SampleWpfApp.Tests/Flows/) and [`tests/sample-apps/SampleWpfApp.Tests/Contracts/`](../tests/sample-apps/SampleWpfApp.Tests/Contracts/).

Additional optional `LaunchOptions` properties (also exposed in Scenario JSON `launch` and MCP `graft_launch`):

- `WorkingDirectory`: working directory for the launched process (MCP validates it against the allowed roots)
- `Arguments`: command-line arguments passed via `ProcessStartInfo.ArgumentList` (after `--` when launching a `.csproj`)
- `NoBuild`: passes `--no-build` when launching a `.csproj`
- `InitialWindowWidth`, `InitialWindowHeight`, `InitialWindowX`, `InitialWindowY`: initial window size and position in pixels applied after connect on Windows
- `GracefulShutdown`: requests graceful shutdown via the `shutdown` RPC on `DisposeAsync` before falling back to process termination (default `true`)
- `ShutdownTimeout`: maximum time `DisposeAsync` waits for graceful exit before forcibly killing the child process (default 5 seconds; `TimeSpan.Zero` kills immediately)

## Connect to an already-running process

`Application.LaunchAsync` remains the main path. Use `Application.ConnectAsync` when the app under test is already running and the caller knows its pipe name and token (for example, when an external runner or debugger started the app).

The app must be built with `GraftTest=true` (or `-c GraftTest`) and started with:

- `GRAFT_ENABLE=1`
- `GRAFT_PIPE_NAME` (non-empty pipe name; missing or empty throws `InvalidOperationException` in `Agent.Start()`)
- `GRAFT_CONNECT_TOKEN` (non-empty secret; missing or empty throws `InvalidOperationException` in `Agent.Start()`)

```csharp
using Graft.Core;

await using var connection = await Application.ConnectAsync(
    pipeName,
    token,
    TimeSpan.FromSeconds(10)
);

var tree = await connection.GetTreeAsync();
await connection.InvokeAsync("SampleButton");
```

Behavior and limits:

- Returns `AgentConnection` (low-level RPC surface: `GetTreeAsync`, `InvokeAsync`, `SetValueAsync`, `ScreenshotAsync`, window and dialog-arm calls), not `GraftSession`
- Does not provide `GetBy*`, Wait/Expect polling, self-heal, `treeDiff`, `SoftAssert`, or `Timeline`
- `timeout` covers both pipe connect and handshake (must be positive)
- The agent enforces a same-user ACL and accepts one client at a time; reconnecting with Handshake is allowed after the previous client disconnects
- Disposing `AgentConnection` closes only the pipe; it does not terminate the target process

## Reuse a session across tests (opt-in)

The default lifetime is **launch then exit**. Each `Application.LaunchAsync` call starts a new process, and `GraftSession.DisposeAsync` finalizes any timeline artifacts, requests graceful shutdown when enabled, closes the pipe, waits up to `ShutdownTimeout` before killing the child process if still running, and disposes it. Do not change this default unless your suite explicitly opts in to sharing one process across tests.

To reuse one process across an xUnit collection, reference `Graft.TestUtilities` alongside `Graft.Core`, subclass `GraftAppFixture`, and declare the collection in the **test assembly** (`CollectionDefinitionAttribute` is sealed and is not inherited):

```csharp
using Graft.Core;
using Graft.TestUtilities;
using Xunit;

public sealed class TodoAppFixture : GraftAppFixture
{
    protected override LaunchOptions CreateLaunchOptions() => new()
    {
        AppPath = @"path\to\SampleWpfApp.csproj",
        Configuration = LaunchOptions.DefaultConfiguration,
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
    private readonly GraftSession _session;

    public TodoTests(TodoAppFixture fixture) => _session = fixture.Session;
}
```

Lifetime and caveats:

- `GraftAppFixture.InitializeAsync` calls `Application.LaunchAsync` once when the xUnit collection starts (override the `protected virtual LaunchAsync` method in unit tests to avoid launching a real process).
- `GraftAppFixture.Session` throws `InvalidOperationException` if accessed before the collection starts or after launch failed.
- `GraftAppFixture.DisposeAsync` disposes the owned `GraftSession` when the collection finishes, which closes the pipe and terminates the child process.
- `GraftAppFixture.ConfigureReset(Func<GraftSession, CancellationToken, Task>?)` registers an opt-in callback invoked by `ResetAsync(CancellationToken)`, followed by `protected virtual Task OnResetAsync(GraftSession, CancellationToken)`.
- **SendInput serialization:** `DisableParallelization = true` turns off parallelization within that test assembly so tests in the collection do not fight over the foreground window or input. It does not serialize other test projects; running across assemblies still requires `dotnet test Graft.slnx -m:1`.
- **Shared state:** UI state, persisted data files, open modal windows, the active target window (`SwitchToWindowAsync`), the `treeDiff` baseline, and any unconsumed dialog arms remain in place across tests in the same collection. Reset app state between tests, or launch a separate session for destructive tests.

## Wait for a toast or transient notification

Use `WaitForTransientAsync` to capture a short-lived notification node when it appears and then wait for it to disappear (no extra wire method; built on `getTree` polling):

```csharp
var toast = await app.GetByAutomationId("ToastBanner").WaitForTransientAsync(
    new TransientWaitOptions
    {
        Appear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(5), PollInterval = TimeSpan.FromMilliseconds(50) },
        Disappear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(5), PollInterval = TimeSpan.FromMilliseconds(50) },
        Predicate = node => node.Name.Contains("Saved", StringComparison.Ordinal),
    }
);

Assert.Equal("Saved successfully", toast.Name);
```

Set `ExpectDisappear = false` to return immediately after the appearance phase. Exposed via Scenario JSON (`waitForTransient`) and MCP (`graft_wait_for_transient`).

## Run

```bash
dotnet test tests/sample-apps/SampleWpfApp.Tests
# Optional and manual (FlaUI comparison. Needs an interactive desktop):
dotnet test tests/sample-apps/SampleWpfApp.FlaUI.Tests
```

## Notes

- `Application.ConnectAsync(pipeName, token, timeout, cancellationToken)` is documented in [Connect to an already-running process](#connect-to-an-already-running-process). `LaunchAsync` remains the main path
- Wait / Expect timeouts are `app.WaitOptions` (action 5s / Expect 10s by default)
- Selectors: `GetBy(Selector.…)` / `GetByAutomationId` / `GetByName` / `GetByControlType`. `AutomationId`, `Name`, and `ControlType` are hard matches (a miss is `element.notFound`). Relative and relational narrowing (Core-side over `getTree`): `Child` / `Sibling` / `Filter(has:, hasText:)` / `Has` / `HasText` / `First` / `Last` / `Nth` (Phase 27 + #255)
- Multi-element queries & assertions: `CountAsync()` / `GetAllAsync()` / `GetAllNamesAsync()` / `GetAllValuesAsync()` / `ExpectCountAsync(expectedCount, waitOptions?)` (polls until match or throws `expect.failed` with expected vs. actual count; Scenario `expectCount` / MCP `graft_expect_count`)
- Single-element reads (PR #307): `GetTextAsync()` and `GetValueAsync()` wait for the element and return `TreeNode.Name` / `TreeNode.Value?`. `IsVisibleAsync()` and `IsEnabledAsync()` check immediately without waiting and return `false` when the element is missing or hidden/disabled
- List key selection (Phase 27): `SelectAsync("Item 35")` (wire `select` + `key`). Tree path: `SelectTreeAsync("Root/Child/Leaf")` (wire `selectTree`)
- Self-heal (Phase 4): on a resolve failure, Core computes alternate selector candidates. A relaxed candidate that is a subset of the original conditions is retried once during that call when it is unique and trusted. The healed selector lasts for the rest of the call, including later polls, and the next call on the same query starts from the original selector. A stableIdentity candidate (Name+ControlType+Near) is unrelated to the original selector, so it is reported and not applied. On failure, candidates are attached as `FailureReport.healingCandidates` (the scenario file is not rewritten; there is no fuzzy match)
- Text input and secret redaction: `GetByAutomationId(…).SetValueAsync(value)` (agent wire `setValue`. TextBox replace. **PasswordBox** assigns `Password` and does not put it on the tree or the value. **RichTextBox** replaces the whole plain text. **Slider** parses an InvariantCulture double string into `Value`. **DatePicker** parses `yyyy-MM-dd` into `SelectedDate`). Keys: `SendKeysAsync(text)` (literal, immediate). Human-paced: `TypeHumanAsync(text, delay)` (wire `typeHuman`. One Unicode scalar at a time. `delay` is between scalars and is waited on the request thread, so a debounce can run in the gap. Existing text is not cleared. Zero is allowed). Clipboard paste (#116): `PasteAsync(text, options?)` (wire `paste`; runs in-process on the WPF UI thread via `ApplicationCommands.Paste` with `TextBoxBase.Paste()` / `PasswordBox.Paste()` fallback and no `SendInput`, restoring the previous clipboard by default via `PasteOptions.RestoreClipboard = true`; Scenario `paste`, MCP `graft_paste`). `SetValueAsync(value, redact)`, `SendKeysAsync(text, redact)`, `TypeHumanAsync(text, delay, redact)`, and `PasteAsync(text, new PasteOptions { Redact = true })` mask the input with `OperationLog.RedactedValue` (`"[redacted]"`) in `OperationLog`, `OperationTimeline`, and `FailureReport`; `PasswordBox` targets are always redacted automatically while plaintext is still sent over IPC. Chord / special keys: `PressAsync("Control+A")` / `F1`–`F12` / `NumPad*` / `Insert` / `Home` / `End` / `PageUp` / `PageDown` and similar (wire `pressKeys`. One call is one chord. **No Win/Meta**)
- Toggle: `GetByAutomationId(…).ToggleAsync()` (CheckBox / RadioButton / ToggleButton. Radio moves to the selected side)
- Focus (Phase 29a): `ExpectFocusedAsync()` (tree `focused`)
- ToolTip (Phase 29b): `ExpectToolTipAsync(text)` (tree `toolTip` only while open). Phase 35 also merges an open tip as a child of the owner (`ControlType = ToolTip`)
- Scroll: `ScrollIntoViewAsync()` (already realized) / `ScrollIntoViewAsync(index)` (list, virtualization-aware, returns identity)
- Select: `SelectAsync(index)` (single; scrolls and realizes internally). Hosts: ListBox / **ListView** / ComboBox / **DataGrid (row)** / **TabControl**. Multi-select: `SelectManyAsync(indexes)` (wire `selectMany`. **ListBox** Multiple/Extended, **DataGrid** Extended+FullRow. Replaces. An empty array clears)
- Expand: `ExpandAsync()` / `CollapseAsync()` (TreeViewItem / Expander / **ComboBox** `IsDropDownOpen`)
- Tree state (Phase 6/8/24/29a/29b): `TreeNode.selected` / `expanded` / `checked` (`bool?`, CheckBox/Radio/Toggle), `enabled` / `visible` / `focused`, optional `value` (Slider/ProgressBar/RichText plain text/DatePicker and similar. Password is omitted), optional `toolTip` (only while open). `ExpectSelectedAsync` / `ExpectExpandedAsync` / `ExpectCheckedAsync` / `ExpectEnabledAsync` / `ExpectVisibleAsync` / `ExpectFocusedAsync` / `ExpectValueAsync` / `ExpectToolTipAsync` / `ExpectNameContainsAsync` / `ExpectNameMatchesAsync`. Appear with `WaitForAsync`, disappear with `ExpectGoneAsync`, transient toast appear+disappear with `WaitForTransientAsync` (Scenario `waitForTransient`, MCP `graft_wait_for_transient`), window with `WaitForWindowClosedAsync`
- DataGrid row (Phase 8): host plus index for `ScrollIntoViewAsync` / `SelectAsync`. A realized `DataGridRow` has `selected`
- DataGrid / ListView cell (Phase 9/21/28/29b/#279): host plus `(row, column)` or `(row, columnKey)` (Header string) for `GetCellTextAsync` / `ExpectCellTextAsync`. DataGrid can read and write `DataGridTextColumn`, `DataGridCheckBoxColumn`, `DataGridComboBoxColumn`, `DataGridHyperlinkColumn`, and `DataGridTemplateColumn`. **ListView+GridView is read-only**. Cells are not emitted on the tree
- DataGrid advanced (Phase 28): `SelectCellAsync(row, column|columnKey)` (SelectionUnit Cell/CellOrRowHeader). `SelectRowAsync(columnKey, value)` (independent of display order; ambiguity is `element.ambiguous`). `ClickColumnHeaderAsync(columnKey)` (sort UI). `AddRowAsync` / `DeleteSelectedRowsAsync`
- Windows (Phase 7): `ListWindowsAsync` / `SwitchToWindowAsync(windowId)` / `WaitForWindowAsync(title:, automationId:)` (switches by default). getTree / resolve / screenshot / actions use the current target window only. Window geometry controls: `ResizeWindowAsync(width, height, windowId:)` / `MoveWindowAsync(left, top, windowId:)` / `SetWindowStateAsync(state, windowId:)` (`"normal"` / `"minimized"` / `"maximized"`) in DIP; resizing or moving a non-normal window restores it to `Normal` first, updates layout, and pumps `ContextIdle`
- Tree inspection (`getTree`, PR #269 / #280 / #287 / #386): `GraftSession.GetTreeAsync(depth, maxNodes)` accepts `depth >= 0` and `maxNodes > 0` and defaults to `AgentConnection.DefaultTreeDepth` (`50`) and `DefaultTreeMaxNodes` (`4000`). MCP `graft_get_tree` accepts `depth` `0` to `50` and `maxNodes` `1` to `4000`. The agent clamps client requests to `GetTreeOptions.MaxAllowedDepth` (`100`) and `MaxAllowedNodes` (`50_000`), while internal live element resolution walks up to `ResolveMaxDepth` (`512`) and `ResolveMaxNodes` (`100_000`)
- Screenshot (Phase 15 / 35 / #192 / #210): `session.ScreenshotAsync(options?)` and `GetBy…().ScreenshotAsync(options?)` return `Screenshot` (`Format`, `Width`, `Height`, `PixelWidth`, `PixelHeight`, `DpiX`, `DpiY`, `Bounds`, `PngBytes`) plus `SaveAsync(path)`. Optional `ScreenshotCaptureOptions` adds `Targets` (`ScreenshotTarget` entries with required `Selector` and optional `Id`), `PaddingPx` (element clips only, clamped to rendered bitmap bounds), and `Background` (`"transparent"`, `"theme"`, or `"white"`). `Composite` uses the window DPI via `VisualTreeHelper.GetDpi`, leaves the canvas transparent by default, and detects `PopupRoot` hosts. Open `ToolTip`, `Popup`, and `ContextMenu` overlays are composited in screen coordinates. Scenario `screenshot` requires a path. MCP `graft_screenshot` makes the path optional (temp when omitted)
- Screenshot expect and pixel diff (#119 / P03): `session.ExpectScreenshotAsync(baselinePath, options?)` and `GetBy…().ExpectScreenshotAsync(baselinePath, options?)` decode and compare PNGs using a pure-managed codec in `Graft.Core` (zero `SkiaSharp` dependency). Strict defaults (`ChannelTolerance = 0`, `MaxDiffPixelRatio = 0.0`, `MaxDiffPixels = null`) support optional per-channel tolerance, ratio/pixel caps, pixel-space `MaskRegions` (`ScreenshotMaskRegion`), and baseline updates via `UpdateBaseline = true` or `GRAFT_UPDATE_SNAPSHOTS=1|true`. On mismatch, missing baseline, or dimension mismatch, writes `<baseline>.actual.png` (and `<baseline>.diff.png` highlighting mismatches when dimensions match) to `DiffOutputDirectory` (defaulting to the baseline's directory) and throws `GraftException` (`expect.failed`). Exposed via Scenario `expectScreenshot` and MCP `graft_expect_screenshot` (both validated by `McpPathPolicy`)
- Element clip (Phase 35 / P02 Must): `GetBy…().ScreenshotAsync()`. Inside a window, the clip is the intersection of the window RTB and the bounds (an empty intersection is `element.notActionable`). Under an open Popup, the clip uses the popup root RTB. An open ToolTip is a child of the owner (`ExpectToolTip` / the `toolTip` string remain). **An open ToolTip or Popup composites that element's overlay, and its descendants, in screen coordinates** (a parent-container screenshot still includes the tip inside it). The wire is the existing `screenshot` plus the public selector fields (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`). Core does not send `runtimeId`. Scenario and MCP accept either a top-level `automationId` or a nested `target` with those fields. No automatic scroll. Done
- Right-click (Phase 16): `RightClickAsync()` (wire `rightClick`). A MenuItem in the open ContextMenu uses the normal `InvokeAsync` (getTree / resolve include an open ContextMenu)
- Advanced mouse (Phase 25): `DoubleClickAsync` / `HoverAsync` / `DragAsync(toAutomationId)` (element to element) / `ClickAtAsync(offsetX, offsetY)` (DIP relative to the click point) / `WheelAsync(delta)`. All of them use SendInput. `invoke` stays a semantic click
- Human-paced mouse (#252): `MoveHumanAsync(durationMs, options)` / `ClickHumanAsync(durationMs, button, pressMs, options)` / `DoubleClickHumanAsync(durationMs, pressMs, intervalMs, options)` / `DragHumanAsync(to, durationMs, moveDurationMs, holdMs, options)` / `WheelHumanAsync(delta, steps, intervalMs, moveDurationMs)`. Interpolation and waits run on the agent request thread so WPF processes intermediate events in real time; trajectories are deterministic (`easeInOut` or `linear`, optional quadratic Bezier `curvature`). Scenario and MCP expose matching actions (`graft_move_human`, `graft_click_human`, `graft_double_click_human`, `graft_drag_human`, `graft_wheel_human`)
- Stability & occlusion checks (#253): `WaitForStableAsync(stableFrames, sampleInterval, checkOcclusion, tolerance, timeout)` (wire `waitForStable`, Scenario `waitForStable`, MCP `graft_wait_for_stable`). Opt-in automatic pre-action checks via `WaitOptions.RequireStable` and `WaitOptions.RequireUnoccluded` (both default `false`)
- Highlight overlay (#258): `HighlightAsync(durationMs, label, color)` and `GraftSession.ClearHighlightAsync()` (wire `highlight` / `clearHighlight`, Scenario `highlight` / `clearHighlight`, MCP `graft_highlight` / `graft_clear_highlight`). Renders a non-hit-testable WPF `Adorner`. Opt-in `TimelineOptions.AutoHighlight` highlights targets during timeline capture (default `false`)
- File drag-and-drop (#257): `DropFilesAsync(paths)` (wire `dropFiles`, Scenario `dropFiles`, MCP `graft_drop_files`). Raises WPF `DataFormats.FileDrop` drag/drop events on the element or nearest `AllowDrop` ancestor without driving Windows Explorer; MCP enforces `McpPathPolicy` on every path
- Menu bar (Phase 20): top level and one submenu both use the existing `InvokeAsync`. MenuItems of an open submenu (`IsSubmenuOpen`) are included in getTree / resolve
- Menu depth (Phase 26): `SelectMenuAsync("id1/id2/leaf")` on a root (Menu / open ContextMenu) (wire `selectMenu`). Segments are AutomationIds. Right-click a ContextMenu first. A disabled item is `element.notActionable`
- Opening a modal: `GetBy…().InvokeOpeningWindowAsync()` (BeginInvoke, then by default wait for the new window and switch). **A plain `InvokeAsync` that opens `ShowDialog` can hang** (not supported)
- OpenFile seam (Phase 10 / #286): the app keeps a plain `OpenFileDialog`. `WpfGraft.Use` replaces `CommonItemDialog.RunDialog` with Harmony. The test does `ArmOpenFileAsync(path)` / `ArmOpenFileAsync(IReadOnlyList<string> paths)` (for `Multiselect` dialogs; the first path also populates `FileName`; MCP `graft_arm_open_files`) / `ArmOpenFileCancelAsync()` → `InvokeOpeningWindowAsync(waitForNewWindow: false)` → Expect. Unarmed calls fall through to the real dialog. Application code does not call a Graft dialog API
- SaveFile seam (Phase 11): the same pattern for a plain `SaveFileDialog`. `ArmSaveFileAsync` / `ArmSaveFileCancelAsync` (independent of the OpenFile arm)
- OpenFolder seam (Phase 12): a plain `OpenFolderDialog`. `ArmOpenFolderAsync` / `ArmOpenFolderCancelAsync` (the result is `FolderName`. Independent of the other arms)
- MessageBox seam (Phase 13 / #286): a plain `MessageBox.Show`. `ArmMessageBoxAsync(result)` (`OK`/`Cancel`/`Yes`/`No`/`None`). `GetLastMessageBoxAsync()` returns the most recent intercepted `MessageBoxCapture?` (`Text`, `Caption`, `Button`, `Icon`; wire `getLastMessageBox`, MCP `graft_get_last_message_box`). Unarmed calls show the real MessageBox
- Deterministic clock seam: inject `GraftClock.Current` (or call `GraftClock.Register()`) as a `TimeProvider` in the app under test. Drive virtual time with `SetFixedTimeAsync(utcTime)` / `AdvanceTimeAsync(delta)` / `ResetClockAsync()` (Scenario: `setFixedTime`, `advanceTime`; MCP: `graft_set_fixed_time`, `graft_advance_time`). In non-`GraftTest` builds, `GraftClock.Current` returns `TimeProvider.System`
- Failure diagnosis: Expect / Wait / each action failure throws `GraftException.Report` (minimum: step / expected / actual / timedOut / selector. Attachments: `recentOperations` / `tree` / `screenshotPath` / `healingCandidates` / `treeDiff` / `appDiagnostics` / `stepPath`). Session operations (dialog arms, window list / switch / wait, and session `ScreenshotAsync`) attach the same report, with an empty selector. `screenshotPath` is `%TEMP%\graft-fail-<guid>.png`. Graft does not delete that file, and it is separate from the timeline directory. `treeDiff` is a diagnostic diff against the previous successful getTree (added/removed/changed). It is omitted when there is no baseline, or when `GraftSession.IncludeTreeDiff = false`. Switching the target window drops the baseline. `PasswordBox` and `redact: true` text inputs are recorded as `OperationLog.RedactedValue` (`"[redacted]"`). `appDiagnostics` attaches buffered WPF data-binding errors and unhandled exceptions unless `GraftSession.IncludeAppDiagnostics = false`. Use `GetDiagnosticsAsync`, `ClearDiagnosticsAsync`, `ExpectNoBindingErrorsAsync`, or `ExpectNoUnhandledExceptionsAsync` (Scenario: `expectNoBindingErrors`; MCP: `graft_get_diagnostics`). Wrap actions with `session.BeginStep("...")` or `session.StepAsync("...", ...)` (Scenario: `group`) to group `OperationTimeline` frames and attach `stepPath` breadcrumbs to `FailureReport`. The agent does not attach these on every RPC. Attachment is best-effort on failure
- Soft assert: `Check` on `session.SoftAssert()` stores `GraftException`, and `DisposeAsync` throws `expect.failed` once (step `softAssert`; individual reports are in `failures`). Expect outside `Check` still fails immediately. Scenario / MCP have no soft step
- Scenario JSON: `ScenarioJson.ParseFile` → `ScenarioRunner.RunAsync` (plus `armOpenFile` / `armSaveFile` / `armOpenFolder` / `armMessageBox` and the cell and window steps). An element step sets either a top-level `automationId` or a nested `target` (`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`). Drag's other side is `toAutomationId` or `to`. The contract is [`docs/scenario.schema.json`](scenario.schema.json). Examples: `tests/sample-apps/SampleWpfApp.Tests/Scenarios/`
- MCP: `Graft.McpServer` (`graft-mcp` .NET tool, stdio). Atomic tools include `graft_get_tree` (`depth` 0 to 50, `maxNodes` 1 to 4000), `graft_arm_open_files`, `graft_get_last_message_box`, dialog arms, and the cell and window steps. `graft_launch` exposes `workingDirectory` (validated by `McpPathPolicy`), `arguments`, `noBuild`, and `initialWindow*`. `graft_set_value`, `graft_send_keys`, and `graft_type_human` accept optional `redact` and mask returned `value`/`text` as `"[redacted]"` when `redact` is `true` or the target is a `PasswordBox`. Failure is `IsError` plus FailureReport JSON
- invoke / setValue fall back native → Peer → SendInput (click / clear+type)
- Whole-solution test parallelism (Phase 31 / X04): the canonical command is `dotnet test Graft.slnx -m:1` (inside an assembly, `SampleUiCollection` / `McpUiCollection`; the caller template is `Graft.TestUtilities.GraftAppFixture`). A process mutex was not adopted because it still could not keep the SendInput foreground. X04 is Done as a practice
- Frame navigation (Phase 32 / H02): sample `SampleFrame` plus page navigation. No dedicated DSL (existing WaitFor / Expect). Done
- Action timeline (Phase 33 / D06): `LaunchOptions.Timeline` (`OutputDirectory` required, `Always`/`OnFailure`). After each action, a PNG plus `index.html` (pace and captions). `ScreenshotAsync` (window or element clip) uses the PNG it already took as the frame (it does not recapture the window). `SaveTimeline()` / dispose finalizes it. Done
- Consolidated sample workbench (`SampleApp.Core` + `SampleCliApp` + `SampleWpfApp` + `SampleWpfApp.Tests` + `SampleWpfApp.FlaUI.Tests`): replaces `SampleTodoApp*`, the flat-sheet `SampleWpfApp`, and the external `tests/wpfui` (`WpfUi.Gallery.Graft.Tests`) dependency with a single production-grade Surrogate AI Workbench covering 6 user flows, contract tests, and FlaUI mirrors. Done
- Not implemented yet: Inspector (F08) and other optional items remain tracked in [`docs/roadmap.md`](roadmap.md). The matrix is [`docs/competitive-gap.md`](competitive-gap.md)

## Documentation screenshots and annotations (planned)

The full contract is in [`docs/design.md` §11](design.md#11-documentation-screenshot-and-annotation-architecture). Issues #192 (PR #282) and #210 (PR #313) are already shipped on `main` (see the `Screenshot` note above). The packages and options below track the remaining unshipped issues #211 through #213.

- **`Graft.Docs` (zero native dependencies, #211, #378):** references `Graft.Core` and runs on Windows and Linux. Provides fluent annotation extensions on `GraftSession` and `Screenshot` (`highlight`, `callout`, `badge`, `arrow`, and `redact`), `Selector` overloads and `WithPaddingPx` on `SessionScreenshotAnnotator`, `AnnotationTheme` tokens, auto-placement, standalone SVG output, versioned sidecar `.graft.json` (`v: 1`) for Sphinx, MkDocs, Docusaurus, and localization pipelines, and public `DocsScenarioAnnotationWriter(IAnnotationRenderer? annotationRenderer = null)` implementing `IScenarioAnnotationWriter` (shared with `Graft.McpServer`).
- **`Graft.Docs.Skia` (optional, #212):** references `Graft.Docs` and `SkiaSharp`. Implements `IAnnotationRenderer` to bake annotations, CJK/Unicode text, and pixel-level `Solid`, `Blur`, or `Pixelate` redaction into standalone PNGs. Use `Graft.Docs.Skia` whenever redacted pixels must not remain recoverable.
- **Scenario JSON and MCP (#213):** extends the `screenshot` step and `graft_screenshot` with optional `paddingPx`, `background`, `format` (`"png"`, `"svg"`, `"bakedPng"`), `sidecarPath`, and `annotations[]`. `graft_screenshot` validates both `path` and `sidecarPath` through `McpPathPolicy`. `Graft.Core` and `Graft.McpServer` do not depend unconditionally on `SkiaSharp`.
