# シナリオ JSON リファレンス

Graft のシナリオは、`ScenarioJson` で解析し `ScenarioRunner` で実行するバージョニング済み JSON ドキュメント（`v: 1`）です。JSON Schema は [docs/scenario.schema.json](https://github.com/YUKIKEDA/Graft/blob/main/docs/scenario.schema.json) に配置されています。

`ScenarioJson.Parse` は JSON コメントと末尾カンマを受理します。ルート、`waitOptions`、または各ステップオブジェクトに未知のプロパティが含まれている場合、コード `action.failed` の `GraftException` をスローします。

## ドキュメントの例

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Submit input",
  "description": "Launches the app under test, enters text, and verifies the result label.",
  "waitOptions": {
    "actionTimeoutMs": 5000,
    "expectTimeoutMs": 5000,
    "pollIntervalMs": 50
  },
  "steps": [
    {
      "action": "launch",
      "appPath": "path/to/MyApp.csproj",
      "noBuild": true
    },
    {
      "action": "setValue",
      "automationId": "InputBox",
      "value": "hello"
    },
    {
      "action": "invoke",
      "target": {
        "automationId": "SubmitButton",
        "controlType": "Button"
      }
    },
    {
      "action": "expectName",
      "automationId": "ResultLabel",
      "name": "hello"
    }
  ]
}
```

## ドキュメント構造

ルート JSON オブジェクトでは `v` と `steps` が必須であり、下表以外のプロパティは拒否されます。

| プロパティ | 型 | 必須 | 説明 |
| --- | --- | --- | --- |
| `v` | integer | はい | ドキュメントのスキーマバージョン。`1` である必要があります。 |
| `name` | string | いいえ | 空でないシナリオ名。 |
| `description` | string | いいえ | 空白以外の文字を少なくとも 1 文字含むシナリオ説明。 |
| `waitOptions` | object | いいえ | シナリオ全体の既定の待機時間とポーリング設定。 |
| `steps` | array | はい | 空でないステップオブジェクトの順序付き配列。 |

各ステップオブジェクトには文字列の `action` が必須です。任意で、空白以外の文字を少なくとも 1 文字含む文字列 `description` を指定できます。`TimedScenarioOperation` にコンパイルされるアクションでは、さらに任意の正の整数 `timeoutMs`（最大 `2147483647`）を指定できます。

### 待機オプション

ルートの `waitOptions` オブジェクトには、3 つの任意の正の整数（最大 `2147483647`）を指定できます。実行時に `ScenarioRunOptions.WaitOptions` を設定すると、ドキュメント側の `waitOptions` オブジェクト全体が置き換えられます。ステップごとの `timeoutMs` は、これら両方より優先されます。

| プロパティ | 型 | 説明 |
| --- | --- | --- |
| `actionTimeoutMs` | integer | アクションの既定タイムアウト（ミリ秒）。 |
| `expectTimeoutMs` | integer | 期待値検証の既定タイムアウト（ミリ秒）。 |
| `pollIntervalMs` | integer | 既定のポーリング間隔（ミリ秒）。 |

## セレクター形式

シナリオステップとスクリーンショットオプションでは、`docs/scenario.schema.json` で定義された 5 つのセレクターおよびジオメトリオブジェクト形式を使用します。

### `automationId`

要素ステップ上の省略記法となる空でない文字列プロパティです。要素を対象とするステップでは、`automationId` か `target` のどちらか一方のみを指定し、両方を同時には指定しません。

### `target`

要素セレクターオブジェクトです。`automationId`、`name`、`controlType`、`nearAutomationId` のうち少なくとも 1 つを指定してください。同じオブジェクトに `child` と `descendant` を同時には指定できません。

| プロパティ | 型 | 制約 | 説明 |
| --- | --- | --- | --- |
| `automationId` | string | `minLength: 1` | 自動化 ID の完全一致。 |
| `name` | string | `minLength: 1` | 要素名の完全一致。 |
| `controlType` | string | `minLength: 1` | コントロール型名の一致。 |
| `nearAutomationId` | string | `minLength: 1` | 祖先要素の自動化 ID のヒント。 |
| `nth` | integer | `>= 0` | 0 始まりでの一致インデックス。 |
| `has` | `target` | ネストされたオブジェクト | 一致する子孫要素を含む要素に一致。 |
| `hasText` | string | 非空白 | 指定したテキストを含む要素に一致。 |
| `child` | `target` | `descendant` と排他 | 直接の子要素に一致。 |
| `descendant` | `target` | `child` と排他 | 子孫要素に一致。 |

### `wireTarget`

スクリーンショットの `annotations`、`avoid`、`crop.targets` で使用する、フラットでワイヤー互換なセレクターです。`target` と同じ制約で `automationId`、`name`、`controlType`、`nearAutomationId`、`nth` を受理し、`has`、`hasText`、`child`、`descendant` は持ちません。4 つの文字列プロパティのうち少なくとも 1 つが必須です。

### `rowWhere`

`getCellText`、`setCellValue`、`selectCell`、`expectCellText` において、数値の `row` の代わりに使用できる DataGrid 行マッチャーです。

| プロパティ | 型 | 必須 | 説明 |
| --- | --- | --- | --- |
| `columnKey` | string | はい | 空白以外の文字を少なくとも 1 文字含む列ヘッダー文字列。 |
| `value` | string | はい | 一致させるセルの表示テキスト。 |
| `match` | string | いいえ | 序数比較の一致モード。`exact`（既定値）または `contains`。 |

### `pixelRect`

左上隅を原点 `(0, 0)` とする、キャプチャ済み PNG 座標系での明示的なピクセル矩形です。スクリーンショットの `avoid`、`crop`、および注釈の `rect`、`fromRect`、`toRect` で使用します。

| プロパティ | 型 | 必須 | 制約 |
| --- | --- | --- | --- |
| `x` | integer | はい | `>= 0` |
| `y` | integer | はい | `>= 0` |
| `width` | integer | はい | `>= 1` |
| `height` | integer | はい | `>= 1` |

## `launch.environment` のルール

`launch` ステップでは、変数名と文字列値を対応づける任意の `environment` JSON オブジェクトを指定できます。`ScenarioRunOptions.Environment` は大文字と小文字を区別せずに `launch.environment` へ上書きマージされ、上書き側のエントリが元のキーの大文字・小文字および値を置き換えます。

どちらのレイヤーでも、次の検証ルールが適用されます。

- すべてのキーは空でなく、空白以外の文字を少なくとも 1 文字含む必要があります。
- すべての値は null でない JSON 文字列である必要があります。
- 大文字と小文字を区別しない比較（`StringComparer.OrdinalIgnoreCase`）で重複するキーは拒否されます。
- Graft の予約変数は大文字と小文字を区別せずに拒否されます。予約名は `GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN` です。
- 環境変数の値は、ログ、失敗レポート、例外メッセージには一切出力されません。

## 構造化実行結果 JSON

`ScenarioRunner.RunWithResultAsync` は、`ScenarioRunResultJson` でシリアライズされる `ScenarioRunResult` を返します。シリアライザーは camelCase のプロパティ名を使用し、`null` プロパティを省略して BOM なし UTF-8 のコンパクト JSON を出力します。デシリアライズは大文字と小文字を区別し、`MaxDepth` は `256` です。

ルート `ScenarioRunResult` の JSON プロパティ:

| JSON プロパティ | 型 | 説明 |
| --- | --- | --- |
| `v` | integer | スキーマバージョン。`1` である必要があります。 |
| `name` | string | 任意のシナリオ名。 |
| `description` | string | 任意のシナリオ説明。 |
| `status` | string | 実行ステータス。`passed` または `failed`。 |
| `startedAt` | string | 実行開始時刻の ISO-8601 UTC タイムスタンプ。 |
| `finishedAt` | string | 実行終了時刻の ISO-8601 UTC タイムスタンプ。 |
| `durationMs` | number | 総経過時間（ミリ秒）。 |
| `totalSteps` | integer | 実行されたリーフ操作（`group` 以外）の件数。 |
| `passedSteps` | integer | 成功したリーフ操作の件数。 |
| `failedSteps` | integer | 失敗したリーフ操作の件数。 |
| `steps` | array | トップレベルの `ScenarioStepResult` エントリ配列。 |
| `error` | object | `status` が `failed` のときに存在。`code`、`message`、および任意の `report` を含む。 |

各 `ScenarioStepResult` オブジェクトには、`action`、`status`、`durationMs` と、任意の `name`、`description`、`groupPath`（外側から内側への親グループ名）、`steps`（`group` 内のネストされた結果）、`artifacts`、`error` が含まれます。

各 `ScenarioStepArtifacts` オブジェクトには、任意の `screenshotPath`、`sidecarPath`、`baselinePath`、`actualPath`、`diffPath` の文字列が含まれます。

各 `ScenarioRunError` オブジェクトには、`code`、`message`、および任意の `report`（シリアライズされた失敗レポート）が含まれます。

シナリオステップで `redact` を `true` に設定した場合（`setValue`、`sendKeys`、`typeHuman`、`paste`、`setCellValue`）、記録されたシークレット値はシリアライズ前に長い順で結果メッセージおよび添付された失敗レポートから除去されます。

## アクション

`ScenarioActions` は 75 個のアクション文字列値を定義します。`launch` と `group` を除くすべてのアクションは、`FailureSteps` の定数のエイリアスです。

### セッションとグループ化

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `launch` | `Launch` | 対象アプリを起動します。 |
| `group` | `Group` | ネストされたシナリオステップを名前付きの論理ステップラベルにまとめます。 |

### ポインター、ドラッグ、スクロール

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `invoke` | `Invoke` | 要素を呼び出し（クリック）ます。 |
| `rightClick` | `RightClick` | 要素を右クリックします。 |
| `doubleClick` | `DoubleClick` | 要素をダブルクリックします。 |
| `hover` | `Hover` | カーソルを要素の上へ移動します。 |
| `drag` | `Drag` | ある要素から別要素へ、または同一要素内でドラッグします。 |
| `clickAt` | `ClickAt` | 要素のクリック可能ポイントに DIP オフセットを加えた位置を左クリックします。 |
| `wheel` | `Wheel` | 要素上でマウスホイールをスクロールします。 |
| `dropFiles` | `DropFiles` | WPF の `AllowDrop` ターゲットへのファイルドロップをシミュレートします。 |
| `scrollIntoView` | `ScrollIntoView` | 要素またはリスト項目が表示されるまでスクロールします。 |

### 人間ペースのマウス操作とオーバーレイ

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `moveHuman` | `MoveHuman` | イージングされた軌道に沿ってカーソルを要素へ移動します。 |
| `clickHuman` | `ClickHuman` | イージングされた軌道に沿ってカーソルを要素へ移動してクリックします。 |
| `doubleClickHuman` | `DoubleClickHuman` | イージングされた軌道に沿ってカーソルを要素へ移動してダブルクリックします。 |
| `dragHuman` | `DragHuman` | イージングされた軌道に沿ってある要素から別要素へドラッグします。 |
| `wheelHuman` | `WheelHuman` | 要素上で一定ペースのステップに分けながらマウスホイールをスクロールします。 |
| `highlight` | `Highlight` | 要素の周囲にヒットテスト不可のハイライトオーバーレイを描画します。 |
| `clearHighlight` | `ClearHighlight` | アクティブなハイライトオーバーレイをすべて削除します。 |

### 入力、値、選択

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `setValue` | `SetValue` | 要素の値を置き換えます。 |
| `toggle` | `Toggle` | CheckBox などの要素を切り替えます。 |
| `sendKeys` | `SendKeys` | 要素へリテラルテキストを入力します。 |
| `typeHuman` | `TypeHuman` | リテラルテキストを遅延を挟みながら 1 Unicode スカラー値ずつ入力します。 |
| `pressKeys` | `PressKeys` | 要素上でキーボードのコード（同時押し）を 1 回押します。 |
| `paste` | `Paste` | `SendInput` を使わずクリップボード経由で要素にテキストを貼り付けます。 |
| `select` | `Select` | インデックスまたはキーでリスト項目やコンボボックス項目を選択します。 |
| `selectMany` | `SelectMany` | インデックス配列によって ListBox の複数選択を置き換えます。 |
| `selectMenu` | `SelectMenu` | スラッシュ区切りの自動化 ID を使ってメニューパスを選択します。 |
| `selectTree` | `SelectTree` | スラッシュ区切りの自動化 ID を使ってツリーパスを選択します。 |
| `expand` | `Expand` | 要素を展開します。 |
| `collapse` | `Collapse` | 要素を折りたたみます。 |

### スクリーンショット

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `screenshot` | `Screenshot` | ウィンドウまたは要素のスクリーンショット（PNG、SVG、またはベイク済み PNG）を指定パスへ保存します。 |
| `expectScreenshot` | `ExpectScreenshot` | ウィンドウまたは要素のスクリーンショットを撮影し、ベースライン PNG と比較します。 |

### 待機と期待値検証

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `waitFor` | `WaitFor` | 要素が存在するまで待機します。 |
| `waitForTransient` | `WaitForTransient` | 一時的な要素が表示されるまで待機し、必要に応じて消失も待機します。 |
| `waitForStable` | `WaitForStable` | 要素の境界が安定するまで待機し、必要に応じてヒットテスト遮蔽を確認します。 |
| `expectName` | `ExpectName` | 要素のツリー名を期待値で検証します。 |
| `expectNameContains` | `ExpectNameContains` | 要素名に指定の部分文字列が含まれることを検証します。 |
| `expectNameMatches` | `ExpectNameMatches` | 要素名が正規表現に一致することを検証します。 |
| `expectValue` | `ExpectValue` | 要素のツリー値を期待値で検証します。 |
| `expectSelected` | `ExpectSelected` | 要素の選択状態を検証します。 |
| `expectExpanded` | `ExpectExpanded` | 要素の展開状態を検証します。 |
| `expectChecked` | `ExpectChecked` | 要素のチェック状態を検証します。 |
| `expectEnabled` | `ExpectEnabled` | 要素の有効状態を検証します。 |
| `expectVisible` | `ExpectVisible` | 要素の表示状態を検証します。 |
| `expectFocused` | `ExpectFocused` | 要素のフォーカス状態を検証します。 |
| `expectToolTip` | `ExpectToolTip` | 要素の表示中 ToolTip テキストを検証します。 |
| `expectGone` | `ExpectGone` | 要素が消失するか非表示になるまで待機します。 |
| `expectCount` | `ExpectCount` | セレクターに一致する要素数を検証します。 |
| `expectNoBindingErrors` | `ExpectNoBindingErrors` | WPF のデータバインディングエラーが記録されていないことを検証します。 |

### DataGrid

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `getCellText` | `GetCellText` | DataGrid セルの表示テキストを読み取ります。 |
| `setCellValue` | `SetCellValue` | DataGrid セルの値を設定します。 |
| `selectCell` | `SelectCell` | DataGrid セルを選択します。 |
| `selectRow` | `SelectRow` | 列キーとセル値で DataGrid の行を選択します。 |
| `clickColumnHeader` | `ClickColumnHeader` | DataGrid の列ヘッダーをクリックします。 |
| `addRow` | `AddRow` | DataGrid に行を追加します。 |
| `deleteSelectedRows` | `DeleteSelectedRows` | 選択中の DataGrid 行を削除します。 |
| `expectCellText` | `ExpectCellText` | DataGrid セルの表示テキストを検証します。 |

### ダイアログのアーム

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `armOpenFile` | `ArmOpenFile` | 次の OpenFile ダイアログのシームに単一パスまたは複数パスを予約します。 |
| `armOpenFileCancel` | `ArmOpenFileCancel` | 次の OpenFile ダイアログのシームをキャンセルとして予約します。 |
| `armSaveFile` | `ArmSaveFile` | 次の SaveFile ダイアログのシームにパスを予約します。 |
| `armSaveFileCancel` | `ArmSaveFileCancel` | 次の SaveFile ダイアログのシームをキャンセルとして予約します。 |
| `armOpenFolder` | `ArmOpenFolder` | 次の OpenFolder ダイアログのシームにパスを予約します。 |
| `armOpenFolderCancel` | `ArmOpenFolderCancel` | 次の OpenFolder ダイアログのシームをキャンセルとして予約します。 |
| `armMessageBox` | `ArmMessageBox` | 次の `MessageBox.Show` 呼び出しに `MessageBoxResult` 名（`None`、`OK`、`Cancel`、`Yes`、`No`）を予約します。 |

### ウィンドウ

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `listWindows` | `ListWindows` | 開いているウィンドウを一覧取得します。 |
| `switchWindow` | `SwitchWindow` | エージェントの対象ウィンドウを切り替えます。 |
| `activateWindow` | `ActivateWindow` | 対象ウィンドウを変更せずに、ベストエフォートでウィンドウをアクティブ化します。 |
| `resizeWindow` | `ResizeWindow` | デバイス非依存ピクセル（DIP）でウィンドウサイズを変更します。 |
| `moveWindow` | `MoveWindow` | デバイス非依存ピクセル（DIP）でウィンドウを移動します。 |
| `setWindowState` | `SetWindowState` | ウィンドウ状態（`normal`、`minimized`、`maximized`）を設定します。 |
| `waitForWindow` | `WaitForWindow` | タイトル、自動化 ID、またはその両方でウィンドウが出現するまで待機します。 |
| `waitForWindowClosed` | `WaitForWindowClosed` | ウィンドウが閉じるまで待機します。 |
| `invokeOpeningWindow` | `InvokeOpeningWindow` | モーダル呼び出しをブロックせずに、ウィンドウを開く可能性のある要素を呼び出します。 |

### 決定論的クロック

| アクション文字列 | 定数 | 説明 |
| --- | --- | --- |
| `setFixedTime` | `SetFixedTime` | 登録済みの `GraftClock` を ISO-8601 UTC タイムスタンプに固定します。 |
| `advanceTime` | `AdvanceTime` | 登録済みの `GraftClock` を `deltaMs` ミリ秒進めます。 |

## `Graft.Core.Scenario` API リファレンス

名前空間 `Graft.Core.Scenario` で公開されているトップレベルの型と、その公開メソッド、プロパティ、定数を以下に一覧で示します。

### 解析、実行、結果

| 型 | 公開メソッド | 公開プロパティ | 公開定数 |
| --- | --- | --- | --- |
| `IScenarioAnnotationWriter` | `WriteAsync` | なし | なし |
| `ScenarioActions` | なし | なし | [アクション](#アクション) に一覧化されている全 75 定数 |
| `ScenarioAnnotationTargets` | なし | `Empty`, `FromId`, `FromIds`, `TargetId`, `TargetIds`, `ToId`, `ToIds` | なし |
| `ScenarioDocument` | なし | `Description`, `Name`, `Operations`, `Version`, `WaitOptions` | `CurrentVersion` |
| `ScenarioJson` | `Compile`, `Parse`, `ParseFile` | なし | なし |
| `ScenarioOperation` | なし | `Action`, `Description` | なし |
| `ScenarioRunError` | なし | `Code`, `Message`, `Report` | なし |
| `ScenarioRunOptions` | なし | `AnnotationWriter`, `AppPath`, `Environment`, `ResultOutputPath`, `WaitOptions`, `WorkingDirectory` | なし |
| `ScenarioRunResult` | `ThrowIfFailed` | `Description`, `DurationMs`, `Error`, `FailedSteps`, `FinishedAt`, `Name`, `PassedSteps`, `StartedAt`, `Status`, `Steps`, `TotalSteps`, `Version` | `CurrentVersion` |
| `ScenarioRunResultJson` | `Deserialize`, `Serialize`, `WriteAsync` | なし | なし |
| `ScenarioRunStatuses` | なし | なし | `Failed` (`failed`), `Passed` (`passed`) |
| `ScenarioRunner` | `RunAsync`, `RunWithResultAsync` | なし | なし |
| `ScenarioScreenshotTargetMap` | `FromLegacyDictionary`, `ToLegacyDictionary` | `Annotations`, `AvoidTargetIds`, `CropTargetIds`, `Empty` | なし |
| `ScenarioStepArtifacts` | なし | `ActualPath`, `BaselinePath`, `DiffPath`, `ScreenshotPath`, `SidecarPath` | なし |
| `ScenarioStepResult` | なし | `Action`, `Artifacts`, `Description`, `DurationMs`, `Error`, `GroupPath`, `Name`, `Status`, `Steps` | なし |
| `ScenarioWaitOptions` | なし | `ActionTimeout`, `ExpectTimeout`, `PollInterval` | なし |
| `TimedScenarioOperation` | なし | `TimeoutMs` | なし |

### スクリーンショット指定の型

| 型 | 公開メソッド | 公開プロパティ | 公開定数 |
| --- | --- | --- | --- |
| `ScreenshotAnnotationSpec` | なし | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `From`, `FromRect`, `FromTargets`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `Target`, `Targets`, `To`, `ToRect`, `ToTargets`, `Type` | なし |
| `ScreenshotAnnotationStyleSpec` | なし | `BorderColor`, `CornerRadius`, `FillColor`, `FontSize`, `FontWeight`, `Padding`, `StrokeWidth`, `TextColor` | なし |
| `ScreenshotAvoidSpec` | `FromRect`, `FromTarget` | `Rect`, `Target` | なし |
| `ScreenshotLayoutModes` | `TryNormalize` | なし | `BestEffort` (`bestEffort`), `Strict` (`strict`) |
| `ScreenshotOutputFormat` | `TryNormalize` | なし | `BakedPng` (`bakedPng`), `Png` (`png`), `Svg` (`svg`) |
| `ScreenshotPaddingSpec` | `Uniform` | `Bottom`, `Left`, `Right`, `Top` | なし |
| `ScreenshotThemeSpec` | なし | `AccentColor`, `ArrowFontSize`, `ArrowFontWeight`, `BadgeBorderColor`, `BadgeFillColor`, `BadgeFontSize`, `BadgeFontWeight`, `BadgeRadius`, `BadgeTextColor`, `CalloutBackgroundColor`, `CalloutBorderColor`, `CalloutFontSize`, `CalloutFontWeight`, `CalloutPadding`, `CalloutStyle`, `CalloutTextColor`, `CornerRadius`, `FontFamily`, `HighlightFillColor`, `RedactColor`, `SpotlightColor`, `StrokeWidth` | なし |

### オペレーション型

以下のオペレーション型はすべて `ScenarioOperation` を継承します。タイムアウト付きのオペレーションは、`TimedScenarioOperation` から `TimeoutMs` も継承します。

| 型 | 公開プロパティ |
| --- | --- |
| `ActivateWindowOperation` | `WindowId` |
| `AddRowOperation` | `Target` |
| `AdvanceTimeOperation` | `DeltaMs` |
| `ArmMessageBoxOperation` | `Result` |
| `ArmOpenFileCancelOperation` | なし |
| `ArmOpenFileOperation` | `Path`, `Paths` |
| `ArmOpenFolderCancelOperation` | なし |
| `ArmOpenFolderOperation` | `Path` |
| `ArmSaveFileCancelOperation` | なし |
| `ArmSaveFileOperation` | `Path` |
| `ClearHighlightOperation` | なし |
| `ClickAtOperation` | `OffsetX`, `OffsetY`, `Target` |
| `ClickColumnHeaderOperation` | `ColumnKey`, `Target` |
| `ClickHumanOperation` | `Button`, `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `PressMs`, `Steps`, `Target` |
| `CollapseOperation` | `Target` |
| `DeleteSelectedRowsOperation` | `Target` |
| `DoubleClickHumanOperation` | `Curvature`, `DurationMs`, `Easing`, `IntervalMs`, `OffsetX`, `OffsetY`, `PressMs`, `Steps`, `Target` |
| `DoubleClickOperation` | `Target` |
| `DragHumanOperation` | `Button`, `Curvature`, `DurationMs`, `Easing`, `FromOffsetX`, `FromOffsetY`, `HoldMs`, `Modifiers`, `MoveDurationMs`, `Origin`, `Steps`, `Target`, `To`, `ToOffsetX`, `ToOffsetY` |
| `DragOperation` | `Button`, `FromOffsetX`, `FromOffsetY`, `Modifiers`, `Origin`, `Target`, `To`, `ToOffsetX`, `ToOffsetY` |
| `DropFilesOperation` | `Paths`, `Target` |
| `ExpandOperation` | `Target` |
| `ExpectCellTextOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target`, `Text` |
| `ExpectCheckedOperation` | `Checked`, `Target` |
| `ExpectCountOperation` | `Count`, `Target` |
| `ExpectEnabledOperation` | `Enabled`, `Target` |
| `ExpectExpandedOperation` | `Expanded`, `Target` |
| `ExpectFocusedOperation` | `Target` |
| `ExpectGoneOperation` | `Target` |
| `ExpectNameContainsOperation` | `Substring`, `Target` |
| `ExpectNameMatchesOperation` | `Pattern`, `Target` |
| `ExpectNameOperation` | `Name`, `Target` |
| `ExpectNoBindingErrorsOperation` | なし |
| `ExpectScreenshotOperation` | `Background`, `BaselinePath`, `ChannelTolerance`, `DiffOutputDir`, `Dpi`, `MaskRegions`, `MaxDiffPixelRatio`, `MaxDiffPixels`, `PaddingPx`, `Target`, `UpdateBaseline` |
| `ExpectSelectedOperation` | `Selected`, `Target` |
| `ExpectToolTipOperation` | `Target`, `ToolTip` |
| `ExpectValueOperation` | `Target`, `Value` |
| `ExpectVisibleOperation` | `Target`, `Visible` |
| `GetCellTextOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target` |
| `GroupOperation` | `Name`, `Steps` |
| `HighlightOperation` | `Color`, `DurationMs`, `Label`, `Target` |
| `HoverOperation` | `Target` |
| `InvokeOpeningWindowOperation` | `Target`, `WaitForNewWindow` |
| `InvokeOperation` | `Target` |
| `LaunchOperation` | `AppPath`, `Arguments`, `Configuration`, `Environment`, `GracefulShutdown`, `InitialWindowHeight`, `InitialWindowWidth`, `InitialWindowX`, `InitialWindowY`, `NoBuild`, `ShutdownTimeout`, `Timeout`, `WorkingDirectory` |
| `ListWindowsOperation` | なし |
| `MoveHumanOperation` | `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `Steps`, `Target` |
| `MoveWindowOperation` | `Left`, `Top`, `WindowId` |
| `PasteOperation` | `Redact`, `RestoreClipboard`, `Target`, `Text` |
| `PressKeysOperation` | `Keys`, `Target` |
| `ResizeWindowOperation` | `Height`, `Width`, `WindowId` |
| `RightClickOperation` | `Target` |
| `ScreenshotOperation` | `Annotations`, `AutoObstacles`, `Avoid`, `Background`, `CanvasBackground`, `CanvasPadding`, `Crop`, `Dpi`, `Format`, `LayoutMode`, `PaddingPx`, `Path`, `SidecarPath`, `Target`, `Theme` |
| `ScrollIntoViewOperation` | `Index`, `Target` |
| `SelectCellOperation` | `Column`, `ColumnKey`, `Row`, `RowWhere`, `Target` |
| `SelectManyOperation` | `Indexes`, `Target` |
| `SelectMenuOperation` | `Path`, `Target` |
| `SelectOperation` | `Index`, `Key`, `Target` |
| `SelectRowOperation` | `ColumnKey`, `Match`, `Target`, `Value` |
| `SelectTreeOperation` | `Path`, `Target` |
| `SendKeysOperation` | `Redact`, `Target`, `Text` |
| `SetCellValueOperation` | `Column`, `ColumnKey`, `Redact`, `Row`, `RowWhere`, `Target`, `Value` |
| `SetFixedTimeOperation` | `UtcTime` |
| `SetValueOperation` | `Redact`, `Target`, `Value` |
| `SetWindowStateOperation` | `State`, `WindowId` |
| `SwitchWindowOperation` | `WindowId` |
| `ToggleOperation` | `Target` |
| `TypeHumanOperation` | `DelayMs`, `Redact`, `Target`, `Text` |
| `WaitForOperation` | `Target` |
| `WaitForStableOperation` | `CheckOcclusion`, `FrameIntervalMs`, `StableFrames`, `Target`, `TimeoutMs`, `Tolerance` |
| `WaitForTransientOperation` | `AppearTimeoutMs`, `DisappearTimeoutMs`, `ExpectDisappear`, `ExpectedName`, `ExpectedNameContains`, `Target` |
| `WaitForWindowClosedOperation` | `AutomationId`, `Title` |
| `WaitForWindowOperation` | `AutomationId`, `SwitchTo`, `Title` |
| `WheelHumanOperation` | `Delta`, `IntervalMs`, `MoveDurationMs`, `Steps`, `Target` |
| `WheelOperation` | `Delta`, `Target` |
