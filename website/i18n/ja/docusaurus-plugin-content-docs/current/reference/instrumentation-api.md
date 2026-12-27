# Instrumentation API リファレンス

このページでは、`Graft.Instrumentation`、`Graft.Instrumentation.Wpf`、および `Graft.Instrumentation.Analyzer` のパブリック API 一覧を示します。

## ビルドモードと縮小版非 `GraftTest` API

`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` は、通常の `Debug` および `Release` ビルド向けに縮小版アセンブリを `lib/` に同梱しています。両パッケージは MSBuild で `GraftTest` が `true`（または `Configuration` が `GraftTest`）に設定されたときのみ、`grafttest/` から `GRAFT_TEST` アセンブリに差し替えます。

| アセンブリ | `GraftTest` なしで利用可能 | `GraftTest` 指定時のみ利用可能 |
| --- | --- | --- |
| `Graft.Instrumentation` | `GraftEnvironment`（全メンバー）、`GraftClock`（`TimeProvider.System` を返す `Current`）、および空の `Agent` クラス | `Agent` の各メンバー（`Start`, `Stop`, `Use`, `Reset`, `Current`, `Backend`, `IsRunning`, `ShutdownToken`）、`AgentBackend`、`AgentSession`、`GraftClock` の仮想時刻関連の全メンバー、および `Actions`, `Diagnostics`, `Dialogs`, `Elements`, `Input`, `Screenshot`, `Tree`, `Windows` の全型 |
| `Graft.Instrumentation.Wpf` | なし（内部型 `WpfInstrumentationAssembly` のみコンパイル） | `DialogHookResult`, `WpfControlActions`, `WpfDialogHooks`, `WpfGraft`（アセンブリと併せて `0Harmony.dll` もコピー） |
| `Graft.Instrumentation.Analyzer` | 常に有効（両パッケージの `analyzers/` 配下に埋め込み） | 常に有効（構文木で `GRAFT_TEST` が定義されている場合は診断を報告しない） |

`GraftTest` なしの場合、コンパイルされたアセンブリに `Agent.Start`、`WpfGraft`、`WpfControlActions`、`WpfDialogHooks` は存在しません。

## `Graft.Instrumentation`

ターゲットフレームワークは `net8.0` と `net10.0` です。

### コアエントリポイントとクロック

| 型 | 完全名 | 利用可否 | メソッド | プロパティ | 定数 |
| --- | --- | --- | --- | --- | --- |
| `Agent` | `Graft.Instrumentation.Agent` | `GRAFT_TEST` なしでは空クラス | `Reset`, `Start`, `Stop`, `Use` | `Backend`, `Current`, `IsRunning`, `ShutdownToken` | なし |
| `AgentBackend` | `Graft.Instrumentation.AgentBackend` | `GRAFT_TEST` のみ | なし | `ActionabilityChecker`, `AppDiagnostics`, `DataGridOperator`, `ElementCellAccessor`, `ElementChooser`, `ElementExpander`, `ElementHighlighter`, `ElementInvoker`, `ElementKeySender`, `ElementPaster`, `ElementResolver`, `ElementScroller`, `ElementToggler`, `ElementValueSetter`, `FileDropper`, `MenuSelector`, `ScreenshotProvider`, `TreeProvider`, `TreeSelector`, `WindowCatalog` | なし |
| `AgentSession` | `Graft.Instrumentation.AgentSession` | `GRAFT_TEST` のみ | `Dispose` | `PipeName` | なし |
| `GraftClock` | `Graft.Instrumentation.GraftClock` | `GRAFT_TEST` なしでは `Current` のみ | `AdvanceTime`, `CreateTimer`, `GetTimestamp`, `GetUtcNow`, `Register`, `Reset`, `ResetRegistrationForTests`, `SetFixedTime` | `Current`, `IsFrozen`, `Registered`, `TimestampFrequency` | なし |
| `GraftEnvironment` | `Graft.Instrumentation.GraftEnvironment` | 常に利用可能 | `IsEnableFlagSet` | なし | `ConnectToken`, `Enable`, `PipeName` |

コアエントリポイントとクロックに関する補足:

- `Enable` が `1` でないとき、`Start` はただちに戻ります。`Enable` が `1` の場合、`PipeName` または `ConnectToken` が未設定あるいは空白のみだと、`Start` は `InvalidOperationException` をスローします。
- `Reset` は `Backend` をクリアし、未消費のダイアログアームと登録済みの `GraftClock` をリセットして、要素の強調表示の削除を試みます。`Stop` は有効な `AgentSession` の名前付きパイプサーバーを閉じ、`Current` をクリアし、ダイアログアームとクロックの状態をリセットして強調表示を消去します。
- `Use` は次の `Start` 呼び出しで使用される `AgentBackend` を登録します。`AgentBackend` で未設定のプロパティに対応するワイヤメソッドは `action.failed` を返します。
- `ShutdownToken` は、ディスパッチ済みリクエストの処理中にアクティブな名前付きパイプサーバーがシャットダウンを開始したときにシグナル状態になります。
- `GraftEnvironment` の定数値は、`Enable` が `GRAFT_ENABLE`、`PipeName` が `GRAFT_PIPE_NAME`、`ConnectToken` が `GRAFT_CONNECT_TOKEN` です。
- 非 `GraftTest` ビルドでは、`GraftClock` は `Current` プロパティが `TimeProvider.System` を返す静的クラスです。`GRAFT_TEST` ビルドでは、`GraftClock` は `TimeProvider` を継承し、`Current` への初回アクセス時に既定インスタンスを生成・登録して、`SetFixedTime`、`AdvanceTime`、`Reset` 向けの仮想タイマーを追跡します。

### `Graft.Instrumentation.Actions`

`Graft.Instrumentation.Actions` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `ActionabilityCheckOptions` | `Graft.Instrumentation.Actions.ActionabilityCheckOptions` | なし | `CheckOcclusion`, `CheckStability`, `FrameIntervalMs`, `StableFrames`, `TimeoutMs`, `Tolerance` |
| `ActionabilityStabilityTracker` | `Graft.Instrumentation.Actions.ActionabilityStabilityTracker` | `FormatTimeoutMessage`, `RecordSample` | `LastBounds`, `PreviousBounds`, `StableCount` |
| `BoundsSnapshot` | `Graft.Instrumentation.Actions.BoundsSnapshot` | `Matches` | `Height`, `Left`, `Top`, `Width` |
| `DataGridRowCondition` | `Graft.Instrumentation.Actions.DataGridRowCondition` | なし | `ColumnKey`, `MatchMode`, `Value` |
| `DragActionOptions` | `Graft.Instrumentation.Actions.DragActionOptions` | なし | `Button`, `Default`, `FromPoint`, `Modifiers`, `ToPoint` |
| `DragPointSpec` | `Graft.Instrumentation.Actions.DragPointSpec` | なし | `Origin`, `X`, `Y` |
| `ElementActionException` | `Graft.Instrumentation.Actions.ElementActionException` | なし | `Code` |
| `HumanMouseMotion` | `Graft.Instrumentation.Actions.HumanMouseMotion` | なし | `Curvature`, `DurationMs`, `Easing`, `OffsetX`, `OffsetY`, `Steps` |
| `IActionabilityChecker` | `Graft.Instrumentation.Actions.IActionabilityChecker` | `WaitForStable` | なし |
| `IDataGridOperator` | `Graft.Instrumentation.Actions.IDataGridOperator` | `AddRow`, `ClickColumnHeader`, `DeleteSelectedRows`, `SelectCell`, `SelectRow` | なし |
| `IElementCellAccessor` | `Graft.Instrumentation.Actions.IElementCellAccessor` | `GetCellText`, `SetCellValue` | なし |
| `IElementChooser` | `Graft.Instrumentation.Actions.IElementChooser` | `Select`, `SelectMany` | なし |
| `IElementExpander` | `Graft.Instrumentation.Actions.IElementExpander` | `Collapse`, `Expand` | なし |
| `IElementHighlighter` | `Graft.Instrumentation.Actions.IElementHighlighter` | `ClearHighlight`, `Highlight` | なし |
| `IElementInvoker` | `Graft.Instrumentation.Actions.IElementInvoker` | `BeginInvoke`, `ClickAt`, `ClickHuman`, `DoubleClick`, `DoubleClickHuman`, `Drag`, `DragHuman`, `Hover`, `Invoke`, `InvokeAsync`, `MoveHuman`, `RightClick`, `Wheel`, `WheelHuman` | なし |
| `IElementKeySender` | `Graft.Instrumentation.Actions.IElementKeySender` | `PressKeys`, `SendKeys`, `TypeHuman` | なし |
| `IElementPaster` | `Graft.Instrumentation.Actions.IElementPaster` | `Paste` | なし |
| `IElementScroller` | `Graft.Instrumentation.Actions.IElementScroller` | `ScrollIntoView` | なし |
| `IElementToggler` | `Graft.Instrumentation.Actions.IElementToggler` | `Toggle` | なし |
| `IElementValueSetter` | `Graft.Instrumentation.Actions.IElementValueSetter` | `SetValue`, `SetValueAsync` | なし |
| `IFileDropper` | `Graft.Instrumentation.Actions.IFileDropper` | `DropFiles` | なし |
| `IMenuSelector` | `Graft.Instrumentation.Actions.IMenuSelector` | `SelectMenu` | なし |
| `ITreeSelector` | `Graft.Instrumentation.Actions.ITreeSelector` | `SelectTree` | なし |

### `Graft.Instrumentation.Diagnostics`

`Graft.Instrumentation.Diagnostics` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `IAppDiagnostics` | `Graft.Instrumentation.Diagnostics.IAppDiagnostics` | `ClearDiagnostics`, `GetDiagnostics` | なし |

### `Graft.Instrumentation.Dialogs`

`Graft.Instrumentation.Dialogs` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ | 列挙値 |
| --- | --- | --- | --- | --- |
| `DialogArm` | `Graft.Instrumentation.Dialogs.DialogArm` | `ArmCancel`, `ArmPath`, `ArmPaths`, `Reset`, `TryConsume`, `TryConsumePaths` | `OpenFile`, `OpenFolder`, `SaveFile` | なし |
| `MessageBoxArm` | `Graft.Instrumentation.Dialogs.MessageBoxArm` | `ArmResult`, `RecordCapture`, `Reset`, `TryConsume`, `TryConsumeResult` | `LastCapture` | なし |
| `MessageBoxArmResult` | `Graft.Instrumentation.Dialogs.MessageBoxArmResult` | なし | なし | `None`, `OK`, `Cancel`, `Yes`, `No` |

ダイアログに関する補足:

- `OpenFile`、`SaveFile`、`OpenFolder` はそれぞれ独立したワンショットのアーム状態を保持します。
- `ArmResult` は `None`, `OK`, `Cancel`, `Yes`, `No` に対して大文字・小文字を区別せずに結果名を解析し、`LastCapture` をクリアします。
- `TryConsume`、`TryConsumePaths`、`TryConsumeResult` は消費時に未消費アームをクリアします。

### `Graft.Instrumentation.Elements`

`Graft.Instrumentation.Elements` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `ElementResolveException` | `Graft.Instrumentation.Elements.ElementResolveException` | なし | `Code` |
| `ElementSelector` | `Graft.Instrumentation.Elements.ElementSelector` | `FromQuery` | `AutomationId`, `ControlType`, `HasScoringField`, `Name`, `NearAutomationId`, `Nth`, `RuntimeId` |
| `IElementResolver` | `Graft.Instrumentation.Elements.IElementResolver` | `Resolve` | なし |
| `ResolvedElement` | `Graft.Instrumentation.Elements.ResolvedElement` | なし | `AutomationId`, `ControlType`, `RuntimeId`, `Target` |

### `Graft.Instrumentation.Input`

`Graft.Instrumentation.Input` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `InputInjector` | `Graft.Instrumentation.Input.InputInjector` | `ClickHuman`, `DoubleClick`, `DoubleClickHuman`, `Drag`, `DragHuman`, `LeftClick`, `MoveHuman`, `MoveTo`, `PressChord`, `RightClick`, `SelectAllAndDelete`, `SetForegroundWindow`, `TypeText`, `Wheel`, `WheelHuman` | なし |

### `Graft.Instrumentation.Screenshot`

`Graft.Instrumentation.Screenshot` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `IScreenshotProvider` | `Graft.Instrumentation.Screenshot.IScreenshotProvider` | `Capture` | なし |
| `ScreenshotCapture` | `Graft.Instrumentation.Screenshot.ScreenshotCapture` | なし | `Meta`, `PngBytes` |
| `ScreenshotOptions` | `Graft.Instrumentation.Screenshot.ScreenshotOptions` | なし | `Background`, `Default`, `Dpi`, `HasElementSelector`, `IncludeObstacles`, `PaddingPx`, `Selector`, `Targets` |
| `ScreenshotTargetSpec` | `Graft.Instrumentation.Screenshot.ScreenshotTargetSpec` | なし | `Id`, `Selector` |

### `Graft.Instrumentation.Tree`

`Graft.Instrumentation.Tree` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `GetTreeOptions` | `Graft.Instrumentation.Tree.GetTreeOptions` | なし | `MaxDepth`, `MaxNodes` |
| `IUiTreeProvider` | `Graft.Instrumentation.Tree.IUiTreeProvider` | `GetTree`, `GetTreeAsync` | なし |

### `Graft.Instrumentation.Windows`

`Graft.Instrumentation.Windows` のすべての型は `GRAFT_TEST` 指定時のみコンパイルされます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `IWindowCatalog` | `Graft.Instrumentation.Windows.IWindowCatalog` | `ActivateWindow`, `ListWindows`, `MoveWindow`, `RequestShutdown`, `ResizeWindow`, `SetWindowState`, `SwitchWindow` | なし |

## `Graft.Instrumentation.Wpf`

ターゲットフレームワークは `net8.0-windows` と `net10.0-windows` です。以下の 4 つのパブリック型はすべて、非 `GraftTest` ビルドでは除外されます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `DialogHookResult` | `Graft.Instrumentation.Wpf.DialogHookResult` | なし | `Canceled`, `Path`, `Paths` |
| `WpfControlActions` | `Graft.Instrumentation.Wpf.WpfControlActions` | `Clear`, `RegisterInvoke`, `RegisterSetValue`, `RegisterToggle` | なし |
| `WpfDialogHooks` | `Graft.Instrumentation.Wpf.WpfDialogHooks` | `Clear`, `RegisterOpenFile`, `RegisterOpenFolder`, `RegisterSaveFile`, `TryConsumeOpenFile`, `TryConsumeOpenFolder`, `TryConsumeSaveFile` | なし |
| `WpfGraft` | `Graft.Instrumentation.Wpf.WpfGraft` | `ResetForTests`, `Use` | なし |

`Graft.Instrumentation.Wpf` に関する補足:

- `Agent` の `Start` を呼び出す前に、`WpfGraft` の `Use` を 1 回呼び出してください。これにより `AgentBackend` にすべての WPF プロバイダーが登録され、CommonItemDialog、MessageBox、Windows API Code Pack、WinForms ダイアログ向けの Harmony パッチがプロセスごとに 1 回適用されます。これら組み込みパッチは、`Stop` や `ResetForTests` の呼び出し時にも解除されません。
- `DialogHookResult` は `Canceled`、`Paths`、および `Path`（`Paths` の先頭要素、キャンセル時または空のときは `null`）を公開します。
- `WpfControlActions` は、実行中の要素に代入可能な登録済みコントロール型のうち、最も具体的な型のハンドラーを実行します。処理した場合は `true` を、組み込みのネイティブ・AutomationPeer・SendInput 経路へ続ける場合は `false` を返してください。無効または非表示の要素はハンドラーに到達しません。
- `WpfDialogHooks` は、`DialogArm` から `OpenFolder`、`OpenFile`、`SaveFile` を消費するカスタム Harmony プレフィックスフックを登録します。`WpfDialogHooks` の `Clear` を呼び出すと、組み込みパッチを保持したままカスタムフックのみがアンパッチされます。

## `Graft.Instrumentation.Analyzer`

ターゲットフレームワークは `netstandard2.0` です。このアナライザーは `Graft.Instrumentation` と `Graft.Instrumentation.Wpf` の両方に埋め込まれて出荷されます。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `AgentStartRequiresGraftTestAnalyzer` | `Graft.Instrumentation.Analyzer.AgentStartRequiresGraftTestAnalyzer` | `Initialize` | `SupportedDiagnostics` |

### 診断 `GRAFT001`

| 項目 | 値 |
| --- | --- |
| ID | `GRAFT001` |
| タイトル | `Graft instrumentation API requires GRAFT_TEST` |
| カテゴリ | `Graft.Safety` |
| 既定の重大度 | `Error` |
| 既定で有効 | `true` |
| 保護対象メンバー | `Agent`（`Start`, `Stop`, `Use`, `Reset`）、`WpfGraft`（`Use`, `ResetForTests`）、`WpfControlActions`（`RegisterInvoke`, `RegisterSetValue`, `RegisterToggle`, `Clear`）、`WpfDialogHooks`（`RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear`） |
| 評価ルール | 構文木のプリプロセッサシンボルに `GRAFT_TEST` が定義されているかどうかのみを確認します。非 `GraftTest` 縮小アセンブリに対する未解決呼び出しでも `GRAFT001` を報告します。`nameof` 内の参照は無視されます。 |
