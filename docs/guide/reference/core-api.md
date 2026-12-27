# Graft Core and test utilities API reference

This page lists the public API of `Graft.Core` (excluding `Graft.Core.Scenario` types) and `Graft.TestUtilities`. Types under `Graft.Core.Scenario` are documented in the [Scenario JSON reference](scenario-json.md).

## Namespaces

| Namespace | Package | Scope |
| --- | --- | --- |
| `Graft.Core` | `Graft.Core` | App launch, session lifecycle, low-level named-pipe connection, element queries, screenshots, options, and scopes. |
| `Graft.Core.Selectors` | `Graft.Core` | Selector model, tree scoring resolver, scoring weights, and healing candidate generation. |
| `Graft.Core.Diagnostics` | `Graft.Core` | Failure reports, failure step identifiers, operation ring buffer, and visual tree diffing. |
| `Graft.TestUtilities` | `Graft.TestUtilities` | Shared xUnit collection fixture for launching and resetting an app under test. |

## Entry and session

These types in `Graft.Core` launch an app under test, maintain the named-pipe session, expose low-level protocol calls, represent errors, and group assertions or timeline steps.

### `Application`

Static class in `Graft.Core`. Entry points for launching and connecting to instrumented apps.

| Method | Description |
| --- | --- |
| `LaunchAsync` | Starts an app under test with Graft environment variables (`options`, optional `cancellationToken`), connects over the named pipe, completes handshake, applies optional initial window bounds, and returns `GraftSession`. Throws `GraftException` if launch, connection, handshake, or timeout fails, or if the process exits before accepting a connection. |
| `ConnectAsync` | Low-level helper that connects to an already-running agent pipe (`pipeName`, `token`, `timeout`, optional `cancellationToken`) and returns an open `AgentConnection`. Throws `GraftException` on connection, handshake, or timeout failure. |

### `GraftSession`

Sealed class in `Graft.Core` implementing `IAsyncDisposable`. Owns the child process and its `AgentConnection`.

#### Properties

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `Connection` | `AgentConnection` | Set at launch | Handshaken named-pipe connection for this session. |
| `ProcessId` | `int` | Child PID (`0` if unavailable) | Process identifier of the app under test. |
| `WaitOptions` | `WaitOptions` | `new WaitOptions()` | Gettable and settable timeout and stability defaults used by `GetBy` queries. |
| `TimelineIndexPath` | `string?` | `null` | Path to the timeline `index.html` after finalize, when retention keeps artifacts. |
| `IncludeTreeDiff` | `bool` | `true` | Gets or sets whether failure reports include a tree diff against the last successful `getTree`. Setting this property to `false` clears the baseline. |
| `IncludeAppDiagnostics` | `bool` | `true` | Gets or sets whether failure reports attach buffered app diagnostics. |

#### Methods

| Method | Description |
| --- | --- |
| `SoftAssert` | Creates a `SoftAssertScope` that collects `GraftException` failures from `Check` calls until disposal. |
| `BeginStep` | Starts a nested logical step by `name` (and optional `description`) and returns a `StepScope` for timeline grouping and failure report breadcrumbs. |
| `StepAsync` | Executes an async `action` delegate inside a named logical step (with optional `description`), recording elapsed duration and status. |
| `GetBy` | Creates an `ElementQuery` for a composite `Selector`. |
| `GetByAutomationId` | Creates an `ElementQuery` matching an exact automation id. |
| `GetByName` | Creates an `ElementQuery` matching an exact display name. |
| `GetByControlType` | Creates an `ElementQuery` matching an exact control type label. |
| `GetTreeAsync` | Reads the live visual tree for the current target window with optional `depth` and `maxNodes` limits. |
| `ListWindowsAsync` | Lists open windows with session-local window identifiers. |
| `SwitchToWindowAsync` | Changes the agent target window by `windowId` for subsequent tree, resolve, screenshot, and action calls. |
| `ActivateWindowAsync` | Attempts to activate a window (current target when `windowId` is omitted) without changing the target window. |
| `ResizeWindowAsync` | Resizes a window to `width` by `height` in device-independent pixels (optional `windowId`). |
| `MoveWindowAsync` | Moves a window to `left` and `top` coordinates in device-independent pixels (optional `windowId`). |
| `SetWindowStateAsync` | Sets window state to `"normal"`, `"minimized"`, or `"maximized"` (optional `windowId`). |
| `WaitForWindowAsync` | Waits until a window matching `title`, `automationId`, or both appears (optional `timeout`, `switchTo` defaulting to `true`) and returns `WindowInfo`. |
| `WaitForWindowClosedAsync` | Waits until no open window matches `title`, `automationId`, or both (optional `timeout`). |
| `ArmOpenFileAsync` | Arms the next `OpenFileDialog` seam to return a single `path` or multiple `paths` (one-shot). |
| `ArmOpenFileCancelAsync` | Arms the next `OpenFileDialog` seam to report cancel (one-shot). |
| `ArmSaveFileAsync` | Arms the next `SaveFileDialog` seam to return `path` (one-shot). |
| `ArmSaveFileCancelAsync` | Arms the next `SaveFileDialog` seam to report cancel (one-shot). |
| `ArmOpenFolderAsync` | Arms the next `OpenFolderDialog` seam to return `path` (one-shot). |
| `ArmOpenFolderCancelAsync` | Arms the next `OpenFolderDialog` seam to report cancel (one-shot). |
| `ArmMessageBoxAsync` | Arms the next `MessageBox.Show` seam to return `result` (one-shot). |
| `GetLastMessageBoxAsync` | Returns the captured payload from the most recent intercepted `MessageBox.Show` call, or `null`. |
| `GetPendingDialogArmsAsync` | Reports which one-shot dialog test seams still have pending arms without consuming them. |
| `ExpectDialogConsumedAsync` | Asserts that all armed dialog seams have been consumed. Throws `GraftException` if any arm remains pending. |
| `ScreenshotAsync` | Captures a PNG `Screenshot` of the current target window (with optional `ScreenshotCaptureOptions`). Open ToolTips, Popups, and ContextMenus are composited in screen space. |
| `ExpectScreenshotAsync` | Captures the current target window and compares it against `baselinePath` using optional `ScreenshotExpectOptions`, returning `ScreenshotDiffResult`. |
| `SaveTimeline` | Finalizes timeline artifacts immediately and returns the index path when kept. Safe to call more than once. |
| `ClearHighlightAsync` | Removes all active highlight adorner overlays from the target window. |
| `GetDiagnosticsAsync` | Returns buffered binding errors and unhandled exceptions from the app under test. |
| `ClearDiagnosticsAsync` | Clears buffered runtime diagnostics in the app under test. |
| `ExpectNoBindingErrorsAsync` | Throws `GraftException` if any WPF data-binding errors have been recorded since session start or the last clear. |
| `ExpectNoUnhandledExceptionsAsync` | Throws `GraftException` if any dispatcher or `AppDomain` unhandled exceptions have been recorded since session start or the last clear. |
| `SetFixedTimeAsync` | Pins the app's registered clock to the given UTC `DateTimeOffset`. |
| `AdvanceTimeAsync` | Advances the app's registered clock by `delta`, firing due timers in order. |
| `ResetClockAsync` | Restores the app's registered clock to live system time. |
| `DisposeAsync` | Finalizes the timeline, requests graceful shutdown when enabled, closes the pipe, and terminates the child process if it does not exit within `ShutdownTimeout`. |

### `AgentConnection`

Sealed class in `Graft.Core` implementing `IAsyncDisposable`. Low-level named-pipe RPC client used by `GraftSession` and advanced callers. Most element actions provide both `SelectorQuery` and `string` automation id overloads.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `DefaultTreeDepth` | `50` | Default maximum depth requested by `GetTreeAsync` when no limit is passed. |
| `DefaultTreeMaxNodes` | `4000` | Default maximum node count requested by `GetTreeAsync` when no limit is passed. |

#### Methods

| Method | Description |
| --- | --- |
| `ConnectAsync` | Static method that connects to `pipeName` with `token` within `timeout`, completes handshake, and returns `AgentConnection`. |
| `GetTreeAsync` | Calls `getTree` with default limits or explicit nullable `depth` and `maxNodes`. |
| `InvokeAsync` | Calls `invoke` on the target element. |
| `RightClickAsync` | Calls `rightClick` on the target element. |
| `DoubleClickAsync` | Calls `doubleClick` on the target element. |
| `HoverAsync` | Calls `hover` on the target element. |
| `DragAsync` | Calls `drag` between `target` and `to`, or within `target` when `to` is omitted, with optional `DragOptions`. |
| `ClickAtAsync` | Calls `clickAt` at `offsetX` and `offsetY` DIP offsets from the element's clickable point. |
| `WheelAsync` | Calls `wheel` with scroll `delta` over the target element. |
| `MoveHumanAsync` | Calls `moveHuman` over `durationMs` with optional `HumanMouseOptions`. |
| `ClickHumanAsync` | Calls `clickHuman` over `durationMs` with optional `button` (default `"left"`), `pressMs` (default `50`), and `HumanMouseOptions`. |
| `DoubleClickHumanAsync` | Calls `doubleClickHuman` over `durationMs` with optional `pressMs` (default `50`), `intervalMs` (default `80`), and `HumanMouseOptions`. |
| `DragHumanAsync` | Calls `dragHuman` between `target` and optional `to` over `durationMs`, with optional `DragOptions`, `moveDurationMs` (default `0`), `holdMs` (default `30`), and `HumanMouseOptions`. |
| `WheelHumanAsync` | Calls `wheelHuman` with `delta`, `steps`, `intervalMs`, and optional `moveDurationMs` (default `0`). |
| `WaitForStableAsync` | Calls `waitForStable` with optional `stableFrames`, `frameIntervalMs`, `timeoutMs`, `checkOcclusion` (default `false`), `tolerance`, and `checkStability` (default `true`). |
| `HighlightAsync` | Calls `highlight` to draw a non-hit-testable adorner with optional `durationMs`, `label`, and `color`. |
| `ClearHighlightAsync` | Calls `clearHighlight` to remove all active highlight adorners. |
| `DropFilesAsync` | Calls `dropFiles` to simulate dropping `paths` onto an `AllowDrop` target element. |
| `SetValueAsync` | Calls `setValue` on the target element. |
| `ToggleAsync` | Calls `toggle` on the target element. |
| `SendKeysAsync` | Calls `sendKeys` with literal `text`. |
| `TypeHumanAsync` | Calls `typeHuman` with `text` and per-character `delayMs`. |
| `PasteAsync` | Calls `paste` with `text` and `restoreClipboard` (default `true`). |
| `PressKeysAsync` | Calls `pressKeys` with one keyboard chord string. |
| `ScrollIntoViewAsync` | Calls `scrollIntoView` (with optional item `index`) and returns `ElementIdentity`. |
| `SelectAsync` | Calls `select` for a list or combo item by zero-based `index`. |
| `SelectByKeyAsync` | Calls `select` using an item name `key`. |
| `SelectTreeAsync` | Calls `selectTree` for a slash-separated automation id `path` inside a `TreeView`. |
| `SelectManyAsync` | Calls `selectMany` to replace multi-selection with `indexes`. |
| `SelectMenuAsync` | Calls `selectMenu` for a slash-separated automation id `path` under a menu root. |
| `GetCellTextAsync` | Calls `getCellText` for a `DataGrid` cell by `row` or `DataGridRowCondition`, and by column index or `columnKey`. |
| `SetCellValueAsync` | Calls `setCellValue` for a `DataGrid` cell by `row` or `DataGridRowCondition`, and by column index or `columnKey`. |
| `SelectCellAsync` | Calls `selectCell` for a `DataGrid` cell by `row` or `DataGridRowCondition`, and by column index or `columnKey`. |
| `SelectRowAsync` | Calls `selectRow` by `columnKey`, `value`, and optional ordinal `match` mode. |
| `ClickColumnHeaderAsync` | Calls `clickColumnHeader` for `columnKey`. |
| `AddRowAsync` | Calls `addRow` on the target `DataGrid`. |
| `DeleteSelectedRowsAsync` | Calls `deleteSelectedRows` on the target `DataGrid`. |
| `ExpandAsync` | Calls `expand` on the target element. |
| `CollapseAsync` | Calls `collapse` on the target element. |
| `ListWindowsAsync` | Calls `listWindows` and returns `ListWindowsResult`. |
| `SwitchWindowAsync` | Calls `switchWindow` to select the target window by `windowId`. |
| `ActivateWindowAsync` | Calls `activateWindow` without changing the target window (optional `windowId`). |
| `ResizeWindowAsync` | Calls `resizeWindow` with DIP `width` and `height` (optional `windowId`). |
| `MoveWindowAsync` | Calls `moveWindow` with DIP `left` and `top` (optional `windowId`). |
| `SetWindowStateAsync` | Calls `setWindowState` with `state` (optional `windowId`). |
| `InvokeOpeningWindowAsync` | Calls `invokeOpeningWindow` for a non-blocking invoke that may open a dialog or window. |
| `ArmOpenFileAsync` | Calls `armOpenFile` with one `path` or multiple `paths`. |
| `ArmOpenFileCancelAsync` | Calls `armOpenFileCancel`. |
| `ArmSaveFileAsync` | Calls `armSaveFile` with `path`. |
| `ArmSaveFileCancelAsync` | Calls `armSaveFileCancel`. |
| `ArmOpenFolderAsync` | Calls `armOpenFolder` with `path`. |
| `ArmOpenFolderCancelAsync` | Calls `armOpenFolderCancel`. |
| `ArmMessageBoxAsync` | Calls `armMessageBox` with `result`. |
| `GetLastMessageBoxAsync` | Calls `getLastMessageBox` and returns `MessageBoxCapture?`. |
| `GetPendingDialogArmsAsync` | Calls `getDialogArms` and returns `PendingDialogArmsResult`. |
| `GetDiagnosticsAsync` | Calls `getDiagnostics` and returns `GetDiagnosticsResult`. |
| `ClearDiagnosticsAsync` | Calls `clearDiagnostics`. |
| `SetFixedTimeAsync` | Calls `setFixedTime` with a UTC `DateTimeOffset`. |
| `AdvanceTimeAsync` | Calls `advanceTime` by `delta`. |
| `ResetClockAsync` | Calls `resetClock`. |
| `ShutdownAsync` | Calls `shutdown` to request graceful app exit. |
| `ScreenshotAsync` | Calls `screenshot` for the window or element clip (accepts `SelectorQuery?`, `ScreenshotCaptureOptions?`, or `automationId` and `runtimeId`) and returns `(ScreenshotResult Meta, byte[] PngBytes)`. |
| `DisposeAsync` | Closes the named pipe connection. |

### `GraftException`

Sealed class in `Graft.Core` deriving from `Exception`. Carries a stable error code and optional failure report.

| Property | Type | Description |
| --- | --- | --- |
| `Code` | `string` | Stable error code from `Graft.Protocol.GraftErrorCodes`. |
| `Report` | `FailureReport?` | Structured failure report when attached by `Graft.Core`, otherwise `null`. |

### `SoftAssertScope`

Sealed class in `Graft.Core` implementing `IAsyncDisposable`. Buffers `GraftException` failures until disposal. Any non-`GraftException` propagates immediately.

| Member | Kind | Description |
| --- | --- | --- |
| `FailureCount` | Property (`int`) | Number of `GraftException` failures stored so far. |
| `Check` | Method | Awaits one `Task` operation and stores a `GraftException` instead of throwing. Throws `ObjectDisposedException` if disposed before or during execution. |
| `DisposeAsync` | Method | Marks the scope disposed and throws one aggregate `GraftException` (code `"expect.failed"`, step `"softAssert"`, with individual reports in `Failures`) if any check failed. |

### `StepScope`

Sealed class in `Graft.Core` implementing `IDisposable`. Tracks one active step created by `BeginStep`.

| Method | Description |
| --- | --- |
| `MarkFailed` | Marks the step so disposal records `"failed"` instead of `"passed"`. Safe to call multiple times. Has no effect after `Dispose`. |
| `Dispose` | Closes the step and records its elapsed duration and status in the session timeline. |

## Selectors

These types live in `Graft.Core.Selectors`.

### `Selector`

Sealed class describing composite matching criteria scored against a visual tree. `Child` and `Descendant` are mutually exclusive.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `MaxNestingDepth` | `8` | Maximum allowed nesting depth across `Has`, `Child`, and `Descendant` (root is `0`). |

#### Properties

| Property | Type | Description |
| --- | --- | --- |
| `AutomationId` | `string?` | Exact automation id criterion. |
| `Name` | `string?` | Exact automation or display name criterion. |
| `ControlType` | `string?` | Exact control type label criterion. |
| `NearAutomationId` | `string?` | Score bonus when an ancestor has this automation id. |
| `Nth` | `int?` | Zero-based index among qualifying matches in tree order. |
| `Has` | `Selector?` | Descendant selector filter evaluated in `Graft.Core`. Requires a matching strict descendant. |
| `HasText` | `string?` | Ordinal substring filter evaluated in `Graft.Core` against own or descendant `Name` or `Value`. |
| `Child` | `Selector?` | Direct child selector evaluated in `Graft.Core`. Mutually exclusive with `Descendant`. |
| `Descendant` | `Selector?` | Strict descendant selector evaluated in `Graft.Core`. Mutually exclusive with `Child`. |

#### Methods

| Method | Description |
| --- | --- |
| `ByAutomationId` | Static factory matching `automationId` only. |
| `ByName` | Static factory matching `name` only. |
| `ByControlType` | Static factory matching `controlType` only. |
| `Filter` | Returns a copy narrowed by `has`, `hasText`, or both. Throws `ArgumentException` if neither is given, if `hasText` is whitespace, or if the same filter field is already set. |

### `TreeSelector`

Static class that resolves a `Selector` against a `TreeNode` visual tree by scoring.

| Method | Description |
| --- | --- |
| `Resolve` | Returns the unique best-scoring `TreeNode` at or above `Threshold`. Throws `GraftException` with `selector.invalid`, `element.notFound`, or `element.ambiguous`. |
| `ResolveAll` | Returns all `TreeNode` elements tied for the best score at or above `Threshold` in tree order, or an empty list when none match. |
| `ResolveChild` | Picks a unique direct child of `parent` matching `selector` (optional zero-based `nth`). |
| `ResolveSibling` | Picks a unique sibling of `node` under `root` matching `selector` (optional zero-based `nth`). |
| `Score` | Computes the integer score for one `node` against `selector` and optional `ancestorAutomationIds`. |

### `SelectorHealer`

Static class that generates alternate selectors when resolution fails.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `MaxCandidates` | `5` | Maximum number of healing candidates attached to a failure report. |
| `ReasonRelaxed` | `relaxed` | Reason label for a strict criterion-subset candidate. |
| `ReasonStableIdentity` | `stableIdentity` | Reason label for a `Name` + `ControlType` + `NearAutomationId` candidate. |

#### Methods

| Method | Description |
| --- | --- |
| `ProposeCandidates` | Returns up to `MaxCandidates` `HealingCandidate` entries for `failedSelector` against `root`, sorted by descending score. |
| `TryGetAutoHeal` | Sets `healed` and returns `true` when exactly one best-scoring `ReasonRelaxed` candidate uniquely resolves an element with a non-empty automation id at or above `Threshold`. Never auto-applies `ReasonStableIdentity` candidates or filtered selectors. |

### `SelectorWeights`

Static class exposing integer scoring weights and the match threshold.

| Constant | Value | Description |
| --- | --- | --- |
| `AutomationId` | `100` | Weight for an exact automation id match. |
| `Name` | `60` | Weight for an exact name match (reaches `Threshold` alone). |
| `ControlType` | `60` | Weight for an exact control type match (reaches `Threshold` alone). |
| `NearPath` | `20` | Weight for a matching ancestor automation id. |
| `Threshold` | `60` | Minimum score required to accept a match. |

## Element queries

### `ElementQuery`

Sealed class in `Graft.Core` representing a lazy query against the visual tree with chained relative steps, actions, input, `DataGrid` helpers, waits, assertions, and screenshots.

#### Scoping and relative traversal

| Method | Description |
| --- | --- |
| `Child` | Narrows to a direct child matching `selector`. |
| `ChildByAutomationId` | Narrows to a direct child with the given automation id. |
| `ChildByName` | Narrows to a direct child with the given display name. |
| `Descendant` | Narrows to a strict descendant matching `selector`. |
| `Sibling` | Narrows to a sibling matching `selector`. |
| `SiblingByAutomationId` | Narrows to a sibling with the given automation id. |
| `Filter` | Narrows matches by optional strict descendant selector `has`, ordinal substring `hasText`, or both. |
| `Has` | Narrows matches to elements containing a strict descendant matching `selector`. |
| `HasText` | Narrows matches to elements whose own or descendant `Name` or `Value` contains `text` (ordinal). |
| `First` | Picks the first match (`Nth(0)`) in the current scope. |
| `Last` | Picks the last match in the current scope. |
| `Nth` | Picks the zero-based `index` match in the current scope. |
| `WithWaitOptions` | Returns a copy bound to `waitOptions`, preserving selector and relative steps. |
| `WithTimeout` | Returns a copy with both `ActionTimeout` and `ExpectTimeout` set to `timeout`, preserving poll interval and stability settings. |

#### Actions

| Method | Description |
| --- | --- |
| `InvokeAsync` | Waits until actionable, then invokes the element. |
| `RightClickAsync` | Waits until actionable, then right-clicks the element. |
| `DoubleClickAsync` | Waits until actionable, then double-clicks the element via `SendInput`. |
| `HoverAsync` | Waits until actionable, then moves the pointer over the element via `SendInput`. |
| `DragAsync` | Waits until actionable, then drags to a destination automation id or `Selector`, or within the element using `DragOptions`. |
| `ClickAtAsync` | Waits until actionable, then left-clicks at `offsetX` and `offsetY` DIP offsets from the clickable point. |
| `WheelAsync` | Waits until actionable, then scrolls the mouse wheel by `delta` via `SendInput`. |
| `MoveHumanAsync` | Waits until actionable, then moves the pointer over `durationMs` along an eased trajectory with optional `HumanMouseOptions`. |
| `ClickHumanAsync` | Waits until actionable, then moves along an eased trajectory over `durationMs` and clicks (`button` default `"left"`, `pressMs` default `50`, optional `HumanMouseOptions`). |
| `DoubleClickHumanAsync` | Waits until actionable, then moves along an eased trajectory over `durationMs` and double-clicks (`pressMs` default `50`, `intervalMs` default `80`, optional `HumanMouseOptions`). |
| `DragHumanAsync` | Waits until actionable, then drags to a target automation id or `Selector`, or within the element, along an eased trajectory (`durationMs`, optional `DragOptions`, `moveDurationMs` default `0`, `holdMs` default `30`, optional `HumanMouseOptions`). |
| `WheelHumanAsync` | Waits until actionable, then scrolls the mouse wheel over paced `steps` with `intervalMs` and optional `moveDurationMs` (default `0`). |
| `DropFilesAsync` | Waits until actionable, then simulates dropping `paths` onto the element using `DataFormats.FileDrop`. |
| `InvokeOpeningWindowAsync` | Invokes via `BeginInvoke` and optionally waits for a new window (`waitForNewWindow`), returning `WindowInfo?`. |
| `ToggleAsync` | Waits until actionable, then toggles the element. |
| `ScrollIntoViewAsync` | Waits until present, then scrolls the element (or list item at `index`) into view and returns `ElementIdentity`. |
| `ExpandAsync` | Waits until actionable, then expands the element. |
| `CollapseAsync` | Waits until actionable, then collapses the element. |

#### Input and selection

| Method | Description |
| --- | --- |
| `SetValueAsync` | Waits until actionable, then replaces the value (with optional `redact` flag). Parses `Slider` values as invariant-culture `double`. |
| `SendKeysAsync` | Waits until actionable, then types literal `text` (with optional `redact` flag). |
| `TypeHumanAsync` | Waits until actionable, then types `text` one character at a time with `delay` between characters (with optional `redact` flag). |
| `PasteAsync` | Waits until actionable, then pastes `text` through the clipboard without `SendInput` (optional `PasteOptions`). |
| `PressAsync` | Waits until actionable, then presses one keyboard chord string (`keys`). |
| `SelectAsync` | Waits until actionable, then selects a list or combo item by zero-based `index` or exact item name `key`. |
| `SelectTreeAsync` | Waits until actionable, then expands along a slash-separated automation id `path` and selects the leaf in a `TreeView`. |
| `SelectManyAsync` | Waits until actionable, then replaces multi-selection on a `ListBox` or `DataGrid` with `indexes` (an empty list clears selection). |
| `SelectMenuAsync` | Waits until actionable, then selects a slash-separated automation id `path` from a menu root. |

#### `DataGrid` operations

| Method | Description |
| --- | --- |
| `GetCellTextAsync` | Waits until actionable, then reads cell display text by `row` or `DataGridRowCondition`, and by column index or `columnKey`. |
| `SetCellValueAsync` | Waits until actionable, then writes cell value by `row` or `DataGridRowCondition`, and by column index or `columnKey` (with optional `redact` flag). |
| `SelectCellAsync` | Waits until actionable, then selects a cell by `row` or `DataGridRowCondition`, and by column index or `columnKey`. |
| `SelectRowAsync` | Waits until actionable, then selects the row whose cell at `columnKey` matches `value` using optional ordinal `match` mode. |
| `ClickColumnHeaderAsync` | Waits until actionable, then clicks the header matching `columnKey`. |
| `AddRowAsync` | Waits until actionable, then adds a new row. |
| `DeleteSelectedRowsAsync` | Waits until actionable, then deletes selected rows. |
| `ExpectCellTextAsync` | Waits until the cell identified by `row` or `DataGridRowCondition` and column index or `columnKey` equals `expectedText`. |

#### Queries and screenshots

| Method | Description |
| --- | --- |
| `GetTextAsync` | Waits until present and returns `TreeNode.Name`. |
| `GetValueAsync` | Waits until present and returns `TreeNode.Value`. |
| `CountAsync` | Returns the current count of elements matching this query (including relative steps). |
| `GetAllAsync` | Returns all currently matching `TreeNode` elements in tree order. |
| `GetAllNamesAsync` | Returns display names (`TreeNode.Name`) of all currently matching elements in tree order. |
| `GetAllValuesAsync` | Returns values (`TreeNode.Value`) of all currently matching elements in tree order. |
| `IsVisibleAsync` | Checks once without waiting whether the element is present and visible. |
| `IsEnabledAsync` | Checks once without waiting whether the element is present and enabled. |
| `ScreenshotAsync` | Waits until present, then captures a PNG `Screenshot` clip of the element (with optional `ScreenshotCaptureOptions`). Open ToolTips and Popups for the element or its descendants are composited in screen space. |
| `ExpectScreenshotAsync` | Waits until present, captures a PNG clip, and compares it against `baselinePath` with optional `ScreenshotExpectOptions`, returning `ScreenshotDiffResult`. |

#### Waits, highlight, and expectations

| Method | Description |
| --- | --- |
| `WaitForAsync` | Waits until the element is present in the visual tree and returns `TreeNode`. |
| `WaitForTransientAsync` | Waits for a transient element to appear, captures its `TreeNode`, and optionally waits for it to disappear using `TransientWaitOptions`. |
| `WaitForStableAsync` | Waits until bounds stabilize across consecutive frames and optionally checks hit-test occlusion (`stableFrames`, `sampleInterval`, `checkOcclusion`, `tolerance`, `timeout`). |
| `HighlightAsync` | Waits until present, then draws a non-hit-testable adorner highlight with optional `durationMs`, `label`, and `color`. |
| `ExpectGoneAsync` | Waits until the element is not found or not visible. |
| `ExpectCountAsync` | Waits until the count of matching elements equals `expectedCount` (optional `WaitOptions`). |
| `ExpectNameAsync` | Waits until `TreeNode.Name` equals `expectedName`. |
| `ExpectNameContainsAsync` | Waits until `TreeNode.Name` contains `substring`. |
| `ExpectNameMatchesAsync` | Waits until `TreeNode.Name` matches the regex `pattern`. |
| `ExpectValueAsync` | Waits until `TreeNode.Value` equals `expectedValue`. |
| `ExpectToolTipAsync` | Waits until the element's open ToolTip text equals `expectedToolTip`. |
| `ExpectSelectedAsync` | Waits until selected state equals `expectedSelected`. |
| `ExpectExpandedAsync` | Waits until expanded state equals `expectedExpanded`. |
| `ExpectCheckedAsync` | Waits until checked state equals `expectedChecked`. |
| `ExpectEnabledAsync` | Waits until enabled state equals `expectedEnabled`. |
| `ExpectVisibleAsync` | Waits until visible state equals `expectedVisible`. |
| `ExpectFocusedAsync` | Waits until focused state is `true`. |

## Screenshots and image diff

These types live in `Graft.Core`.

### `Screenshot`

Sealed class representing a captured PNG screenshot with pixel dimensions, DPI, element bounds, and leaf UI obstacle metadata.

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `Format` | Property | `string` | Image format (for example, `"png"`). |
| `Width` | Property | `int` | Reported width in pixels. |
| `Height` | Property | `int` | Reported height in pixels. |
| `PixelWidth` | Property | `int` | Exact integer pixel width of the encoded PNG. Defaults to `Width` when omitted by older agents. |
| `PixelHeight` | Property | `int` | Exact integer pixel height of the encoded PNG. Defaults to `Height` when omitted by older agents. |
| `DpiX` | Property | `double?` | Horizontal DPI of the captured visual, or `null` when omitted. |
| `DpiY` | Property | `double?` | Vertical DPI of the captured visual, or `null` when omitted. |
| `Bounds` | Property | `IReadOnlyList<ScreenshotElementBounds>` | Element bounding boxes measured in the same frame in PNG pixel coordinates. |
| `Obstacles` | Property | `IReadOnlyList<ScreenshotElementBounds>` | Visible leaf UI element bounds collected in the same frame in PNG pixel coordinates. |
| `PngBytes` | Property | `byte[]` | Defensive copy of the PNG byte payload. |
| `SaveAsync` | Method | `Task` | Writes `PngBytes` to `path`, creating parent directories when needed. |

### `ScreenshotCaptureOptions`

Sealed class controlling screenshot capture options.

| Property | Type | Description |
| --- | --- | --- |
| `Targets` | `IReadOnlyList<ScreenshotTarget>?` | Target selectors to measure in the same UI dispatcher frame as the render. |
| `PaddingPx` | `int?` | Non-negative pixel padding around an element clip, clamped to rendered bounds. Ignored for window captures. |
| `Background` | `string?` | Background mode. Accepts `"transparent"`, `"theme"`, or `"white"`. |
| `Dpi` | `double?` | Fixed capture DPI override from `24.0` to `960.0`, applied to both axes. |
| `IncludeObstacles` | `bool` | Collects visible leaf UI bounds in the same UI dispatcher frame when `true`. |

### `ScreenshotTarget`

Sealed class pairing a selector with an optional caller-assigned identifier for bounds reporting.

| Property | Type | Description |
| --- | --- | --- |
| `Id` | `string?` | Optional identifier echoed in `ScreenshotElementBounds.Id`. |
| `Selector` | `SelectorQuery` | Required element selector resolved atomically during capture. |

### `ScreenshotCropKind`

Enum specifying the crop mode of a `ScreenshotCropSpec`.

| Value | Description |
| --- | --- |
| `Rect` | Crops to an explicit pixel rectangle in captured PNG coordinates. |
| `Targets` | Crops to the union bounding box of one or more wire-compatible selectors. |
| `Annotations` | Crops automatically to the minimal bounding box enclosing all annotations. |

### `ScreenshotCropSpec`

Sealed record representing an immutable post-capture crop specification.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `AnnotationsMode` | `annotations` | Mode identifier string for annotation auto-crop in scenario JSON and MCP requests. |

#### Properties and methods

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `Kind` | Property | `ScreenshotCropKind` | Active crop mode. |
| `Rect` | Property | `ScreenshotRect?` | Explicit pixel rectangle when `Kind` is `Rect`; otherwise `null`. |
| `Targets` | Property | `IReadOnlyList<Selector>?` | Wire-compatible target selectors when `Kind` is `Targets`; otherwise `null`. |
| `PaddingPx` | Property | `int` | Non-negative expansion padding in pixels for `Targets` and `Annotations`. |
| `FromRect` | Static method | `ScreenshotCropSpec` | Creates a `Rect` crop from a `ScreenshotRect` or explicit `x`, `y`, `width`, and `height`. |
| `FromTargets` | Static method | `ScreenshotCropSpec` | Creates a `Targets` crop from a non-empty list of wire-compatible selectors and optional `paddingPx` (default `0`). |
| `FromAnnotations` | Static method | `ScreenshotCropSpec` | Creates an `Annotations` crop with optional `paddingPx` (default `0`). |
| `Equals` | Method | `bool` | Compares crop mode, rectangle, padding, and canonicalized target keys. |

### `ScreenshotDiffResult`

Sealed class returned by `ExpectScreenshotAsync`.

| Property | Type | Description |
| --- | --- | --- |
| `Matched` | `bool` | Required. `true` if the capture matched within thresholds or updated the baseline. |
| `Width` | `int` | Required. Width of the captured screenshot in pixels. |
| `Height` | `int` | Required. Height of the captured screenshot in pixels. |
| `DiffPixelCount` | `int` | Required. Count of unmasked pixels exceeding `ChannelTolerance`. |
| `TotalPixelCount` | `int` | Required. Total pixels (`Width * Height`). |
| `DiffPixelRatio` | `double` | Required. Ratio of mismatched pixels to total pixels (`0.0` to `1.0`). |
| `BaselinePath` | `string` | Required. Resolved full path to the baseline PNG file. |
| `ActualPath` | `string?` | Full path to the written `.actual.png` artifact on mismatch, or `null` on match. |
| `DiffPath` | `string?` | Full path to the written `.diff.png` artifact on same-dimension mismatch, or `null` otherwise. |
| `BaselineUpdated` | `bool` | Required. `true` if the baseline was created or overwritten instead of compared. |

### `ScreenshotExpectOptions`

Sealed class configuring pixel comparison thresholds and baseline updates.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `UpdateSnapshotsEnvironmentVariable` | `GRAFT_UPDATE_SNAPSHOTS` | Environment variable that enables baseline creation or overwrite when set to `1` or `true` (case-insensitive). |

#### Properties

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ChannelTolerance` | `int` | `0` | Maximum allowed per-channel absolute difference (`0` to `255`). |
| `MaxDiffPixelRatio` | `double` | `0.0` | Maximum allowed ratio of mismatched pixels to total pixels (`0.0` to `1.0`). |
| `MaxDiffPixels` | `int?` | `null` | Optional maximum allowed count of mismatched pixels (`>= 0`). |
| `MaskRegions` | `IReadOnlyList<ScreenshotMaskRegion>?` | `null` | Pixel-space rectangles excluded from comparison and neutralized in diff output. |
| `UpdateBaseline` | `bool` | `false` | Creates or overwrites the baseline PNG instead of comparing when `true`. |
| `DiffOutputDirectory` | `string?` | `null` | Output directory for `.actual.png` and `.diff.png`. Defaults to the baseline directory when `null`. |
| `CaptureOptions` | `ScreenshotCaptureOptions?` | `null` | Optional capture options forwarded to screenshot capture. |

### `ScreenshotMaskRegion`

Readonly record struct defining an axis-aligned rectangle excluded from pixel diffing.

| Property | Type | Description |
| --- | --- | --- |
| `X` | `int` | Zero-based left coordinate in PNG pixels (non-negative). |
| `Y` | `int` | Zero-based top coordinate in PNG pixels (non-negative). |
| `Width` | `int` | Width in PNG pixels (positive). |
| `Height` | `int` | Height in PNG pixels (positive). |

### `ScreenshotRect`

Readonly record struct defining an axis-aligned rectangle in PNG pixel coordinates with origin `(0, 0)` at top-left.

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `X` | Property | `int` | Zero-based left coordinate in PNG pixels. JSON name `"x"`. |
| `Y` | Property | `int` | Zero-based top coordinate in PNG pixels. JSON name `"y"`. |
| `Width` | Property | `int` | Width in PNG pixels. JSON name `"width"`. |
| `Height` | Property | `int` | Height in PNG pixels. JSON name `"height"`. |
| `IsValid` | Property | `bool` | `true` when `X >= 0`, `Y >= 0`, `Width > 0`, and `Height > 0`. |
| `IsWithin` | Method | `bool` | Returns `true` when valid and completely inside `imageWidth` by `imageHeight`. |

## Diagnostics and timeline

Diagnostics types live in `Graft.Core.Diagnostics`. Timeline configuration types live in `Graft.Core`.

### `FailureReport`

Sealed class assembled by `Graft.Core` when an element query or session operation fails.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Step` | `string` | `"step"` | Required. Failed step id from `FailureSteps`. |
| `StepPath` | `IReadOnlyList<string>?` | `"stepPath"` | Active step breadcrumb from outermost to innermost. |
| `StepDescription` | `string?` | `"stepDescription"` | Description of the innermost active step, omitted when `null`. |
| `Expected` | `string?` | `"expected"` | Expected value description when applicable. |
| `Actual` | `string?` | `"actual"` | Actual value description when applicable. |
| `TimedOut` | `bool` | `"timedOut"` | `true` when failure was caused by a timeout. |
| `Selector` | `FailureReportSelector` | `"selector"` | Required. Snapshot of the target selector (empty for session-level failures). |
| `RecentOperations` | `IReadOnlyList<OperationLogEntry>?` | `"recentOperations"` | Recent operations leading up to failure, oldest first. |
| `Tree` | `TreeNode?` | `"tree"` | Visual tree root captured around failure, when available. |
| `ScreenshotPath` | `string?` | `"screenshotPath"` | Path to `%TEMP%\graft-fail-<guid>.png` captured on failure. Graft does not delete this file. |
| `HealingCandidates` | `IReadOnlyList<HealingCandidate>?` | `"healingCandidates"` | Ranked alternate selectors suggested on resolution failure. |
| `TreeDiff` | `TreeDiff?` | `"treeDiff"` | Diff against the last successful tree when a baseline exists. |
| `AppDiagnostics` | `IReadOnlyList<AppDiagnosticEntry>?` | `"appDiagnostics"` | Runtime diagnostics captured before the failure. |
| `Failures` | `IReadOnlyList<FailureReport>?` | `"failures"` | Individual reports collected inside a `SoftAssertScope` aggregate report. |

### `FailureReportJson`

Static class with JSON serialization helpers for `FailureReport`.

| Member | Kind | Description |
| --- | --- | --- |
| `Options` | Static readonly field (`JsonSerializerOptions`) | Read-only serializer options that omit `null` values and use explicit property names. |
| `Serialize` | Method | Serializes a `FailureReport` to UTF-8 JSON text. |
| `Deserialize` | Method | Deserializes UTF-8 JSON text to `FailureReport`. Throws `JsonException` on invalid JSON or missing required fields. |

### `FailureReportSelector`

Sealed class storing a serializable selector snapshot inside a `FailureReport`.

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `AutomationId` | Property | `string?` | Automation id criterion. JSON name `"automationId"`. |
| `Name` | Property | `string?` | Name criterion. JSON name `"name"`. |
| `ControlType` | Property | `string?` | Control type criterion. JSON name `"controlType"`. |
| `NearAutomationId` | Property | `string?` | Near-path ancestor automation id criterion. JSON name `"nearAutomationId"`. |
| `Nth` | Property | `int?` | Zero-based index among qualifying matches. JSON name `"nth"`. |
| `Has` | Property | `FailureReportSelector?` | Nested descendant filter selector. JSON name `"has"`. |
| `HasText` | Property | `string?` | Nested display-text substring filter. JSON name `"hasText"`. |
| `Child` | Property | `FailureReportSelector?` | Direct child selector. JSON name `"child"`. |
| `Descendant` | Property | `FailureReportSelector?` | Strict descendant selector. JSON name `"descendant"`. |
| `RelativeSteps` | Property | `IReadOnlyList<FailureReportRelativeStep>?` | Relative traversal steps appended to this selector. JSON name `"relativeSteps"`. |
| `FromSelector` | Static method | `FailureReportSelector` | Copies criteria from a live `Selector`. |
| `ToSelector` | Method | `Selector` | Reconstructs a live `Selector` with the same criteria. |

### `FailureReportRelativeStep`

Sealed class representing one relative step in a `FailureReportSelector`.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Kind` | `string` | `"kind"` | Required. One of `"child"`, `"descendant"`, `"sibling"`, `"filter"`, `"nth"`, or `"last"`. |
| `Selector` | `FailureReportSelector?` | `"selector"` | Selector criteria for `child`, `descendant`, `sibling`, or `filter` steps. |
| `Text` | `string?` | `"text"` | Display-text substring for `filter` steps. |
| `Index` | `int?` | `"index"` | Zero-based index for `nth` steps. |

### `FailureSteps`

Static class defining all stable `FailureReport.Step` string constants.

| Constant | Value | Constant | Value |
| --- | --- | --- | --- |
| `ActivateWindow` | `activateWindow` | `GetLastMessageBox` | `getLastMessageBox` |
| `AddRow` | `addRow` | `GetTree` | `getTree` |
| `AdvanceTime` | `advanceTime` | `Handshake` | `handshake` |
| `ArmMessageBox` | `armMessageBox` | `Highlight` | `highlight` |
| `ArmOpenFile` | `armOpenFile` | `Hover` | `hover` |
| `ArmOpenFileCancel` | `armOpenFileCancel` | `Invoke` | `invoke` |
| `ArmOpenFolder` | `armOpenFolder` | `InvokeOpeningWindow` | `invokeOpeningWindow` |
| `ArmOpenFolderCancel` | `armOpenFolderCancel` | `ListWindows` | `listWindows` |
| `ArmSaveFile` | `armSaveFile` | `MoveHuman` | `moveHuman` |
| `ArmSaveFileCancel` | `armSaveFileCancel` | `MoveWindow` | `moveWindow` |
| `ClearDiagnostics` | `clearDiagnostics` | `Paste` | `paste` |
| `ClearHighlight` | `clearHighlight` | `PressKeys` | `pressKeys` |
| `ClickAt` | `clickAt` | `ResetClock` | `resetClock` |
| `ClickColumnHeader` | `clickColumnHeader` | `ResizeWindow` | `resizeWindow` |
| `ClickHuman` | `clickHuman` | `RightClick` | `rightClick` |
| `Collapse` | `collapse` | `Screenshot` | `screenshot` |
| `DeleteSelectedRows` | `deleteSelectedRows` | `ScrollIntoView` | `scrollIntoView` |
| `DoubleClick` | `doubleClick` | `Select` | `select` |
| `DoubleClickHuman` | `doubleClickHuman` | `SelectCell` | `selectCell` |
| `Drag` | `drag` | `SelectMany` | `selectMany` |
| `DragHuman` | `dragHuman` | `SelectMenu` | `selectMenu` |
| `DropFiles` | `dropFiles` | `SelectRow` | `selectRow` |
| `Expand` | `expand` | `SelectTree` | `selectTree` |
| `ExpectCellText` | `expectCellText` | `SendKeys` | `sendKeys` |
| `ExpectChecked` | `expectChecked` | `SetCellValue` | `setCellValue` |
| `ExpectCount` | `expectCount` | `SetFixedTime` | `setFixedTime` |
| `ExpectDialogConsumed` | `expectDialogConsumed` | `SetValue` | `setValue` |
| `ExpectEnabled` | `expectEnabled` | `SetWindowState` | `setWindowState` |
| `ExpectExpanded` | `expectExpanded` | `Shutdown` | `shutdown` |
| `ExpectFocused` | `expectFocused` | `SoftAssert` | `softAssert` |
| `ExpectGone` | `expectGone` | `SwitchWindow` | `switchWindow` |
| `ExpectName` | `expectName` | `Toggle` | `toggle` |
| `ExpectNameContains` | `expectNameContains` | `TypeHuman` | `typeHuman` |
| `ExpectNameMatches` | `expectNameMatches` | `Wait` | `wait` |
| `ExpectNoBindingErrors` | `expectNoBindingErrors` | `WaitFor` | `waitFor` |
| `ExpectNoUnhandledExceptions` | `expectNoUnhandledExceptions` | `WaitForStable` | `waitForStable` |
| `ExpectScreenshot` | `expectScreenshot` | `WaitForTransient` | `waitForTransient` |
| `ExpectSelected` | `expectSelected` | `WaitForWindow` | `waitForWindow` |
| `ExpectToolTip` | `expectToolTip` | `WaitForWindowClosed` | `waitForWindowClosed` |
| `ExpectValue` | `expectValue` | `Wheel` | `wheel` |
| `ExpectVisible` | `expectVisible` | `WheelHuman` | `wheelHuman` |
| `GetCellText` | `"getCellText"` | | |
| `GetDiagnostics` | `"getDiagnostics"` | | |
| `GetDialogArms` | `"getDialogArms"` | | |

### `HealingCandidate`

Sealed class representing one alternate selector proposed when resolution fails.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Score` | `int` | `"score"` | Required. Score achieved against the visual tree. |
| `Selector` | `FailureReportSelector` | `"selector"` | Required. Alternate selector criteria. |
| `Reason` | `string` | `"reason"` | Required. Reason label such as `"relaxed"` or `"stableIdentity"`. |

### `OperationLog`

Sealed class implementing a thread-safe ring buffer of recent controller operations.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `DefaultCapacity` | `32` | Default number of retained entries. |
| `RedactedValue` | `[redacted]` | Placeholder written to logs, timelines, failure reports, and MCP payloads when input is redacted. |

#### Methods

| Method | Description |
| --- | --- |
| `Record` | Appends an entry with `action` (from `FailureSteps`) and optional `detail`, dropping the oldest entry when full. |
| `Snapshot` | Returns a copied array of recorded `OperationLogEntry` items, oldest first. |

### `OperationLogEntry`

Sealed class representing one entry in `OperationLog`.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `At` | `DateTimeOffset` | `"at"` | UTC timestamp when the entry was recorded. |
| `Action` | `string` | `"action"` | Required. Action id from `FailureSteps`. |
| `Detail` | `string?` | `"detail"` | Optional short detail string. |

### `TreeDiff`

Sealed class representing differences between the last successful visual tree and the failure-time visual tree. Unique `automationId` values identify nodes; otherwise a path from the root is used. `runtimeId` is ignored.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Added` | `IReadOnlyList<TreeDiffEntry>` | `"added"` | Required. Nodes present only in the failure tree. |
| `Removed` | `IReadOnlyList<TreeDiffEntry>` | `"removed"` | Required. Nodes present only in the baseline tree. |
| `Changed` | `IReadOnlyList<TreeDiffChange>` | `"changed"` | Required. Nodes present in both trees whose attributes changed. |

### `TreeDiffEntry`

Sealed class representing one added or removed node.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Path` | `string` | `"path"` | Required. Stable path or unique automation id. |
| `Node` | `TreeDiffNode` | `"node"` | Required. Flat snapshot without children. |

### `TreeDiffChange`

Sealed class describing changed fields on a matched node.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `Path` | `string` | `"path"` | Required. Stable path or unique automation id. |
| `Fields` | `IReadOnlyList<string>` | `"fields"` | Required. Names of differing fields in fixed order (`controlType`, `name`, `automationId`, `bounds`, `enabled`, `visible`, `focused`, `selected`, `expanded`, `checked`, `value`, `toolTip`). |
| `Before` | `TreeDiffNode` | `"before"` | Required. Baseline node snapshot. |
| `After` | `TreeDiffNode` | `"after"` | Required. Failure-time node snapshot. |

### `TreeDiffNode`

Sealed class storing a flat element snapshot without children.

| Property | Type | JSON name | Description |
| --- | --- | --- | --- |
| `ControlType` | `string` | `"controlType"` | Required. Control type label. |
| `Name` | `string` | `"name"` | Required. Display name. |
| `AutomationId` | `string` | `"automationId"` | Required. Automation id, or empty string. |
| `Bounds` | `ElementBounds` | `"bounds"` | Required. Bounds in window-client logical DIPs. |
| `Enabled` | `bool` | `"enabled"` | `true` when enabled. |
| `Visible` | `bool` | `"visible"` | `true` when visible. |
| `Focused` | `bool` | `"focused"` | `true` when focused. |
| `Selected` | `bool?` | `"selected"` | Optional selection state, omitted when `null`. |
| `Expanded` | `bool?` | `"expanded"` | Optional expand state, omitted when `null`. |
| `Checked` | `bool?` | `"checked"` | Optional checked state, omitted when `null`. |
| `Value` | `string?` | `"value"` | Optional string value, omitted when `null`. |
| `ToolTip` | `string?` | `"toolTip"` | Optional open ToolTip text, omitted when `null`. |

### `TreeDiffer`

Static class that compares two `TreeNode` trees with a bounds tolerance of `0.01` DIPs.

| Method | Description |
| --- | --- |
| `Diff` | Compares `before` and `after` `TreeNode` roots and returns a `TreeDiff`. |

### `TimelineOptions`

Sealed class in `Graft.Core` enabling opt-in timeline recording (`frames/`, `timeline.json`, and `index.html`) on a `GraftSession`.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `DefaultFrameDelayMilliseconds` | `800` | Default per-frame dwell in milliseconds for the HTML viewer. |
| `DefaultMaxFrames` | `500` | Default maximum number of captured frames per session. |

#### Properties

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `OutputDirectory` | `string` | Required | Target directory for `frames/`, `timeline.json`, and `index.html`. |
| `Retention` | `TimelineRetention` | `Always` | Controls whether artifacts are kept always or only after a Graft failure. |
| `FrameDelayMilliseconds` | `int` | `800` | Default frame delay in milliseconds in the HTML viewer. |
| `MaxFrames` | `int` | `500` | Maximum frames captured. Non-positive values fall back to `DefaultMaxFrames`. |
| `AutoHighlight` | `bool` | `false` | Automatically highlights action targets during timeline capture when `true`. |
| `HighlightDurationMs` | `int` | `600` | Highlight duration in milliseconds when `AutoHighlight` is `true` (must be non-negative). |

### `TimelineRetention`

Enum in `Graft.Core` specifying when timeline artifacts are kept.

| Value | Integer | Description |
| --- | --- | --- |
| `Always` | `0` | Keeps PNG frames and HTML viewer after session end (default). |
| `OnFailure` | `1` | Keeps artifacts only when a Graft failure occurred; discards on clean dispose. |

## Options and supporting types

These types live in `Graft.Core`.

### `LaunchOptions`

Sealed class configuring `Application.LaunchAsync`.

#### Constants

| Constant | Value | Description |
| --- | --- | --- |
| `DefaultConfiguration` | `GraftTest` | MSBuild configuration used when `Configuration` is omitted or whitespace. |

#### Properties and methods

| Member | Kind | Type | Default | Description |
| --- | --- | --- | --- | --- |
| `DefaultTimeout` | Static property | `TimeSpan` | 30 s | Default launch and handshake timeout. |
| `DefaultShutdownTimeout` | Static property | `TimeSpan` | 5 s | Default graceful shutdown wait before forced termination. |
| `AppPath` | Property | `string` | Required | Path to an executable or `.csproj` file. |
| `PipeName` | Property | `string?` | `null` | Named pipe name. Generates a unique `"graft-<guid>"` name when `null`. |
| `Token` | Property | `string?` | `null` | Connect token secret. Generates a 128-bit random hex string when `null`. |
| `Timeout` | Property | `TimeSpan` | `DefaultTimeout` | Overall process start, connect, and handshake budget. |
| `GracefulShutdown` | Property | `bool` | `true` | Requests graceful shutdown on `DisposeAsync` before terminating. |
| `ShutdownTimeout` | Property | `TimeSpan` | `DefaultShutdownTimeout` | Maximum wait for graceful exit. `TimeSpan.Zero` terminates immediately. |
| `Configuration` | Property | `string` | `DefaultConfiguration` | MSBuild configuration used when launching a `.csproj`. |
| `WorkingDirectory` | Property | `string?` | `null` | Optional working directory for the child process. |
| `Arguments` | Property | `IReadOnlyList<string>?` | `null` | Optional command-line arguments passed via `ProcessStartInfo.ArgumentList`. |
| `NoBuild` | Property | `bool` | `false` | Passes `--no-build` to `dotnet run` when launching a `.csproj`. |
| `InitialWindowWidth` | Property | `int?` | `null` | Optional initial window width in DIPs. Must be paired with `InitialWindowHeight`. |
| `InitialWindowHeight` | Property | `int?` | `null` | Optional initial window height in DIPs. Must be paired with `InitialWindowWidth`. |
| `InitialWindowX` | Property | `int?` | `null` | Optional initial window left coordinate in DIPs. Must be paired with `InitialWindowY`. |
| `InitialWindowY` | Property | `int?` | `null` | Optional initial window top coordinate in DIPs. Must be paired with `InitialWindowX`. |
| `Timeline` | Property | `TimelineOptions?` | `null` | Optional session timeline recording configuration. |
| `Environment` | Property | `IReadOnlyDictionary<string, string>?` | `null` | Extra environment variables merged into the child process. Reserved Graft variables cannot be overridden. |
| `NormalizeConfiguration` | Static method | `string` | N/A | Returns `configuration` when non-whitespace, or `DefaultConfiguration` otherwise. |

### `WaitOptions`

Sealed class configuring timeouts, poll intervals, and stability checks.

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `DefaultActionTimeout` | `TimeSpan` (static) | 5 s | Default pre-action wait timeout. |
| `DefaultExpectTimeout` | `TimeSpan` (static) | 10 s | Default expectation polling timeout. |
| `DefaultPollInterval` | `TimeSpan` (static) | 100 ms | Default delay between `getTree` polls. |
| `ActionTimeout` | `TimeSpan` | `DefaultActionTimeout` | Timeout before actions such as `InvokeAsync`. |
| `ExpectTimeout` | `TimeSpan` | `DefaultExpectTimeout` | Timeout for expectation and assertion polling. |
| `PollInterval` | `TimeSpan` | `DefaultPollInterval` | Delay between `getTree` polls. |
| `RequireStable` | `bool` | `false` | Waits for element bounds to stabilize before pointer and invoke actions. |
| `RequireUnoccluded` | `bool` | `false` | Checks hit-test occlusion before pointer and invoke actions. |
| `StableFrames` | `int` | `3` | Required consecutive stationary samples when stability checking is enabled. |
| `StabilitySampleInterval` | `TimeSpan` | 16 ms | Interval between stability samples. |
| `StabilityTolerance` | `double` | `0.01` | Maximum allowed bounds delta in DIPs between two stationary samples. |

### `TransientWaitOptions`

Sealed class configuring `ElementQuery.WaitForTransientAsync`.

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `Appear` | `WaitOptions?` | `null` | Wait options for the appearance phase. Uses session `WaitOptions` when `null`. |
| `Disappear` | `WaitOptions?` | `null` | Wait options for the disappearance phase. Uses session `WaitOptions` when `null`. |
| `ExpectDisappear` | `bool` | `true` | Waits for the matched element to disappear after appearing when `true`. |
| `Predicate` | `Func<TreeNode, bool>?` | `null` | Optional filter predicate applied during both appearance and disappearance polling. |

### `DragOptions`

Sealed record configuring button, modifier keys, and coordinate origin for `drag` and `dragHuman`.

| Member | Kind | Type | Default | Description |
| --- | --- | --- | --- | --- |
| `Default` | Static property | `DragOptions` | Left button, center origin | Default drag options with no modifiers or offsets. |
| `Button` | Property | `string` | `"left"` | Mouse button. Accepts `"left"`, `"right"`, or `"middle"`. |
| `Modifiers` | Property | `IReadOnlyList<string>?` | `null` | Optional modifier keys held during drag (`Control` or `Ctrl`, `Shift`, `Alt`). |
| `Origin` | Property | `string` | `"center"` | Coordinate origin. Accepts `"center"`, `"topLeft"`, or `"ratio"`. |
| `FromOffsetX` | Property | `double?` | `null` | Optional start horizontal coordinate or DIP offset. |
| `FromOffsetY` | Property | `double?` | `null` | Optional start vertical coordinate or DIP offset. |
| `ToOffsetX` | Property | `double?` | `null` | Optional destination horizontal coordinate or DIP offset. |
| `ToOffsetY` | Property | `double?` | `null` | Optional destination vertical coordinate or DIP offset. |
| `ByCenterOffset` | Static method | `DragOptions` | N/A | Builds validated options using DIP offsets from start and destination centers. |
| `ByTopLeft` | Static method | `DragOptions` | N/A | Builds validated options using non-negative DIP coordinates from top-left. |
| `ByRatio` | Static method | `DragOptions` | N/A | Builds validated options using normalized coordinates from `0.0` to `1.0`. |

### `HumanMouseOptions`

Sealed record configuring eased trajectory parameters for human-paced mouse actions.

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `Default` | `HumanMouseOptions` (static) | Straight ease-in-out | Default trajectory with zero offset. |
| `Steps` | `int?` | `null` | Positive explicit step count, or derived from duration at approximately 60 Hz when `null`. |
| `Easing` | `string` | `"easeInOut"` | Easing curve. Accepts `"easeInOut"` or `"linear"`. |
| `Curvature` | `double` | `0` | Quadratic Bezier curvature offset ratio (`0` for a straight line). |
| `OffsetX` | `double` | `0` | Horizontal DIP offset from the element's clickable point. |
| `OffsetY` | `double` | `0` | Vertical DIP offset from the element's clickable point. |

### `PasteOptions`

Sealed class configuring `ElementQuery.PasteAsync`.

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `RestoreClipboard` | `bool` | `true` | Restores previous clipboard contents after pasting. |
| `Redact` | `bool` | `false` | Masks pasted text in logs, timelines, and failure reports. `PasswordBox` targets are always redacted. |

### `CanvasPadding`

Readonly record struct representing non-negative outer pixel padding applied around a screenshot after cropping.

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `Zero` | Static property | `CanvasPadding` | Instance with all four sides set to `0`. |
| `Top` | Property | `int` | Non-negative top padding in pixels. JSON name `"top"`. |
| `Right` | Property | `int` | Non-negative right padding in pixels. JSON name `"right"`. |
| `Bottom` | Property | `int` | Non-negative bottom padding in pixels. JSON name `"bottom"`. |
| `Left` | Property | `int` | Non-negative left padding in pixels. JSON name `"left"`. |
| `IsZero` | Property | `bool` | `true` when all four sides equal `0`. |
| `Uniform` | Static method | `CanvasPadding` | Creates padding with identical non-negative pixel value `all` on every side. |
| `Deconstruct` | Method | `void` | Outputs `top`, `right`, `bottom`, and `left`. |

### `DataGridRowCondition`

Sealed record matching a `DataGrid` row by column header and display text.

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ColumnKey` | `string` | Required | Column header text used to locate the row. |
| `Value` | `string` | Required | Cell display text to match. Empty string is allowed for `"exact"` and rejected for `"contains"`. |
| `Match` | `string` | `"exact"` | Ordinal match mode. Accepts `"exact"` or `"contains"`. |

## Test utilities

### `GraftAppFixture`

Abstract class in `Graft.TestUtilities` implementing `IAsyncLifetime`. Subclass it in a test assembly, override `CreateLaunchOptions`, and attach it to an xUnit `[CollectionDefinition(Name, DisableParallelization = true)]` implementing `ICollectionFixture<T>`. Use `dotnet test -m:1` when multiple test assemblies use `SendInput`.

| Member | Kind | Visibility | Description |
| --- | --- | --- | --- |
| `Session` | Property (`GraftSession`) | Public | Launched session available after collection start. Throws `InvalidOperationException` before initialization or after launch failure. |
| `InitializeAsync` | Method | Public | Calls `CreateLaunchOptions` and `LaunchAsync` once when no session is active. |
| `ConfigureReset` | Method | Public | Registers an opt-in callback (`Func<GraftSession, CancellationToken, Task>?`) run by `ResetAsync`. Pass `null` to clear it. |
| `ResetAsync` | Method | Public | Runs the registered reset handler if set, then calls `OnResetAsync`. Throws `InvalidOperationException` if no session is active. |
| `DisposeAsync` | Method | Public | Disposes the owned `GraftSession` and clears the reference. |
| `CreateLaunchOptions` | Method | Protected abstract | Returns the `LaunchOptions` passed to `Application.LaunchAsync`. |
| `OnResetAsync` | Method | Protected virtual | Hook executed during `ResetAsync` after the configured callback. Returns a completed task by default. |
| `LaunchAsync` | Method | Protected virtual | Calls `Application.LaunchAsync`. Override in unit tests to avoid launching a process. |
