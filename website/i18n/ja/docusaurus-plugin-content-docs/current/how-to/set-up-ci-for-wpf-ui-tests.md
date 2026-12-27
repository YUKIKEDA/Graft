# WPF UI テスト向けの CI を構築する

フォーマット確認、ビルド、非 UI テストはホスト型 Windows ランナーで実行し、`SendInput` を使う UI テストはセルフホストの対話型 Windows ランナーで `-m:1` を付けて実行します。MSBuild プロパティ、環境変数、ツールのインストール方法は [Packages and MSBuild](../reference/packages-and-msbuild.md) と [MCP server](../reference/mcp-server.md) を参照してください。

## ホスト型ジョブと対話型ジョブを分ける

ホスト型 CI ランナーには対話型のデスクトップセッションがありません。`SendInput`、前面フォーカス、クリップボードに依存するポインターやキーボードのテストには、サインイン済みの対話型 Windows デスクトップが必要です。

| ジョブ | ランナー | コマンド | 目的 |
| --- | --- | --- | --- |
| ビルドと非 UI テスト | `windows-latest` | `dotnet build`, `dotnet test --filter "Category!=UI"` | 毎回のプルリクエストでフォーマット、コンパイル、`GRAFT_TEST` を含まない `Release` ビルド、単体テストを検証します。 |
| アプリ起動を伴う UI テスト | `[self-hosted, windows, interactive]` | `dotnet build -c GraftTest`, `dotnet test -m:1` | アクティブなデスクトップセッション上で、アセンブリ間の競合を起こさずに WPF UI テスト全体を実行します。 |

## ホスト型 CI ワークフローを追加する

`.github/workflows/ci.yml` を追加し、`windows-latest` 上で `Release` 構成のビルド（`GRAFT_TEST` が無効なままの確認）と非 UI の単体テストを実行します。

```yaml
name: CI

on:
  push:
    branches: [main]
  pull_request:

permissions:
  contents: read

jobs:
  verify:
    runs-on: windows-latest
    timeout-minutes: 30
    defaults:
      run:
        shell: pwsh
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: |
            8.0.x
            10.0.x

      - name: Restore and build Release
        run: |
          dotnet restore MyApp.slnx
          dotnet build MyApp.slnx --no-restore -c Release

      - name: Run non-UI tests
        run: dotnet test MyApp.slnx --no-restore -c Debug --filter "Category!=UI" --logger "trx;LogFileName=unit.trx"
```

`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` は `Graft.Core` と同じパッケージバージョンに揃えます（たとえば `dotnet add package` で同一バージョンを指定します）。ハンドシェイク時にプロトコルが一致しないと、`protocol.versionMismatch` でセッションが中断されます。

テストプロジェクトから WPF の対象アプリをビルドする場合は、`Release` 出力に `0Harmony.dll` が含まれていないことを確認してください。`GraftTest=true` または `Configuration=GraftTest` が指定されていない限り、`Graft.Instrumentation.Wpf` はエージェントを取り除き、`Lib.Harmony` を除外します。

## セルフホスト対話型 UI ワークフローを追加する

Windows マシンに `self-hosted`、`windows`、`interactive` のラベルを付けてセルフホストの GitHub Actions ランナーとして登録し、画面がロックされていないデスクトップセッションにサインインしておきます。スクリーンショット比較を行う場合は、画面解像度と DPI スケール（例: 100%、96 DPI）を一定に保ってください。

UI テストを `-m:1` で直列実行する `.github/workflows/ui.yml` を追加します。

```yaml
name: UI

on:
  push:
    branches: [main]
  workflow_dispatch:

concurrency:
  group: ui-${{ github.workflow }}-${{ github.ref }}
  cancel-in-progress: true

permissions:
  contents: read

jobs:
  e2e:
    if: github.event_name == 'workflow_dispatch' || vars.GRAFT_ENABLE_UI_CI == 'true'
    runs-on: [self-hosted, windows, interactive]
    timeout-minutes: 60
    defaults:
      run:
        shell: pwsh
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: |
            8.0.x
            10.0.x

      - name: Build app under test with GraftTest
        run: dotnet build src/MyApp/MyApp.csproj -c GraftTest

      - name: Run UI tests sequentially
        run: dotnet test MyApp.slnx -m:1 -c Debug --logger "trx;LogFileName=ui.trx"

      - name: Upload failure artifacts
        if: failure()
        uses: actions/upload-artifact@v4
        with:
          name: ui-test-artifacts
          path: |
            **/TestResults/**
            **/timelines/**
            **/*.actual.png
            **/*.diff.png
            **/failure-report.json
```

このリポジトリでも、ソリューション全体の UI スイートは `dotnet test Graft.slnx -m:1` と同じフラグで実行します。`GraftAppFixture` が並列実行を止めるのは単一アセンブリ内だけなので、UI テストアセンブリが 2 つ以上あるソリューションでは必ず `-m:1` を付けてください。

## スクリーンショットのベースラインと成果物を管理する

- CI の検証ジョブでは `GRAFT_UPDATE_SNAPSHOTS` を設定しないでください。未設定のままなら、`ExpectScreenshotAsync` はピクセル不一致時にベースラインを黙って上書きせず、失敗して `.actual.png` と `.diff.png` を出力します。
- 失敗時には、`TestResults/`（`.trx` ファイル）、タイムラインディレクトリ（`index.html`、`timeline.json`、`frames/`）、`.actual.png`、`.diff.png`、シリアライズ済みの `FailureReport` JSON をアップロードします。
- テストが `FailureReport.ScreenshotPath` を `%TEMP%` に出力する場合、`actions/upload-artifact` で回収できるように catch や teardown 内でテスト出力ディレクトリへコピーします。
- ベースライン比較を再現可能に保つため、対話型ランナーの DPI スケール、テーマ、インストール済みフォントを固定します。

## CI で宣言型シナリオや MCP を検証する

WPF UI を起動せずに宣言型シナリオファイルを検証したり、`graft-mcp` .NET ツールを実行したりする場合は、ホスト型ランナーに `Graft.McpServer` をインストールして初期化やスキーマチェックを実行できます。

```powershell
dotnet tool install --global Graft.McpServer
```

リポジトリ内のファイルに対して `graft-mcp` を実行する場合は、`GRAFT_MCP_ALLOWED_ROOTS` にワークスペースディレクトリを設定し、`GRAFT_MCP_ALLOW_ANY_PATH` は未設定のままにしてください。
