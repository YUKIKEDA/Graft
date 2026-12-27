# Protocol and error codes

`Graft.Protocol` defines the shared wire contract between controllers (`Graft.Core`) and in-process agents (`Graft.Instrumentation` and `Graft.Instrumentation.Wpf`). Communication runs over a same-user Windows named pipe using length-prefixed UTF-8 JSON frames.

This page lists every exported type, method, property, and constant in `Graft.Protocol` (`ProtocolVersion.Current` = `1`). See [Packages and MSBuild](packages-and-msbuild.md) for package versions and environment setup.

## Wire framing

Namespace `Graft.Protocol.Framing` provides binary length-prefixed frame I/O and JSON envelope serialization.

### `FrameIO`

Each frame consists of a 4-byte signed little-endian integer length followed by the payload bytes. For `screenshot`, the agent sends the JSON `ResponseMessage` frame followed immediately by a raw PNG binary frame whose length matches `ScreenshotResult.ByteLength`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `LengthPrefixSize` | `const int` | `4` | Byte count of the little-endian length prefix. |
| `DefaultMaxPayloadBytes` | `const int` | `16777216` (`16 * 1024 * 1024`) | Default maximum frame payload size (16 MiB). |
| `WriteAsync` | `static method` | `Task WriteAsync(Stream stream, ReadOnlyMemory<byte> payload, int maxPayloadBytes = DefaultMaxPayloadBytes, CancellationToken cancellationToken = default)` | Writes a length-prefixed frame to `stream`. Throws `ArgumentOutOfRangeException` for negative `maxPayloadBytes` and `InvalidOperationException` if `payload.Length > maxPayloadBytes`. |
| `ReadAsync` | `static method` | `Task<byte[]> ReadAsync(Stream stream, int maxPayloadBytes = DefaultMaxPayloadBytes, CancellationToken cancellationToken = default)` | Reads one length-prefixed frame from `stream` and returns its payload bytes (empty array when length is `0`). Throws `InvalidOperationException` for negative or oversized lengths and `EndOfStreamException` on truncated streams. |

### `JsonMessageCodec`

`JsonMessageCodec` uses a read-only `JsonSerializerOptions` instance stored in `Options` with `PropertyNamingPolicy = null`, `DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`, `WriteIndented = false`, and `MaxDepth = 256`.

| Member | Kind | Signature | Description |
| --- | --- | --- | --- |
| `Options` | `static readonly field` | `JsonSerializerOptions` | Shared read-only serializer options for wire JSON. |
| `SerializeParams` | `static method` | `JsonElement SerializeParams<T>(T value)` | Serializes a parameter object into a `JsonElement` with `Options`. |
| `EncodeRequest` | `static method` | `byte[] EncodeRequest(RequestMessage message)` | Encodes a `RequestMessage` to UTF-8 JSON bytes. |
| `EncodeResponse` | `static method` | `byte[] EncodeResponse(ResponseMessage message)` | Encodes a `ResponseMessage` to UTF-8 JSON bytes. |
| `DecodeRequest` | `static method` | `RequestMessage DecodeRequest(ReadOnlySpan<byte> utf8Json)` | Decodes a `RequestMessage` from UTF-8 JSON bytes. Throws `InvalidOperationException` if deserialized to `null`. |
| `DecodeResponse` | `static method` | `ResponseMessage DecodeResponse(ReadOnlySpan<byte> utf8Json)` | Decodes a `ResponseMessage` from UTF-8 JSON bytes. Throws `InvalidOperationException` if deserialized to `null`. |
| `WriteRequestAsync` | `static method` | `Task WriteRequestAsync(Stream stream, RequestMessage message, CancellationToken cancellationToken = default)` | Encodes and writes a length-prefixed request frame. |
| `WriteResponseAsync` | `static method` | `Task WriteResponseAsync(Stream stream, ResponseMessage message, CancellationToken cancellationToken = default)` | Encodes and writes a length-prefixed response frame. |
| `ReadRequestAsync` | `static method` | `Task<RequestMessage> ReadRequestAsync(Stream stream, CancellationToken cancellationToken = default)` | Reads and decodes a length-prefixed request frame. |
| `ReadResponseAsync` | `static method` | `Task<ResponseMessage> ReadResponseAsync(Stream stream, CancellationToken cancellationToken = default)` | Reads and decodes a length-prefixed response frame. |

## Versioning and envelopes

All types in this section live in `Graft.Protocol` or `Graft.Protocol.Messages`.

### `ProtocolVersion`

Namespace `Graft.Protocol`.

| Member | Kind | Value | Description |
| --- | --- | --- | --- |
| `Current` | `const int` | `1` | Protocol version required on both controller and agent during `handshake`. |

### `RequestMessage`

Namespace `Graft.Protocol.Messages`.

| Property | Type | JSON key | Description |
| --- | --- | --- | --- |
| `V` | `int` | `v` | Protocol version (must equal `ProtocolVersion.Current`). |
| `Id` | `required string` | `id` | Caller-assigned request identifier echoed in the response. |
| `Method` | `required string` | `method` | Wire method name from `ProtocolMethods`. |
| `Params` | `JsonElement?` | `params` | Optional method-specific JSON object payload. |

Example request envelope for `getTree`.

```json
{
	"v": 1,
	"id": "req-1",
	"method": "getTree",
	"params": {
		"depth": 8,
		"maxNodes": 500
	}
}
```

### `ResponseMessage`

Namespace `Graft.Protocol.Messages`.

| Property | Type | JSON key | Description |
| --- | --- | --- | --- |
| `V` | `int` | `v` | Protocol version. |
| `Id` | `required string` | `id` | Request identifier copied from the matching `RequestMessage`. |
| `Ok` | `bool` | `ok` | `true` on success, `false` when `Error` is populated. |
| `Result` | `JsonElement?` | `result` | Optional method-specific JSON result object on success. |
| `Error` | `ErrorObject?` | `error` | Error payload when `Ok` is `false`. |

Example error response envelope.

```json
{
	"v": 1,
	"id": "req-2",
	"ok": false,
	"error": {
		"code": "element.notFound",
		"message": "No element scored at or above the selector threshold."
	}
}
```

### `ErrorObject`

Namespace `Graft.Protocol.Messages`.

| Property | Type | JSON key | Description |
| --- | --- | --- | --- |
| `Code` | `required string` | `code` | Stable error code from `GraftErrorCodes`. |
| `Message` | `required string` | `message` | Human-readable failure message. |
| `Details` | `JsonElement?` | `details` | Optional structured diagnostic JSON payload. |

### `EmptyParams`

Namespace `Graft.Protocol.Messages`. `EmptyParams` is a sealed class with no properties, used for methods that accept no parameters.

## Environment names

### `GraftEnvironmentNames`

Namespace `Graft.Protocol`. `GraftEnvironmentNames` stores the shared agent environment variable names and the MSBuild configuration name. See [Packages and MSBuild](packages-and-msbuild.md) for all environment variables across all packages.

| Constant | Value | Description |
| --- | --- | --- |
| `Enable` | `GRAFT_ENABLE` | Must equal `1` before the agent opens a pipe. |
| `PipeName` | `GRAFT_PIPE_NAME` | Named pipe name the agent listens on. |
| `ConnectToken` | `GRAFT_CONNECT_TOKEN` | Secret token matched during `handshake`. |
| `TestConfiguration` | `GraftTest` | MSBuild configuration that defines `GRAFT_TEST`. |

## Error codes

### `GraftErrorCodes`

Namespace `Graft.Protocol`. All eleven error codes are `public const string` constants used on the wire and in `Graft.Core`.

| Constant | Value | Meaning |
| --- | --- | --- |
| `HandshakeRejected` | `handshake.rejected` | Handshake failed due to token mismatch or another rejection. |
| `ProtocolVersionMismatch` | `protocol.versionMismatch` | Client and agent protocol versions do not match. |
| `ElementNotFound` | `element.notFound` | No element matched the selector. |
| `ElementAmbiguous` | `element.ambiguous` | Multiple elements tied for the best selector score. |
| `ElementNotActionable` | `element.notActionable` | The matched element exists but is not visible, enabled, or otherwise actionable. |
| `ActionTimeout` | `action.timeout` | An action or wait exceeded its timeout. |
| `ActionFailed` | `action.failed` | An action failed for a non-timeout reason. |
| `WindowNotFound` | `window.notFound` | The target window was not found. |
| `PipeDisconnected` | `pipe.disconnected` | The named pipe connection closed or broke. |
| `ExpectFailed` | `expect.failed` | An expectation or assertion step failed on the `Graft.Core` side. |
| `SelectorInvalid` | `selector.invalid` | Selector syntax, structure, or criteria are invalid. |

## Protocol methods and catalog

### `ProtocolMethodCatalog`

Namespace `Graft.Protocol`.

| Member | Kind | Type | Description |
| --- | --- | --- | --- |
| `ParamTypes` | `static property` | `IReadOnlyDictionary<string, Type>` | Maps every `ProtocolMethods` wire string (ordinal comparison) to its parameter message type. |

### `ProtocolMethods`

Namespace `Graft.Protocol`. All 61 wire method names are camelCase `public const string` constants paired with parameter types in `ProtocolMethodCatalog.ParamTypes`.

| Constant | Wire value | Params type | Description |
| --- | --- | --- | --- |
| `Handshake` | `handshake` | `HandshakeParams` | Establishes a session after validating `ProtocolVersion.Current` and `token`. |
| `GetTree` | `getTree` | `GetTreeParams` | Returns the visual tree for the current target window. |
| `ListWindows` | `listWindows` | `EmptyParams` | Lists open windows with session-local `windowId` values. |
| `SwitchWindow` | `switchWindow` | `WindowIdParams` | Switches the target window to `windowId`. |
| `ActivateWindow` | `activateWindow` | `WindowIdParams` | Performs best-effort activation on `windowId` (or the current target window). |
| `ResizeWindow` | `resizeWindow` | `ResizeWindowParams` | Resizes a window in DIPs via `width`, `height`, and optional `windowId`. |
| `MoveWindow` | `moveWindow` | `MoveWindowParams` | Moves a window in DIPs via `left`, `top`, and optional `windowId`. |
| `SetWindowState` | `setWindowState` | `SetWindowStateParams` | Sets window state to `normal`, `minimized`, or `maximized`. |
| `InvokeOpeningWindow` | `invokeOpeningWindow` | `ElementTargetParams` | Starts an invoke that may open a window without blocking the UI thread. |
| `Screenshot` | `screenshot` | `ScreenshotParams` | Captures a window or element screenshot as JSON metadata plus a raw PNG binary frame. |
| `Invoke` | `invoke` | `ElementTargetParams` | Invokes an element such as a button. |
| `RightClick` | `rightClick` | `ElementTargetParams` | Right-clicks an element via `SendInput`. |
| `DoubleClick` | `doubleClick` | `ElementTargetParams` | Double-clicks an element via `SendInput`. |
| `Hover` | `hover` | `ElementTargetParams` | Moves the cursor over an element via `SendInput`. |
| `Drag` | `drag` | `DragParams` | Drags from a source element to a target element via `SendInput`. |
| `ClickAt` | `clickAt` | `ClickAtParams` | Left-clicks at an element's clickable point plus DIP offsets. |
| `Wheel` | `wheel` | `WheelParams` | Scrolls the mouse wheel over an element by `delta` via `SendInput`. |
| `MoveHuman` | `moveHuman` | `MoveHumanParams` | Moves the cursor to an element along a deterministic eased trajectory (`SendInput`). |
| `ClickHuman` | `clickHuman` | `ClickHumanParams` | Moves along a deterministic eased trajectory and clicks (`SendInput`). |
| `DoubleClickHuman` | `doubleClickHuman` | `DoubleClickHumanParams` | Moves along a deterministic eased trajectory and double-clicks (`SendInput`). |
| `DragHuman` | `dragHuman` | `DragHumanParams` | Drags from source to target along a deterministic eased trajectory (`SendInput`). |
| `WheelHuman` | `wheelHuman` | `WheelHumanParams` | Scrolls the mouse wheel over an element in paced steps (`SendInput`). |
| `WaitForStable` | `waitForStable` | `WaitForStableParams` | Waits until an element's bounding box stabilizes and optionally checks occlusion. |
| `Highlight` | `highlight` | `HighlightParams` | Renders a non-hit-testable adorner highlight around an element. |
| `ClearHighlight` | `clearHighlight` | `EmptyParams` | Removes all active adorner highlights. |
| `DropFiles` | `dropFiles` | `DropFilesParams` | Simulates a WPF `DataFormats.FileDrop` drag-and-drop operation onto an element. |
| `SetValue` | `setValue` | `SetValueParams` | Replaces an element's value such as a `TextBox` text value. |
| `Toggle` | `toggle` | `ElementTargetParams` | Toggles an element such as a `CheckBox`. |
| `SendKeys` | `sendKeys` | `SendKeysParams` | Types literal text into a focused element. |
| `TypeHuman` | `typeHuman` | `TypeHumanParams` | Types literal text one Unicode scalar at a time with `delayMs` between scalars. |
| `PressKeys` | `pressKeys` | `PressKeysParams` | Presses one keyboard chord on a focused element. |
| `Paste` | `paste` | `PasteParams` | Pastes text into an element via the clipboard without `SendInput`. |
| `ScrollIntoView` | `scrollIntoView` | `ScrollIntoViewParams` | Scrolls an element or indexed list item into view. |
| `Select` | `select` | `SelectParams` | Selects one item on a list, combo box, or tab by `index` or `key`. |
| `SelectMany` | `selectMany` | `SelectManyParams` | Replaces multi-selection on a `ListBox` using `indexes` (empty clears selection). |
| `SelectMenu` | `selectMenu` | `ElementPathParams` | Selects a slash-separated menu path by automation id segments. |
| `SelectTree` | `selectTree` | `ElementPathParams` | Selects a slash-separated `TreeView` path, expanding intermediate nodes. |
| `Expand` | `expand` | `ElementTargetParams` | Expands an element such as a `TreeViewItem` or `Expander`. |
| `Collapse` | `collapse` | `ElementTargetParams` | Collapses an element such as a `TreeViewItem` or `Expander`. |
| `GetCellText` | `getCellText` | `CellParams` | Returns display text for a `DataGrid` cell. |
| `SetCellValue` | `setCellValue` | `CellParams` | Sets text on a `DataGrid` text cell. |
| `SelectCell` | `selectCell` | `CellParams` | Selects a single `DataGrid` cell by row and either `column` or `columnKey`. |
| `SelectRow` | `selectRow` | `SelectRowParams` | Selects a `DataGrid` row matching `columnKey` and `value`. |
| `ClickColumnHeader` | `clickColumnHeader` | `ColumnKeyParams` | Clicks a `DataGrid` column header identified by `columnKey`. |
| `AddRow` | `addRow` | `ElementTargetParams` | Adds a new row to a `DataGrid`. |
| `DeleteSelectedRows` | `deleteSelectedRows` | `ElementTargetParams` | Deletes selected rows from a `DataGrid`. |
| `ArmOpenFile` | `armOpenFile` | `DialogPathParams` | Arms the next `OpenFile` dialog seam with one or more paths (OK). |
| `ArmOpenFileCancel` | `armOpenFileCancel` | `EmptyParams` | Arms the next `OpenFile` dialog seam as cancel. |
| `ArmSaveFile` | `armSaveFile` | `DialogPathParams` | Arms the next `SaveFile` dialog seam with `path` (OK). |
| `ArmSaveFileCancel` | `armSaveFileCancel` | `EmptyParams` | Arms the next `SaveFile` dialog seam as cancel. |
| `ArmOpenFolder` | `armOpenFolder` | `DialogPathParams` | Arms the next `OpenFolder` dialog seam with `path` (OK). |
| `ArmOpenFolderCancel` | `armOpenFolderCancel` | `EmptyParams` | Arms the next `OpenFolder` dialog seam as cancel. |
| `ArmMessageBox` | `armMessageBox` | `MessageBoxArmParams` | Arms the next `MessageBox` dialog seam with `result`. |
| `GetLastMessageBox` | `getLastMessageBox` | `EmptyParams` | Returns the payload captured from the most recent intercepted `MessageBox.Show` call. |
| `GetDialogArms` | `getDialogArms` | `EmptyParams` | Returns pending status for all dialog seams without consuming them. |
| `GetDiagnostics` | `getDiagnostics` | `EmptyParams` | Returns buffered binding errors and unhandled exceptions. |
| `ClearDiagnostics` | `clearDiagnostics` | `EmptyParams` | Clears buffered application-side diagnostics. |
| `SetFixedTime` | `setFixedTime` | `SetFixedTimeParams` | Pins the registered `GraftClock` to an ISO-8601 UTC timestamp (`utcTime`). |
| `AdvanceTime` | `advanceTime` | `AdvanceTimeParams` | Advances the registered `GraftClock` by `deltaMs` milliseconds and fires due timers in order. |
| `ResetClock` | `resetClock` | `EmptyParams` | Resets the registered `GraftClock` to live system time. |
| `Shutdown` | `shutdown` | `EmptyParams` | Requests graceful shutdown by closing open windows on the UI thread. |

## Shared value types and constants

### `DataGridRowMatchModes`

Namespace `Graft.Protocol`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `Exact` | `const string` | `exact` | Exact ordinal equality. Default. |
| `Contains` | `const string` | `contains` | Ordinal substring match. Requires a non-empty value. |
| `All` | `static property` | `IReadOnlyList<string>` | Canonical allowed values (`Exact`, `Contains`). |
| `IsValid` | `static method` | `bool IsValid(string? value)` | Returns `true` when `value` matches an entry in `All` (ordinal, lowercase). |

### `DragPointOrigins`

Namespace `Graft.Protocol`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `Center` | `const string` | `center` | Offsets in DIPs relative to the element's clickable point or visible center. Default. |
| `TopLeft` | `const string` | `topLeft` | Non-negative DIP coordinates relative to the element's top-left corner. |
| `Ratio` | `const string` | `ratio` | Normalized coordinates in `[0.0, 1.0]` relative to width and height. |
| `All` | `static property` | `IReadOnlyList<string>` | Canonical allowed values (`Center`, `TopLeft`, `Ratio`). |
| `IsValid` | `static method` | `bool IsValid(string? value)` | Returns `true` when `value` matches an entry in `All` (ordinal). |

### `MouseButtons`

Namespace `Graft.Protocol`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `Left` | `const string` | `left` | Primary (left) mouse button. Default. |
| `Right` | `const string` | `right` | Secondary (right) mouse button. |
| `Middle` | `const string` | `middle` | Middle (wheel) mouse button. |
| `All` | `static property` | `IReadOnlyList<string>` | Canonical allowed values (`Left`, `Right`, `Middle`). |
| `IsValid` | `static method` | `bool IsValid(string? value)` | Returns `true` when `value` matches an entry in `All` (ordinal, lowercase). |

### `MouseEasings`

Namespace `Graft.Protocol`.

| Member | Kind | Value | Description |
| --- | --- | --- | --- |
| `EaseInOut` | `const string` | `easeInOut` | Cubic ease-in-out acceleration and deceleration. Default. |
| `Linear` | `const string` | `linear` | Constant-speed interpolation. |

### `AppDiagnosticCategories`

Namespace `Graft.Protocol.Messages`.

| Constant | Value | Description |
| --- | --- | --- |
| `Binding` | `binding` | WPF data-binding error emitted via `PresentationTraceSources.DataBindingSource`. |
| `DispatcherException` | `dispatcherException` | Unhandled exception observed on the WPF UI dispatcher. |
| `UnhandledException` | `unhandledException` | Unhandled exception observed on the application domain. |

### `ScreenshotBackground`

Namespace `Graft.Protocol.Messages`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `Transparent` | `const string` | `transparent` | Leaves uncovered pixels alpha-clear. |
| `Theme` | `const string` | `theme` | Fills uncovered pixels with the target window's resolved background brush when available. |
| `White` | `const string` | `white` | Fills uncovered pixels with solid white. |
| `TryNormalize` | `static method` | `bool TryNormalize(string? value, out string? normalized)` | Accepts `null`, whitespace, or a case-insensitive constant name and outputs the canonical lowercase value (or `null` when unset). |

### `ScreenshotDpi`

Namespace `Graft.Protocol.Messages`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `DefaultDpi` | `const double` | `96.0` | Standard WPF logical DPI (one DIP equals 1/96 inch). |
| `MinDpi` | `const double` | `24.0` | Minimum allowed capture DPI override. |
| `MaxDpi` | `const double` | `960.0` | Maximum allowed capture DPI override. |
| `IsValid` | `static method` | `bool IsValid(double? dpi)` | Returns `true` when `dpi` is `null` or a finite value within `[MinDpi, MaxDpi]`. |

### `WindowStates`

Namespace `Graft.Protocol.Messages`.

| Member | Kind | Value or signature | Description |
| --- | --- | --- | --- |
| `Normal` | `const string` | `normal` | Restored window state. |
| `Minimized` | `const string` | `minimized` | Minimized window state. |
| `Maximized` | `const string` | `maximized` | Maximized window state. |
| `All` | `static property` | `IReadOnlyList<string>` | Canonical allowed values (`Normal`, `Minimized`, `Maximized`). |
| `IsValid` | `static method` | `bool IsValid(string? state)` | Returns `true` when `state` matches an entry in `All` (ordinal, lowercase). |

## Keyboard chords

### `KeyChord`

Namespace `Graft.Protocol`. `KeyChord` is a sealed record representing one keyboard chord (`KeyChord(IReadOnlyList<string> Modifiers, string Key)`).

| Property | Type | Description |
| --- | --- | --- |
| `Modifiers` | `IReadOnlyList<string>` | Canonical modifier names in press order (`Control`, `Alt`, `Shift`). |
| `Key` | `string` | Canonical non-modifier key token. |

### `KeyChordParser`

Namespace `Graft.Protocol`.

| Method | Signature | Description |
| --- | --- | --- |
| `Parse` | `KeyChord Parse(string keys)` | Parses a single `+`-delimited chord string (for example `Control+A` or `Delete`). Rejects empty tokens, duplicate modifiers, modifiers after the key, missing keys, multiple keys, and unknown tokens with `ArgumentException`. Accepts `Control`, `Alt`, and `Shift` case-insensitively (`Ctrl` is not accepted by `Parse`). |
| `NormalizeModifiers` | `IReadOnlyList<string> NormalizeModifiers(IReadOnlyList<string>? modifiers)` | Validates and normalizes an optional modifier list to canonical tokens (`Control`, `Alt`, `Shift`) in press order. Accepts `Ctrl` as an alias for `Control` case-insensitively. Returns an empty list for `null` or empty input. |

Canonical key tokens accepted by `Parse` (case-insensitive) are single letters `A` through `Z` (uppercased), digits `0` through `9`, `Enter`, `Tab`, `Escape`, `Backspace`, `Delete`, `Insert`, `Home`, `End`, `PageUp`, `PageDown`, `Space`, `ArrowUp`, `ArrowDown`, `ArrowLeft`, `ArrowRight`, `F1` through `F12`, `NumPad0` through `NumPad9`, `NumPadAdd`, `NumPadSubtract`, `NumPadDecimal`, and `NumPadEnter`.

## Selector scoring

### `SelectorWeights`

Namespace `Graft.Protocol`.

| Constant | Value | Description |
| --- | --- | --- |
| `AutomationId` | `100` | Weight for an exact ordinal `AutomationId` match. |
| `Name` | `60` | Weight for an exact ordinal `Name` match. |
| `ControlType` | `60` | Weight for an exact ordinal `ControlType` match. |
| `NearPath` | `20` | Bonus weight when any ancestor matches `NearAutomationId`. |
| `Threshold` | `60` | Minimum score required to accept a candidate node. |

### `SelectorQuery`

Namespace `Graft.Protocol`.

| Property | Type | Description |
| --- | --- | --- |
| `AutomationId` | `string?` | Exact ordinal automation id criterion (hard gate when set). |
| `Name` | `string?` | Exact ordinal name criterion (hard gate when set). |
| `ControlType` | `string?` | Exact ordinal control type criterion (hard gate when set). |
| `NearAutomationId` | `string?` | Ancestor automation id bonus criterion. |
| `Nth` | `int?` | Optional zero-based index among best-score ties in tree order. |
| `HasCriterion` | `bool` | Returns `true` when at least one match criterion field is non-whitespace. |

### `SelectorScoring`

Namespace `Graft.Protocol`.

| Method | Signature | Description |
| --- | --- | --- |
| `Resolve` | `TreeNode Resolve(TreeNode root, SelectorQuery query)` | Returns the unique best-scoring node at or above `SelectorWeights.Threshold` (or index `Nth` among ties). Throws `SelectorMatchException` with `selector.invalid`, `element.notFound`, or `element.ambiguous`. |
| `ResolveAll` | `IReadOnlyList<TreeNode> ResolveAll(TreeNode root, SelectorQuery query)` | Returns all best-score ties in tree order, or a single-element list when `Nth` is in range, or an empty list when no candidate qualifies or `Nth` is out of range. Throws `SelectorMatchException` for invalid queries. |
| `Place` | `(int Index, int Count) Place(TreeNode root, TreeNode node, SelectorQuery query)` | Returns the zero-based index of `node` among best-score ties (ignoring `Nth`) and the total tie count. Returns `-1` as the index when `node` is not in the tie. |
| `Score` | `int Score(TreeNode node, SelectorQuery query, IReadOnlyList<string>? ancestorAutomationIds = null)` | Computes the score for one node. Returns `0` when any specified hard gate misses. |

### `SelectorMatchException`

Namespace `Graft.Protocol`. `SelectorMatchException` inherits `Exception` and is thrown by `SelectorScoring`.

| Member | Type | Description |
| --- | --- | --- |
| `Code` | `string` | Graft error code from `GraftErrorCodes`. |

## Parameter and result message types

All types in this section live in namespace `Graft.Protocol.Messages`. Subtypes of `ElementTargetParams` inherit its six target properties (`AutomationId`, `Name`, `ControlType`, `NearAutomationId`, `Nth`, `RuntimeId`) and `ToQuery`.

### `AdvanceTimeParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `DeltaMs` | `double?` | `deltaMs` |

### `AppDiagnosticEntry`

| Property | Type | JSON key |
| --- | --- | --- |
| `Timestamp` | `DateTimeOffset` | `timestamp` |
| `Category` | `required string` | `category` |
| `Message` | `required string` | `message` |
| `Source` | `string?` | `source` |

### `CellParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Row` | `int?` | `row` |
| `RowWhere` | `DataGridRowWhereParams?` | `rowWhere` |
| `Column` | `int?` | `column` |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |

### `CellTextResult`

| Property | Type | JSON key |
| --- | --- | --- |
| `Text` | `required string` | `text` |

### `ClickAtParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |

### `ClickHumanParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |
| `DurationMs` | `int?` | `durationMs` |
| `Steps` | `int?` | `steps` |
| `Easing` | `string?` | `easing` |
| `Curvature` | `double?` | `curvature` |
| `Button` | `string?` | `button` |
| `PressMs` | `int?` | `pressMs` |

### `ColumnKeyParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |

### `DataGridRowWhereParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |
| `Match` | `string?` | `match` |

### `DialogPathParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `Path` | `string?` | `path` |
| `Paths` | `string[]?` | `paths` |

### `DoubleClickHumanParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |
| `DurationMs` | `int?` | `durationMs` |
| `Steps` | `int?` | `steps` |
| `Easing` | `string?` | `easing` |
| `Curvature` | `double?` | `curvature` |
| `PressMs` | `int?` | `pressMs` |
| `IntervalMs` | `int?` | `intervalMs` |

### `DragHumanParams`

Inherits `ElementTargetParams`.

| Member | Kind | Type or signature | JSON key |
| --- | --- | --- | --- |
| `ToAutomationId` | property | `string?` | `toAutomationId` |
| `ToName` | property | `string?` | `toName` |
| `ToControlType` | property | `string?` | `toControlType` |
| `ToNearAutomationId` | property | `string?` | `toNearAutomationId` |
| `ToNth` | property | `int?` | `toNth` |
| `ToRuntimeId` | property | `int?` | `toRuntimeId` |
| `DurationMs` | property | `int?` | `durationMs` |
| `MoveDurationMs` | property | `int?` | `moveDurationMs` |
| `HoldMs` | property | `int?` | `holdMs` |
| `Steps` | property | `int?` | `steps` |
| `Easing` | property | `string?` | `easing` |
| `Curvature` | property | `double?` | `curvature` |
| `Button` | property | `string?` | `button` |
| `Modifiers` | property | `IReadOnlyList<string>?` | `modifiers` |
| `Origin` | property | `string?` | `origin` |
| `FromOffsetX` | property | `double?` | `fromOffsetX` |
| `FromOffsetY` | property | `double?` | `fromOffsetY` |
| `ToOffsetX` | property | `double?` | `toOffsetX` |
| `ToOffsetY` | property | `double?` | `toOffsetY` |
| `ToTargetQuery` | method | `SelectorQuery ToTargetQuery()` | Not serialized |

### `DragParams`

Inherits `ElementTargetParams`.

| Member | Kind | Type or signature | JSON key |
| --- | --- | --- | --- |
| `ToAutomationId` | property | `string?` | `toAutomationId` |
| `ToName` | property | `string?` | `toName` |
| `ToControlType` | property | `string?` | `toControlType` |
| `ToNearAutomationId` | property | `string?` | `toNearAutomationId` |
| `ToNth` | property | `int?` | `toNth` |
| `ToRuntimeId` | property | `int?` | `toRuntimeId` |
| `Button` | property | `string?` | `button` |
| `Modifiers` | property | `IReadOnlyList<string>?` | `modifiers` |
| `Origin` | property | `string?` | `origin` |
| `FromOffsetX` | property | `double?` | `fromOffsetX` |
| `FromOffsetY` | property | `double?` | `fromOffsetY` |
| `ToOffsetX` | property | `double?` | `toOffsetX` |
| `ToOffsetY` | property | `double?` | `toOffsetY` |
| `ToTargetQuery` | method | `SelectorQuery ToTargetQuery()` | Not serialized |

### `DropFilesParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Paths` | `string[]?` | `paths` |

### `ElementBounds`

| Property | Type | JSON key |
| --- | --- | --- |
| `X` | `double` | `x` |
| `Y` | `double` | `y` |
| `Width` | `double` | `width` |
| `Height` | `double` | `height` |

### `ElementIdentity`

| Property | Type | JSON key |
| --- | --- | --- |
| `AutomationId` | `required string` | `automationId` |
| `RuntimeId` | `int?` | `runtimeId` |

### `ElementPathParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Path` | `string?` | `path` |

### `ElementTargetParams`

Base class for parameter types that target a visual-tree element.

| Member | Kind | Type or signature | JSON key |
| --- | --- | --- | --- |
| `AutomationId` | property | `string?` | `automationId` |
| `Name` | property | `string?` | `name` |
| `ControlType` | property | `string?` | `controlType` |
| `NearAutomationId` | property | `string?` | `nearAutomationId` |
| `Nth` | property | `int?` | `nth` |
| `RuntimeId` | property | `int?` | `runtimeId` |
| `ToQuery` | method | `SelectorQuery ToQuery()` | Not serialized |

### `GetDiagnosticsResult`

| Property | Type | JSON key |
| --- | --- | --- |
| `Entries` | `required IReadOnlyList<AppDiagnosticEntry>` | `entries` |

### `GetTreeParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `Depth` | `int?` | `depth` |
| `MaxNodes` | `int?` | `maxNodes` |

### `GetTreeResult`

| Property | Type | JSON key |
| --- | --- | --- |
| `Root` | `required TreeNode` | `root` |
| `Truncated` | `bool` | `truncated` |

### `HandshakeParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `Token` | `string?` | `token` |

### `HighlightParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `DurationMs` | `int?` | `durationMs` |
| `Label` | `string?` | `label` |
| `Color` | `string?` | `color` |

### `ListWindowsResult`

| Property | Type | JSON key |
| --- | --- | --- |
| `Windows` | `required IReadOnlyList<WindowInfo>` | `windows` |

### `MessageBoxArmParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `Result` | `string?` | `result` |

### `MessageBoxCapture`

`MessageBoxCapture` is a sealed record returned by `getLastMessageBox`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Text` | `required string` | `text` |
| `Caption` | `string?` | `caption` |
| `Button` | `string?` | `button` |
| `Icon` | `string?` | `icon` |

### `MoveHumanParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |
| `DurationMs` | `int?` | `durationMs` |
| `Steps` | `int?` | `steps` |
| `Easing` | `string?` | `easing` |
| `Curvature` | `double?` | `curvature` |

### `MoveWindowParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `Left` | `double?` | `left` |
| `Top` | `double?` | `top` |

### `PasteParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key | Default |
| --- | --- | --- | --- |
| `Text` | `string?` | `text` | `null` |
| `RestoreClipboard` | `bool` | `restoreClipboard` | `true` |

### `PendingDialogArmsResult`

`PendingDialogArmsResult` is a sealed record returned by `getDialogArms`.

| Property | Type | JSON key | Description |
| --- | --- | --- | --- |
| `OpenFile` | `bool` | `openFile` | `true` when an `OpenFile` arm is pending. |
| `SaveFile` | `bool` | `saveFile` | `true` when a `SaveFile` arm is pending. |
| `OpenFolder` | `bool` | `openFolder` | `true` when an `OpenFolder` arm is pending. |
| `MessageBox` | `bool` | `messageBox` | `true` when a `MessageBox` arm is pending. |
| `PendingCount` | `int` | `pendingCount` | Computed count of pending arms (`0` to `4`). |

### `PressKeysParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Keys` | `string?` | `keys` |

### `ResizeWindowParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `Width` | `double?` | `width` |
| `Height` | `double?` | `height` |

### `ScreenshotElementBounds`

| Property | Type | JSON key |
| --- | --- | --- |
| `Id` | `string?` | `id` |
| `AutomationId` | `string?` | `automationId` |
| `X` | `int` | `x` |
| `Y` | `int` | `y` |
| `Width` | `int` | `width` |
| `Height` | `int` | `height` |

### `ScreenshotParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Targets` | `IReadOnlyList<ScreenshotTargetParams>?` | `targets` |
| `PaddingPx` | `int?` | `paddingPx` |
| `Background` | `string?` | `background` |
| `Dpi` | `double?` | `dpi` |
| `IncludeObstacles` | `bool?` | `includeObstacles` |

### `ScreenshotResult`

| Property | Type | JSON key |
| --- | --- | --- |
| `Format` | `required string` | `format` |
| `Width` | `int` | `width` |
| `Height` | `int` | `height` |
| `ByteLength` | `int` | `byteLength` |
| `PixelWidth` | `int?` | `pixelWidth` |
| `PixelHeight` | `int?` | `pixelHeight` |
| `DpiX` | `double?` | `dpiX` |
| `DpiY` | `double?` | `dpiY` |
| `Bounds` | `IReadOnlyList<ScreenshotElementBounds>?` | `bounds` |
| `Obstacles` | `IReadOnlyList<ScreenshotElementBounds>?` | `obstacles` |

### `ScreenshotTargetParams`

| Member | Kind | Type or signature | JSON key |
| --- | --- | --- | --- |
| `Id` | property | `string?` | `id` |
| `AutomationId` | property | `string?` | `automationId` |
| `Name` | property | `string?` | `name` |
| `ControlType` | property | `string?` | `controlType` |
| `NearAutomationId` | property | `string?` | `nearAutomationId` |
| `Nth` | property | `int?` | `nth` |
| `ToQuery` | method | `SelectorQuery ToQuery()` | Not serialized |

### `ScrollIntoViewParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Index` | `int?` | `index` |

### `SelectManyParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Indexes` | `IReadOnlyList<int>?` | `indexes` |

### `SelectParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Index` | `int?` | `index` |
| `Key` | `string?` | `key` |

### `SelectRowParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |
| `Match` | `string?` | `match` |

### `SendKeysParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Text` | `string?` | `text` |

### `SetFixedTimeParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `UtcTime` | `string?` | `utcTime` |

### `SetValueParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Value` | `string?` | `value` |

### `SetWindowStateParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `State` | `string?` | `state` |

### `TreeNode`

| Property | Type | JSON key |
| --- | --- | --- |
| `RuntimeId` | `int` | `runtimeId` |
| `ControlType` | `required string` | `controlType` |
| `Name` | `required string` | `name` |
| `AutomationId` | `required string` | `automationId` |
| `Bounds` | `required ElementBounds` | `bounds` |
| `Enabled` | `bool` | `enabled` |
| `Visible` | `bool` | `visible` |
| `Focused` | `bool` | `focused` |
| `Selected` | `bool?` | `selected` |
| `Expanded` | `bool?` | `expanded` |
| `Checked` | `bool?` | `checked` |
| `Value` | `string?` | `value` |
| `ToolTip` | `string?` | `toolTip` |
| `Children` | `required IReadOnlyList<TreeNode>` | `children` |

### `TypeHumanParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Text` | `string?` | `text` |
| `DelayMs` | `int?` | `delayMs` |

### `WaitForStableParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `StableFrames` | `int?` | `stableFrames` |
| `FrameIntervalMs` | `int?` | `frameIntervalMs` |
| `TimeoutMs` | `int?` | `timeoutMs` |
| `CheckStability` | `bool?` | `checkStability` |
| `CheckOcclusion` | `bool?` | `checkOcclusion` |
| `Tolerance` | `double?` | `tolerance` |

### `WheelHumanParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Delta` | `int?` | `delta` |
| `Steps` | `int?` | `steps` |
| `IntervalMs` | `int?` | `intervalMs` |
| `MoveDurationMs` | `int?` | `moveDurationMs` |

### `WheelParams`

Inherits `ElementTargetParams`.

| Property | Type | JSON key |
| --- | --- | --- |
| `Delta` | `int?` | `delta` |

### `WindowIdParams`

| Property | Type | JSON key |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |

### `WindowInfo`

| Property | Type | JSON key |
| --- | --- | --- |
| `WindowId` | `int` | `windowId` |
| `Title` | `required string` | `title` |
| `AutomationId` | `required string` | `automationId` |
| `IsModal` | `bool` | `isModal` |
| `IsActive` | `bool` | `isActive` |
