# プロトコルとエラーコード

`Graft.Protocol` は、コントローラー（`Graft.Core`）とインプロセスエージェント（`Graft.Instrumentation` および `Graft.Instrumentation.Wpf`）の間で共有する通信契約を定義します。通信は、同一ユーザーの Windows 名前付きパイプ上で、長さプレフィックス付きの UTF-8 JSON フレームを使って行われます。

このページでは、`Graft.Protocol`（`ProtocolVersion.Current` = `1`）でエクスポートされるすべての型、メソッド、プロパティ、定数を一覧にしています。パッケージバージョンと環境設定については、[パッケージと MSBuild](packages-and-msbuild.md) を参照してください。

## ワイヤフレーミング

名前空間 `Graft.Protocol.Framing` は、バイナリの長さプレフィックス付きフレーム I/O と JSON エンベロープのシリアライズを提供します。

### `FrameIO`

各フレームは、4 バイトの符号付きリトルエンディアン整数による長さと、その後に続くペイロードバイト列で構成されます。`screenshot` の場合は、JSON の `ResponseMessage` フレームの直後に、`ScreenshotResult.ByteLength` と一致する長さの生 PNG バイナリフレームが続きます。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `LengthPrefixSize` | `const int` | `4` | リトルエンディアンの長さプレフィックスのバイト数です。 |
| `DefaultMaxPayloadBytes` | `const int` | `16777216` (`16 * 1024 * 1024`) | 既定の最大フレームペイロードサイズ（16 MiB）です。 |
| `WriteAsync` | `static method` | `Task WriteAsync(Stream stream, ReadOnlyMemory<byte> payload, int maxPayloadBytes = DefaultMaxPayloadBytes, CancellationToken cancellationToken = default)` | 長さプレフィックス付きフレームを `stream` に書き込みます。`maxPayloadBytes` が負の場合は `ArgumentOutOfRangeException`、`payload.Length > maxPayloadBytes` の場合は `InvalidOperationException` をスローします。 |
| `ReadAsync` | `static method` | `Task<byte[]> ReadAsync(Stream stream, int maxPayloadBytes = DefaultMaxPayloadBytes, CancellationToken cancellationToken = default)` | `stream` から長さプレフィックス付きフレームを 1 件読み込み、ペイロードバイト列を返します（長さが `0` の場合は空配列）。長さが負または上限超過の場合は `InvalidOperationException`、ストリームが途中で切れた場合は `EndOfStreamException` をスローします。 |

### `JsonMessageCodec`

`JsonMessageCodec` は、`Options` に格納された読み取り専用の `JsonSerializerOptions` インスタンスを使用します。設定は `PropertyNamingPolicy = null`、`DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`、`WriteIndented = false`、`MaxDepth = 256` です。

| メンバー | 種別 | シグネチャ | 説明 |
| --- | --- | --- | --- |
| `Options` | `static readonly field` | `JsonSerializerOptions` | ワイヤ JSON 用の共有読み取り専用シリアライザーオプションです。 |
| `SerializeParams` | `static method` | `JsonElement SerializeParams<T>(T value)` | `Options` を使ってパラメーターオブジェクトを `JsonElement` にシリアライズします。 |
| `EncodeRequest` | `static method` | `byte[] EncodeRequest(RequestMessage message)` | `RequestMessage` を UTF-8 JSON バイト列にエンコードします。 |
| `EncodeResponse` | `static method` | `byte[] EncodeResponse(ResponseMessage message)` | `ResponseMessage` を UTF-8 JSON バイト列にエンコードします。 |
| `DecodeRequest` | `static method` | `RequestMessage DecodeRequest(ReadOnlySpan<byte> utf8Json)` | UTF-8 JSON バイト列から `RequestMessage` をデコードします。デシリアライズ結果が `null` の場合は `InvalidOperationException` をスローします。 |
| `DecodeResponse` | `static method` | `ResponseMessage DecodeResponse(ReadOnlySpan<byte> utf8Json)` | UTF-8 JSON バイト列から `ResponseMessage` をデコードします。デシリアライズ結果が `null` の場合は `InvalidOperationException` をスローします。 |
| `WriteRequestAsync` | `static method` | `Task WriteRequestAsync(Stream stream, RequestMessage message, CancellationToken cancellationToken = default)` | リクエストをエンコードし、長さプレフィックス付きフレームとして書き込みます。 |
| `WriteResponseAsync` | `static method` | `Task WriteResponseAsync(Stream stream, ResponseMessage message, CancellationToken cancellationToken = default)` | レスポンスをエンコードし、長さプレフィックス付きフレームとして書き込みます。 |
| `ReadRequestAsync` | `static method` | `Task<RequestMessage> ReadRequestAsync(Stream stream, CancellationToken cancellationToken = default)` | 長さプレフィックス付きのリクエストフレームを読み込み、デコードします。 |
| `ReadResponseAsync` | `static method` | `Task<ResponseMessage> ReadResponseAsync(Stream stream, CancellationToken cancellationToken = default)` | 長さプレフィックス付きのレスポンスフレームを読み込み、デコードします。 |

## バージョニングとエンベロープ

このセクションのすべての型は、`Graft.Protocol` または `Graft.Protocol.Messages` に属します。

### `ProtocolVersion`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 値 | 説明 |
| --- | --- | --- | --- |
| `Current` | `const int` | `1` | `handshake` 時にコントローラーとエージェントの双方で一致が必要なプロトコルバージョンです。 |

### `RequestMessage`

名前空間 `Graft.Protocol.Messages`。

| プロパティ | 型 | JSON キー | 説明 |
| --- | --- | --- | --- |
| `V` | `int` | `v` | プロトコルバージョン（`ProtocolVersion.Current` と一致する必要があります）。 |
| `Id` | `required string` | `id` | 呼び出し元が割り当てるリクエスト識別子。レスポンスにもそのまま返されます。 |
| `Method` | `required string` | `method` | `ProtocolMethods` に定義されたワイヤメソッド名です。 |
| `Params` | `JsonElement?` | `params` | 任意のメソッド固有 JSON オブジェクトペイロードです。 |

`getTree` のリクエストエンベロープ例です。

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

名前空間 `Graft.Protocol.Messages`。

| プロパティ | 型 | JSON キー | 説明 |
| --- | --- | --- | --- |
| `V` | `int` | `v` | プロトコルバージョンです。 |
| `Id` | `required string` | `id` | 対応する `RequestMessage` からコピーされたリクエスト識別子です。 |
| `Ok` | `bool` | `ok` | 成功時は `true`、`Error` が設定される失敗時は `false` です。 |
| `Result` | `JsonElement?` | `result` | 成功時に返る任意のメソッド固有 JSON 結果オブジェクトです。 |
| `Error` | `ErrorObject?` | `error` | `Ok` が `false` のときのエラーペイロードです。 |

エラーレスポンスエンベロープの例です。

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

名前空間 `Graft.Protocol.Messages`。

| プロパティ | 型 | JSON キー | 説明 |
| --- | --- | --- | --- |
| `Code` | `required string` | `code` | `GraftErrorCodes` に定義された安定したエラーコードです。 |
| `Message` | `required string` | `message` | 人間が読める形式の失敗メッセージです。 |
| `Details` | `JsonElement?` | `details` | 任意の構造化診断 JSON ペイロードです。 |

### `EmptyParams`

名前空間 `Graft.Protocol.Messages`。`EmptyParams` はプロパティを持たない sealed クラスで、パラメーターを受け取らないメソッドに使用されます。

## 環境変数名

### `GraftEnvironmentNames`

名前空間 `Graft.Protocol`。`GraftEnvironmentNames` は、共通のエージェント環境変数名と MSBuild 構成名を保持します。全パッケージの環境変数については、[パッケージと MSBuild](packages-and-msbuild.md) を参照してください。

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `Enable` | `GRAFT_ENABLE` | エージェントが名前付きパイプを開く前に `1` を設定する必要があります。 |
| `PipeName` | `GRAFT_PIPE_NAME` | エージェントが待ち受ける名前付きパイプ名です。 |
| `ConnectToken` | `GRAFT_CONNECT_TOKEN` | `handshake` 時に照合するシークレットトークンです。 |
| `TestConfiguration` | `GraftTest` | `GRAFT_TEST` を定義する MSBuild 構成名です。 |

## エラーコード

### `GraftErrorCodes`

名前空間 `Graft.Protocol`。全 11 個のエラーコードは、ワイヤ上および `Graft.Core` で使われる `public const string` 定数です。

| 定数 | 値 | 意味 |
| --- | --- | --- |
| `HandshakeRejected` | `handshake.rejected` | トークン不一致その他の理由でハンドシェイクが拒否されました。 |
| `ProtocolVersionMismatch` | `protocol.versionMismatch` | クライアントとエージェントのプロトコルバージョンが一致しません。 |
| `ElementNotFound` | `element.notFound` | セレクターに一致する要素がありません。 |
| `ElementAmbiguous` | `element.ambiguous` | セレクターの最高スコアに複数の要素が同率で一致しました。 |
| `ElementNotActionable` | `element.notActionable` | 一致した要素は存在しますが、表示・有効などの操作可能条件を満たしていません。 |
| `ActionTimeout` | `action.timeout` | 操作または待機がタイムアウトしました。 |
| `ActionFailed` | `action.failed` | タイムアウト以外の理由で操作に失敗しました。 |
| `WindowNotFound` | `window.notFound` | 対象ウィンドウが見つかりません。 |
| `PipeDisconnected` | `pipe.disconnected` | 名前付きパイプ接続が閉じられたか、切断されました。 |
| `ExpectFailed` | `expect.failed` | `Graft.Core` 側の待機検証またはアサーションに失敗しました。 |
| `SelectorInvalid` | `selector.invalid` | セレクターの構文、構造、または条件が無効です。 |

## プロトコルメソッドとカタログ

### `ProtocolMethodCatalog`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `ParamTypes` | `static property` | `IReadOnlyDictionary<string, Type>` | `ProtocolMethods` の各ワイヤ文字列（ordinal 比較）を対応するパラメーターメッセージ型へマッピングします。 |

### `ProtocolMethods`

名前空間 `Graft.Protocol`。全 61 個のワイヤメソッド名はキャメルケースの `public const string` 定数で、`ProtocolMethodCatalog.ParamTypes` でパラメーター型と対応付けられています。

| 定数 | ワイヤ値 | パラメーター型 | 説明 |
| --- | --- | --- | --- |
| `Handshake` | `handshake` | `HandshakeParams` | `ProtocolVersion.Current` と `token` を検証してセッションを確立します。 |
| `GetTree` | `getTree` | `GetTreeParams` | 現在の対象ウィンドウのビジュアルツリーを返します。 |
| `ListWindows` | `listWindows` | `EmptyParams` | 開いているウィンドウをセッション固有の `windowId` 付きで一覧表示します。 |
| `SwitchWindow` | `switchWindow` | `WindowIdParams` | 対象ウィンドウを `windowId` に切り替えます。 |
| `ActivateWindow` | `activateWindow` | `WindowIdParams` | `windowId`（または現在の対象ウィンドウ）に対してベストエフォートでアクティブ化を試みます。 |
| `ResizeWindow` | `resizeWindow` | `ResizeWindowParams` | `width`、`height`、任意の `windowId` でウィンドウサイズを DIP 単位で変更します。 |
| `MoveWindow` | `moveWindow` | `MoveWindowParams` | `left`、`top`、任意の `windowId` でウィンドウを DIP 単位で移動します。 |
| `SetWindowState` | `setWindowState` | `SetWindowStateParams` | ウィンドウ状態を `normal`、`minimized`、`maximized` のいずれかに設定します。 |
| `InvokeOpeningWindow` | `invokeOpeningWindow` | `ElementTargetParams` | UI スレッドをブロックせずに、ウィンドウを開き得る要素の実行を開始します。 |
| `Screenshot` | `screenshot` | `ScreenshotParams` | ウィンドウまたは要素のスクリーンショットを JSON メタデータと生 PNG バイナリフレームとしてキャプチャします。 |
| `Invoke` | `invoke` | `ElementTargetParams` | ボタンなどの要素を実行します。 |
| `RightClick` | `rightClick` | `ElementTargetParams` | `SendInput` で要素を右クリックします。 |
| `DoubleClick` | `doubleClick` | `ElementTargetParams` | `SendInput` で要素をダブルクリックします。 |
| `Hover` | `hover` | `ElementTargetParams` | `SendInput` でカーソルを要素上へ移動します。 |
| `Drag` | `drag` | `DragParams` | `SendInput` でソース要素からターゲット要素へドラッグします。 |
| `ClickAt` | `clickAt` | `ClickAtParams` | 要素のクリック可能ポイントに DIP オフセットを加えた位置を左クリックします。 |
| `Wheel` | `wheel` | `WheelParams` | `SendInput` で要素上のマウスホイールを `delta` 分スクロールします。 |
| `MoveHuman` | `moveHuman` | `MoveHumanParams` | 決定論的なイージング軌道に沿ってカーソルを要素へ移動します（`SendInput`）。 |
| `ClickHuman` | `clickHuman` | `ClickHumanParams` | 決定論的なイージング軌道に沿って移動してクリックします（`SendInput`）。 |
| `DoubleClickHuman` | `doubleClickHuman` | `DoubleClickHumanParams` | 決定論的なイージング軌道に沿って移動してダブルクリックします（`SendInput`）。 |
| `DragHuman` | `dragHuman` | `DragHumanParams` | 決定論的なイージング軌道に沿ってソースからターゲットへドラッグします（`SendInput`）。 |
| `WheelHuman` | `wheelHuman` | `WheelHumanParams` | 要素上でマウスホイールを一定間隔のステップに分けてスクロールします（`SendInput`）。 |
| `WaitForStable` | `waitForStable` | `WaitForStableParams` | 要素の境界ボックスが安定するまで待機し、必要に応じて遮蔽もチェックします。 |
| `Highlight` | `highlight` | `HighlightParams` | 要素の周囲にヒットテスト対象外のアドーナーハイライトを描画します。 |
| `ClearHighlight` | `clearHighlight` | `EmptyParams` | 有効なアドーナーハイライトをすべて削除します。 |
| `DropFiles` | `dropFiles` | `DropFilesParams` | 要素への WPF `DataFormats.FileDrop` ドラッグアンドドロップ操作をシミュレートします。 |
| `SetValue` | `setValue` | `SetValueParams` | `TextBox` のテキストなど、要素の値を置き換えます。 |
| `Toggle` | `toggle` | `ElementTargetParams` | `CheckBox` などの要素を切り替えます。 |
| `SendKeys` | `sendKeys` | `SendKeysParams` | フォーカス中の要素にリテラルテキストを入力します。 |
| `TypeHuman` | `typeHuman` | `TypeHumanParams` | `delayMs` 間隔でリテラルテキストを Unicode スカラー 1 つずつ入力します。 |
| `PressKeys` | `pressKeys` | `PressKeysParams` | フォーカス中の要素にキーボードショートカットを 1 回押します。 |
| `Paste` | `paste` | `PasteParams` | `SendInput` を使わずクリップボード経由で要素にテキストを貼り付けます。 |
| `ScrollIntoView` | `scrollIntoView` | `ScrollIntoViewParams` | 要素または指定インデックスのリスト項目が表示領域に入るようスクロールします。 |
| `Select` | `select` | `SelectParams` | `index` または `key` でリスト、コンボボックス、またはタブの項目を 1 件選択します。 |
| `SelectMany` | `selectMany` | `SelectManyParams` | `indexes` を使って `ListBox` の複数選択を置き換えます（空で選択解除）。 |
| `SelectMenu` | `selectMenu` | `ElementPathParams` | 自動化 ID セグメントによるスラッシュ区切りのメニューパスを選択します。 |
| `SelectTree` | `selectTree` | `ElementPathParams` | 中間ノードを展開しながら、スラッシュ区切りの `TreeView` パスを選択します。 |
| `Expand` | `expand` | `ElementTargetParams` | `TreeViewItem` や `Expander` などの要素を展開します。 |
| `Collapse` | `collapse` | `ElementTargetParams` | `TreeViewItem` や `Expander` などの要素を折りたたみます。 |
| `GetCellText` | `getCellText` | `CellParams` | `DataGrid` セルの表示テキストを返します。 |
| `SetCellValue` | `setCellValue` | `CellParams` | `DataGrid` のテキストセルに値を設定します。 |
| `SelectCell` | `selectCell` | `CellParams` | 行と `column` または `columnKey` を指定して `DataGrid` セルを 1 つ選択します。 |
| `SelectRow` | `selectRow` | `SelectRowParams` | `columnKey` と `value` に一致する `DataGrid` 行を選択します。 |
| `ClickColumnHeader` | `clickColumnHeader` | `ColumnKeyParams` | `columnKey` で識別される `DataGrid` の列ヘッダーをクリックします。 |
| `AddRow` | `addRow` | `ElementTargetParams` | `DataGrid` に新しい行を追加します。 |
| `DeleteSelectedRows` | `deleteSelectedRows` | `ElementTargetParams` | `DataGrid` で選択中の行を削除します。 |
| `ArmOpenFile` | `armOpenFile` | `DialogPathParams` | 次の `OpenFile` ダイアログシームを 1 つ以上のパス（OK）でアームします。 |
| `ArmOpenFileCancel` | `armOpenFileCancel` | `EmptyParams` | 次の `OpenFile` ダイアログシームをキャンセルとしてアームします。 |
| `ArmSaveFile` | `armSaveFile` | `DialogPathParams` | 次の `SaveFile` ダイアログシームを `path`（OK）でアームします。 |
| `ArmSaveFileCancel` | `armSaveFileCancel` | `EmptyParams` | 次の `SaveFile` ダイアログシームをキャンセルとしてアームします。 |
| `ArmOpenFolder` | `armOpenFolder` | `DialogPathParams` | 次の `OpenFolder` ダイアログシームを `path`（OK）でアームします。 |
| `ArmOpenFolderCancel` | `armOpenFolderCancel` | `EmptyParams` | 次の `OpenFolder` ダイアログシームをキャンセルとしてアームします。 |
| `ArmMessageBox` | `armMessageBox` | `MessageBoxArmParams` | 次の `MessageBox` ダイアログシームを `result` でアームします。 |
| `GetLastMessageBox` | `getLastMessageBox` | `EmptyParams` | 直近でフックされた `MessageBox.Show` 呼び出しのペイロードを返します。 |
| `GetDialogArms` | `getDialogArms` | `EmptyParams` | 各ダイアログシームのアームを消費せず、保留状態を返します。 |
| `GetDiagnostics` | `getDiagnostics` | `EmptyParams` | バッファリングされたバインディングエラーと未処理例外を返します。 |
| `ClearDiagnostics` | `clearDiagnostics` | `EmptyParams` | アプリ側でバッファリングされた診断情報を消去します。 |
| `SetFixedTime` | `setFixedTime` | `SetFixedTimeParams` | 登録済みの `GraftClock` を ISO-8601 UTC タイムスタンプ（`utcTime`）に固定します。 |
| `AdvanceTime` | `advanceTime` | `AdvanceTimeParams` | 登録済みの `GraftClock` を `deltaMs` ミリ秒進め、期限を迎えたタイマーを順に発火させます。 |
| `ResetClock` | `resetClock` | `EmptyParams` | 登録済みの `GraftClock` を実際のシステム時刻に戻します。 |
| `Shutdown` | `shutdown` | `EmptyParams` | UI スレッド上で開いているウィンドウを閉じ、グレースフルシャットダウンを要求します。 |

## 共有値型と定数

### `DataGridRowMatchModes`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `Exact` | `const string` | `exact` | ordinal の完全一致です。既定値です。 |
| `Contains` | `const string` | `contains` | ordinal の部分一致です。空でない値が必要です。 |
| `All` | `static property` | `IReadOnlyList<string>` | 許可される正規値一覧（`Exact`、`Contains`）です。 |
| `IsValid` | `static method` | `bool IsValid(string? value)` | `value` が `All` のいずれかと一致する場合に `true` を返します（ordinal、小文字）。 |

### `DragPointOrigins`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `Center` | `const string` | `center` | 要素のクリック可能ポイントまたは表示上の中心からの DIP オフセットです。既定値です。 |
| `TopLeft` | `const string` | `topLeft` | 要素の左上隅からの非負の DIP 座標です。 |
| `Ratio` | `const string` | `ratio` | 幅と高さに対する `[0.0, 1.0]` の正規化座標です。 |
| `All` | `static property` | `IReadOnlyList<string>` | 許可される正規値一覧（`Center`、`TopLeft`、`Ratio`）です。 |
| `IsValid` | `static method` | `bool IsValid(string? value)` | `value` が `All` のいずれかと一致する場合に `true` を返します（ordinal）。 |

### `MouseButtons`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `Left` | `const string` | `left` | 主（左）マウスボタンです。既定値です。 |
| `Right` | `const string` | `right` | 副（右）マウスボタンです。 |
| `Middle` | `const string` | `middle` | 中（ホイール）マウスボタンです。 |
| `All` | `static property` | `IReadOnlyList<string>` | 許可される正規値一覧（`Left`、`Right`、`Middle`）です。 |
| `IsValid` | `static method` | `bool IsValid(string? value)` | `value` が `All` のいずれかと一致する場合に `true` を返します（ordinal、小文字）。 |

### `MouseEasings`

名前空間 `Graft.Protocol`。

| メンバー | 種別 | 値 | 説明 |
| --- | --- | --- | --- |
| `EaseInOut` | `const string` | `easeInOut` | 3 次のイーズイン・アウトによる加減速です。既定値です。 |
| `Linear` | `const string` | `linear` | 等速補間です。 |

### `AppDiagnosticCategories`

名前空間 `Graft.Protocol.Messages`。

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `Binding` | `binding` | `PresentationTraceSources.DataBindingSource` 経由で出力された WPF データバインディングエラーです。 |
| `DispatcherException` | `dispatcherException` | WPF UI ディスパッチャーで観測された未処理例外です。 |
| `UnhandledException` | `unhandledException` | アプリケーションドメインで観測された未処理例外です。 |

### `ScreenshotBackground`

名前空間 `Graft.Protocol.Messages`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `Transparent` | `const string` | `transparent` | 描画されていないピクセルを透過のまま残します。 |
| `Theme` | `const string` | `theme` | 利用できる場合、対象ウィンドウの解決済み背景ブラシで描画されていないピクセルを塗りつぶします。 |
| `White` | `const string` | `white` | 描画されていないピクセルを不透明な白で塗りつぶします。 |
| `TryNormalize` | `static method` | `bool TryNormalize(string? value, out string? normalized)` | `null`、空白、または大文字小文字を区別しない定数名を受け取り、正規化された小文字の値（未指定時は `null`）を出力します。 |

### `ScreenshotDpi`

名前空間 `Graft.Protocol.Messages`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `DefaultDpi` | `const double` | `96.0` | 標準の WPF 論理 DPI（1 DIP は 1/96 インチ）です。 |
| `MinDpi` | `const double` | `24.0` | キャプチャ DPI 上書きの許容最小値です。 |
| `MaxDpi` | `const double` | `960.0` | キャプチャ DPI 上書きの許容最大値です。 |
| `IsValid` | `static method` | `bool IsValid(double? dpi)` | `dpi` が `null`、または `[MinDpi, MaxDpi]` 範囲内の有限値のときに `true` を返します。 |

### `WindowStates`

名前空間 `Graft.Protocol.Messages`。

| メンバー | 種別 | 値またはシグネチャ | 説明 |
| --- | --- | --- | --- |
| `Normal` | `const string` | `normal` | 通常のウィンドウ状態です。 |
| `Minimized` | `const string` | `minimized` | 最小化されたウィンドウ状態です。 |
| `Maximized` | `const string` | `maximized` | 最大化されたウィンドウ状態です。 |
| `All` | `static property` | `IReadOnlyList<string>` | 許可される正規値一覧（`Normal`、`Minimized`、`Maximized`）です。 |
| `IsValid` | `static method` | `bool IsValid(string? state)` | `state` が `All` のいずれかと一致する場合に `true` を返します（ordinal、小文字）。 |

## キーボードショートカット

### `KeyChord`

名前空間 `Graft.Protocol`。`KeyChord` は 1 つのキーボードショートカットを表す sealed record（`KeyChord(IReadOnlyList<string> Modifiers, string Key)`）です。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `Modifiers` | `IReadOnlyList<string>` | 押下順の正規修飾キー名（`Control`、`Alt`、`Shift`）です。 |
| `Key` | `string` | 正規化された非修飾キートークンです。 |

### `KeyChordParser`

名前空間 `Graft.Protocol`。

| メソッド | シグネチャ | 説明 |
| --- | --- | --- |
| `Parse` | `KeyChord Parse(string keys)` | `+` 区切りの単一ショートカット文字列（`Control+A` や `Delete` など）を解析します。空トークン、重複修飾キー、キーの後ろの修飾キー、キー欠落、複数キー、未知のトークンは `ArgumentException` で拒否します。`Control`、`Alt`、`Shift` は大文字小文字を区別せずに受け付けます（`Parse` では `Ctrl` は受け付けません）。 |
| `NormalizeModifiers` | `IReadOnlyList<string> NormalizeModifiers(IReadOnlyList<string>? modifiers)` | 任意の修飾キーリストを検証し、押下順の正規トークン（`Control`、`Alt`、`Shift`）へ正規化します。`Ctrl` は大文字小文字を区別せず `Control` の別名として受け付けます。`null` または空入力の場合は空リストを返します。 |

`Parse` が受け付ける正規キートークン（大文字小文字を区別しない）は、1 文字の英字 `A` から `Z`（大文字化）、数字 `0` から `9`、`Enter`、`Tab`、`Escape`、`Backspace`、`Delete`、`Insert`、`Home`、`End`、`PageUp`、`PageDown`、`Space`、`ArrowUp`、`ArrowDown`、`ArrowLeft`、`ArrowRight`、`F1` から `F12`、`NumPad0` から `NumPad9`、`NumPadAdd`、`NumPadSubtract`、`NumPadDecimal`、`NumPadEnter` です。

## セレクタースコアリング

### `SelectorWeights`

名前空間 `Graft.Protocol`。

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `AutomationId` | `100` | `AutomationId` の ordinal 完全一致に対する重みです。 |
| `Name` | `60` | `Name` の ordinal 完全一致に対する重みです。 |
| `ControlType` | `60` | `ControlType` の ordinal 完全一致に対する重みです。 |
| `NearPath` | `20` | いずれかの祖先が `NearAutomationId` に一致する場合のボーナス重みです。 |
| `Threshold` | `60` | 候補ノードを採用するための最小スコアです。 |

### `SelectorQuery`

名前空間 `Graft.Protocol`。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `AutomationId` | `string?` | 自動化 ID の ordinal 完全一致条件（指定時は必須ゲート）です。 |
| `Name` | `string?` | 名前の ordinal 完全一致条件（指定時は必須ゲート）です。 |
| `ControlType` | `string?` | コントロール型の ordinal 完全一致条件（指定時は必須ゲート）です。 |
| `NearAutomationId` | `string?` | 祖先の自動化 ID によるボーナス条件です。 |
| `Nth` | `int?` | 最高スコアが同率の候補における、ツリー順 0 始まりの任意インデックスです。 |
| `HasCriterion` | `bool` | 一致条件フィールドが少なくとも 1 つ空白以外で指定されている場合に `true` を返します。 |

### `SelectorScoring`

名前空間 `Graft.Protocol`。

| メソッド | シグネチャ | 説明 |
| --- | --- | --- |
| `Resolve` | `TreeNode Resolve(TreeNode root, SelectorQuery query)` | `SelectorWeights.Threshold` 以上で一意に最高スコアのノード（または同率中の `Nth` 番目）を返します。エラー時は `selector.invalid`、`element.notFound`、または `element.ambiguous` を持つ `SelectorMatchException` をスローします。 |
| `ResolveAll` | `IReadOnlyList<TreeNode> ResolveAll(TreeNode root, SelectorQuery query)` | 最高スコアの同率候補をツリー順ですべて返します。`Nth` が範囲内の場合は 1 要素のリスト、該当なしまたは `Nth` が範囲外の場合は空リストを返します。無効なクエリの場合は `SelectorMatchException` をスローします。 |
| `Place` | `(int Index, int Count) Place(TreeNode root, TreeNode node, SelectorQuery query)` | `Nth` を無視したときの最高スコア同率候補内における `node` の 0 始まりインデックスと、同率候補の総数を返します。`node` が同率候補に含まれない場合、インデックスは `-1` です。 |
| `Score` | `int Score(TreeNode node, SelectorQuery query, IReadOnlyList<string>? ancestorAutomationIds = null)` | 1 つのノードのスコアを計算します。指定された必須ゲートが 1 つでも不一致の場合は `0` を返します。 |

### `SelectorMatchException`

名前空間 `Graft.Protocol`。`SelectorMatchException` は `Exception` を継承し、`SelectorScoring` からスローされます。

| メンバー | 型 | 説明 |
| --- | --- | --- |
| `Code` | `string` | `GraftErrorCodes` に定義された Graft エラーコードです。 |

## パラメーターおよび結果メッセージ型

このセクションのすべての型は名前空間 `Graft.Protocol.Messages` に属します。`ElementTargetParams` のサブタイプは、6 つのターゲットプロパティ（`AutomationId`、`Name`、`ControlType`、`NearAutomationId`、`Nth`、`RuntimeId`）と `ToQuery` を継承します。

### `AdvanceTimeParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `DeltaMs` | `double?` | `deltaMs` |

### `AppDiagnosticEntry`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Timestamp` | `DateTimeOffset` | `timestamp` |
| `Category` | `required string` | `category` |
| `Message` | `required string` | `message` |
| `Source` | `string?` | `source` |

### `CellParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Row` | `int?` | `row` |
| `RowWhere` | `DataGridRowWhereParams?` | `rowWhere` |
| `Column` | `int?` | `column` |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |

### `CellTextResult`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Text` | `required string` | `text` |

### `ClickAtParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |

### `ClickHumanParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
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

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |

### `DataGridRowWhereParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |
| `Match` | `string?` | `match` |

### `DialogPathParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Path` | `string?` | `path` |
| `Paths` | `string[]?` | `paths` |

### `DoubleClickHumanParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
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

`ElementTargetParams` を継承します。

| メンバー | 種別 | 型またはシグネチャ | JSON キー |
| --- | --- | --- | --- |
| `ToAutomationId` | プロパティ | `string?` | `toAutomationId` |
| `ToName` | プロパティ | `string?` | `toName` |
| `ToControlType` | プロパティ | `string?` | `toControlType` |
| `ToNearAutomationId` | プロパティ | `string?` | `toNearAutomationId` |
| `ToNth` | プロパティ | `int?` | `toNth` |
| `ToRuntimeId` | プロパティ | `int?` | `toRuntimeId` |
| `DurationMs` | プロパティ | `int?` | `durationMs` |
| `MoveDurationMs` | プロパティ | `int?` | `moveDurationMs` |
| `HoldMs` | プロパティ | `int?` | `holdMs` |
| `Steps` | プロパティ | `int?` | `steps` |
| `Easing` | プロパティ | `string?` | `easing` |
| `Curvature` | プロパティ | `double?` | `curvature` |
| `Button` | プロパティ | `string?` | `button` |
| `Modifiers` | プロパティ | `IReadOnlyList<string>?` | `modifiers` |
| `Origin` | プロパティ | `string?` | `origin` |
| `FromOffsetX` | プロパティ | `double?` | `fromOffsetX` |
| `FromOffsetY` | プロパティ | `double?` | `fromOffsetY` |
| `ToOffsetX` | プロパティ | `double?` | `toOffsetX` |
| `ToOffsetY` | プロパティ | `double?` | `toOffsetY` |
| `ToTargetQuery` | メソッド | `SelectorQuery ToTargetQuery()` | シリアライズ対象外 |

### `DragParams`

`ElementTargetParams` を継承します。

| メンバー | 種別 | 型またはシグネチャ | JSON キー |
| --- | --- | --- | --- |
| `ToAutomationId` | プロパティ | `string?` | `toAutomationId` |
| `ToName` | プロパティ | `string?` | `toName` |
| `ToControlType` | プロパティ | `string?` | `toControlType` |
| `ToNearAutomationId` | プロパティ | `string?` | `toNearAutomationId` |
| `ToNth` | プロパティ | `int?` | `toNth` |
| `ToRuntimeId` | プロパティ | `int?` | `toRuntimeId` |
| `Button` | プロパティ | `string?` | `button` |
| `Modifiers` | プロパティ | `IReadOnlyList<string>?` | `modifiers` |
| `Origin` | プロパティ | `string?` | `origin` |
| `FromOffsetX` | プロパティ | `double?` | `fromOffsetX` |
| `FromOffsetY` | プロパティ | `double?` | `fromOffsetY` |
| `ToOffsetX` | プロパティ | `double?` | `toOffsetX` |
| `ToOffsetY` | プロパティ | `double?` | `toOffsetY` |
| `ToTargetQuery` | メソッド | `SelectorQuery ToTargetQuery()` | シリアライズ対象外 |

### `DropFilesParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Paths` | `string[]?` | `paths` |

### `ElementBounds`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `X` | `double` | `x` |
| `Y` | `double` | `y` |
| `Width` | `double` | `width` |
| `Height` | `double` | `height` |

### `ElementIdentity`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `AutomationId` | `required string` | `automationId` |
| `RuntimeId` | `int?` | `runtimeId` |

### `ElementPathParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Path` | `string?` | `path` |

### `ElementTargetParams`

ビジュアルツリー要素をターゲットとするパラメーター型の基底クラスです。

| メンバー | 種別 | 型またはシグネチャ | JSON キー |
| --- | --- | --- | --- |
| `AutomationId` | プロパティ | `string?` | `automationId` |
| `Name` | プロパティ | `string?` | `name` |
| `ControlType` | プロパティ | `string?` | `controlType` |
| `NearAutomationId` | プロパティ | `string?` | `nearAutomationId` |
| `Nth` | プロパティ | `int?` | `nth` |
| `RuntimeId` | プロパティ | `int?` | `runtimeId` |
| `ToQuery` | メソッド | `SelectorQuery ToQuery()` | シリアライズ対象外 |

### `GetDiagnosticsResult`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Entries` | `required IReadOnlyList<AppDiagnosticEntry>` | `entries` |

### `GetTreeParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Depth` | `int?` | `depth` |
| `MaxNodes` | `int?` | `maxNodes` |

### `GetTreeResult`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Root` | `required TreeNode` | `root` |
| `Truncated` | `bool` | `truncated` |

### `HandshakeParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Token` | `string?` | `token` |

### `HighlightParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `DurationMs` | `int?` | `durationMs` |
| `Label` | `string?` | `label` |
| `Color` | `string?` | `color` |

### `ListWindowsResult`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Windows` | `required IReadOnlyList<WindowInfo>` | `windows` |

### `MessageBoxArmParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Result` | `string?` | `result` |

### `MessageBoxCapture`

`MessageBoxCapture` は、`getLastMessageBox` が返す sealed record です。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Text` | `required string` | `text` |
| `Caption` | `string?` | `caption` |
| `Button` | `string?` | `button` |
| `Icon` | `string?` | `icon` |

### `MoveHumanParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `OffsetX` | `double?` | `offsetX` |
| `OffsetY` | `double?` | `offsetY` |
| `DurationMs` | `int?` | `durationMs` |
| `Steps` | `int?` | `steps` |
| `Easing` | `string?` | `easing` |
| `Curvature` | `double?` | `curvature` |

### `MoveWindowParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `Left` | `double?` | `left` |
| `Top` | `double?` | `top` |

### `PasteParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー | 既定値 |
| --- | --- | --- | --- |
| `Text` | `string?` | `text` | `null` |
| `RestoreClipboard` | `bool` | `restoreClipboard` | `true` |

### `PendingDialogArmsResult`

`PendingDialogArmsResult` は、`getDialogArms` が返す sealed record です。

| プロパティ | 型 | JSON キー | 説明 |
| --- | --- | --- | --- |
| `OpenFile` | `bool` | `openFile` | `OpenFile` のアームが保留中のときに `true` です。 |
| `SaveFile` | `bool` | `saveFile` | `SaveFile` のアームが保留中のときに `true` です。 |
| `OpenFolder` | `bool` | `openFolder` | `OpenFolder` のアームが保留中のときに `true` です。 |
| `MessageBox` | `bool` | `messageBox` | `MessageBox` のアームが保留中のときに `true` です。 |
| `PendingCount` | `int` | `pendingCount` | 保留中のアーム数の合計（`0` から `4`）です。 |

### `PressKeysParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Keys` | `string?` | `keys` |

### `ResizeWindowParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `Width` | `double?` | `width` |
| `Height` | `double?` | `height` |

### `ScreenshotElementBounds`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Id` | `string?` | `id` |
| `AutomationId` | `string?` | `automationId` |
| `X` | `int` | `x` |
| `Y` | `int` | `y` |
| `Width` | `int` | `width` |
| `Height` | `int` | `height` |

### `ScreenshotParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Targets` | `IReadOnlyList<ScreenshotTargetParams>?` | `targets` |
| `PaddingPx` | `int?` | `paddingPx` |
| `Background` | `string?` | `background` |
| `Dpi` | `double?` | `dpi` |
| `IncludeObstacles` | `bool?` | `includeObstacles` |

### `ScreenshotResult`

| プロパティ | 型 | JSON キー |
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

| メンバー | 種別 | 型またはシグネチャ | JSON キー |
| --- | --- | --- | --- |
| `Id` | プロパティ | `string?` | `id` |
| `AutomationId` | プロパティ | `string?` | `automationId` |
| `Name` | プロパティ | `string?` | `name` |
| `ControlType` | プロパティ | `string?` | `controlType` |
| `NearAutomationId` | プロパティ | `string?` | `nearAutomationId` |
| `Nth` | プロパティ | `int?` | `nth` |
| `ToQuery` | メソッド | `SelectorQuery ToQuery()` | シリアライズ対象外 |

### `ScrollIntoViewParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Index` | `int?` | `index` |

### `SelectManyParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Indexes` | `IReadOnlyList<int>?` | `indexes` |

### `SelectParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Index` | `int?` | `index` |
| `Key` | `string?` | `key` |

### `SelectRowParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `ColumnKey` | `string?` | `columnKey` |
| `Value` | `string?` | `value` |
| `Match` | `string?` | `match` |

### `SendKeysParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Text` | `string?` | `text` |

### `SetFixedTimeParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `UtcTime` | `string?` | `utcTime` |

### `SetValueParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Value` | `string?` | `value` |

### `SetWindowStateParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |
| `State` | `string?` | `state` |

### `TreeNode`

| プロパティ | 型 | JSON キー |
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

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Text` | `string?` | `text` |
| `DelayMs` | `int?` | `delayMs` |

### `WaitForStableParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `StableFrames` | `int?` | `stableFrames` |
| `FrameIntervalMs` | `int?` | `frameIntervalMs` |
| `TimeoutMs` | `int?` | `timeoutMs` |
| `CheckStability` | `bool?` | `checkStability` |
| `CheckOcclusion` | `bool?` | `checkOcclusion` |
| `Tolerance` | `double?` | `tolerance` |

### `WheelHumanParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Delta` | `int?` | `delta` |
| `Steps` | `int?` | `steps` |
| `IntervalMs` | `int?` | `intervalMs` |
| `MoveDurationMs` | `int?` | `moveDurationMs` |

### `WheelParams`

`ElementTargetParams` を継承します。

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `Delta` | `int?` | `delta` |

### `WindowIdParams`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `WindowId` | `int?` | `windowId` |

### `WindowInfo`

| プロパティ | 型 | JSON キー |
| --- | --- | --- |
| `WindowId` | `int` | `windowId` |
| `Title` | `required string` | `title` |
| `AutomationId` | `required string` | `automationId` |
| `IsModal` | `bool` | `isModal` |
| `IsActive` | `bool` | `isActive` |
