# 本番環境の安全性と 3 段階ゲートモデル

RPC 用のパイプサーバーや Harmony の IL パッチが本番向けの WPF アプリケーションに混入すると、意図しない制御経路が露出し、テスト用の依存関係まで利用者の端末へ配布されてしまいます。Graft は MSBuild・C# コンパイラ・実行時起動の 3 つの独立したゲートで、こうした誤混入を防ぎます。

プロジェクトの設定手順は [MSBuild を設定して本番ビルドをクリーンに保つ](../how-to/configure-msbuild-and-keep-production-clean.md) を、パッケージ構成や MSBuild プロパティ名は [パッケージと MSBuild](../reference/packages-and-msbuild.md) をご覧ください。

## 3 つの独立したゲート

各ゲートはそれぞれ異なる種類のミスを捕捉します。名前付きパイプが開くには、3 つすべてのゲートを通過する必要があります。

```mermaid
flowchart TD
  Start["アプリのビルド開始"]
  G1{"ゲート 1: GraftTest == true か？"}
  Stripped["lib/<tfm>/ の削除済み DLL を使用 (パイプなし、Harmony なし、Agent.Start なし)"]
  Swapped["grafttest/<tfm>/ の DLL と 0Harmony.dll に差し替え、GRAFT_TEST を定義"]
  G2{"ゲート 2: アナライザー GRAFT001"}
  Err["Agent / WpfGraft / WpfControlActions / WpfDialogHooks の参照でビルドエラー GRAFT001"]
  OkBuild["コンパイル成功"]
  G3{"ゲート 3: GRAFT_ENABLE == 1 かつ有効なトークンか？"}
  Noop["Agent.Start() が即座に戻る (パイプを開かない)"]
  Acl["同一ユーザー向けの名前付きパイプを開き、1 クライアントを受け付け、handshake で GRAFT_CONNECT_TOKEN を検証"]

  Start --> G1
  G1 -- "いいえ (Debug, Release)" --> Stripped --> G2
  G1 -- "はい (GraftTest=true)" --> Swapped --> OkBuild
  G2 -- "GRAFT_TEST なしで保護 API を参照" --> Err
  G2 -- "保護 API の参照なし" --> OkBuild
  OkBuild --> G3
  G3 -- "いいえ" --> Noop
  G3 -- "はい" --> Acl
```

## ゲート 1: コンパイル時のオプトインと MSBuild アセット差し替え

Graft はテスト計装を `Debug` 構成に結びつけません。開発者は自動テストランナーの外で `Debug` バイナリを起動したり共有したりすることが多いため、通常の `Debug` と `Release` ビルドにはエージェントを含めない設計です。

`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` の NuGet パッケージでは、既定の出力と計装済みの出力を別フォルダに分離しています。

- `lib/<tfm>/` には機能を削いだ `Release` アセンブリが入ります。`Agent` には `Start`・`Stop`・`Use`・`Reset` の各メソッドもパイプサーバーのコードもコンパイルされておらず、`Graft.Instrumentation.Wpf.dll` にも内部マーカー型（`WpfInstrumentationAssembly`）しか含まれません。
- `grafttest/<tfm>/` には完全な `GraftTest` アセンブリが入り、WPF パッケージでは `0Harmony.dll` も同梱されます。`Lib.Harmony` には `PrivateAssets="all"` が付いているため、`Release` ビルドへ推移的依存関係として伝播せず、`0Harmony.dll` が出力ディレクトリへコピーされることもありません。

利用側で `GraftTest=true` を設定すると（直接指定、または `-c GraftTest`）、パッケージ内の `buildTransitive/` ターゲット（`UseGraftTestWpfAssets`、`UseGraftTestWpfReferences`、および `Graft.Instrumentation` 側の対応ターゲット）が `GRAFT_TEST` を定義し、コンパイル時と実行時の参照アセットを `lib/` から `grafttest/` へ差し替えます。

同じ構成内で `GraftTest` のオン・オフを切り替えた際、`GenerateBuildDependencyFile` がカスタムプロパティを追跡しないためにインクリメンタルビルドが誤動作することがありました。そのため、パッケージ側のターゲットは `<IntermediateOutputPath>graft.test.state` を書き出して `MSBuildAllProjects` に登録し、フラグの切り替え時に両方向で `*.deps.json` が無効化されるようにしています。また、publish ターゲットでも WPF アセンブリに `CopyToPublishDirectory=Always` を指定し、どちらの DLL のタイムスタンプが古くてもインクリメンタルな発行で差し替えがスキップされないようにしています。

## ゲート 2: Roslyn アナライザー `GRAFT001`

`#if GRAFT_TEST` だけに頼っていると、開発者がガードの外に `Agent.Start()` を書き足したり、リファクタリング中にガードを外したりしたときに気づきにくくなります。`Graft.Instrumentation.Analyzer` はこの隙間をビルド時に塞ぐため、`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` の両方へ `analyzers/dotnet/cs` として同梱されています。

`AgentStartRequiresGraftTestAnalyzer` は、`GRAFT_TEST` が定義されていないすべての構文木を検査します（ビルド構成名や `#if` のテキスト自体は判定に使いません）。次のメンバーに対する呼び出し、メソッドグループ、デリゲート生成、動的呼び出し、または未解決の参照を見つけると、エラー `GRAFT001` を出力します。

- `Agent.Start`、`Agent.Stop`、`Agent.Use`、`Agent.Reset`
- `WpfGraft.Use`、`WpfGraft.ResetForTests`
- `WpfControlActions` の登録メソッド（`RegisterInvoke`、`RegisterSetValue`、`RegisterToggle`、`Clear`）
- `WpfDialogHooks` のメソッド（`RegisterOpenFolder`、`RegisterOpenFile`、`RegisterSaveFile`、`TryConsumeOpenFolder`、`TryConsumeOpenFile`、`TryConsumeSaveFile`、`Clear`）

未解決の構文へフォールバックする検査も行うため、削ぎ落とされた `lib/` アセンブリに対してこれらのメンバーを参照した場合でも、分かりにくい「メンバーが見つかりません」というエラーだけでなく `GRAFT001` が返ります。なお `nameof(...)` 内の式は実行時コードを呼び出したり参照したりしないため、対象から除外しています。

## ゲート 3: 実行時のオプトイン、パイプ ACL、トークン認証ハンドシェイク

たとえ `GraftTest=true` でコンパイルされたアプリであっても、`GRAFT_ENABLE` が `1` でない限り `Agent.Start()` はパイプを作らずに即座に戻ります。QA ビルドをエンジニアが手動で起動したときに、不用意にパイプが開くのを防ぐためです。

`GRAFT_ENABLE=1` が設定されている場合、次の順で検証と待ち受けを行います。

1. `Agent.Start()` は `GRAFT_PIPE_NAME` と `GRAFT_CONNECT_TOKEN` の両方に空白以外の値を要求します。どちらかが空なら `InvalidOperationException` を送出するため、空トークンでハンドシェイクが弱体化することはありません。
2. パイプサーバーには、現在のユーザー SID だけに許可を絞った Windows アクセス制御リスト（ACL）を設定します。同じ端末上の別ユーザーは接続できません。
3. サーバーは一度に 1 クライアントだけを受け付けます。前のクライアントが切断すれば、改めて `handshake` を行う形で再接続できます。
4. クライアントが一致する `GRAFT_CONNECT_TOKEN` と `ProtocolVersion.Current` を提示するまで、`handshake` 以外のメソッドは実行しません。検証に失敗すると `handshake.rejected` または `protocol.versionMismatch` を返します。

`Application.LaunchAsync` は起動のたびに `RandomNumberGenerator.GetHexString(32, lowercase: true)` でランダムな 128 ビット 16 進トークンを生成するため、並列テストでも逐次テストでも固定のシークレットを使い回しません。

## MCP と機密情報のための追加境界

LLM が `Graft.McpServer`（`graft-mcp`）経由で Graft を操作する場合、呼び出し元から渡されるパスは半信頼の入力として扱います。`McpPathPolicy` は相対パスをサーバーの作業ディレクトリ基準で解決し、シンボリックリンクを最大 32 ホップ（`MaxLinkHops`）まで辿ったうえで、Windows のデバイスプレフィックス（`\\?\`、`\\.\`）や NTFS の代替データストリームを遮断します。さらに、`GRAFT_MCP_ALLOWED_ROOTS`（既定値は作業ディレクトリ）の外側を指すパスを拒否します。明示的に制限を外したい場合のみ `GRAFT_MCP_ALLOW_ANY_PATH=1` を設定します。

機密入力の保護は `Graft.Core`・`Graft.Instrumentation`・`Graft.McpServer` を横断して動作します。

- `LaunchEnvironment` は空のキー、null の値、大文字・小文字を区別しない重複キー、および予約済み環境変数（`GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN`）を禁止します。環境変数の値はログや失敗レポートに出力しません。
- `SetValueAsync`、`SendKeysAsync`、`TypeHumanAsync`、`PasteAsync`、`SetCellValueAsync` に `redact: true` を渡すと、ログ、タイムライン、失敗レポート、MCP レスポンス上のテキストが `[redacted]`（`OperationLog.RedactedValue`）に置き換わります。
- `PasswordBox` への入力は、`redact` が `false` でも自動的にマスクされます。

## 関連ページ

- [MSBuild を設定して本番ビルドをクリーンに保つ](../how-to/configure-msbuild-and-keep-production-clean.md): `Release` 出力に `0Harmony.dll` が含まれないことの確認手順
- [MCP サーバーリファレンス](../reference/mcp-server.md): 全 82 ツールにおける `McpPathPolicy` とマスキングのルール
- [計装 API](../reference/instrumentation-api.md): `GRAFT_TEST` でゲートされる全型とメソッドの一覧
