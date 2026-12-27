# Work with DataGrid and virtualized lists

Read, edit, select, sort, and mutate `DataGrid` rows reliably, and realize off-screen containers in virtualized lists without manual scrollbar dragging.

## Address `DataGrid` cells by index and header

Prefer `columnKey` (the column header text) over numeric column indexes when columns may be reordered. You can mix `row` index with either `column` or `columnKey`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#datagrid-by-index -->
```csharp
var grid = app.GetByAutomationId("OrdersGrid");
string status = await grid.GetCellTextAsync(row: 0, columnKey: "Status");
await grid.SetCellValueAsync(row: 0, column: 2, value: "Approved");
await grid.SelectCellAsync(row: 0, columnKey: "OrderId");
await grid.ExpectCellTextAsync(row: 0, columnKey: "Status", expectedText: "Approved");
```

For `CheckBox` columns, pass `"True"` or `"False"` to `SetCellValueAsync`. `GetCellTextAsync` also supports `ListView` controls that use a `GridView`.

Pass `redact: true` to `SetCellValueAsync` when writing sensitive values so logs, timelines, and failure reports mask the input.

## Match `DataGrid` rows by cell text

Row indexes shift when sorting, filtering, or virtualizing a `DataGrid`. Pass a `DataGridRowCondition` to locate the target row by column header and display text instead.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#datagrid-by-condition -->
```csharp
var ordersGrid = app.GetByAutomationId("OrdersGrid");
var rowMatch = new DataGridRowCondition("OrderId", "ORD-1042");
string total = await ordersGrid.GetCellTextAsync(rowMatch, "Total");
await ordersGrid.SetCellValueAsync(rowMatch, "Approved", "True");
await ordersGrid.SelectCellAsync(rowMatch, "Status");
await ordersGrid.ExpectCellTextAsync(rowMatch, "Approved", "True");

var partialMatch = new DataGridRowCondition("Customer", "Northwind", DataGridRowMatchModes.Contains);
await ordersGrid.SelectRowAsync("Customer", "Northwind", DataGridRowMatchModes.Contains);
string matchedStatus = await ordersGrid.GetCellTextAsync(partialMatch, "Status");
```

- `DataGridRowMatchModes.Exact` (`"exact"`) is the default ordinal match mode and allows an empty string.
- `DataGridRowMatchModes.Contains` (`"contains"`) requires a non-empty value.

## Sort columns and add or delete rows

Use the grid-level commands to click a sort header, append a new row, or remove selected rows.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#datagrid-sort-and-crud -->
```csharp
var editableGrid = app.GetByAutomationId("OrdersGrid");
await editableGrid.ClickColumnHeaderAsync("Total");
await editableGrid.AddRowAsync();
await editableGrid.SelectRowAsync("OrderId", "ORD-1042");
await editableGrid.DeleteSelectedRowsAsync();
```

Meet these `DataGrid` requirements before calling `AddRowAsync` or `DeleteSelectedRowsAsync`:

- `IsReadOnly` must be `false`.
- `CanUserAddRows` must be `true` for `AddRowAsync`, and `CanUserDeleteRows` must be `true` for `DeleteSelectedRowsAsync`.
- `ItemsSource` must be an `IEditableCollectionView` or a mutable, non-fixed-size `IList` (for `DeleteSelectedRowsAsync`, a collection view over a mutable `IList` is also accepted).
- `DeleteSelectedRowsAsync` requires at least one selected data row; `CollectionView.NewItemPlaceholder` cannot be deleted.

## Realize and select items in virtualized lists

Virtualized `ListBox`, `ListView`, `ComboBox`, `DataGrid`, and `ItemsControl` containers do not exist in the visual tree until scrolled into view. Call `ScrollIntoViewAsync(index)` to realize the item and return its `ElementIdentity`, or call `SelectAsync(index)` directly (which scrolls and realizes the item automatically).

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#virtualized-scroll-and-select -->
```csharp
var list = app.GetByAutomationId("LargeItemsList");
ElementIdentity item = await list.ScrollIntoViewAsync(250);
await list.SelectAsync(250);
await app.GetByAutomationId(item.AutomationId).ExpectSelectedAsync(true);
```

## Replace or clear multi-selection

Use `SelectManyAsync` on a `ListBox` or `DataGrid` to replace the entire selection with the given zero-based indexes (realizing off-screen items automatically). Pass an empty list to clear the selection.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#virtualized-multiselect -->
```csharp
var multiList = app.GetByAutomationId("LargeItemsList");
await multiList.SelectManyAsync([0, 50, 250]);
await multiList.SelectManyAsync([]);
```

## Related reference

- [Core API](../reference/core-api.md) lists all `ElementQuery` DataGrid, scrolling, selection, and `DataGridRowCondition` members.
- [Protocol and error codes](../reference/protocol-and-error-codes.md) documents `element.notFound`, `element.ambiguous`, and `element.notActionable`.
