# Test dialogs, windows, and grids

In this tutorial, you test OS file, folder, and message box dialogs without native popups blocking execution, drive a modal WPF window, and edit a virtualized `DataGrid` by row content.

These examples assume an instrumented app under test with dialog triggers (`ExportCsvButton`, `ImportCsvButton`, `SelectWorkspaceButton`, `ClearDatasetButton`), a modal settings window (`OpenSettingsButton`, `SettingsWindow`, `DisplayNameBox`, `SettingsSaveButton`), a `DatasetGrid` with `Id`, `Label`, and `Notes` columns, and a `StatusText` label. Complete [Test your first WPF app](test-your-first-wpf-app.md) first if you do not have an instrumented app yet.

## 1. Arm save and open file dialogs

Before triggering a button that opens `SaveFileDialog` or `OpenFileDialog`, arm the expected result on the active `GraftSession` (`app`). Use `InvokeOpeningWindowAsync(waitForNewWindow: false)` so the call returns after queuing `BeginInvoke` instead of blocking on a dialog seam.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#dialog-open-save-arms -->
```csharp
await app.ArmSaveFileCancelAsync();
await app.GetByAutomationId("ExportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
await app.GetByAutomationId("StatusText").ExpectNameAsync("ExportCancelled");
await app.ExpectDialogConsumedAsync();

await app.ArmSaveFileAsync(exportPath);
await app.GetByAutomationId("ExportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
await app.GetByAutomationId("StatusText").ExpectNameAsync($"ExportDone:{exportPath}");

await app.ArmOpenFileAsync([firstCsvPath, secondCsvPath]);
await app.GetByAutomationId("ImportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
await app.ExpectDialogConsumedAsync();
```

Each dialog arm is one-shot and clears as soon as the app calls the dialog. `ArmOpenFileAsync` accepts a single path or a list of paths for `Multiselect` dialogs.

Run the test step. You should see `StatusText` change to `ExportCancelled`, then `ExportDone:<exportPath>`, and `ExpectDialogConsumedAsync` should return without throwing because no arm remains pending. See [Instrumentation API](../reference/instrumentation-api.md) for how `WpfGraft.Use()` installs the built-in Harmony dialog patches.

## 2. Arm folder pickers and message boxes

Folder pickers and `MessageBox.Show` calls follow the same arm-then-invoke sequence. After triggering a `MessageBox.Show` seam, read `GetLastMessageBoxAsync` to assert the text or caption the app displayed.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#dialog-folder-and-messagebox -->
```csharp
await app.ArmOpenFolderAsync(workspacePath);
await app.GetByAutomationId("SelectWorkspaceButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
await app.ExpectDialogConsumedAsync();

await app.ArmMessageBoxAsync("No");
await app.GetByAutomationId("ClearDatasetButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
var captured = await app.GetLastMessageBoxAsync();
Console.WriteLine($"{captured?.Caption}: {captured?.Text}");
await app.GetByAutomationId("StatusText").ExpectNameAsync("ClearCancelled");
await app.ExpectDialogConsumedAsync();
```

`ArmMessageBoxAsync` accepts `None`, `OK`, `Cancel`, `Yes`, or `No`.

Run the test step. You should see the captured caption and message text written to standard output, `StatusText` equal to `ClearCancelled`, and zero pending dialog arms when `ExpectDialogConsumedAsync` finishes.

## 3. Drive a modal WPF window

When a button calls `ShowDialog()` on a WPF `Window`, a plain `InvokeAsync()` can wait until the modal closes. Call `InvokeOpeningWindowAsync()` with its default `waitForNewWindow: true` to queue the click via `BeginInvoke`, wait for the new window, and switch the session target to it.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#window-modal-switch -->
```csharp
var settings = await app.GetByAutomationId("OpenSettingsButton").InvokeOpeningWindowAsync();
await app.GetByAutomationId("DisplayNameBox").SetValueAsync("Release Check");
await app.GetByAutomationId("SettingsSaveButton").InvokeAsync();
await app.WaitForWindowClosedAsync(automationId: settings?.AutomationId ?? "SettingsWindow");

var windows = await app.ListWindowsAsync();
await app.SwitchToWindowAsync(windows.Windows[0].WindowId);
await app.GetByAutomationId("StatusText").ExpectNameAsync("SettingsSaved");
```

`WaitForWindowClosedAsync` polls until no open window matches the given `automationId` or `title`. Calling `SwitchToWindowAsync` resets the target back to the main window and clears the tree-diff baseline for that window.

Run the test step. You should see the settings window open, accept `Release Check`, close after `SettingsSaveButton` is clicked, and leave `StatusText` at `SettingsSaved` on the main window. See [Core API](../reference/core-api.md) for `WaitForWindowAsync`, `ResizeWindowAsync`, `MoveWindowAsync`, and `SetWindowStateAsync`.

## 4. Edit and verify a virtualized `DataGrid`

Use `DataGridRowCondition` instead of a numeric row index when rows can scroll, sort, or virtualize. Pass the column header name and the expected cell display text (or add `"contains"` as the third argument for substring matching).

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#datagrid-virtualized-crud -->
```csharp
var grid = app.GetByAutomationId("DatasetGrid");
var targetRow = new DataGridRowCondition("Label", "Sample-0005");

var before = await grid.GetCellTextAsync(targetRow, "Label");
await grid.SetCellValueAsync(targetRow, "Notes", "Reviewed");
await grid.ExpectCellTextAsync(targetRow, "Notes", "Reviewed");
await grid.SelectCellAsync(targetRow, "Label");
await grid.SelectRowAsync("Label", "Sample-0005");

await grid.ClickColumnHeaderAsync("Id");
await grid.AddRowAsync();
await grid.SelectManyAsync([0, 1]);
await grid.DeleteSelectedRowsAsync();
Console.WriteLine($"Original label: {before}");
```

`GetCellTextAsync`, `SetCellValueAsync`, `SelectCellAsync`, and `ExpectCellTextAsync` all accept `DataGridRowCondition` and column header keys. `SelectManyAsync` replaces the current multi-selection with the given zero-based indexes (passing an empty list clears selection).

Run the test step. You should see `Original label: Sample-0005` in the test output, the `Notes` cell updated to `Reviewed`, the grid sorted by `Id`, one row added, and the first two rows deleted. See [Core API](../reference/core-api.md) for all `ElementQuery` `DataGrid` overloads.

## Next steps

Continue to [Run declarative scenarios and MCP](run-declarative-scenarios-and-mcp.md) to express the same workflow in JSON and expose it to MCP clients.
