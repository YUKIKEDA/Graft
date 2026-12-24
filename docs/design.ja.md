[English](design.md) | 日本語

# Graft — WPF向けGUIテスト自動化ツール 開発概要

## 1. プロジェクトの目的

WPFアプリケーション向けのGUI（E2E）テスト自動化ツールを開発する。
Playwright（Web）やTestComplete（マルチフレームワーク対応の商用ツール）に相当する立ち位置を、
WPFに特化することで実現する。

対象は**自社で開発しソースコードを管理できるWPFアプリケーション**に限定する
（サードパーティ製の既存exeに対するブラックボックステストは対象外。詳細は3節参照）。

**初期ランタイムスコープ:** .NET 8 以降の WPF。.NET Framework 製 WPF は需要が固まってから検討する（10節参照）。

## 2. 既存ツールの調査結果と差別化の根拠

### 既存OSSツールの限界
FlaUI、WinAppDriver、TestStack.White、AppiumのWindows driverは、いずれも
**Windows標準のUI Automation（UIA）COM APIをラップしているだけ**の実装である。
これには構造的な限界がある：

- UIAはcrossプロセスのCOM呼び出しが必要なため、ツリー走査やプロパティ取得が遅い
- UIAはアクセシビリティAPIとして設計されており、カスタムコントロールでは
  操作用のパターン（InvokePattern等）が未実装なことが多い
- 状態変化の検知が粗いイベントかポーリングに頼らざるを得ない

これらのツールはUIA（正規の公開API）のみを使っているため、セキュリティソフトに
不審な挙動として検知されることは基本的にない。

### TestCompleteの優位性の正体
調査の結果、商用ツールTestCompleteが.NET/WPFアプリに対して持つ優位性は、
UIAとは別の「アプリケーションプロセス内部に直接アクセスする専用プラグイン」
（Open Applications機構）によるものであることが判明した。
これはまさに本プロジェクトが目指す「in-process直接アクセス」と同じ設計思想である。

### 結論：差別化ポイント
| ツール                                                   | アクセス方式                                           | 対象範囲                                          |
| -------------------------------------------------------- | ------------------------------------------------------ | ------------------------------------------------- |
| FlaUI / WinAppDriver / TestStack.White / Appium(Windows) | UIA(COM)ラップのみ                                     | 汎用Windows全般                                   |
| TestComplete                                             | フレームワーク別のin-process直接アクセス（非公開実装） | 汎用+多数フレームワーク、商用・高額               |
| **Graft（本プロジェクト）**                              | in-process直接アクセス（対象アプリへの事前組み込み）   | **WPFに特化、自社アプリ限定、OSS想定**            |

OSSの中でin-process直接アクセスを実装しているものは存在しないため、
スコープをWPF・自社アプリに絞ることで、実装をシンプルに保ちながら
TestComplete相当の精度を狙う、という位置づけ。

## 3. アーキテクチャ方針

### 【重要】方式変更の経緯

当初はプロセス注入（対象exeをサスペンド状態で起動し、`CreateRemoteThread`+`LoadLibrary`で
エージェントDLLを注入する方式）を検討していたが、以下の理由により
**対象アプリへの事前組み込み方式**に変更した。

**プロセス注入方式の問題点**
- `CreateRemoteThread`/`LoadLibrary`の組み合わせは、マルウェアの典型的な
  プロセスインジェクション手法と同一であり、AV/EDR製品のふるまい検知に
  引っかかりやすい。署名で軽減できるのはSmartScreenの警告表示のみで、
  EDRの挙動ベース検知には無力
- OSSプロジェクトの立ち上げ初期は「信頼の蓄積」がないため、特に検知されやすい
- アーキテクチャ（x86/x64/ARM64）の一致問題、CLR未初期化状態への対応など、
  実装上の不確実性・複雑性も高かった

**事前組み込み方式のメリット**
- 対象アプリ自身がテスト用のNuGetパッケージを参照し、起動時に自分でパイプサーバーを
  立ち上げる方式のため、プロセス注入という「外部から入り込む」操作が一切発生しない
- AV/EDRのプロセスインジェクション検知に引っかかる余地が構造的になくなる
  （セキュリティ上の懸念を「説明して回避してもらう」必要がなくなる）
- ネイティブ層（C++によるインジェクター・ブートストラップDLL）が丸ごと不要になり、
  実装がC#のみで完結する。ビルドパイプライン・保守コストが大幅に下がる

**トレードオフ（許容する制約）**
- ソースコードを管理できない対象（サードパーティ製アプリ、ブラックボックステスト）
  には使えない。これはPlaywright/Cypressが「自分たちのWebアプリを対象にする」のと
  同じ立ち位置であり、Graftの「WPFに特化する」という方向性とも矛盾しない
- 本番ビルドへの誤混入を防ぐ仕組みが必須（後述）

### 処理フロー

1. 対象アプリがフレームワーク別パッケージ（`Graft.Instrumentation.Wpf` または
   `Graft.Instrumentation.Avalonia`）を参照する（共有コア `Graft.Instrumentation` は間接依存）
2. アプリ起動時（`OnStartup` 等）に `Agent.Start()` を呼び出す
   （`GRAFT_TEST` コンパイル時のみ API が存在。詳細は下記）
3. 実行時に `GRAFT_ENABLE=1` がある場合のみ、エージェントが
   `GRAFT_PIPE_NAME` で名前付きパイプサーバーを起動する
4. コントローラー（`Graft.Core`）がパイプに接続し、`GRAFT_CONNECT_TOKEN` でハンドシェイク後、
   コマンド送受信を開始する
5. デフォルトではテスト完了後に対象プロセスを終了（セッション再利用はオプトイン）

```
[コントローラー: Graft.Core / Graft.McpServer]
   │ 名前付きパイプ
   │  4byte長さプレフィックス + JSONエンベロープ
   │  （バイナリは後続フレーム）
   ▼
[対象アプリ内エージェント: Graft.Instrumentation.* (.NET 8+)]
   ├─ Visual Tree Walker
   ├─ IElementAdapter（Wpf / Avalonia は別パッケージ）
   ├─ SendInput P/Invoke（入力インジェクション）
   └─ 名前付きパイプサーバー（同一ユーザー ACL）
```

プロセス注入層（インジェクター、ブートストラップDLL）は不要となったため、
アーキテクチャ図から完全に削除された。

### 本番ビルドへの誤混入防止（決定済み）

エージェントの起動コードが誤ってリリースビルドに残ると、本番アプリ上に
コマンド実行可能な名前付きパイプが立ってしまうため、重大なセキュリティホールになる。
対策の正本は次のとおり（`#if DEBUG` 単体や実行時フラグのみは採用しない）。

- **コンパイル時:** 専用シンボル `GRAFT_TEST` 外では `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` API 自体を消す
- **Analyzer:** 判定正本はプリプロセッサ記号 `GRAFT_TEST` の有無のみ（Configuration 名や
  `#if` 囲み緩和は使わない）。未定義コンパイルでの `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` の呼び出し・参照（メソッドグループやデリゲート参照を含む）はビルドエラー。
  Analyzer は `Graft.Instrumentation.Wpf` / `.Avalonia` 経由で自動導入する
- **実行時:** `GRAFT_ENABLE=1` が無い限りパイプを立てない
- **参照:** NuGet 同梱の `Graft.props` / `Graft.targets` を本線とする。
  有効化の正本はプロパティ `GraftTest=true`（`/p:GraftTest=true` または csproj）。
  サンプルに Configuration=`GraftTest` 便利構成も用意（targets が GraftTest=true を立てる）。
  Debug 構成への自動紐づけはしない。`GRAFT_TEST` を `DefineConstants` に追加。
  Analyzer 必須ルールは `GRAFT001`（`GRAFT_TEST` 外での `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` の呼び出し・デリゲート参照 → Error）。追加ルールは後追い。
  README にコピー＆ペースト例も載せる。常時参照も許容するが、上記コンパイル/Analyzer/実行時が最低ライン。
  `PrivateAssets` 単独は混入防止の正本にしない

### 接続・プロセス寿命（決定済み）

- パイプ名はランナーが生成し `GRAFT_PIPE_NAME` で渡す（並列テスト時の衝突回避）
- パイプ ACL は同一ユーザーのみ。接続後にプロトコル版＋`GRAFT_CONNECT_TOKEN` でハンドシェイク
- **同時接続は単一クライアントのみ**。追加接続は拒否。切断後の再接続＋Handshake は許可
- 公開主経路は **Launch**（Core が環境変数を付与して起動）。`Application.ConnectAsync(pipeName, token, timeout)` は、既に起動しているプロセス向けの低レベル `AgentConnection` API として案内する
- デフォルトは起動→終了。セッション再利用は Fixture 寿命へのオプトイン

### セマンティックツリー・セレクタ（決定済み）

- Visual Tree を共通 JSON スキーマへ正規化（`IElementAdapter`）
- 公開セレクタは **スコアリング方式の複合キー**（閾値以上の最高点。同点は `element.ambiguous`）。
  現行重み（`SelectorWeights`）: automationId=100, name=60, controlType=60, 近傍パス=20, 閾値=60。
  automationId / name / controlType は指定時に**ハードゲート**（不一致なら 0 点）で、加点は一致時のみ。
  このため `GetByName` / `GetByControlType` 単体でも閾値に届く（Phase 27 F02 で初期仮重み name=40 / controlType=15 から変更）。
  単体使用時の曖昧さは「閾値以上が複数 → `element.ambiguous`」で検出する
  ショートハンド API として automationId→name 相当も用意
- セッション内 `runtimeId` は、1回の `getTree` 走査が付ける通し番号である。テストとワイヤが使うのは公開セレクタである
- 要素操作は、既存 params の任意フィールドで公開セレクタを送る。フィールドは `automationId`、`name`、`controlType`、`nearAutomationId`、`nth`。`automationId` だけを置いた params はそのまま有効である。ドラッグのもう一方は `toAutomationId`、`toName`、`toControlType`、`toNearAutomationId`、`toNth` を使う
- Core は待ち、その呼び出しの heal、失敗レポートのために `getTree` を見て、heal したあとのセレクタを送る。エージェントは heal しない。`getTree` と同じ順序、同じ重み、同じハードゲートでライブの木を1回解決し、その要素を操作する。automation id が無い要素も操作できる。`child`、`sibling`、`has`、`hasText` は送らない。スクリーンショットも同じフィールドを使う。`ProtocolVersion.Current` は 1 のまま
- 採点は `Graft.Protocol` に置く。呼び出し側は `Graft.Core.Selectors.Selector` のまま書き、それをワイヤのフィールドへ写す。コード変更は #172
- リレーショナルフィルタ（`Selector.Has` / `Selector.HasText` / `Selector.Filter`、`ElementQuery.Filter` / `Has` / `HasText` / `First` / `Last`）と複数要素の取得・アサーション（`CountAsync`、`GetAllAsync`、`GetAllNamesAsync`、`GetAllValuesAsync`、`ExpectCountAsync`）は Core 側で `getTree` 上に評価する。操作時は一致したノードを平らな公開セレクタへ一意化してワイヤへ送る。Scenario JSON には `expectCount`（`count` >= 0）、MCP には `graft_expect_count` を追加し、いずれも既存の Q145 `target` 規約を使う
- Scenario JSON と MCP は、そのセレクタを入れ子の `target` に置く。フィールドは `automationId`、`name`、`controlType`、`nearAutomationId`、`nth`。トップレベルの `automationId` は短い形として残る。同じ側にはどちらか一方だけ置く。対象が必須のステップは、どちらか一方を置く。ドラッグのもう一方は `toAutomationId` か、同じフィールドの `to` で、左右は独立する。`expectName` の `name` は期待する表示名のまま。`screenshot` は両方なければ窓全体。`waitForWindow` と `waitForWindowClosed` の `automationId` は窓の識別子のままで、`target` は足さない。`child`、`sibling`、`has`、`hasText` は置かない。文書の `v` は 1 のまま。コード変更は #140
- Phase 1 必須ノード: `runtimeId`, `controlType`, `name`, `automationId`, `bounds`,
  `enabled`, `visible`, `focused`, `children`
  （パターン可否・現在値・セレクタ候補は早期追加するが Phase 1 完了条件外）
- `bounds` の外部正本は **対象ウィンドウクライアント領域の論理座標（DIP）**。
  物理/スクリーン変換はエージェント内部のみ（診断・Inspector の拡張フィールドには可）
- GetTree はデフォルト上限あり（深さ 25 / ノード 2,000）。超過時は切り詰め＋`truncated: true`。
  `GraftSession.GetTreeAsync(depth, maxNodes)` は `depth >= 0`、`maxNodes > 0`（既定 25 / 2,000）を受け取る。
  MCP `graft_get_tree` は `depth` 0〜25、`maxNodes` 1〜2,000（既定 25 / 2,000）に制限する。
  エージェントは要求値を `GetTreeOptions.MaxAllowedDepth = 100`、`MaxAllowedNodes = 50,000` にクランプする。
  内部のライブ要素解決は `ResolveMaxDepth = 512`、`ResolveMaxNodes = 100,000` を使う
- 一般的な `HwndHost` コントロール（WinForms やネイティブ Win32 子 HWND 等）は引き続き WPF のビジュアルツリー外であり走査しない（`getTree` に出るのはホスト要素まで）。
  一方 `WebView2`（`Microsoft.Web.WebView2.Wpf.WebView2`）は、12節で定めるリフレクションベースの CDP サブツリー合流によって対応する（[#93](https://github.com/YUKIKEDA/Graft/issues/93)）
- 仮想化リストは実現済み Visual Tree がデフォルト。`ScrollIntoView` / 実現 API を別途提供
- ウィンドウ: API・スキーマは最初からマルチウィンドウ（`windowId` / 対象切替）。
  Phase 1 実装はメインウィンドウからでよい。**実装完遂は Phase 7**（詳細は Q72〜）
- ツリー差分は初期 **Core 側のみ**（エージェントは上限付き完全ツリー）。
  失敗レポートの `treeDiff` は診断向け（`added` / `removed` / `changed`。`changed.fields` は変わった属性名、`before` / `after` は子を含まないスナップショット）。
  基準は直前の成功操作で使った getTree。基準が無い、または `GraftSession.IncludeTreeDiff == false` のときは付けない。対象窓を切り替えたら基準は捨てる。
  要素の同一性はツリー内で一意な `automationId`。無い・重複のときは親からのパス（無名は `#ControlType@siblingIndex`（兄弟のインデックス））。`runtimeId` は差分に使わない。bounds は 0.01 DIP 以内の差を同じとみなす。JSON Patch は後回し
- ソフトアサート: `GraftSession.SoftAssert()` の `Check` が `GraftException` を貯め、`DisposeAsync` で `expect.failed` を 1 回投げる。集約レポートの `failures` に個別の `FailureReport` が入る。`Check` の外の Expect は従来どおり即失敗。Scenario / MCP にソフト用のステップは無い

### 入力・待機・スレッド（決定済み）

- 論理操作は共通パターン名に正規化し、アダプタ内で **ネイティブ API → Peer/Provider → SendInput**
  の順で試す
- よくある型は対応表（Button→invoke、TextBox→setValue 等）。未知型は Peer パターン有無を見て汎用処理し、
  だめなら SendInput。ホワイトリスト制限はしない。
  利用者は `WpfControlActions` でコントロール型ごとに `invoke` / `setValue` / `toggle` を登録できる。
  実行時の型に一番近い登録が勝ち、ハンドラが `true` を返すとその場で終わる。`false` なら上記の組み込み順に進む。
  無効・非表示はハンドラに渡さない。Telerik / DevExpress / Syncfusion の実装は同梱しない
- Phase 1 完了条件の論理操作: `invoke` / `setValue`。続けて `toggle` とキー入力。
  `scrollIntoView` / `select` / `expand`・`collapse` は **Phase 5**（詳細は Q66）。
  ツリー `selected` / `expanded` と状態 Expect は **Phase 6**（詳細は Q67〜）
- `setValue`: ネイティブ代入（置き換え）優先。失敗時はクリア＋SendInput。
  `append` は後付け。`typeHuman` は `TypeHumanAsync(text, delay)`（wire `typeHuman`、`delayMs`）。
  1 Unicode スカラーずつ SendInput し、間隔の待ちはエージェントの要求スレッドで行うので UI のデバウンスが文字の間に動く。
  既存文字は消さない。`SetValueAsync` / `SendKeysAsync` は即時のまま
- 人間ペースのマウス操作: `moveHuman` / `clickHuman` / `doubleClickHuman` / `dragHuman` / `wheelHuman`（#252）。
  ターゲット解決とウィンドウ前面化は UI スレッドで行い、`SendInput` の補間とスリープのループはエージェントの要求スレッドで実行する。これにより途中の `MouseMove` / `DragOver` / `ToolTipService` / ホイールイベントがリアルタイムに処理され、完了時に `ContextIdle` をフラッシュする。
  軌道は決定論的（既定 `easeInOut` または `linear`、任意の 2 次ベジェ `curvature`）。`dragHuman` は失敗時にベストエフォートで `finally` にて `LeftUp` を送る。
  既存の即時マウス操作（`invoke`、`rightClick`、`doubleClick`、`hover`、`drag`、`clickAt`、`wheel`）は変更しない
- SendInput クリック点: Peer のクリック可能点 → なければ bounds 中心。オフセットはオプション
- DPI/座標変換はエージェント側で一元化し、外部には論理座標系のみを見せる
- ツリー走査・パターン・スクショを含む操作は **UI ディスパッチャへマーシャリングし同期待機**（ただし 12節で定める WebView2 の非同期 CDP サブツリーおよび操作呼び出しは UI ディスパッチャ外で非同期待機する）。
  操作パイプラインは直列
- アクションは actionable（可視・有効・ヒット可能）待ちがデフォルト
- オプトインの安定性・遮蔽チェック（#253）: wire `waitForStable` が UI スレッド外で連続フレームのスクリーン bounds をサンプリングし、任意で要素中心に対して `VisualTreeHelper.HitTest` を実行する。タイムアウト時は `element.notActionable`（`animating` または `occluded by <Type(id)>`）を返す。`WaitOptions.RequireStable` / `WaitOptions.RequireUnoccluded` で操作前自動チェックを有効化でき、`WaitForStableAsync` で明示的にも呼べる
- オプトインの Adorner ハイライトオーバーレイ（#258）: wire `highlight` / `clearHighlight` がヒットテストを阻害しない `HighlightAdorner`（`IsHitTestVisible = false`）を要素の `AdornerLayer` に付与し、枠線・ポインターマーカー・任意ラベルを描画する。`durationMs` 経過後または `clearHighlight` で除去する。`TimelineOptions.AutoHighlight` でタイムライン撮影時の自動ハイライトを有効化できる（既定はオフ）
- ファイルドラッグ＆ドロップ模擬（#257）: wire `dropFiles` が `DataObject(DataFormats.FileDrop, paths)` を構築し、対象要素または最も近い `AllowDrop` 先祖に対して `PreviewDragEnter` / `DragEnter` / `PreviewDragOver` / `DragOver` / `PreviewDrop` / `Drop` を送出する（受け入れ先が無い場合は `element.notActionable`）。MCP `graft_drop_files` と `graft_run_scenario` は全パスに `McpPathPolicy` を適用する
- ビジネス期待は Expect ステップが正本。イベント優先、だめならポーリング
- デフォルトタイムアウト: アクション前待ち 5s / Expect 10s / 起動+Handshake 30s（Options で上書き可）
- Wait / Expect は **Core 側**。エージェントは原子的な状態取得と操作に徹する

### ワイヤプロトコル（決定済み）

- フレーミング: 4 byte 長さプレフィックス + ボディ（当面 JSON）
- エンベロープ: 要求 `{ v, id, method, params }` / 応答 `{ v, id, ok, result|error }`
- プロトコル版 `v` は整数（初期 `1`）。Handshake で完全一致必須。不一致は失敗。版交渉は後回し
- `error`: `{ code, message, details? }`。初期文書化コード:
  `handshake.rejected`, `protocol.versionMismatch`, `element.notFound`, `element.ambiguous`,
  `element.notActionable`, `action.timeout`, `action.failed`, `window.notFound`,
  `pipe.disconnected`, `expect.failed`, `selector.invalid`
  （Expect 系は Core 発行でも同じ語彙）。診断レポートの常時添付はしない
- 初期は同期・直列・単一クライアント。サーバープッシュ通知は後回し
- 任意の追加メソッド（12節の `paste` など）でも `ProtocolVersion.Current` は `1` のままとする
- スクショ等のバイナリ: JSON メタフレームの直後に raw バイナリフレーム
- MessagePack: 計測フックを入れ、仮閾値（GetTree p95 50ms / 本文 512KB）で評価ゲート。
  即切替はしない。スクショは raw フレーム済みのため対象外。多言語/gRPC は v1 スコープ外

## 4. 技術スタック

| レイヤー                                                  | 言語                                       | 備考                                                                   |
| --------------------------------------------------------- | ------------------------------------------ | ---------------------------------------------------------------------- |
| エージェント（Visual Tree走査・入力実行・パイプサーバー） | C# (.NET 8以降)                            | `Graft.Instrumentation` + フレームワーク別パッケージ                   |
| コントローラー（テストランナー向けSDK）                   | C#                                         | 操作モデルはフレームワーク非依存。サンプル/TestUtilities は xUnit から |
| 通信プロトコル                                            | 名前付きパイプ + 長さプレフィックス + JSON | ローカル専用。MessagePack は計測後に検討                               |
| 入力インジェクション実行                                  | C#からP/Invokeで`SendInput`を直接呼び出し  | パターン失敗時のフォールバック                                         |

**ネイティブ(C++)層は不要になった。** プロジェクト全体をC#のみで実装できる。

## 5. プロジェクト構成案（更新版）

```
Graft/
├── src/
│   ├── Graft.Instrumentation/            # 共有コア（パイプ、Agent、Input、共通契約）
│   │   ├── Pipe/
│   │   ├── Input/
│   │   └── Agent.cs
│   │
│   ├── Graft.Instrumentation.Wpf/        # WPF アダプタ（Analyzer を自動導入）
│   │   ├── WpfGraft.cs
│   │   └── WpfElement*.cs
│   │
│   ├── Graft.Instrumentation.Avalonia/   # Avalonia アダプタ（Analyzer を自動導入）
│   │   └── AvaloniaElementAdapter.cs
│   │
│   ├── Graft.Instrumentation.Analyzer/   # GRAFT001: GRAFT_TEST 外の Agent.Start、WpfGraft.Use、WpfControlActions をエラー化
│   │
│   ├── Graft.Protocol/                   # ワイヤ／ツリー等の共有スキーマ
│   │
│   ├── Graft.Core/                       # 操作モデル、Fluent、Scenario(JSON)、待機、自己修復
│   │   ├── Selectors/
│   │   ├── Elements/
│   │   ├── Scenario/                     # 宣言的 JSON（正本の交換形式）
│   │   └── Application.cs                # Launch / 低レベル Connect
│   │
│   ├── Graft.McpServer/                  # Phase 3: MCP ホスト（Core の薄いラッパー）
│   │
│   └── Graft.TestUtilities/              # まず xUnit。NUnit/MSTest は後追い
│
├── tools/
│   ├── Graft.SmokeClient/                # M0: Handshake + GetTree 手動検証コンソール
│   └── Graft.Inspector/                  # FlaUInspect相当（将来）
│
├── tests/
│   ├── Graft.Instrumentation.Tests/
│   ├── Graft.Core.Tests/
│   └── sample-apps/
│       ├── SampleWpfApp/
│       └── SampleAvaloniaApp/
│
├── Graft.slnx
├── Directory.Build.props
└── README.md
```

### 構成上のポイント（更新版）
- ネイティブ層（`native/`）は廃止。プロジェクト全体は `.slnx` 一つで完結する（`.sln` はコミットしない）
- Instrumentation は **共有コア + フレームワーク別パッケージ**に分割（依存の汚染を防ぐ）
- Analyzer は Wpf/Avalonia パッケージ経由で自動導入する
- 利用側ビルド支援として `Graft.props` / `Graft.targets` を NuGet 同梱（`GraftTest=true` 入口）
- `Graft.Protocol` はエージェント・コントローラー双方から参照される共有スキーマ
- Fluent / Scenario(JSON) / MCP はいずれも同じ内部操作モデルにコンパイルする（どれも唯一の正本ではない）
- Scenario は初期は `Graft.Core` 内。MCP のみ `Graft.McpServer` に分離
- 自己修復セレクタは **Core 側**。Instrumentation は現在ツリーとヒント提供に徹する
- `Graft.TestUtilities` は xUnit 向け。`GraftAppFixture` がコレクション単位で Launch / Dispose する。直列化の `[CollectionDefinition(DisableParallelization = true)]` はテストアセンブリ側に置く（属性は継承されない）。アセンブリをまたぐ SendInput は引き続き `dotnet test -m:1`
- NuGet は全 `Graft.*` パッケージ（`.github/workflows/pack.yml` で計 9 パッケージ）を同一バージョンで出す（最初は 0.1.0。1.0 未満は公開 API を壊してよい）。ワイヤ互換の正本は `ProtocolVersion.Current`（整数の完全一致）。ライブラリパッケージは `net8.0;net10.0`（`Graft.Instrumentation.Wpf` は `net8.0-windows;net10.0-windows`）をマルチターゲットし、`Graft.Instrumentation.Analyzer` は `netstandard2.0`、`Graft.McpServer` は `net8.0`（`RollForward=Major`）のままとし、`Directory.Build.props` で `TreatWarningsAsErrors=true` にする。公開物の Instrumentation / WPF は `lib/<tfm>/` に stripped の `Release` アセンブリを置き（`Lib.Harmony` は private 扱い）、`GraftTest` アセンブリと対応する `0Harmony.dll` は `grafttest/<tfm>/` に同梱して `GraftTest=true` 時のみ `buildTransitive` ターゲットで差し替える（`TargetFrameworkVersion` >= 10.0 なら `net10.0` / `net10.0-windows`、それ以外は `net8.0` / `net8.0-windows`）。GRAFT001 は同じ nupkg の `analyzers/dotnet/cs` に入れる（ProjectReference の依存は nuspec で Analyzers が除外される）。`Graft.McpServer` は `graft-mcp` .NET ツールとして pack する（`PackAsTool=true`、`IncludeSymbols=false` のため `.snupkg` は出力しない）。公開はタグ `v*` と NuGet.org
- 計画中のドキュメント用パッケージ `Graft.Docs`（ネイティブ依存なし）と `Graft.Docs.Skia`（任意の SkiaSharp レンダラー）は、`Graft.Core` や Instrumentation 系パッケージとは分離する。11節を参照

## 6. プロダクト名

**Graft**（接ぎ木）。対象アプリに直接コードを組み込み内部に接続するという技術の本質を表す名称として採用
（当初はプロセス「注入」のニュアンスで命名したが、事前組み込み方式に変更した後も
「対象に接続する」という核心的なコンセプトは共通しているため、名称はそのまま維持する）。
単語自体からは「GUIテスト自動化ツール」であることは伝わりにくいため、
README・パッケージ説明・CLIヘルプ等では必ず
「Graft — In-process UI testing for WPF」のようなタグラインを併記する運用とする。

## 7. 推奨する着手順序（更新版）

### マイルストーン受け入れ条件

| ID     | 受け入れ条件（これで「できた」）                                                                                                                                                                                                                                  | 含めない／後回し                                       |
| ------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------ |
| **M0** | SampleWpfApp（.NET 8）+ Instrumentation.Wpf。`GRAFT_TEST` 外では Start API 無し／`GRAFT001` Error。環境変数ゲート付きでパイプ起動。`tools/Graft.SmokeClient` が Sample を Launch し Handshake + GetTree で SampleButton の name/bounds 取得（Connect 手起動も可） | props/targets 便利化、Screenshot、invoke、Core Launch  |
| **M1** | M0 ＋ ウィンドウ PNG スクショ（メタ+raw）＋ `invoke` でボタンクリック確認（TextBlock 変化）。`Graft.props`/`targets`（`GraftTest=true`）                                                                                                                          | setValue は M1 期間に追加可。Core Launch / xUnit は M2 |
| **M2** | M1 ＋ `Graft.Core` の Launch 経由 xUnit テスト1本が緑（SmokeClient 無しで主経路）                                                                                                                                                                                 | Avalonia、Scenario、MCP、自己修復                      |

**SampleWpfApp（M0 時点）:** Button（`AutomationId=SampleButton`）+ TextBox + クリックで変わる TextBlock。

**最初に置くリポジトリ範囲:** M0 プロジェクト一式 + `Directory.Build.props` 土台 + tests フォルダ。
Core / Avalonia / McpServer 等の空スケルトンは作らない。

### 作業順

1. **M0:** Directory.Build.props → SampleWpfApp → Protocol + Instrumentation(+Wpf) → Analyzer(`GRAFT001`) → SmokeClient（Launch 正本）
2. **M1:** Screenshot + `invoke` + props/targets。続けて `setValue` / `toggle` / キー
3. **M2:** Core Launch・待機・スコアリングセレクタ・エラーコード + xUnit 1本
4. Phase 2 以降（失敗診断、Scenario JSON、MCP、自己修復）

## 8. LLMによるテスト作成・修正・確認への対応

### 背景・目的
E2Eテストは一般に壊れやすく、メンテナンスコストが高いという課題がある。
本プロジェクトでは、テストの作成・失敗時の修正・実行結果の確認をLLMが行えることを
前提にツールを設計する。これにより、UI変更のたびに人力でセレクタやテストコードを
修正するコストを削減することを狙う。

### 追加する機能

1. **スクリーンショット取得機能**
   - in-process で対象ウィンドウを画像化してパイプ返却
   - デフォルト: ウィンドウ全体 PNG。JPEG/品質・要素クロップはオプション API

2. **構造化された失敗診断レポート**
   - 必須最小: 失敗ステップ、期待、実際、タイムアウト有無、対象セレクタ
   - デフォルト添付: 直近 N 操作ログ、失敗時ツリー（差分可）、スクショ参照
   - 自己修復候補・詳細環境情報は Phase 4 まで任意拡張

3. **宣言的テストフォーマット**
   - 交換形式の正本は **JSON**（JSON Schema で契約）。YAML は後回し
   - Fluent API も Scenario も MCP も、同じ内部操作モデルにコンパイルする
   - 実装は `Graft.Core` 内（初期は別プロジェクト `Graft.Scenario` にしない）

4. **MCP的な対話インターフェース**
   - Phase 1〜2 の機能を公開する薄いラッパー（`Graft.McpServer`）

5. **自己修復セレクタ**
   - ロジックは Core。Instrumentation は現在ツリーと安定ヒントを返すだけ

### Avalonia Headless との関係

Avalonia 公式の Headless Testing Platform は、ウィンドウ／描画を差し替えた
**コントロール／レイアウト試験**向けであり、Graft の実プロセス E2E とは相補関係にある。
Graft 自身は Headless バックエンドを提供・統合しない。Headless 上アプリへの対応は需要次第で後付け。

### CI / 実行環境

インタラクティブな Windows セッションを基本前提とする。
Graft は仮想ディスプレイを提供しない。純 Session 0 / オフスクリーン専用モードは初期対象外。

GitHub Actions:

- ホスト（必須ゲート）: `.github/workflows/ci.yml`（`windows-latest`）。CSharpier・ビルド・アプリ起動なしのテスト。
- 全解 E2E: `.github/workflows/ui.yml`。セルフホスト（インタラクティブログオン、画面ロックしない、ラベル `windows` + `interactive`）。リポジトリ変数 `GRAFT_ENABLE_UI_CI=true` で `main` push / 手動実行。公開リポジトリのため fork PR では動かない。手順は `CONTRIBUTING.md`。

### 実装フェーズと優先順位

| フェーズ  | 内容                                                 | 位置づけ                                                                                                                  |
| --------- | ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------- |
| Phase 1   | Instrumentation 本体 + スクショ + 原子的操作コマンド | 基盤。Wait/Expect は Core                                                                                                 |
| Phase 2   | 構造化失敗診断 + 宣言的 JSON シナリオ                | LLM が使える中核。操作モデルを Core に集約                                                                                |
| Phase 3   | `Graft.McpServer`                                    | Phase 1〜2 の薄い公開層                                                                                                   |
| Phase 4   | 自己修復セレクタ                                     | Core 側で精度を磨き込む                                                                                                   |
| Phase 5   | WPF 残アクション（scroll / select / expand）         | 仮想化対応を含む操作面の穴埋め                                                                                            |
| Phase 6   | ツリー状態（`selected` / `expanded`）+ Expect        | 診断・LLM。Phase 5 操作の状態検証                                                                                         |
| Phase 7   | ウィンドウ／モーダル（list/switch/wait/開封）        | WPF カバレッジ。競合ギャップの窓面                                                                                        |
| Phase 8   | DataGrid 行中心 MVP + `checked`                      | 複雑ホスト UI。セル R/W は次フェーズ                                                                                      |
| Phase 9   | DataGrid セル R/W（Text 列 MVP）                     | ホスト＋(row, col)。OS ダイアログは次                                                                                     |
| Phase 10  | OpenFile ダイアログ・シーム（方針 + MVP）            | Arm + Harmony CommonItemDialog.RunDialog                                                                                  |
| Phase 11  | SaveFile ダイアログ・シーム（OpenFile 同型 MVP）     | Arm + 同一 RunDialog パッチ（Save のみ）                                                                                  |
| Phase 12  | OpenFolder ダイアログ・シーム（同型 MVP）            | Arm + 同一 RunDialog（`FolderName`）                                                                                      |
| Phase 13  | MessageBox シーム（Runtime MVP）                     | Arm + Harmony `MessageBox.Show`                                                                                           |
| Phase 14  | キー chord / 特殊キー（`pressKeys`）                 | `PressAsync`。Avalonia は後ろへ                                                                                           |
| Phase 15  | 公開 Screenshot（Session / Scenario / MCP）          | 既存 wire を第一級化。要素クリップは含めない                                                                              |
| Phase 16  | 右クリック + ContextMenu / MenuItem                  | `RightClickAsync` + 開いたメニューをツリーに                                                                              |
| Phase 17  | TabControl 選択（`select` 拡張）                     | 既存 `SelectAsync(index)`。Slider 等は次                                                                                  |
| Phase 18  | Slider 値設定（`setValue` 拡張）                     | Invariant double → `Slider.Value`。複数選択は次                                                                           |
| Phase 19  | ListBox 複数選択（`selectMany`）                     | 置換セマンティクス。DataGrid 複数行は含めない                                                                             |
| Phase 20  | Menu バー（既存 `invoke`）                           | トップ+1段サブ。開いたサブをツリーに                                                                                      |
| Phase 21  | DataGrid 列キー + CheckBox 列                        | Header `columnKey`。複数行選択は次                                                                                        |
| Phase 22  | DataGrid 複数行選択（`selectMany` 拡張）             | Extended + FullRow。次はギャップ洗い出し                                                                                  |
| Phase 23  | 競合シナリオ対照表（WPF Must 洗い出し）              | 文書のみ。Must 確定。Avalonia は Must 後                                                                                  |
| Phase 24  | 待ち / Expect / 画面遷移・進捗                       | Wait/Expect 強化 + value + 進捗 Sample                                                                                    |
| Phase 25  | マウス高度                                           | dbl/hover/drag/clickAt/wheel（SendInput）                                                                                 |
| Phase 26  | メニュー深さ                                         | `SelectMenuAsync` / ContextMenu サブ / U04                                                                                |
| Phase 27  | 探索・パス・キー指定                                 | GetByName/相対/Select key/SelectTree                                                                                      |
| Phase 28  | DataGrid 残り                                        | Template/セル選択/行キー/ソート/行 CRUD                                                                                   |
| Phase 29a | 入力・トグル・キー穴                                 | V03/V05/T03/T04/K03/K04                                                                                                   |
| Phase 29b | リスト / その他 UI 穴                                | L04/L06/C01/C03–C06                                                                                                       |
| Phase 31  | SendInput 並列対策                                   | X04。正本 `-m:1` で Done（mutex 見送り）                                                                                  |
| Phase 32  | Frame 遷移（H02）                                    | Frame のみ。専用 DSL なし                                                                                                 |
| Phase 33  | 操作タイムライン（D06）                              | PNG 連番 + HTML。Must。GIF/FFmpeg なし                                                                                    |
| Phase 34  | SampleTodoApp（利用ガイド正本）                      | MVVM/DI/テーマ + 実 JSON E2E                                                                                              |
| Phase 35  | 要素クリップ Screenshot（P02）                       | Must。窓クリップ + Popup RTB + ToolTip ノード。開時 overlay はホスト合成                                                  |
| （並行）  | WPF UI Gallery 最深部 E2E                            | ローカル `tests/wpfui` + `WpfUi.Gallery.Graft.Tests` |

## 9. 未検討・今後の課題

- `GRAFT001` のメッセージ文言、マルチターゲット時の記号伝播の検証項目
- `Graft.props` / `Graft.targets` の具体 MSBuild 断片（サンプルへの落とし込み）
- よくある型の対応表の具体行（WPF の型名）
- セレクタ重みの実測チューニング、`details` スキーマのフィールド確定
- scroll/select の項目キー・表示名指定（index 正本の次候補）
- 実 OS コモンダイアログの UIA 操作（方針上非採用。必要なら別検討）
- WPF 競合ギャップ（正本: [competitive-gap.md](./competitive-gap.md)。Must 確定済み → Phase 24+）
- Inspector は任意（自社アプリでは getTree で代替しやすい）
- MessagePack 評価用の実測ログ形式
- .NET Framework WPF 対応の要否（需要が固まってから）
- 多言語バインディング / gRPC（v1 スコープ外。再検討は操作モデル安定後）
- （参考・不採用）プロセス注入方式の AV/EDR・コード署名問題は、事前組み込みへの変更で実質解消
- **テスト並列と SendInput:** `SampleUiCollection` / `McpUiCollection` はアセンブリ内直列化のみ。`dotnet test Graft.slnx` を並列のまま回すと Core / Sample / MCP が同時に SampleWpfApp を起動し、SendInput（click / keys / chord / rightClick）がフォーカス競合でフレークしうる（症状例: PressKeys 後に `ello` 残存、SendKeys 空振り、ContextMenu が開かず MenuItem 待ちタイムアウト）。**正本: `dotnet test Graft.slnx -m:1`**（または UI 系プロジェクトを順実行）。プロセス横断 mutex の試作は前景確保不足で見送り

## 10. 設計決定ログ

設計詰め（grill）で合意した事項。本文と矛盾する場合は本節および反映済み本文を正とする。

| ID   | 決定                                                                                                                                                                                                                                 |
| ---- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Q1   | 初期ランタイムは .NET 8+ の WPF/Avalonia のみ。.NET Framework WPF は需要後                                                                                                                                                           |
| Q2   | Instrumentation は共有コア + `.Wpf` / `.Avalonia` に分割                                                                                                                                                                             |
| Q3   | 有効化は `GRAFT_TEST`（コンパイル）+ Analyzer エラー + 実行時オプトイン                                                                                                                                                              |
| Q4   | 実行時オプトインは環境変数（ランナーが付与）                                                                                                                                                                                         |
| Q5   | パイプ名はランナー生成 → `GRAFT_PIPE_NAME` で渡す                                                                                                                                                                                    |
| Q6   | プロセス寿命はデフォルト起動→終了。再利用はオプトイン                                                                                                                                                                                |
| Q7   | 公開セレクタは複合キー。runtimeId は内部ハンドル                                                                                                                                                                                     |
| Q8   | Fluent / Scenario / MCP は同じ内部操作モデルへ。唯一の正本は置かない                                                                                                                                                                 |
| Q9   | 宣言的シナリオの正本は JSON。YAML は後回し                                                                                                                                                                                           |
| Q10  | Scenario は Core 内。MCP のみ `Graft.McpServer` に分離                                                                                                                                                                               |
| Q11  | 自己修復は Core。Instrumentation はツリーとヒント提供                                                                                                                                                                                |
| Q12  | 条件付き参照を推奨。常時参照も可。Analyzer + シンボル + 環境変数が最低ライン                                                                                                                                                         |
| Q13  | マルチウィンドウを API 初期から設計。Phase 1 実装はメインから                                                                                                                                                                        |
| Q14  | UI 操作はディスパッチャへマーシャリングし同期・直列                                                                                                                                                                                  |
| Q15  | actionable 待ち + Expect 正本。イベント優先、なければポーリング                                                                                                                                                                      |
| Q16  | フレーミングは 4byte 長さプレフィックス + ボディ                                                                                                                                                                                     |
| Q17  | スクショデフォルトはウィンドウ PNG。JPEG/クロップはオプション                                                                                                                                                                        |
| Q18  | バイナリは JSON メタの後続 raw フレーム                                                                                                                                                                                              |
| Q19  | パイプ ACL は同一ユーザー。版 + CONNECT_TOKEN でハンドシェイク                                                                                                                                                                       |
| Q20  | 共通エンベロープ `{v,id,method,params}` / `{v,id,ok,result\|error}`                                                                                                                                                                  |
| Q21  | `GRAFT_TEST` 外は Start API 消去 + 呼び出し Analyzer エラー。DEBUG 判定は使わない                                                                                                                                                    |
| Q22  | 失敗診断は最小必須 + 標準添付デフォルト。自己修復候補は Phase 4 任意                                                                                                                                                                 |
| Q23  | 仮想化は実現済みツリーがデフォルト。実現/スクロール API を別途                                                                                                                                                                       |
| Q24  | Phase 1 エージェントは原子的操作まで。Wait/Expect は Core                                                                                                                                                                            |
| Q25  | Phase 1 必須ツリー項目は B セット。パターン/値/セレクタ候補は完了条件外                                                                                                                                                              |
| Q26  | タイムアウト既定: アクション 5s / Expect 10s / 起動+Handshake 30s                                                                                                                                                                    |
| Q27  | CI はインタラクティブセッション前提。ホスト Actions は format/build/unit（`ci.yml`）。全解 E2E はセルフホスト `ui.yml`（`GRAFT_ENABLE_UI_CI`）。Graft は仮想ディスプレイ非提供                                                       |
| Q28  | Avalonia Headless とは相補。Graft は実プロセス E2E。Headless 対応は需要後                                                                                                                                                            |
| Q29  | 環境変数: `GRAFT_ENABLE` / `GRAFT_PIPE_NAME` / `GRAFT_CONNECT_TOKEN`                                                                                                                                                                 |
| Q30  | 主経路は Launch。`Connect` は低レベル API                                                                                                                                                                                            |
| Q31  | MessagePack は計測後検討。多言語/gRPC は v1 外                                                                                                                                                                                       |
| Q32  | Core は FW 非依存。TestUtilities/サンプルは xUnit から                                                                                                                                                                               |
| Q33  | Analyzer は Instrumentation.Wpf / .Avalonia から自動導入                                                                                                                                                                             |
| Q34  | 本決定を section 10 に記録し、構成・着手順・本文へ反映                                                                                                                                                                               |
| Q35  | Analyzer 判定は `GRAFT_TEST` 記号のみ。Configuration / `#if` 緩和は使わない                                                                                                                                                          |
| Q36  | `Graft.props`/`targets` 本線（`GraftTest=true`）。README にコピー例も                                                                                                                                                                |
| Q37  | GetTree はデフォルト上限＋`truncated`＋ depth/maxNodes/起点指定                                                                                                                                                                      |
| Q38  | デフォルト 25/2,000。expanded 50/10,000                                                                                                                                                                                              |
| Q39  | ツリー差分は初期 Core 側のみ。エージェント差分は後回し                                                                                                                                                                               |
| Q40  | 論理操作はネイティブ → Peer → SendInput                                                                                                                                                                                              |
| Q41  | Phase 1 完了は `invoke`+`setValue`。toggle/キー次点。scroll/select/expand は後続                                                                                                                                                     |
| Q42  | MessagePack は計測＋仮閾値で評価。即切替しない                                                                                                                                                                                       |
| Q43  | 単一クライアント。再接続＋Handshake 可                                                                                                                                                                                               |
| Q44  | 外部座標はウィンドウクライアント論理 DIP。変換はエージェント内                                                                                                                                                                       |
| Q45  | セレクタはスコアリング＋閾値。同点は ambiguous。ショートハンド別途                                                                                                                                                                   |
| Q46  | `error` は `{code,message,details?}`。安定コードを文書化                                                                                                                                                                             |
| Q47  | `v` は整数。Handshake 完全一致。版交渉は後回し                                                                                                                                                                                       |
| Q48  | Q35〜 を本文・section 9/10 へ即反映                                                                                                                                                                                                  |
| Q49  | セレクタ重み: automationId=100, name=60, controlType=60, 近傍パス=20, 閾値=60（初期 name=40 / controlType=15 から Phase 27 F02 で変更。name / controlType はハードゲート）                                                           |
| Q50  | 安定エラーコード初期セット（handshake/protocol/element/action/window/pipe/expect/selector）。PR #306 で未使用の `agent.notEnabled` を削除                                                                                                                                                                                                  |
| Q51  | setValue はネイティブ置換優先、失敗時クリア+SendInput。append/typeHuman は後付け                                                                                                                                                     |
| Q52  | SendInput クリックは Peer 点→中心。オフセットオプション可                                                                                                                                                                            |
| Q53  | ツリー差分デフォルトは診断向け。JSON Patch は後回し                                                                                                                                                                                  |
| Q54  | Analyzer 必須は GRAFT001 Error のみ。追加ルールは後追い                                                                                                                                                                              |
| Q55  | GraftTest=true が正本。Configuration=GraftTest はサンプル便利構成。Debug 紐づけなし                                                                                                                                                  |
| Q56  | よくある型は対応表、未知型は Peer→SendInput。ホワイトリスト制限なし                                                                                                                                                                  |
| Q57  | Q49〜反映後、最初の実装マイルストーン受け入れ条件を詰める                                                                                                                                                                            |
| Q58  | マイルストーンを M0/M1/M2 の三段に分ける                                                                                                                                                                                             |
| Q59  | M0 に GRAFT_TEST+環境変数+Analyzer。props/targets は M1                                                                                                                                                                              |
| Q60  | M0 手動クライアントは `tools/Graft.SmokeClient`                                                                                                                                                                                      |
| Q61  | M0 直結をあと数問してから閉じ、実装へ                                                                                                                                                                                                |
| Q62  | SmokeClient は Launch と Connect 両方。M0 デモ正本は Launch                                                                                                                                                                          |
| Q63  | Sample は Button + TextBox + クリックで変わる TextBlock                                                                                                                                                                              |
| Q64  | 最初は M0 一式 + Directory.Build.props + tests 土台。空スケルトンは作らない                                                                                                                                                          |
| Q65  | 実装は gitignore + 雛形から。M0 は Batch 単位で進める                                                                                                                                                             |
| Q66  | Phase 5: scrollIntoView / select / expand・collapse。                                                                                                                                                    |
| Q67  | Phase 6: TreeNode に `selected`/`expanded` を `bool?`（非該当は null/省略）。プロトコル v1 のまま                                                                                                                                    |
| Q68  | selected は選択系のみ（項目ノード）。expanded は開閉対象（TreeViewItem/Expander）。checked は別途                                                                                                                                    |
| Q69  | ExpectSelectedAsync / ExpectExpandedAsync。null は expect.failed。Scenario/MCP は薄い追従                                                                                                                                            |
| Q70  | Phase 6 受け入れは ListBox 実現済み項目 + TreeViewItem。Combo 項目 Expect は完了条件外                                                                                                                                               |
| Q71  | Phase 6 時点の次候補は Avalonia → Inspector だったが、Q72 で WPF カバレッジを先行に改訂                                                                                                                                              |
| Q72  | Phase 7: マルチウィンドウ + WPF モーダル。Avalonia/Inspector は WPF カバレッジ後。                                                                                                                       |
| Q73  | 窓はセッション内 `windowId`。List/Switch。メタ: title/automationId/isModal/isActive。既定ターゲット切替                                                                                                                              |
| Q74  | ShowDialog 開封は `InvokeOpeningWindow`（BeginInvoke+出現待ち、既定自動 Switch）。素の Invoke は非対応                                                                                                                               |
| Q75  | WaitForWindow は title および／または automationId。全窓マージツリー・OS ダイアログ実装は含めない                                                                                                                                    |
| Q76  | Phase 7 の次は OS ダイアログ方針 or 複雑 UI。Avalonia → Inspector は最後寄り                                                                                                                                                         |
| Q77  | Phase 8: DataGrid **行中心 MVP** + 同一 Phase 最終 Batch で `checked`。                                                                                                                                  |
| Q78  | API は既存 `scrollIntoView` / `select`（ホスト＋index）。新 wire なし。Sample は FullRow+Single のみ                                                                                                                                 |
| Q79  | ツリーは実現済み `DataGridRow` + `selected`。行に安定 automationId。セル座標／編集／ソートは含めない                                                                                                                                 |
| Q80  | 公開は既存 Scenario ステップの薄い E2E。DataGrid 専用 MCP は作らない                                                                                                                                                                 |
| Q81  | Phase 8 の次は DataGrid **セル R/W**。OS ダイアログ・Avalonia・Inspector はさらに後                                                                                                                                                  |
| Q82  | Phase 9: DataGrid **セル R/W**（Text 列）。                                                                                                                                                              |
| Q83  | 指定はホスト＋(rowIndex, columnIndex)。API: GetCellText / SetCellValue / ExpectCellText + 同名 wire                                                                                                                                  |
| Q84  | 書込は BeginEdit→値→CommitEdit。列は DataGridTextColumn のみ。ツリーに DataGridCell は出さない                                                                                                                                       |
| Q85  | Sample は FullRow+Single のまま編集可能 Text 列。Scenario/MCP 薄い追従                                                                                                                                                               |
| Q86  | Phase 9 の次は **OS 共通ダイアログ方針**。列キー／他列種は後続                                                                                                                                                                       |
| Q87  | Phase 10: OpenFile **Runtime シーム**（方針+MVP）。実 OS UIA はしない。                                                                                                                                 |
| Q88  | アプリは素の `OpenFileDialog`。Harmony で `CommonItemDialog.RunDialog` を差し替え。業務コードに Graft API なし                                                                                                                       |
| Q89  | 事前 Arm（単一パス OK / Cancel、一回限り）。未アームは実ダイアログ。開封は `waitForNewWindow:false`。PR #286 で `Multiselect` 用の `ArmOpenFileAsync(IReadOnlyList<string> paths)`（MCP `graft_arm_open_files`）を追加                                                                                                                 |
| Q90  | Phase 10 の次は **SaveFile シーム**。Avalonia / Inspector は後ろ                                                                                                                                                                     |
| Q91  | Phase 11: SaveFile **Runtime シーム**（OpenFile 同型）。                                                                                                                                                |
| Q92  | 素の `SaveFileDialog`。同一 `CommonItemDialog.RunDialog` パッチ。`DialogArm.SaveFile` は `DialogArm.OpenFile` と独立                                                                                                                  |
| Q93  | `ArmSaveFile` / `ArmSaveFileCancel`、一回限り、`waitForNewWindow:false`。Scenario/MCP 薄い追従                                                                                                                                       |
| Q94  | Phase 11 の次は **Folder シーム**。Avalonia / Inspector は後ろ                                                                                                                                                                       |
| Q95  | Phase 12: OpenFolder **Runtime シーム**（Open/Save 同型）。                                                                                                                                             |
| Q96  | 素の `OpenFolderDialog`。同一 `RunDialog` パッチ。結果は `FolderName`。`DialogArm.OpenFolder` はファイル用 arm と独立                                                                                                                |
| Q97  | `ArmOpenFolder` / `ArmOpenFolderCancel`、一回限り、`waitForNewWindow:false`。Scenario/MCP 薄い追従                                                                                                                                   |
| Q98  | Phase 12 の次は **MessageBox シーム**。Avalonia / Inspector は後ろ                                                                                                                                                                   |
| Q99  | Phase 13: MessageBox **Runtime シーム**。                                                                                                                                                               |
| Q100 | 素の `MessageBox.Show`。Harmony で主要オーバーロードを差し替え。業務コードに Graft API なし                                                                                                                                          |
| Q101 | `ArmMessageBox(result)`（OK/Cancel/Yes/No/None）、一回限り、`waitForNewWindow:false`。Scenario/MCP。PR #286 で `MessageBoxCapture`（`text`/`caption`/`button`/`icon`）を返す `GetLastMessageBoxAsync()`（wire `getLastMessageBox`、MCP `graft_get_last_message_box`）を追加                                                                      |
| Q102 | Phase 13 の次は当初 Avalonia だったが、WPF 競合ギャップ埋めを優先（Q103）                                                                                                                                                            |
| Q103 | Avalonia を後ろへ。Phase 14 は **キー chord**。次は Screenshot → 右クリック/Menu → … → Avalonia                                                                                                                                      |
| Q104 | `PressAsync` / wire `pressKeys`。`sendKeys` はリテラルのまま。1 呼び出し = 1 chord、フォーカス付き                                                                                                                                   |
| Q105 | DSL: `Control`/`Alt`/`Shift` + `A`–`Z`/`0`–`9`/Enter/Tab/Escape/Backspace/Delete/Insert/Home/End/PageUp/PageDown/Space/Arrow*（ナビゲーションキーは PR #307 で追加）                                                                                                                                                                     |
| Q106 | Sample E2E: TextBox SetValue → Control+A → Delete → Expect 空。                                                                                                                                         |
| Q107 | Phase 15 は **公開 Screenshot**。Fluent 戻りは meta+bytes の `Screenshot` + `SaveAsync`                                                                                                                                              |
| Q108 | 対象は現在ターゲット窓のみ。Scenario は path 必須。MCP は path 任意（省略時 temp）                                                                                                                                                   |
| Q109 | E2E: Fluent PNG シグネチャ+size / Scenario path 書き。画像 diff・要素クリップは含めない。                                                                                                                      |
| Q110 | Phase 16: `RightClickAsync` + 開いた ContextMenu をツリーに載せ MenuItem は既存 `invoke`                                                                                                                                             |
| Q111 | 実装は SendInput 右クリック + flush。待ちは呼び出し側。Menu バー/サブメニューは含めない。                                                                                                                      |
| Q112 | Phase 17 は **TabControl** のみ。既存 `SelectAsync(index)` 拡張。ExpectSelected + StatusText。                                                                                                                 |
| Q113 | Scenario は既存 `select`。MCP 変更なし。Slider / 複数選択 / ヘッダー指定は含めない                                                                                                                                                   |
| Q114 | Phase 18 は **Slider のみ**。既存 `SetValueAsync` / `setValue`。InvariantCulture double → `Slider.Value`。                                                                                                     |
| Q115 | 検証は StatusText 副作用のみ（tree `value` なし）。Scenario 既存 `setValue`。MCP 変更なし。複数選択は含めない                                                                                                                        |
| Q116 | Phase 19: ListBox のみ。新 `SelectManyAsync` / wire `selectMany`（置換、空 indexes=クリア）。                                                                                                                  |
| Q117 | Sample は別 `SampleMultiList`（Extended）。Single はエラー。ExpectSelected + StatusText。Scenario/MCP 薄い追従                                                                                                                       |
| Q118 | Phase 20: Menu バー。既存 `invoke` のみ。トップ+1段サブ。開いたサブをツリーに。                                                                                                                                |
| Q119 | Sample File→Ping。Scenario 既存 `invoke`。MCP 変更なし。任意深さ／パス DSL／新 wire は含めない                                                                                                                                       |
| Q120 | Phase 21: 列キーは Header（Ordinal）。wire `column` xor `columnKey`。CheckBox は `"True"`/`"False"`。                                                                                                          |
| Q121 | SampleGrid に Active CheckBox 列。Scenario/MCP 薄い追従。複数行選択・Template 列は含めない                                                                                                                                           |
| Q122 | Phase 22: DataGrid 複数行選択（`selectMany` 拡張）— grill 開始                                                                                                                                                                       |
| Q123 | Phase 22: 既存 `selectMany` を DataGrid 行に拡張。置換・空クリア・Single エラー。FullRow のみ。                                                                                                                |
| Q124 | Sample は別 `SampleMultiGrid`（Extended）。ExpectSelected + StatusText + 空クリア Fluent。Scenario 薄い追従。MCP 新ツールなし                                                                                                        |
| Q125 | Avalonia 前に競合シナリオ対照を正本化。FlaUI 系操作・検証面。Must 完了まで Avalonia 禁止。`docs/competitive-gap.md`                                                                                         |
| Q126 | Phase 23 は文書のみ。Must は表レビュー後確定。画面遷移・進捗（出現/消失）は Must候補。仮 Phase 24+ で分割実装                                                                                                                        |
| Q127 | Must 確定: 提示 ID 群 + X04。K05/V06/W12/A08/P02 は任意。Inspector 任意。`docs/competitive-gap.md` 更新                                                                                                                              |
| Q128 | Phase 24: Expect* 系拡張 + WaitFor/Gone + WaitForWindowClosed + TreeNode.value。                                                                                                                               |
| Q129 | Sample: 進捗 Window → 同一窓内次パネル。Frame なし。Scenario/MCP 薄い追従。W11 専用 API なし                                                                                                                                         |
| Q130 | Phase 25: DoubleClick/Hover/Drag(要素→要素)/ClickAt(DIP)/Wheel。SendInput。                                                                                                                                    |
| Q131 | Hover は移動+短 dwell。ToolTip 待ちは Phase 29b。Sample は Mouse セクション 1 つ。Scenario/MCP 薄い追従                                                                                                                              |
| Q132 | Phase 26: `SelectMenuAsync` パス DSL（AutomationId/`/`）。wire `selectMenu`。ContextMenu は RightClick 後。U04=`element.notActionable`。                                                                       |
| Q133 | Phase 27: GetByName/ControlType・Child/Sibling/Nth・SelectAsync(key)・SelectTreeAsync。                                                                                                                        |
| Q134 | Phase 28: Template/SelectCell/SelectRow/ClickColumnHeader/AddRow/DeleteSelectedRows。G09=ソート UI のみ。                                                                                                      |
| Q135 | Phase 29a: Password Set / RichText 平文 / Radio·Toggle checked / ExpectFocused / F+NumPad（Win 除外）。29b=L04/L06/C01/C03–C06。                                                                               |
| Q136 | Phase 29b: DatePicker yyyy-MM-dd / ComboBox Expand / ListView GridView Read / ExpectToolTip / ToolBar·StatusBar Sample / Popup 開時合流 / Hyperlink Click。                                                    |
| Q137 | Phase 31: 全解の正本は `-m:1`。named mutex 試作は前景不足で見送り。                                                                                                                                            |
| Q138 | ロードマップ: H02 → 操作タイムライン(D06) → Avalonia。X04 は `-m:1` で Done。単一 FW 完成度優先                                                                                                                                      |
| Q139 | H02: Frame のみ・専用 DSL なし・Sample + WaitFor/Expect。NavigationWindow は本 Must 外。                                                                                                                       |
| Q140 | D06: Core オプション・Always/OnFailure・Dispose+Save・操作後1枚・PNG+HTML（速度・字幕）・画像系 NuGet/FFmpeg なし。Must。                                                                                      |
| Q141 | Avalonia 前に SampleTodoApp を利用ガイド正本化。MVVM+DI+テーマ+実 JSON。R3/ObservableCollections。                                                                                                             |
| Q142 | `LaunchOptions.Environment` 汎用（任意）。SampleTodo 保存先は UI/OpenFolder（`settings.json`）。E2E は ArmOpenFolder。ストーリー 1 本。R3（CommunityToolkit.Mvvm 不使用）。デモシードなし                                                |
| Q143 | P02 を Must 昇格（Phase 35）。Avalonia 再禁止。`element.ScreenshotAsync`。窓 RTB 交差クリップ + Popup ルート RTB。開時 ToolTip 子ノード。開時 overlay は要素・窓 SS に合成。wire 任意 automationId/runtimeId。 |
| Q144 | 要素操作のワイヤ宛先は、既存 params 上の公開セレクタ（`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`。ドラッグは `toName`, `toControlType`, `toNearAutomationId`, `toNth` も）。Core は待ち・その呼び出しの heal・失敗レポートのために getTree を見て、heal 後のセレクタを送る。エージェントは heal せず、getTree 順・同一重みでライブの木を1回解決する。`child`/`sibling` は送らない。スクリーンショットも同じフィールド。`runtimeId` は走査の通し番号のままで、ワイヤ宛先にしない。`ProtocolVersion.Current` は 1。採点は Protocol へ移し、`Selector` は Core に残す。Q143 のスクリーンショット宛先（automationId/runtimeId）に代わる。コードは #172。 |
| Q145 | Scenario JSON と MCP は、公開セレクタを入れ子の `target` に置く（`automationId`, `name`, `controlType`, `nearAutomationId`, `nth`）。トップレベルの `automationId` は短い形。同じ側はどちらか一方。対象必須のステップはどちらか一方。ドラッグの相手は `toAutomationId` か `to` で、左右は独立。`expectName.name` は期待する表示名のまま。screenshot は両方なければ窓全体。`waitForWindow` / `waitForWindowClosed` は窓の `automationId` のままで `target` は足さない。`child`/`sibling` は置かない。文書 `v` は 1。コードは #140。 |
| Q146 | ドキュメント用スクリーンショットは `screenshot` 上の原子的なピクセル空間契約を使う（`ProtocolVersion.Current` は `1` のまま）。エージェントが `RenderTargetBitmap.Render` と同じ UI ディスパッチャフレーム内で任意の `targets` を計測し、`dpiX`、`dpiY`、`pixelWidth`、`pixelHeight`、出力 PNG ピクセル座標の `bounds` を返す。対象アプリ内に注釈は描かない。設計 Issue #209、実装 #210。 |
| Q147 | スクリーンショットのオプションに任意の `paddingPx`（要素クリップ専用。描画ビットマップ境界へクランプし、返却 `bounds` を切り抜き原点分ずらす）と `background`（`"transparent"` / `"theme"` / `"white"`）を追加する。ダークテーマや角丸の白縁を避けるため、ドキュメント・合成用途では `"transparent"` を推奨既定とする。前提の Composite 修正は #192、実装は #210。 |
| Q148 | ドキュメント注釈を `Graft.Docs`（ネイティブ依存なし、クロスプラットフォーム: `Graft.Core.GraftSession` / `Graft.Core.Screenshot` 向け Fluent ビルダー、SVG オーバーレイ生成、サイドカー `.graft.json`、`AnnotationTheme`、自動配置）と任意の `Graft.Docs.Skia`（`Graft.Docs` + `SkiaSharp` 依存: CJK/Unicode フォントフォールバックとピクセル単位の `Solid`/`Blur`/`Pixelate` 墨消しを備えた PNG 焼き込み用 `IAnnotationRenderer`）に分離する。`Graft.Core` と `Graft.Docs` は `SkiaSharp` を参照しない。Issue #211、#212。 |
| Q149 | サイドカー `.graft.json` は整数バージョン `v: 1` とし、Sphinx、MkDocs、Docusaurus や翻訳パイプラインがスクリーンショットを再取得せずに要素 bounds の参照や注釈ラベルのローカライズ再生成を行えるようにする。任意の追加フィールドは `v: 1` のまま、破壊的リネームや座標系変更は `v` を `2` に上げる。設計 Issue #209。 |
| Q150 | Scenario JSON の `screenshot`（`v` は `1` のまま）と MCP の `graft_screenshot` に任意の `paddingPx`、`background`、`format`（`"png"` / `"svg"` / `"bakedPng"`）、`sidecarPath`、`annotations[]` を追加する。既存ステップの後方互換は保つ。`graft_screenshot` は `path` と `sidecarPath` の双方を `McpPathPolicy` で検証する。`bakedPng` は登録済みの `IAnnotationRenderer` を呼び、`Graft.Core` と `Graft.McpServer` に `SkiaSharp` への無条件依存を入れない。Issue #213。 |
| Q151 | ウィンドウ位置・サイズ・状態操作の追加ワイヤメソッド `resizeWindow`、`moveWindow`、`setWindowState`（`ProtocolVersion.Current` は `1` のまま）は任意の `windowId`（省略時は現在の対象ウィンドウ）を受け取る。DIP 指定のリサイズと移動は、`Normal` 以外のウィンドウを `WindowState.Normal` に復元してから `UpdateLayout` と `ContextIdle` フラッシュを行う。不正な寸法（`<= 0` または非有限）や未知の状態は `action.failed` で失敗させる。`GraftSession`、Scenario JSON（`v` は `1` のまま）、MCP（`graft_resize_window`、`graft_move_window`、`graft_set_window_state`）に公開する。Issue #256。 |
| Q152 | アプリ側のランタイム診断として、WPF の `PresentationTraceSources.DataBindingSource` エラー、`DispatcherUnhandledException`、`AppDomain.UnhandledException` を例外を握りつぶさずに境界付きリングバッファ（既定 256 件）へ受動収集する。追加ワイヤメソッド `getDiagnostics` / `clearDiagnostics`（`ProtocolVersion.Current` は `1` のまま）で `AppDiagnosticEntry` を取得・消去できる。`GraftSession` は `GetDiagnosticsAsync`、`ClearDiagnosticsAsync`、`ExpectNoBindingErrorsAsync`、`ExpectNoUnhandledExceptionsAsync`、`IncludeAppDiagnostics`（既定 `true`、`FailureReport.appDiagnostics` 添付）を提供する。Scenario JSON（`expectNoBindingErrors`）と MCP（`graft_get_diagnostics`）に公開する。Issue #254。 |
| Q153 | 構造化された論理ステップ（`GraftSession.BeginStep` / `GraftSession.StepAsync`、ネスト対応）により、`OperationTimeline` のフレームを `timeline.json`（`steps[]`: `id`、`name`、`parentId`、`status`、`durationMs`、`startFrameIndex`、`endFrameIndex`）にグループ化し、単一ファイル HTML ビューアで折りたたみ可能な `<details>` グループとジャンプ操作を描画する。ステップ内の失敗は `FailureReport.stepPath`（外側から内側）に記録される。Scenario JSON（`v` は `1` のまま）には再帰的な `group` アクション（`name` + `steps[]`）を追加する。Issue #259。 |
| Q154 | 決定論的クロックシーム `GraftClock`（`Graft.Instrumentation` の `TimeProvider` 派生）は、非 `GRAFT_TEST` ビルドでは `TimeProvider.System` を返すゼロオーバーヘッドの `GraftClock.Current` に切り替わる。`GRAFT_TEST` では追加ワイヤメソッド `setFixedTime`（ISO-8601 UTC）、`advanceTime`（`deltaMs >= 0`、期限到来した `ITimer` コールバックを順序通りに発火）、`resetClock`（`ProtocolVersion.Current` は `1` のまま）を提供し、負の差分・不正日時・未登録クロックは `action.failed` で拒否する。`GraftSession`、Scenario JSON（`setFixedTime`、`advanceTime`）、MCP（`graft_set_fixed_time`、`graft_advance_time`）に公開する。Issue #260。 |
| Q155 | クリップボード貼り付け（`#116` / V06）は `SendInput` を使わず、WPF の UI スレッド上でインプロセス実行する（`IElementPaster` / `WpfElementPaster`）。`ApplicationCommands.Paste`（必要に応じて `TextBoxBase.Paste()` / `PasswordBox.Paste()` へフォールバック）を使い、既定で元のクリップボード `IDataObject` を復元する（`PasteOptions.RestoreClipboard = true`）。追加ワイヤメソッド `paste`（`ElementTargetParams` を継承する `PasteParams`）でも `ProtocolVersion.Current` は `1` のまま。`ElementQuery.PasteAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default)`、`AgentConnection.PasteAsync`、Scenario JSON（`paste`）、MCP（`graft_paste`）に公開し、任意の `redact` と `PasswordBox` 対象の必須マスクを適用する。12節を参照。 |
| Q156 | 一時通知の待機（`#117` / W12）は既存の `getTree` ポーリング上に構築する Core 側の合成ヘルパー `ElementQuery.WaitForTransientAsync(TransientWaitOptions? options = null, CancellationToken cancellationToken = default)` とし、新しいワイヤメソッドは増やさない。出現を待って一致した `TreeNode` を捕捉し、既定で消失まで待つ。Scenario JSON（`waitForTransient`）、MCP（`graft_wait_for_transient`）、`docs/graft-core.md` のレシピ、サンプルテストを提供する。12節を参照。 |
| Q157 | スクリーンショット検証とピクセル差分（`#119` / P03）は、`Graft.Core` に `SkiaSharp` を入れず、展開爆弾・寸法上限付きの `System.IO.Compression.ZLibStream` ベース最小限マネージド PNG コーデックで実装する。`GraftSession` と `ElementQuery` の `ExpectScreenshotAsync` は厳格な既定値（`ChannelTolerance = 0`、`MaxDiffPixelRatio = 0.0`）を取り、許容誤差・上限ピクセル数・`MaskRegions`（`ScreenshotMaskRegion`）・ベースライン更新（`UpdateBaseline` / 大文字小文字非区別の `GRAFT_UPDATE_SNAPSHOTS`）に対応する。不一致時は `<baselineFileNameWithoutExt>.actual.png` と `<baselineFileNameWithoutExt>.diff.png` を出力し、`GraftException`（`GraftErrorCodes.ExpectFailed`、`"expect.failed"`）を投げる。Scenario JSON（`expectScreenshot`、`McpPathPolicy.CanonicalizeScenario` で正規化）と MCP（`graft_expect_screenshot`、`McpPathPolicy` で検証）に公開する。12節を参照。 |
| Q158 | WebView2 の CDP 対応（`#93`）は、`Graft.Instrumentation.Wpf` に新規 NuGet 依存を増やさず（TCP の `--remote-debugging-port` リスナーも開かず）リフレクションで `Microsoft.Web.WebView2.Wpf.WebView2` を検出し、内部の `IWebView2CdpBridge` 経由で呼び出す（一般的な `HwndHost` は引き続き対象外）。`AgentPipeServer`（`AgentPipeDispatch.cs` / `HandleConnectionAsync`）は `IUiTreeProvider`、`IElementInvoker`、`IElementValueSetter` の既定実装付き非同期メソッドを待機し、UI ディスパッチャを詰まらせない。合流した DOM の `TreeNode` はエージェント内ローカルな合成 `int` `RuntimeId` テーブルを用い（`TreeNode.RuntimeId` の `int` 型、Q144 の公開セレクタ送信、`ProtocolVersion.Current == 1` を維持）、`<input type="password">` の値を省略し、CSS 座標をウィンドウ相対 DIP へ変換し、`Runtime.callFunctionOn` の JSON 引数経由で安全に `invoke` / `setValue` を実行し、`CoreWebView2` が null や CDP エラーのときは安全に縮退する。12節を参照。 |
| Q159 | `Graft.Docs` に公開の `DocsScenarioAnnotationWriter` を設け（`Graft.Docs` と `Graft.Core` の `SkiaSharp` 依存ゼロを維持）、`Graft.McpServer` 側（`McpScenarioAnnotationWriter`、`McpScreenshotAnnotationHelper`）の重複を排して共有する。`SessionScreenshotAnnotator` には `Selector` 版オーバーロード（`Highlight`、`Callout`、`NumberedStep`、`Arrow`、`Redact`）と `WithPaddingPx(int? paddingPx)` を追加し、`ScenarioRunner.BuildScreenshotCaptureOptions` と同じセレクタキー重複排除を使う。Issue #378。13節を参照。 |
| Q160 | `ScenarioDocument`、`ScenarioOperation`（`GroupOperation` と全リーフ操作が継承する init 専用プロパティ）、`docs/scenario.schema.json`（`v` は `1` のまま）に任意の `description` メタデータを追加する。`GraftSession.BeginStep(string name, string? description)` / `StepAsync(string name, string? description, Func<Task> action)` を追加し、`StepTracker` に `Description` を保持し、`OperationTimeline`（`timeline.json` および `textContent` で安全に描画する HTML ビューア）と `FailureReport.StepDescription`（`stepDescription`、null 時は省略）へ反映する。`stepPath` は名前配列のまま変えない。Issue #379。13節を参照。 |
| Q161 | バージョン付き（`v: 1`）の構造化シナリオ結果型（`ScenarioRunResult`、`ScenarioStepResult`、`ScenarioStepArtifacts`、`ScenarioRunError`、`ScenarioRunResultJson`）を追加する。`GroupOperation` は入れ子の `steps[]` を持つ自身の `ScenarioStepResult` を出力し、`totalSteps`・`passedSteps`・`failedSteps` はリーフ操作だけを数える。`ScenarioRunner.RunAsync` は引き続き `Task` を返し、新設の `ScenarioRunner.RunWithResultAsync(...)` は `GraftException` を結果へ捕捉する（`OperationCanceledException` と `ArgumentNullException` は再送出）。`ScenarioRunResult.ThrowIfFailed()` も提供する。`ScenarioRunOptions.ResultOutputPath` は両エントリポイントの `finally` で JSON を書き出す（`RunAsync` は元の失敗を覆い隠さず、`RunWithResultAsync` は書込失敗時に `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げる）。MCP の `graft_run_scenario` は任意の `resultPath`（`McpPathPolicy.EnsureAllowed` で検証）を受け取り、`name` と `operations` を保ったまま構造化ペイロードを返す。未マスクの機密値や環境変数の値は一切出力しない。Issue #380。13節を参照。 |
| Q162 | 任意の固定キャプチャ `dpi`（`double?`、有限値、`[24.0, 960.0]`）を `ScreenshotParams`（`ProtocolVersion.Current` は `1` のまま）、`ScreenshotOptions`（`#if GRAFT_TEST`）、`ScreenshotCaptureOptions`、`ScreenshotExpectOptions`（`CaptureOptions` 経由）、`SessionScreenshotAnnotator.WithDpi`、`ScreenshotOperation`、`ExpectScreenshotOperation`、`docs/scenario.schema.json`、MCP の `graft_screenshot` / `graft_expect_screenshot` に追加する。非有限値または範囲外の不正な値は層ごとに拒否する（ワイヤは `GraftErrorCodes.SelectorInvalid` / `"selector.invalid"`、`WpfScreenshotProvider` への直接呼び出しは `GraftErrorCodes.ActionFailed` / `"action.failed"`、Core / Docs は `ArgumentOutOfRangeException`、シナリオ / MCP は `action.failed`）。`WpfScreenshotProvider` は 1 回の UI ディスパッチャフレーム内で `RenderVisual`、要素クリップと `paddingPx`、`Composite`、`ApplyBackground`、原子的 `targets`→`bounds` 対応、`ScreenshotResult.DpiX`/`DpiY` のすべてに同じ実効 DPI を適用し、`MaxBitmapDimensionPx = 16_384` と `MaxBitmapBufferBytes = 256 MiB` を守る。`dpi` 省略時は `VisualTreeHelper.GetDpi` を維持する。Issue #381。13節を参照。 |
| Q163 | `Graft.Instrumentation.Wpf` に依存追加なしのリフレクションベース Harmony パッチ（新規 NuGet 依存なし、`WpfGraft` の `Gate` ロック外での `AppDomain.CurrentDomain.AssemblyLoad` 遅延購読、メソッド単位のべき等パッチ、オーバーロード間の二重消費防止）を追加し、`Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialog`（`IsFolderPicker`/`Multiselect` を含む `CommonOpenFileDialog` と `CommonSaveFileDialog`）および `System.Windows.Forms.FolderBrowserDialog` / `OpenFileDialog` / `SaveFileDialog`（`CommonDialog.RunDialog` 経由）を既存 `DialogArm` へ接続する。カスタムピッカー向けに公開の `DialogHookResult` と `WpfDialogHooks`（`GRAFT_TEST` ビルド限定、`WpfControlActions` と同様に全 7 公開メソッドを `GRAFT001` で保護、`Clear()` は `Register*` で登録したパッチを外してハンドラ表を消去、`WpfGraft.ResetForTests()` から自動呼び出し）を追加する。`ProtocolVersion.Current` は `1` のまま。Issue #382。13節を参照。 |
| Q164 | 任意の `environment`（`IReadOnlyDictionary<string, string>?`）を `LaunchOperation`、`ScenarioRunOptions`、`docs/scenario.schema.json`（`launch.environment`、`v` は `1` のまま）、`ScenarioJson`、`ScenarioRunner`（`LaunchOperation.Environment` を基準に、Windows 慣行の大文字小文字非区別で `ScenarioRunOptions.Environment` を上書きマージ）、MCP の `graft_launch` / `graft_run_scenario` に追加する。空または空白のみのキー、非文字列値、単一マップ内の大文字小文字非区別な重複キー、予約キー `GRAFT_ENABLE` / `GRAFT_PIPE_NAME` / `GRAFT_CONNECT_TOKEN` は拒否する。環境変数の値は `OperationLog`、`FailureReport`、`ScenarioRunResult`、MCP 応答へ一切出力しない。Issue #383。13節を参照。 |
| Q165 | `getTree` の既定上限を `25` / `2000` から `50` / `4000` へ引き上げる（`GetTreeOptions.DefaultMaxDepth`、`GetTreeOptions.DefaultMaxNodes`、`AgentConnection.DefaultTreeDepth`、`AgentConnection.DefaultTreeMaxNodes`。`GraftAtomicTools.MaxGetTreeDepth` と `GraftAtomicTools.MaxGetTreeMaxNodes` はこれらを参照）。加えて `JsonMessageCodec.Options`、`FailureReportJson.Options`、`ToolResults.JsonOptions` に `MaxDepth = 256` を設定し、`ToolResults.Error` の `JsonNode.Parse` にも `new JsonDocumentOptions { MaxDepth = 256 }` を渡す（または `JsonSerializer.SerializeToNode(report, FailureReportJson.Options)` を使う）ことで、`GetTreeOptions.MaxAllowedDepth = 100` のツリーを `JsonException` なしで往復できるようにする。`ProtocolVersion.Current` は `1` のまま。Issue #386。14節を参照。 |
| Q166 | ベストエフォートな `TryActivateWindow`（`window.Activate()`、ベストエフォートな `InputInjector.SetForegroundWindow`、`WpfDispatch.Idle`。OS のフォアグラウンドロック拒否時は投げない）を `WpfWindowHost.SwitchWindow`、`WpfElementInvoker.InvokeOnUiThread`、`WpfElementInvoker.BeginInvoke` に組み込む。`SendInput` 経路の `WpfInputInjection.ActivateWindow` は厳格なまま残す。`ProtocolVersion.Current == 1` のまま追加ワイヤメソッド `activateWindow`（`WindowIdParams`）と `getDialogArms`（`EmptyParams`、`PendingDialogArmsResult` を返却）、`IWindowCatalog` の既定実装付き `ActivateWindow`、Core の `ActivateWindowAsync` / `GetPendingDialogArmsAsync` / `ExpectDialogConsumedAsync`、Scenario の `activateWindow`、MCP の `graft_activate_window` / `graft_get_dialog_arms` を追加する。`getDialogArms` は `AgentPipeDispatch.cs` で静的な `DialogArm.*.HasPendingArm` と `MessageBoxArm.HasPendingArm` を直接読む（`AgentBackend` はインタフェースではなく `sealed class`）。Issue #387。14節を参照。 |
| Q167 | `GraftSession.DisposeAsync()` で正常終了を試みるため、追加ワイヤメソッド `shutdown`（`EmptyParams`、`ProtocolVersion.Current == 1`、`IWindowCatalog` の既定実装付き `RequestShutdown`）を追加し、非ブロッキングな `BeginInvoke` で開いている全 WPF `Window` の `Close()` を予約する。これにより `.exe` 起動と `dotnet run` `.csproj` 起動の双方で終了ハンドラが走る。`LaunchOptions.GracefulShutdown`（既定 `true`）と `LaunchOptions.ShutdownTimeout`（既定 `5s`、`TimeSpan.Zero` で即座に強制終了）を追加し、Scenario の `launch`（`gracefulShutdown`、`shutdownTimeoutSeconds`）と MCP の `graft_launch` に公開する。`shutdown` RPC が失敗または利用不可なら `_process.CloseMainWindow()` へフォールバックし、残りの `ShutdownTimeout` だけ終了を待ってから `TryKill(_process)` へフォールバックする。Issue #388。14節を参照。 |
| Q168 | `WpfVisualTreeWalker.ResolveName` を `ButtonBase`（および Q169 のヘッダー付きコントロール・項目コンテナ）向けに拡張する。優先順は `AutomationProperties.Name`、直接の文字列または `AccessText` の内容・ヘッダー、可視な子 `TextBlock`/`AccessText` テキスト（非表示ビジュアルと `PasswordBox` を除外）、アイコンのみの `ButtonBase` 限定の静的 `element.ToolTip` テキスト（文字列または `ToolTip.Content`。生の CLR 型名と `PasswordBox` は除外）、`element.Name` の順とする。`ProtocolVersion.Current` は `1` のまま。Issue #389。14節を参照。 |
| Q169 | 共通の可視テキスト抽出ヘルパーを `WpfElementChooser.ResolveItemDisplayName`、`WpfElementChooser.ResolveTabItemKey`、`WpfTreeSelector.FindTreeItem`、`WpfVisualTreeWalker.ResolveName`（項目コンテナのみ）で共有する。優先順は `AutomationProperties.Name`、直接の文字列または `AccessText` の内容・ヘッダー、`ItemsControl.DisplayMemberPath`、実現済みコンテナのビジュアルツリー内の可視 `TextBlock`/`AccessText`（循環防止、深さ・ノード上限、非表示除外、`PasswordBox` 除外付き）、`item as string` またはオーバーライド済みのみの `ToString()` とする。`WpfTreeSelector` は `AutomationId` 優先の一致を維持し、未一致時のみ表示テキストへフォールバックする（同点は `GraftErrorCodes.ElementAmbiguous`）。`ProtocolVersion.Current` は `1` のまま。Issue #390。14節を参照。 |
| Q170 | Scenario JSON のルートに任意の `waitOptions`（`{ actionTimeoutMs?, expectTimeoutMs?, pollIntervalMs? }`、正の 32 ビット整数。`ScenarioDocument.WaitOptions` は `ScenarioWaitOptions?`、`McpPathPolicy.CanonicalizeScenario` で保持）を追加し、`ScenarioRunOptions.WaitOptions` と `TimedScenarioOperation` によるステップ単位の `timeoutMs` を待機・検証・要素操作ステップへ導入する（`WaitForStableOperation.TimeoutMs`、`LaunchOperation.Timeout`、`WaitForTransientOperation.{AppearTimeoutMs, DisappearTimeoutMs}` は維持し、`launch`、`waitForTransient`、`group`、待機のない即時セッション操作には付けない）。優先順位はステップ `timeoutMs` > `ScenarioRunOptions.WaitOptions` > Scenario JSON ルート `waitOptions` > `WaitOptions` 既定値とする。Core に `ElementQuery.WithWaitOptions(WaitOptions)`、`ElementQuery.WithTimeout(TimeSpan)`、既存互換の `GraftSession.WaitForWindowAsync(TimeSpan timeout, ...)` / `WaitForWindowClosedAsync(TimeSpan timeout, ...)` を追加する。固定時間の `sleep` / `delay` ステップは追加しない。`ScenarioDocument.CurrentVersion` と `ProtocolVersion.Current` は `1` のまま。Issue #399。15節を参照。 |
| Q171 | Q145 を拡張し、`Selector` の `has`、`hasText`、`child`、`descendant`（`Has`/`HasText` から `[JsonIgnore]` を外し、`Selector.Child`、`Selector.Descendant`、`Selector.MaxNestingDepth = 8`、`ElementQuery.Descendant` を追加。同一オブジェクト上の `child` と `descendant` は排他）を Scenario JSON の `$defs.target` と MCP の `target`（およびドラッグ先 `to`）で受け付ける。ワイヤの `SelectorQuery` は平坦なまま維持し（Q144）、スクリーンショット注釈対象はワイヤ専用とする（`$defs.wireTarget` / `ScreenshotTargetRegistry.Validate`）。併せて仮想化 `DataGrid` のテキスト条件行指定として、`selectRow` に `DataGridRowMatchModes`（`"exact"` 既定、`"contains"`、序数一致）を、`getCellText`・`setCellValue`・`selectCell`・`expectCellText` に `row` と排他の `rowWhere`（`DataGridRowWhereParams`: `columnKey`、`value`、`match?`）を Protocol、`IDataGridOperator` / `IElementCellAccessor` の既定実装付きメソッド、共通の `WpfDataGridCells.ResolveRowByCondition`、`Graft.Core`（`DataGridRowCondition`）、Scenario JSON、MCP へ追加する（`ListView` の `rowWhere` は `action.failed`）。`ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` は `1` のまま。Issue #400。15節を参照。 |
| Q172 | `drag` と `dragHuman` を後方互換で拡張する（`ProtocolVersion.Current == 1`、`ScenarioDocument.CurrentVersion == 1`）。`MouseButtons.Middle = "middle"`（`clickHuman` にも揃える）、`DragPointOrigins`（`"center"` 既定、`"topLeft"`、`"ratio"`）、宛先省略による同一要素内ドラッグ（`to` / `toAutomationId` 省略）、`fromOffsetX`/`fromOffsetY`/`toOffsetX`/`toOffsetY`（`"ratio"` は `[0.0, 1.0]` で `1.0` を最後の内側ピクセルへクランプし、可視ビューポートを検査）、任意の修飾キー `modifiers`（`"Control"`/`"Ctrl"` を `"Control"` へ正規化、`"Shift"`、`"Alt"`、`KeyChordParser.NormalizeModifiers`）を追加する。`InputInjector.DragCore` と `DragHumanCore` は `finally` でマウスボタン解放と修飾キー逆順解放をベストエフォートで保証する。`IElementInvoker` の既定実装付きメソッド、`DragOptions` と曖昧さのない `ElementQuery` / `AgentConnection` オーバーロード、Scenario JSON、MCP（`graft_drag`、`graft_drag_human`、`graft_click_human`）へ公開する。Issue #401。15節を参照。 |
| Q173 | ドキュメント注釈を後方互換で拡張する（`ProtocolVersion.Current`、`ScenarioDocument.CurrentVersion`、`SidecarDocument.CurrentVersion` はすべて `1` のまま）。`AnnotationTheme` と `AnnotationSpec` に `HighlightBorderPlacement`（`Center` 既定、`Inside`、`Outside`）と有限非負の `BorderOffsetPx`（既定 `0.0`）を追加し、共通の `HighlightGeometry` で `SvgRenderer` と `SkiaAnnotationRenderer` の描画を一致させる。全注釈種別で統一ターゲット指定（`automationId`、`target`、複数要素の結合矩形 `targets`、`ScreenshotRect` による明示ピクセル矩形 `rect` の排他、および `arrow` の独立した `from*` / `to*`）を `Graft.Core`、`Graft.Docs`、`Graft.Docs.Skia`、Scenario JSON（`targets` 配列は `$defs.wireTarget` を参照）、サイドカー `.graft.json`、MCP `graft_screenshot` へ追加する。`ScenarioScreenshotTargetMap` と `IScenarioAnnotationWriter` の既定実装付きメソッドを追加し、既存ライターとの互換を保つ。Issue #406。16節を参照。 |
| Q174 | `Graft.Core.Imaging.PngCodec`（`MaxDimension = 16_384`、`MaxTotalPixels = 67_108_864` / 256 MiB RGBA バッファ）を再利用し、決定的な 4 段階（`キャプチャ -> 切り抜き -> 外側キャンバス余白 -> 配置と描画`）の純粋マネージド実装による切り抜きと外側余白を追加する。`Graft.Core` と `Graft.Docs` に `SkiaSharp` 依存を一切入れない。`CanvasPadding`（均等または四辺の非負整数）、`canvasBackground`（CSS 色、既定 `"transparent"`、Porter-Duff `source-over` 合成、未指定時の無変換高速経路）、`ScreenshotCropSpec`（明示ピクセル矩形 `{ x, y, width, height }`、要素結合 `{ targets, paddingPx? }`、注釈自動切り抜き `{ mode: "annotations", paddingPx? }`）を追加する。`Bounds`・明示注釈 `Rect`・障害物矩形を `(-cropX + padLeft, -cropY + padTop)` だけ平行移動し、`png`、`svg`、`bakedPng`、サイドカー `.graft.json`（`v: 1` 追加の `image.crop` / `image.canvasPadding` / `image.canvasBackground`）、MCP `graft_screenshot` 応答の座標空間を統一する。Issue #407。16節を参照。 |
| Q175 | 枝番などの文字列バッジラベル（`step` と `label` の排他。収まる 1〜2 文字は円形、3 文字以上または幅広 CJK 文字列は丸角ピルへ自動拡張）、4 種の `CalloutStyle`（`Leader` 既定、本体と尻尾を連続 1 パスで描く `Speech`、短い三角ポインタ付き小型ボックスの `Tag`、引き出し線も尻尾もない `Plain`）、およびテーマ・注釈個別の `AnnotationStyle` 上書き（`BorderColor`、`StrokeWidth`、`FillColor`、`TextColor`、`FontSize`、`FontWeight`、`Padding`、`CornerRadius`）を追加する。CSS 色解析とフォントウェイト処理（Skia の CJK フォールバックウェイトを含む）を `SvgRenderer` と `SkiaAnnotationRenderer` で統一し、`Graft.Docs`、Scenario JSON（`v: 1`）、サイドカー `.graft.json`（`v: 1`）、MCP `graft_screenshot` に公開する。Issue #408。16節を参照。 |
| Q176 | 自動リーフ UI 障害物取得を伴う厳格な非重畳自動配置を吹き出しとバッジに追加する。`ScreenshotParams` / `ScreenshotOptions` に任意の `includeObstacles`（`bool?`、既定 `false`）、`ScreenshotResult` に任意の `obstacles`（`IReadOnlyList<ScreenshotElementBounds>?`）を追加し（`ProtocolVersion.Current` は `1` のまま）、`WpfScreenshotProvider` で描画と同一フレーム内に可視リーフ UI 要素を収集する（レイアウトコンテナと面積 50% 以上の背景図形を除外、重複排除、上限 `512`、`dpi` 上書きおよび `Composite` と整合）。`AnnotationLayoutMode`（`Strict` 既定、`BestEffort`）、`AnnotationLayoutException`（`DocsScenarioAnnotationWriter` で `GraftErrorCodes.ActionFailed` へ変換）、明示 `Avoid` 障害物、およびリーフ障害物・ターゲット・ハイライト外枠・墨消し・矢印軸の線分帯・配置済みバッジと吹き出しを回避する共通 `CalloutLayoutEngine.ComputeLayout(AnnotatedScreenshot)` を追加し、既存の 7 引数 `PlaceCallout` オーバーロードを維持する。Issue #409。16節を参照。 |

## 11. ドキュメント用スクリーンショットと注釈アーキテクチャ

### 現状のベースラインと動機

`screenshot` ワイヤメソッドは `ScreenshotResult`（`format`、`width`、`height`、`byteLength`、および任意の `pixelWidth`、`pixelHeight`、`dpiX`、`dpiY`、`bounds`）に続けて生の PNG フレームを1本返す。
`WpfScreenshotProvider.CaptureOnUiThread` は UI ディスパッチャ上で `RenderTargetBitmap` を描画し、要素クリップでは `CroppedBitmap` で切り抜き、開いているオーバーレイ（`ToolTip`、`ContextMenu`、`Popup`）を `Composite` で合成する。

ドキュメント用キャプチャの前提となる次の2点は `main` に出荷済みである。

- `Composite` は `VisualTreeHelper.GetDpi(window)` を使い、DIP スケールした `DrawImage` 配置、透明な `Pbgra32` キャンバス（白背景塗り潰しなし）、`PopupRoot` ホスト判定を備える（PR [#282](https://github.com/YUKIKEDA/Graft/pull/282)、[#192](https://github.com/YUKIKEDA/Graft/issues/192)）。
- `ScreenshotResult` と `Graft.Core.Screenshot` は `pixelWidth`、`pixelHeight`、`dpiX`、`dpiY`、任意の `bounds` を保持し、要求は任意の `targets`、`paddingPx`、`background` を受け取る（PR [#313](https://github.com/YUKIKEDA/Graft/pull/313)、[#210](https://github.com/YUKIKEDA/Graft/issues/210)）。

Graft は対象アプリ内の WPF ビジュアルツリー、`UpdateLayout` によるレイアウト確定、スコア付きセレクタ解決をすでに保持している。
別の `getTree` 呼び出しで bounds を読むと、DPI スケール、ウィンドウ枠オフセット、ディスパッチャフレーム間のレイアウト変化で座標がずれる恐れがある。
同じキャプチャ処理内で要素 bounds を計測すれば、このずれを防げる。

### 原子的なピクセル空間座標契約

追加する要求・応答フィールドはすべて任意である。
既存の呼び出し側はそのまま動作し、`ProtocolVersion.Current` は `1` のままとする。

**ワイヤ要求（`screenshot` params）**

- 既存の任意セレクタフィールド（`automationId`、`name`、`controlType`、`nearAutomationId`、`nth`）は引き続き要素クリップの指定に使う。未指定時は対象ウィンドウと開いているオーバーレイを撮る。
- `targets`（任意配列）: `RenderTargetBitmap.Render` と同じ UI ディスパッチャパス内で計測するセレクタ群。各要素は任意の呼び出し側 `id` と同じ公開セレクタフィールドを持つ。`child`、`sibling`、`runtimeId` は送らない。
- `paddingPx`（任意の 0 以上整数）: 要素クリップを描画ビットマップのピクセル単位で外側へ広げる。切り抜き矩形は `[0, bitmapPixelWidth]` と `[0, bitmapPixelHeight]` の範囲にクランプする。ウィンドウ全体キャプチャは既にウィンドウ境界で終わるため `paddingPx` を無視する。
- `background`（任意文字列）: `"transparent"`、`"theme"`、`"white"` のいずれか。
  - `"transparent"` は背景のアルファ値を透明のまま保ち、角丸やドロップシャドウを明暗どちらのページにも自然に載せる。
  - `"theme"` は対象ウィンドウの解決済み `Background` ブラシがあれば塗り、なければ透明のままにする。
  - `"white"` は印刷や既存用途向けに白で塗り潰す。
  - ドキュメント・合成用途では `"transparent"` を推奨既定とする。

**ワイヤ応答（`ScreenshotResult`）**

既存フィールドの `format`（`"png"`）、`width`、`height`、`byteLength` は維持する。
原子契約として次の任意フィールドを追加する。

- `pixelWidth` と `pixelHeight`: エンコード済み PNG の正確な整数ピクセル寸法。DIP とピクセルの曖昧さをなくす。
- `dpiX` と `dpiY`: `VisualTreeHelper.GetDpi` から得た実際の水平・垂直 DPI。`Composite` は `96` を固定値にせず、この DPI を保持する。
- `bounds`（任意配列）: `targets`（および要素クリップ時はクリップ対象自身）の解決済み矩形。各要素は `{ id?, automationId?, x, y, width, height }` を持ち、単位は正確な PNG ピクセル座標である。

**整列と境界のルール**

1. `UpdateLayout`、`RenderTargetBitmap.Render`、`TransformToVisual`、DPI スケーリング（`dip * dpiScale`）、切り抜き原点減算、`paddingPx` クランプを同じ UI ディスパッチャフレーム内で同期実行する。
2. 複数レイヤー（ウィンドウと開いている `Popup`、`ToolTip`、`ContextMenu`）を合成する場合は、全レイヤーを単一の共通 DPI 座標空間へ変換してから外接矩形を求め、`RenderTargetBitmap(destW, destH, dpiX, dpiY, PixelFormats.Pbgra32)` を作る。
3. 返却する各矩形は最終切り抜き原点 `(-cropX, -cropY)` だけずらし、`[0, pixelWidth]` と `[0, pixelHeight]` にクランプする。原点 `(0, 0)` は常に出力 PNG の左上ピクセルである。
4. 明示的に指定された計測対象セレクタが解決できない場合は `element.notFound` または `element.ambiguous` を返す。解決できても切り抜き後の PNG と交差しない場合は `bounds` から省く。
5. 許容誤差は、単一レイヤー・`Composite` とも 100%、125%、150%、200% の各 DPI スケールで `<= 1 px` を目標とする。
6. エージェントは対象アプリ内にドキュメント注釈を描かない。`Graft.Core` も画像エンコードやネイティブ描画への依存を持たない。`Graft.Core.Screenshot` に `DpiX`、`DpiY`、`PixelWidth`、`PixelHeight`、`Bounds` を追加し、既存の 4 引数コンストラクタ互換を保つ。

### パッケージ分離

| パッケージ                  | ネイティブ依存          | 責務                                                                                                                  |
| --------------------------- | ----------------------- | --------------------------------------------------------------------------------------------------------------------- |
| `Graft.Instrumentation.Wpf` | WPF のみ（Windows）     | PNG バイト列の取得、DPI 保持、`paddingPx` / `background` 適用、同一 UI ディスパッチャフレームでの `bounds` 計測を行う。 |
| `Graft.Core`                | なし                    | スクリーンショットオプションを送り、`Graft.Core.Screenshot` にメタデータ（`PixelWidth`、`PixelHeight`、`DpiX`、`DpiY`、`Bounds`）を保持する。 |
| `Graft.Docs`（計画）        | なし（クロスプラットフォーム） | Fluent 注釈ビルダー、自動配置ヒューリスティック、`AnnotationTheme`、単体 SVG オーバーレイ生成、サイドカー `.graft.json` を提供する。 |
| `Graft.Docs.Skia`（計画）   | `SkiaSharp`（任意）     | `IAnnotationRenderer` を実装し、注釈、CJK/Unicode テキスト、ピクセル単位の墨消しを単体 PNG に焼き込む。                |

**`Graft.Docs`（ネイティブ依存なし）**

- `Graft.Core` を参照し、ネイティブバイナリなしで Windows と Linux の両方で動作する。
- `Graft.Core.GraftSession` と `Graft.Core.Screenshot` に Fluent 拡張メソッドを公開する（補足: `Graft.Instrumentation.Screenshot.ScreenshotCapture` は `#if GRAFT_TEST` 下のエージェント内部型のため、公開ビルダーは Core 側の型に生やす）。
- 5 種類の注釈要素（`highlight`、`callout`、`badge`（連番ステップ）、`arrow`、`redact`）に対応する。
- 吹き出しラベルが強調対象に重なったり画像端からはみ出たりしないよう、自動配置ヒューリスティックを備える。
- `AnnotationTheme` トークン（アクセントカラー、線幅、フォントファミリー、バッジ半径、スポットライト暗転色）でブランドドキュメントに合わせられる。
- マネージドコードのみで次の2つを出力する。
  - PNG をリンクまたは埋め込み、ベクタの強調・バッジ・矢印・吹き出し・不透明な墨消し矩形を重ねた単体 SVG（1.1 または 2.0）。
  - バージョン付きサイドカー `.graft.json`（後述）。

**`Graft.Docs.Skia`（任意の焼き込み PNG レンダラー）**

- `Graft.Docs` と `SkiaSharp` を参照する。`Graft.Core` と `Graft.Docs` は `SkiaSharp` を一切参照しない。
- `SkiaSharp.NativeAssets.Win32` と `SkiaSharp.NativeAssets.Linux` の参照は `Graft.Docs.Skia` 内に閉じ込め、Windows と Linux の CI で動作させる。
- SVG オーバーレイを弾く・除去する配信先（GitHub README、Word、PDF、Confluence、Zendesk）向けに、単体で完結する PNG を出力する。
- 角丸の強調枠、周囲を暗くするスポットライトマスク、連番バッジ、矢印、CJK/Unicode フォントフォールバック付き吹き出しを描画する。
- ピクセル単位の墨消しモード（`Solid`、`Blur`、`Pixelate`）を実装する。各モードは墨消し矩形内の元 PNG ピクセルを上書きするため、出力画像から機密情報を復元できない。

**墨消しのセキュリティ境界**

SVG オーバーレイの `redact` 矩形は、SVG レイヤー上で見た目を覆うだけである。
元の PNG を外部リンクするか未加工のまま埋め込むと、元ピクセルは復元できてしまう。
復元されてはならない機密情報や個人情報を含むスクリーンショットには、`Graft.Docs.Skia` の焼き込み PNG 出力を使う。

### サイドカー JSON スキーマ（v: 1）

Graft は必要に応じてスクリーンショットの隣にサイドカーファイル（`<image>.graft.json` または明示指定の `sidecarPath`）を書き出す。
トップレベルの整数フィールド `v` は `1` であり、ワイヤプロトコルや `docs/scenario.schema.json` の整数バージョニング方針に揃える。

ドキュメントツールチェーン（Sphinx、MkDocs、Docusaurus）や翻訳スクリプトは、対象アプリを再起動して PNG を撮り直さなくても、このファイルから要素 bounds と注釈定義を読み込み、ローカライズ済みラベルを再生成できる。

```json
{
  "v": 1,
  "image": {
    "path": "settings-dialog.png",
    "format": "png",
    "pixelWidth": 1200,
    "pixelHeight": 800,
    "dpiX": 144,
    "dpiY": 144,
    "background": "transparent"
  },
  "bounds": [
    { "id": "save", "automationId": "SaveButton", "x": 960, "y": 710, "width": 180, "height": 54 },
    { "id": "token", "automationId": "ApiTokenBox", "x": 320, "y": 240, "width": 640, "height": 48 }
  ],
  "theme": {
    "accentColor": "#2563EB",
    "strokeWidth": 3,
    "fontFamily": "Segoe UI",
    "badgeRadius": 14
  },
  "annotations": [
    { "type": "redact", "targetId": "token", "mode": "Pixelate" },
    { "type": "highlight", "targetId": "save" },
    { "type": "badge", "targetId": "save", "step": 1 },
    { "type": "callout", "targetId": "save", "label": "Save changes", "placement": "top" }
  ]
}
```

バージョニングルールは次のとおり。

- 任意の追加フィールドは `v: 1` に留める。
- 破壊的なフィールドリネーム、削除、座標系変更では `v` を `2` に上げる。
- `bounds` の座標はすべて出力 PNG の左上 `(0, 0)` を原点とする整数ピクセル値である。

### Scenario JSON と MCP の連携

**Scenario JSON（`docs/scenario.schema.json`）**

シナリオ文書のバージョン `v` は `1` のままとする。
既存ステップ（`action`、`path`、任意の `automationId` XOR `target`）を変えずに、`screenshot` ステップへ次の任意フィールドを追加する。

- `paddingPx`: 要素クリップ用の 0 以上整数。
- `background`: `"transparent"`、`"theme"`、`"white"` のいずれか。
- `format`: `"png"`（既定）、`"svg"`、`"bakedPng"` のいずれか。
- `sidecarPath`: `v: 1` サイドカー JSON の出力先パス（任意）。
- `annotations`: 注釈エントリ（`highlight`、`callout`、`badge`、`arrow`、`redact`）の任意配列。各エントリは Q145 に揃えて `automationId` XOR `target` で対象を選ぶ。`arrow` は始点と終点の両セレクタを指定する。

`docs/scenario.schema.json` とパーサー・ランナーの一致は `ScenarioSchemaSyncTests` で検証する。

**MCP（`Graft.McpServer`）**

`graft_screenshot` も同じ任意パラメータ（`paddingPx`、`background`、`format`、`sidecarPath`、`annotations`）を公開する。
`path` と `sidecarPath` の両方を `McpPathPolicy` で検証し、許可ルート外への書き込みを防ぐ。
JSON のツール結果には `pixelWidth`、`pixelHeight`、`dpiX`、`dpiY`、`bounds`、出力先パスを含める。

**レンダラー登録**

`Graft.Core` と `Graft.McpServer` は `SkiaSharp` に無条件依存してはならない。
`format: "bakedPng"` を指定した場合は、登録済みの `IAnnotationRenderer`（`Graft.Docs.Skia` が提供）を呼び出す。
未登録のまま要求された場合は、注釈なしの PNG を黙って書き出さず明示的なエラーを返す。

### 後続の実装分割

#192 と #210 は `main` に出荷済みである。#211〜#213 は未実装の設計文書として残る。

1. [#192](https://github.com/YUKIKEDA/Graft/issues/192)（PR [#282](https://github.com/YUKIKEDA/Graft/pull/282)、出荷済み）: `Composite` の原点・DPI・白背景塗り潰しと `PopupRoot` ホスト判定を修正。
2. [#210](https://github.com/YUKIKEDA/Graft/issues/210)（PR [#313](https://github.com/YUKIKEDA/Graft/pull/313)、出荷済み）: `screenshot` プロトコルと `WpfScreenshotProvider` に原子的なピクセル空間 `bounds`、`dpiX`/`dpiY`、`pixelWidth`/`pixelHeight`、`paddingPx`、`background` を追加。
3. [#211](https://github.com/YUKIKEDA/Graft/issues/211): Fluent ビルダー、自動配置、SVG オーバーレイ生成、`v: 1` サイドカー JSON を持つ `Graft.Docs` の追加。
4. [#212](https://github.com/YUKIKEDA/Graft/issues/212): ピクセル単位の墨消しと CJK フォントフォールバックを備えた任意の `Graft.Docs.Skia` 焼き込み PNG レンダラーの追加。
5. [#213](https://github.com/YUKIKEDA/Graft/issues/213): Scenario JSON `screenshot` と MCP `graft_screenshot` への注釈・サイドカー出力拡張。

## 12. オプション機能の契約（貼り付け、一時通知待機、スクリーンショット差分、WebView2 CDP）

本節では、WPF 向けの4つのオプション機能について公開 API、ワイヤおよびスキーマ契約、依存境界、検証方針を定める。対象はクリップボード貼り付け（#116）、一時通知の待機（#117）、スクリーンショット検証とピクセル差分（#119）、WebView2 の CDP サブツリー連携（#93）である。

### クリップボード貼り付け（#116 / V06）

**公開 Core API**

- `ElementQuery.PasteAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default)`（`SetValueAsync`、`SendKeysAsync`、`TypeHumanAsync` と同様にセッションの `WaitOptions` を用いる）。
- `Graft.Core` の `PasteOptions`: `bool RestoreClipboard { get; init; } = true`、`bool Redact { get; init; } = false`。
- `AgentConnection.PasteAsync(SelectorQuery target, string text, bool restoreClipboard = true, CancellationToken cancellationToken = default)` および `AgentConnection.PasteAsync(string automationId, string text, bool restoreClipboard = true, CancellationToken cancellationToken = default)`（`AgentConnection` と `AgentConnection.SelectorOverloads.cs` の規約に揃える）。
- 失敗レポートおよびタイムライン用の `FailureSteps.Paste`。
- 機密マスク（redaction）: `PasteOptions.Redact`（または Scenario / MCP の `redact`）が `true` のとき、あるいは解決先要素の `ControlType` が `"PasswordBox"` のときは、操作ログ・タイムライン・失敗レポート（例外メッセージからの除去を含む）・MCP `graft_paste` 出力のすべてで貼り付け文字列をマスク（`OperationLog.RedactedValue`）する。

**実行モデル**

- `AgentBackend` の `IElementPaster` と `Graft.Instrumentation.Wpf` の `WpfElementPaster` により、WPF の UI スレッド上でインプロセス実行する。
- `SendInput` を使わないため、ウィンドウが前面フォーカスを持たない環境でも安全に動作する。
- UI スレッド上の実行手順は次のとおり。
  1. Win32 のクリップボードロック競合に対する上限付きリトライを行い、現在のクリップボード `IDataObject` をベストエフォートで退避する。
  2. 同じ上限付きリトライで `Clipboard.SetText(text)` を呼ぶ。
  3. 解決済みの対象要素へフォーカスを移す。
  4. 対象要素に対して `ApplicationCommands.Paste` を実行し、必要に応じて `TextBoxBase.Paste()` または `PasswordBox.Paste()` へフォールバックする。
  5. 既定では `finally` ブロックで元のクリップボード内容を復元する（`PasteOptions.RestoreClipboard = true`）。
- 対象要素が編集・貼り付け不可の場合、または上限付きリトライ後もクリップボード操作に失敗した場合は `action.failed` を返す。
- クリップボードの制約: ベストエフォート復元では、遅延レンダリング形式（`WM_RENDERFORMAT`）やシリアライズ不可・プロセス固有の `IDataObject` 形式の完全な復元は保証できない。また Windows のクリップボードはデスクトップセッション内で共有されるため、`Clipboard.SetText` から復元までの短時間、同一セッション内の他プロセス（クリップボード履歴ツール等）から貼り付け内容が参照され得る。

**ワイヤプロトコル**

- 追加メソッド `paste`（`ProtocolMethods.Paste`）。`ProtocolVersion.Current` は `1` のままとする。
- `PasteParams`: `ElementTargetParams` を継承（Q144: `automationId` / `name` / `controlType` / `nearAutomationId` / `nth`、および Core からは送らない任意の `runtimeId`）、必須の `text`（`SetValueParams` / `SendKeysParams` と同様に `NullAsEmptyStringConverter` を適用し、JSON `null` は `""` に正規化する一方、`text` プロパティの省略は `selector.invalid` で拒否する）、任意の `restoreClipboard`（既定 `true`）。

**Scenario JSON と MCP**

- Scenario JSON（`v: 1`）: `automationId` XOR `target`、`text`、任意の `restoreClipboard`（既定 `true`）、任意の `redact`（既定 `false`）を受け取る `paste` アクションを追加する。
- MCP（`Graft.McpServer`）: 同じパラメータ（`text`、`automationId` XOR `target`、任意の `restoreClipboard`、任意の `redact`）を公開する `graft_paste` ツールを追加し、`PasswordBox` 対象への必須マスクをツール出力と診断へ適用する。

### 一時通知の待機（#117 / W12）

**公開 Core API**

- `Graft.Core` の `TransientWaitOptions`: `WaitOptions? Appear { get; init; } = null`、`WaitOptions? Disappear { get; init; } = null`、`bool ExpectDisappear { get; init; } = true`、`Func<TreeNode, bool>? Predicate { get; init; } = null`。
- `ElementQuery.WaitForTransientAsync(TransientWaitOptions? options = null, CancellationToken cancellationToken = default)`（戻り値は `Task<TreeNode>`）。
- 出現フェーズで一致した `TreeNode` を返すため、要素が消えたあとでもトーストの文字列や属性を検証できる。

**セマンティクス**

- 既存の `getTree` ポーリングだけで構成する Core 側の合成ヘルパーであり、**新しいワイヤメソッドは追加しない**。
- フェーズ 1 で `Appear`（省略時はセッションの `WaitOptions`）を用いてセレクタ（および任意の `Predicate`）の出現を待ち、一致した `TreeNode` を捕捉する。
- フェーズ 2 では `ExpectDisappear` が `true`（既定）のとき、`Disappear`（省略時はセッションの `WaitOptions`）を用いて要素の消失を待つ。
- 出現または消失のいずれかがタイムアウトした場合は、どちらのフェーズで失敗したかの文脈と `FailureSteps.WaitForTransient` を添えて `GraftException`（`action.timeout`）を投げる。

**Scenario JSON・MCP・ドキュメント**

- Scenario JSON（`v: 1`）: `automationId` XOR `target`、任意の `appearTimeoutMs`、`disappearTimeoutMs`、`expectDisappear`（既定 `true`）、`expectedName`、`expectedNameContains` を受け取る `waitForTransient` アクションを追加する。
- MCP（`Graft.McpServer`）: 同じ入力パラメータ（`automationId` XOR `target`、任意の `appearTimeoutMs`、`disappearTimeoutMs`、`expectDisappear` 既定 `true`、`expectedName`、`expectedNameContains`）を受け取り、捕捉したノードの JSON メタデータ（`name`、`automationId`、`runtimeId`、`controlType`、`disappeared`）を返す `graft_wait_for_transient` ツールを追加する。
- ドキュメント: `docs/graft-core.md` に簡潔なレシピを載せ、一時トースト検証のサンプルテストを追加する。

### スクリーンショット検証とピクセル差分（#119 / P03）

**依存境界**

- **`Graft.Core` は引き続き `SkiaSharp` に一切依存しない**（ネイティブ描画パッケージも入れない）。
- `System.IO.Compression.ZLibStream` を用いた最小限のマネージド PNG デコーダー／エンコーダーを `Graft.Core` 内に実装する。8 bit の RGB、RGBA、Grayscale、GrayscaleAlpha およびスキャンラインフィルタ 0〜4 に対応し、WPF の `PngBitmapEncoder` が出力する PNG をすべて扱う。
- 展開爆弾・寸法上限: 幅または高さが `16,384` px を超える PNG や総ピクセル数が `67,108,864`（64 MP）を超える PNG を拒否し、伸長先スキャンラインバッファを厳密に `height * (1 + width * bytesPerPixel)` バイトへ制限する。
- 非目標は変わらない。動画録画（P04）とデスクトップ全体キャプチャ（P05）は引き続きスコープ外とする。

**公開 Core API**

- `GraftSession.ExpectScreenshotAsync(string baselinePath, ScreenshotExpectOptions? options = null, CancellationToken cancellationToken = default)`
- `ElementQuery.ExpectScreenshotAsync(string baselinePath, ScreenshotExpectOptions? options = null, CancellationToken cancellationToken = default)`
- `Graft.Core` の `ScreenshotMaskRegion(int X, int Y, int Width, int Height)`（`ScreenshotElementBounds` の整数ピクセル空間に揃え、`Graft.Docs` のレイアウト型との型名衝突を避ける）。
- 戻り値は `ScreenshotDiffResult`（`Matched`、`Width`、`Height`、`DiffPixelCount`、`TotalPixelCount`、`DiffPixelRatio`、`BaselinePath`、`ActualPath`、`DiffPath`、`BaselineUpdated`）。

**既定値とオプション（`ScreenshotExpectOptions`）**

- 厳格な既定値: `ChannelTolerance = 0`（`0`〜`255` のチャネル別絶対差上限）、`MaxDiffPixelRatio = 0.0`（`0.0`〜`1.0`）、`MaxDiffPixels = null`（任意の差分ピクセル数上限、`>= 0`）。`ChannelTolerance`、`MaxDiffPixelRatio`、`MaxDiffPixels` に `NaN`・`Infinity`・範囲外の値が指定された場合は拒否する。
- `MaskRegions`: 比較から除外し、差分画像上でもマスク済みとして示すピクセル空間矩形（`ScreenshotMaskRegion`）の任意リスト。
- `UpdateBaseline`: `bool`（既定 `false`。環境変数 `GRAFT_UPDATE_SNAPSHOTS` が大文字小文字を区別せず `"1"` または `"true"` のときも有効）。有効時は `baselinePath` を新規作成または上書きし、`BaselineUpdated = true` で一致結果を返す。
- `DiffOutputDirectory`: 不一致時の成果物出力先ディレクトリ。省略時は決定論的に `baselinePath` と同じ親ディレクトリを既定とする。
- `CaptureOptions`: 任意の `ScreenshotCaptureOptions`（`PaddingPx`、`Background` 等）。

**失敗時の挙動**

- 更新モード以外でベースラインが存在しない場合、画像寸法が一致しない場合、または差分が閾値を超えた場合は次を行う。
  - `DiffOutputDirectory`（省略時は `baselinePath` の親ディレクトリ）へ `<baselineFileNameWithoutExt>.actual.png` を書き出し、寸法が一致している場合は暗くした実画像上に不一致ピクセルをマゼンタ／赤で強調した `<baselineFileNameWithoutExt>.diff.png` も書き出す。
  - 差分ピクセル数、差分率、寸法、成果物パスを含めて `GraftException`（`GraftErrorCodes.ExpectFailed`、`"expect.failed"`、`FailureSteps.ExpectScreenshot`）を投げる。

**Scenario JSON と MCP**

- Scenario JSON（`v: 1`）: `baselinePath`、任意の `automationId` XOR `target`（両方省略時は対象ウィンドウ全体を撮影）、`channelTolerance`、`maxDiffPixelRatio`、`maxDiffPixels`、`maskRegions`（`[{ "x": int, "y": int, "width": int, "height": int }]`）、`updateBaseline`、`diffOutputDir`、`paddingPx`、`background` を受け取る `expectScreenshot` アクションを追加する。
- MCP（`Graft.McpServer`）:
  - `graft_expect_screenshot` ツールは同じパラメータを公開し、`baselinePath` と `diffOutputDir` の双方を `McpPathPolicy` で検証して許可ルート内に閉じ込める。`updateBaseline: true` は `baselinePath` が `McpPathPolicy` を通過した場合にのみ許可する。
  - `McpPathPolicy.CanonicalizeScenario`（ネストした `group` ステップを含む `CanonicalizeOperations`）も、`graft_run_scenario` 向けに `expectScreenshot` の `baselinePath` と任意の `diffOutputDir` を必ず検証・正規化する。

### WebView2 の CDP サブツリーと基本操作（#93）

**対象範囲と依存境界**

- 対象は **WebView2 のみ**（`CoreWebView2.CallDevToolsProtocolMethodAsync` 経由の `Microsoft.Web.WebView2.Wpf.WebView2`）とする。一般的な `HwndHost` コントロール（WinForms やネイティブ Win32 子ウィンドウ）は引き続き WPF ビジュアルツリーの外に置く。
- インプロセスの `CoreWebView2.CallDevToolsProtocolMethodAsync` を使うため、TCP の `--remote-debugging-port` リスナーを開く必要がない。
- **`Graft.Instrumentation.Wpf` に新しい NuGet 依存を追加しない**。実行時にリフレクションで `WebView2`（`Type.FullName == "Microsoft.Web.WebView2.Wpf.WebView2"`）を検出し、`CoreWebView2` を取得して内部抽象 `IWebView2CdpBridge` 越しに `CallDevToolsProtocolMethodAsync(string methodName, string parametersAsJson)` を呼ぶ。これにより、WebView2 Runtime がない環境でもモックブリッジを使った単体テストが書ける。

**デッドロックしない非同期統合**

- `IUiTreeProvider`、`IElementInvoker`、`IElementValueSetter` に既定実装付きの非同期メソッド（`GetTreeAsync`、`InvokeAsync`、`SetValueAsync`）を追加し、`AgentPipeServer`（`AgentPipeDispatch.cs` / `AgentPipeServer.HandleConnectionAsync`）から呼び出す。
- `WpfUiTreeProvider` は WPF ビジュアルツリーを UI `Dispatcher` 上で同期走査し、検出した `WebView2` ホストとウィンドウ相対 DIP の bounds を集めたうえで、UI スレッドをブロックせずに CDP 呼び出しを非同期待機する。

**DOM から `TreeNode` へのマッピング**

- 合成 `RuntimeId`: エージェントはセッション内ローカルな合成 `int` ID テーブル（例: 負の `int` ID を割り当てる）を保持し、`int syntheticRuntimeId -> (hostWebView2, backendNodeId)` を対応付ける。これにより `TreeNode.RuntimeId`（`int`）、`ElementTargetParams.RuntimeId`（`int?`）、`ProtocolVersion.Current == 1` を維持する。
- Q144 公開セレクタ準拠: Core は従来通り公開セレクタベースの `ElementTargetParams`（`automationId`、`name`、`controlType`、`nearAutomationId`、`nth`）を送信し、生の `runtimeId` はワイヤに送らない。エージェントが WPF + WebView2 の合流済みツリーに対して同じ採点ルール・ハードゲートでセレクタを解決し、一致した WebView2 合成 `int` ID をローカルテーブル経由で CDP ブリッジへ振り分けて `invoke` / `setValue` を実行する。
- `AutomationId`: HTML の `id` 属性が空でない場合はそれを用い、空の場合は空でない `data-testid` にフォールバックする。
- `Name`: `aria-label` を優先し、アクセシブルテキスト、`innerText`、`value`、`alt`、`title` の順でフォールバックする。
- `ControlType`: WPF のコントロール型名に揃えて ARIA `role` または HTML タグから対応付ける（`button` → `Button`、`<input type="text"|...>` / `<textarea>` → `TextBox`、`<input type="password">` → `PasswordBox`、`<input type="checkbox">` → `CheckBox`、`<input type="radio">` → `RadioButton`、`a` → `Hyperlink`、`select` → `ComboBox` 等）。
- パスワード保護: `getTree` では `<input type="password">` の値を `TreeNode.Value`（および `Name`）から省略し、`PasswordBox` の値を意図的に出力しない `WpfVisualTreeWalker.cs` の方針に揃える。
- `Bounds`: DOM の `getBoundingClientRect()`（CSS ピクセル）を `WebView2` ホストの矩形を使ってウィンドウ相対 DIP へ変換し、`GetTreeOptions.MaxDepth` と `MaxNodes` を守る。
- 安全な縮退: `CoreWebView2` が未初期化（`null`）または CDP エラー時は `getTree` 全体を失敗させず、ホストノードを WPF ツリーに残したまま必要に応じて診断情報を記録する。

**基本操作**

- 安全な JS 実行: 値や操作は生の JavaScript 文字列補間を使わず、JSON シリアライズした `arguments` を渡す CDP `Runtime.callFunctionOn` 経由で実行する。
- `invoke`: 合流済みツリーに対してセレクタを解決し、一致した WebView2 合成 `int` ID を `(hostWebView2, backendNodeId)` へ変換したうえで CDP 経由でクリックする（`DOM.focus` + `Input.dispatchMouseEvent`、または `Runtime.callFunctionOn` による `.click()`）。
- `setValue`: セレクタから `(hostWebView2, backendNodeId)` を解決して `DOM.focus` でフォーカスし、JSON シリアライズした `arguments` を用いる `Runtime.callFunctionOn` で編集可能な DOM ノードの値を設定し、`input` および `change` イベントを送出する。

**検証方針**

- `Graft.Instrumentation.Wpf.Tests` / `Graft.Instrumentation.Tests` にモック `IWebView2CdpBridge` を用いた CI 安全な単体テストを置く（ツリー合流、bounds 変換、セレクタ解決、`invoke` / `setValue`、`CoreWebView2` が `null` のときの縮退）。
- 実 WebView2 を使う任意の E2E テストは、WebView2 Runtime が無い環境では自動的にスキップする。

### 後続の実装 Issue

1. [#116](https://github.com/YUKIKEDA/Graft/issues/116): クリップボード貼り付け（`PasteAsync`、ワイヤ `paste`、Scenario `paste`、MCP `graft_paste`）の実装。
2. [#117](https://github.com/YUKIKEDA/Graft/issues/117): 一時通知待機（`WaitForTransientAsync`、Scenario `waitForTransient`、MCP `graft_wait_for_transient`、ドキュメントレシピ、サンプルテスト）の実装。
3. [#119](https://github.com/YUKIKEDA/Graft/issues/119): マネージド PNG コーデックとスクリーンショットピクセル差分（`ExpectScreenshotAsync`、Scenario `expectScreenshot`、MCP `graft_expect_screenshot`）の実装。
4. [#93](https://github.com/YUKIKEDA/Graft/issues/93): リフレクションベースの WebView2 CDP サブツリー合流と基本操作（`invoke` / `setValue`）、およびモック CDP 単体テストの実装。

## 13. 使いやすさ・決定論・拡張性の契約（docs ライター、ステップ説明、シナリオ実行結果、固定 DPI、ダイアログフック、環境変数）

本節では、後続の 6 つの機能について公開 API、JSON スキーマ、ワイヤ契約、セキュリティ要件、失敗時の挙動を定める。対象は共有 docs 注釈ライターとセレクタオーバーロード（#378）、任意の description メタデータ（#379）、構造化シナリオ実行結果（#380）、固定キャプチャ DPI（#381）、サードパーティ製ダイアログ差し替え（#382）、起動時環境変数（#383）である。

### 公開シナリオ注釈ライターと annotator セレクタ（#378）

**`Graft.Docs` の共有ライター**

- `Graft.Docs` に `IScenarioAnnotationWriter` を実装する公開型 `DocsScenarioAnnotationWriter` を追加する。
- `Graft.Docs` と `Graft.Core` の `SkiaSharp` 依存ゼロを維持する。`format: "bakedPng"` 向けに任意のレンダラーを受け取れるよう、コンストラクタ `public DocsScenarioAnnotationWriter(IAnnotationRenderer? annotationRenderer = null)` を公開する。
- `Graft.McpServer`（`GraftRunScenarioTool` および `GraftAtomicTools.Screenshot`）は注釈のコンパイル、ターゲット ID 解決、SVG・サイドカー・baked PNG の書き出しを `Graft.Docs` へ委譲し、`McpScenarioAnnotationWriter` と `McpScreenshotAnnotationHelper` に重複実装を持たせない。

**ターゲット解決と検証**

- ターゲット ID の解決には `ScenarioRunner.BuildScreenshotCaptureOptions` と同じセレクタキー重複排除（`$"{query.AutomationId}\0{query.Name}\0{query.ControlType}\0{query.NearAutomationId}\0{query.Nth}"`）を使う。一意な `AutomationId` があればそれを用い、省略時や衝突時は `target-<index>` 形式の衝突しないフォールバック ID を割り当てる。
- 次の場合は `GraftErrorCodes.ActionFailed` を持つ `GraftException` を投げる。
  - `format` が `"png"` で `annotations` が空でない。
  - `format` が `"bakedPng"` なのに `IAnnotationRenderer` が未登録である。
  - 注釈エントリの必須フィールド（`type`、`callout` の `label`、`badge` の正整数 `step`、`arrow` の始点・終点セレクタ）が欠けている、または未対応の `type` / `placement` / `mode` が指定された。
- `path` と `sidecarPath` に対する `McpPathPolicy.EnsureAllowed` 検証は引き続き `Graft.McpServer` 側で行う。

**`SessionScreenshotAnnotator` の追加 API**

- 既存の `string automationId` オーバーロードを残したまま、`Highlight`、`Callout`、`NumberedStep`、`Arrow`、`Redact` に `Selector` 版オーバーロードを追加する。
- `selector.HasFilter`（`Selector.Has`/`HasText`、`[JsonIgnore]` のためワイヤ転送不可）および空セレクタは `ArgumentException` で拒否する。有効なワイヤセレクタは `ScenarioRunner.BuildScreenshotCaptureOptions` と同じセレクタキー重複排除ヘルパーを共有し、同一セレクタを単一のターゲット ID に統合し、`AutomationId` を持たない別セレクタ同士を衝突させない。
- `PaddingPx` を `ScreenshotCaptureOptions` へ渡す `WithPaddingPx(int? paddingPx)` を追加する。負値では `ArgumentOutOfRangeException` を投げる。

### シナリオ・グループ・ステップの任意 description メタデータ（#379）

**シナリオモデルとスキーマ**

- `ScenarioDocument.CurrentVersion` は `1` のままとする。
- `ScenarioDocument` に任意の `string? Description { get; init; }` を追加し、`ScenarioOperation` にも init 専用プロパティとして追加する。これにより位置引数レコードのコンストラクタ互換を壊さず、`GroupOperation` と全リーフ操作へ継承させる。
- `McpPathPolicy.CanonicalizeScenario` が `ScenarioDocument` を複製するとき、および `CanonicalizeOperations` が `with` で操作を複製するときも `Description` を保持する。
- `docs/scenario.schema.json` を更新し、ルート文書と `group` を含む全ステップオブジェクトで任意の `description` を許可する。
- `ScenarioJson` の検証ルール: JSON オブジェクトに `description` プロパティが含まれる場合、その値は空でも空白のみでもない文字列でなければならない。`null`、非文字列、`""`、空白のみは拒否する。

**Core のステップ追跡と診断**

- 既存の `GraftSession.BeginStep(string name)` と `GraftSession.StepAsync(string name, Func<Task> action)` は変更せず残す。
- `GraftSession.BeginStep(string name, string? description)` と `GraftSession.StepAsync(string name, string? description, Func<Task> action)` を追加する。`description` が非 null の場合、空文字や空白のみは拒否する。
- `ScenarioRunner` は `GroupOperation` の実行時に `group.Description` を `session.StepAsync` へ渡す。
- `StepTracker.StepRecord` と `StepTracker.TimelineStepSnapshot` に `Description` を持たせる。`OperationTimeline.CreateJsonOptions()` は `DefaultIgnoreCondition = WhenWritingNull` を設定しないため、`StepTracker.TimelineStepSnapshot.Description` には `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` を付与する。
- `OperationTimeline`:
  - `timeline.json` の各 `steps[]` 要素へ、非 null の `description` を出力する。
  - 単一ファイル HTML ビューアでは `description` を `textContent` で描画し（`innerHTML` は使わない）、任意の文字列による HTML・スクリプト注入を防ぐ。
- `FailureReport`:
  - `StepDescription`（`[JsonPropertyName("stepDescription")]`、`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`）を追加する。
  - `stepPath` の各要素は従来どおり外側から内側へのステップ名のみの文字列配列とする。
  - `stepDescription` には最内側のアクティブステップの `description` だけを入れる。外側ステップに説明があっても最内側ステップにない場合は null のままとする。
  - `GraftAtomicTools.ScrubReport`（`src/Graft.McpServer/Tools/GraftAtomicTools.cs`）が `FailureReport` を再構築する際は、`StepPath` と `StepDescription` の双方を保持する。

### 構造化シナリオ実行結果と JSON 出力（#380）

**結果スキーマ（`v: 1`）**

`Graft.Core.Scenario` に不変の結果型を追加する。

- `ScenarioRunResult`: `v`（`1`）、`name`（`string?`）、`description`（`string?`）、`status`（`"passed"` または `"failed"`）、`startedAt`（`DateTimeOffset`）、`finishedAt`（`DateTimeOffset`）、`durationMs`（`double`）、`totalSteps`（`int`）、`passedSteps`（`int`）、`failedSteps`（`int`）、`steps`（`IReadOnlyList<ScenarioStepResult>`）、`error`（`ScenarioRunError?`）。`totalSteps`・`passedSteps`・`failedSteps` はリーフ（`group` 以外）操作だけを数える。
- `ScenarioStepResult`: `action`（`string`）、`name`（`string?`）、`description`（`string?`）、`groupPath`（`IReadOnlyList<string>?`、外側から内側への所属グループ名）、`status`（`"passed"` または `"failed"`）、`durationMs`（`double`）、`steps`（`IReadOnlyList<ScenarioStepResult>?`、null 時は省略）、`artifacts`（`ScenarioStepArtifacts?`）、`error`（`ScenarioRunError?`）。`GroupOperation` は自身の `ScenarioStepResult` エントリ（`action: "group"`、`name`、任意の `description`、`status`、`durationMs`、入れ子の `steps[]`）を出力する。
- `ScenarioStepArtifacts`: 任意の出力パス（`screenshotPath`、`sidecarPath`、`baselinePath`、`actualPath`、`diffPath`）。null の項目は省略する。
- `ScenarioRunError`: `code`（`string`）、`message`（`string`）、任意の `report`（`FailureReport?`）。
- `ScenarioRunResultJson`: `v: 1`・camelCase・null 省略で決定論的にシリアライズする `System.Text.Json` ヘルパー。
- `ScenarioRunResult.ThrowIfFailed()`: `status` が `"failed"` のとき、記録された `code`・`message`・`report` を持つ `GraftException` を投げる。

**ランナーのエントリポイントと出力ファイル**

- `ScenarioRunner.RunAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)` は引き続き `Task` を返し、失敗時に `GraftException` を投げる。
- `ScenarioRunner.RunWithResultAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)` を追加し、`Task<ScenarioRunResult>` を返す。
  - 検証・起動・ステップ実行の `GraftException` を捕捉し、`status: "failed"` と `error` を備えた `ScenarioRunResult` として返す。
  - `OperationCanceledException` および `ArgumentNullException` などの引数検証例外は握りつぶさない。
- `ScenarioRunOptions` に `string? ResultOutputPath { get; init; }` を追加する。
  - `RunAsync` と `RunWithResultAsync` のどちらでも `finally` ブロック内で `v: 1` JSON を書き出す。親ディレクトリがなければ作成する。
  - ステップが失敗した場合でもファイルを書き出す。`RunAsync` では、シナリオが成功した後の書込失敗では `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げ、シナリオが失敗していた場合はベストエフォート（元の例外を覆い隠さない）とする。`RunWithResultAsync` では、壊れた出力先を黙って見逃さないよう、`ResultOutputPath` の書込失敗で `InnerException` 付きの `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げる。

**MCP `graft_run_scenario`**

- 任意の `resultPath` パラメータを追加し、`McpPathPolicy.EnsureAllowed(resultPath, "resultPath")` で検証する。
- `ScenarioRunner.RunWithResultAsync` で実行し、`resultPath` 指定時は `ResultOutputPath` を渡す。
- 成功時は既存のトップレベル `name` と `operations`（トップレベル操作数）を保ったまま、構造化 `v: 1` 結果ペイロードを返す。
- 失敗時は `IsError = true` を維持し、`code`、`message`、任意の `report` に加えて構造化結果フィールドを含め、完了済みステップや成果物を参照できるようにする。

**機密情報の保護**

- 未マスクの機密値（`PasswordBox` 文字列、`redact: true` の貼り付け値）や `launch.environment` の値は、`ScenarioRunResult`、出力 JSON、MCP 応答のいずれにも一切含めない。

### キャプチャ DPI の固定指定（#381）

**契約と検証**

- `ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` はどちらも `1` のままとする。
- 次の各箇所へ任意の `dpi`（`double?`）を追加する。
  - ワイヤ: `ScreenshotParams.Dpi`（`[JsonPropertyName("dpi")]`、null 時は省略）。
  - エージェント: `ScreenshotOptions.Dpi`（`#if GRAFT_TEST`）。
  - Core: `ScreenshotCaptureOptions.Dpi`。`ScreenshotExpectOptions` は `CaptureOptions` 経由で利用する。
  - Docs: `SessionScreenshotAnnotator.WithDpi(double? dpi)`。
  - シナリオ: `ScreenshotOperation.Dpi`、`ExpectScreenshotOperation.Dpi`、`docs/scenario.schema.json`。
  - MCP: `graft_screenshot`、`graft_expect_screenshot`。
- 検証: 指定時の `dpi` は有限値（`double.IsFinite`）かつ `[24.0, 960.0]` の範囲内でなければならない。`NaN`、`Infinity`、`24.0` 未満、`960.0` 超の不正な値は層ごとに次の例外・エラーコードで拒否する。
  - ワイヤ（`RequestParamsReader.ReadScreenshotOptions` / `JsonMessageCodec` / `AgentPipeDispatch`）: 不正な `params.dpi` は既存の `paddingPx` や `background` 検証と同様に `InvalidParamsException` を投げ、`GraftErrorCodes.SelectorInvalid`（`"selector.invalid"`）へ写像する。`WpfScreenshotProvider` へ不正な `Dpi` を直接渡したときは `ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる。
  - Core（`AgentConnection.ValidateScreenshotCaptureOptions` および `ScreenshotExpectEvaluator`）: 不正な `Dpi` は `PaddingPx` と同様に `ArgumentOutOfRangeException` を投げる。
  - Docs（`SessionScreenshotAnnotator.WithDpi(double? dpi)`）: 不正な非 null の `dpi` は `WithPaddingPx` と同様に `ArgumentOutOfRangeException` を投げる。
  - シナリオ JSON（`ScenarioJson`）および MCP（`graft_screenshot` / `graft_expect_screenshot`）: 不正な `dpi` は `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げるか、`ToolResults.Error(GraftErrorCodes.ActionFailed, ...)` を返す。

**単一フレーム描画セマンティクス**

- `dpi` 省略時（`null`）は `VisualTreeHelper.GetDpi(visual)` を維持する。
- `dpi` 指定時は `scale = effectiveDpi / 96.0`（WPF の 1 DIP は 1/96 インチ）を用い、X 軸・Y 軸の双方へ `effectiveDpi` を適用する。
- `WpfScreenshotProvider` は 1 回の UI ディスパッチャフレーム内で、次の処理すべてに同じ実効 DPI を使う。
  1. `RenderVisual`
  2. 要素クリップと `paddingPx` の計算
  3. `Composite` の多層合成（全レイヤーを共通の実効 DPI 座標空間へ変換してから外接矩形と `RenderTargetBitmap` を求める）
  4. `ApplyBackground`
  5. 原子的 `targets` から `bounds` への写像
  6. `ScreenshotResult.DpiX` と `ScreenshotResult.DpiY`
- 出力の `pixelWidth`、`pixelHeight`、`dpiX`、`dpiY`、`bounds` はエンコード済み PNG の実ピクセルと `<= 1 px` の誤差で一致させる。
- `ExpectScreenshotAsync` は `CaptureOptions.Dpi` 指定時に、その実効 DPI のキャプチャ結果同士を比較する。
- 既存の安全上限 `MaxBitmapDimensionPx = 16_384` と `MaxBitmapBufferBytes = 256L * 1024 * 1024`（256 MiB）は実効 DPI 後の寸法に対して適用する。

### サードパーティ製フォルダ・ファイルダイアログの差し替え（#382）

**依存追加なしのリフレクションパッチ**

- `ProtocolVersion.Current` は `1` のままとし、既存の `DialogArm.OpenFile`、`DialogArm.SaveFile`、`DialogArm.OpenFolder` を再利用する（新規ワイヤメソッドは追加しない）。
- `Graft.Instrumentation.Wpf` に新規 NuGet 依存を増やさない（既存のプライベート `Lib.Harmony` 依存を再利用する）。
- 任意のダイアログ型はリフレクションのみで解決してパッチする。
  - `Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialog`（`IsFolderPicker` 時は `DialogArm.OpenFolder`、`Multiselect` を含むファイルモード時は `DialogArm.OpenFile` へ接続する `CommonOpenFileDialog`、および `DialogArm.SaveFile` へ接続する `CommonSaveFileDialog`）。
  - `System.Windows.Forms.CommonDialog.RunDialog(IntPtr)`（および具象オーバーライドがある場合）を経由した `System.Windows.Forms.FolderBrowserDialog`、`System.Windows.Forms.OpenFileDialog`、`System.Windows.Forms.SaveFileDialog` を、それぞれ `DialogArm.OpenFolder`、`DialogArm.OpenFile`、`DialogArm.SaveFile` へ接続する。
- パッチ前に対象型とメンバーシグネチャを検証する。任意アセンブリが未ロードである場合や、互換性のないバージョンの場合でも `WpfGraft.Use()` を失敗させない。
- アーム未設定の呼び出しは従来どおり実ダイアログへ素通りさせる。

**遅延ロードとべき等性**

- `WpfGraft.Use()` 時点で既にロード済みのアセンブリにパッチを当て、後からロードされるアセンブリ向けに `AppDomain.CurrentDomain.AssemblyLoad` を 1 回だけ購読する。
- 動的アセンブリ（`assembly.IsDynamic`）は検査対象から除外する。
- 再入デッドロックを避ける。CLR のアセンブリロードコールバックとのロック順序デッドロックを防ぐため、`WpfGraft.Use()` は Harmony パッチ適用と `AppDomain.CurrentDomain.AssemblyLoad` 購読を `lock (Gate)` の外で呼ぶ（べき等性は各パッチャ固有のロックに委ねる）。`AssemblyLoad` ハンドラ内では新規アセンブリロードを誘発しない。
- 解決済みの各 `MethodBase` に対するパッチ適用は最大 1 回とする（`HarmonyPatchOnce` または `MethodBase` 単位の登録表でべき等性を保つ）。
- 継承関係やオーバーロード間の二重消費を防ぐ。派生ダイアログが基底 `RunDialog` を呼ぶケースに備え、スレッド単位の再入ガードで 1 個のアーム結果が 2 回消費されないようにする。

**公開 `WpfDialogHooks` 拡張 API**

- 組み込みのリフレクションパッチ対象外のカスタム／サードパーティ製ピッカー向けに、`namespace Graft.Instrumentation.Wpf` へ `DialogHookResult` と `WpfDialogHooks` を追加する（`GRAFT_TEST` ビルド限定）。
- パッケージングと保護方針を `WpfControlActions` と揃える。両型を非 `GRAFT_TEST` ビルドから除外し（`Graft.Instrumentation.Wpf.csproj`）、`WpfDialogHooks` を `GRAFT001` で保護し、`WpfGraft.ResetForTests()` から `WpfDialogHooks.Clear()` を自動で呼ぶ。
- `src/Graft.Instrumentation.Analyzer/AgentStartRequiresGraftTestAnalyzer.cs` に `WpfDialogHooks` を登録する。`ProtectedApiContext` に `WpfDialogHooksType`（`Graft.Instrumentation.Wpf.WpfDialogHooks`）を追加し、`WpfControlActions` と並べて全 7 公開メソッド（`RegisterOpenFolder`、`RegisterOpenFile`、`RegisterSaveFile`、`TryConsumeOpenFolder`、`TryConsumeOpenFile`、`TryConsumeSaveFile`、`Clear`）を保護対象にする。
- 公開シグネチャは次のとおり。

```csharp
public readonly record struct DialogHookResult(bool Canceled, IReadOnlyList<string> Paths)
{
    public string? Path => Paths.Count > 0 ? Paths[0] : null;
}

public static class WpfDialogHooks
{
    public static void RegisterOpenFolder(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static void RegisterOpenFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static void RegisterSaveFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult);
    public static bool TryConsumeOpenFolder(out string[] paths, out bool canceled);
    public static bool TryConsumeOpenFile(out string[] paths, out bool canceled);
    public static bool TryConsumeSaveFile(out string? path, out bool canceled);
    public static void Clear();
}
```

- `WpfDialogHooks` の動作仕様:
  - `DialogHookResult` は `Canceled == true` のとき空の `Paths` と `Path == null` を、`Canceled == false` のとき 1 件以上の非空パスを返す。
  - `targetMethod` は非 null（null 時は `ArgumentNullException`）。`applyResult` は null 許容のダイアログインスタンス（静的ファクトリメソッドの場合は `null`）と `DialogHookResult` を受け取り、必要に応じてプロパティを設定し、差し替える戻り値を返す（`void` メソッドでは無視し、それ以外では Harmony の `ref object? __result` に代入する）。
  - `RegisterOpenFolder` と `RegisterOpenFile` は `TryConsumePaths` で `DialogArm.OpenFolder` / `DialogArm.OpenFile` を消費し、`RegisterSaveFile` は `TryConsume` で `DialogArm.SaveFile` を消費して単一要素の `Paths` に包む。
  - アーム未設定時のプレフィックスは `true` を返し、実ダイアログを変更せず実行する。委譲オーバーロードや基底呼び出しをまたぐ二重消費は再入ガードで防ぐ。
  - `Clear()` は `WpfDialogHooks.Register*` で登録したパッチを外し、ハンドラ表を消去する（組み込みの Harmony パッチはそのまま残す）。`WpfGraft.ResetForTests()` から自動で呼ばれる。

### シナリオ起動・実行オプション・MCP の環境変数（#383）

**API とスキーマの追加**

- `ScenarioDocument.CurrentVersion` と `ProtocolVersion.Current` はどちらも `1` のままとする。
- `LaunchOperation`（JSON の `launch.environment`、`docs/scenario.schema.json` に追加）と `ScenarioRunOptions` に任意の `IReadOnlyDictionary<string, string>? Environment { get; init; }` を追加する。
- MCP の `graft_launch` と `graft_run_scenario` に任意の `environment` パラメータ（`Dictionary<string, string>?` / JSON オブジェクト）を追加する。

**検証とマージ優先順**

- `AppProcessLauncher` の予約キー一覧を再利用する。対象は `GraftEnvironmentNames.Enable`（`GRAFT_ENABLE`）、`GraftEnvironmentNames.PipeName`（`GRAFT_PIPE_NAME`）、`GraftEnvironmentNames.ConnectToken`（`GRAFT_CONNECT_TOKEN`）で、`StringComparer.OrdinalIgnoreCase` で比較する。
- `ScenarioJson`、`ScenarioRunner`、MCP の `graft_launch` / `graft_run_scenario` の各境界で次を検証する。
  - 空文字または空白のみのキーは `GraftErrorCodes.ActionFailed` で拒否する。
  - 単一の `launch.environment` JSON オブジェクト、または単一の `ScenarioRunOptions.Environment` / MCP `environment` マップ内で大文字小文字非区別（`StringComparer.OrdinalIgnoreCase`）の重複キーがある場合は拒否する（`GraftException(GraftErrorCodes.ActionFailed, ...)` または `ArgumentException`）。
  - 非文字列の JSON 値（`null`、数値、真偽値、配列、オブジェクト）および辞書内の `null` 値は `GraftErrorCodes.ActionFailed` で拒否する。
  - 予約キー `GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN` は黙って無視せず、大文字小文字非区別で `GraftErrorCodes.ActionFailed` として拒否する。
- `ScenarioRunner` のマージ順: `LaunchOperation.Environment` を基準に、`ScenarioRunOptions.Environment` を `StringComparer.OrdinalIgnoreCase`（Windows の環境変数仕様）で上書きマージし、層をまたぐ大文字小文字の違いでは実行時オプション側を優先する。結果を `LaunchOptions.Environment` へ渡す。

**機密情報の保護**

- 環境変数の値は `OperationLog`、`FailureReport`、`ScenarioRunResult`、例外メッセージ、MCP 応答のいずれにも一切出力しない。検証エラーメッセージには問題のあるキー名のみを含めてよい。

### 後続の実装 Issue

1. [#378](https://github.com/YUKIKEDA/Graft/issues/378): `Graft.Docs` への `DocsScenarioAnnotationWriter` 公開、`Graft.McpServer` からの共有、`SessionScreenshotAnnotator` への `Selector` オーバーロードと `WithPaddingPx` の追加。
2. [#379](https://github.com/YUKIKEDA/Graft/issues/379): シナリオ・グループ・`GraftSession` ステップ・`StepTracker`・`OperationTimeline`（`textContent` HTML 描画）・`FailureReport.StepDescription` への任意 `description` 追加。
3. [#380](https://github.com/YUKIKEDA/Graft/issues/380): `v: 1` `ScenarioRunResult`、`ScenarioRunner.RunWithResultAsync`、`ScenarioRunOptions.ResultOutputPath`、MCP `graft_run_scenario` の `resultPath` と構造化出力の追加。
4. [#381](https://github.com/YUKIKEDA/Graft/issues/381): プロトコル・エージェント・Core・Docs・シナリオ・MCP 横断での範囲付き固定キャプチャ `dpi`（`[24.0, 960.0]`）の追加。
5. [#382](https://github.com/YUKIKEDA/Graft/issues/382): リフレクションベースの WindowsAPICodePack / WinForms ダイアログパッチと `WpfDialogHooks`（`GRAFT_TEST`・`GRAFT001`）の追加。
6. [#383](https://github.com/YUKIKEDA/Graft/issues/383): `LaunchOperation`・`ScenarioRunOptions`・`ScenarioJson`・`ScenarioRunner`・MCP `graft_launch` / `graft_run_scenario` への検証・マスク済み `environment` 対応の追加。

## 14. ツリー深さ、ウィンドウ有効化、正常終了、WPF 表示テキストの契約

本節では、5 件の使い勝手改善に関する既定値、ワイヤ契約、ライフサイクル、エラー処理、WPF テキスト抽出規則を定める。対象は既定ツリー深さと JSON `MaxDepth` の引き上げ（#386）、ベストエフォートなウィンドウ有効化と未消費ダイアログアームの確認（#387）、タイムアウト付き強制終了フォールバックを備える正常終了（#388）、アイコンボタンの `Name` 解決（#389）、リスト・タブ・ツリー項目の表示テキスト解決（#390）である。いずれの追加でも `ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` は `1` のままとする。

### ツリー深さ上限と JSON シリアライザの MaxDepth（#386）

**既定上限**

- `GetTreeOptions.DefaultMaxDepth`（`src/Graft.Instrumentation/Tree/GetTreeOptions.cs`）と `AgentConnection.DefaultTreeDepth`（`src/Graft.Core/AgentConnection.cs`）を `25` から `50` へ引き上げる。
- `GetTreeOptions.DefaultMaxNodes` と `AgentConnection.DefaultTreeMaxNodes` を `2000` から `4000` へ引き上げる。
- `GetTreeOptions.MaxAllowedDepth` は `100`、`GetTreeOptions.MaxAllowedNodes` は `50_000` のまま維持する。
- `GraftAtomicTools.MaxGetTreeDepth` と `GraftAtomicTools.MaxGetTreeMaxNodes`（`src/Graft.McpServer/Tools/GraftAtomicTools.cs`）はすでに `AgentConnection.DefaultTreeDepth` / `AgentConnection.DefaultTreeMaxNodes` を参照しているため、MCP 側の上限も自動で `50` / `4000` へ上がる。旧既定値 `25` / `2000` を前提としたテスト（`McpAtomicToolsErrorTests.cs` など）を更新する。

**JSON シリアライザの MaxDepth**

- 次の 3 箇所に `MaxDepth = 256` を設定する。
  - `JsonMessageCodec.Options`（`src/Graft.Protocol/Framing/JsonMessageCodec.cs`）
  - `FailureReportJson.Options`（`src/Graft.Core/Diagnostics/FailureReportJson.cs`）
  - `ToolResults.JsonOptions`（`src/Graft.McpServer/Tools/ToolResults.cs`）
- `ToolResults.Error`（`src/Graft.McpServer/Tools/ToolResults.cs:33`）では、`JsonNode.Parse(FailureReportJson.Serialize(report), documentOptions: new JsonDocumentOptions { MaxDepth = 256 })` のように `new JsonDocumentOptions { MaxDepth = 256 }` を明示する（または `JsonSerializer.SerializeToNode(report, FailureReportJson.Options)` へ切り替える）。既定の `JsonDocumentOptions` は `MaxDepth = 64` であるため、この指定を欠くと `FailureReportJson.Serialize` が成功しても深さ 50 のツリーで `ToolResults.Error` が `JsonException` を投げてしまう。
- `src/` 配下の他の `SerializeToNode` / `JsonDocument.Parse` 呼び出しは、`FailureReport` や `TreeNode` の解析対象外であるか、`JsonMessageCodec.Options` を渡している。`GraftAtomicTools.Windows.cs:35` と `GraftAtomicTools.Actions.cs:426` は `JsonMessageCodec.Options` を使用し、`ScenarioJson.cs:216`・`WebView2CdpActions.cs:393,461`・`WebView2DomMapper.cs:80` はシナリオまたは CDP 応答の JSON を読む。
- `TreeNode` 1 階層ごとに JSON の入れ子深さを 2 段（ノードオブジェクトと `children` 配列）消費する。.NET 既定の `MaxDepth = 64` では `GetTreeOptions.MaxAllowedDepth` が `100` であるにもかかわらず、おおよそ深さ 30 超でシリアライズに失敗する。`MaxDepth = 256` にすることで、異常な再帰を抑止しつつ、深さ 100 のツリーとエンベロープ・失敗レポートの外殻を安全に往復できる。

### ウィンドウ有効化と未消費ダイアログアームの確認（#387）

**ベストエフォートな有効化ヘルパー**

- 非送出ヘルパー `TryActivateWindow(Window window)` を追加する。`SendInput` 経路の `WpfInputInjection.ActivateWindow` は、未フォーカスの別ウィンドウへの誤入力を防ぐため、`ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる厳格な挙動のまま維持する。
  1. `window` が null、またはディスパッチャが終了処理中・終了済みの場合は何もしない。
  2. `window.WindowState == WindowState.Minimized` の場合は `WindowState.Normal` に戻す。
  3. `window.Activate()`、`new WindowInteropHelper(window).EnsureHandle()`、`InputInjector.SetForegroundWindow(...)` を防御的な `try/catch` で包み、閉じかけまたは未表示のウィンドウで発生する `InvalidOperationException` を捕捉し、`SetForegroundWindow` が `false` を返しても無視する（非対話 CI の OS フォアグラウンドロック拒否を許容する）。これにより `TryActivateWindow` を常に非送出に保つ。
  4. `WpfDispatch.Idle(window)` を呼ぶ。
- `TryActivateWindow` は次の 3 箇所から呼ぶ。
  - `WpfWindowHost.SwitchWindow(int windowId)`: `_gate` 内で `_target` と `_targetWindowId` を更新した後、`InvokeGeometryOnUi` と同じく `_gate` の外で `TryActivateWindow(window)` を実行し、`WpfDispatch.Idle` による再入ロック結合を避ける。
  - `WpfElementInvoker.InvokeOnUiThread(ElementSelector)`: `InvokeValidatedTarget(target)` の直前に、対象要素の所属ウィンドウ（`Window.GetWindow(element) ?? Application.Current?.MainWindow`、`Hyperlink` の場合は `WpfElementResolve.FindEnclosingFrameworkElement(hyperlink)` の所属ウィンドウ）で `TryActivateWindow` を呼ぶ。
  - `WpfElementInvoker.BeginInvoke(ElementSelector)`: `dispatcher.BeginInvoke` のキュー済みコールバック内で `ValidateInvokeTarget(target)` の後、`InvokeValidatedTarget(target)` の前に `TryActivateWindow` を呼ぶ。これにより Livet の `InvokeActionOnlyWhenWindowIsActive` のようなアクティブウィンドウ必須コマンドが実行される直前に有効化が走る。

**ワイヤメソッドとバックエンドの接続口**

- `ProtocolVersion.Current` は `1` のままとする。
- `ProtocolMethods` に定数を、`ProtocolMethodCatalog.ParamTypes` に対応する型を追加する。
  - `ProtocolMethods.ActivateWindow = "activateWindow"`: パラメータ型は `WindowIdParams`（`{ "windowId"?: int }`）。`windowId` 省略時は現在の対象ウィンドウを対象とする。応答は空の `ok: true`（`result` 省略）である。`RequestParamsReader` に任意の `windowId` 読み取りメソッドを追加し（`switchWindow` 用の `ReadWindowId` は `RequireInt` による厳格なチェックを維持）、`WindowIdParams`（`src/Graft.Protocol/Messages/WindowIdParams.cs`）の XML ドキュメントを `switchWindow` と `activateWindow` の双方を説明する内容へ更新する。
  - `ProtocolMethods.GetDialogArms = "getDialogArms"`: パラメータ型は `EmptyParams`（`{}`）。`Graft.Protocol.Messages` に新設する `PendingDialogArmsResult` を返す。

```json
{
  "openFile": false,
  "saveFile": false,
  "openFolder": false,
  "messageBox": false,
  "pendingCount": 0
}
```

- `openFile`、`saveFile`、`openFolder` は `DialogArm.OpenFile.HasPendingArm`、`DialogArm.SaveFile.HasPendingArm`、`DialogArm.OpenFolder.HasPendingArm`（`src/Graft.Instrumentation/Dialogs/DialogArm.cs`）の値を返す。`messageBox` は `MessageBoxArm.HasPendingArm`（`src/Graft.Instrumentation/Dialogs/MessageBoxArm.cs`）を返す。`pendingCount` はこれら 4 つの真偽値の合計（`0`〜`4`）である。
- `AgentPipeServer`（`src/Graft.Instrumentation/Pipe/AgentPipeDispatch.cs`）は `armOpenFile`、`armSaveFile`、`armOpenFolder`、`armMessageBox`、`getLastMessageBox` と同様に、これらの静的プロパティを直接読む。`AgentBackend` はインタフェースではなく `sealed class` であるため、新規スロットは増やさない。
- `IWindowCatalog`（`src/Graft.Instrumentation/Windows/IWindowCatalog.cs`）に既定実装付きメソッド `void ActivateWindow(int? windowId = null)` を追加し、既定では `ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる。これにより `ShutdownAwareWindowCatalog` や `WindowFake` のような既存テストダブルを無修正でコンパイルできる。`WpfWindowHost` は `_gate` 内でウィンドウを解決し（未登録・終了済みなら `ElementResolveException(GraftErrorCodes.WindowNotFound, ...)`）、`_gate` の外で `TryActivateWindow` を呼ぶ。

**層ごとのエラー処理**

- `activateWindow`:
  - 未知または終了済みの `windowId`: `GraftErrorCodes.WindowNotFound`（`"window.notFound"`）。
  - 非整数の `windowId` や非オブジェクトの `params`: `InvalidParamsException` を `GraftErrorCodes.SelectorInvalid`（`"selector.invalid"`）へ写像する。
  - `WindowCatalog` 未登録: `GraftErrorCodes.ActionFailed`（`"action.failed"`）。
  - OS のフォアグラウンドロック拒否（`SetForegroundWindow` が `false`）: エラーにせず成功扱いとする。
- `getDialogArms`: `MapAllFailed` を使い、想定外の例外を `GraftErrorCodes.ActionFailed` として返す。
- `GraftSession.ExpectDialogConsumedAsync`: `GetPendingDialogArmsAsync` を呼び、`pendingCount > 0` なら未消費の種別（`openFile`、`saveFile`、`openFolder`、`messageBox`）をすべて列挙した `GraftException`（`GraftErrorCodes.ExpectFailed`、`"expect.failed"`）を投げ、`FailureSteps.ExpectDialogConsumed`（`"expectDialogConsumed"`）付きの失敗レポートを添付する。

**Core・シナリオ・MCP の公開面**

- `AgentConnection`: `ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)` と `GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)` を追加する。
- `GraftSession`: `ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)`、`GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)`、`ExpectDialogConsumedAsync(CancellationToken cancellationToken = default)` を追加する。
- `FailureSteps`: `ActivateWindow = ProtocolMethods.ActivateWindow`、`GetDialogArms = ProtocolMethods.GetDialogArms`、`ExpectDialogConsumed = "expectDialogConsumed"` を追加する。
- Scenario JSON（`ScenarioDocument.CurrentVersion == 1`）: `ScenarioActions.ActivateWindow = FailureSteps.ActivateWindow` と、任意の整数 `windowId` を受け取る `ActivateWindowOperation(int? WindowId = null)` を追加する。
- MCP: `graft_activate_window`（任意の `windowId`）と `graft_get_dialog_arms`（引数なし。`openFile`、`saveFile`、`openFolder`、`messageBox`、`pendingCount` を返却）を追加する。

### タイムアウト付き強制終了フォールバックを備える正常終了（#388）

**ワイヤメソッドとバックエンドの接続口**

- `ProtocolVersion.Current` は `1` のままとする。
- `ProtocolMethods.Shutdown = "shutdown"` を追加し、`ProtocolMethodCatalog.ParamTypes` に `EmptyParams`（`{}`）を登録する。`AgentPipeDispatch` のエラー写像には `MapAllFailed` を使い、想定外の例外を `GraftErrorCodes.ActionFailed` として返す。UI ディスパッチャへの終了予約が済んだ時点で即座に空の `ok: true` 応答を返し、`Window.Closing` ハンドラや確認ダイアログ、`Application.Exit` による RPC 停止を防ぐ。
- `IWindowCatalog` に既定実装付きメソッド `void RequestShutdown()` を追加し、既定では `ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる。これにより既存テストダブルの互換を保つ。
- `WpfWindowHost.RequestShutdown()` は `Application.Current?.Dispatcher` を取得し、終了処理中・終了済みなら即座に戻る。そうでなければ `dispatcher.BeginInvoke(..., DispatcherPriority.Normal)` で `Application.Current.Windows.OfType<Window>().ToList()` のスナップショットを作り、各ウィンドウの `Close()` を呼ぶ（反復中に閉じたウィンドウで発生する `InvalidOperationException` は無視する）。この方式なら Win32 のメインウィンドウハンドルに依存せず、`.exe` 起動と `dotnet run` `.csproj` 起動の双方を正常終了できる。

**オプションと検証**

- `LaunchOptions`（`src/Graft.Core/LaunchOptions.cs`）:
  - `public static TimeSpan DefaultShutdownTimeout { get; } = TimeSpan.FromSeconds(5);` を追加する。
  - `public bool GracefulShutdown { get; init; } = true;` を追加する。
  - `public TimeSpan ShutdownTimeout { get; init; } = DefaultShutdownTimeout;` を追加する。
  - `TimeSpan.Zero` または `GracefulShutdown = false` の場合は `shutdown` と `CloseMainWindow` を飛ばし、即座に `TryKill(_process)` を呼ぶ。
- `LaunchOperation`（`src/Graft.Core/Scenario/Operations/Session/LaunchOperation.cs`）に任意の `bool GracefulShutdown = true` と `TimeSpan? ShutdownTimeout = null` を追加する。Scenario JSON の `launch` では `gracefulShutdown`（真偽値）と `shutdownTimeoutSeconds`（`0` 以上かつ `AgentConnection.MaxTimeout.TotalSeconds` 以下の有限数値）に対応し、`ScenarioRunner.ToLaunchOptions` は `launch.ShutdownTimeout ?? LaunchOptions.DefaultShutdownTimeout` を使う。
- MCP `graft_launch`（`GraftAtomicTools.Launch`）に任意の `bool gracefulShutdown = true` と `double? shutdownTimeoutSeconds = null`（省略時は `LaunchOptions.DefaultShutdownTimeout`）を追加する。
- 負値または `AgentConnection.MaxTimeout` 超の終了タイムアウトに対する検証:
  - Core（`Application.LaunchAsync`）: `ArgumentOutOfRangeException` を投げる。
  - Scenario（`ScenarioJson`）: `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げる。
  - MCP（`graft_launch`）: `ToolResults.Error(GraftErrorCodes.ActionFailed, ...)` を返す。
- 既存の内部コンストラクタ `GraftSession(Process, AgentConnection, TimelineOptions)` はシグネチャを変更せず、終了オプション用に新しいオーバーロードを追加する。`tests/Graft.McpServer.Tests/McpExpectScreenshotTests.cs` が `[typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)]` の正確な引数型でリフレクション取得しているためである。

**`GraftSession.DisposeAsync()` の手順**

手順 3 と手順 5 では、`GraftSession.TryKill` と同じように `InvalidOperationException` を捕捉して未起動・未関連付けの `Process` を `true` 扱いにするガード付きヘルパー `TryHasExited(Process process)` を使う。これにより `_connection` 破棄前に `DisposeAsync` が例外を投げる事故を防ぎ、既存テストダブル（`new GraftSession(new Process(), connection)`）をそのまま動かせる。

1. `Interlocked.Exchange(ref _disposed, 1)` でべき等性を確保する。
2. `_timeline` があれば確定処理を実行し、例外は `primary` に記録する。
3. `GracefulShutdown` が `true`、`ShutdownTimeout > TimeSpan.Zero`、かつ `!TryHasExited(_process)` の場合:
   - `ShutdownTimeout` の計測を開始する。
   - 残り時間の範囲で `AgentConnection.ShutdownAsync(...)` を呼び出す。成功したら `shutdownSent = true` とし、失敗やタイムアウトは捕捉して `shutdownSent = false` のままとする。
4. `_connection` を破棄して名前付きパイプを閉じ、`primary` が未設定なら最初の例外を記録する。
5. `GracefulShutdown` が `true`、`ShutdownTimeout > TimeSpan.Zero`、かつ `!TryHasExited(_process)` の場合:
   - `remaining = ShutdownTimeout - stopwatch.Elapsed` を求める。
   - `remaining > TimeSpan.Zero` の場合:
     - `shutdownSent` が `false` なら、ベストエフォートで `_process.CloseMainWindow()` を呼ぶ（ハンドルなしや同時終了の例外は捕捉する）。
     - `remaining` の範囲だけ `WaitForExitAsync` でプロセス終了を非同期待機する（タイムアウト時の `OperationCanceledException` は捕捉し、必ず `finally` へ進める）。
   - `remaining <= TimeSpan.Zero` なら `_process.CloseMainWindow()` を呼ばず、そのまま `finally` へ進む。
6. `finally` で `TryKill(_process)`（終了済みまたは未起動なら何もしない）と `_process.Dispose()` を実行する。
7. `primary` が非 null なら `ExceptionDispatchInfo.Capture(primary).Throw()` で再送出する。

### アイコンボタンの Name 解決（#389）

**`WpfVisualTreeWalker.ResolveName` のフォールバック順**

- `ProtocolVersion.Current` は `1` のままとする。
- `AutomationProperties.GetName(element)`、`Window.Title`、`AccessText`、`TextBlock`、`TextBox`、直接の文字列または `AccessText` の `Header` / `Content`（既定テンプレートで `RecognizesAccessKey=True` のコントロールでの `StripAccessKey` を含む）の既存優先順は変えない。
- 子要素テキストの抽出は `ButtonBase`、`HeaderedContentControl` / `HeaderedItemsControl` のヘッダー、#390 で定める項目コンテナだけに限定する。`Grid`、`StackPanel`、`Window` のようなレイアウトコンテナが配下の無関係なラベルを連結してしまわないようにするためである。`HeaderedContentControl` と `HeaderedItemsControl`（`GroupBox`、`Expander`、`MenuItem`、`TabItem`、`TreeViewItem` など）では `Header` 値またはヘッダープレゼンタ配下だけを読み、本体の `Content` や子 `Items` には降りない。
- `ButtonBase` のフォールバック順:
  1. 空でない `AutomationProperties.GetName(element)`。
  2. 直接の `string` または `AccessText` の `Content`（`StripAccessKey` 適用）。
  3. #390 で定める共通の可視テキスト抽出ヘルパーから得た、ボタン配下の可視 `TextBlock` / `AccessText` テキスト。
  4. 手順 1〜3 が空または空白のみの場合に限り（アイコンのみの `ButtonBase` 限定）、静的な `element.ToolTip` テキスト。対象は `string`、`AccessText`、`TextBlock`、これらを包む `ToolTip`、またはこれらへ展開できる `ContentControl` のみとする。`WpfVisualTreeWalker.ReadToolTipContent` が任意オブジェクトへ `Convert.ToString` を掛けるフォールバックは再利用せず、`PasswordBox`、非表示ビジュアル、オーバーライドされていない `object.ToString()` の CLR 型名（構造体の `ValueType.ToString()` を含む）は除外する。
  5. 空でない `element.Name`。それもなければ `string.Empty`。

**共通の可視テキスト抽出ガード**

#389 と #390 が共有するヘルパーは、次のガードをすべて適用する。

- `Visibility != Visibility.Visible` のビジュアルをスキップし、`Hidden` / `Collapsed` 配下へ降りない。
- `PasswordBox` とその配下すべてをスキップし、`PasswordBox.Password` や内部テンプレート要素を表に出さない。
- `HashSet<DependencyObject>(ReferenceEqualityComparer.Instance)` で訪問済みオブジェクトを記録し、循環を防ぐ。
- 1 要素あたりの走査を深さ上限 `16`、訪問ノード上限 `128` に制限する。
- `AccessText` を読むときは `StripAccessKey` を適用する。
- 空でない各テキスト断片をトリムし、複数ある場合は半角スペース 1 文字（`" "`）で連結する。
- オーバーライドされていない CLR 型名（`System.ValueType.ToString()` を継承する独自 `struct` を含む）は返さない。`ToString()` を呼ぶ前に `type.GetMethod(nameof(object.ToString), BindingFlags.Public | BindingFlags.Instance, binder: null, types: Type.EmptyTypes, modifiers: null)` で得た `method` が `method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)` を満たすか確認する。

### リスト・タブ・ツリー項目の表示テキスト解決（#390）

**共通ヘルパーと呼び出し箇所**

- `ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` は `1` のままとする。
- `Graft.Instrumentation.Wpf` に、#389 のガードを備えた内部の共通可視テキストヘルパーを 1 つ設ける。ドット区切り `DisplayMemberPath` のセグメント走査ロジックは `WpfDataGridCells.FormatComboItem` と共有してよいが、呼び出し側を意図的に更新しない限り、`WpfDataGridCells.FormatComboItem` 既存の DataGrid 挙動（`Convert.ToString` フォールバックを含む）は変えない。
- このヘルパーを次の 4 箇所から呼ぶ。
  - `WpfElementChooser.ResolveItemDisplayName(FrameworkElement? container, object? item)`（`ComboBox`、`ListBox`、`ListView`、その他の `Selector`）
  - `WpfElementChooser.ResolveTabItemKey(TabItem? tabItem, object? item)`（`TabControl`、`TabItem`）
  - `WpfTreeSelector.FindTreeItem(ItemsControl parent, string segment, string path)`（`TreeView`、`TreeViewItem`）
  - `WpfVisualTreeWalker.ResolveName(FrameworkElement element)`（`ListBoxItem`、`ListViewItem`、`ComboBoxItem`、`TabItem`、`TreeViewItem` の各項目コンテナ、および `HeaderedContentControl` / `HeaderedItemsControl` のヘッダー。任意のレイアウトパネルは対象外）。項目コンテナでは `owner` を `ItemsControl.ItemsControlFromItemContainer(element)` で取得し、`owner is not null` の場合に `item` を `owner.ItemContainerGenerator.ItemFromContainer(element)` で取得する。`owner` が null または `item == DependencyProperty.UnsetValue` のときのみ `element.DataContext` へフォールバックする。

**解決の優先順**

項目 `(ItemsControl? owner, FrameworkElement? container, object? item)` に対する解決順は次のとおり。

1. `container` が非 null の場合は空でない `AutomationProperties.GetName(container)`（`container` が null の場合は `AutomationProperties.GetName(item as DependencyObject)`）。
2. `Header`（`TabItem`・`TreeViewItem` を含む `HeaderedContentControl` / `HeaderedItemsControl`）または `Content`（`ListBoxItem`・`ListViewItem`・`ComboBoxItem` を含む `ContentControl`）に直接入った `string` または `AccessText`。既存の `StripAccessKey` 規則を維持する。
3. `owner?.DisplayMemberPath` が非空かつ `item` が非 null の場合。リフレクションでドット区切りプロパティを辿り、得られた非 null 値が `string` または #389 の `ToString()` オーバーライド判定（`method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)`。組み込みプリミティブや列挙型は通し、未オーバーライドの `class` / `struct` の CLR 型名および隠蔽する `new ToString()` メソッドは弾く）を満たすときのみ採用する。途中のプロパティが見つからない場合や値が null の場合は手順 4 へ進む。
4. 実現済み `container` のビジュアルツリーから、#389 のガード（非表示除外、`PasswordBox` 除外、循環防止、深さ上限 `16`、ノード上限 `128`）付きで可視の `TextBlock` / `AccessText` テキストを抽出する。`HeaderedContentControl` と `HeaderedItemsControl` では `Header` / ヘッダープレゼンタ配下のみを走査し、本体の `Content` や子 `Items` を項目の表示名に連結しない。
5. `item as string`、または実行時の型が #389 のオーバーライド判定（`method is not null && method.DeclaringType != typeof(object) && method.DeclaringType != typeof(ValueType) && method.GetBaseDefinition().DeclaringType == typeof(object)`）を満たす場合のみ `item.ToString()`。オーバーライドされていない CLR 型名は返さない。
6. 上記いずれでも得られない場合は `string.Empty`。

**ツリーとセレクタの一致仕様**

- `WpfTreeSelector.FindTreeItem` は、`parent` 配下の兄弟 `TreeViewItem` コンテナに対して次の 2 パスの序数一致を行う。
  1. `AutomationProperties.GetAutomationId(container)` で一致を調べる（`WpfItemContainers.FindUniqueContainer<TreeViewItem>` と同じ契約）。1 件ならそれを返し、2 件以上なら `ElementResolveException(GraftErrorCodes.ElementAmbiguous, ...)` を投げる。
  2. 第 1 パスが 0 件だった場合のみ、共通ヘルパーで解決した表示テキスト（`owner` に `parent`、`item` に `parent.Items[i]` を渡す）で一致を調べる。1 件ならそれを返し、0 件なら `ElementResolveException(GraftErrorCodes.ElementNotFound, ...)`、2 件以上なら `ElementResolveException(GraftErrorCodes.ElementAmbiguous, ...)` を投げる。
- 重複確認中に仮想化コンテナが再利用された場合は、`WpfItemContainers.FindUniqueContainer<TContainer>` と同様に再実現する。
- `ComboBox`、`ListBox`、`ListView`、`TabControl` は引き続き解決済み表示テキストに対する完全一致（ordinal）を使い、0 件で `GraftErrorCodes.ElementNotFound`、同点複数件で `GraftErrorCodes.ElementAmbiguous` を投げる。

### 後続の実装 Issue

1. [#386](https://github.com/YUKIKEDA/Graft/issues/386): ツリー既定上限の `50` / `4000` への引き上げ、`JsonMessageCodec`・`FailureReportJson`・`ToolResults` での `JsonSerializerOptions.MaxDepth = 256` 設定、および `ToolResults.Error` での `new JsonDocumentOptions { MaxDepth = 256 }` 指定（または `SerializeToNode` 利用）。
2. [#387](https://github.com/YUKIKEDA/Graft/issues/387): 切替・呼び出し時のベストエフォート `TryActivateWindow`、ワイヤメソッド `activateWindow` / `getDialogArms`、Core の `ActivateWindowAsync` / `GetPendingDialogArmsAsync` / `ExpectDialogConsumedAsync`、Scenario の `activateWindow`、MCP の `graft_activate_window` / `graft_get_dialog_arms` の追加。
3. [#388](https://github.com/YUKIKEDA/Graft/issues/388): ワイヤメソッド `shutdown`、`LaunchOptions.GracefulShutdown` / `ShutdownTimeout`、Scenario の `launch` フィールド、MCP の `graft_launch` パラメータ、`CloseMainWindow` と `TryKill` フォールバック付き `GraftSession.DisposeAsync()` の追加。
4. [#389](https://github.com/YUKIKEDA/Graft/issues/389): `WpfVisualTreeWalker.ResolveName` における `ButtonBase` の可視子 `TextBlock`/`AccessText` テキスト抽出と、アイコンのみボタン向けの静的 `ToolTip` フォールバックの追加。
5. [#390](https://github.com/YUKIKEDA/Graft/issues/390): `ComboBox`、`ListBox`、`ListView`、`TabControl`、`TreeView`、`getTree` 項目コンテナ間での共通可視テキスト抽出（`DisplayMemberPath`、`DataTemplate` ビジュアル、オーバーライド済みのみの `ToString()`）の追加。

## 15. タイムアウト上書き、セレクタ絞り込み、DataGrid rowWhere、拡張ドラッグの契約

本節では、3 件の操作性改善に関する公開 API、Scenario JSON スキーマ、追加ワイヤ契約、検証規則、WPF 実行仕様を定める。対象は条件ベースのタイムアウト上書き（#399）、シナリオ・MCP のセレクタ絞り込みと仮想化 `DataGrid` の `rowWhere` 指定（#400）、右・中ボタンドラッグおよび同一要素内 DIP・比率ドラッグと修飾キー対応（#401）である。いずれの追加でも `ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` は `1` のままとする。

### シナリオおよび Core のタイムアウト上書き（#399）

**固定時間スリープの禁止**

Graft は Scenario JSON、`Graft.Core`、MCP のいずれにも固定時間の `sleep` / `delay` ステップを追加しない。本契約のタイムアウトはすべて条件付きの待機またはポーリングの上限時間である。

**Scenario JSON ルートの `waitOptions` と優先順位**

- `docs/scenario.schema.json` と `ScenarioJson.AllowedRootProperties` に任意のルートプロパティ `waitOptions` を追加する。
- `waitOptions` は追加プロパティを許さない JSON オブジェクト（`additionalProperties: false`）とし、任意の正の 32 ビット整数フィールド（`1`〜`int.MaxValue`）を受け取る。
  - `actionTimeoutMs`: 操作前待機の既定上限（ミリ秒）。
  - `expectTimeoutMs`: 待機および Expect ポーリングの既定上限（ミリ秒）。
  - `pollIntervalMs`: ツリーポーリング間隔（ミリ秒）。
- パース結果を表す `public sealed record ScenarioWaitOptions(TimeSpan? ActionTimeout = null, TimeSpan? ExpectTimeout = null, TimeSpan? PollInterval = null)` を `Graft.Core.Scenario` に追加し、`ScenarioDocument` に `public ScenarioWaitOptions? WaitOptions { get; init; }` を設ける。
- `McpPathPolicy.CanonicalizeScenario`（`src/Graft.McpServer/Security/McpPathPolicy.cs`）が `ScenarioDocument` を複製するとき、`WaitOptions` を引き継ぐ。
- `ScenarioRunOptions`（`src/Graft.Core/Scenario/ScenarioRunOptions.cs`）に `public WaitOptions? WaitOptions { get; init; }` を追加する。
- `ScenarioRunner` は `LaunchOperation` の完了直後に、解決済みの `WaitOptions` を `holder.Session.WaitOptions` へ設定する。
- 優先順位（高い順）:
  1. ステップ単位の `timeoutMs`（または既存のステップ専用上限: `launch.timeoutSeconds`、`waitForTransient.appearTimeoutMs`、`waitForTransient.disappearTimeoutMs`、`waitForStable.timeoutMs`）。
  2. 非 null の `ScenarioRunOptions.WaitOptions`（呼び出し側の実行時上書き。`ScenarioRunOptions.AppPath` や `ScenarioRunOptions.Environment` と同じ方針）。Scenario JSON ルートの `waitOptions` をオブジェクト単位で丸ごと置き換え、`GraftSession.WaitOptions` や `ElementQuery.WithWaitOptions(WaitOptions)` と同じく、`WaitOptions` 既存の `<= TimeSpan.Zero` フォールバック挙動（`ResolvedActionTimeout`、`ResolvedExpectTimeout`、`ResolvedPollInterval`）を維持する。
  3. Scenario JSON ルートの `waitOptions`（非 null の項目だけ対応する `WaitOptions` 既定値を上書きし、省略項目は `WaitOptions` 既定値を使う）。
  4. `WaitOptions` の既定値（`ActionTimeout = 5s`、`ExpectTimeout = 10s`、`PollInterval = 100ms`）。

**シナリオ操作ごとの `timeoutMs`**

- `public abstract record TimedScenarioOperation(string Action) : ScenarioOperation(Action)` を追加し、init 専用の `public int? TimeoutMs { get; init; }` を定義する。`timeoutMs` を受け取る全リーフ操作は `TimedScenarioOperation` を継承する。ただし `WaitForStableOperation` はすでに位置引数 `int? TimeoutMs = null` を持つため、`CS0108` のメンバー隠蔽を避けて `ScenarioOperation` の直接派生のままとする。この構造により既存の位置レコードコンストラクタ互換を保ちつつ、待機しないステップへ `TimeoutMs` を設定できない型設計とする。
- `ScenarioJson.AllowedStepProperties` と `docs/scenario.schema.json` で任意の `timeoutMs`（正の 32 ビット整数 `1`〜`int.MaxValue`）を許可するステップは次のとおり。
  - 待機ステップ: `waitFor`、`waitForStable`（既存）、`waitForWindow`、`waitForWindowClosed`、`invokeOpeningWindow`（操作前待機と新規ウィンドウ出現待機の双方へ適用）。
  - Expect ステップ: `expectName`、`expectNameContains`、`expectNameMatches`、`expectSelected`、`expectExpanded`、`expectChecked`、`expectEnabled`、`expectVisible`、`expectFocused`、`expectValue`、`expectToolTip`、`expectGone`、`expectCount`、`expectCellText`、`expectScreenshot`（要素ターゲット指定時の出現待機へ適用。ウィンドウ全体指定時はポーリングなしで受理）。
  - 要素操作ステップ: `invoke`、`rightClick`、`doubleClick`、`hover`、`drag`、`clickAt`、`wheel`、`moveHuman`、`clickHuman`、`doubleClickHuman`、`dragHuman`、`wheelHuman`、`setValue`、`toggle`、`sendKeys`、`typeHuman`、`pressKeys`、`paste`、`screenshot`（要素クリップ指定時の出現待機へ適用。ウィンドウ全体指定時はポーリングなしで受理）、`scrollIntoView`、`select`、`selectMany`、`selectMenu`、`selectTree`、`expand`、`collapse`、`highlight`、`dropFiles`、`getCellText`、`setCellValue`、`selectCell`、`selectRow`、`clickColumnHeader`、`addRow`、`deleteSelectedRows`。
- `timeoutMs` を許可しないステップは次のとおり。
  - `launch`（`timeoutSeconds` と `shutdownTimeoutSeconds` を使用）。
  - `waitForTransient`（フェーズ別の `appearTimeoutMs` と `disappearTimeoutMs` を使用）。
  - `group`（論理グループコンテナのみ。タイムアウト上限はリーフステップ側で明示する）。
  - 待機のない即時セッション操作: `clearHighlight`、`expectNoBindingErrors`、`listWindows`、`switchWindow`、`resizeWindow`、`moveWindow`、`setWindowState`、`activateWindow`（#387）、`armOpenFile`、`armOpenFileCancel`、`armSaveFile`、`armSaveFileCancel`、`armOpenFolder`、`armOpenFolderCancel`、`armMessageBox`、`setFixedTime`、`advanceTime`。
- 除外ステップに `timeoutMs` が指定された場合は、`ScenarioJson`（`GraftErrorCodes.ActionFailed`）および `docs/scenario.schema.json` で未知プロパティとして拒否する。コードから直接組み立てた `ScenarioDocument` でも、`ScenarioRunner` が非 null の `ScenarioWaitOptions` 項目で `<= TimeSpan.Zero` または `> TimeSpan.FromMilliseconds(int.MaxValue)` の値と、`TimeoutMs <= 0` の値を `GraftException(GraftErrorCodes.ActionFailed, ...)` で弾く。一方、`ScenarioRunOptions.WaitOptions` は非正の `TimeSpan` 項目で投げず、`WaitOptions` 既存の `<= TimeSpan.Zero` フォールバック挙動（`ResolvedActionTimeout`、`ResolvedExpectTimeout`、`ResolvedPollInterval`）を保つ。
- `McpPathPolicy.CanonicalizeOperations` は `with` 式で操作を複製するため、書き換え対象ステップ（`screenshot`、`expectScreenshot`、`dropFiles`）の `TimeoutMs` は自動で保持される。

**Core の C# API と MCP**

- `SessionContext`（`src/Graft.Core/SessionContext.cs`）に、セッション共有コンポーネントをそのまま引き継ぎつつ `WaitOptions` だけを差し替える内部メソッド `WithWaitOptions(WaitOptions waitOptions)` を追加する。
- `ElementQuery`（`src/Graft.Core/ElementQuery.cs`）に、`_selector` と `_relativeSteps` を保持した新しいインスタンスを返す 2 つのメソッドを追加する。
  - `public ElementQuery WithWaitOptions(WaitOptions waitOptions)`: `waitOptions` が null なら `ArgumentNullException` を投げ、指定の `WaitOptions` を適用した新しい `ElementQuery` を返す。`WaitOptions` 既存の `<= TimeSpan.Zero` フォールバック挙動（`ResolvedActionTimeout`、`ResolvedExpectTimeout`、`ResolvedPollInterval`）をそのまま維持する。
  - `public ElementQuery WithTimeout(TimeSpan timeout)`: `timeout > TimeSpan.Zero && timeout <= AgentConnection.MaxTimeout` を検証し（範囲外は `ArgumentOutOfRangeException`）、現在の `PollInterval`、`RequireStable`、`RequireUnoccluded`、`StableFrames`、`StabilitySampleInterval`、`StabilityTolerance` を保ったまま `ActionTimeout` と `ExpectTimeout` の両方を `timeout` に置き換えた `ElementQuery` を返す。
- 既存の `GraftSession.WaitForWindowAsync` と `GraftSession.WaitForWindowClosedAsync` のシグネチャはバイナリ・ソース互換のため維持し、必須の `TimeSpan timeout` を第 1 引数に置くオーバーロードを追加する。
  - `public Task<WindowInfo> WaitForWindowAsync(TimeSpan timeout, string? title = null, string? automationId = null, bool switchTo = true, CancellationToken cancellationToken = default)`
  - `public Task WaitForWindowClosedAsync(TimeSpan timeout, string? title = null, string? automationId = null, CancellationToken cancellationToken = default)`
  - `timeout > TimeSpan.Zero && timeout <= AgentConnection.MaxTimeout` を検証し、範囲外は `ArgumentOutOfRangeException` を投げる。必須の `TimeSpan` を先頭に置くことで、`WaitForWindowAsync(title: "Dialog")` のような既存呼び出しでの C# オーバーロード解決の曖昧さを防ぎつつ、`WaitForWindowAsync(TimeSpan.FromSeconds(20), title: "Dialog")` と `WaitForWindowAsync(title: "Dialog", timeout: TimeSpan.FromSeconds(20))` の双方をそのまま書ける。
- MCP の `graft_run_scenario`（`src/Graft.McpServer/Tools/GraftRunScenarioTool.cs`）は、`ScenarioJson` と `ScenarioRunner` を通じてルート `waitOptions` とステップ `timeoutMs` を自動で反映する。

### シナリオ・MCP のセレクタ絞り込みと仮想化 DataGrid の rowWhere（#400）

**パート A: シナリオ JSON と MCP における汎用セレクタ絞り込み**

- `ProtocolVersion.Current` は `1` のままとし、ワイヤ上の `SelectorQuery` / `ElementTargetParams` は平坦な構造を維持する（Q144）。Core が `getTree` 上で絞り込み・階層解決を行い、一致したノードを `ElementQuery.TargetFor` と `ElementQuery.ResolveDragDestination` で平坦なワイヤフィールドへ変換する。
- `Selector`（`src/Graft.Core/Selectors/Selector.cs`）を次のように拡張する。
  - `Has`（`Selector?`）と `HasText`（`string?`）から `[JsonIgnore]` を外す。
  - `public Selector? Child { get; init; }`（直接の子要素への絞り込み。`ElementQuery.Child` と同じ意味）を追加する。
  - `public Selector? Descendant { get; init; }`（一致した要素の配下にある真の子孫への絞り込み。`ListBoxItem` や `DataGridRow` と内部コントロールの間に `Border`、`ContentPresenter`、`Grid` が挟まる WPF テンプレートに対応する）を追加する。
  - `public const int MaxNestingDepth = 8;` を追加する。
  - `internal bool HasFilter => Has is not null || HasText is not null || Child is not null || Descendant is not null;` へ更新し、`WithNth` と `Filter` でも `Child` と `Descendant` を保持する。
- `ElementQuery` に `public ElementQuery Descendant(Selector selector)` を追加する（`DescendantStep(Selector)` と `FailureReportRelativeStep` の `kind: "descendant"` を含む）。
- `FailureReportSelector`（`src/Graft.Core/Diagnostics/FailureReportSelector.cs`）に任意の `Child`（`[JsonPropertyName("child")]`）と `Descendant`（`[JsonPropertyName("descendant")]`）を追加し、`FromSelector` / `ToSelector` で写像する。
- `TreeSelector`（`src/Graft.Core/Selectors/TreeSelector.cs`）の検証と評価規則は次のとおり。
  - トップレベル、`Has`、Scenario JSON、MCP で指定する各 `Selector` ノードは、`SelectorScoring` で `SelectorWeights.Threshold` に到達できるよう、基本一致条件（`AutomationId`、`Name`、`ControlType`、`NearAutomationId`）を少なくとも 1 つ必要とする（C# の `ElementQuery.Child` 向け `ValidateRelativeSelector` は引き続き `Nth` のみも許可する）。
  - 非 null の `HasText` は空文字・空白のみを禁止し、自身または子孫の `Name` か `Value` に対する序数部分一致で判定する。
  - 同一の `Selector` オブジェクト上で `Child` と `Descendant` を同時に指定できない。両方指定された場合、Core / MCP は `GraftErrorCodes.SelectorInvalid`、`ScenarioJson` は `GraftErrorCodes.ActionFailed` で拒否する。
  - `Has`、`Child`、`Descendant` をまたぐ総入れ子深さは `Selector.MaxNestingDepth`（`8`。ルートが深さ `0`、1 段潜るごとに `+1`）を上限とする。`8` を超える場合は Core / MCP で `GraftErrorCodes.SelectorInvalid`、`ScenarioJson` で `GraftErrorCodes.ActionFailed` とする。
  - `Selector` の評価順は次のとおり。外側の基本条件・`Has`・`HasText`・`Nth` を評価して候補親集合 `parents` を求め、`Child` があれば `ResolveChildren` で直接の子へ絞り込み、`Descendant` があれば `parent.Children` サブツリー（`parent` 自身は除外）に対して `FindBestTies` で真の子孫へ絞り込む。入れ子になった `Child`/`Descendant` も再帰的に適用し、結果はツリー順で重複排除する。
  - `SelectorHealer.TryGetAutoHeal` は `failedSelector.HasFilter` が `true` のとき引き続き `false` を返し、関係条件を勝手に緩めない。
- スクリーンショット注釈の境界:
  - 同一フレーム計測用の `screenshot.targets` は平坦な `SelectorQuery` としてワイヤ送信されるため、`ScreenshotTargetRegistry.Validate`（`src/Graft.Core/Scenario/ScreenshotTargetRegistry.cs`）は引き続き `selector.HasFilter`（`Has`、`HasText`、`Child`、`Descendant` のすべて）を拒否する。
  - `screenshot` / `expectScreenshot` のクリップ対象（トップレベルの `target`）は Core 側で `getTree` 解決してから平坦なワイヤクエリを送るため、絞り込み付き `Selector` をそのまま使える。
- Scenario JSON（`docs/scenario.schema.json`、`ScenarioJson`、`ScenarioSchemaSyncTests`）:
  - `$defs.target` を非 `[JsonIgnore]` な `Selector` の全 9 プロパティ（`automationId`、`name`、`controlType`、`nearAutomationId`、`nth`、`has`、`hasText`、`child`、`descendant`）へ拡張し、`has`・`child`・`descendant` は `#/$defs/target` を参照させ、`not: { required: ["child", "descendant"] }` を加える。これにより `ScenarioSchemaSyncTests.ParserAllowlists_MatchSchema` との一致を保つ。
  - 平坦な 5 フィールドだけの `$defs.wireTarget` を追加し、`screenshot.annotations[]` の `target`・`from`・`to` から参照する。`ScenarioJson.CompileScreenshotAnnotation` と `McpScreenshotAnnotationHelper` でも注釈内の絞り込みセレクタを拒否する。
- MCP（`Graft.McpServer`）:
  - `ModelContextProtocol` 2.2.0（`McpServerTool.Create`）は再帰的な `Selector` 型を妥当な JSON Pointer `$ref` 付きスキーマへ出力することを確認済みである。既存の `Selector? target` / `Selector? to` シグネチャのまま、各原子的 MCP ツールで `has`、`hasText`、`child`、`descendant` が有効になる。
  - `McpSelectors.RequireObject`（`src/Graft.McpServer/Tools/McpSelectors.cs`）で `Has`、`HasText`、`Child`、`Descendant`、`child` と `descendant` の排他、非空白 `HasText`、`Selector.MaxNestingDepth` を再帰検証し（違反時は `GraftErrorCodes.SelectorInvalid`）、`McpSelectors.ToSummary` にも設定済みフィールドを含める。
  - `McpSelectorsTests.Selector_JsonSerialization_OmitsCoreOnlyFilters` は Q171 のシリアライズ仕様を検証するテストへ更新し、ワイヤ用 `SelectorQuery` が平坦なまま残ることも確認する。

**パート B: 仮想化 `DataGrid` のテキスト条件による行指定**

- `Graft.Protocol` に `DataGridRowMatchModes` を追加する。
  - `public const string Exact = "exact";`（既定。`StringComparison.Ordinal` の完全一致）。
  - `public const string Contains = "contains";`（`StringComparison.Ordinal` の部分一致）。
  - `public static IReadOnlyList<string> All { get; }` と `public static bool IsValid(string? value)` を設ける。
  - `value` は `"exact"` では空文字 `""` を許容し、`"contains"` では空でない文字列（`value.Length > 0`）を必須とする。
- 追加ワイヤ DTO（`ProtocolVersion.Current` は `1` のまま）:
  - `DataGridRowWhereParams`（`Graft.Protocol.Messages`）を追加する（`[JsonPropertyName("columnKey")] string? ColumnKey`、`[JsonPropertyName("value")] string? Value`、`[JsonPropertyName("match")] string? Match`）。
  - `SelectRowParams`（`src/Graft.Protocol/Messages/SelectRowParams.cs`）に任意の `[JsonPropertyName("match")] public string? Match { get; init; }` を追加する。
  - `CellParams`（`src/Graft.Protocol/Messages/CellParams.cs`、`getCellText`・`setCellValue`・`selectCell` で共有）に任意の `[JsonPropertyName("rowWhere")] public DataGridRowWhereParams? RowWhere { get; init; }` を追加する。
- ワイヤ解析（`src/Graft.Instrumentation/Pipe/RequestParamsReader.cs`）:
  - `ReadSelectRow`: 任意の `match`（既定 `"exact"`）を検証し、未知のモードまたは `"contains"` 時の空 `value` を `InvalidParamsException`（`GraftErrorCodes.SelectorInvalid`）で拒否する。
  - `ReadCellCore`: `params.row` と `params.rowWhere` の排他（どちらか一方のみ必須。両方指定または両方省略は `InvalidParamsException` → `GraftErrorCodes.SelectorInvalid`）を検証する。`rowWhere` 指定時は非空白の `columnKey`、非 null の `value`（`"contains"` 時は非空）、妥当な `match` を確認する。`column` と `columnKey` の排他検証は従来どおりとする。
- Instrumentation 契約（`#if GRAFT_TEST`）と後方互換:
  - `Graft.Instrumentation.Actions` に `public sealed record DataGridRowCondition(string ColumnKey, string Value, string MatchMode = DataGridRowMatchModes.Exact)` を追加する。
  - 既存のテストダブル（`tests/Graft.Instrumentation.Tests/Support/RecordingServices.cs` の `CellFake`、`GridFake`）を無修正でコンパイルできるよう、既定実装付きインタフェースメソッドを追加する。
    - `IDataGridOperator.SelectRow(ElementSelector selector, string columnKey, string value, string matchMode)`（`"exact"` は既存の 3 引数 `SelectRow` へ委譲し、それ以外は `ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる）。
    - `IDataGridOperator.SelectCell(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)`（既定では `ActionFailed` を投げる）。
    - `IElementCellAccessor.GetCellText(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)`（既定では `ActionFailed` を投げる）。
    - `IElementCellAccessor.SetCellValue(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey, string value)`（既定では `ActionFailed` を投げる）。
  - `AgentPipeDispatch.cs` で `selectRow` の `matchMode` と、`getCellText`・`setCellValue`・`selectCell` の `row` / `rowWhere` 分岐を接続する。
- WPF の仮想化対応行解決（`Graft.Instrumentation.Wpf`）:
  - `WpfDataGridCells.ResolveRowByCondition(DataGrid dataGrid, string columnKey, string value, string matchMode)` と `WpfDataGridCells.ReadCellDisplayText(DataGridColumn column, FrameworkElement content)` を抽出し、`WpfDataGridOperator`（`SelectRow`、`SelectCell`）と `WpfDataGridCellAccessor`（`GetCellText`、`SetCellValue`）で共有する。
    1. `matchColumnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column: null, columnKey)` で対象列を解決する。
    2. `0 .. dataGrid.Items.Count - 1` を走査し、`CollectionView.NewItemPlaceholder` をスキップする。
    3. 各行をスクロール・実現し（`WpfElementScroller.ScrollListItem`、`dataGrid.ScrollIntoView(item, matchColumn)`、`UpdateLayout`、`WpfDispatch.Idle`）、`ReadCellDisplayText` で表示テキスト（`Text`・`CheckBox`・`ComboBox`・`Hyperlink`・`Template` 各列に対応）を読む。
    4. `StringComparison.Ordinal` で比較する（`"exact"` は `Equals`、`"contains"` は `Contains`）。
    5. 0 件なら `ElementActionException(GraftErrorCodes.ElementNotFound, ...)`、2 件以上なら `ElementActionException(GraftErrorCodes.ElementAmbiguous, ...)` を投げ、1 件のときだけ一意な行インデックスを返して後続の行・セル操作へ進む。
  - `WpfDataGridCellAccessor.GetCellText` に `ListView`（`GridView`）かつ `rowWhere` が渡された場合は `ElementActionException(GraftErrorCodes.ActionFailed, "rowWhere requires a DataGrid (got ListView).")` を投げる。
- Core の C# API（`Graft.Core`）:
  - `namespace Graft.Core` に公開レコード `public sealed record DataGridRowCondition(string ColumnKey, string Value, string Match = DataGridRowMatchModes.Exact)` を追加し、Core 入口で検証する（空白 `ColumnKey` や `"contains"` 時の空 `Value` は `ArgumentException`、null の `rowWhere`/`Value` は `ArgumentNullException`、未知の `Match` は `ArgumentOutOfRangeException`）。
  - 既存の `AgentConnection` / `ElementQuery` の DataGrid シグネチャはすべて維持し、次のオーバーロードを追加する。
    - `SelectRowAsync(string columnKey, string value, string match, CancellationToken cancellationToken = default)`（および対応する `AgentConnection` オーバーロード）。
    - `DataGridRowCondition rowWhere` と `int column` または `string columnKey` を受け取る `GetCellTextAsync`、`SetCellValueAsync`（`bool redact` の有無両方）、`SelectCellAsync`、`ExpectCellTextAsync`。
  - `rowWhere` を使う `ElementQuery.ExpectCellTextAsync`（`src/Graft.Core/ElementQuery.DataGrid.cs`）のポーリングにおける再試行と即時失敗の区分は次のとおり。
    - `ExpectTimeout` まで再試行するエラー（期限切れ時は `GraftErrorCodes.ActionTimeout`）: `GraftErrorCodes.ElementNotFound`。未検出ごとにキャッシュ済み `host = null` へ戻して再探索する。対象は、ホスト要素の未出現または再描画、`rowWhere` に一致する行の未出現（`ResolveRowByCondition` の 0 件）、未出現の `columnKey`、範囲外の `column` である。`WpfDataGridCells.ResolveColumnIndex` は後方互換と、データ到着後に列が生成される `AutoGenerateColumns` のため引き続き `GraftErrorCodes.ElementNotFound` を返し、Core 側でワイヤのエラー文字列照合は行わない。
    - 即座に失敗させるエラー（ポーリングの catch で握り潰さず、`ex.Report is null` のときは `CreateFailureAsync` で失敗レポートを添付する）: `rowWhere` 経路の `getCellText` が返す `GraftErrorCodes.ActionFailed`、および `GraftErrorCodes.ElementAmbiguous`、`GraftErrorCodes.SelectorInvalid`、`GraftErrorCodes.ElementNotActionable`。`ActionFailed` を即時失敗とすることで、`ListView` への `rowWhere` 指定、`DataGrid` 以外の対象、非対応の `DataGridColumn` 派生型、`rowWhere` 未実装のバックエンドが `GraftErrorCodes.ActionTimeout` になるのを防ぐ。従来の行インデックス版 `ExpectCellTextAsync(int row, ...)` は既存の catch 挙動を維持する。
    - タイムアウト時の不一致: セル読取に成功したうえで `ExpectTimeout` までテキストが異なる場合は、期待値と実測値を添えて `GraftErrorCodes.ExpectFailed` を投げる。
- Scenario JSON（`v: 1`）と MCP（`Graft.McpServer`）:
  - `docs/scenario.schema.json` に `$defs.rowWhere`（必須の非空文字列 `columnKey`、必須文字列 `value`、任意の `match` 列挙 `["exact", "contains"]`）を追加する。
  - `selectRow` に任意の `match` を追加し、`SelectRowOperation` に `string Match = DataGridRowMatchModes.Exact` を足す。
  - `getCellText`、`setCellValue`、`selectCell`、`expectCellText` に任意の `rowWhere` を追加し（スキーマの `oneOf`、`ScenarioJson`、`ScenarioRunner.ValidateOperationsCore` で `row` と `rowWhere` の排他を強制）、`GetCellTextOperation`、`SetCellValueOperation`、`SelectCellOperation`、`ExpectCellTextOperation` を `int? Row` と任意の `DataGridRowCondition? RowWhere = null` へ拡張する。
  - `GraftAtomicTools.DataGrid.cs` を拡張する。
    - `graft_select_row`: 任意の `string match = DataGridRowMatchModes.Exact` を追加する。
    - `graft_get_cell_text`、`graft_set_cell_value`、`graft_select_cell`、`graft_expect_cell_text`: `row` を任意（`int? row = null`）にし、任意の `DataGridRowWhereParams? rowWhere = null` を追加する（`row` と `rowWhere` の排他違反は `GraftErrorCodes.SelectorInvalid`）。C# の省略可能引数規則を満たすため、必須の `string value`（`SetCellValue`）と `string text`（`ExpectCellText`）を `row` より前へ移し、`tests/Graft.McpServer.Tests/McpAtomicToolsErrorTests.cs` と `tests/Graft.McpServer.Tests/McpSecretRedactionTests.cs` の直接呼び出しを合わせて更新する。

### 拡張ドラッグ: ボタン種別、同一要素内 DIP/比率座標、修飾キー（#401）

**プロトコル型と追加ワイヤフィールド**

- `ProtocolVersion.Current` と `ScenarioDocument.CurrentVersion` は `1` のままとする。
- `MouseButtons`（`src/Graft.Protocol/MouseButtons.cs`）を拡張する。
  - `public const string Middle = "middle";` を追加する。
  - `public static IReadOnlyList<string> All { get; } = [Left, Right, Middle];` と `public static bool IsValid(string? value)` を追加する。
  - `RequestParamsReader.ReadClickHuman`、`AgentConnection.ClickHumanAsync`、`ElementQuery.ClickHumanAsync`、`ScenarioJson.CompileClickHuman`、`docs/scenario.schema.json`、`ScenarioSchemaSyncTests`、`GraftAtomicTools.ClickHuman` の検証も揃え、`"middle"` が `clickHuman`、`drag`、`dragHuman` のすべてで一貫して使えるようにする。
- `Graft.Protocol` に `DragPointOrigins` を追加する。
  - `Center = "center"`（既定）、`TopLeft = "topLeft"`、`Ratio = "ratio"`、`All`、`IsValid(string?)`。
- `src/Graft.Protocol/KeyChordParser.cs` に `KeyChordParser.NormalizeModifiers(IReadOnlyList<string>? modifiers)` を追加する。
  - `null` または空リストには空リストを返す。
  - `"Control"`、`"Ctrl"`（`"Control"` へ正規化する別名）、`"Shift"`、`"Alt"` を大文字小文字非区別で受理する。
  - null / 空白要素、未知の修飾キー（Q135 で除外済みの `"Win"` や `"Meta"` を含む）、正規化後の重複（`["Ctrl", "Control"]` や `["Shift", "shift"]` など）には `ArgumentException` を投げる。
- `DragParams`（`src/Graft.Protocol/Messages/DragParams.cs`）と `DragHumanParams`（`src/Graft.Protocol/Messages/DragHumanParams.cs`）に次の任意フィールドを追加する。
  - `button`（`string?`）: `"left"`（既定）、`"right"`、`"middle"`。
  - `modifiers`（`IReadOnlyList<string>?`）: 正規名または別名の修飾キー配列。
  - `origin`（`string?`）: `"center"`（既定）、`"topLeft"`、`"ratio"`。
  - `fromOffsetX`、`fromOffsetY`、`toOffsetX`、`toOffsetY`（`double?`）。
- ワイヤ上の同一要素内ドラッグ: 宛先フィールド（`toAutomationId`、`toName`、`toControlType`、`toNearAutomationId`、`toNth`、`toRuntimeId`）をすべて任意とする。宛先フィールドが 1 つも指定されていない場合、エージェントは解決済みの開始要素をそのまま終了要素として扱う。基本の宛先条件（`toAutomationId`、`toName`、`toControlType`、`toNearAutomationId`）なしで `toNth` または `toRuntimeId` を指定した場合は `InvalidParamsException`（`GraftErrorCodes.SelectorInvalid`）を投げる。

**座標検証と層ごとのエラー写像**

- 指定されたすべての座標（`fromOffsetX`、`fromOffsetY`、`toOffsetX`、`toOffsetY`）は有限値（`double.IsFinite`）でなければならない。
- `origin`（省略時は `"center"`）ごとの規則:
  - `"center"`: 任意の部分集合を指定でき、省略された軸は要素のクリック可能点または可視中心からの DIP オフセット `0.0` とみなす。
  - `"topLeft"`: `fromOffsetX` と `fromOffsetY` はどちらか一方を指定したら両方必須かつ `>= 0.0` とする（`toOffsetX` と `toOffsetY` も同じ）。片側の両方が省略された場合は、その要素の既定のクリック可能点または可視中心を使う。
  - `"ratio"`: `fromOffsetX` と `fromOffsetY` はどちらか一方を指定したら両方必須かつ `[0.0, 1.0]` の閉区間内とする（`toOffsetX` と `toOffsetY` も同じ）。片側の両方が省略された場合は、その要素の既定のクリック可能点または可視中心を使う。
- 層ごとのエラー写像:
  - ワイヤ（`RequestParamsReader.ReadDrag` / `ReadDragHuman`）: 基本の宛先条件を欠く孤立 `toNth` および孤立 `toRuntimeId` は `InvalidParamsException`（`selector.invalid`）。不正な `button`・`modifiers`・`origin`、非有限または範囲外の座標、`topLeft`/`ratio` の片軸のみ指定は `ElementActionException(GraftErrorCodes.ActionFailed, ...)` とする（`ReadClickAt`・`ReadClickHuman` と統一）。
  - Core（`ElementQuery` / `AgentConnection`）: `ArgumentException` または `ArgumentOutOfRangeException`。
  - Scenario（`ScenarioJson` / `ScenarioRunner`）: `GraftException(GraftErrorCodes.ActionFailed, ...)`。
  - MCP（`graft_drag` / `graft_drag_human` / `graft_click_human`）: `ToolResults.Error(GraftErrorCodes.ActionFailed, ...)`。

**入力注入、確実なキー解放、WPF 座標変換**

- `NativeMethods`（`src/Graft.Instrumentation/Input/NativeMethods.cs`）に `MouseEventFMiddleDown = 0x0020` と `MouseEventFMiddleUp = 0x0040` を追加する。
- `KeyChordVirtualKeys`（`src/Graft.Instrumentation/Input/KeyChordVirtualKeys.cs`）に、`"Control"`→`VkControl`、`"Shift"`→`VkShift`、`"Alt"`→`VkMenu` へ変換する `ResolveModifiers(IReadOnlyList<string> modifiers)` を追加する。
- `InputInjector`（`src/Graft.Instrumentation/Input/InputInjector.cs`）:
  - `ResolveButtonFlags` に `MouseButtons.Middle` を追加する。
  - `DragCore` と `DragHumanCore` を拡張し（既存の公開 `Drag` / `DragHuman` シグネチャは左ボタン・修飾キーなしとして委譲を維持）、手順 1 を `try` の外で実行したうえで、手順 2〜6 を単一の `try { ... } finally { ... }` ブロック内に収める。
    1. カーソルを開始点へ移動する（`MoveTo` または開始軌道の `MoveHumanCore`）。
    2. `try` 内で修飾キーの仮想キーを順に押下し、注入に成功した分だけ `pressedModCount` を進める。これにより後続の修飾キー押下やマウスボタン押下で `SendInput` が失敗しても、押下済み修飾キー数を保持したまま `finally` へ入る。
    3. 指定マウスボタンを押下（`downFlag`）し、`buttonDownSent = true` とする。
    4. 終了点へ移動する（`DragCore` の 30 ms 待機、または `DragHumanCore` の `holdMs` とイージング軌道）。
    5. マウスボタンを解放（`upFlag`）し、`buttonDownSent = false` とする。
    6. 修飾キーを逆順（LIFO）で解放し、注入に成功するたびに `pressedModCount` をデクリメントする（全件成功で `0` になる）。
    7. `finally` で、`buttonDownSent` が `true` のままならマウスボタン解放をベストエフォートで送り、続けて残っている `pressedModCount` 分の修飾キー解放を逆順（`i = pressedModCount - 1` から `0` まで）でベストエフォート送信する。各解放呼び出しは個別の `try/catch` で囲み、元の例外や `Agent.ShutdownToken` によるキャンセルを覆い隠さない。
- `IElementInvoker`（`src/Graft.Instrumentation/Actions/IElementInvoker.cs`）:
  - `DragPointSpec(double X, double Y, string Origin = DragPointOrigins.Center)` と `DragActionOptions(string Button = MouseButtons.Left, IReadOnlyList<string>? Modifiers = null, DragPointSpec? FromPoint = null, DragPointSpec? ToPoint = null)`（`#if GRAFT_TEST`）を追加する。
  - 既定実装付きメソッド `Drag(ElementSelector from, ElementSelector? to, DragActionOptions options)` と `DragHuman(ElementSelector from, ElementSelector? to, HumanMouseMotion motion, int moveDurationMs, int holdMs, DragActionOptions options)` を追加する。既定実装は通常の左ボタン・要素間ドラッグを既存の 2 引数 `Drag` / 5 引数 `DragHuman` へ委譲し、拡張オプション付き呼び出しでは `ElementActionException(GraftErrorCodes.ActionFailed, ...)` を投げる。これにより `RecordingElementInvoker`、`AsyncOnlyInvoker`、`SyncOnlyInvoker`、`FakeElementInvoker` は無修正のままコンパイル・通過する。
- `WpfInputInjection`（`src/Graft.Instrumentation.Wpf/WpfInputInjection.cs`）と `WpfElementInvoker`:
  - `to` が `null` の場合は解決済みの開始要素をそのまま終了要素（`toElement = fromElement`）とし、`EnsureVisibleViewportRect` を 1 回だけ実行した（`allowScroll: true`）うえで、開始点・終了点の双方を同じ可視矩形に対して計算する。
  - `origin` ごとの座標計算:
    - `"center"`: 既存の `ResolveClickScreenPoint(element, offsetX, offsetY)`（クリック可能点または可視中心 + DIP オフセット）を使う。
    - `"topLeft"`: `element.ActualWidth > 0 && element.ActualHeight > 0` を要求し（空なら `GraftErrorCodes.ActionFailed`）、`new Point(x, y)` を `element.PointToScreen(...)` で変換し、`IsPointWithinVisibleRect(rootVisual, visibleRect, targetPoint)` で可視クリップ領域内であることを検証する（範囲外は `GraftErrorCodes.ElementNotActionable`）。
    - `"ratio"`: `element.ActualWidth > 0 && element.ActualHeight > 0` を要求し、`localX = Math.Min(x * element.ActualWidth, Math.Max(0.0, element.ActualWidth - (1.0 / dpi.DpiScaleX)))`、`localY = Math.Min(y * element.ActualHeight, Math.Max(0.0, element.ActualHeight - (1.0 / dpi.DpiScaleY)))` を計算する。これにより内側の比率を正確に写像しつつ、`1.0` が要素外側の隣接 1 ピクセルへはみ出さず最後の内側物理ピクセルへ収まる。`element.PointToScreen(...)` 変換後に `IsPointWithinVisibleRect` を検証する（クリップ外は `GraftErrorCodes.ElementNotActionable`）。

**Core・シナリオ・MCP の公開面**

- `Graft.Core` に `DragOptions` を追加する。

```csharp
public sealed record DragOptions
{
    public static DragOptions Default { get; } = new();
    public string Button { get; init; } = MouseButtons.Left;
    public IReadOnlyList<string>? Modifiers { get; init; }
    public string Origin { get; init; } = DragPointOrigins.Center;
    public double? FromOffsetX { get; init; }
    public double? FromOffsetY { get; init; }
    public double? ToOffsetX { get; init; }
    public double? ToOffsetY { get; init; }

    public static DragOptions ByCenterOffset(double fromOffsetX, double fromOffsetY, double toOffsetX, double toOffsetY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
    public static DragOptions ByTopLeft(double fromX, double fromY, double toX, double toY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
    public static DragOptions ByRatio(double fromX, double fromY, double toX, double toY, string button = MouseButtons.Left, IReadOnlyList<string>? modifiers = null);
}
```

- 既存の `AgentConnection` / `ElementQuery` の `DragAsync`・`DragHumanAsync` シグネチャはすべて維持し、曖昧さのないオーバーロードを追加する。
  - 同一要素内ドラッグ:
    - `ElementQuery.DragAsync(DragOptions options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
  - オプション付き要素間ドラッグ:
    - `ElementQuery.DragAsync(string toAutomationId, DragOptions? options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragAsync(Selector to, DragOptions? options, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(string toAutomationId, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
    - `ElementQuery.DragHumanAsync(Selector to, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`
  - 対応する `AgentConnection.DragAsync(SelectorQuery target, SelectorQuery? to, DragOptions? options, CancellationToken cancellationToken = default)` と `DragHumanAsync(SelectorQuery target, SelectorQuery? to, int durationMs, DragOptions? dragOptions, int moveDurationMs = 0, int holdMs = 30, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)`（および `AgentConnection.SelectorOverloads.cs` の `string` 短縮版）を追加する。
- Scenario JSON（`docs/scenario.schema.json`、`ScenarioJson`、`ScenarioRunner`）:
  - `drag` と `dragHuman` で `to` / `toAutomationId` を任意にし（指定時の排他は維持。両方省略時は開始要素を対象とする）、任意の `button`、`modifiers`、`origin`、`fromOffsetX`、`fromOffsetY`、`toOffsetX`、`toOffsetY` を追加する。
  - `DragOperation` と `DragHumanOperation` を後方互換で拡張し（`Selector? To = null` と既定値付き任意パラメータ）、`ScenarioSchemaSyncTests` で `clickHuman`、`drag`、`dragHuman` の `button` 列挙が `MouseButtons.All` と一致することを検証する。
- MCP（`GraftAtomicTools.Actions.cs`、`GraftAtomicTools.MouseHuman.cs`）:
  - `graft_drag` と `graft_drag_human` で `toAutomationId` / `to` を任意にし（`McpSelectors.RequireSide` に並べて `McpSelectors.OptionalSide` を追加）、任意の `button`、`modifiers`、`origin`、`fromOffsetX`、`fromOffsetY`、`toOffsetX`、`toOffsetY` を公開する。
  - `graft_click_human` も `"left"`・`"right"` に加えて `"middle"` を受け付ける。

### 後続の実装 Issue

1. [#399](https://github.com/YUKIKEDA/Graft/issues/399): Scenario JSON ルート `waitOptions`（`ScenarioWaitOptions`）、`ScenarioRunOptions.WaitOptions`、ステップ単位の `timeoutMs`（`TimedScenarioOperation`）、`ElementQuery.WithWaitOptions` / `WithTimeout`、`GraftSession.WaitForWindowAsync` / `WaitForWindowClosedAsync` タイムアウトオーバーロードの追加。
2. [#400](https://github.com/YUKIKEDA/Graft/issues/400): Scenario JSON・MCP の `target` への `has`・`hasText`・`child`・`descendant` 公開（ワイヤ `SelectorQuery` は平坦維持、スクリーンショット注釈はワイヤ専用）、および Protocol・WPF・Core・Scenario JSON・MCP への仮想化 `DataGrid` `selectRow.match` / `rowWhere` の追加。
3. [#401](https://github.com/YUKIKEDA/Graft/issues/401): `MouseButtons.Middle`（`clickHuman` と統一）、`DragPointOrigins`（`"center"`・`"topLeft"`・`"ratio"`）、同一要素内ドラッグ、`KeyChordParser.NormalizeModifiers`、`InputInjector` の `finally` 解放保証、`IElementInvoker` 既定実装付きメソッド、`DragOptions`、Scenario JSON・MCP ドラッグ拡張の追加。

## 16. 注釈の枠線配置、ターゲット指定、切り抜き、外側余白、スタイル、厳格自動配置の契約

本節では、ドキュメント注釈機能の 4 件の拡張に関する公開 API、幾何計算規則、純粋マネージド画像処理パイプライン、JSON スキーマ、追加ワイヤフィールド、非重畳自動配置契約を定める。対象はハイライト枠線配置とターゲット指定の統一（#406）、純粋マネージド実装による切り抜きと外側キャンバス余白（#407）、文字列バッジラベル・吹き出しバリアント・詳細スタイル設定（#408）、自動リーフ UI 障害物取得を伴う厳格な非重畳自動配置（#409）である。いずれの追加でも `ProtocolVersion.Current`、`ScenarioDocument.CurrentVersion`、`SidecarDocument.CurrentVersion` はすべて `1` のままとし、固定キャプチャ `dpi`（#381）、ステップ単位の `timeoutMs`（#399）、注釈のワイヤ専用セレクタ制約（`$defs.wireTarget`、#400）との整合を保つ。

### ハイライト枠線配置と複数要素・ピクセル矩形ターゲットの統一（#406）

**ハイライト枠線配置とオフセット**

- `Graft.Docs` に `public enum HighlightBorderPlacement` を追加し、`Center`（`"center"`、既定）、`Inside`（`"inside"`）、`Outside`（`"outside"`）を定義する。
- `AnnotationTheme`（`src/Graft.Docs/AnnotationTheme.cs`）に任意の既定値プロパティを追加する（小文字 JSON 文字列として `JsonIgnoreCondition.WhenWritingNull` で出力し、未知文字列は `SidecarJson.Deserialize` で拒否する）。
  - `HighlightBorderPlacement? HighlightBorderPlacement { get; init; }`（`null` は `HighlightBorderPlacement.Center`）。
  - `double? HighlightBorderOffsetPx { get; init; }`（`null` は `0.0`）。
- 注釈個別の任意上書きとして、`AnnotationSpec` に `BorderPlacement`・`BorderOffsetPx`、`SidecarAnnotation` に `borderPlacement`・`borderOffsetPx`（null 時省略）、`ScreenshotAnnotationSpec` に init 専用の `BorderPlacement`・`BorderOffsetPx`、`McpScreenshotAnnotation` にも対応フィールドを追加する。
- 検証: `BorderOffsetPx` は有限かつ非負（`double.IsFinite(v) && v >= 0.0`）とする。不正な配置種別またはオフセットは、`Graft.Docs` では `ArgumentOutOfRangeException`、`ScenarioJson`・`DocsScenarioAnnotationWriter`・MCP `graft_screenshot` では `GraftException(GraftErrorCodes.ActionFailed, ...)` で拒否する。
- `Graft.Docs` 内に内部ヘルパー `HighlightGeometry.Compute(PixelRect target, double strokeWidth, double cornerRadius, HighlightBorderPlacement placement, double offsetPx)` を設け（既存の `InternalsVisibleTo` 経由で `Graft.Docs.Skia` と共有）、`SvgRenderer` と `SkiaAnnotationRenderer` で同一の幾何計算を行う。SVG `<rect>` と Skia `DrawRoundRect` はどちらも矩形パスを中心として線を描画するため、ターゲット矩形 `(x, y, w, h)`、線幅 `sw > 0`、角丸半径 `r >= 0`、オフセット `d >= 0` に対する計算式は次のとおりとする。
  - `Center`: 外側へ `delta = d` 広げる。パス矩形は `(x - d, y - d, w + 2d, h + 2d)`、角丸は `r > 0 ? r + d : 0`、外枠占有矩形は `(x - d - sw/2, y - d - sw/2, w + 2d + sw, h + 2d + sw)` とする。`d = 0` のときは従来描画と完全に一致する。
  - `Outside`: 枠線の内縁をターゲットから距離 `d` だけ外側に置き、ターゲットのピクセルを 1 ピクセルも覆わない。パス中心線を `delta = d + sw/2` だけ広げ、パス矩形を `(x - delta, y - delta, w + 2*delta, h + 2*delta)`、角丸を `r > 0 ? r + delta : 0`、外枠占有矩形を `(x - d - sw, y - d - sw, w + 2*(d + sw), h + 2*(d + sw))` とする。
  - `Inside`: 枠線の外縁をターゲットから距離 `d` だけ内側に置き、ターゲット外へはみ出させない。有効内部寸法を `availW = w - 2d`、`availH = h - 2d` とし、`availW <= 0 || availH <= 0` なら描画をスキップする。`availW <= sw || availH <= sw` なら角丸 `Math.Max(0, r - d)` で `(x + d, y + d, availW, availH)` を枠線色で塗りつぶす。それ以外は `(x + d + sw/2, y + d + sw/2, availW - sw, availH - sw)` に角丸 `Math.Max(0, r - d - sw/2)` で線を描画する。外枠占有矩形は `(x, y, w, h)` のままとなる。
- `SkiaAnnotationRenderer.DrawHighlights` では、描画前にターゲット矩形をクランプする処理を改め、`HighlightGeometry.Compute` の計算後にキャンバスクリップへ委ねる。これにより `Outside` 枠線が SVG と `<= 1 px` の精度で一致する。
- スポットライトくり抜き（`spotlight: true`）は従来どおりターゲット矩形 `(x, y, w, h)`（角丸 `cornerRadius`）を切り抜き、ハイライト枠線自体は暗転レイヤーの上から描いて鮮明さを保つ。

**統一ターゲット指定: 単一要素、複数要素の結合矩形、明示ピクセル矩形**

- `Graft.Core` に `public readonly record struct ScreenshotRect(int X, int Y, int Width, int Height)` を追加する（`X >= 0`、`Y >= 0`、`Width > 0`、`Height > 0`）。明示ピクセル矩形は `ScreenshotElementBounds`・`SidecarBounds`・`ScreenshotMaskRegion` と同じく、キャプチャ済み PNG 左上を原点 `(0, 0)` とするピクセル座標で表す。
- すべての注釈ターゲット指定枠は次の 3 形式からちょうど 1 つを受け取る。
  1. 単一要素: `automationId` または `target`（ワイヤ専用セレクタ、排他）。
  2. 複数要素の結合矩形: `targets`（1 件以上のワイヤ専用セレクタ配列）。各要素を `ScreenshotTargetRegistry` で重複排除して登録し、同一 UI ディスパッチャフレームで原子的に計測する。注釈矩形は全構成要素のバウンディングボックスを包含する最小結合矩形（64 ビット演算による `minX`、`minY`、`maxRight - minX`、`maxBottom - minY`）とする。構成要素のいずれかが `Screenshot.Bounds` に欠落している場合は部分的な結合を行わず即座に失敗させる。
  3. 明示ピクセル矩形: `rect: { x, y, width, height }`。キャプチャ座標空間での検証時に `X >= 0 && Y >= 0 && Width > 0 && Height > 0 && (long)X + Width <= capturedWidth && (long)Y + Height <= capturedHeight` を確認し、範囲外なら `Graft.Docs` で `ArgumentOutOfRangeException`、シナリオ・MCP で `GraftException(GraftErrorCodes.ActionFailed, ...)` を投げる。
- 排他規則:
  - 矢印以外の注釈（`highlight`、`callout`、`badge`、`redact`）: `automationId`、`target`、`targets`、`rect` のうちちょうど 1 つ。
  - `arrow` 注釈: 始点側は `fromAutomationId`、`from`、`fromTargets`、`fromRect` のうちちょうど 1 つ、終点側は `toAutomationId`、`to`、`toTargets`、`toRect` のうちちょうど 1 つとし、始点と終点は独立に組み合わせられる。
- ワイヤセレクタ境界（Q171 と整合）: `targets`、`fromTargets`、`toTargets` の各要素は `ScreenshotTargetRegistry.Validate` を通して検証し、Core 専用の `Has`・`HasText`・`Child`・`Descendant` フィルタを拒否する。`docs/scenario.schema.json` では `#/$defs/wireTarget`（#400 反映前は平坦なワイヤセレクタ定義）を参照する。

**Core・Docs・サイドカー・シナリオ・MCP の契約**

- `AnnotationSpec`（`src/Graft.Docs/AnnotationTypes.cs`）: 既存の `TargetId`、`FromTargetId`、`ToTargetId` を維持しつつ、任意の `IReadOnlyList<string>? TargetIds`、`ScreenshotRect? Rect`、`IReadOnlyList<string>? FromTargetIds`、`ScreenshotRect? FromRect`、`IReadOnlyList<string>? ToTargetIds`、`ScreenshotRect? ToRect`、`HighlightBorderPlacement? BorderPlacement`、`double? BorderOffsetPx` を追加する。
- `AnnotatedScreenshot`: 単一ターゲット、`TargetIds` の結合矩形、明示 `Rect` を統一解決する `PixelRect ResolveBounds(AnnotationSpec)`（および `arrow` の始点・終点ヘルパー）を追加する。`Bounds` 配列には個別要素の計測結果だけを保持し、結合用の擬似エントリは混入させない。SVG の `data-graft-target` 属性には `TargetId`、カンマ連結の `TargetIds`、または `$"{r.X},{r.Y},{r.Width},{r.Height}"` を出力する。
- `SidecarAnnotation`（`v: 1` 追加）: 既存の `targetId`、`fromTargetId`、`toTargetId` を維持し、任意の `targetIds`、`rect`、`fromTargetIds`、`fromRect`、`toTargetIds`、`toRect`、`borderPlacement`、`borderOffsetPx` を追加する（すべて null 時省略）。単一ターゲットのみの既存サイドカー JSON 出力は変わらない。
- C# 流暢 API（`Graft.Docs`）:
  - `AnnotatedScreenshotBuilder` と `SessionScreenshotAnnotator` の既存メソッドシグネチャはすべて変更せず残す。
  - `HighlightOptions`（`bool Spotlight = false`、`HighlightBorderPlacement? BorderPlacement = null`、`double? BorderOffsetPx = null`。#408 で `AnnotationStyle? Style` を追加）を導入する。
  - `Arrow` の 3x3 オーバーロード爆発を防ぐため、`AnnotatedScreenshotBuilder` 向けに `AnnotationTarget`（`FromId(string)`、`Union(IReadOnlyList<string>)`、`Union(params string[])`、`FromRect(ScreenshotRect)`）、`SessionScreenshotAnnotator` 向けに `CaptureTarget`（`FromAutomationId(string)`、`FromSelector(Selector)`、`Union(IReadOnlyList<Selector>)`、`Union(params string[])`、`FromRect(ScreenshotRect)`）を追加し、`Highlight`、`Callout`、`NumberedStep`、`Arrow`、`Redact` のすべてで単一・結合・ピクセル矩形指定を揃える。
- `ScreenshotAnnotationSpec`（`src/Graft.Core/Scenario/ScreenshotAnnotationSpec.cs`）: 既存の 9 引数位置コンストラクタを保ったまま、init 専用の `Targets`、`Rect`、`FromTargets`、`FromRect`、`ToTargets`、`ToRect`、`BorderPlacement`、`BorderOffsetPx` を追加する。
- `IScenarioAnnotationWriter`（`src/Graft.Core/Scenario/IScenarioAnnotationWriter.cs`）: `Graft.Core.Scenario` に `ScenarioAnnotationTargets` と `ScenarioScreenshotTargetMap` を追加し、既存辞書版へ委譲する既定実装付きメソッド `WriteAsync(Screenshot, ScreenshotOperation, string, string?, ScenarioScreenshotTargetMap, CancellationToken)` を追加する。`ScenarioRunner` は `ScenarioScreenshotTargetMap` 版を呼び出し、`DocsScenarioAnnotationWriter` は双方を実装するため、既存のカスタムライターは無修正でコンパイルできる。
- Scenario JSON（`docs/scenario.schema.json`、`ScenarioJson`、`ScenarioSchemaSyncTests`）および MCP（`McpScreenshotAnnotation`、`McpScreenshotAnnotationHelper`、`GraftAtomicTools.Screenshot`）: `$defs.pixelRect` を追加し、`$defs.screenshotAnnotation` へ `targets`・`rect`・`fromTargets`・`fromRect`・`toTargets`・`toRect` および `highlight.{borderPlacement, borderOffsetPx}` を加え、JSON Schema の `oneOf` と C# 検証の両方で排他規則を強制する。

### 純粋マネージド実装によるスクリーンショット切り抜きと外側キャンバス余白（#407）

**`SkiaSharp` 非依存の不変条件と決定的な処理順序**

- **`Graft.Core` と `Graft.Docs` は `SkiaSharp` やネイティブ画像パッケージを一切参照しない。**
- すべての切り抜きと外側余白処理は、既存の純粋マネージド `Graft.Core.Imaging.PngCodec`（`src/Graft.Core/Imaging/PngCodec.cs`、`InternalsVisibleTo` により `Graft.Docs` から利用可能）で実装する。寸法上限 `PngCodec.MaxDimension`（1 辺 `16_384` px）と総ピクセル上限 `PngCodec.MaxTotalPixels`（`67_108_864L`、RGBA32 で `256 MiB`、`WpfScreenshotProvider` と同じ安全上限）をそのまま適用する。
- 注釈または画像変換を行うスクリーンショットは次の 4 段階で必ず順番に実行する。
  1. **キャプチャ**: エージェントが 1 回の UI ディスパッチャフレームで PNG バイト列と原子的ピクセル座標 `Bounds`（#409 の任意 `Obstacles` を含む）を取得する。既存の `Target` クリップ、`PaddingPx`、`Background`、`Dpi`（#381）をそのまま尊重する。
  2. **切り抜き（`crop`）**: キャプチャ済み PNG ピクセル座標上で `(cropX, cropY, cropW, cropH)` を解決し、`PngCodec.Decode` でデコードした RGBA32 バッファから対象領域を切り出す。
  3. **外側キャンバス余白（`canvasPadding` + `canvasBackground`）**: 出力寸法 `outW = cropW + padLeft + padRight`、`outH = cropH + padTop + padBottom` を算出し、寸法・総ピクセル上限を検証する。出力バッファを解析済みの `canvasBackground`（既定 `"transparent"` = RGBA `(0, 0, 0, 0)`）で塗りつぶし、切り抜き済み RGBA32 ピクセルを `(padLeft, padTop)` へ Porter-Duff `source-over` で合成して（`canvasBackground` のアルファが `0`、または元ピクセルのアルファが `255` の場合は無加工コピーの高速経路）、`PngCodec.EncodeRgba` で再エンコードする。
  4. **座標平行移動・配置・描画**: `Bounds`、明示注釈 `ScreenshotRect`、障害物矩形をすべて `(-cropX + padLeft, -cropY + padTop)` だけ平行移動し、変換後の単一 `Screenshot` に対してレイアウト計算と全出力（`png`、リンクまたは埋め込み `svg`、`bakedPng`、サイドカー `.graft.json`）を行う。
- **無変換高速経路**: `crop` が `null` かつ `canvasPadding` が `null` または全辺 `0`（`CanvasPadding.IsZero`）のときは、`PngCodec.Decode` と `PngCodec.EncodeRgba` を呼ばず元の `Screenshot.PngBytes` をそのまま保持する。再エンコード負荷を避けつつ、`Graft.Docs.Tests` の既存スタブ PNG テストもそのまま動作する。

**切り抜き仕様（`ScreenshotCropSpec`）**

`Graft.Core` に `public sealed record ScreenshotCropSpec` を追加し、次の排他な 3 モードを提供する。

1. **明示ピクセル矩形**（`{ "x": int, "y": int, "width": int, "height": int }`）: `x >= 0`、`y >= 0`、`width >= 1`、`height >= 1`。`[0, capturedWidth] x [0, capturedHeight]` の範囲内に収まることを必須とし、範囲外なら即座に失敗させる（`Graft.Docs` は `ArgumentOutOfRangeException`、シナリオ・MCP は `GraftException(GraftErrorCodes.ActionFailed, ...)`）。
2. **要素結合切り抜き**（`{ "targets": [...], "paddingPx"?: int }`）: `targets` は 1 件以上のワイヤ専用 `Selector` 配列（`ScreenshotTargetRegistry.Validate` で検証し、スキーマでは `$defs.wireTarget` を参照）、`paddingPx` は任意の非負整数（既定 `0`）。全ターゲットの結合矩形を 64 ビット演算で四辺へ `paddingPx` 広げ、`[0, capturedWidth] x [0, capturedHeight]` へクランプする。いずれかのターゲットが `Bounds` に欠落している場合やクランプ結果が空になる場合は即座に失敗させる。
3. **注釈自動切り抜き**（`{ "mode": "annotations", "paddingPx"?: int }`）: `paddingPx` は任意の非負整数（既定 `0`）。1 件以上の注釈を必須とし、注釈が空または省略されている場合は拒否する。全注釈の解決済みターゲット矩形（単一ターゲット、複数結合、明示矩形、`arrow` の始点・終点、および `Outside` またはオフセット付き `Center` ハイライトの外枠占有矩形を含む）を包含する最小矩形を算出し、`paddingPx` を加えてキャプチャ画像範囲へクランプする。

- 切り抜き後の座標変換エラー規則:
  - いずれかの注釈が参照するターゲットまたは明示 `Rect` が切り抜き矩形と一切交差しない場合は、即座に失敗させる（`Graft.Docs` は `ArgumentOutOfRangeException`、シナリオ・MCP は `GraftException(GraftErrorCodes.ActionFailed, ...)`）。部分的に交差する場合は切り抜き矩形へクランプしてから `(padLeft, padTop)` を加算する。
  - 注釈から参照されていない `Bounds` や自動取得された UI 障害物（#409）は、切り抜き範囲外なら除外し、部分交差なら `[padLeft, padLeft + cropW] x [padTop, padTop + cropH]` へクランプする。

**外側キャンバス余白（`CanvasPadding` と `canvasBackground`）**

- `Graft.Core` に `public readonly record struct CanvasPadding(int Top, int Right, int Bottom, int Left)` を追加し、`Zero`、`Uniform(int all)`、`IsZero` を設ける。四辺はいずれも `>= 0` とする。
- Scenario JSON と MCP の `canvasPadding` は、非負整数（四辺均等）または `{ "top"?: int, "right"?: int, "bottom"?: int, "left"?: int }` オブジェクト（`additionalProperties: false`、省略辺は `0`）を受け付ける。
- `canvasBackground` は任意の CSS 色文字列（既定 `"transparent"`）とする。共通 CSS 色パーサ（`"transparent"`、`#RGB`、`#RGBA`、`#RRGGBB`、`#RRGGBBAA`、`rgb(...)`、`rgba(...)`）で検証し、不正文字列は拒否する（Core / Docs は `ArgumentException`、シナリオ・MCP は `GraftException(GraftErrorCodes.ActionFailed, ...)`）。

**Core・Docs・サイドカー・シナリオ・MCP の統合**

- `AnnotatedScreenshotBuilder`: `WithCrop(ScreenshotRect)`、`WithCropTargets(IReadOnlyList<string>, int paddingPx = 0)`、`WithCropToAnnotations(int paddingPx = 0)`、`WithCanvasPadding(CanvasPadding, string? canvasBackground = null)`（および均等 `int padding` オーバーロード）を追加する。切り抜きと余白変換は `Build()` 内で実行し、`AnnotatedScreenshot.Screenshot`、`Bounds`、`ToSvg`、`ToSidecar`、`RenderBakedPng` がすべて変換後の画像と座標を参照するようにする。
- `SessionScreenshotAnnotator`: `WithCrop(ScreenshotCropSpec)`（および `ScreenshotRect`・`IReadOnlyList<Selector>`・`WithCropToAnnotations` ヘルパー）と `WithCanvasPadding(CanvasPadding, string? canvasBackground = null)` を追加する。`crop.targets` のセレクタも同じ `ScreenshotTargetRegistry` に登録し、同一フレームで計測する。
- `ScreenshotOperation`: init 専用の `ScreenshotCropSpec? Crop`、`CanvasPadding? CanvasPadding`、`string? CanvasBackground` を追加する。`McpPathPolicy.CanonicalizeScenario` は `with` 複製によってこれらを自動で保持する。
- `ScenarioRunner` と `DocsScenarioAnnotationWriter`:
  - 注釈なしの通常 `format: "png"` ステップでも、`crop`（矩形または要素）や非ゼロ `canvasPadding` を Skia なしで実行できる。`annotations` が空の `crop.mode == "annotations"` は `GraftErrorCodes.ActionFailed` で拒否する。
  - `ScenarioScreenshotTargetMap.CropTargetIds` を追加し、`ScenarioRunner.BuildScreenshotCaptureOptions` で `crop.targets` を原子的に登録する。
- サイドカー JSON（`v: 1` 追加）: `SidecarImage` の `pixelWidth` と `pixelHeight` は変換後の最終サイズを記録し、任意フィールドとして `Crop`（`ScreenshotRect?`）、`CanvasPadding`（`CanvasPadding?`）、`CanvasBackground`（`string?`、非ゼロ `CanvasPadding` 時のみ出力）を追加する（いずれも null 時省略）。
- MCP `graft_screenshot`: 任意の `crop`、`canvasPadding`、`canvasBackground` パラメータを追加し、JSON ツール応答の `width`、`height`、`pixelWidth`、`pixelHeight`、`byteLength`、`bounds` には**切り抜き・余白適用後の最終値**を返す（`DocsScenarioAnnotationWriter` から変換後の `Screenshot` を取得できるようにし、`GraftAtomicTools.Screenshot` が変換前の寸法や座標を返さないようにする）。

### 文字列バッジラベル、吹き出しバリアント、詳細スタイル設定（#408）

**枝番および文字列バッジラベル**

- `AnnotationSpec`、`SidecarAnnotation`、`ScreenshotAnnotationSpec`、`McpScreenshotAnnotation`、`AnnotatedScreenshotBuilder.NumberedStep`、`SessionScreenshotAnnotator.NumberedStep` の既存整数 `Step`（`>= 1`）互換を維持する。
- `badge` でも既存の `Label`（`string?`）を再利用し、`"7-1"`、`"1-a"`、`"A-2"` のような非空白文字列を受け付ける。
- 排他規則: すべての `badge` は **`step` と `label` のどちらか一方のみ** を必須とする。両方指定、両方省略、空文字・空白のみ・XML 制御文字を含む `label` は拒否する（`Graft.Docs` は `ArgumentException`、シナリオ・MCP は `GraftException(GraftErrorCodes.ActionFailed, ...)`）。
- `AnnotatedScreenshotBuilder` と `SessionScreenshotAnnotator` に、単一・結合・ピクセル矩形ターゲットおよび任意の `AnnotationStyle? style = null` を受け取る `Badge(..., string label, ...)` オーバーロードを追加する。
- `SvgRenderer` と `SkiaAnnotationRenderer` で共有する円形／ピル描画規則:
  - 文字数は `StringInfo.LengthInTextElements` で数え、テキスト幅は共通推定器（幅広 CJK 文字係数 `1.05 * fontSize`、太字係数 `1.06` を考慮）で算出する。
  - 直径 `diameter = 2 * badgeRadius`、左右パディング `hPad = Math.Max(8.0, badgeRadius * 0.65)`（`style.Padding` 指定時はその水平余白）とする。
  - `textElementCount <= 2` かつ `estimatedTextWidth + (2 * 4.0) <= diameter` のときは半径 `badgeRadius` の**円形**で描画し、`"1"`〜`"99"` の既存表現を維持する。
  - `textElementCount >= 3` または `estimatedTextWidth + (2 * 4.0) > diameter` のときは高さ `diameter`、角丸半径 `badgeRadius`、幅 `Math.Max(diameter + hPad, estimatedTextWidth + (2 * hPad))` の**横長ピル（角丸矩形）**として描画し、`"7-1"` や `"100"`、全角ラベルのはみ出しを防ぐ。

**吹き出しスタイルバリアント（`CalloutStyle`）**

- `Graft.Docs` に `public enum CalloutStyle` を追加する。
  - `Leader`（`"leader"`、既定）: ターゲット上のアンカー `(AnchorX, AnchorY)` から角丸矩形へ直線の引き出し線を結ぶ既存スタイル。
  - `Speech`（`"speech"`）: 角丸矩形本体と `(AnchorX, AnchorY)` へ向かう三角の尻尾を 1 本の閉じた連続パス（SVG `<path>` / Skia `SKPath`）として結合し、本体と尻尾の境界に継ぎ目の線を出さず塗りつぶしと外枠線を描く。尻尾の底辺幅は `Math.Min(16.0, sideLength * 0.35)` とし、角丸を避けた `[cornerRadius + 2.0, sideLength - cornerRadius - 2.0]` の範囲内に収める。
  - `Tag`（`"tag"`）: 既定パディングを詰めた小型ラベルボックス（`(4, 8, 4, 8)`）のターゲット側辺に短い三角ポインタ（高さ `6 px`、底辺 `10 px`）を 1 本の閉パスで一体描画し、長い引き出し線を持たないスタイル。
  - `Plain`（`"plain"`）: 引き出し線もポインタも描かない角丸ボックスのみのスタイル。
- `AnnotationTheme.CalloutStyle`（`CalloutStyle?`、既定 `Leader`）と注釈個別の `AnnotationSpec.CalloutStyle`（`CalloutStyle?`）の双方で設定でき、Scenario JSON・サイドカー `.graft.json`・MCP `graft_screenshot` では小文字プロパティ `"calloutStyle"`（`"leader"`、`"speech"`、`"tag"`、`"plain"`）として扱う。

**テーマおよび注釈個別のスタイル設定（`AnnotationStyle`、`AnnotationPadding`、`AnnotationTheme`）**

- `Graft.Docs` に `public readonly record struct AnnotationPadding(double Top, double Right, double Bottom, double Left)` を追加する（有限非負の四辺と `Uniform(double all)`）。Scenario JSON と MCP では非負数値または `{ "top"?: number, "right"?: number, "bottom"?: number, "left"?: number }`（`additionalProperties: false`、省略辺は `0`）を受け付ける。
- `Graft.Docs` に全項目 null 許容の `public sealed record AnnotationStyle` を追加する（null / 省略項目は `AnnotationTheme` を継承）。
  - `BorderColor`（`string?`、CSS 色）: ハイライト枠線、吹き出し枠線と引き出し線、矢印の線と矢頭、バッジ外周リングに適用。
  - `StrokeWidth`（`double?`、有限 `> 0`）: 枠線、引き出し線、矢印、バッジリングの線幅に適用。
  - `FillColor`（`string?`、`"transparent"`・`"none"`・`rgba(...)`・`#RRGGBBAA` を含む CSS 色）: ハイライトの任意半透明塗り（既定 `"none"`）、吹き出し背景、バッジ背景、および Solid 墨消し色（Skia の破壊的 Solid 墨消しでは不透明化）に適用。
  - `TextColor`（`string?`、CSS 色）: 吹き出し文字、バッジ文字、矢印ラベル文字に適用。
  - `FontSize`（`double?`、有限 `> 0`）: 吹き出し（既定 `14.0`）、バッジ（既定 `Math.Max(11.0, badgeRadius * 1.05)`）、矢印ラベル（既定 `13.0`）に適用。
  - `FontWeight`（`string?`）: `"normal"`、`"bold"`、または `100`〜`900` の整数（JSON では文字列 `"normal"` / `"bold"` / `"100"`〜`"900"` または整数 `100`〜`900` を受け付け、正規化文字列へ統一）。範囲外・不正値は拒否する。
  - `Padding`（`AnnotationPadding?`）: 吹き出しボックスおよびバッジピルの内側余白に適用。
  - `CornerRadius`（`double?`、有限 `>= 0`）: ハイライトおよび吹き出しの角丸半径に適用。
- `AnnotationTheme`（`src/Graft.Docs/AnnotationTheme.cs`）へ任意プロパティを追加する（すべて `WhenWritingNull` とし、`AnnotationTheme.Default` の既存 JSON 出力を変えない）。
  - `HighlightFillColor`（`string?`、既定 `null` / 塗りなし）、`CalloutStyle`（`CalloutStyle?`、既定 `Leader`）、`CalloutBorderColor`（`string?`、省略時は `AccentColor`）、`CalloutFontSize`（`double?`、既定 `14.0`）、`CalloutFontWeight`（`string?`、既定 `"normal"`）、`CalloutPadding`（`AnnotationPadding?`、既定は `(8, 10, 8, 10)`、`Tag` は `(4, 8, 4, 8)`）、`BadgeFillColor`（`string?`、省略時は `AccentColor`）、`BadgeBorderColor`（`string?`、省略時は `BadgeTextColor`）、`BadgeFontSize`（`double?`）、`BadgeFontWeight`（`string?`、既定 `"bold"`）、`ArrowFontSize`（`double?`、既定 `13.0`）、`ArrowFontWeight`（`string?`、既定 `"normal"`）。
- トークン解決の優先順位: 注釈個別の `AnnotationStyle.*` > 種別別の `AnnotationTheme.*` > 共通の `AnnotationTheme.*`（`AccentColor`、`StrokeWidth`、`CornerRadius`）> 組み込み既定値。
- **SVG と Skia の描画一致**:
  - `Graft.Docs` に共通の CSS 色パーサ `AnnotationColorParser` を置き（`Graft.Docs.Skia` と共有）、`"transparent"`、`"none"`、`#RGB`、`#RGBA`、`#RRGGBB`、`#RRGGBBAA`、`rgb(...)`、`rgba(...)` を統一解析し、不正色文字列を双方のレンダラで同じ規則により拒否する。
  - `FontWeight` は SVG の `font-weight` へそのまま出力し、Skia では `new SKFontStyle(numericWeight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)`（`"normal"` = `400`、`"bold"` = `700`）へ写像する。`SKTypeface.FromFamilyName(fontFamily, fontStyle)` と CJK / Unicode フォールバック用の `SKFontManager.Default.MatchCharacter(fontFamily, fontStyle, null, rune.Value)` の双方に同じ `SKFontStyle` を渡し、日本語ラベルの太字指定も忠実に描画する。
  - `Speech`・`Tag` のパス生成およびバッジピル寸法計算を `Graft.Docs` の共通ロジックに集約し、`SvgRenderer` と `SkiaAnnotationRenderer` の幾何座標を一致させる。
- **Core・サイドカー・シナリオ・MCP への公開**:
  - `Graft.Core` が `Graft.Docs` に依存しないよう、`Graft.Core.Scenario` にシナリオ用 DTO（`ScreenshotPaddingSpec`、`ScreenshotAnnotationStyleSpec`、`ScreenshotThemeSpec`）を置く。
  - `ScreenshotOperation` に init 専用の `Theme`（`ScreenshotThemeSpec?`）、`ScreenshotAnnotationSpec` に init 専用の `CalloutStyle`（`string?`）と `Style`（`ScreenshotAnnotationStyleSpec?`）を追加する。
  - `SidecarAnnotation` に任意の `calloutStyle` と `style` を追加する（`v: 1` 追加）。
  - `docs/scenario.schema.json`、`ScenarioJson`、`DocsScenarioAnnotationWriter`、`McpScreenshotAnnotation`、`McpScreenshotAnnotationHelper`、MCP `graft_screenshot` に `theme`、`calloutStyle`、バッジの `label`、注釈個別の `style` を公開する。

### 自動リーフ UI 障害物取得を伴う厳格な非重畳自動配置（#409）

**同一フレームでの自動リーフ UI 障害物取得（Protocol `v: 1` 追加）**

- ワイヤ DTO（`src/Graft.Protocol/Messages/`、`ProtocolVersion.Current` は `1` のまま）:
  - `ScreenshotParams`: 任意の `[JsonPropertyName("includeObstacles")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? IncludeObstacles { get; set; }`（省略時は `false`）を追加する。
  - `ScreenshotResult`: 任意の `[JsonPropertyName("obstacles")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<ScreenshotElementBounds>? Obstacles { get; init; }`（null または空時は省略）を追加する。
- エージェント（`src/Graft.Instrumentation/`）:
  - `ScreenshotOptions`（`#if GRAFT_TEST`）に `public bool IncludeObstacles { get; init; }` を追加する。
  - `RequestParamsReader.ReadScreenshotOptions` で `parsed.IncludeObstacles == true` を伝播し、`ScreenshotOptions.Default` への短絡判定にも組み込む。
- WPF（`src/Graft.Instrumentation.Wpf/WpfScreenshotProvider.cs`）:
  - `options.IncludeObstacles` が `true` のとき、`RenderTargetBitmap.Render` および `bounds` と**完全に同一の UI ディスパッチャフレーム**内でリーフ UI 障害物を収集し、`EffectiveDpi`（#381 の固定 `Dpi` 上書きを含む）、要素クリップ、`Composite` 合成と同一の座標変換（`MapDipBoundsToOutput` / `MapScreenRectToOutput`）を通す。
  - 決定的な `CollectLeafObstacles` フィルタ規則:
    1. キャプチャ対象のルートビジュアルツリー（ウィンドウおよび `Composite` 対象の開いたオーバーレイ、またはクリップ対象要素配下）を `ReferenceEqualityComparer` の循環ガード付きで走査する。
    2. `Visibility != Visibility.Visible`、`Opacity <= 0`、`ActualWidth <= 0`、`ActualHeight <= 0` のサブツリーはスキップする。`PasswordBox.Password` は一切読まない（入力欄が吹き出しで隠れないよう外接矩形だけを障害物として記録する）。
    3. 対話コントロール（`ButtonBase`、`TextBoxBase`、`PasswordBox`、`ComboBox`、`DatePicker`、`Calendar`、`Slider`、`ProgressBar`、`MenuItem`、`TabItem`、`ListBoxItem`、`ListViewItem`、`TreeViewItem`、`DataGridCell`、`DataGridColumnHeader`）を障害物として採用し、原子的なリーフコントロール（`ButtonBase`、`TextBoxBase`、`PasswordBox`、`ComboBox`、`DatePicker`、`Slider`、`ProgressBar`、`DataGridCell`）の内部テンプレート部品へは降りない。
    4. 採用済みの原子的祖先コントロールに含まれない可視表示リーフ要素として、`TextBlock`、`AccessText`、`Label`、`Image`、および塗りまたは線を持つ `System.Windows.Shapes.Shape` を採用する。
    5. レイアウト・装飾・コンテナ系要素（`Window`、`Page`、`UserControl`、`Panel` 派生クラス（`Grid`、`StackPanel`、`DockPanel`、`WrapPanel`、`Canvas`、`VirtualizingPanel`）、`Border`、`Decorator`、`Viewbox`、`AdornerDecorator`、`ContentPresenter`、`ItemsPresenter`、`ScrollViewer`、`ScrollContentPresenter`、`GridSplitter`、`GroupBox`、`Expander`、`ItemsControl` コンテナ（`ListBox`、`ListView`、`TreeView`、`TabControl`、`Menu`、`ToolBar`、`StatusBar`、`DataGrid`）、汎用 `ContentControl`）は障害物として出力せず、子要素の走査だけを継続する。
    6. 写像後の面積が出力キャンバス全体の `50%` 以上を占める背景要素（背景画像や全面矩形など）は除外し、余白全体が障害物で埋まる事態を防ぐ。
    7. 出力ビューポート外または `1x1` px 未満の要素を除外し、同一の `(X, Y, Width, Height)` 矩形を重複排除したうえで、ビジュアルツリーの前順走査で上限 `MaxObstacles = 512` 件までに決定的に制限する。
- Core（`src/Graft.Core/`）:
  - `ScreenshotCaptureOptions` に `public bool IncludeObstacles { get; init; }` を追加し、`AgentConnection.ScreenshotCoreAsync` でワイヤ送信する（`hasOptions` 判定にも含める）。
  - `Screenshot` に `public IReadOnlyList<ScreenshotElementBounds> Obstacles { get; }` と後方互換のコンストラクタオーバーロード（既存の 4 引数・9 引数コンストラクタを維持）を追加する。`GraftSession.ScreenshotAsync` と `ElementQuery.ScreenshotAsync` で `meta.Obstacles` を渡す。
  - 注釈なしの通常 `GraftSession.ScreenshotAsync()` では `IncludeObstacles = false` のままとし、既存キャプチャへ追加負荷やペイロード増を与えない。

**障害物集合と明示 `Avoid` API**

- 自動取得されたリーフ UI 障害物に加えて、呼び出し側が保護したい領域・要素を指定できる `Avoid` API を設ける。
  - `AnnotatedScreenshotBuilder`: `Avoid(string targetOrAutomationId)`、`Avoid(ScreenshotRect rect)`。
  - `SessionScreenshotAnnotator`: `Avoid(string automationId)`、`Avoid(Selector selector)`、`Avoid(ScreenshotRect rect)`、および `WithAutoObstacles(bool enabled = true)`。
  - `ScreenshotOperation`、Scenario JSON（`screenshot.avoid`、`screenshot.autoObstacles`）、MCP `graft_screenshot`（`avoid`、`autoObstacles`）: `avoid` は `$defs.wireTarget` または `$defs.pixelRect` の配列を受け付け、`autoObstacles` は `annotations` に `callout` または `badge` が 1 件以上含まれるとき既定 `true`、それ以外は `false` とする。
- `SessionScreenshotAnnotator` と `ScenarioRunner.BuildScreenshotCaptureOptions` は、`autoObstacles` が `true` に解決されたとき自動で `ScreenshotCaptureOptions.IncludeObstacles = true` を設定する。
- 自動取得および明示 `Avoid` 障害物は、すべて #407 の `crop`・`canvasPadding` 座標変換（`(-cropX + padLeft, -cropY + padTop)`）を通して変換する。
- 吹き出しとバッジの配置時に参照する障害物集合は次の 7 種である。
  1. 座標変換済みの自動取得リーフ UI 障害物。
  2. 座標変換済みの明示 `Avoid` 障害物。
  3. すべての注釈ターゲット矩形（単一・結合・明示 `Rect`。自身のターゲットも含め、吹き出しやバッジが自身のターゲットを覆わないようにする）。
  4. #406 の全ハイライト外枠占有矩形（`Outside` 枠線、`BorderOffsetPx`、`StrokeWidth` を含む）。
  5. すべての `redact` 矩形。
  6. すべての `arrow` 軸の通過帯。巨大な斜め外接矩形ではなく、太らせた線分 `(x1, y1, x2, y2, halfWidth = (strokeWidth / 2.0) + 2.0)` と矩形の厳密交差判定で扱い、矢印に任意のラベルがある場合はそのラベル矩形も加える。
  7. 配置済みのすべての `badge` 外接矩形（外周リング線幅を含む）および配置済みのすべての `callout` ボックス矩形（枠線幅とポインタ余白を含む）。

**統一された決定的な複数候補配置（`CalloutLayoutEngine.ComputeLayout`）**

- `CalloutLayoutEngine.ComputeLayout(AnnotatedScreenshot document)` を追加し、すべての `badge` と `callout` の配置結果を保持する不変の `AnnotationLayoutPlan` を返す。`SvgRenderer` と `SkiaAnnotationRenderer` の双方が `ComputeLayout` を共有し、SVG と焼き込み PNG の配置を完全に一致させる。
- 配置順序: ターゲット近傍に収まりやすい `badge` を先に宣言順で配置し、続いて `callout` を宣言順で配置する。配置が完了したバッジと吹き出しは即座に障害物集合へ加え、後続注釈との重なりを防ぐ。
- アンカー基準矩形: バッジや吹き出しのターゲットに `Outside` またはオフセット付き `Center` ハイライトが設定されている場合、アンカー点と候補の離隔距離はそのハイライト外枠占有矩形から起算し、枠線と重ならない位置から始める。
- 有効候補の判定基準:
  1. キャンバス内側 `[edgeMargin, canvasWidth - edgeMargin] x [edgeMargin, canvasHeight - edgeMargin]`（`edgeMargin = Math.Min(4.0, Math.Max(0.0, (dim - size) / 2.0))`）に完全に収まり、クリッピングがゼロである。
  2. 上記 1〜5 および 7 の全矩形障害物に対して `OverlapArea(candidate, obstacle) == 0` である。
  3. 上記 6 の全矢印通過帯線分と交差しない。
- **バッジ**の決定的な候補探索順:
  1. アンカー基準矩形の外側四隅（離隔 `gap = 2 px`: 左上・右上・左下・右下の水平揃え・垂直揃え）。
  2. 外側四辺の中央（上中央・左中央・右中央・下中央）。
  3. 四辺に沿った対称スライド（`+-12, +-24, +-36 px`）および段階的な離隔リング（`gap = 2, 8, 16, 28, 44 px`、外側 `canvasPadding` 余白帯を含む）。
- **吹き出し**の決定的な候補探索順:
  1. 優先辺順: 明示的な辺（`Top`、`Bottom`、`Left`、`Right`）が指定された場合はその辺のみを探索して明示指定を黙って反転させず、`Auto` 指定時は `[Top, Bottom, Right, Left]` を順に探索する。
  2. 許可された各辺について段階的な離隔リング（`Leader`/`Speech`/`Plain` は `[12, 24, 40, 64, 96, 140]` px、`Tag` は `[6, 12]` px）ごとに、中央（`offset = 0`）、キャンバス端までの対称スライド（`+-16, +-32, ...` px）、外側 `canvasPadding` 余白内の端揃えスロットを試す。
  3. `Auto`（`Leader`・`Speech`・`Plain`）では同じ離隔リングで四隅の対角スロット（右上・左上・右下・左下）を探索する。
  4. `Auto`（`Leader`・`Plain`）ではキャンバスの四辺外周および `canvasPadding` 余白帯を `16 px` 刻みで走査し、ターゲットアンカーから近い順に候補を試す。
  5. 最初に有効候補が見つかった階層内で、引き出し線が他の吹き出し・バッジと交差しない候補を優先し、同点時はターゲットアンカーからの最短距離で決定的に選ぶ。

**`AnnotationLayoutMode`（`Strict` 既定、`BestEffort` オプトアウト）とエラー処理**

- `Graft.Docs` に `public enum AnnotationLayoutMode` を追加する。
  - `Strict`（`"strict"`、**既定**）: いずれかの吹き出しまたはバッジで有効な非重畳候補が 1 つも見つからない場合、`AnnotationLayoutException` を投げる。
  - `BestEffort`（`"bestEffort"`）: 明示的なオプトアウト時のフォールバックとして、クリッピング面積・障害物重なり・ハイライト重なり・他注釈重なり・矢印交差の重み付きペナルティが最小の候補を採用し、例外を投げない。
- `Graft.Docs` に `public sealed class AnnotationLayoutException : InvalidOperationException` を追加し、次の診断プロパティを持たせる。
  - `int AnnotationIndex`
  - `string AnnotationType`（`"callout"` または `"badge"`）
  - `string? TargetId`
  - `string? Label`
  - `PixelRect CanvasBounds`
  - `IReadOnlyList<PixelRect> BlockingObstacles`（候補位置と衝突した障害物の一覧。診断向けに件数上限を設ける）
  - 例外メッセージには失敗した注釈のインデックス・種別・ターゲット・ラベル・キャンバス寸法・衝突障害物件数に加え、`canvasPadding` の追加、`placement: "auto"` への変更、`BestEffort` の指定といった具体的な対処案を含める。
- 層ごとのエラー写像:
  - `Graft.Docs`（`AnnotatedScreenshot.ToSvg`、`CalloutLayoutEngine.ComputeLayout`）および `Graft.Docs.Skia`（`SkiaAnnotationRenderer.RenderPng`）: `AnnotationLayoutException` を投げる。
  - `DocsScenarioAnnotationWriter`（シナリオ実行および MCP `graft_screenshot`）: `AnnotationLayoutException` を捕捉し、`new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex)` へ変換して、シナリオや MCP 呼び出しを明確な `action.failed` 診断メッセージ付きで停止させる。
- `AnnotatedScreenshotBuilder` と `SessionScreenshotAnnotator` に `WithLayoutMode(AnnotationLayoutMode)`、`ScreenshotOperation`・Scenario JSON（`docs/scenario.schema.json`）・サイドカー JSON（非既定時の任意 `layoutMode`）・MCP `graft_screenshot` に `layoutMode`（`"strict"` | `"bestEffort"`）を公開する。
- 既存の低水準呼び出しとテストとの後方互換:
  - 既存の 7 引数 `CalloutLayoutEngine.PlaceCallout(...)` シグネチャは、8x8 キャンバスやオーバーフロー境界を直接検証する既存単体テストとの互換を保つため `BestEffort` クランプ動作のまま維持し、`AnnotationLayoutMode` を受け取るオーバーロードを追加する（`ComputeLayout` の既定は `Strict`）。
  - 狭いキャンバス上で意図的に重なりを発生させている既存の `Graft.Docs.Tests` / `Graft.Docs.Skia.Tests` ケースは、#409 の実装時に明示的に `AnnotationLayoutMode.BestEffort` を指定するよう更新する。

### 後続の実装 Issue

1. [#406](https://github.com/YUKIKEDA/Graft/issues/406): `HighlightBorderPlacement`（`Center`・`Inside`・`Outside`）と `BorderOffsetPx`、共通 `HighlightGeometry`、`ScreenshotRect`、全注釈種別での単一・複数要素結合・ピクセル矩形ターゲットの統一、`ScenarioScreenshotTargetMap` と `IScenarioAnnotationWriter` 既定実装付きメソッド、Scenario JSON・サイドカー JSON・MCP 対応の追加。
2. [#407](https://github.com/YUKIKEDA/Graft/issues/407): `Graft.Core.Imaging.PngCodec` を基盤とする純粋マネージド実装のスクリーンショット切り抜き（`ScreenshotCropSpec`: ピクセル矩形・要素結合・注釈自動切り抜き）と外側キャンバス余白（`CanvasPadding` + `canvasBackground`、`Graft.Core`・`Graft.Docs` は `SkiaSharp` 非依存）、座標平行移動、サイドカーメタデータ、Scenario JSON、変換後寸法・座標を返す MCP `graft_screenshot` の追加。
3. [#408](https://github.com/YUKIKEDA/Graft/issues/408): 枝番などの文字列バッジラベル（`step` と `label` の排他、円形・自動ピル幾何）、`CalloutStyle` バリアント（`Leader`・`Speech`・`Tag`・`Plain`）、`AnnotationPadding`・`AnnotationStyle`・`AnnotationTheme` 拡張、統一 CSS 色解析とフォントウェイト処理（Skia の CJK フォールバックウェイト含む）、Scenario JSON・サイドカー JSON・MCP 公開の追加。
4. [#409](https://github.com/YUKIKEDA/Graft/issues/409): 追加ワイヤ `includeObstacles` / `obstacles` と `WpfScreenshotProvider` での同一フレーム自動リーフ UI 障害物収集、明示 `Avoid` 障害物、バッジと吹き出し共通の `CalloutLayoutEngine.ComputeLayout`、`AnnotationLayoutMode.Strict` 既定と `AnnotationLayoutException`（シナリオ・MCP では `GraftErrorCodes.ActionFailed`）、`BestEffort` オプトアウトの追加。
