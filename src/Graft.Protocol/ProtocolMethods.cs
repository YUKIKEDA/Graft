namespace Graft.Protocol;

/// <summary>
/// Wire <c>method</c> names used in request envelopes (camelCase).
/// </summary>
public static class ProtocolMethods
{
    /// <summary>
    /// Establishes a session: protocol version must match and <c>params.token</c> must equal
    /// <c>GRAFT_CONNECT_TOKEN</c>.
    /// </summary>
    public const string Handshake = "handshake";

    /// <summary>
    /// Returns the UI visual tree for the current target window.
    /// </summary>
    public const string GetTree = "getTree";

    /// <summary>
    /// Lists open windows with session-local <c>windowId</c> values.
    /// </summary>
    public const string ListWindows = "listWindows";

    /// <summary>
    /// Switches the agent target window via <c>params.windowId</c>.
    /// </summary>
    public const string SwitchWindow = "switchWindow";

    /// <summary>
    /// Performs best-effort activation on a window via optional <c>params.windowId</c> (defaults to the current target window).
    /// </summary>
    public const string ActivateWindow = "activateWindow";

    /// <summary>
    /// Resizes a window in device-independent pixels via <c>params.width</c>, <c>params.height</c>, and optional <c>params.windowId</c>.
    /// </summary>
    public const string ResizeWindow = "resizeWindow";

    /// <summary>
    /// Moves a window in device-independent pixels via <c>params.left</c>, <c>params.top</c>, and optional <c>params.windowId</c>.
    /// </summary>
    public const string MoveWindow = "moveWindow";

    /// <summary>
    /// Changes a window's state via <c>params.state</c> (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>) and optional <c>params.windowId</c>.
    /// </summary>
    public const string SetWindowState = "setWindowState";

    /// <summary>
    /// Begins an invoke that may open a window (non-blocking on the UI thread).
    /// </summary>
    public const string InvokeOpeningWindow = "invokeOpeningWindow";

    /// <summary>
    /// Captures a window or element screenshot: JSON meta result followed by a raw PNG frame.
    /// Optional <c>params.automationId</c> / <c>params.runtimeId</c> clip to that element.
    /// </summary>
    public const string Screenshot = "screenshot";

    /// <summary>
    /// Invokes an element (e.g. button click) selected by <c>params.automationId</c>.
    /// </summary>
    public const string Invoke = "invoke";

    /// <summary>
    /// Right-clicks an element selected by <c>params.automationId</c> (SendInput).
    /// </summary>
    public const string RightClick = "rightClick";

    /// <summary>
    /// Double-clicks an element selected by <c>params.automationId</c> (SendInput).
    /// </summary>
    public const string DoubleClick = "doubleClick";

    /// <summary>
    /// Moves the cursor over an element selected by <c>params.automationId</c> (SendInput).
    /// </summary>
    public const string Hover = "hover";

    /// <summary>
    /// Drags from <c>params.automationId</c> to <c>params.toAutomationId</c> (SendInput).
    /// </summary>
    public const string Drag = "drag";

    /// <summary>
    /// Left-clicks at clickable point + DIP offsets via <c>params.automationId</c>, <c>offsetX</c>, <c>offsetY</c>.
    /// </summary>
    public const string ClickAt = "clickAt";

    /// <summary>
    /// Scrolls the mouse wheel over <c>params.automationId</c> by <c>params.delta</c> (SendInput).
    /// </summary>
    public const string Wheel = "wheel";

    /// <summary>
    /// Moves the cursor to an element along a deterministic eased trajectory (SendInput).
    /// </summary>
    public const string MoveHuman = "moveHuman";

    /// <summary>
    /// Moves the cursor to an element along a deterministic eased trajectory and clicks (SendInput).
    /// </summary>
    public const string ClickHuman = "clickHuman";

    /// <summary>
    /// Moves the cursor to an element along a deterministic eased trajectory and double-clicks (SendInput).
    /// </summary>
    public const string DoubleClickHuman = "doubleClickHuman";

    /// <summary>
    /// Drags from source to drop target along a deterministic eased trajectory (SendInput).
    /// </summary>
    public const string DragHuman = "dragHuman";

    /// <summary>
    /// Scrolls the mouse wheel over an element in paced steps (SendInput).
    /// </summary>
    public const string WheelHuman = "wheelHuman";

    /// <summary>
    /// Waits until an element's bounding box stabilizes and optionally verifies hit-test occlusion.
    /// </summary>
    public const string WaitForStable = "waitForStable";

    /// <summary>
    /// Renders a non-hit-testable adorner highlight around an element.
    /// </summary>
    public const string Highlight = "highlight";

    /// <summary>
    /// Removes all active adorner highlights.
    /// </summary>
    public const string ClearHighlight = "clearHighlight";

    /// <summary>
    /// Simulates a WPF file drag-and-drop operation (<c>DataFormats.FileDrop</c>) onto a drop target.
    /// </summary>
    public const string DropFiles = "dropFiles";

    /// <summary>
    /// Replaces an element's value (e.g. TextBox) via <c>params.automationId</c> and <c>params.value</c>.
    /// </summary>
    public const string SetValue = "setValue";

    /// <summary>
    /// Toggles an element (e.g. CheckBox) selected by <c>params.automationId</c>.
    /// </summary>
    public const string Toggle = "toggle";

    /// <summary>
    /// Types literal text into a focused element via <c>params.automationId</c> and <c>params.text</c>.
    /// </summary>
    public const string SendKeys = "sendKeys";

    /// <summary>
    /// Types literal text one Unicode scalar at a time, waiting <c>params.delayMs</c> between scalars.
    /// </summary>
    public const string TypeHuman = "typeHuman";

    /// <summary>
    /// Presses one keyboard chord on a focused element via <c>params.automationId</c> and <c>params.keys</c>.
    /// </summary>
    public const string PressKeys = "pressKeys";

    /// <summary>
    /// Pastes text into an element via the clipboard without SendInput.
    /// </summary>
    public const string Paste = "paste";

    /// <summary>
    /// Scrolls an element into view. Optional <c>params.index</c> targets a list item.
    /// </summary>
    public const string ScrollIntoView = "scrollIntoView";

    /// <summary>
    /// Selects a single item on a list/combo/tab (<c>params.automationId</c>) by exactly one of
    /// <c>params.index</c> or <c>params.key</c> (display / Automation Name; ordinal).
    /// </summary>
    public const string Select = "select";

    /// <summary>
    /// Replaces multi-selection by <c>params.indexes</c> on a ListBox (<c>params.automationId</c>).
    /// Empty <c>indexes</c> clears selection.
    /// </summary>
    public const string SelectMany = "selectMany";

    /// <summary>
    /// Selects a menu path under <c>params.automationId</c> via slash-separated <c>params.path</c>
    /// (AutomationId segments; Menu or open ContextMenu root).
    /// </summary>
    public const string SelectMenu = "selectMenu";

    /// <summary>
    /// Selects a TreeView path under <c>params.automationId</c> via slash-separated <c>params.path</c>
    /// (AutomationId segments; expands intermediates, selects the leaf).
    /// </summary>
    public const string SelectTree = "selectTree";

    /// <summary>
    /// Expands an element (e.g. TreeViewItem / Expander) by <c>params.automationId</c>.
    /// </summary>
    public const string Expand = "expand";

    /// <summary>
    /// Collapses an element (e.g. TreeViewItem / Expander) by <c>params.automationId</c>.
    /// </summary>
    public const string Collapse = "collapse";

    /// <summary>
    /// Returns DataGrid cell display text via <c>params.automationId</c>, <c>row</c>, <c>column</c>.
    /// </summary>
    public const string GetCellText = "getCellText";

    /// <summary>
    /// Sets a DataGrid Text cell via <c>params.automationId</c>, <c>row</c>, <c>column</c>, <c>value</c>.
    /// </summary>
    public const string SetCellValue = "setCellValue";

    /// <summary>
    /// Selects a single DataGrid cell via <c>params.automationId</c>, <c>row</c>, and
    /// exactly one of <c>column</c> / <c>columnKey</c>.
    /// </summary>
    public const string SelectCell = "selectCell";

    /// <summary>
    /// Selects a DataGrid row by <c>params.columnKey</c> + <c>params.value</c> cell match.
    /// </summary>
    public const string SelectRow = "selectRow";

    /// <summary>
    /// Clicks a DataGrid column header via <c>params.automationId</c> + <c>params.columnKey</c>.
    /// </summary>
    public const string ClickColumnHeader = "clickColumnHeader";

    /// <summary>
    /// Adds a new DataGrid row via <c>params.automationId</c>.
    /// </summary>
    public const string AddRow = "addRow";

    /// <summary>
    /// Deletes selected DataGrid rows via <c>params.automationId</c>.
    /// </summary>
    public const string DeleteSelectedRows = "deleteSelectedRows";

    /// <summary>
    /// Arms the next Graft OpenFile seam response with <c>params.path</c> (OK).
    /// </summary>
    public const string ArmOpenFile = "armOpenFile";

    /// <summary>
    /// Arms the next Graft OpenFile seam response as cancel.
    /// </summary>
    public const string ArmOpenFileCancel = "armOpenFileCancel";

    /// <summary>
    /// Arms the next Graft SaveFile seam response with <c>params.path</c> (OK).
    /// </summary>
    public const string ArmSaveFile = "armSaveFile";

    /// <summary>
    /// Arms the next Graft SaveFile seam response as cancel.
    /// </summary>
    public const string ArmSaveFileCancel = "armSaveFileCancel";

    /// <summary>
    /// Arms the next Graft OpenFolder seam response with <c>params.path</c> (OK).
    /// </summary>
    public const string ArmOpenFolder = "armOpenFolder";

    /// <summary>
    /// Arms the next Graft OpenFolder seam response as cancel.
    /// </summary>
    public const string ArmOpenFolderCancel = "armOpenFolderCancel";

    /// <summary>
    /// Arms the next Graft MessageBox seam with <c>params.result</c> (MessageBoxResult name).
    /// </summary>
    public const string ArmMessageBox = "armMessageBox";

    /// <summary>
    /// Returns the payload captured from the most recent intercepted <c>MessageBox.Show</c> call.
    /// </summary>
    public const string GetLastMessageBox = "getLastMessageBox";

    /// <summary>
    /// Returns the pending arm status of the OpenFile, SaveFile, OpenFolder, and MessageBox test seams without consuming them.
    /// </summary>
    public const string GetDialogArms = "getDialogArms";

    /// <summary>
    /// Returns buffered application-side runtime diagnostics (binding errors and unhandled exceptions).
    /// </summary>
    public const string GetDiagnostics = "getDiagnostics";

    /// <summary>
    /// Clears buffered application-side runtime diagnostics.
    /// </summary>
    public const string ClearDiagnostics = "clearDiagnostics";

    /// <summary>
    /// Pins the app's registered <c>GraftClock</c> to an ISO-8601 UTC timestamp via <c>params.utcTime</c>.
    /// </summary>
    public const string SetFixedTime = "setFixedTime";

    /// <summary>
    /// Advances the app's registered <c>GraftClock</c> by <c>params.deltaMs</c> milliseconds, firing due timers in order.
    /// </summary>
    public const string AdvanceTime = "advanceTime";

    /// <summary>
    /// Resets the app's registered <c>GraftClock</c> back to live system time.
    /// </summary>
    public const string ResetClock = "resetClock";

    /// <summary>
    /// Requests a graceful shutdown of the app under test by scheduling open windows to close on the UI thread.
    /// </summary>
    public const string Shutdown = "shutdown";
}
