# コントロール操作と入力を扱う

WPF コントロールは可能な限りネイティブ操作で駆動し、目的に合った入力モードでテキストを入れます。機密情報のマスク、ポインター操作やドラッグ、コントロール状態のアサーションまでまとめて扱います。

## コントロールの実行・トグル・展開・折りたたみ

`ElementQuery` の意味的な操作メソッドを使います。いずれも要素が表示され、有効になるまで待ってから実行されます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#invoke-and-toggle -->
```csharp
await app.GetByAutomationId("RunButton").InvokeAsync();
await app.GetByAutomationId("AutoSaveCheck").ToggleAsync();
await app.GetByAutomationId("DetailsExpander").ExpandAsync();
await app.GetByAutomationId("DetailsExpander").CollapseAsync();
```

操作によってモーダル WPF ウィンドウ（`ShowDialog`）が開く場合は、UI ディスパッチャーが要求をブロックしないよう、`InvokeAsync` の代わりに `InvokeOpeningWindowAsync` を使ってください。詳しくは [ウィンドウ・ポップアップ・OS ダイアログを扱う](handle-windows-popups-and-os-dialogs.md) を参照してください。

## テキストとキーボードコードを入力する

対象アプリに観測させたい挙動に応じて、入力メソッドを選びます。

- `SetValueAsync` は値を即座に丸ごと置き換えます（`TextBox` を空にするには `""` を渡します）。
- `SendKeysAsync` はキーコード解析なしでリテラル文字列をそのまま入力します。
- `TypeHumanAsync` は文字間に待機を入れながら Unicode スカラーを 1 文字ずつ入力します。デバウンス付き検索ボックスやキー入力ハンドラーを文字ごとに走らせたいときに使います。
- `PasteAsync` は `SendInput` を使わずクリップボード経由で貼り付けます（既定で元のクリップボード内容を復元します）。
- `PressAsync` は `Control+A` や `Delete` のようなキーコード文字列を 1 回送信します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#text-input-modes -->
```csharp
await app.GetByAutomationId("NameInput").SetValueAsync("Ada Lovelace");
await app.GetByAutomationId("SearchBox").SendKeysAsync("report");
await app.GetByAutomationId("SearchBox").TypeHumanAsync("draft", TimeSpan.FromMilliseconds(40));
await app.GetByAutomationId("NotesBox").PasteAsync("Line 1\nLine 2", new PasteOptions { RestoreClipboard = true });
await app.GetByAutomationId("NameInput").PressAsync("Control+A");
```

`TypeHumanAsync` は要求スレッド側で待機するため、文字と文字のあいだも WPF ディスパッチャーはデバウンスタイマーに応答し続けます。

## 機密入力をマスクする

トークン、API キー、個人情報などを入力するときは `redact: true`（または `PasteOptions.Redact = true`）を渡します。ログ、タイムライン、失敗レポートには平文ではなく `[redacted]` が記録されます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#redact-secrets -->
```csharp
await app.GetByAutomationId("ApiKeyInput").SetValueAsync(apiKey, redact: true);
await app.GetByAutomationId("TokenInput").SendKeysAsync(apiKey, redact: true);
await app.GetByAutomationId("SecretNote").PasteAsync(apiKey, new PasteOptions { Redact = true });
```

`PasswordBox` への入力は、`redact` が `false` でも自動でマスクされます。

## `Slider` の値を設定する

`Slider` には、インバリアントカルチャの数値文字列を `SetValueAsync` へ渡します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#slider-value -->
```csharp
await app.GetByAutomationId("VolumeSlider").SetValueAsync("72.5");
await app.GetByAutomationId("VolumeSlider").ExpectValueAsync("72.5");
```

## ポインタークリック・ホイール・ドラッグを使う

ポインター系メソッド（`DoubleClickAsync`、`HoverAsync`、`RightClickAsync`、`ClickAtAsync`、`WheelAsync`、`DragAsync`）は `SendInput` で実際のカーソルを動かします。別ウィンドウにフォーカスやカーソルを奪われないよう、`SendInput` を使うテストはテストアセンブリ単位で順次実行（`dotnet test -m:1`）してください。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#pointer-and-drag -->
```csharp
await app.GetByAutomationId("TargetCard").HoverAsync();
await app.GetByAutomationId("TargetCard").RightClickAsync();
await app.GetByAutomationId("TargetCard").DoubleClickAsync();
await app.GetByAutomationId("Canvas").ClickAtAsync(40, 24);
await app.GetByAutomationId("ScrollArea").WheelAsync(-120);
await app.GetByAutomationId("SourceTile").DragAsync("DropZone");
await app.GetByAutomationId("SliderTrack").DragAsync(DragOptions.ByRatio(0.1, 0.5, 0.8, 0.5));
```

- `WheelAsync` の正の値は奥方向、負の値は手前方向へのスクロールです（通常は `120` の倍数）。
- 開始座標・終了座標、マウスボタン、修飾キーの指定には `DragOptions.ByCenterOffset`、`DragOptions.ByTopLeft`、`DragOptions.ByRatio` を使います。

## イージング付きポインター移動を使う

ドラッグのしきい値やホバーアニメーション、途中のポインター移動イベントを必要とするカスタムジェスチャートラッカーを試す場合は、`HumanMouseOptions` を受け取るメソッドを使います。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#human-paced-pointer -->
```csharp
var motion = new HumanMouseOptions { Easing = MouseEasings.EaseInOut, Curvature = 0.15 };
await app.GetByAutomationId("SubmitButton").ClickHumanAsync(durationMs: 250, button: MouseButtons.Left, pressMs: 50, options: motion);
await app.GetByAutomationId("SourceTile").DragHumanAsync("DropZone", durationMs: 300, moveDurationMs: 120, holdMs: 40, options: motion);
await app.GetByAutomationId("Feed").WheelHumanAsync(delta: -360, steps: 6, intervalMs: 40);
```

直線的に動かしたいときは `Curvature` に `0` を設定します。等速移動にするには `Easing` を `MouseEasings.Linear` に切り替えます。

## 項目・メニュー・ツリー・ファイルドロップを操作する

アイテムコントロール、メニュー、ツリー、ファイルドロップ領域には専用メソッドを使います。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#selection-menu-tree-drop -->
```csharp
await app.GetByAutomationId("FormatCombo").SelectAsync("JSON");
await app.GetByAutomationId("FormatCombo").SelectAsync(0);
await app.GetByAutomationId("TagList").SelectManyAsync([0, 2]);
await app.GetByAutomationId("MainMenu").SelectMenuAsync("FileMenu/ExportItem");
await app.GetByAutomationId("ProjectTree").SelectTreeAsync("RootNode/SrcNode/ProgramNode");
await app.GetByAutomationId("DropPanel").DropFilesAsync([filePath]);
```

- `SelectMenuAsync` と `SelectTreeAsync` は、ルートの `Menu`、`ContextMenu`、`TreeView` の配下から始まるスラッシュ区切りの自動化 ID パスを受け取ります。
- `DropFilesAsync` は `DataFormats.FileDrop` 付きの WPF ルーティングドラッグ＆ドロップイベントを発生させます。対象要素またはビジュアル上の祖先に `AllowDrop="True"` が設定されていない場合、Graft はコード `element.notActionable` の `GraftException` をスローします。

## コントロール状態をアサートする

`GetTextAsync` で読んでユニットテストのアサートに渡す代わりに、ポーリング付きの期待メソッドを使ってください。各期待メソッドは条件が満たされるか `ExpectTimeout` を過ぎるまでポーリングします。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#assert-control-state -->
```csharp
await app.GetByAutomationId("AutoSaveCheck").ExpectCheckedAsync(true);
await app.GetByAutomationId("FormatCombo").ExpectNameAsync("JSON");
await app.GetByAutomationId("StatusLabel").ExpectNameContainsAsync("Saved");
await app.GetByAutomationId("StatusLabel").ExpectNameMatchesAsync(@"^Saved \d+ items$");
await app.GetByAutomationId("NameInput").ExpectFocusedAsync();
await app.GetByAutomationId("DetailsExpander").ExpectExpandedAsync(true);
```

## 関連リファレンス

- [Core API](../reference/core-api.md) では、`ElementQuery`、`DragOptions`、`HumanMouseOptions`、`PasteOptions` の全メンバーを一覧にしています。
- [Protocol and error codes](../reference/protocol-and-error-codes.md) では、`element.notActionable`、`expect.failed`、`action.timeout` を説明しています。
