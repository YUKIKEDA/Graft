# Graft Core およびテストユーティリティ API リファレンス

このページでは、`Graft.Core`（`Graft.Core.Scenario` の型を除く）と `Graft.TestUtilities` のパブリック API 一覧を示します。`Graft.Core.Scenario` 配下の型については、[シナリオ JSON リファレンス](scenario-json.md)を参照してください。

## 名前空間

| 名前空間 | パッケージ | 範囲 |
| --- | --- | --- |
| `Graft.Core` | `Graft.Core` | アプリ起動、セッションライフサイクル、低レベル名前付きパイプ接続、要素クエリ、スクリーンショット、オプション、スコープを提供します。 |
| `Graft.Core.Selectors` | `Graft.Core` | セレクターモデル、ツリースコアリングリゾルバー、スコアリング重み、修復候補生成を提供します。 |
| `Graft.Core.Diagnostics` | `Graft.Core` | 失敗レポート、失敗ステップ識別子、操作リングバッファ、ビジュアルツリー差分比較を提供します。 |
| `Graft.TestUtilities` | `Graft.TestUtilities` | 対象アプリの起動とリセットを共有する xUnit コレクションフィクスチャを提供します。 |

## エントリとセッション

`Graft.Core` のこれらの型は、対象アプリの起動、名前付きパイプセッションの維持、低レベルプロトコル呼び出し、エラー表現、およびアサーションやタイムラインステップのグループ化を担います。

### `Application`

`Graft.Core` の静的クラスです。計装済みアプリの起動と接続を行うエントリポイントです。

| メソッド | 説明 |
| --- | --- |
| `LaunchAsync` | Graft 環境変数を設定して対象アプリを起動し（`options`、任意の `cancellationToken`）、名前付きパイプへ接続してハンドシェイクを完了し、任意の初期ウィンドウ境界を適用したうえで `GraftSession` を返します。起動・接続・ハンドシェイク・タイムアウトに失敗した場合や、接続を受け付ける前にプロセスが終了した場合は `GraftException` をスローします。 |
| `ConnectAsync` | すでに起動しているエージェントの名前付きパイプ（`pipeName`, `token`, `timeout`、任意の `cancellationToken`）へ接続し、オープン済みの `AgentConnection` を返す低レベルヘルパーです。接続・ハンドシェイク・タイムアウトに失敗した場合は `GraftException` をスローします。 |

### `GraftSession`

`IAsyncDisposable` を実装する `Graft.Core` の sealed クラスです。子プロセスと `AgentConnection` を所有します。

#### プロパティ

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `Connection` | `AgentConnection` | 起動時に設定 | このセッションのハンドシェイク済み名前付きパイプ接続です。 |
| `ProcessId` | `int` | 子プロセスの PID（取得できない場合は `0`） | 対象アプリのプロセス識別子です。 |
| `WaitOptions` | `WaitOptions` | `new WaitOptions()` | `GetBy` クエリで使用するタイムアウトと安定性確認の既定値を取得・設定します。 |
| `TimelineIndexPath` | `string?` | `null` | 保持設定により成果物が残された場合の、確定後タイムライン `index.html` のパスです。 |
| `IncludeTreeDiff` | `bool` | `true` | 失敗レポートに直近の成功した `getTree` とのツリー差分を含めるかどうかを取得・設定します。`false` に設定するとベースラインを消去します。 |
| `IncludeAppDiagnostics` | `bool` | `true` | 失敗レポートにバッファ済みのアプリ診断情報を添付するかどうかを取得・設定します。 |

#### メソッド

| メソッド | 説明 |
| --- | --- |
| `SoftAssert` | 破棄されるまで `Check` 呼び出しの `GraftException` 失敗を収集する `SoftAssertScope` を作成します。 |
| `BeginStep` | `name`（および任意の `description`）で入れ子にできる論理ステップを開始し、タイムラインのグループ化と失敗レポートのパンくず記録用の `StepScope` を返します。 |
| `StepAsync` | 名前付き論理ステップ（任意の `description` 付き）の中で非同期 `action` デリゲートを実行し、経過時間とステータスを記録します。 |
| `GetBy` | 複合 `Selector` に対する `ElementQuery` を作成します。 |
| `GetByAutomationId` | 自動化 ID が完全一致する `ElementQuery` を作成します。 |
| `GetByName` | 表示名が完全一致する `ElementQuery` を作成します。 |
| `GetByControlType` | コントロール型ラベルが完全一致する `ElementQuery` を作成します。 |
| `GetTreeAsync` | 任意の `depth` および `maxNodes` 上限を指定し、現在のターゲットウィンドウのライブビジュアルツリーを読み取ります。 |
| `ListWindowsAsync` | 開いているウィンドウをセッションローカルのウィンドウ識別子付きで一覧表示します。 |
| `SwitchToWindowAsync` | 以降のツリー取得・解決・スクリーンショット・操作呼び出しのターゲットウィンドウを `windowId` に切り替えます。 |
| `ActivateWindowAsync` | ターゲットウィンドウを変更せずにウィンドウをアクティブ化しようとします（`windowId` 省略時は現在のターゲット）。 |
| `ResizeWindowAsync` | ウィンドウをデバイス非依存ピクセル（DIP）で `width` × `height` にリサイズします（`windowId` は任意）。 |
| `MoveWindowAsync` | ウィンドウをデバイス非依存ピクセル（DIP）の `left`, `top` 座標へ移動します（`windowId` は任意）。 |
| `SetWindowStateAsync` | ウィンドウ状態を `"normal"`, `"minimized"`, または `"maximized"` に設定します（`windowId` は任意）。 |
| `WaitForWindowAsync` | `title`、`automationId`、またはその両方に一致するウィンドウが現れるまで待機し（`timeout` は任意、`switchTo` の既定値は `true`）、`WindowInfo` を返します。 |
| `WaitForWindowClosedAsync` | `title`、`automationId`、またはその両方に一致するウィンドウが開いていない状態になるまで待機します（`timeout` は任意）。 |
| `ArmOpenFileAsync` | 次の `OpenFileDialog` シームが単一の `path` または複数の `paths` を返すようアームします（ワンショット）。 |
| `ArmOpenFileCancelAsync` | 次の `OpenFileDialog` シームがキャンセルを返すようアームします（ワンショット）。 |
| `ArmSaveFileAsync` | 次の `SaveFileDialog` シームが `path` を返すようアームします（ワンショット）。 |
| `ArmSaveFileCancelAsync` | 次の `SaveFileDialog` シームがキャンセルを返すようアームします（ワンショット）。 |
| `ArmOpenFolderAsync` | 次の `OpenFolderDialog` シームが `path` を返すようアームします（ワンショット）。 |
| `ArmOpenFolderCancelAsync` | 次の `OpenFolderDialog` シームがキャンセルを返すようアームします（ワンショット）。 |
| `ArmMessageBoxAsync` | 次の `MessageBox.Show` シームが `result` を返すようアームします（ワンショット）。 |
| `GetLastMessageBoxAsync` | 直近にインターセプトされた `MessageBox.Show` 呼び出しからキャプチャしたペイロードを返します。ない場合は `null` を返します。 |
| `GetPendingDialogArmsAsync` | 消費せずに、未消費のアームが残っているワンショットダイアログテストシームを報告します。 |
| `ExpectDialogConsumedAsync` | アーム済みのダイアログシームがすべて消費されていることをアサートします。未消費のアームが残っている場合は `GraftException` をスローします。 |
| `ScreenshotAsync` | 現在のターゲットウィンドウの PNG `Screenshot` を取得します（`ScreenshotCaptureOptions` は任意）。開いている ToolTip、Popup、ContextMenu は画面座標系で合成されます。 |
| `ExpectScreenshotAsync` | 現在のターゲットウィンドウをキャプチャし、任意の `ScreenshotExpectOptions` を用いて `baselinePath` と比較して `ScreenshotDiffResult` を返します。 |
| `SaveTimeline` | タイムライン成果物をただちに確定し、保持される場合はインデックスパスを返します。複数回呼び出しても安全です。 |
| `ClearHighlightAsync` | ターゲットウィンドウ上の有効な強調表示アドーナーオーバーレイをすべて削除します。 |
| `GetDiagnosticsAsync` | 対象アプリ内でバッファされたデータバインディングエラーと未処理例外を返します。 |
| `ClearDiagnosticsAsync` | 対象アプリ内でバッファされたランタイム診断情報を消去します。 |
| `ExpectNoBindingErrorsAsync` | セッション開始後または直近の消去後に WPF データバインディングエラーが記録されている場合、`GraftException` をスローします。 |
| `ExpectNoUnhandledExceptionsAsync` | セッション開始後または直近の消去後にディスパッチャーまたは `AppDomain` の未処理例外が記録されている場合、`GraftException` をスローします。 |
| `SetFixedTimeAsync` | アプリに登録されたクロックを指定の UTC `DateTimeOffset` に固定します。 |
| `AdvanceTimeAsync` | アプリに登録されたクロックを `delta` 分だけ進め、期限到来タイマーを順に発火します。 |
| `ResetClockAsync` | アプリに登録されたクロックを実際のシステム時刻に戻します。 |
| `DisposeAsync` | タイムラインを確定し、有効な場合は正常終了を要求して名前付きパイプを閉じ、`ShutdownTimeout` 以内に終了しない場合は子プロセスを強制終了します。 |

### `AgentConnection`

`IAsyncDisposable` を実装する `Graft.Core` の sealed クラスです。`GraftSession` および高度な呼び出し元が使用する低レベルの名前付きパイプ RPC クライアントです。多くの要素操作は `SelectorQuery` 版と `string` 自動化 ID 版の両方のオーバーロードを持ちます。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `DefaultTreeDepth` | `50` | 上限を指定しない場合に `GetTreeAsync` が要求する既定の最大深さです。 |
| `DefaultTreeMaxNodes` | `4000` | 上限を指定しない場合に `GetTreeAsync` が要求する既定の最大ノード数です。 |

#### メソッド

| メソッド | 説明 |
| --- | --- |
| `ConnectAsync` | `timeout` 以内に `token` を使って `pipeName` へ接続し、ハンドシェイクを完了して `AgentConnection` を返す静的メソッドです。 |
| `GetTreeAsync` | 既定の上限、または明示的な null 許容 `depth` と `maxNodes` を使って `getTree` を呼び出します。 |
| `InvokeAsync` | 対象要素に対して `invoke` を呼び出します。 |
| `RightClickAsync` | 対象要素に対して `rightClick` を呼び出します。 |
| `DoubleClickAsync` | 対象要素に対して `doubleClick` を呼び出します。 |
| `HoverAsync` | 対象要素に対して `hover` を呼び出します。 |
| `DragAsync` | 任意の `DragOptions` を使って、`target` から `to` へ（`to` 省略時は `target` 内で）`drag` を呼び出します。 |
| `ClickAtAsync` | 要素のクリック可能位置から DIP オフセット `offsetX`, `offsetY` の位置で `clickAt` を呼び出します。 |
| `WheelAsync` | 対象要素上でスクロール量 `delta` の `wheel` を呼び出します。 |
| `MoveHumanAsync` | 任意の `HumanMouseOptions` を使い、`durationMs` かけて `moveHuman` を呼び出します。 |
| `ClickHumanAsync` | 任意の `button`（既定値 `"left"`）、`pressMs`（既定値 `50`）、`HumanMouseOptions` を使い、`durationMs` かけて `clickHuman` を呼び出します。 |
| `DoubleClickHumanAsync` | 任意の `pressMs`（既定値 `50`）、`intervalMs`（既定値 `80`）、`HumanMouseOptions` を使い、`durationMs` かけて `doubleClickHuman` を呼び出します。 |
| `DragHumanAsync` | 任意の `DragOptions`、`moveDurationMs`（既定値 `0`）、`holdMs`（既定値 `30`）、`HumanMouseOptions` を使い、`target` と任意の `to` の間で `durationMs` かけて `dragHuman` を呼び出します。 |
| `WheelHumanAsync` | `delta`, `steps`, `intervalMs`、および任意の `moveDurationMs`（既定値 `0`）で `wheelHuman` を呼び出します。 |
| `WaitForStableAsync` | 任意の `stableFrames`, `frameIntervalMs`, `timeoutMs`, `checkOcclusion`（既定値 `false`）, `tolerance`, `checkStability`（既定値 `true`）で `waitForStable` を呼び出します。 |
| `HighlightAsync` | 任意の `durationMs`, `label`, `color` を使ってヒットテスト対象外のアドーナーを描画する `highlight` を呼び出します。 |
| `ClearHighlightAsync` | 有効な強調表示アドーナーをすべて削除する `clearHighlight` を呼び出します。 |
| `DropFilesAsync` | `AllowDrop` な対象要素へ `paths` のドロップをシミュレートする `dropFiles` を呼び出します。 |
| `SetValueAsync` | 対象要素に対して `setValue` を呼び出します。 |
| `ToggleAsync` | 対象要素に対して `toggle` を呼び出します。 |
| `SendKeysAsync` | リテラル文字列 `text` で `sendKeys` を呼び出します。 |
| `TypeHumanAsync` | `text` と 1 文字ごとの遅延 `delayMs` で `typeHuman` を呼び出します。 |
| `PasteAsync` | `text` と `restoreClipboard`（既定値 `true`）で `paste` を呼び出します。 |
| `PressKeysAsync` | 1 つのキーボードコード文字列で `pressKeys` を呼び出します。 |
| `ScrollIntoViewAsync` | 任意の項目 `index` 付きで `scrollIntoView` を呼び出し、`ElementIdentity` を返します。 |
| `SelectAsync` | 0 始まりの `index` でリストまたはコンボ項目の `select` を呼び出します。 |
| `SelectByKeyAsync` | 項目名 `key` を用いて `select` を呼び出します。 |
| `SelectTreeAsync` | `TreeView` 内のスラッシュ区切り自動化 ID `path` に対して `selectTree` を呼び出します。 |
| `SelectManyAsync` | 複数選択を `indexes` で置き換える `selectMany` を呼び出します。 |
| `SelectMenuAsync` | メニュールート配下のスラッシュ区切り自動化 ID `path` に対して `selectMenu` を呼び出します。 |
| `GetCellTextAsync` | `row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定した `DataGrid` セルに対して `getCellText` を呼び出します。 |
| `SetCellValueAsync` | `row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定した `DataGrid` セルに対して `setCellValue` を呼び出します。 |
| `SelectCellAsync` | `row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定した `DataGrid` セルに対して `selectCell` を呼び出します。 |
| `SelectRowAsync` | `columnKey`, `value`、および任意の序数一致モード `match` で `selectRow` を呼び出します。 |
| `ClickColumnHeaderAsync` | `columnKey` に対して `clickColumnHeader` を呼び出します。 |
| `AddRowAsync` | 対象の `DataGrid` に対して `addRow` を呼び出します。 |
| `DeleteSelectedRowsAsync` | 対象の `DataGrid` に対して `deleteSelectedRows` を呼び出します。 |
| `ExpandAsync` | 対象要素に対して `expand` を呼び出します。 |
| `CollapseAsync` | 対象要素に対して `collapse` を呼び出します。 |
| `ListWindowsAsync` | `listWindows` を呼び出し、`ListWindowsResult` を返します。 |
| `SwitchWindowAsync` | `windowId` でターゲットウィンドウを選択するため `switchWindow` を呼び出します。 |
| `ActivateWindowAsync` | ターゲットウィンドウを変更せずに `activateWindow` を呼び出します（`windowId` は任意）。 |
| `ResizeWindowAsync` | DIP 単位の `width` と `height` で `resizeWindow` を呼び出します（`windowId` は任意）。 |
| `MoveWindowAsync` | DIP 単位の `left` と `top` で `moveWindow` を呼び出します（`windowId` は任意）。 |
| `SetWindowStateAsync` | `state` を指定して `setWindowState` を呼び出します（`windowId` は任意）。 |
| `InvokeOpeningWindowAsync` | ダイアログやウィンドウを開く可能性のある非ブロッキング呼び出しのため `invokeOpeningWindow` を呼び出します。 |
| `ArmOpenFileAsync` | 単一の `path` または複数の `paths` で `armOpenFile` を呼び出します。 |
| `ArmOpenFileCancelAsync` | `armOpenFileCancel` を呼び出します。 |
| `ArmSaveFileAsync` | `path` で `armSaveFile` を呼び出します。 |
| `ArmSaveFileCancelAsync` | `armSaveFileCancel` を呼び出します。 |
| `ArmOpenFolderAsync` | `path` で `armOpenFolder` を呼び出します。 |
| `ArmOpenFolderCancelAsync` | `armOpenFolderCancel` を呼び出します。 |
| `ArmMessageBoxAsync` | `result` で `armMessageBox` を呼び出します。 |
| `GetLastMessageBoxAsync` | `getLastMessageBox` を呼び出し、`MessageBoxCapture?` を返します。 |
| `GetPendingDialogArmsAsync` | `getDialogArms` を呼び出し、`PendingDialogArmsResult` を返します。 |
| `GetDiagnosticsAsync` | `getDiagnostics` を呼び出し、`GetDiagnosticsResult` を返します。 |
| `ClearDiagnosticsAsync` | `clearDiagnostics` を呼び出します。 |
| `SetFixedTimeAsync` | UTC の `DateTimeOffset` で `setFixedTime` を呼び出します。 |
| `AdvanceTimeAsync` | `delta` 分だけ `advanceTime` を呼び出します。 |
| `ResetClockAsync` | `resetClock` を呼び出します。 |
| `ShutdownAsync` | アプリの正常終了を要求する `shutdown` を呼び出します。 |
| `ScreenshotAsync` | ウィンドウまたは要素クリップの `screenshot` を呼び出し（`SelectorQuery?`、`ScreenshotCaptureOptions?`、または `automationId` と `runtimeId` を指定可能）、`(ScreenshotResult Meta, byte[] PngBytes)` を返します。 |
| `DisposeAsync` | 名前付きパイプ接続を閉じます。 |

### `GraftException`

`Exception` を継承する `Graft.Core` の sealed クラスです。安定したエラーコードと任意の失敗レポートを保持します。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `Code` | `string` | `Graft.Protocol.GraftErrorCodes` の安定したエラーコードです。 |
| `Report` | `FailureReport?` | `Graft.Core` によって添付された構造化失敗レポートです。ない場合は `null` です。 |

### `SoftAssertScope`

`IAsyncDisposable` を実装する `Graft.Core` の sealed クラスです。破棄されるまで `GraftException` の失敗をバッファします。`GraftException` 以外の例外はそのまま伝播します。

| メンバー | 種別 | 説明 |
| --- | --- | --- |
| `FailureCount` | プロパティ（`int`） | これまでに蓄積された `GraftException` 失敗の件数です。 |
| `Check` | メソッド | 1 つの `Task` 操作を待機し、`GraftException` をスローせずに保存します。実行前または実行中に破棄されている場合は `ObjectDisposedException` をスローします。 |
| `DisposeAsync` | メソッド | スコープを破棄済みとし、失敗が 1 件以上あれば 1 つの集約 `GraftException`（コード `"expect.failed"`、ステップ `"softAssert"`、各レポートは `Failures` に格納）をスローします。 |

### `StepScope`

`IDisposable` を実装する `Graft.Core` の sealed クラスです。`BeginStep` で作成された 1 つのアクティブなステップを追跡します。

| メソッド | 説明 |
| --- | --- |
| `MarkFailed` | 破棄時に `"passed"` ではなく `"failed"` として記録されるようステップに印を付けます。複数回呼び出しても安全です。`Dispose` 後は何もしません。 |
| `Dispose` | ステップを閉じ、経過時間とステータスをセッションタイムラインに記録します。 |

## セレクター

これらの型は `Graft.Core.Selectors` にあります。

### `Selector`

ビジュアルツリーに対してスコアリングされる複合一致条件を記述する sealed クラスです。`Child` と `Descendant` は排他的です。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `MaxNestingDepth` | `8` | `Has`, `Child`, `Descendant` を通した最大入れ子深さです（ルートは `0`）。 |

#### プロパティ

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `AutomationId` | `string?` | 自動化 ID の完全一致条件です。 |
| `Name` | `string?` | オートメーション名または表示名の完全一致条件です。 |
| `ControlType` | `string?` | コントロール型ラベルの完全一致条件です。 |
| `NearAutomationId` | `string?` | 祖先にこの自動化 ID がある場合のスコア加点条件です。 |
| `Nth` | `int?` | 条件を満たす一致要素のツリー順における 0 始まりインデックスです。 |
| `Has` | `Selector?` | `Graft.Core` で評価される子孫セレクターフィルターです。一致する真の子孫が必要です。 |
| `HasText` | `string?` | `Graft.Core` で自身または子孫の `Name` もしくは `Value` に対して評価される序数部分文字列フィルターです。 |
| `Child` | `Selector?` | `Graft.Core` で評価される直接の子セレクターです。`Descendant` と排他的です。 |
| `Descendant` | `Selector?` | `Graft.Core` で評価される真の子孫セレクターです。`Child` と排他的です。 |

#### メソッド

| メソッド | 説明 |
| --- | --- |
| `ByAutomationId` | `automationId` のみに一致する静的ファクトリーメソッドです。 |
| `ByName` | `name` のみに一致する静的ファクトリーメソッドです。 |
| `ByControlType` | `controlType` のみに一致する静的ファクトリーメソッドです。 |
| `Filter` | `has`、`hasText`、またはその両方で絞り込んだコピーを返します。どちらも指定されていない場合、`hasText` が空白のみの場合、または同じフィルター項目がすでに設定されている場合は `ArgumentException` をスローします。 |

### `TreeSelector`

スコアリングにより `TreeNode` ビジュアルツリーから `Selector` を解決する静的クラスです。

| メソッド | 説明 |
| --- | --- |
| `Resolve` | `Threshold` 以上で最高スコアに一意一致する `TreeNode` を返します。解決できない場合は `selector.invalid`、`element.notFound`、または `element.ambiguous` で `GraftException` をスローします。 |
| `ResolveAll` | `Threshold` 以上で最高スコアに同点で並んだすべての `TreeNode` をツリー順で返します。一致がない場合は空リストを返します。 |
| `ResolveChild` | `parent` の直接の子から `selector` に一意一致する要素を選びます（0 始まりの `nth` は任意）。 |
| `ResolveSibling` | `root` 配下で `node` の兄弟要素から `selector` に一意一致する要素を選びます（0 始まりの `nth` は任意）。 |
| `Score` | 1 つの `node` について、`selector` と任意の `ancestorAutomationIds` に対する整数スコアを計算します。 |

### `SelectorHealer`

解決に失敗したときに代替セレクターを生成する静的クラスです。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `MaxCandidates` | `5` | 失敗レポートに添付する修復候補の最大数です。 |
| `ReasonRelaxed` | `relaxed` | 条件を厳密な部分集合に緩めた候補を表す理由ラベルです。 |
| `ReasonStableIdentity` | `stableIdentity` | `Name` + `ControlType` + `NearAutomationId` による候補を表す理由ラベルです。 |

#### メソッド

| メソッド | 説明 |
| --- | --- |
| `ProposeCandidates` | `root` に対して `failedSelector` の `HealingCandidate` を最大 `MaxCandidates` 件、スコア降順で返します。 |
| `TryGetAutoHeal` | 最高スコアの `ReasonRelaxed` 候補がちょうど 1 件だけあり、かつ空でない自動化 ID を持つ要素に `Threshold` 以上で一意解決できる場合に `healed` を設定して `true` を返します。`ReasonStableIdentity` 候補やフィルター付きセレクターは自動適用されません。 |

### `SelectorWeights`

整数スコアリングの重みと一致しきい値を公開する静的クラスです。

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `AutomationId` | `100` | 自動化 ID の完全一致に対する重みです。 |
| `Name` | `60` | 名前の完全一致に対する重みです（単体で `Threshold` に達します）。 |
| `ControlType` | `60` | コントロール型の完全一致に対する重みです（単体で `Threshold` に達します）。 |
| `NearPath` | `20` | 一致する祖先の自動化 ID に対する重みです。 |
| `Threshold` | `60` | 一致を受け入れるための最小スコアです。 |

## 要素クエリ

### `ElementQuery`

連結可能な相対ステップ、アクション、入力、`DataGrid` ヘルパー、待機、アサーション、スクリーンショットを備えたビジュアルツリー向けの遅延クエリを表す `Graft.Core` の sealed クラスです。

#### スコープ指定と相対走査

| メソッド | 説明 |
| --- | --- |
| `Child` | `selector` に一致する直接の子に絞り込みます。 |
| `ChildByAutomationId` | 指定した自動化 ID を持つ直接の子に絞り込みます。 |
| `ChildByName` | 指定した表示名を持つ直接の子に絞り込みます。 |
| `Descendant` | `selector` に一致する真の子孫に絞り込みます。 |
| `Sibling` | `selector` に一致する兄弟要素に絞り込みます。 |
| `SiblingByAutomationId` | 指定した自動化 ID を持つ兄弟要素に絞り込みます。 |
| `Filter` | 任意の真の子孫セレクター `has`、序数部分文字列 `hasText`、またはその両方で一致要素を絞り込みます。 |
| `Has` | `selector` に一致する真の子孫を含む要素に絞り込みます。 |
| `HasText` | 自身または子孫の `Name` もしくは `Value` に `text`（序数比較）を含む要素に絞り込みます。 |
| `First` | 現在のスコープの最初の一致要素（`Nth(0)`）を選びます。 |
| `Last` | 現在のスコープの最後の一致要素を選びます。 |
| `Nth` | 現在のスコープで 0 始まりの `index` 番目の一致要素を選びます。 |
| `WithWaitOptions` | セレクターと相対ステップを保持したまま、`waitOptions` を紐づけたコピーを返します。 |
| `WithTimeout` | ポーリング間隔と安定性設定を保持したまま、`ActionTimeout` と `ExpectTimeout` の両方を `timeout` に設定したコピーを返します。 |

#### アクション

| メソッド | 説明 |
| --- | --- |
| `InvokeAsync` | 操作可能になるまで待機し、要素を呼び出します。 |
| `RightClickAsync` | 操作可能になるまで待機し、要素を右クリックします。 |
| `DoubleClickAsync` | 操作可能になるまで待機し、`SendInput` で要素をダブルクリックします。 |
| `HoverAsync` | 操作可能になるまで待機し、`SendInput` でポインターを要素上へ移動します。 |
| `DragAsync` | 操作可能になるまで待機し、移動先の自動化 ID や `Selector` へ、または `DragOptions` を用いて要素内でドラッグします。 |
| `ClickAtAsync` | 操作可能になるまで待機し、クリック可能位置から DIP オフセット `offsetX`, `offsetY` の位置を左クリックします。 |
| `WheelAsync` | 操作可能になるまで待機し、`SendInput` でマウスホイールを `delta` 分スクロールします。 |
| `MoveHumanAsync` | 操作可能になるまで待機し、任意の `HumanMouseOptions` を用いてイージング軌道で `durationMs` かけてポインターを移動します。 |
| `ClickHumanAsync` | 操作可能になるまで待機し、イージング軌道で `durationMs` かけて移動してクリックします（`button` 既定値 `"left"`、`pressMs` 既定値 `50`、`HumanMouseOptions` は任意）。 |
| `DoubleClickHumanAsync` | 操作可能になるまで待機し、イージング軌道で `durationMs` かけて移動してダブルクリックします（`pressMs` 既定値 `50`、`intervalMs` 既定値 `80`、`HumanMouseOptions` は任意）。 |
| `DragHumanAsync` | 操作可能になるまで待機し、イージング軌道で対象自動化 ID や `Selector` へ、または要素内でドラッグします（`durationMs`、任意の `DragOptions`、`moveDurationMs` 既定値 `0`、`holdMs` 既定値 `30`、`HumanMouseOptions` は任意）。 |
| `WheelHumanAsync` | 操作可能になるまで待機し、`steps` 段階と `intervalMs` 間隔でマウスホイールをスクロールします（`moveDurationMs` 既定値 `0`）。 |
| `DropFilesAsync` | 操作可能になるまで待機し、`DataFormats.FileDrop` を用いて要素への `paths` ドロップをシミュレートします。 |
| `InvokeOpeningWindowAsync` | `BeginInvoke` で呼び出し、必要に応じて新しいウィンドウを待機（`waitForNewWindow`）して `WindowInfo?` を返します。 |
| `ToggleAsync` | 操作可能になるまで待機し、要素をトグルします。 |
| `ScrollIntoViewAsync` | 存在が確認できるまで待機し、要素（または `index` 番目のリスト項目）を表示範囲内へスクロールして `ElementIdentity` を返します。 |
| `ExpandAsync` | 操作可能になるまで待機し、要素を展開します。 |
| `CollapseAsync` | 操作可能になるまで待機し、要素を折りたたみます。 |

#### 入力と選択

| メソッド | 説明 |
| --- | --- |
| `SetValueAsync` | 操作可能になるまで待機し、値を置き換えます（`redact` フラグは任意）。`Slider` の値はインバリアントカルチャの `double` として解析します。 |
| `SendKeysAsync` | 操作可能になるまで待機し、リテラル文字列 `text` を入力します（`redact` フラグは任意）。 |
| `TypeHumanAsync` | 操作可能になるまで待機し、文字ごとに `delay` の間隔を空けながら `text` を入力します（`redact` フラグは任意）。 |
| `PasteAsync` | 操作可能になるまで待機し、`SendInput` を使わずクリップボード経由で `text` を貼り付けます（`PasteOptions` は任意）。 |
| `PressAsync` | 操作可能になるまで待機し、1 つのキーボードコード文字列（`keys`）を押下します。 |
| `SelectAsync` | 操作可能になるまで待機し、0 始まりの `index` または完全一致する項目名 `key` でリスト／コンボ項目を選択します。 |
| `SelectTreeAsync` | 操作可能になるまで待機し、スラッシュ区切りの自動化 ID `path` に沿って展開し、`TreeView` 内のリーフ項目を選択します。 |
| `SelectManyAsync` | 操作可能になるまで待機し、`ListBox` または `DataGrid` の複数選択を `indexes` で置き換えます（空リストで選択を解除します）。 |
| `SelectMenuAsync` | 操作可能になるまで待機し、メニュールートからスラッシュ区切りの自動化 ID `path` を選択します。 |

#### `DataGrid` 操作

| メソッド | 説明 |
| --- | --- |
| `GetCellTextAsync` | 操作可能になるまで待機し、`row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定したセルの表示テキストを読み取ります。 |
| `SetCellValueAsync` | 操作可能になるまで待機し、`row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定したセルの値を書き込みます（`redact` フラグは任意）。 |
| `SelectCellAsync` | 操作可能になるまで待機し、`row` または `DataGridRowCondition` と、列インデックスまたは `columnKey` で指定したセルを選択します。 |
| `SelectRowAsync` | 操作可能になるまで待機し、`columnKey` のセルが任意の序数一致モード `match` で `value` に一致する行を選択します。 |
| `ClickColumnHeaderAsync` | 操作可能になるまで待機し、`columnKey` に一致する列ヘッダーをクリックします。 |
| `AddRowAsync` | 操作可能になるまで待機し、新しい行を追加します。 |
| `DeleteSelectedRowsAsync` | 操作可能になるまで待機し、選択中の行を削除します。 |
| `ExpectCellTextAsync` | `row` または `DataGridRowCondition` と列インデックスまたは `columnKey` で指定したセルが `expectedText` と等しくなるまで待機します。 |

#### クエリとスクリーンショット

| メソッド | 説明 |
| --- | --- |
| `GetTextAsync` | 存在が確認できるまで待機し、`TreeNode.Name` を返します。 |
| `GetValueAsync` | 存在が確認できるまで待機し、`TreeNode.Value` を返します。 |
| `CountAsync` | このクエリ（相対ステップを含む）に一致する現在の要素数を返します。 |
| `GetAllAsync` | 現在一致するすべての `TreeNode` をツリー順で返します。 |
| `GetAllNamesAsync` | 現在一致するすべての要素の表示名（`TreeNode.Name`）をツリー順で返します。 |
| `GetAllValuesAsync` | 現在一致するすべての要素の値（`TreeNode.Value`）をツリー順で返します。 |
| `IsVisibleAsync` | 待機せず 1 回だけ、要素が存在しかつ表示状態かを調べます。 |
| `IsEnabledAsync` | 待機せず 1 回だけ、要素が存在しかつ有効状態かを調べます。 |
| `ScreenshotAsync` | 存在が確認できるまで待機し、要素の PNG `Screenshot` クリップを取得します（`ScreenshotCaptureOptions` は任意）。要素やその子孫に対して開いている ToolTip や Popup は画面座標系で合成されます。 |
| `ExpectScreenshotAsync` | 存在が確認できるまで待機して PNG クリップを取得し、任意の `ScreenshotExpectOptions` を用いて `baselinePath` と比較して `ScreenshotDiffResult` を返します。 |

#### 待機、強調表示、期待値アサーション

| メソッド | 説明 |
| --- | --- |
| `WaitForAsync` | 要素がビジュアルツリーに現れるまで待機し、`TreeNode` を返します。 |
| `WaitForTransientAsync` | 一時的な要素が出現するまで待機して `TreeNode` をキャプチャし、必要に応じて `TransientWaitOptions` に従い消失するまで待機します。 |
| `WaitForStableAsync` | 連続フレーム間で境界が安定するまで待機し、必要に応じてヒットテストによる遮蔽を確認します（`stableFrames`, `sampleInterval`, `checkOcclusion`, `tolerance`, `timeout`）。 |
| `HighlightAsync` | 存在が確認できるまで待機し、任意の `durationMs`, `label`, `color` を使ってヒットテスト対象外の強調表示アドーナーを描画します。 |
| `ExpectGoneAsync` | 要素が見つからないか非表示になるまで待機します。 |
| `ExpectCountAsync` | 一致する要素数が `expectedCount` と等しくなるまで待機します（`WaitOptions` は任意）。 |
| `ExpectNameAsync` | `TreeNode.Name` が `expectedName` と等しくなるまで待機します。 |
| `ExpectNameContainsAsync` | `TreeNode.Name` が `substring` を含むまで待機します。 |
| `ExpectNameMatchesAsync` | `TreeNode.Name` が正規表現 `pattern` に一致するまで待機します。 |
| `ExpectValueAsync` | `TreeNode.Value` が `expectedValue` と等しくなるまで待機します。 |
| `ExpectToolTipAsync` | 要素の開いている ToolTip テキストが `expectedToolTip` と等しくなるまで待機します。 |
| `ExpectSelectedAsync` | 選択状態が `expectedSelected` と等しくなるまで待機します。 |
| `ExpectExpandedAsync` | 展開状態が `expectedExpanded` と等しくなるまで待機します。 |
| `ExpectCheckedAsync` | チェック状態が `expectedChecked` と等しくなるまで待機します。 |
| `ExpectEnabledAsync` | 有効状態が `expectedEnabled` と等しくなるまで待機します。 |
| `ExpectVisibleAsync` | 表示状態が `expectedVisible` と等しくなるまで待機します。 |
| `ExpectFocusedAsync` | フォーカス状態が `true` になるまで待機します。 |

## スクリーンショットと画像差分

これらの型は `Graft.Core` にあります。

### `Screenshot`

ピクセル寸法、DPI、要素境界、およびリーフ UI 障害物メタデータを保持するキャプチャ済み PNG スクリーンショットを表す sealed クラスです。

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `Format` | プロパティ | `string` | 画像形式です（例: `"png"`）。 |
| `Width` | プロパティ | `int` | 報告されるピクセル幅です。 |
| `Height` | プロパティ | `int` | 報告されるピクセル高さです。 |
| `PixelWidth` | プロパティ | `int` | エンコード済み PNG の正確な整数ピクセル幅です。古いエージェントが省略した場合は `Width` になります。 |
| `PixelHeight` | プロパティ | `int` | エンコード済み PNG の正確な整数ピクセル高さです。古いエージェントが省略した場合は `Height` になります。 |
| `DpiX` | プロパティ | `double?` | キャプチャ対象ビジュアルの水平 DPI です。省略時は `null` です。 |
| `DpiY` | プロパティ | `double?` | キャプチャ対象ビジュアルの垂直 DPI です。省略時は `null` です。 |
| `Bounds` | プロパティ | `IReadOnlyList<ScreenshotElementBounds>` | 同一フレーム内で PNG ピクセル座標として計測された要素境界ボックスの一覧です。 |
| `Obstacles` | プロパティ | `IReadOnlyList<ScreenshotElementBounds>` | 同一フレーム内で PNG ピクセル座標として収集された可視リーフ UI 要素境界の一覧です。 |
| `PngBytes` | プロパティ | `byte[]` | PNG バイト列の防御的コピーです。 |
| `SaveAsync` | メソッド | `Task` | 必要に応じて親ディレクトリを作成し、`PngBytes` を `path` へ書き込みます。 |

### `ScreenshotCaptureOptions`

スクリーンショット取得オプションを制御する sealed クラスです。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `Targets` | `IReadOnlyList<ScreenshotTarget>?` | レンダリングと同一の UI ディスパッチャーフレームで計測するターゲットセレクター一覧です。 |
| `PaddingPx` | `int?` | 要素クリップ周囲の非負ピクセル余白です。レンダリング境界内にクランプされます。ウィンドウキャプチャでは無視されます。 |
| `Background` | `string?` | 背景モードです。`"transparent"`, `"theme"`, `"white"` を受け付けます。 |
| `Dpi` | `double?` | 両軸に適用される固定キャプチャ DPI 上書き値です（`24.0` から `960.0`）。 |
| `IncludeObstacles` | `bool` | `true` のとき、同一の UI ディスパッチャーフレームで可視リーフ UI 境界を収集します。 |

### `ScreenshotTarget`

セレクターと、境界報告用の任意の呼び出し元識別子を組み合わせる sealed クラスです。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `Id` | `string?` | `ScreenshotElementBounds.Id` にそのまま返される任意の識別子です。 |
| `Selector` | `SelectorQuery` | キャプチャ中にアトミックに解決される必須の要素セレクターです。 |

### `ScreenshotCropKind`

`ScreenshotCropSpec` の切り抜きモードを指定する列挙型です。

| 値 | 説明 |
| --- | --- |
| `Rect` | キャプチャ済み PNG 座標系での明示的なピクセル矩形に切り抜きます。 |
| `Targets` | 1 つ以上のワイヤ互換セレクターの結合境界ボックスに切り抜きます。 |
| `Annotations` | すべての注釈を囲む最小の境界ボックスへ自動的に切り抜きます。 |

### `ScreenshotCropSpec`

不変なキャプチャ後切り抜き仕様を表す sealed record です。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `AnnotationsMode` | `annotations` | シナリオ JSON および MCP リクエストにおける注釈自動切り抜きのモード識別文字列です。 |

#### プロパティとメソッド

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `Kind` | プロパティ | `ScreenshotCropKind` | 有効な切り抜きモードです。 |
| `Rect` | プロパティ | `ScreenshotRect?` | `Kind` が `Rect` の場合の明示的ピクセル矩形です。それ以外は `null` です。 |
| `Targets` | プロパティ | `IReadOnlyList<Selector>?` | `Kind` が `Targets` の場合のワイヤ互換ターゲットセレクター一覧です。それ以外は `null` です。 |
| `PaddingPx` | プロパティ | `int` | `Targets` および `Annotations` 向けの非負拡張余白（ピクセル）です。 |
| `FromRect` | 静的メソッド | `ScreenshotCropSpec` | `ScreenshotRect` または明示的な `x`, `y`, `width`, `height` から `Rect` 切り抜きを作成します。 |
| `FromTargets` | 静的メソッド | `ScreenshotCropSpec` | 空でないワイヤ互換セレクターのリストと任意の `paddingPx`（既定値 `0`）から `Targets` 切り抜きを作成します。 |
| `FromAnnotations` | 静的メソッド | `ScreenshotCropSpec` | 任意の `paddingPx`（既定値 `0`）付きで `Annotations` 切り抜きを作成します。 |
| `Equals` | メソッド | `bool` | 切り抜きモード、矩形、余白、正規化されたターゲットキーを比較します。 |

### `ScreenshotDiffResult`

`ExpectScreenshotAsync` が返す sealed クラスです。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `Matched` | `bool` | 必須。キャプチャがしきい値内に収まったか、ベースラインが更新された場合に `true` です。 |
| `Width` | `int` | 必須。キャプチャしたスクリーンショットのピクセル幅です。 |
| `Height` | `int` | 必須。キャプチャしたスクリーンショットのピクセル高さです。 |
| `DiffPixelCount` | `int` | 必須。`ChannelTolerance` を超えたマスク外ピクセル数です。 |
| `TotalPixelCount` | `int` | 必須。総ピクセル数（`Width * Height`）です。 |
| `DiffPixelRatio` | `double` | 必須。総ピクセル数に対する不一致ピクセル数の比率（`0.0` から `1.0`）です。 |
| `BaselinePath` | `string` | 必須。ベースライン PNG ファイルの解決済みフルパスです。 |
| `ActualPath` | `string?` | 不一致時に書き出された `.actual.png` 成果物のフルパスです。一致時は `null` です。 |
| `DiffPath` | `string?` | 同一寸法の不一致時に書き出された `.diff.png` 成果物のフルパスです。それ以外は `null` です。 |
| `BaselineUpdated` | `bool` | 必須。比較ではなくベースラインを作成または上書きした場合に `true` です。 |

### `ScreenshotExpectOptions`

ピクセル比較のしきい値とベースライン更新を設定する sealed クラスです。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `UpdateSnapshotsEnvironmentVariable` | `GRAFT_UPDATE_SNAPSHOTS` | `1` または `true`（大文字・小文字を区別しない）が設定されているときにベースラインの作成または上書きを有効にする環境変数です。 |

#### プロパティ

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `ChannelTolerance` | `int` | `0` | チャネルごとに許容する絶対差の上限です（`0` から `255`）。 |
| `MaxDiffPixelRatio` | `double` | `0.0` | 総ピクセル数に対する不一致ピクセル比率の上限です（`0.0` から `1.0`）。 |
| `MaxDiffPixels` | `int?` | `null` | 許容する不一致ピクセル数の上限です（`>= 0`、任意）。 |
| `MaskRegions` | `IReadOnlyList<ScreenshotMaskRegion>?` | `null` | 比較から除外し、差分出力で中立化するピクセル座標系の矩形一覧です。 |
| `UpdateBaseline` | `bool` | `false` | `true` のとき、比較せずにベースライン PNG を作成または上書きします。 |
| `DiffOutputDirectory` | `string?` | `null` | `.actual.png` と `.diff.png` の出力ディレクトリです。`null` の場合はベースラインのディレクトリを使用します。 |
| `CaptureOptions` | `ScreenshotCaptureOptions?` | `null` | スクリーンショット取得へ転送する任意のキャプチャオプションです。 |

### `ScreenshotMaskRegion`

ピクセル差分比較から除外する軸平行矩形を定義する readonly record struct です。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `X` | `int` | PNG ピクセル単位の 0 始まり左座標です（非負）。 |
| `Y` | `int` | PNG ピクセル単位の 0 始まり上座標です（非負）。 |
| `Width` | `int` | PNG ピクセル単位の幅です（正の値）。 |
| `Height` | `int` | PNG ピクセル単位の高さです（正の値）。 |

### `ScreenshotRect`

左上 `(0, 0)` を原点とする PNG ピクセル座標系の軸平行矩形を定義する readonly record struct です。

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `X` | プロパティ | `int` | PNG ピクセル単位の 0 始まり左座標です。JSON 名は `"x"` です。 |
| `Y` | プロパティ | `int` | PNG ピクセル単位の 0 始まり上座標です。JSON 名は `"y"` です。 |
| `Width` | プロパティ | `int` | PNG ピクセル単位の幅です。JSON 名は `"width"` です。 |
| `Height` | プロパティ | `int` | PNG ピクセル単位の高さです。JSON 名は `"height"` です。 |
| `IsValid` | プロパティ | `bool` | `X >= 0`, `Y >= 0`, `Width > 0`, `Height > 0` のとき `true` です。 |
| `IsWithin` | メソッド | `bool` | 有効であり、かつ `imageWidth` × `imageHeight` の範囲内に完全に収まる場合に `true` を返します。 |

## 診断情報とタイムライン

診断関連の型は `Graft.Core.Diagnostics` に、タイムライン設定の型は `Graft.Core` にあります。

### `FailureReport`

要素クエリまたはセッション操作が失敗したときに `Graft.Core` が組み立てる sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Step` | `string` | `"step"` | 必須。`FailureSteps` の失敗ステップ ID です。 |
| `StepPath` | `IReadOnlyList<string>?` | `"stepPath"` | 最も外側から最も内側までの有効なステップのパンくずリストです。 |
| `StepDescription` | `string?` | `"stepDescription"` | 最も内側の有効なステップの説明です。`null` の場合は省略されます。 |
| `Expected` | `string?` | `"expected"` | 該当する場合の期待値の説明です。 |
| `Actual` | `string?` | `"actual"` | 該当する場合の実測値の説明です。 |
| `TimedOut` | `bool` | `"timedOut"` | タイムアウトが原因で失敗した場合に `true` です。 |
| `Selector` | `FailureReportSelector` | `"selector"` | 必須。対象セレクターのスナップショットです（セッション単位の失敗では空）。 |
| `RecentOperations` | `IReadOnlyList<OperationLogEntry>?` | `"recentOperations"` | 失敗に至る直近の操作一覧です（古い順）。 |
| `Tree` | `TreeNode?` | `"tree"` | 取得できた場合の、失敗時点周辺のビジュアルツリールートです。 |
| `ScreenshotPath` | `string?` | `"screenshotPath"` | 失敗時にキャプチャした `%TEMP%\graft-fail-<guid>.png` のパスです。Graft はこのファイルを削除しません。 |
| `HealingCandidates` | `IReadOnlyList<HealingCandidate>?` | `"healingCandidates"` | 解決失敗時に提案される順位付け済み代替セレクターの一覧です。 |
| `TreeDiff` | `TreeDiff?` | `"treeDiff"` | ベースラインが存在する場合の、直近の成功したツリーとの差分です。 |
| `AppDiagnostics` | `IReadOnlyList<AppDiagnosticEntry>?` | `"appDiagnostics"` | 失敗前にキャプチャされたランタイム診断情報の一覧です。 |
| `Failures` | `IReadOnlyList<FailureReport>?` | `"failures"` | `SoftAssertScope` の集約レポート内に収集された個別レポートの一覧です。 |

### `FailureReportJson`

`FailureReport` 用の JSON シリアライズヘルパーを提供する静的クラスです。

| メンバー | 種別 | 説明 |
| --- | --- | --- |
| `Options` | static readonly フィールド（`JsonSerializerOptions`） | `null` 値を省略し明示的なプロパティ名を使用する読み取り専用シリアライザーオプションです。 |
| `Serialize` | メソッド | `FailureReport` を UTF-8 JSON テキストへシリアライズします。 |
| `Deserialize` | メソッド | UTF-8 JSON テキストを `FailureReport` へデシリアライズします。無効な JSON や必須項目の欠落時は `JsonException` をスローします。 |

### `FailureReportSelector`

`FailureReport` 内でシリアライズ可能なセレクターのスナップショットを保持する sealed クラスです。

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `AutomationId` | プロパティ | `string?` | 自動化 ID 条件です。JSON 名は `"automationId"` です。 |
| `Name` | プロパティ | `string?` | 名前条件です。JSON 名は `"name"` です。 |
| `ControlType` | プロパティ | `string?` | コントロール型条件です。JSON 名は `"controlType"` です。 |
| `NearAutomationId` | プロパティ | `string?` | 近傍パスの祖先自動化 ID 条件です。JSON 名は `"nearAutomationId"` です。 |
| `Nth` | プロパティ | `int?` | 条件を満たす一致要素中の 0 始まりインデックスです。JSON 名は `"nth"` です。 |
| `Has` | プロパティ | `FailureReportSelector?` | 入れ子の子孫フィルターセレクターです。JSON 名は `"has"` です。 |
| `HasText` | プロパティ | `string?` | 入れ子の表示テキスト部分文字列フィルターです。JSON 名は `"hasText"` です。 |
| `Child` | プロパティ | `FailureReportSelector?` | 直接の子セレクターです。JSON 名は `"child"` です。 |
| `Descendant` | プロパティ | `FailureReportSelector?` | 真の子孫セレクターです。JSON 名は `"descendant"` です。 |
| `RelativeSteps` | プロパティ | `IReadOnlyList<FailureReportRelativeStep>?` | このセレクターに付加された相対走査ステップ一覧です。JSON 名は `"relativeSteps"` です。 |
| `FromSelector` | 静的メソッド | `FailureReportSelector` | ライブ `Selector` から条件をコピーします。 |
| `ToSelector` | メソッド | `Selector` | 同じ条件を持つライブ `Selector` を再構築します。 |

### `FailureReportRelativeStep`

`FailureReportSelector` 内の 1 つの相対ステップを表す sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Kind` | `string` | `"kind"` | 必須。`"child"`, `"descendant"`, `"sibling"`, `"filter"`, `"nth"`, `"last"` のいずれかです。 |
| `Selector` | `FailureReportSelector?` | `"selector"` | `child`, `descendant`, `sibling`, `filter` ステップ用のセレクター条件です。 |
| `Text` | `string?` | `"text"` | `filter` ステップ用の表示テキスト部分文字列です。 |
| `Index` | `int?` | `"index"` | `nth` ステップ用の 0 始まりインデックスです。 |

### `FailureSteps`

すべての安定した `FailureReport.Step` 文字列定数を定義する静的クラスです。

| 定数 | 値 | 定数 | 値 |
| --- | --- | --- | --- |
| `ActivateWindow` | `activateWindow` | `GetLastMessageBox` | `getLastMessageBox` |
| `AddRow` | `addRow` | `GetTree` | `getTree` |
| `AdvanceTime` | `advanceTime` | `Handshake` | `handshake` |
| `ArmMessageBox` | `armMessageBox` | `Highlight` | `highlight` |
| `ArmOpenFile` | `armOpenFile` | `Hover` | `hover` |
| `ArmOpenFileCancel` | `armOpenFileCancel` | `Invoke` | `invoke` |
| `ArmOpenFolder` | `armOpenFolder` | `InvokeOpeningWindow` | `invokeOpeningWindow` |
| `ArmOpenFolderCancel` | `armOpenFolderCancel` | `ListWindows` | `listWindows` |
| `ArmSaveFile` | `armSaveFile` | `MoveHuman` | `moveHuman` |
| `ArmSaveFileCancel` | `armSaveFileCancel` | `MoveWindow` | `moveWindow` |
| `ClearDiagnostics` | `clearDiagnostics` | `Paste` | `paste` |
| `ClearHighlight` | `clearHighlight` | `PressKeys` | `pressKeys` |
| `ClickAt` | `clickAt` | `ResetClock` | `resetClock` |
| `ClickColumnHeader` | `clickColumnHeader` | `ResizeWindow` | `resizeWindow` |
| `ClickHuman` | `clickHuman` | `RightClick` | `rightClick` |
| `Collapse` | `collapse` | `Screenshot` | `screenshot` |
| `DeleteSelectedRows` | `deleteSelectedRows` | `ScrollIntoView` | `scrollIntoView` |
| `DoubleClick` | `doubleClick` | `Select` | `select` |
| `DoubleClickHuman` | `doubleClickHuman` | `SelectCell` | `selectCell` |
| `Drag` | `drag` | `SelectMany` | `selectMany` |
| `DragHuman` | `dragHuman` | `SelectMenu` | `selectMenu` |
| `DropFiles` | `dropFiles` | `SelectRow` | `selectRow` |
| `Expand` | `expand` | `SelectTree` | `selectTree` |
| `ExpectCellText` | `expectCellText` | `SendKeys` | `sendKeys` |
| `ExpectChecked` | `expectChecked` | `SetCellValue` | `setCellValue` |
| `ExpectCount` | `expectCount` | `SetFixedTime` | `setFixedTime` |
| `ExpectDialogConsumed` | `expectDialogConsumed` | `SetValue` | `setValue` |
| `ExpectEnabled` | `expectEnabled` | `SetWindowState` | `setWindowState` |
| `ExpectExpanded` | `expectExpanded` | `Shutdown` | `shutdown` |
| `ExpectFocused` | `expectFocused` | `SoftAssert` | `softAssert` |
| `ExpectGone` | `expectGone` | `SwitchWindow` | `switchWindow` |
| `ExpectName` | `expectName` | `Toggle` | `toggle` |
| `ExpectNameContains` | `expectNameContains` | `TypeHuman` | `typeHuman` |
| `ExpectNameMatches` | `expectNameMatches` | `Wait` | `wait` |
| `ExpectNoBindingErrors` | `expectNoBindingErrors` | `WaitFor` | `waitFor` |
| `ExpectNoUnhandledExceptions` | `expectNoUnhandledExceptions` | `WaitForStable` | `waitForStable` |
| `ExpectScreenshot` | `expectScreenshot` | `WaitForTransient` | `waitForTransient` |
| `ExpectSelected` | `expectSelected` | `WaitForWindow` | `waitForWindow` |
| `ExpectToolTip` | `expectToolTip` | `WaitForWindowClosed` | `waitForWindowClosed` |
| `ExpectValue` | `expectValue` | `Wheel` | `wheel` |
| `ExpectVisible` | `expectVisible` | `WheelHuman` | `wheelHuman` |
| `GetCellText` | `"getCellText"` | | |
| `GetDiagnostics` | `"getDiagnostics"` | | |
| `GetDialogArms` | `"getDialogArms"` | | |

### `HealingCandidate`

解決失敗時に提案される 1 つの代替セレクターを表す sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Score` | `int` | `"score"` | 必須。ビジュアルツリーに対するスコアです。 |
| `Selector` | `FailureReportSelector` | `"selector"` | 必須。代替セレクターの条件です。 |
| `Reason` | `string` | `"reason"` | 必須。`"relaxed"` や `"stableIdentity"` などの理由ラベルです。 |

### `OperationLog`

直近のコントローラー操作のスレッドセーフなリングバッファを実装する sealed クラスです。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `DefaultCapacity` | `32` | 保持する既定のエントリ数です。 |
| `RedactedValue` | `[redacted]` | 入力が墨消しされる際にログ、タイムライン、失敗レポート、MCP ペイロードへ書き込まれるプレースホルダーです。 |

#### メソッド

| メソッド | 説明 |
| --- | --- |
| `Record` | `action`（`FailureSteps` の値）と任意の `detail` でエントリを追記します。上限到達時は最も古いエントリを削除します。 |
| `Snapshot` | 記録済みの `OperationLogEntry` のコピー配列を古い順で返します。 |

### `OperationLogEntry`

`OperationLog` の 1 エントリを表す sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `At` | `DateTimeOffset` | `"at"` | エントリが記録された UTC タイムスタンプです。 |
| `Action` | `string` | `"action"` | 必須。`FailureSteps` のアクション ID です。 |
| `Detail` | `string?` | `"detail"` | 任意の短い詳細文字列です。 |

### `TreeDiff`

直近の成功したビジュアルツリーと失敗時点のビジュアルツリーの差分を表す sealed クラスです。一意な `automationId` がある場合はそれでノードを識別し、ない場合はルートからのパスを使用します。`runtimeId` は無視されます。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Added` | `IReadOnlyList<TreeDiffEntry>` | `"added"` | 必須。失敗時点のツリーのみに存在するノード一覧です。 |
| `Removed` | `IReadOnlyList<TreeDiffEntry>` | `"removed"` | 必須。ベースラインツリーのみに存在するノード一覧です。 |
| `Changed` | `IReadOnlyList<TreeDiffChange>` | `"changed"` | 必須。両方のツリーに存在し、属性が変化したノード一覧です。 |

### `TreeDiffEntry`

追加または削除された 1 つのノードを表す sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Path` | `string` | `"path"` | 必須。安定パスまたは一意な自動化 ID です。 |
| `Node` | `TreeDiffNode` | `"node"` | 必須。子要素を持たないフラットなスナップショットです。 |

### `TreeDiffChange`

一致したノード上で変化した項目を記述する sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `Path` | `string` | `"path"` | 必須。安定パスまたは一意な自動化 ID です。 |
| `Fields` | `IReadOnlyList<string>` | `"fields"` | 必須。固定順（`controlType`, `name`, `automationId`, `bounds`, `enabled`, `visible`, `focused`, `selected`, `expanded`, `checked`, `value`, `toolTip`）での差分項目名一覧です。 |
| `Before` | `TreeDiffNode` | `"before"` | 必須。ベースラインノードのスナップショットです。 |
| `After` | `TreeDiffNode` | `"after"` | 必須。失敗時点ノードのスナップショットです。 |

### `TreeDiffNode`

子要素を持たないフラットな要素スナップショットを保持する sealed クラスです。

| プロパティ | 型 | JSON 名 | 説明 |
| --- | --- | --- | --- |
| `ControlType` | `string` | `"controlType"` | 必須。コントロール型ラベルです。 |
| `Name` | `string` | `"name"` | 必須。表示名です。 |
| `AutomationId` | `string` | `"automationId"` | 必須。自動化 ID、または空文字列です。 |
| `Bounds` | `ElementBounds` | `"bounds"` | 必須。ウィンドウクライアント領域の論理 DIP 単位での境界です。 |
| `Enabled` | `bool` | `"enabled"` | 有効状態のとき `true` です。 |
| `Visible` | `bool` | `"visible"` | 表示状態のとき `true` です。 |
| `Focused` | `bool` | `"focused"` | フォーカス状態のとき `true` です。 |
| `Selected` | `bool?` | `"selected"` | 任意の選択状態です。`null` の場合は省略されます。 |
| `Expanded` | `bool?` | `"expanded"` | 任意の展開状態です。`null` の場合は省略されます。 |
| `Checked` | `bool?` | `"checked"` | 任意のチェック状態です。`null` の場合は省略されます。 |
| `Value` | `string?` | `"value"` | 任意の文字列値です。`null` の場合は省略されます。 |
| `ToolTip` | `string?` | `"toolTip"` | 任意の開いている ToolTip テキストです。`null` の場合は省略されます。 |

### `TreeDiffer`

境界許容誤差 `0.01` DIP で 2 つの `TreeNode` ツリーを比較する静的クラスです。

| メソッド | 説明 |
| --- | --- |
| `Diff` | `before` と `after` の `TreeNode` ルートを比較し、`TreeDiff` を返します。 |

### `TimelineOptions`

`GraftSession` 上でオプトインのタイムライン記録（`frames/`, `timeline.json`, `index.html`）を有効にする `Graft.Core` の sealed クラスです。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `DefaultFrameDelayMilliseconds` | `800` | HTML ビューアーにおけるフレームごとの既定表示時間（ミリ秒）です。 |
| `DefaultMaxFrames` | `500` | セッションごとにキャプチャする既定の最大フレーム数です。 |

#### プロパティ

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `OutputDirectory` | `string` | 必須 | `frames/`, `timeline.json`, `index.html` の出力先ディレクトリです。 |
| `Retention` | `TimelineRetention` | `Always` | 成果物を常に残すか、Graft 失敗時のみ残すかを制御します。 |
| `FrameDelayMilliseconds` | `int` | `800` | HTML ビューアーの既定フレーム遅延（ミリ秒）です。 |
| `MaxFrames` | `int` | `500` | キャプチャする最大フレーム数です。0 以下の場合は `DefaultMaxFrames` に戻ります。 |
| `AutoHighlight` | `bool` | `false` | `true` のとき、タイムラインキャプチャ中に操作ターゲットを自動で強調表示します。 |
| `HighlightDurationMs` | `int` | `600` | `AutoHighlight` が `true` のときの強調表示時間（ミリ秒、非負）です。 |

### `TimelineRetention`

タイムライン成果物をいつ保持するかを指定する `Graft.Core` の列挙型です。

| 値 | 整数値 | 説明 |
| --- | --- | --- |
| `Always` | `0` | セッション終了後も PNG フレームと HTML ビューアーを保持します（既定値）。 |
| `OnFailure` | `1` | Graft の失敗が発生した場合のみ成果物を保持し、正常終了時は破棄します。 |

## オプションと補助型

これらの型は `Graft.Core` にあります。

### `LaunchOptions`

`Application.LaunchAsync` を設定する sealed クラスです。

#### 定数

| 定数 | 値 | 説明 |
| --- | --- | --- |
| `DefaultConfiguration` | `GraftTest` | `Configuration` が省略または空白のみのときに使用される MSBuild 構成です。 |

#### プロパティとメソッド

| メンバー | 種別 | 型 | 既定値 | 説明 |
| --- | --- | --- | --- | --- |
| `DefaultTimeout` | 静的プロパティ | `TimeSpan` | 30 秒 | 既定の起動およびハンドシェイクタイムアウトです。 |
| `DefaultShutdownTimeout` | 静的プロパティ | `TimeSpan` | 5 秒 | 強制終了前に正常終了を待機する既定時間です。 |
| `AppPath` | プロパティ | `string` | 必須 | 実行ファイルまたは `.csproj` ファイルのパスです。 |
| `PipeName` | プロパティ | `string?` | `null` | 名前付きパイプ名です。`null` の場合は一意な `"graft-<guid>"` 名を生成します。 |
| `Token` | プロパティ | `string?` | `null` | 接続トークンのシークレットです。`null` の場合は 128 ビットのランダム 16 進文字列を生成します。 |
| `Timeout` | プロパティ | `TimeSpan` | `DefaultTimeout` | プロセス起動、接続、ハンドシェイク全体の予算時間です。 |
| `GracefulShutdown` | プロパティ | `bool` | `true` | 強制終了前に `DisposeAsync` で正常終了を要求します。 |
| `ShutdownTimeout` | プロパティ | `TimeSpan` | `DefaultShutdownTimeout` | 正常終了の最大待機時間です。`TimeSpan.Zero` はただちに強制終了します。 |
| `Configuration` | プロパティ | `string` | `DefaultConfiguration` | `.csproj` を起動するときに使用する MSBuild 構成です。 |
| `WorkingDirectory` | プロパティ | `string?` | `null` | 子プロセス用の任意の作業ディレクトリです。 |
| `Arguments` | プロパティ | `IReadOnlyList<string>?` | `null` | `ProcessStartInfo.ArgumentList` 経由で渡される任意のコマンドライン引数です。 |
| `NoBuild` | プロパティ | `bool` | `false` | `.csproj` の起動時に `dotnet run` へ `--no-build` を渡します。 |
| `InitialWindowWidth` | プロパティ | `int?` | `null` | 任意の初期ウィンドウ幅（DIP）です。`InitialWindowHeight` と組で指定する必要があります。 |
| `InitialWindowHeight` | プロパティ | `int?` | `null` | 任意の初期ウィンドウ高さ（DIP）です。`InitialWindowWidth` と組で指定する必要があります。 |
| `InitialWindowX` | プロパティ | `int?` | `null` | 任意の初期ウィンドウ左座標（DIP）です。`InitialWindowY` と組で指定する必要があります。 |
| `InitialWindowY` | プロパティ | `int?` | `null` | 任意の初期ウィンドウ上座標（DIP）です。`InitialWindowX` と組で指定する必要があります。 |
| `Timeline` | プロパティ | `TimelineOptions?` | `null` | 任意のセッションタイムライン記録設定です。 |
| `Environment` | プロパティ | `IReadOnlyDictionary<string, string>?` | `null` | 子プロセスへマージする追加環境変数です。予約済み Graft 変数は上書きできません。 |
| `NormalizeConfiguration` | 静的メソッド | `string` | 該当なし | `configuration` が空白以外ならその値を、そうでなければ `DefaultConfiguration` を返します。 |

### `WaitOptions`

タイムアウト、ポーリング間隔、安定性チェックを設定する sealed クラスです。

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `DefaultActionTimeout` | `TimeSpan`（static） | 5 秒 | 既定のアクション前待機タイムアウトです。 |
| `DefaultExpectTimeout` | `TimeSpan`（static） | 10 秒 | 既定の期待値ポーリングタイムアウトです。 |
| `DefaultPollInterval` | `TimeSpan`（static） | 100 ms | 既定の `getTree` ポーリング間隔です。 |
| `ActionTimeout` | `TimeSpan` | `DefaultActionTimeout` | `InvokeAsync` などのアクション前のタイムアウトです。 |
| `ExpectTimeout` | `TimeSpan` | `DefaultExpectTimeout` | 期待値・アサーションのポーリングタイムアウトです。 |
| `PollInterval` | `TimeSpan` | `DefaultPollInterval` | `getTree` ポーリング間の遅延です。 |
| `RequireStable` | `bool` | `false` | ポインター操作や呼び出しアクション前に要素境界が安定するのを待機します。 |
| `RequireUnoccluded` | `bool` | `false` | ポインター操作や呼び出しアクション前にヒットテストによる遮蔽を確認します。 |
| `StableFrames` | `int` | `3` | 安定性チェックが有効なときに必要な連続静止サンプル数です。 |
| `StabilitySampleInterval` | `TimeSpan` | 16 ms | 安定性サンプル間の間隔です。 |
| `StabilityTolerance` | `double` | `0.01` | 2 つの静止サンプル間で許容される境界変化量の上限（DIP）です。 |

### `TransientWaitOptions`

`ElementQuery.WaitForTransientAsync` を設定する sealed クラスです。

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `Appear` | `WaitOptions?` | `null` | 出現フェーズの待機オプションです。`null` の場合はセッションの `WaitOptions` を使用します。 |
| `Disappear` | `WaitOptions?` | `null` | 消失フェーズの待機オプションです。`null` の場合はセッションの `WaitOptions` を使用します。 |
| `ExpectDisappear` | `bool` | `true` | `true` のとき、出現後に一致要素が消失するまで待機します。 |
| `Predicate` | `Func<TreeNode, bool>?` | `null` | 出現および消失の両ポーリングで適用する任意のフィルター述語です。 |

### `DragOptions`

`drag` および `dragHuman` のボタン、修飾キー、座標原点を設定する sealed record です。

| メンバー | 種別 | 型 | 既定値 | 説明 |
| --- | --- | --- | --- | --- |
| `Default` | 静的プロパティ | `DragOptions` | 左ボタン、中央原点 | 修飾キーとオフセットのない既定のドラッグオプションです。 |
| `Button` | プロパティ | `string` | `"left"` | マウスボタンです。`"left"`, `"right"`, `"middle"` を受け付けます。 |
| `Modifiers` | プロパティ | `IReadOnlyList<string>?` | `null` | ドラッグ中に押し続ける任意の修飾キーです（`Control` または `Ctrl`, `Shift`, `Alt`）。 |
| `Origin` | プロパティ | `string` | `"center"` | 座標原点です。`"center"`, `"topLeft"`, `"ratio"` を受け付けます。 |
| `FromOffsetX` | プロパティ | `double?` | `null` | 開始位置の任意の水平座標または DIP オフセットです。 |
| `FromOffsetY` | プロパティ | `double?` | `null` | 開始位置の任意の垂直座標または DIP オフセットです。 |
| `ToOffsetX` | プロパティ | `double?` | `null` | 終了位置の任意の水平座標または DIP オフセットです。 |
| `ToOffsetY` | プロパティ | `double?` | `null` | 終了位置の任意の垂直座標または DIP オフセットです。 |
| `ByCenterOffset` | 静的メソッド | `DragOptions` | 該当なし | 開始・終了位置の中心からの DIP オフセットを使った検証済みオプションを作成します。 |
| `ByTopLeft` | 静的メソッド | `DragOptions` | 該当なし | 左上からの非負 DIP 座標を使った検証済みオプションを作成します。 |
| `ByRatio` | 静的メソッド | `DragOptions` | 該当なし | `0.0` から `1.0` の正規化座標を使った検証済みオプションを作成します。 |

### `HumanMouseOptions`

人間らしいペースでのマウス操作向けのイージング軌道パラメーターを設定する sealed record です。

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `Default` | `HumanMouseOptions`（static） | 直線の ease-in-out | オフセットなしの既定の軌道です。 |
| `Steps` | `int?` | `null` | 正の明示的ステップ数です。`null` の場合は約 60 Hz で時間から算出します。 |
| `Easing` | `string` | `"easeInOut"` | イージング曲線です。`"easeInOut"` または `"linear"` を受け付けます。 |
| `Curvature` | `double` | `0` | 二次ベジェ曲線の曲率オフセット比です（直線の場合は `0`）。 |
| `OffsetX` | `double` | `0` | 要素のクリック可能位置からの水平 DIP オフセットです。 |
| `OffsetY` | `double` | `0` | 要素のクリック可能位置からの垂直 DIP オフセットです。 |

### `PasteOptions`

`ElementQuery.PasteAsync` を設定する sealed クラスです。

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `RestoreClipboard` | `bool` | `true` | 貼り付け後に元のクリップボード内容を復元します。 |
| `Redact` | `bool` | `false` | ログ、タイムライン、失敗レポート内で貼り付けテキストを墨消しします。`PasswordBox` が対象の場合は常に墨消しされます。 |

### `CanvasPadding`

切り抜き後のスクリーンショット周囲に適用する非負の外側ピクセル余白を表す readonly record struct です。

| メンバー | 種別 | 型 | 説明 |
| --- | --- | --- | --- |
| `Zero` | 静的プロパティ | `CanvasPadding` | 4 辺すべてが `0` のインスタンスです。 |
| `Top` | プロパティ | `int` | 非負の上余白（ピクセル）です。JSON 名は `"top"` です。 |
| `Right` | プロパティ | `int` | 非負の右余白（ピクセル）です。JSON 名は `"right"` です。 |
| `Bottom` | プロパティ | `int` | 非負の下余白（ピクセル）です。JSON 名は `"bottom"` です。 |
| `Left` | プロパティ | `int` | 非負の左余白（ピクセル）です。JSON 名は `"left"` です。 |
| `IsZero` | プロパティ | `bool` | 4 辺すべてが `0` のとき `true` です。 |
| `Uniform` | 静的メソッド | `CanvasPadding` | 全辺に同一の非負ピクセル値 `all` を持つ余白を作成します。 |
| `Deconstruct` | メソッド | `void` | `top`, `right`, `bottom`, `left` を出力します。 |

### `DataGridRowCondition`

列ヘッダーと表示テキストで `DataGrid` の行を特定する sealed record です。

| プロパティ | 型 | 既定値 | 説明 |
| --- | --- | --- | --- |
| `ColumnKey` | `string` | 必須 | 行を特定するために使用する列ヘッダーテキストです。 |
| `Value` | `string` | 必須 | 一致対象のセル表示テキストです。空文字列は `"exact"` では許可され、`"contains"` では拒否されます。 |
| `Match` | `string` | `"exact"` | 序数一致モードです。`"exact"` または `"contains"` を受け付けます。 |

## テストユーティリティ

### `GraftAppFixture`

`IAsyncLifetime` を実装する `Graft.TestUtilities` の抽象クラスです。テストアセンブリ内でサブクラス化し、`CreateLaunchOptions` をオーバーライドして、`ICollectionFixture<T>` を実装する xUnit の `[CollectionDefinition(Name, DisableParallelization = true)]` に紐づけて使用します。複数のテストアセンブリで `SendInput` を使用する場合は `dotnet test -m:1` を使用してください。

| メンバー | 種別 | 可視性 | 説明 |
| --- | --- | --- | --- |
| `Session` | プロパティ（`GraftSession`） | Public | コレクション開始後に利用可能な起動済みセッションです。初期化前または起動失敗後は `InvalidOperationException` をスローします。 |
| `InitializeAsync` | メソッド | Public | アクティブなセッションがない場合に、`CreateLaunchOptions` と `LaunchAsync` を 1 回呼び出します。 |
| `ConfigureReset` | メソッド | Public | `ResetAsync` が実行するオプトインコールバック（`Func<GraftSession, CancellationToken, Task>?`）を登録します。解除するには `null` を渡します。 |
| `ResetAsync` | メソッド | Public | 登録済みリセットハンドラーが設定されていれば実行し、その後に `OnResetAsync` を呼び出します。アクティブなセッションがない場合は `InvalidOperationException` をスローします。 |
| `DisposeAsync` | メソッド | Public | 所有している `GraftSession` を破棄し、参照をクリアします。 |
| `CreateLaunchOptions` | メソッド | Protected abstract | `Application.LaunchAsync` に渡す `LaunchOptions` を返します。 |
| `OnResetAsync` | メソッド | Protected virtual | `ResetAsync` 中に設定済みコールバックの後で実行されるフックです。既定では完了済みタスクを返します。 |
| `LaunchAsync` | メソッド | Protected virtual | `Application.LaunchAsync` を呼び出します。単体テストでプロセス起動を回避する場合にオーバーライドします。 |
