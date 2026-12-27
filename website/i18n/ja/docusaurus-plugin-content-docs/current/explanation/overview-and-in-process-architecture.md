# 概要とインプロセスアーキテクチャ

Graft は、自前でビルドする WPF アプリケーションにオプトイン方式のエージェントを組み込み、別プロセスのテストから同一ユーザーの Windows 名前付きパイプ経由で操作する仕組みです。このページでは、Graft がインプロセス設計を採る理由、対象範囲の境界、コントローラーとエージェントの通信方式を説明します。

実際のセットアップ手順は [初めての WPF アプリをテストする](../tutorials/test-your-first-wpf-app.md) をご覧ください。通信エンベロープ、メソッド名、エラーコードの仕様は [プロトコルとエラーコード](../reference/protocol-and-error-codes.md) にまとめています。

## UIA や DLL インジェクションではなくインプロセスを採る理由

WPF の UI テストツールがアプリケーションを読み取る手段は、大きく 3 つに分かれます。

| アプローチ | 代表例 | コントロールへの到達方法 | トレードオフ |
| --- | --- | --- | --- |
| COM 経由のアウトオブプロセス UIA | FlaUI、WinAppDriver、TestStack.White、Appium（Windows） | プロセス境界を越えて Windows UI Automation を呼び出す | ビルドを変更せずにサードパーティ製の実行ファイルを扱えますが、AutomationPeer の対応状況に依存し、ツリー走査のたびにプロセス間 COM のオーバーヘッドが発生します。 |
| クローズドな商用のインプロセスフック | TestComplete | フレームワークごとの独自アダプターを対象プロセスに注入する | フレームワークのオブジェクトへ直接触れられますが、テストが商用ライセンスと非公開のランタイムフックに縛られます。 |
| DLL インジェクション | 自前の `CreateRemoteThread` / `LoadLibrary` ランナー | 署名なし、または外部のライブラリを実行中プロセスへ強制的に読み込む | エンドポイントセキュリティの警告を誘発し、強化されたプロセスでは動作せず、対象のビルドグラフの外で動きます。 |
| オプトイン方式のパッケージ組み込み | Graft | アプリプロジェクトから `Graft.Instrumentation.Wpf` を参照し、`GraftTest` ビルドでのみ有効化する | WPF のビジュアルツリーを直接読み取り、UI ディスパッチャー上でネイティブのコントロール API を呼び出す。インジェクションは不要で、コンパイル時と実行時のゲートを明示的に備える。 |

Graft は、汎用性と引き換えに忠実度と安全性を優先しています。エージェントを自前のテストビルドにコンパイルして組み込むため、開いているポップアップの検査、WPF ディスパッチャーのフラッシュ、同一フレームでのスクリーンショットと要素座標の取得、データバインディングエラーの収集、Harmony パッチによる OS ダイアログのフックまで、すべて同一プロセス内で完結できます。

## 対象範囲の境界

Graft が対象とするのは、ユーザーが所有し `Graft.Instrumentation.Wpf` を組み込んで再ビルドできる .NET 8 以降の WPF アプリケーションです。

次の用途は、設計上の対象外としています。

- ソースコードやビルドパイプラインを管理できない、サードパーティ製実行ファイルのブラックボックステスト
- 任意の実行中 Windows プロセスに対するプロセスインジェクション
- `SendInput` やフォアグラウンドウィンドウのフォーカスに依存するテストの、オフスクリーン環境や Session 0 での実行

この境界は Playwright のような Web テストツールと同じ考え方です。任意のデスクトップソフトウェアではなく、自らが所有するアプリケーションに計装や制御を組み込む前提で設計しています。

## 2 プロセス構成のランタイム

実行時、Graft はコントローラープロセスと対象アプリに役割を分けます。

```mermaid
flowchart LR
  subgraph Controller["コントローラープロセス"]
    Core["Graft.Core (xUnit, NUnit, MSTest, または CLI)"]
    Mcp["Graft.McpServer (stdio 経由の graft-mcp)"]
  end

  Pipe["Windows 名前付きパイプ (同一ユーザー ACL、4 バイト長 + UTF-8 JSON)"]

  subgraph App["対象アプリ (GraftTest ビルド, GRAFT_ENABLE=1)"]
    Agent["Graft.Instrumentation (パイプサーバーとコントラクト)"]
    Wpf["Graft.Instrumentation.Wpf (ビジュアルツリー、アクション、キャプチャ、ダイアログフック)"]
  end

  Core --> Pipe
  Mcp --> Core
  Pipe --> Agent
  Agent --> Wpf
```

両プロセスは `Graft.Protocol` を共有します。メッセージエンベロープ、メソッド名、エラーコード、フレーミング、キーコードのパース、セレクターの重み定義がここに集約されています。

すべてのメッセージは `FrameIO` によるフレーミングを使います。先頭 4 バイトが符号付きリトルエンディアン整数によるデータ長で、続いて `JsonMessageCodec` でエンコードした UTF-8 JSON が並びます（`PropertyNamingPolicy = null`、null プロパティは省略、`MaxDepth = 256`、既定のフレーム上限は 16 MiB）。`screenshot` メソッドだけは、`ScreenshotResult.ByteLength` と同じ長さの生 PNG バイナリフレームを 2 つ目のフレームとして付加するため、画像バイト列を base64 で膨らませずに送れます。

## 起動ライフサイクルとセッションの入口

中心となる入口は `Application.LaunchAsync` です。省略された場合は一意なパイプ名（`graft-<guid>`）と暗号論的に安全な 128 ビットの接続トークンを生成し、子プロセスの環境変数に `GRAFT_ENABLE=1`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN` を設定してアプリを起動します。起動後はパイプへ接続し、`handshake` を実行します。

```mermaid
sequenceDiagram
  participant Runner as テストランナー (Graft.Core)
  participant App as 対象アプリ (Graft.Instrumentation.Wpf)
  Runner->>App: GRAFT_ENABLE=1, GRAFT_PIPE_NAME, GRAFT_CONNECT_TOKEN を付けてプロセスを起動
  App->>App: WpfGraft.Use() でバックエンドとダイアログパッチを登録
  App->>App: Agent.Start() で同一ユーザー向けの名前付きパイプを開く
  Runner->>App: 名前付きパイプへ接続
  Runner->>App: handshake (protocolVersion=1, token)
  App-->>Runner: ok (packageVersion, protocolVersion=1)
  Runner->>App: getTree / invoke / setValue / screenshot
  App-->>Runner: ツリースナップショット、操作結果、または JSON + 生 PNG フレーム
  Runner->>App: DisposeAsync (パイプを閉じ、子プロセスを終了)
```

このパイプ上に、Graft は 2 種類のコントローラー型を公開しています。

- `GraftSession`（`Application.LaunchAsync` の戻り値）は子プロセスを所有します。フルーエントな検索（`GetByAutomationId`、`GetBy`、相対トラバーサル）、ポーリング待機とアサーション、1 回限りの自動修復リトライ、`treeDiff`、`FailureReport`、`SoftAssert`、操作タイムラインといった機能もこの型が担います。
- `AgentConnection`（`Application.ConnectAsync` の戻り値）は、すでに起動済みのプロセスに対して 1 対 1 の RPC 呼び出しを直接送ります。子プロセスの所有、ポーリング、自動修復、`FailureReport`、タイムラインは備えていません。`AgentConnection` を破棄してもパイプが閉じるだけで、対象プロセスは動き続けます。

外部で起動されたプロセスへアタッチする手順は [カスタムコントロールの拡張と実行中アプリへの接続](../how-to/extend-custom-controls-and-connect-to-running-apps.md) を参照してください。

## 通信プロトコルの互換性とパッケージバージョン

全 9 個の NuGet パッケージは単一のバージョン文字列（たとえば `0.1.0`）で揃えてリリースします。コントローラー側のテストプロジェクトと対象アプリには、同じバージョンをインストールする想定です。

ただし `handshake` では、セマンティックバージョン文字列の比較を行いません。代わりに整数定数 `ProtocolVersion.Current`（現在は `1`）を照合します。こうすることでパッチリリースのたびに通信ネゴシエーションが壊れる事態を避けつつ、非互換なコントローラーとエージェントが接続したときは `protocol.versionMismatch` で即座に失敗させられます。エラーメッセージには双方のパッケージバージョンとプロトコル番号が含まれるため、初回実行で原因を特定できます。

## 関連ページ

- [本番環境の安全性と 3 段階ゲートモデル](production-safety-and-three-gate-model.md): エージェントを本番バイナリから除外する仕組み
- [ビジュアルツリー、セレクター、アクションディスパッチ](visual-tree-selectors-and-action-dispatch.md): クエリの要素照合とアクション実行の流れ
- [パッケージと MSBuild](../reference/packages-and-msbuild.md): 全 9 パッケージと MSBuild プロパティの一覧
