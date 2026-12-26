# MCP server reference

`Graft.McpServer` packages a Model Context Protocol (MCP) server over stdio as the `graft-mcp` .NET global or local tool. It targets `net8.0` with `RollForward` set to `Major` and exposes 82 tools backed by `Graft.Core`.

## Invocation

Install and run the packaged tool command `graft-mcp`, or run the project directly from source.

```bash
dotnet tool install -g Graft.McpServer
graft-mcp
```

From a source checkout, run the executable project over stdio.

```bash
dotnet run --project src/Graft.McpServer
```

Standard output carries MCP protocol frames. The host routes all console log output at level `Trace` and above to standard error.

## Path confinement (`McpPathPolicy`)

`McpPathPolicy` confines every caller-supplied file-system path to a list of allowed root directories. Relative paths resolve against the server working directory.

| Environment variable | Constant | Behavior |
| --- | --- | --- |
| `GRAFT_MCP_ALLOWED_ROOTS` | `AllowedRootsEnvironmentVariable` | Allowed root directories separated by `Path.PathSeparator` (`;` on Windows, `:` on Unix). Defaults to the server current working directory when unset or blank. |
| `GRAFT_MCP_ALLOW_ANY_PATH` | `AllowAnyPathEnvironmentVariable` | Set to `1` to disable allowed-root confinement. |

Public `McpPathPolicy` members:

- `GetAllowedRoots` returns canonical full paths for the active roots, or an empty list when confinement is disabled.
- `EnsureAllowed` validates one path and returns its canonical full path, throwing `GraftException` with code `action.failed` if invalid or outside every allowed root.
- `EnsureScenarioAllowed` validates every path in a `ScenarioDocument`, including nested `group` steps.
- `CanonicalizeScenario` returns a copy of a `ScenarioDocument` with validated paths replaced by canonical full paths.

`McpPathPolicy` validates these path inputs.

| Tool | Validated path inputs |
| --- | --- |
| `graft_launch` | `appPath`, `workingDirectory` |
| `graft_run_scenario` | `scenarioPath`, `appPath`, `resultPath`, and scenario fields `launch.appPath` (skipped when the tool `appPath` override is set), `launch.workingDirectory`, `screenshot.path`, `screenshot.sidecarPath`, `expectScreenshot.baselinePath`, `expectScreenshot.diffOutputDir`, `armOpenFile.path`, `armOpenFile.paths`, `armSaveFile.path`, `armOpenFolder.path`, and `dropFiles.paths` |
| `graft_screenshot` | `path`, `sidecarPath` |
| `graft_expect_screenshot` | `baselinePath`, `diffOutputDir` |
| `graft_arm_open_file` | `path` |
| `graft_arm_open_files` | `paths` |
| `graft_arm_save_file` | `path` |
| `graft_arm_open_folder` | `path` |
| `graft_drop_files` | `paths` |

On Windows, `McpPathPolicy` rejects device path prefixes (`\\?\` and `\\.\`) and rejects `:` outside a single leading ASCII drive letter specifier to block NTFS alternate data streams. Reparse points and symbolic links are resolved up to 32 hops (`MaxLinkHops`). Setting `GRAFT_MCP_ALLOWED_ROOTS` to a non-empty value that produces zero root entries throws `GraftException` with code `action.failed`.

## Session lifecycle (`GraftSessionHub`)

`GraftSessionHub` holds at most one `GraftSession` for the lifetime of the stdio process and serializes access with a `SemaphoreSlim(1, 1)` gate. Its public members are `RunAsync`, `SetSession`, and `DisposeAsync`.

Two execution modes share that lock:

- Atomic session mode. Call `graft_launch` to open the session, invoke atomic tools against it, and call `graft_dispose` to close it. Calling `graft_launch` while a session is already open returns an error. Calling session-scoped atomic tools without an open session returns an error. Calling `graft_dispose` without an open session returns an error.
- Scenario mode. Call `graft_run_scenario` to run a scenario document via `ScenarioRunner.RunWithResultAsync`. It launches and disposes its own session inside the hub lock. Calling `graft_run_scenario` while an atomic session is open fails immediately and instructs you to call `graft_dispose` first.

`graft_ping` does not acquire the session hub or require an open session. When the server exits, `GraftSessionHub.DisposeAsync` disposes any open session.

## Response envelope and secret redaction

`graft_ping` returns the raw JSON string `{"ok":true,"server":"Graft.McpServer"}`. Every other tool returns JSON with `"ok": true` on success, or `"ok": false`, `"code"`, `"message"`, and optional `"report"` (a serialized failure report) with MCP `IsError` set to `true` on failure.

On failure, `graft_run_scenario` includes the `v: 1` `ScenarioRunResult` fields alongside `name`, `operations`, `ok: false`, `code`, `message`, and optional `report`.

Secret redaction applies in three places:

- `graft_launch` and `graft_run_scenario` validate `environment` overrides with `LaunchEnvironment`. Blank keys, null values, case-insensitive duplicate keys, and reserved variables (`GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, `GRAFT_CONNECT_TOKEN`) are rejected. Environment values are never emitted in logs, failure reports, or tool output.
- `graft_set_value`, `graft_send_keys`, `graft_type_human`, `graft_paste`, and `graft_set_cell_value` accept `redact` (default `false`). When `redact` is `true`, tool output replaces the value with `OperationLog.RedactedValue` (`[redacted]`), and exception messages and failure reports are scrubbed. For `graft_set_value`, `graft_send_keys`, `graft_type_human`, and `graft_paste`, `PasswordBox` targets are always redacted even when `redact` is `false`.
- `graft_run_scenario` collects all `redact: true` values from `setValue`, `sendKeys`, `typeHuman`, `paste`, and `setCellValue` (including inside `group` steps) and all environment values from `launch.environment` and the `environment` override. It scrubs the `ScenarioRunResult`, `GraftException` message and report, and unexpected exception messages before returning.

## Tools

All 82 MCP tools are grouped by category below. Most element tools accept either `automationId` or a `target` selector object.

### Lifecycle and scenario

| Tool | Description |
| --- | --- |
| `graft_ping` | Return a health check payload without opening a session. |
| `graft_launch` | Launch an instrumented app and open the single MCP session. |
| `graft_dispose` | Dispose the open session (graceful shutdown when enabled, then pipe close and kill on timeout). |
| `graft_run_scenario` | Run a scenario document from `scenarioJson` or `scenarioPath` with optional `appPath`, `environment`, and `resultPath`. |

### Inspection and diagnostics

| Tool | Description |
| --- | --- |
| `graft_get_tree` | Inspect the live visual tree of the current target window (`depth` 0 to 50, `maxNodes` 1 to 4000). |
| `graft_get_diagnostics` | Return buffered WPF data-binding errors and unhandled exceptions from the in-process agent. |

### Element actions and input

| Tool | Description |
| --- | --- |
| `graft_invoke` | Invoke (click) an element. |
| `graft_right_click` | Right-click an element. |
| `graft_double_click` | Double-click an element. |
| `graft_hover` | Hover over an element. |
| `graft_drag` | Drag from a source element to an optional destination element (or within the same element). |
| `graft_click_at` | Click an element at DIP offsets from its clickable point. |
| `graft_wheel` | Scroll the mouse wheel over an element by `delta`. |
| `graft_toggle` | Toggle an element. |
| `graft_scroll_into_view` | Scroll an element or optional list item index into view. |
| `graft_expand` | Expand an element. |
| `graft_collapse` | Collapse an element. |
| `graft_drop_files` | Simulate WPF file drag-and-drop (`DataFormats.FileDrop`) onto an `AllowDrop` target. |
| `graft_set_value` | Replace an element value with optional `redact`. |
| `graft_send_keys` | Type literal text into an element with optional `redact`. |
| `graft_type_human` | Type literal text one character at a time with `delayMs` pause and optional `redact`. |
| `graft_press_keys` | Press one keyboard chord (such as `Control+A` or `Delete`) on an element. |
| `graft_paste` | Paste text via the clipboard without `SendInput`, with optional `restoreClipboard` and `redact`. |
| `graft_select_menu` | Select a Menu or ContextMenu path using slash-separated automation ids. |

### Human-paced mouse and overlay

| Tool | Description |
| --- | --- |
| `graft_move_human` | Move the cursor to an element along a deterministic eased trajectory. |
| `graft_click_human` | Move the cursor to an element along a deterministic eased trajectory and click. |
| `graft_double_click_human` | Move the cursor to an element along a deterministic eased trajectory and double-click. |
| `graft_drag_human` | Drag between elements (or within one element) along a deterministic eased trajectory. |
| `graft_wheel_human` | Scroll the mouse wheel over an element in paced `steps` with `intervalMs` pause. |
| `graft_highlight` | Render a non-hit-testable adorner highlight around an element with optional `durationMs`. |
| `graft_clear_highlight` | Remove all active adorner highlights. |

### DataGrid and lists

| Tool | Description |
| --- | --- |
| `graft_select` | Select a single list or combo item by zero-based index. |
| `graft_select_by_key` | Select a list, combo, or tab item by display name key. |
| `graft_select_many` | Replace ListBox or DataGrid multi-selection by zero-based indexes (empty clears). |
| `graft_select_tree` | Select a TreeView path using slash-separated automation ids. |
| `graft_get_cell_text` | Read DataGrid cell text by `row` or `rowWhere` and `column` or `columnKey`. |
| `graft_set_cell_value` | Set DataGrid cell value by `row` or `rowWhere` and `column` or `columnKey`, with optional `redact`. |
| `graft_select_cell` | Select a DataGrid cell by `row` or `rowWhere` and `column` or `columnKey`. |
| `graft_select_row` | Select a DataGrid row by `columnKey`, `value`, and `match` (`exact` or `contains`). |
| `graft_click_column_header` | Click a DataGrid column header by `columnKey`. |
| `graft_add_row` | Add a row to a DataGrid. |
| `graft_delete_selected_rows` | Delete selected rows from a DataGrid. |
| `graft_expect_cell_text` | Expect DataGrid cell text by `row` or `rowWhere` and `column` or `columnKey`. |

### Windows and geometry

| Tool | Description |
| --- | --- |
| `graft_list_windows` | List open windows with session-local `windowId` values. |
| `graft_switch_window` | Switch the agent target window by session-local `windowId`. |
| `graft_activate_window` | Bring a window to the foreground (best-effort) without changing the target window. |
| `graft_resize_window` | Resize a window to `width` by `height` in DIP. |
| `graft_move_window` | Move a window to `(left, top)` in DIP. |
| `graft_set_window_state` | Set window state to `normal`, `minimized`, or `maximized`. |
| `graft_wait_for_window` | Wait for a window matching `title`, `automationId`, or both, switching target when `switchTo` is `true`. |
| `graft_wait_for_window_closed` | Wait until a window matching `title`, `automationId`, or both closes. |
| `graft_invoke_opening_window` | Invoke an element with `BeginInvoke` and optionally wait for a new WPF window. |

### Dialog arms

| Tool | Description |
| --- | --- |
| `graft_arm_open_file` | Arm the next `OpenFileDialog.ShowDialog` seam to return one file path (one-shot). |
| `graft_arm_open_file_cancel` | Arm the next `OpenFileDialog.ShowDialog` seam as cancel (one-shot). |
| `graft_arm_open_files` | Arm the next `OpenFileDialog.ShowDialog` seam to return multiple paths when `Multiselect` is enabled (one-shot). |
| `graft_arm_save_file` | Arm the next `SaveFileDialog.ShowDialog` seam to return a file path (one-shot). |
| `graft_arm_save_file_cancel` | Arm the next `SaveFileDialog.ShowDialog` seam as cancel (one-shot). |
| `graft_arm_open_folder` | Arm the next `OpenFolderDialog.ShowDialog` seam to return a folder path (one-shot). |
| `graft_arm_open_folder_cancel` | Arm the next `OpenFolderDialog.ShowDialog` seam as cancel (one-shot). |
| `graft_arm_message_box` | Arm the next `MessageBox.Show` call to return `None`, `OK`, `Cancel`, `Yes`, or `No` (one-shot). |
| `graft_get_last_message_box` | Return text, caption, button, and icon from the most recent intercepted `MessageBox.Show` call. |
| `graft_get_dialog_arms` | Return whether OpenFile, SaveFile, OpenFolder, or MessageBox seams have pending unconsumed arms. |

### Waits and expectations

| Tool | Description |
| --- | --- |
| `graft_wait_for` | Wait until an element is present. |
| `graft_wait_for_transient` | Wait for a transient element to appear and optionally disappear. |
| `graft_wait_for_stable` | Wait until element bounds stabilize across consecutive frames and optionally check occlusion. |
| `graft_expect_name` | Expect an element tree name. |
| `graft_expect_name_contains` | Expect an element tree name to contain a substring. |
| `graft_expect_name_matches` | Expect an element tree name to match a .NET regular expression. |
| `graft_expect_value` | Expect an element tree value. |
| `graft_expect_selected` | Expect an element selected state. |
| `graft_expect_expanded` | Expect an element expanded state. |
| `graft_expect_checked` | Expect an element checked state. |
| `graft_expect_enabled` | Expect an element enabled state. |
| `graft_expect_visible` | Expect an element visible state. |
| `graft_expect_focused` | Expect an element to be focused. |
| `graft_expect_tooltip` | Expect an element open ToolTip text. |
| `graft_expect_gone` | Wait until an element is gone or not visible. |
| `graft_expect_count` | Wait until the number of matching elements equals `count`. |

### Screenshots and diffs

| Tool | Description |
| --- | --- |
| `graft_screenshot` | Capture a window or element as PNG, SVG overlay, or baked PNG with optional annotations, crop, canvas padding, and sidecar JSON. |
| `graft_expect_screenshot` | Capture a window or element and compare it pixel-by-pixel against a baseline PNG. |

### Deterministic clock

| Tool | Description |
| --- | --- |
| `graft_set_fixed_time` | Pin the registered `GraftClock` (`TimeProvider`) to an ISO-8601 UTC timestamp. |
| `graft_advance_time` | Advance the registered `GraftClock` (`TimeProvider`) by `deltaMs` milliseconds. |
