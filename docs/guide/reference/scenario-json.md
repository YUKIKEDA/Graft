# Scenario JSON reference

Graft scenarios are versioned JSON documents (`v: 1`) parsed by `ScenarioJson` and executed by `ScenarioRunner`. The JSON Schema lives at [docs/scenario.schema.json](https://github.com/YUKIKEDA/Graft/blob/main/docs/scenario.schema.json).

`ScenarioJson.Parse` accepts JSON comments and trailing commas. Unknown properties at the root, in `waitOptions`, or in any step object throw `GraftException` with code `action.failed`.

## Example document

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Submit input",
  "description": "Launches the app under test, enters text, and verifies the result label.",
  "waitOptions": {
    "actionTimeoutMs": 5000,
    "expectTimeoutMs": 5000,
    "pollIntervalMs": 50
  },
  "steps": [
    {
      "action": "launch",
      "appPath": "path/to/MyApp.csproj",
      "noBuild": true
    },
    {
      "action": "setValue",
      "automationId": "InputBox",
      "value": "hello"
    },
    {
      "action": "invoke",
      "target": {
        "automationId": "SubmitButton",
        "controlType": "Button"
      }
    },
    {
      "action": "expectName",
      "automationId": "ResultLabel",
      "name": "hello"
    }
  ]
}
```

## Document structure

The root JSON object requires `v` and `steps` and rejects any property outside the table below.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `v` | integer | Yes | Document schema version. Must be `1`. |
| `name` | string | No | Non-empty scenario name. |
| `description` | string | No | Non-empty scenario description containing at least one non-whitespace character. |
| `waitOptions` | object | No | Default wait and polling budgets for the scenario. |
| `steps` | array | Yes | Non-empty ordered list of step objects. |

Every step object requires a string `action` and accepts an optional `description` string containing at least one non-whitespace character. Actions that compile to `TimedScenarioOperation` also accept an optional positive integer `timeoutMs` (maximum `2147483647`).

### Wait options

The root `waitOptions` object accepts three optional positive integers (maximum `2147483647`). Setting `ScenarioRunOptions.WaitOptions` at runtime replaces the document `waitOptions` object as a whole. Per-step `timeoutMs` takes precedence over both.

| Property | Type | Description |
| --- | --- | --- |
| `actionTimeoutMs` | integer | Default timeout for actions in milliseconds. |
| `expectTimeoutMs` | integer | Default timeout for expectation checks in milliseconds. |
| `pollIntervalMs` | integer | Default polling interval in milliseconds. |

## Selector forms

Scenario steps and screenshot options use five selector and geometry object shapes defined in `docs/scenario.schema.json`.

### `automationId`

A shorthand non-empty string property on an element step. On element-targeted steps, specify either `automationId` or `target`, never both.

### `target`

An element selector object. Specify at least one of `automationId`, `name`, `controlType`, or `nearAutomationId`. Do not specify both `child` and `descendant` on the same object.

| Property | Type | Constraints | Description |
| --- | --- | --- | --- |
| `automationId` | string | `minLength: 1` | Exact automation id match. |
| `name` | string | `minLength: 1` | Exact element name match. |
| `controlType` | string | `minLength: 1` | Control type name match. |
| `nearAutomationId` | string | `minLength: 1` | Ancestor automation id hint. |
| `nth` | integer | `>= 0` | Zero-based match index. |
| `has` | `target` | Nested object | Matches elements that contain a matching nested element. |
| `hasText` | string | Non-whitespace | Matches elements containing the specified text. |
| `child` | `target` | Mutually exclusive with `descendant` | Matches a direct child. |
| `descendant` | `target` | Mutually exclusive with `child` | Matches a descendant. |

### `wireTarget`

A flat, wire-compatible selector used in screenshot `annotations`, `avoid`, and `crop.targets`. It accepts `automationId`, `name`, `controlType`, `nearAutomationId`, and `nth` with the same constraints as `target`, and omits `has`, `hasText`, `child`, and `descendant`. At least one of the four string properties is required.

### `rowWhere`

A DataGrid row matcher used by `getCellText`, `setCellValue`, `selectCell`, and `expectCellText` as an alternative to numeric `row`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `columnKey` | string | Yes | Non-empty column header string containing at least one non-whitespace character. |
| `value` | string | Yes | Cell display text to match. |
| `match` | string | No | Ordinal match mode. Either `exact` (default) or `contains`. |

### `pixelRect`

An explicit pixel-space rectangle in captured PNG coordinates with origin `(0, 0)` at the top-left corner. Used by screenshot `avoid`, `crop`, and annotation `rect`, `fromRect`, and `toRect`.

| Property | Type | Required | Constraints |
| --- | --- | --- | --- |
| `x` | integer | Yes | `>= 0` |
| `y` | integer | Yes | `>= 0` |
| `width` | integer | Yes | `>= 1` |
| `height` | integer | Yes | `>= 1` |

## `launch.environment` rules

The `launch` step accepts an optional `environment` JSON object mapping variable names to string values. `ScenarioRunOptions.Environment` merges over `launch.environment` with case-insensitive precedence, so an override entry replaces the earlier key casing and value.

Both layers enforce these validation rules:

- Every key must be non-empty and contain at least one non-whitespace character.
- Every value must be a non-null JSON string.
- Duplicate keys are rejected under case-insensitive comparison (`StringComparer.OrdinalIgnoreCase`).
- Reserved Graft variables are rejected case-insensitively. The reserved names are `GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, and `GRAFT_CONNECT_TOKEN`.
- Environment variable values are never emitted in logs, failure reports, or exception messages.

## Structured run result JSON

`ScenarioRunner.RunWithResultAsync` returns a `ScenarioRunResult` serialized by `ScenarioRunResultJson`. The serializer uses camelCase property names, omits `null` properties, outputs compact JSON without BOM in UTF-8, uses case-sensitive deserialization, and sets `MaxDepth` to `256`.

Root `ScenarioRunResult` JSON properties:

| JSON property | Type | Description |
| --- | --- | --- |
| `v` | integer | Schema version. Must be `1`. |
| `name` | string | Optional scenario name. |
| `description` | string | Optional scenario description. |
| `status` | string | Execution status. Either `passed` or `failed`. |
| `startedAt` | string | ISO-8601 UTC timestamp when execution started. |
| `finishedAt` | string | ISO-8601 UTC timestamp when execution finished. |
| `durationMs` | number | Total elapsed duration in milliseconds. |
| `totalSteps` | integer | Count of executed leaf (non-`group`) operations. |
| `passedSteps` | integer | Count of leaf operations that passed. |
| `failedSteps` | integer | Count of leaf operations that failed. |
| `steps` | array | Top-level `ScenarioStepResult` entries. |
| `error` | object | Present when `status` is `failed`. Contains `code`, `message`, and optional `report`. |

Each `ScenarioStepResult` object contains `action`, `status`, `durationMs`, and optional `name`, `description`, `groupPath` (outermost to innermost enclosing group names), `steps` (nested results for a `group`), `artifacts`, and `error`.

Each `ScenarioStepArtifacts` object contains optional `screenshotPath`, `sidecarPath`, `baselinePath`, `actualPath`, and `diffPath` strings.

Each `ScenarioRunError` object contains `code`, `message`, and optional `report` (a serialized failure report).

When a scenario step sets `redact` to `true` (`setValue`, `sendKeys`, `typeHuman`, `paste`, or `setCellValue`), the recorded secret values are scrubbed from the result messages and attached failure reports longest-first before serialization.

## Actions

`ScenarioActions` defines 75 action string values. Every action except `launch` and `group` aliases a constant in `FailureSteps`.

### Session and grouping

| Action string | Constant | Description |
| --- | --- | --- |
| `launch` | `Launch` | Launch the app under test. |
| `group` | `Group` | Group nested scenario steps under a named logical step label. |

### Pointer, drag, and scroll

| Action string | Constant | Description |
| --- | --- | --- |
| `invoke` | `Invoke` | Invoke (click) an element. |
| `rightClick` | `RightClick` | Right-click an element. |
| `doubleClick` | `DoubleClick` | Double-click an element. |
| `hover` | `Hover` | Move the cursor over an element. |
| `drag` | `Drag` | Drag from one element to another or within the same element. |
| `clickAt` | `ClickAt` | Left-click at the element clickable point plus DIP offsets. |
| `wheel` | `Wheel` | Scroll the mouse wheel over an element. |
| `dropFiles` | `DropFiles` | Simulate dropping files onto a WPF `AllowDrop` target. |
| `scrollIntoView` | `ScrollIntoView` | Scroll an element or list item into view. |

### Human-paced mouse and overlay

| Action string | Constant | Description |
| --- | --- | --- |
| `moveHuman` | `MoveHuman` | Move the cursor to an element along an eased trajectory. |
| `clickHuman` | `ClickHuman` | Move the cursor to an element along an eased trajectory and click. |
| `doubleClickHuman` | `DoubleClickHuman` | Move the cursor to an element along an eased trajectory and double-click. |
| `dragHuman` | `DragHuman` | Drag from one element to another along an eased trajectory. |
| `wheelHuman` | `WheelHuman` | Scroll the mouse wheel over an element in paced steps. |
| `highlight` | `Highlight` | Render a non-hit-testable highlight overlay around an element. |
| `clearHighlight` | `ClearHighlight` | Remove all active highlight overlays. |

### Input, value, and selection

| Action string | Constant | Description |
| --- | --- | --- |
| `setValue` | `SetValue` | Replace an element value. |
| `toggle` | `Toggle` | Toggle an element such as a CheckBox. |
| `sendKeys` | `SendKeys` | Type literal text into an element. |
| `typeHuman` | `TypeHuman` | Type literal text one Unicode scalar at a time with a delay between scalars. |
| `pressKeys` | `PressKeys` | Press one keyboard chord on an element. |
| `paste` | `Paste` | Paste text into an element via the clipboard without `SendInput`. |
| `select` | `Select` | Select a list or combo item by index or key. |
| `selectMany` | `SelectMany` | Replace ListBox multi-selection by indexes. |
| `selectMenu` | `SelectMenu` | Select a menu path using slash-separated automation ids. |
| `selectTree` | `SelectTree` | Select a tree path using slash-separated automation ids. |
| `expand` | `Expand` | Expand an element. |
| `collapse` | `Collapse` | Collapse an element. |

### Screenshots

| Action string | Constant | Description |
| --- | --- | --- |
| `screenshot` | `Screenshot` | Capture a window or element screenshot (PNG, SVG, or baked PNG) to a path. |
| `expectScreenshot` | `ExpectScreenshot` | Capture a window or element screenshot and compare it against a baseline PNG. |

### Waits and expectations

| Action string | Constant | Description |
| --- | --- | --- |
| `waitFor` | `WaitFor` | Wait until an element is present. |
| `waitForTransient` | `WaitForTransient` | Wait for a transient element to appear and optionally disappear. |
| `waitForStable` | `WaitForStable` | Wait until element bounds stabilize and optionally check hit-test occlusion. |
| `expectName` | `ExpectName` | Expect an element tree name. |
| `expectNameContains` | `ExpectNameContains` | Expect an element name to contain a substring. |
| `expectNameMatches` | `ExpectNameMatches` | Expect an element name to match a regular expression. |
| `expectValue` | `ExpectValue` | Expect an element tree value. |
| `expectSelected` | `ExpectSelected` | Expect an element selected state. |
| `expectExpanded` | `ExpectExpanded` | Expect an element expanded state. |
| `expectChecked` | `ExpectChecked` | Expect an element checked state. |
| `expectEnabled` | `ExpectEnabled` | Expect an element enabled state. |
| `expectVisible` | `ExpectVisible` | Expect an element visible state. |
| `expectFocused` | `ExpectFocused` | Expect an element focused state. |
| `expectToolTip` | `ExpectToolTip` | Expect an element open ToolTip text. |
| `expectGone` | `ExpectGone` | Wait until an element is gone or not visible. |
| `expectCount` | `ExpectCount` | Expect the count of elements matching a selector. |
| `expectNoBindingErrors` | `ExpectNoBindingErrors` | Assert that no WPF data-binding errors have been captured. |

### DataGrid

| Action string | Constant | Description |
| --- | --- | --- |
| `getCellText` | `GetCellText` | Read DataGrid cell display text. |
| `setCellValue` | `SetCellValue` | Set a DataGrid cell value. |
| `selectCell` | `SelectCell` | Select a DataGrid cell. |
| `selectRow` | `SelectRow` | Select a DataGrid row by column key and cell value. |
| `clickColumnHeader` | `ClickColumnHeader` | Click a DataGrid column header. |
| `addRow` | `AddRow` | Add a DataGrid row. |
| `deleteSelectedRows` | `DeleteSelectedRows` | Delete selected DataGrid rows. |
| `expectCellText` | `ExpectCellText` | Expect DataGrid cell display text. |

### Dialog arms

| Action string | Constant | Description |
| --- | --- | --- |
| `armOpenFile` | `ArmOpenFile` | Arm the next OpenFile dialog seam with one path or multiple paths. |
| `armOpenFileCancel` | `ArmOpenFileCancel` | Arm the next OpenFile dialog seam as cancel. |
| `armSaveFile` | `ArmSaveFile` | Arm the next SaveFile dialog seam with a path. |
| `armSaveFileCancel` | `ArmSaveFileCancel` | Arm the next SaveFile dialog seam as cancel. |
| `armOpenFolder` | `ArmOpenFolder` | Arm the next OpenFolder dialog seam with a path. |
| `armOpenFolderCancel` | `ArmOpenFolderCancel` | Arm the next OpenFolder dialog seam as cancel. |
| `armMessageBox` | `ArmMessageBox` | Arm the next `MessageBox.Show` call with a `MessageBoxResult` name (`None`, `OK`, `Cancel`, `Yes`, or `No`). |

### Windows

| Action string | Constant | Description |
| --- | --- | --- |
| `listWindows` | `ListWindows` | List open windows. |
| `switchWindow` | `SwitchWindow` | Switch the agent target window. |
| `activateWindow` | `ActivateWindow` | Perform best-effort activation on a window without changing the target window. |
| `resizeWindow` | `ResizeWindow` | Resize a window in device-independent pixels. |
| `moveWindow` | `MoveWindow` | Move a window in device-independent pixels. |
| `setWindowState` | `SetWindowState` | Set a window state (`normal`, `minimized`, or `maximized`). |
| `waitForWindow` | `WaitForWindow` | Wait for a window by title, automation id, or both. |
| `waitForWindowClosed` | `WaitForWindowClosed` | Wait for a window to close. |
| `invokeOpeningWindow` | `InvokeOpeningWindow` | Invoke an element that may open a window without blocking modal calls. |

### Deterministic clock

| Action string | Constant | Description |
| --- | --- | --- |
| `setFixedTime` | `SetFixedTime` | Pin the registered `GraftClock` to an ISO-8601 UTC timestamp. |
| `advanceTime` | `AdvanceTime` | Advance the registered `GraftClock` by `deltaMs` milliseconds. |

## `Graft.Core.Scenario` API reference

All exported top-level types in namespace `Graft.Core.Scenario` are listed below with their public methods, properties, and constants.

### Parsing, execution, and results

| Type | Public methods | Public properties | Public constants |
| --- | --- | --- | --- |
| `IScenarioAnnotationWriter` | `WriteAsync` | None | None |
| `ScenarioActions` | None | None | All 75 constants listed in [Actions](#actions) |
| `ScenarioAnnotationTargets` | None | `Empty`, `FromId`, `FromIds`, `TargetId`, `TargetIds`, `ToId`, `ToIds` | None |
| `ScenarioDocument` | None | `Description`, `Name`, `Operations`, `Version`, `WaitOptions` | `CurrentVersion` |
| `ScenarioJson` | `Compile`, `Parse`, `ParseFile` | None | None |
| `ScenarioOperation` | None | `Action`, `Description` | None |
| `ScenarioRunError` | None | `Code`, `Message`, `Report` | None |
| `ScenarioRunOptions` | None | `AnnotationWriter`, `AppPath`, `Environment`, `ResultOutputPath`, `WaitOptions`, `WorkingDirectory` | None |
| `ScenarioRunResult` | `ThrowIfFailed` | `Description`, `DurationMs`, `Error`, `FailedSteps`, `FinishedAt`, `Name`, `PassedSteps`, `StartedAt`, `Status`, `Steps`, `TotalSteps`, `Version` | `CurrentVersion` |
| `ScenarioRunResultJson` | `Deserialize`, `Serialize`, `WriteAsync` | None | None |
| `ScenarioRunStatuses` | None | None | `Failed` (`failed`), `Passed` (`passed`) |
| `ScenarioRunner` | `RunAsync`, `RunWithResultAsync` | None | None |
| `ScenarioScreenshotTargetMap` | `FromLegacyDictionary`, `ToLegacyDictionary` | `Annotations`, `AvoidTargetIds`, `CropTargetIds`, `Empty` | None |
| `ScenarioStepArtifacts` | None | `ActualPath`, `BaselinePath`, `DiffPath`, `ScreenshotPath`, `SidecarPath` | None |
| `ScenarioStepResult` | None | `Action`, `Artifacts`, `Description`, `DurationMs`, `Error`, `GroupPath`, `Name`, `Status`, `Steps` | None |
| `ScenarioWaitOptions` | None | `ActionTimeout`, `ExpectTimeout`, `PollInterval` | None |
| `TimedScenarioOperation` | None | `TimeoutMs` | None |

### Screenshot specification types

| Type | Public methods | Public properties | Public constants |
| --- | --- | --- | --- |
| `ScreenshotAnnotationSpec` | None | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `From`, `FromRect`, `FromTargets`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `Target`, `Targets`, `To`, `ToRect`, `ToTargets`, `Type` | None |
| `ScreenshotAnnotationStyleSpec` | None | `BorderColor`, `CornerRadius`, `FillColor`, `FontSize`, `FontWeight`, `Padding`, `StrokeWidth`, `TextColor` | None |
| `ScreenshotAvoidSpec` | `FromRect`, `FromTarget` | `Rect`, `Target` | None |
| `ScreenshotLayoutModes` | `TryNormalize` | None | `BestEffort` (`bestEffort`), `Strict` (`strict`) |
| `ScreenshotOutputFormat` | `TryNormalize` | None | `BakedPng` (`bakedPng`), `Png` (`png`), `Svg` (`svg`) |
| `ScreenshotPaddingSpec` | `Uniform` | `Bottom`, `Left`, `Right`, `Top` | None |
| `ScreenshotThemeSpec` | None | `AccentColor`, `ArrowFontSize`, `ArrowFontWeight`, `BadgeBorderColor`, `BadgeFillColor`, `BadgeFontSize`, `BadgeFontWeight`, `BadgeRadius`, `BadgeTextColor`, `CalloutBackgroundColor`, `CalloutBorderColor`, `CalloutFontSize`, `CalloutFontWeight`, `CalloutPadding`, `CalloutStyle`, `CalloutTextColor`, `CornerRadius`, `FontFamily`, `HighlightFillColor`, `RedactColor`, `SpotlightColor`, `StrokeWidth` | None |

### Operation types

All operation types below derive from `ScenarioOperation`. Timed operations also inherit `TimeoutMs` from `TimedScenarioOperation`.

| Type | Public properties |
| --- | --- |
| `ActivateWindowOperation` | `WindowId` |
| `AddRowOperation` | `Target` |
| `AdvanceTimeOperation` | `DeltaMs` |
| `ArmMessageBoxOperation` | `Result` |
| `ArmOpenFileCancelOperation` | None |
| `ArmOpenFileOperation` | `Path`, `Paths` |
| `ArmOpenFolderCancelOperation` | None |
| `ArmOpenFolderOperation` | `Path` |
| `ArmSaveFileCancelOperation` | None |
| `ArmSaveFileOperation` | `Path` |
| `ClearHighlightOperation` | None |
| `ClickAtOperation` | `OffsetX`, `OffsetY`, `Target` |
| `ClickColumnHeaderOperation` | `ColumnKey`, `Target` |
| `ClickHumanOperation` | `Button`, `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `PressMs`, `Steps`, `Target` |
| `CollapseOperation` | `Target` |
| `DeleteSelectedRowsOperation` | `Target` |
| `DoubleClickHumanOperation` | `Curvature`, `DurationMs`, `Easing`, `IntervalMs`, `OffsetX`, `OffsetY`, `PressMs`, `Steps`, `Target` |
| `DoubleClickOperation` | `Target` |
| `DragHumanOperation` | `Button`, `Curvature`, `DurationMs`, `Easing`, `FromOffsetX`, `FromOffsetY`, `HoldMs`, `Modifiers`, `MoveDurationMs`, `Origin`, `Steps`, `Target`, `To`, `ToOffsetX`, `ToOffsetY` |
| `DragOperation` | `Button`, `FromOffsetX`, `FromOffsetY`, `Modifiers`, `Origin`, `Target`, `To`, `ToOffsetX`, `ToOffsetY` |
| `DropFilesOperation` | `Paths`, `Target` |
| `ExpandOperation` | `Target` |
| `ExpectCellTextOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target`, `Text` |
| `ExpectCheckedOperation` | `Checked`, `Target` |
| `ExpectCountOperation` | `Count`, `Target` |
| `ExpectEnabledOperation` | `Enabled`, `Target` |
| `ExpectExpandedOperation` | `Expanded`, `Target` |
| `ExpectFocusedOperation` | `Target` |
| `ExpectGoneOperation` | `Target` |
| `ExpectNameContainsOperation` | `Substring`, `Target` |
| `ExpectNameMatchesOperation` | `Pattern`, `Target` |
| `ExpectNameOperation` | `Name`, `Target` |
| `ExpectNoBindingErrorsOperation` | None |
| `ExpectScreenshotOperation` | `Background`, `BaselinePath`, `ChannelTolerance`, `DiffOutputDir`, `Dpi`, `MaskRegions`, `MaxDiffPixelRatio`, `MaxDiffPixels`, `PaddingPx`, `Target`, `UpdateBaseline` |
| `ExpectSelectedOperation` | `Selected`, `Target` |
| `ExpectToolTipOperation` | `Target`, `ToolTip` |
| `ExpectValueOperation` | `Target`, `Value` |
| `ExpectVisibleOperation` | `Target`, `Visible` |
| `GetCellTextOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target` |
| `GroupOperation` | `Name`, `Steps` |
| `HighlightOperation` | `Color`, `DurationMs`, `Label`, `Target` |
| `HoverOperation` | `Target` |
| `InvokeOpeningWindowOperation` | `Target`, `WaitForNewWindow` |
| `InvokeOperation` | `Target` |
| `LaunchOperation` | `AppPath`, `Arguments`, `Configuration`, `Environment`, `GracefulShutdown`, `InitialWindowHeight`, `InitialWindowWidth`, `InitialWindowX`, `InitialWindowY`, `NoBuild`, `ShutdownTimeout`, `Timeout`, `WorkingDirectory` |
| `ListWindowsOperation` | None |
| `MoveHumanOperation` | `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `Steps`, `Target` |
| `MoveWindowOperation` | `Left`, `Top`, `WindowId` |
| `PasteOperation` | `Redact`, `RestoreClipboard`, `Target`, `Text` |
| `PressKeysOperation` | `Keys`, `Target` |
| `ResizeWindowOperation` | `Height`, `Width`, `WindowId` |
| `RightClickOperation` | `Target` |
| `ScreenshotOperation` | `Annotations`, `AutoObstacles`, `Avoid`, `Background`, `CanvasBackground`, `CanvasPadding`, `Crop`, `Dpi`, `Format`, `LayoutMode`, `PaddingPx`, `Path`, `SidecarPath`, `Target`, `Theme` |
| `ScrollIntoViewOperation` | `Index`, `Target` |
| `SelectCellOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target` |
| `SelectManyOperation` | `Indexes`, `Target` |
| `SelectMenuOperation` | `Path`, `Target` |
| `SelectOperation` | `Index`, `Key`, `Target` |
| `SelectRowOperation` | `ColumnKey`, `Match`, `Target`, `Value` |
| `SelectTreeOperation` | `Path`, `Target` |
| `SendKeysOperation` | `Redact`, `Target`, `Text` |
| `SetCellValueOperation` | `Column`, `ColumnKey`, `Redact`, `Row`, `RowWhere`, `Target`, `Value` |
| `SetFixedTimeOperation` | `UtcTime` |
| `SetValueOperation` | `Redact`, `Target`, `Value` |
| `SetWindowStateOperation` | `State`, `WindowId` |
| `SwitchWindowOperation` | `WindowId` |
| `ToggleOperation` | `Target` |
| `TypeHumanOperation` | `DelayMs`, `Redact`, `Target`, `Text` |
| `WaitForOperation` | `Target` |
| `WaitForStableOperation` | `CheckOcclusion`, `FrameIntervalMs`, `StableFrames`, `Target`, `TimeoutMs`, `Tolerance` |
| `WaitForTransientOperation` | `AppearTimeoutMs`, `DisappearTimeoutMs`, `ExpectDisappear`, `ExpectedName`, `ExpectedNameContains`, `Target` |
| `WaitForWindowClosedOperation` | `AutomationId`, `Title` |
| `WaitForWindowOperation` | `AutomationId`, `SwitchTo`, `Title` |
| `WheelHumanOperation` | `Delta`, `IntervalMs`, `MoveDurationMs`, `Steps`, `Target` |
| `WheelOperation` | `Delta`, `Target` |
