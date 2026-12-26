# MCP サーバーリファレンス

`Graft.McpServer` は、stdio 経由の Model Context Protocol (MCP) サーバーを `graft-mcp` という .NET グローバルツールまたはローカルツールとしてパッケージ化したものです。ターゲットフレームワークは `net8.0`（`RollForward` は `Major`）で、`Graft.Core` を利用する 82 個のツールを公開します。

## 起動方法

パッケージ化された `graft-mcp` コマンドをインストールして実行するか、ソースからプロジェクトを直接起動します。

```bash
dotnet tool install -g Graft.McpServer
graft-mcp
```

ソースのチェックアウトから実行する場合は、stdio 経由で実行可能プロジェクトを起動します。

```bash
dotnet run --project src/Graft.McpServer
```

標準出力には MCP プロトコルフレームが流れます。`Trace` 以上のすべてのコンソールログ出力は、ホストによって標準エラー出力へ送られます。

## パス制限（`McpPathPolicy`）

`McpPathPolicy` は、呼び出し元から渡されるすべてのファイルシステムパスを、許可されたルートディレクトリの一覧内に制限します。相対パスはサーバーの作業ディレクトリを基準に解決されます。

| 環境変数 | 定数 | 動作 |
| --- | --- | --- |
| `GRAFT_MCP_ALLOWED_ROOTS` | `AllowedRootsEnvironmentVariable` | 許可するルートディレクトリを `Path.PathSeparator`（Windows では `;`、Unix では `:`）区切りで指定します。未設定または空白の場合は、サーバーのカレント作業ディレクトリが既定値になります。 |
| `GRAFT_MCP_ALLOW_ANY_PATH` | `AllowAnyPathEnvironmentVariable` | `1` を設定すると、許可ルートによるパス制限を無効にします。 |

`McpPathPolicy` の公開メンバーは次のとおりです。

- `GetAllowedRoots` は、有効なルートの正規化済みフルパスを返します。制限が無効な場合は空のリストを返します。
- `EnsureAllowed` は、指定された 1 つのパスを検証して正規化済みのフルパスを返します。パスが無効な場合や許可ルート外にある場合は、コード `action.failed` の `GraftException` をスローします。
- `EnsureScenarioAllowed` は、入れ子の `group` ステップを含め、`ScenarioDocument` 内のすべてのパスを検証します。
- `CanonicalizeScenario` は、検証済みのパスを正規化済みのフルパスに置き換えた `ScenarioDocument` のコピーを返します。

`McpPathPolicy` は、次のパス入力を検証します。

| ツール | 検証対象のパス入力 |
| --- | --- |
| `graft_launch` | `appPath`、`workingDirectory` |
| `graft_run_scenario` | `scenarioPath`、`appPath`、`resultPath`、およびシナリオフィールドの `launch.appPath`（ツールの `appPath` 上書きが指定されている場合はスキップ）、`launch.workingDirectory`、`screenshot.path`、`screenshot.sidecarPath`、`expectScreenshot.baselinePath`、`expectScreenshot.diffOutputDir`、`armOpenFile.path`、`armOpenFile.paths`、`armSaveFile.path`、`armOpenFolder.path`、`dropFiles.paths` |
| `graft_screenshot` | `path`、`sidecarPath` |
| `graft_expect_screenshot` | `baselinePath`、`diffOutputDir` |
| `graft_arm_open_file` | `path` |
| `graft_arm_open_files` | `paths` |
| `graft_arm_save_file` | `path` |
| `graft_arm_open_folder` | `path` |
| `graft_drop_files` | `paths` |

Windows では、`McpPathPolicy` はデバイスパスプレフィックス（`\\?\` および `\\.\`）を拒否し、NTFS 代替データストリームをブロックするため、先頭の 1 文字の ASCII ドライブレター指定子以外に含まれる `:` も拒否します。リパースポイントとシンボリックリンクは最大 32 ホップ（`MaxLinkHops`）まで解決します。`GRAFT_MCP_ALLOWED_ROOTS` に空でない値を指定した結果、ルートエントリが 0 件になった場合は、コード `action.failed` の `GraftException` をスローします。

## セッションライフサイクル（`GraftSessionHub`）

`GraftSessionHub` は、stdio プロセスの生存期間中に最大 1 つの `GraftSession` を保持し、`SemaphoreSlim(1, 1)` ゲートでアクセスを直列化します。公開メンバーは `RunAsync`、`SetSession`、`DisposeAsync` です。

このロックは、次の 2 つの実行モードで共有されます。

- アトミックセッションモード。`graft_launch` を呼んでセッションを開き、各アトミックツールを呼び出したあと、`graft_dispose` でセッションを閉じます。セッションが開いている状態で `graft_launch` を呼ぶとエラーになります。セッションが開いていない状態でセッションスコープのアトミックツールや `graft_dispose` を呼んでもエラーになります。
- シナリオモード。`graft_run_scenario` を呼ぶと、`ScenarioRunner.RunWithResultAsync` 経由でシナリオドキュメントを実行します。ハブのロック内で独自のセッションを起動して破棄します。アトミックセッションが開いている状態で `graft_run_scenario` を呼ぶと即座に失敗し、先に `graft_dispose` を呼ぶよう案内します。

`graft_ping` はセッションハブを取得せず、開いているセッションも必要としません。サーバー終了時には `GraftSessionHub.DisposeAsync` が開いているセッションを破棄します。

## レスポンス形式と機密情報のマスク

`graft_ping` は生の JSON 文字列 `{"ok":true,"server":"Graft.McpServer"}` を返します。それ以外のツールは、成功時に `"ok": true` を含む JSON を返します。失敗時は `"ok": false`、`"code"`、`"message"`、および任意の `"report"`（シリアライズされた失敗レポート）を含む JSON を返し、MCP の `IsError` を `true` に設定します。

`graft_run_scenario` は失敗時、`name`、`operations`、`ok: false`、`code`、`message`、任意の `report` に加えて、`v: 1` の `ScenarioRunResult` フィールドも含めて返します。

機密情報のマスクは、次の 3 か所に適用されます。

- `graft_launch` と `graft_run_scenario` は、`LaunchEnvironment` で `environment` の上書きを検証します。空白のキー、null 値、大文字小文字を区別しない重複キー、および予約済み変数（`GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN`）は拒否されます。環境変数の値は、ログ、失敗レポート、ツール出力のいずれにも出力されません。
- `graft_set_value`、`graft_send_keys`、`graft_type_human`、`graft_paste`、`graft_set_cell_value` は `redact`（既定値 `false`）を受け付けます。`redact` が `true` の場合、ツール出力の値は `OperationLog.RedactedValue`（`[redacted]`）に置き換えられ、例外メッセージと失敗レポートからもマスクされます。`graft_set_value`、`graft_send_keys`、`graft_type_human`、`graft_paste` では、`PasswordBox` が対象のときに `redact` が `false` でも常にマスクされます。
- `graft_run_scenario` は、`setValue`、`sendKeys`、`typeHuman`、`paste`、`setCellValue`（`group` ステップ内を含む）から `redact: true` の値をすべて収集し、さらに `launch.environment` と `environment` 上書きの環境変数値もすべて収集します。そして返却前に、`ScenarioRunResult`、`GraftException` のメッセージとレポート、予期しない例外メッセージからそれらをマスクします。

## ツール一覧

全 82 個の MCP ツールをカテゴリ別に以下にまとめます。ほとんどの要素操作ツールは `automationId` または `target` セレクターオブジェクトのいずれかを受け付けます。

### ライフサイクルとシナリオ

| ツール | 説明 |
| --- | --- |
| `graft_ping` | セッションを開かずにヘルスチェック結果を返します。 |
| `graft_launch` | 計装済みアプリを起動し、単一の MCP セッションを開きます。 |
| `graft_dispose` | 開いているセッションを破棄します（有効な場合はグレースフルシャットダウンを実行し、その後にパイプを閉じ、タイムアウト時はプロセスを強制終了します）。 |
| `graft_run_scenario` | `scenarioJson` または `scenarioPath` からシナリオドキュメントを実行します。任意の `appPath`、`environment`、`resultPath` を指定できます。 |

### ツリー取得と診断

| ツール | 説明 |
| --- | --- |
| `graft_get_tree` | 現在の対象ウィンドウのライブビジュアルツリーを取得します（`depth` は 0 から 50、`maxNodes` は 1 から 4000）。 |
| `graft_get_diagnostics` | インプロセスエージェントにバッファリングされた WPF データバインディングエラーと未処理例外を返します。 |

### 要素操作と入力

| ツール | 説明 |
| --- | --- |
| `graft_invoke` | 要素を実行（クリック）します。 |
| `graft_right_click` | 要素を右クリックします。 |
| `graft_double_click` | 要素をダブルクリックします。 |
| `graft_hover` | 要素にマウスカーソルを合わせます。 |
| `graft_drag` | ソース要素から任意の移動先要素へ（または同一要素内で）ドラッグします。 |
| `graft_click_at` | 要素のクリック可能ポイントからの DIP オフセット位置をクリックします。 |
| `graft_wheel` | 要素上でマウスホイールを `delta` 分スクロールします。 |
| `graft_toggle` | 要素のトグル状態を切り替えます。 |
| `graft_scroll_into_view` | 要素、または指定したリスト項目インデックスが表示領域に入るようスクロールします。 |
| `graft_expand` | 要素を展開します。 |
| `graft_collapse` | 要素を折りたたみます。 |
| `graft_drop_files` | `AllowDrop` が有効なターゲットへ、WPF のファイルドラッグアンドドロップ（`DataFormats.FileDrop`）をシミュレートします。 |
| `graft_set_value` | 要素の値を置き換えます。任意の `redact` を指定できます。 |
| `graft_send_keys` | 要素にリテラルテキストを入力します。任意の `redact` を指定できます。 |
| `graft_type_human` | `delayMs` の間隔でリテラルテキストを 1 文字ずつ入力します。任意の `redact` を指定できます。 |
| `graft_press_keys` | 要素に対してキーボードショートカット（`Control+A` や `Delete` など）を 1 回押します。 |
| `graft_paste` | `SendInput` を使わずクリップボード経由でテキストを貼り付けます。任意の `restoreClipboard` と `redact` を指定できます。 |
| `graft_select_menu` | スラッシュ区切りの自動化 ID を使って Menu または ContextMenu の項目を選択します。 |

### 人間らしいマウス操作とオーバーレイ

| ツール | 説明 |
| --- | --- |
| `graft_move_human` | 決定論的なイージング軌道に沿ってカーソルを要素へ移動します。 |
| `graft_click_human` | 決定論的なイージング軌道に沿ってカーソルを要素へ移動し、クリックします。 |
| `graft_double_click_human` | 決定論的なイージング軌道に沿ってカーソルを要素へ移動し、ダブルクリックします。 |
| `graft_drag_human` | 決定論的なイージング軌道に沿って要素間（または同一要素内）をドラッグします。 |
| `graft_wheel_human` | 要素上で、`steps` 回に分けて `intervalMs` 間隔でマウスホイールをスクロールします。 |
| `graft_highlight` | 要素の周囲にヒットテスト対象外のアドーナーハイライトを描画します。任意の `durationMs` を指定できます。 |
| `graft_clear_highlight` | 有効なアドーナーハイライトをすべて削除します。 |

### DataGrid とリスト

| ツール | 説明 |
| --- | --- |
| `graft_select` | 0 始まりのインデックスでリストまたはコンボボックスの項目を 1 件選択します。 |
| `graft_select_by_key` | 表示名キーでリスト、コンボボックス、またはタブ項目を選択します。 |
| `graft_select_many` | 0 始まりのインデックス一覧で ListBox または DataGrid の複数選択を置き換えます（空配列で選択解除）。 |
| `graft_select_tree` | スラッシュ区切りの自動化 ID を使って TreeView のパスを選択します。 |
| `graft_get_cell_text` | `row` または `rowWhere` と、`column` または `columnKey` を指定して DataGrid セルのテキストを読み取ります。 |
| `graft_set_cell_value` | `row` または `rowWhere` と、`column` または `columnKey` を指定して DataGrid セルの値を設定します。任意の `redact` を指定できます。 |
| `graft_select_cell` | `row` または `rowWhere` と、`column` または `columnKey` を指定して DataGrid セルを選択します。 |
| `graft_select_row` | `columnKey`、`value`、`match`（`exact` または `contains`）で DataGrid の行を選択します。 |
| `graft_click_column_header` | `columnKey` で指定した DataGrid の列ヘッダーをクリックします。 |
| `graft_add_row` | DataGrid に行を追加します。 |
| `graft_delete_selected_rows` | DataGrid で選択中の行を削除します。 |
| `graft_expect_cell_text` | `row` または `rowWhere` と、`column` または `columnKey` を指定して DataGrid セルのテキストを検証します。 |

### ウィンドウとジオメトリ

| ツール | 説明 |
| --- | --- |
| `graft_list_windows` | 開いているウィンドウをセッション固有の `windowId` 付きで一覧表示します。 |
| `graft_switch_window` | セッション固有の `windowId` でエージェントの対象ウィンドウを切り替えます。 |
| `graft_activate_window` | 対象ウィンドウを変更せず、指定したウィンドウを最前面に表示します（ベストエフォート）。 |
| `graft_resize_window` | ウィンドウサイズを DIP 単位で `width` × `height` に変更します。 |
| `graft_move_window` | ウィンドウ位置を DIP 単位で `(left, top)` に移動します。 |
| `graft_set_window_state` | ウィンドウ状態を `normal`、`minimized`、`maximized` のいずれかに設定します。 |
| `graft_wait_for_window` | `title`、`automationId`、またはその両方に一致するウィンドウを待機します。`switchTo` が `true` の場合は対象も切り替えます。 |
| `graft_wait_for_window_closed` | `title`、`automationId`、またはその両方に一致するウィンドウが閉じるまで待機します。 |
| `graft_invoke_opening_window` | `BeginInvoke` で要素を実行し、必要に応じて新しい WPF ウィンドウが開くまで待機します。 |

### ダイアログのアーム設定

| ツール | 説明 |
| --- | --- |
| `graft_arm_open_file` | 次の `OpenFileDialog.ShowDialog` シームが 1 つのファイルパスを返すようアームします（1 回限り）。 |
| `graft_arm_open_file_cancel` | 次の `OpenFileDialog.ShowDialog` シームがキャンセルを返すようアームします（1 回限り）。 |
| `graft_arm_open_files` | `Multiselect` が有効なとき、次の `OpenFileDialog.ShowDialog` シームが複数のパスを返すようアームします（1 回限り）。 |
| `graft_arm_save_file` | 次の `SaveFileDialog.ShowDialog` シームがファイルパスを返すようアームします（1 回限り）。 |
| `graft_arm_save_file_cancel` | 次の `SaveFileDialog.ShowDialog` シームがキャンセルを返すようアームします（1 回限り）。 |
| `graft_arm_open_folder` | 次の `OpenFolderDialog.ShowDialog` シームがフォルダパスを返すようアームします（1 回限り）。 |
| `graft_arm_open_folder_cancel` | 次の `OpenFolderDialog.ShowDialog` シームがキャンセルを返すようアームします（1 回限り）。 |
| `graft_arm_message_box` | 次の `MessageBox.Show` 呼び出しが `None`、`OK`、`Cancel`、`Yes`、`No` のいずれかを返すようアームします（1 回限り）。 |
| `graft_get_last_message_box` | 直近でフックされた `MessageBox.Show` 呼び出しの本文、キャプション、ボタン、アイコンを返します。 |
| `graft_get_dialog_arms` | OpenFile、SaveFile、OpenFolder、MessageBox の各シームに未消費のアームが残っているかを返します。 |

### 待機とアサーション

| ツール | 説明 |
| --- | --- |
| `graft_wait_for` | 要素が現れるまで待機します。 |
| `graft_wait_for_transient` | 一時的な要素が現れるまで待機し、必要に応じて消えるまで待機します。 |
| `graft_wait_for_stable` | 連続フレーム間で要素の境界ボックスが安定するまで待機し、必要に応じて遮蔽もチェックします。 |
| `graft_expect_name` | 要素のツリー上の名前を検証します。 |
| `graft_expect_name_contains` | 要素のツリー上の名前に部分文字列が含まれることを検証します。 |
| `graft_expect_name_matches` | 要素のツリー上の名前が .NET 正規表現に一致することを検証します。 |
| `graft_expect_value` | 要素のツリー上の値を検証します。 |
| `graft_expect_selected` | 要素の選択状態を検証します。 |
| `graft_expect_expanded` | 要素の展開状態を検証します。 |
| `graft_expect_checked` | 要素のチェック状態を検証します。 |
| `graft_expect_enabled` | 要素の有効状態を検証します。 |
| `graft_expect_visible` | 要素の表示状態を検証します。 |
| `graft_expect_focused` | 要素にフォーカスがあることを検証します。 |
| `graft_expect_tooltip` | 要素で開いている ToolTip のテキストを検証します。 |
| `graft_expect_gone` | 要素がなくなるか非表示になるまで待機します。 |
| `graft_expect_count` | 一致する要素数が `count` と等しくなるまで待機します。 |

### スクリーンショットと差分

| ツール | 説明 |
| --- | --- |
| `graft_screenshot` | ウィンドウまたは要素を PNG、SVG オーバーレイ、またはベイク済み PNG としてキャプチャします。注釈、クロップ、キャンバス余白、サイドカー JSON を任意で指定できます。 |
| `graft_expect_screenshot` | ウィンドウまたは要素をキャプチャし、ベースライン PNG とピクセル単位で比較します。 |

### 決定論的クロック

| ツール | 説明 |
| --- | --- |
| `graft_set_fixed_time` | 登録済みの `GraftClock`（`TimeProvider`）を ISO-8601 UTC タイムスタンプに固定します。 |
| `graft_advance_time` | 登録済みの `GraftClock`（`TimeProvider`）を `deltaMs` ミリ秒進めます。 |
