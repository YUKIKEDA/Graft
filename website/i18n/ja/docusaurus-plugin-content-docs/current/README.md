# Graft ドキュメント

Graft は、.NET 8 以降の WPF アプリケーション向けにインプロセスで UI テストを実行するライブラリです。対象アプリに小さなエージェントを組み込み、同一ユーザーの名前付きパイプ経由でコントロールを操作します。スクリーンショットも WPF ビジュアルツリーから直接取得し、注釈を重ねられます。

> **ステータス:** Graft パッケージは 1.0 未満（`0.1.0`）で、`v*` タグのプッシュ時に NuGet.org へ公開されます。最初のタグが公開されるまでは、リポジトリからローカルでビルド・パックするか、`ProjectReference` でテストを実行してください。

## ドキュメントの構成

各ページは 1 つの役割に絞っています。今の目的に合う種類から読んでください。

| 種類 | 読む場面 |
| --- | --- |
| チュートリアル | 初めて使うときに、動くテストやシナリオ、注釈付きキャプチャを順を追って作りたいとき。 |
| ハウツーガイド | MSBuild の設定、OS ダイアログの扱い、失敗時のデバッグなど、特定の作業を進めたいとき。 |
| リファレンス | パッケージ名、型、メソッド、プロパティ、シナリオアクション、MCP ツール、エラーコードの正確な定義を確認したいとき。 |
| 解説 | インプロセス構成、本番安全モデル、セレクターのスコアリング、決定論的設計の背景を理解したいとき。 |

## 最初に読むページ

| 目的 | 入口 |
| --- | --- |
| 最初の WPF UI テストを書く | [最初の WPF アプリをテストする](tutorials/test-your-first-wpf-app.md) |
| エージェントコードと `0Harmony.dll` を `Release` ビルドに含めない | [MSBuild を設定して本番ビルドをクリーンに保つ](how-to/configure-msbuild-and-keep-production-clean.md) |
| 宣言的なシナリオを実行する、または MCP 経由で LLM に接続する | [宣言的なシナリオと MCP を実行する](tutorials/run-declarative-scenarios-and-mcp.md) |
| 注釈付き SVG オーバーレイとマスキング済み PNG を出力する | [注釈付きドキュメントスクリーンショットを撮影する](tutorials/capture-annotated-documentation-screenshots.md) |
| Graft がインプロセスで動作する理由を知る | [概要とインプロセスアーキテクチャ](explanation/overview-and-in-process-architecture.md) |

## チュートリアル

- [最初の WPF アプリをテストする](tutorials/test-your-first-wpf-app.md)
- [ダイアログ、ウィンドウ、グリッドをテストする](tutorials/test-dialogs-windows-and-grids.md)
- [宣言的なシナリオと MCP を実行する](tutorials/run-declarative-scenarios-and-mcp.md)
- [注釈付きドキュメントスクリーンショットを撮影する](tutorials/capture-annotated-documentation-screenshots.md)

## ハウツーガイド

- [MSBuild を設定して本番ビルドをクリーンに保つ](how-to/configure-msbuild-and-keep-production-clean.md)
- [要素を選択・絞り込む](how-to/select-and-filter-elements.md)
- [コントロールを操作して入力を送る](how-to/interact-with-controls-and-input.md)
- [DataGrid と仮想化リストを扱う](how-to/work-with-datagrid-and-virtualized-lists.md)
- [ウィンドウ、ポップアップ、OS ダイアログを扱う](how-to/handle-windows-popups-and-os-dialogs.md)
- [時間、待機、一時的な状態を制御する](how-to/control-time-waits-and-transients.md)
- [失敗を診断してタイムラインを記録する](how-to/diagnose-failures-and-record-timelines.md)
- [セッションを再利用して UI テストを直列化する](how-to/reuse-sessions-and-serialize-ui-tests.md)
- [カスタムコントロールを拡張し、実行中アプリに接続する](how-to/extend-custom-controls-and-connect-to-running-apps.md)
- [WPF UI テストの CI を構築する](how-to/set-up-ci-for-wpf-ui-tests.md)

## リファレンス

- [パッケージと MSBuild](reference/packages-and-msbuild.md)
- [Core API](reference/core-api.md)
- [Instrumentation API](reference/instrumentation-api.md)
- [ドキュメント注釈 API](reference/docs-annotation-api.md)
- [シナリオ JSON](reference/scenario-json.md)
- [MCP サーバー](reference/mcp-server.md)
- [プロトコルとエラーコード](reference/protocol-and-error-codes.md)

## 解説

- [概要とインプロセスアーキテクチャ](explanation/overview-and-in-process-architecture.md)
- [本番安全性と 3 ゲートモデル](explanation/production-safety-and-three-gate-model.md)
- [ビジュアルツリー、セレクター、アクションディスパッチ](explanation/visual-tree-selectors-and-action-dispatch.md)
- [決定論性、診断、ビジュアル注釈](explanation/determinism-diagnostics-and-visual-annotations.md)

## アーキテクチャ概要

```mermaid
flowchart LR
  Controller["テストランナー (Graft.Core) または graft-mcp"]
  Pipe["同一ユーザーの名前付きパイプ (長さプレフィックス付き JSON)"]
  Agent["Graft.Instrumentation.Wpf (GRAFT_TEST のみ)"]
  Tree["ビジュアルツリー走査とスクリーンショット撮影"]
  Dispatch["アクションディスパッチ: ネイティブ API, AutomationPeer, SendInput"]

  Controller --> Pipe --> Agent
  Agent --> Tree
  Agent --> Dispatch
```

## そのほか

- セキュリティ上の脆弱性は [SECURITY.md](https://github.com/YUKIKEDA/Graft/blob/main/SECURITY.md) から報告してください。
- Graft は [MIT License](https://github.com/YUKIKEDA/Graft/blob/main/LICENSE) の下で提供されます。
