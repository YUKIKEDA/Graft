# Instrumentation API reference

This page lists the public API of `Graft.Instrumentation`, `Graft.Instrumentation.Wpf`, and `Graft.Instrumentation.Analyzer`.

## Build modes and stripped non-`GraftTest` API

`Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship a stripped assembly in `lib/` for normal `Debug` and `Release` builds. Both packages swap in the `GRAFT_TEST` assembly from `grafttest/` only when MSBuild sets `GraftTest` to `true` (or `Configuration` is `GraftTest`).

| Assembly | Available without `GraftTest` | Available only with `GraftTest` |
| --- | --- | --- |
| `Graft.Instrumentation` | `GraftEnvironment` (all members), `GraftClock` (`Current` returning `TimeProvider.System`), and an empty `Agent` class | `Agent` members (`Start`, `Stop`, `Use`, `Reset`, `Current`, `Backend`, `IsRunning`, `ShutdownToken`), `AgentBackend`, `AgentSession`, all `GraftClock` virtual-time members, and all types in `Actions`, `Diagnostics`, `Dialogs`, `Elements`, `Input`, `Screenshot`, `Tree`, and `Windows` |
| `Graft.Instrumentation.Wpf` | None (only internal `WpfInstrumentationAssembly` is compiled) | `DialogHookResult`, `WpfControlActions`, `WpfDialogHooks`, and `WpfGraft` (`0Harmony.dll` is copied alongside the assembly) |
| `Graft.Instrumentation.Analyzer` | Always active (embedded under `analyzers/` in both packages) | Always active (no diagnostics fire when `GRAFT_TEST` is defined in the syntax tree) |

Without `GraftTest`, `Agent.Start`, `WpfGraft`, `WpfControlActions`, and `WpfDialogHooks` are absent from the compiled assemblies.

## `Graft.Instrumentation`

Target frameworks are `net8.0` and `net10.0`.

### Core entry points and clock

| Type | Full name | Availability | Methods | Properties | Constants |
| --- | --- | --- | --- | --- | --- |
| `Agent` | `Graft.Instrumentation.Agent` | Empty class without `GRAFT_TEST` | `Reset`, `Start`, `Stop`, `Use` | `Backend`, `Current`, `IsRunning`, `ShutdownToken` | None |
| `AgentBackend` | `Graft.Instrumentation.AgentBackend` | `GRAFT_TEST` only | None | `ActionabilityChecker`, `AppDiagnostics`, `DataGridOperator`, `ElementCellAccessor`, `ElementChooser`, `ElementExpander`, `ElementHighlighter`, `ElementInvoker`, `ElementKeySender`, `ElementPaster`, `ElementResolver`, `ElementScroller`, `ElementToggler`, `ElementValueSetter`, `FileDropper`, `MenuSelector`, `ScreenshotProvider`, `TreeProvider`, `TreeSelector`, `WindowCatalog` | None |
| `AgentSession` | `Graft.Instrumentation.AgentSession` | `GRAFT_TEST` only | `Dispose` | `PipeName` | None |
| `GraftClock` | `Graft.Instrumentation.GraftClock` | `Current` only without `GRAFT_TEST` | `AdvanceTime`, `CreateTimer`, `GetTimestamp`, `GetUtcNow`, `Register`, `Reset`, `ResetRegistrationForTests`, `SetFixedTime` | `Current`, `IsFrozen`, `Registered`, `TimestampFrequency` | None |
| `GraftEnvironment` | `Graft.Instrumentation.GraftEnvironment` | Always | `IsEnableFlagSet` | None | `ConnectToken`, `Enable`, `PipeName` |

Notes on core entry points and clock:

- `Start` returns immediately when `Enable` is not `1`. When `Enable` is `1`, `Start` throws `InvalidOperationException` if `PipeName` or `ConnectToken` is missing or whitespace.
- `Reset` clears `Backend`, resets pending dialog arms, resets a registered `GraftClock`, and attempts to clear element highlights. `Stop` closes the active `AgentSession` pipe server, clears `Current`, resets dialog arms and clock state, and clears highlights.
- `Use` registers the `AgentBackend` used by the next `Start` call. Unset properties on `AgentBackend` cause their corresponding wire methods to return `action.failed`.
- `ShutdownToken` is signaled when the active named pipe server starts shutting down during a dispatched request.
- `GraftEnvironment` constant values are `GRAFT_ENABLE` for `Enable`, `GRAFT_PIPE_NAME` for `PipeName`, and `GRAFT_CONNECT_TOKEN` for `ConnectToken`.
- In non-`GraftTest` builds, `GraftClock` is a static class whose `Current` property returns `TimeProvider.System`. In `GRAFT_TEST` builds, `GraftClock` inherits from `TimeProvider`, creates and registers a default instance on first access to `Current`, and tracks virtual timers for `SetFixedTime`, `AdvanceTime`, and `Reset`.

### `Graft.Instrumentation.Actions`

All types in `Graft.Instrumentation.Actions` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `ActionabilityCheckOptions` | `Graft.Instrumentation.Actions.ActionabilityCheckOptions` | None | `CheckOcclusion`, `CheckStability`, `FrameIntervalMs`, `StableFrames`, `TimeoutMs`, `Tolerance` |
| `ActionabilityStabilityTracker` | `Graft.Instrumentation.Actions.ActionabilityStabilityTracker` | `FormatTimeoutMessage`, `RecordSample` | `LastBounds`, `PreviousBounds`, `StableCount` |
| `BoundsSnapshot` | `Graft.Instrumentation.Actions.BoundsSnapshot` | `Matches` | `Height`, `Left`, `Top`, `Width` |
| `DataGridRowCondition` | `Graft.Instrumentation.Actions.DataGridRowCondition` | None | `ColumnKey`, `MatchMode`, `Value` |
| `DragActionOptions` | `Graft.Instrumentation.Actions.DragActionOptions` | None | `Button`, `Default`, `FromPoint`, `Modifiers`, `ToPoint` |
| `DragPointSpec` | `Graft.Instrumentation.Actions.DragPointSpec` | None | `Origin`, `X`, `Y` |
| `ElementActionException` | `Graft.Instrumentation.Actions.ElementActionException` | None | `Code` |
| `HumanMouseMotion` | `Graft.Instrumentation.Actions.HumanMouseMotion` | None | `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `Steps` |
| `IActionabilityChecker` | `Graft.Instrumentation.Actions.IActionabilityChecker` | `WaitForStable` | None |
| `IDataGridOperator` | `Graft.Instrumentation.Actions.IDataGridOperator` | `AddRow`, `ClickColumnHeader`, `DeleteSelectedRows`, `SelectCell`, `SelectRow` | None |
| `IElementCellAccessor` | `Graft.Instrumentation.Actions.IElementCellAccessor` | `GetCellText`, `SetCellValue` | None |
| `IElementChooser` | `Graft.Instrumentation.Actions.IElementChooser` | `Select`, `SelectMany` | None |
| `IElementExpander` | `Graft.Instrumentation.Actions.IElementExpander` | `Collapse`, `Expand` | None |
| `IElementHighlighter` | `Graft.Instrumentation.Actions.IElementHighlighter` | `ClearHighlight`, `Highlight` | None |
| `IElementInvoker` | `Graft.Instrumentation.Actions.IElementInvoker` | `BeginInvoke`, `ClickAt`, `ClickHuman`, `DoubleClick`, `DoubleClickHuman`, `Drag`, `DragHuman`, `Hover`, `Invoke`, `InvokeAsync`, `MoveHuman`, `RightClick`, `Wheel`, `WheelHuman` | None |
| `IElementKeySender` | `Graft.Instrumentation.Actions.IElementKeySender` | `PressKeys`, `SendKeys`, `TypeHuman` | None |
| `IElementPaster` | `Graft.Instrumentation.Actions.IElementPaster` | `Paste` | None |
| `IElementScroller` | `Graft.Instrumentation.Actions.IElementScroller` | `ScrollIntoView` | None |
| `IElementToggler` | `Graft.Instrumentation.Actions.IElementToggler` | `Toggle` | None |
| `IElementValueSetter` | `Graft.Instrumentation.Actions.IElementValueSetter` | `SetValue`, `SetValueAsync` | None |
| `IFileDropper` | `Graft.Instrumentation.Actions.IFileDropper` | `DropFiles` | None |
| `IMenuSelector` | `Graft.Instrumentation.Actions.IMenuSelector` | `SelectMenu` | None |
| `ITreeSelector` | `Graft.Instrumentation.Actions.ITreeSelector` | `SelectTree` | None |

### `Graft.Instrumentation.Diagnostics`

All types in `Graft.Instrumentation.Diagnostics` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `IAppDiagnostics` | `Graft.Instrumentation.Diagnostics.IAppDiagnostics` | `ClearDiagnostics`, `GetDiagnostics` | None |

### `Graft.Instrumentation.Dialogs`

All types in `Graft.Instrumentation.Dialogs` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties | Enum values |
| --- | --- | --- | --- | --- |
| `DialogArm` | `Graft.Instrumentation.Dialogs.DialogArm` | `ArmCancel`, `ArmPath`, `ArmPaths`, `Reset`, `TryConsume`, `TryConsumePaths` | `OpenFile`, `OpenFolder`, `SaveFile` | None |
| `MessageBoxArm` | `Graft.Instrumentation.Dialogs.MessageBoxArm` | `ArmResult`, `RecordCapture`, `Reset`, `TryConsume`, `TryConsumeResult` | `LastCapture` | None |
| `MessageBoxArmResult` | `Graft.Instrumentation.Dialogs.MessageBoxArmResult` | None | None | `None`, `OK`, `Cancel`, `Yes`, `No` |

Notes on dialogs:

- `OpenFile`, `SaveFile`, and `OpenFolder` maintain independent one-shot arm state.
- `ArmResult` parses result names case-insensitively against `None`, `OK`, `Cancel`, `Yes`, and `No`, and clears `LastCapture`.
- `TryConsume`, `TryConsumePaths`, and `TryConsumeResult` clear the pending arm on consumption.

### `Graft.Instrumentation.Elements`

All types in `Graft.Instrumentation.Elements` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `ElementResolveException` | `Graft.Instrumentation.Elements.ElementResolveException` | None | `Code` |
| `ElementSelector` | `Graft.Instrumentation.Elements.ElementSelector` | `FromQuery` | `AutomationId`, `ControlType`, `HasScoringField`, `Name`, `NearAutomationId`, `Nth`, `RuntimeId` |
| `IElementResolver` | `Graft.Instrumentation.Elements.IElementResolver` | `Resolve` | None |
| `ResolvedElement` | `Graft.Instrumentation.Elements.ResolvedElement` | None | `AutomationId`, `ControlType`, `RuntimeId`, `Target` |

### `Graft.Instrumentation.Input`

All types in `Graft.Instrumentation.Input` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `InputInjector` | `Graft.Instrumentation.Input.InputInjector` | `ClickHuman`, `DoubleClick`, `DoubleClickHuman`, `Drag`, `DragHuman`, `LeftClick`, `MoveHuman`, `MoveTo`, `PressChord`, `RightClick`, `SelectAllAndDelete`, `SetForegroundWindow`, `TypeText`, `Wheel`, `WheelHuman` | None |

### `Graft.Instrumentation.Screenshot`

All types in `Graft.Instrumentation.Screenshot` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `IScreenshotProvider` | `Graft.Instrumentation.Screenshot.IScreenshotProvider` | `Capture` | None |
| `ScreenshotCapture` | `Graft.Instrumentation.Screenshot.ScreenshotCapture` | None | `Meta`, `PngBytes` |
| `ScreenshotOptions` | `Graft.Instrumentation.Screenshot.ScreenshotOptions` | None | `Background`, `Default`, `Dpi`, `HasElementSelector`, `IncludeObstacles`, `PaddingPx`, `Selector`, `Targets` |
| `ScreenshotTargetSpec` | `Graft.Instrumentation.Screenshot.ScreenshotTargetSpec` | None | `Id`, `Selector` |

### `Graft.Instrumentation.Tree`

All types in `Graft.Instrumentation.Tree` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `GetTreeOptions` | `Graft.Instrumentation.Tree.GetTreeOptions` | None | `MaxDepth`, `MaxNodes` |
| `IUiTreeProvider` | `Graft.Instrumentation.Tree.IUiTreeProvider` | `GetTree`, `GetTreeAsync` | None |

### `Graft.Instrumentation.Windows`

All types in `Graft.Instrumentation.Windows` are compiled only under `GRAFT_TEST`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `IWindowCatalog` | `Graft.Instrumentation.Windows.IWindowCatalog` | `ActivateWindow`, `ListWindows`, `MoveWindow`, `RequestShutdown`, `ResizeWindow`, `SetWindowState`, `SwitchWindow` | None |

## `Graft.Instrumentation.Wpf`

Target frameworks are `net8.0-windows` and `net10.0-windows`. All four public types below are excluded in non-`GraftTest` builds.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `DialogHookResult` | `Graft.Instrumentation.Wpf.DialogHookResult` | None | `Canceled`, `Path`, `Paths` |
| `WpfControlActions` | `Graft.Instrumentation.Wpf.WpfControlActions` | `Clear`, `RegisterInvoke`, `RegisterSetValue`, `RegisterToggle` | None |
| `WpfDialogHooks` | `Graft.Instrumentation.Wpf.WpfDialogHooks` | `Clear`, `RegisterOpenFile`, `RegisterOpenFolder`, `RegisterSaveFile`, `TryConsumeOpenFile`, `TryConsumeOpenFolder`, `TryConsumeSaveFile` | None |
| `WpfGraft` | `Graft.Instrumentation.Wpf.WpfGraft` | `ResetForTests`, `Use` | None |

Notes on `Graft.Instrumentation.Wpf`:

- Call `Use` on `WpfGraft` once before calling `Start` on `Agent`. It registers all WPF providers on `AgentBackend` and applies Harmony patches for CommonItemDialog, MessageBox, Windows API Code Pack, and WinForms dialogs once per process. Those built-in patches are never removed on `Stop` or `ResetForTests`.
- `DialogHookResult` exposes `Canceled`, `Paths`, and `Path` (the first entry in `Paths`, or `null` when canceled or empty).
- `WpfControlActions` runs the handler for the most specific registered control type assignable to the live element. Return `true` when handled, or `false` to continue to the built-in native, AutomationPeer, and SendInput path. Disabled or hidden elements never reach a handler.
- `WpfDialogHooks` registers custom Harmony prefix hooks that consume `OpenFolder`, `OpenFile`, or `SaveFile` from `DialogArm`. Calling `Clear` on `WpfDialogHooks` unpatches custom hooks while keeping built-in patches installed.

## `Graft.Instrumentation.Analyzer`

Target framework is `netstandard2.0`. This analyzer ships embedded inside both `Graft.Instrumentation` and `Graft.Instrumentation.Wpf`.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `AgentStartRequiresGraftTestAnalyzer` | `Graft.Instrumentation.Analyzer.AgentStartRequiresGraftTestAnalyzer` | `Initialize` | `SupportedDiagnostics` |

### Diagnostic `GRAFT001`

| Field | Value |
| --- | --- |
| ID | `GRAFT001` |
| Title | `Graft instrumentation API requires GRAFT_TEST` |
| Category | `Graft.Safety` |
| Default severity | `Error` |
| Enabled by default | `true` |
| Protected members | `Agent` (`Start`, `Stop`, `Use`, `Reset`), `WpfGraft` (`Use`, `ResetForTests`), `WpfControlActions` (`RegisterInvoke`, `RegisterSetValue`, `RegisterToggle`, `Clear`), and `WpfDialogHooks` (`RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear`) |
| Evaluation rule | Checks only whether `GRAFT_TEST` is defined in the syntax tree preprocessor symbols. Unresolved calls against stripped non-`GraftTest` assemblies still report `GRAFT001`. References inside `nameof` are ignored. |
