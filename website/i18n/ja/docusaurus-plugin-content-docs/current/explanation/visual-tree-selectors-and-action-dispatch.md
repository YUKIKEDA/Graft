# ビジュアルツリー、セレクター、アクションディスパッチ

Graft は UI Automation の COM 走査を避け、アプリのディスパッチャー上で稼働中の WPF ビジュアルツリーを直接読み取ります。コントローラー側で候補をスコア付けし、アクションは 4 段階のフォールバックチェーンで実行します。このページでは、ツリースナップショットがオーバーレイ・仮想化・埋め込み Web ビューをどう扱うか、セレクターのスコア付けと自動修復をなぜ控えめに設計しているか、そして物理入力が最終手段になる理由を説明します。

クエリ例やコントロール別の操作レシピは [要素を選択・絞り込む](../how-to/select-and-filter-elements.md)、[コントロールと入力を操作する](../how-to/interact-with-controls-and-input.md)、[DataGrid と仮想化リストを扱う](../how-to/work-with-datagrid-and-virtualized-lists.md) をご覧ください。

## ビジュアルツリーの正規化とオーバーレイ

`WpfUiTreeProvider` は UI の `Dispatcher` 上でアクティブな WPF `Window` を走査し、`depth` と `maxNodes` の上限付きで正規化済みの `TreeNode` スナップショットを組み立てます。各ノードにはランタイム ID、`AutomationId`、`Name`、`ControlType`、`Value`、表示・有効フラグ、境界矩形が含まれます。

実際の WPF アプリでは、メインウィンドウのビジュアルルート外にも操作可能な要素が現れます。開いている `Popup`、`ToolTip` のポップアップ、`ContextMenu` は別々の `PresentationSource` ルートに置かれるため、ウォーカーは対象ウィンドウとあわせてこれらのポップアップルートも走査します。テスト側はウィンドウハンドルを切り替えなくても、ホバー後のツールチップ検査や右クリックメニューの項目選択を行えます。

`ListBox`、`ListView`、`TreeView`、`DataGrid` のような仮想化コントロールは、現在ビューポート内に見えている行のアイテムコンテナしか生成しません。したがって、素のビジュアルツリースナップショットには画面外の行が映りません。Graft では、コンテナを意識した操作で仮想化へ明示的に対処します。

- `ScrollIntoViewAsync` は、指定されたアイテムコンテナを実体化してからその識別子を返します。
- 条件指定の `DataGrid` 操作（`rowWhere` や `match` 付きの `selectRow`）は、`CollectionView.NewItemPlaceholder` をスキップしながら `0` 行目から `Items.Count - 1` 行目まで走査します。各行・各列をスクロールして表示し、レイアウトとディスパッチャーのアイドル処理をフラッシュしたうえで、表示テキストを序数比較（`exact` または `contains`）で照合します。

## `HwndHost` のエアスペース問題と `WebView2` の CDP マージ

WPF は DirectX サーフェス上に描画しますが、`HwndHost` 経由で埋め込まれた Win32 や WinForms のコントロールは独立したネイティブ子 HWND を所有します（いわゆる WPF のエアスペース問題）。そのため、WPF のビジュアルツリーウォーカーからは `HwndHost` のラッパー要素までは見えても、内側にあるネイティブのボタンやテキストボックスまでは見えません。

唯一の例外としてサポートしているのが `Microsoft.Web.WebView2.Wpf.WebView2` です。WebView2 パッケージへの強い NuGet 依存を避けるため、`ReflectionWebView2CdpBridge` は型の完全修飾名で `WebView2` を検出し、リフレクション経由で `CoreWebView2` の DevTools Protocol（CDP）メソッドを 15 秒のタイムアウト（`DefaultCdpTimeout`）付きで呼び出します。

`WpfUiTreeProvider.GetTreeAsync` は UI スレッドのデッドロックを避けるため、次の手順で動作します。

1. UI の `Dispatcher` 上で WPF ビジュアルツリーのスナップショットを取得し、初期化済みの `WebView2` ホストを収集する
2. UI スレッドをいったん解放し、`CoreWebView2` の COM コールバックがディスパッチャーで処理できるようにする
3. ディスパッチャーの外から CDP で DOM サブツリーを取得し、DOM ノードを `WebView2DomRegistry` に登録した合成 `TreeNode` へ変換して、対応する `WebView2` ホストノード配下へマージする

マージ後は、セレクターが登録済み DOM ノードへ解決されると、基本的な `invoke` や `setValue` が `WebView2CdpActions` 経由でルーティングされます。`WebView2` 以外の一般的な `HwndHost` コントロールは、これまでどおりホスト要素自体までが可視範囲となります。

## セレクターのスコア付けと控えめな自動修復

コントローラーは返された `TreeNode` スナップショットに対して、`SelectorWeights` に定義した固定の整数ウェイトでセレクターを解決します。

| 条件 | 重み | 挙動 |
| --- | --- | --- |
| `AutomationId` | `100` | 完全一致。単独でしきい値を上回る |
| `Name` | `60` | 完全一致。単独でしきい値に到達する |
| `ControlType` | `60` | 完全一致。単独でしきい値に到達する |
| `NearAutomationId` | `20` | 祖先要素のヒント。同点の切り分けと文脈の補強に使い、単独では採用しない |
| 採用しきい値 | `60` | 候補として採用するための最低スコア |

構造フィルター（`Child`、`Descendant`、`Sibling`、`Has`、`HasText`、`First`、`Last`、`Nth`）は、解決前に候補集合を絞り込みます。最高スコアの候補が複数並んで同点になった場合は、推測で選ばずに `element.ambiguous` を送出します。

要素が 1 件も見つからなかった場合、`SelectorHealer` は 2 つのプールから最大 `5` 件（`MaxCandidates`）の候補を生成し、順位付けして `FailureReport.HealingCandidates` に添付します。

- 緩和候補（`relaxed`）は、元のセレクターから 1 つ以上の条件を外して一致させた候補です（例: 自動化 ID のリネーム後に `Name` + `ControlType` で一致）。
- 安定識別子候補（`stableIdentity`）は、`Name` + `ControlType` + 最も近い祖先の自動化 ID を使って稼働中のノードへ一致させた候補です。

失敗中のクエリに対する自動リトライは意図的に厳しく絞っています。`SelectorHealer.TryGetAutoHeal` が修復セレクターを返すのは最大 1 回までで、次の条件をすべて満たすときに限られます。

- 失敗したセレクターに関係フィルターが含まれていないこと（`HasFilter` が `false`）。フィルター付きクエリから条件を落とすと、意図した要素間の関係まで変わりかねないためです。
- 対象は `relaxed` 候補に限ること。`stableIdentity` の提案は元のセレクターと条件を共有しないため、単一条件のクエリを無関係なコントロールへ誤誘導しかねず、レポート専用としています。
- 最高スコアの `relaxed` 候補がちょうど 1 件だけであり、スコアが `60` 以上で、解決されたノードが空でない `AutomationId` を持つこと。

どれか 1 つでも満たさない場合、Graft は推測でリトライしません。`element.notFound` で失敗させ、候補一覧を `FailureReport` に添えます。

## 4 段階のアクションディスパッチ

`Graft.Instrumentation.Wpf` 内部のアクションプロバイダーは、直接的で信頼性が高い方法から物理的な方法へという決まった順序で試行します。

```mermaid
flowchart TD
  Req["アクション要求 (例: invoke, setValue, toggle)"]
  Resolve["WPF Dispatcher 上で要素を解決 (または WebView2 DOM レジストリ)"]
  Custom{"第 1 段階: WpfControlActions ハンドラーが true を返したか？"}
  Done["アクション完了"]
  Native{"第 2 段階: ネイティブ WPF コントロール API が成功したか？"}
  Peer{"第 3 段階: AutomationPeer パターンが成功したか？"}
  Input["第 4 段階: SendInput による物理キーボード・マウス操作へフォールバック"]

  Req --> Resolve --> Custom
  Custom -- "はい" --> Done
  Custom -- "いいえ" --> Native
  Native -- "はい" --> Done
  Native -- "いいえ" --> Peer
  Peer -- "はい" --> Done
  Peer -- "いいえ" --> Input --> Done
```

1. **カスタムハンドラー（`WpfControlActions`）**: Telerik、DevExpress、Syncfusion などの商用コントロールスイートは、標準の WPF 基底クラスにはない固有の操作メソッドを持つことがあります。登録されたハンドラーが `true` を返せばその場で完了し、`false` を返せば第 2 段階へ進みます。
2. **ネイティブ WPF コントロール API**: 標準アクションは UI ディスパッチャー上でコントロール API を直接呼び出します（例: `Button.Click` の発火、`TextBox.Text` の設定、`ToggleButton.IsChecked` の切り替え、`ItemsControl` コンテナのスクロール）。カーソル移動やフォアグラウンドフォーカスを必要としません。
3. **`AutomationPeer` パターン**: 標準のコントロール型を継承していなくても、WPF の UIA パターン（`IInvokeProvider`、`IValueProvider`、`IToggleProvider`、`IExpandCollapseProvider`）を実装したカスタムコントロールならここで動作します。
4. **物理的な `SendInput`**: もともと物理入力を表す操作（ホバー、右クリック、ダブルクリック、ドラッグ、マウスホイール、人間速度のタイピング、キーコード入力）や、ネイティブ・ピアのフックを持たないコントロールは Win32 の `SendInput` へフォールバックします。

第 4 段階は実際の OS 入力イベントをアクティブなデスクトップへ注入するため、`SendInput` に到達するテストにはロック解除済みの対話型 Windows セッションが必要であり、複数のアプリウィンドウをまたいだ並列実行はできません。ソリューション全体のテスト実行で `dotnet test Graft.slnx -m:1` を指定し、単一アセンブリ内では `Graft.TestUtilities` の xUnit コレクションで直列化しているのはこのためです。

## 関連ページ

- [Core API](../reference/core-api.md): `Selector`、`ElementQuery`、`DragOptions` の仕様
- [カスタムコントロールの拡張と実行中アプリへの接続](../how-to/extend-custom-controls-and-connect-to-running-apps.md): `WpfControlActions` の登録例
- [セッションの再利用と UI テストの直列化](../how-to/reuse-sessions-and-serialize-ui-tests.md): `GraftAppFixture` による直列化の説明
