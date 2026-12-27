# ダイアログ、ウィンドウ、グリッドをテストする

このチュートリアルでは、OS のファイル・フォルダー・メッセージボックスダイアログをネイティブポップアップで止めずにテストする方法と、モーダルな WPF ウィンドウ、仮想化 `DataGrid` の行内容ベースでの編集手順を扱います。

以下の例は、計装済みの対象アプリに次の要素がある前提です。

- ダイアログ起動ボタン: `ExportCsvButton`、`ImportCsvButton`、`SelectWorkspaceButton`、`ClearDatasetButton`
- モーダル設定ウィンドウ: `OpenSettingsButton`、`SettingsWindow`、`DisplayNameBox`、`SettingsSaveButton`
- `DatasetGrid`（列: `Id`、`Label`、`Notes`）
- ステータスラベル: `StatusText`

まだ計装済みアプリを用意していない場合は、先に[最初の WPF アプリをテストする](test-your-first-wpf-app.md)を完了してください。

## 1. 保存・開くファイルダイアログを事前予約する

`SaveFileDialog` や `OpenFileDialog` を開くボタンを押す前に、アクティブな `GraftSession`（`app`）へ期待する結果を予約（arm）します。ダイアログの継ぎ目でブロックされないよう、クリックは `BeginInvoke` でキューに入れてすぐ戻る `InvokeOpeningWindowAsync(waitForNewWindow: false)` を使ってください。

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

ダイアログの予約は 1 回限りで、アプリがダイアログを呼び出した時点で自動消費されます。`ArmOpenFileAsync` は単一パスだけでなく、`Multiselect` ダイアログ向けにパスのリストも受け付けます。

この手順を実行すると、`StatusText` が `ExportCancelled`、次に `ExportDone:<exportPath>` と遷移し、未消費の予約が残っていないため `ExpectDialogConsumedAsync` が例外なく戻ります。`WpfGraft.Use()` が組み込みの Harmony ダイアログパッチを導入する仕組みは[Instrumentation API](../reference/instrumentation-api.md)を参照してください。

## 2. フォルダー選択とメッセージボックスを事前予約する

フォルダーピッカーや `MessageBox.Show` も同じ「予約してから呼び出す」手順で扱います。`MessageBox.Show` の呼び出し後に `GetLastMessageBoxAsync` を読むと、アプリが表示しようとしたキャプションや本文を検証できます。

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

`ArmMessageBoxAsync` は `None`、`OK`、`Cancel`、`Yes`、`No` を受け付けます。

実行すると、取得したキャプションと本文が標準出力に表示され、`StatusText` は `ClearCancelled` になります。未消費のダイアログ予約は 0 件なので、`ExpectDialogConsumedAsync` も成功します。

## 3. モーダルな WPF ウィンドウを操作する

ボタンが WPF の `Window` に対して `ShowDialog()` を呼ぶ場合、通常の `InvokeAsync()` ではモーダルが閉じるまで待機してしまうことがあります。既定の `waitForNewWindow: true` で `InvokeOpeningWindowAsync()` を呼ぶと、`BeginInvoke` でクリックをキューに入れ、新しいウィンドウが開くのを待ってからセッションの操作対象を切り替えます。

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

`WaitForWindowClosedAsync` は、指定した `automationId` または `title` に一致するウィンドウが閉じるまでポーリングします。`SwitchToWindowAsync` で操作対象をメインウィンドウへ戻すと、そのウィンドウ向けのツリー差分ベースラインもクリアされます。

実行すると、設定ウィンドウが開いて `Release Check` が入力され、`SettingsSaveButton` クリック後にウィンドウが閉じます。最終的にメインウィンドウの `StatusText` は `SettingsSaved` になります。`WaitForWindowAsync`、`ResizeWindowAsync`、`MoveWindowAsync`、`SetWindowStateAsync` の詳細は[Core API](../reference/core-api.md)を参照してください。

## 4. 仮想化 `DataGrid` を編集・検証する

スクロール、ソート、仮想化が起きる `DataGrid` では、数値の行インデックスではなく `DataGridRowCondition` を使って行を特定します。列ヘッダー名と期待するセル表示文字列を渡し、部分一致にしたい場合は第 3 引数に `"contains"` を指定します。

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

`GetCellTextAsync`、`SetCellValueAsync`、`SelectCellAsync`、`ExpectCellTextAsync` はいずれも `DataGridRowCondition` と列ヘッダーキーを受け付けます。`SelectManyAsync` は指定した 0 始まりのインデックスで複数選択を置き換え、空のリストを渡すと選択を解除します。

実行すると、テスト出力に `Original label: Sample-0005` が表示され、`Notes` セルが `Reviewed` に更新されたあと、`Id` 列でソート・1 行追加・先頭 2 行の削除まで実行されます。`ElementQuery` の `DataGrid` 向けオーバーロード一覧は[Core API](../reference/core-api.md)を参照してください。

## 次のステップ

次は[宣言的なシナリオと MCP を実行する](run-declarative-scenarios-and-mcp.md)に進み、同じワークフローを JSON で表現して MCP クライアントへ公開しましょう。
