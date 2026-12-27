# DataGrid と仮想化リストを扱う

`DataGrid` の行の読み取り・編集・選択・ソート・追加/削除を安定して行います。仮想化リストでは、スクロールバーを手でドラッグせず画面外のコンテナーを実体化させます。

## インデックスとヘッダーで `DataGrid` セルを指定する

列の並び替えが起きうる場合は、数値の列インデックスではなく `columnKey`（列ヘッダー文字列）を使ってください。`row` インデックスは `column` と `columnKey` のどちらとも組み合わせられます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#datagrid-by-index -->
```csharp
var grid = app.GetByAutomationId("OrdersGrid");
string status = await grid.GetCellTextAsync(row: 0, columnKey: "Status");
await grid.SetCellValueAsync(row: 0, column: 2, value: "Approved");
await grid.SelectCellAsync(row: 0, columnKey: "OrderId");
await grid.ExpectCellTextAsync(row: 0, columnKey: "Status", expectedText: "Approved");
```

`CheckBox` 列では、`SetCellValueAsync` に `"True"` または `"False"` を渡します。`GetCellTextAsync` は `GridView` を使う `ListView` にも対応しています。

機密値を書き込むときは `SetCellValueAsync` に `redact: true` を渡し、ログ・タイムライン・失敗レポートで入力値をマスクしてください。

## セル文字列で `DataGrid` の行を特定する

`DataGrid` をソート・フィルター・仮想化すると行インデックスがずれるため、`DataGridRowCondition` で列ヘッダーと表示文字列を指定して行を探します。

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

- `DataGridRowMatchModes.Exact`（`"exact"`）は既定の順序付き（ordinal）完全一致モードで、空文字列も指定できます。
- `DataGridRowMatchModes.Contains`（`"contains"`）では空でない文字列が必要です。

## 列のソートと行の追加・削除を行う

グリッド単位のコマンドで、ソートヘッダーのクリック、新規行の追加、選択行の削除が行えます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#datagrid-sort-and-crud -->
```csharp
var editableGrid = app.GetByAutomationId("OrdersGrid");
await editableGrid.ClickColumnHeaderAsync("Total");
await editableGrid.AddRowAsync();
await editableGrid.SelectRowAsync("OrderId", "ORD-1042");
await editableGrid.DeleteSelectedRowsAsync();
```

`AddRowAsync` と `DeleteSelectedRowsAsync` を呼ぶ前に、`DataGrid` が次の条件を満たしていることを確認してください。

- `IsReadOnly` が `false` であること。
- `AddRowAsync` では `CanUserAddRows` が `true`、`DeleteSelectedRowsAsync` では `CanUserDeleteRows` が `true` であること。
- `ItemsSource` が `IEditableCollectionView`、または変更可能な固定長でない `IList` であること（`DeleteSelectedRowsAsync` では変更可能な `IList` を包むコレクションビューも受け付けます）。
- `DeleteSelectedRowsAsync` ではデータ行が 1 行以上選択されていること。`CollectionView.NewItemPlaceholder` は削除できません。

## 仮想化リストの項目を実体化して選択する

仮想化された `ListBox`、`ListView`、`ComboBox`、`DataGrid`、`ItemsControl` では、画面外にあるコンテナーはスクロールされるまでビジュアルツリーに存在しません。`ScrollIntoViewAsync(index)` を呼ぶと項目が実体化され、`ElementIdentity` が返ります。`SelectAsync(index)` を直接呼ぶだけでも自動でスクロール・実体化が行われます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#virtualized-scroll-and-select -->
```csharp
var list = app.GetByAutomationId("LargeItemsList");
ElementIdentity item = await list.ScrollIntoViewAsync(250);
await list.SelectAsync(250);
await app.GetByAutomationId(item.AutomationId).ExpectSelectedAsync(true);
```

## 複数選択を置き換える・解除する

`ListBox` や `DataGrid` の選択全体を 0 始まりのインデックス一覧で置き換えるには `SelectManyAsync` を使います（画面外の項目も自動で実体化されます）。空リストを渡すと選択が解除されます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#virtualized-multiselect -->
```csharp
var multiList = app.GetByAutomationId("LargeItemsList");
await multiList.SelectManyAsync([0, 50, 250]);
await multiList.SelectManyAsync([]);
```

## 関連リファレンス

- [Core API](../reference/core-api.md) では、`ElementQuery` の DataGrid 操作、スクロール、選択、`DataGridRowCondition` の全メンバーを一覧にしています。
- [Protocol and error codes](../reference/protocol-and-error-codes.md) では、`element.notFound`、`element.ambiguous`、`element.notActionable` を説明しています。
