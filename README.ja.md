[English](README.md) | 日本語

# Graft — In-process UI testing for WPF

[![CI](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml/badge.svg)](https://github.com/YUKIKEDA/Graft/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

WPF 向けの **in-process GUI E2E テスト** ツールです。

対象アプリにエージェントを事前組み込み、Visual Tree へ直接アクセスします。FlaUI などが使う UI Automation（UIA）の COM 越し走査ではなく、自社アプリ限定で TestComplete の Open Applications に近い精度を狙います。

> **現状:** WPF（.NET 8+）は利用できます。パッケージ版は **0.1.0**（1.0 未満。公開 API は壊れることがあります）。NuGet.org への公開はタグ `v*` で行います。最初のタグを push するまでは、このリポジトリの `ProjectReference` でも使えます。

## なぜ in-process か

| ツール                                                    | アクセス方式                                     | 対象                              |
| --------------------------------------------------------- | ------------------------------------------------ | --------------------------------- |
| FlaUI / WinAppDriver / TestStack.White / Appium (Windows) | UIA (COM) ラップ                                 | 汎用 Windows                      |
| TestComplete                                              | フレームワーク別の in-process アクセス（非公開） | 商用・多フレームワーク            |
| **Graft**                                                 | 対象アプリへの事前組み込み                       | **自社 WPF、OSS 想定**            |

サードパーティ製 exe のブラックボックステストは対象外です。Playwright が「自分たちの Web アプリ」を対象にするのと同じ立ち位置です。

プロセス注入（`CreateRemoteThread` + `LoadLibrary`）は使いません。アプリ自身がテスト用パッケージを参照し、起動時に名前付きパイプを立てます。

## 必要なもの

- Windows（インタラクティブなデスクトップセッション）
- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- UI テストは画面ロックしないこと（Session 0 / オフスクリーン専用モードは非対応）

## このリポジトリで試す

```powershell
dotnet tool restore
dotnet build Graft.slnx

# 利用例の正本（複数ユーザーフロー E2E + 契約テスト）
dotnet test tests/sample-apps/SampleWpfApp.Tests

# 任意の FlaUI 比較ミラー（対話デスクトップ必須）
dotnet test tests/sample-apps/SampleWpfApp.FlaUI.Tests

# ソリューション全体。SendInput 系は並列起動でフレークするため -m:1 必須
dotnet test Graft.slnx -m:1
```

サンプル:

| プロジェクト                                  | 役割                                                                                        |
| --------------------------------------------- | ------------------------------------------------------------------------------------------- |
| `tests/sample-apps/SampleApp.Core`            | 共有ドメインモデル・決定的サロゲートソルバー・CSV コーデック・JSONL IPC DTO                 |
| `tests/sample-apps/SampleCliApp`              | 外部ソルバー CLI（JSONL ストリーミング・キャンセル・途中失敗模擬・孫プロセスモード）        |
| `tests/sample-apps/SampleWpfApp`              | 実務相当の Surrogate AI Workbench（WPF-UI / AvalonDock / ScottPlot / Helix / WebView2 / `HwndHost`） |
| `tests/sample-apps/SampleWpfApp.Tests`        | 6 ユーザーフロー E2E・契約テスト・Core/CLI テスト（**テストの書き方の正本**）               |
| `tests/sample-apps/SampleWpfApp.FlaUI.Tests`  | 対応ワークフローの FlaUI（UIA3）ミラー                                                      |

詳細な API 一覧は [`docs/graft-core.md`](docs/graft-core.md) を見てください。

## 自分のアプリに組み込む

役割は次の 2 つに分かれます。

| 側               | 参照                        | やること                         |
| ---------------- | --------------------------- | -------------------------------- |
| 対象アプリ       | `Graft.Instrumentation.Wpf` | `GRAFT_TEST` 時だけ Agent を起動 |
| E2E プロジェクト | `Graft.Core` のみ           | `Application.LaunchAsync` で操作 |

公開パッケージはすべて**同じバージョン**です（`Graft.Core` 0.1.0 と `Graft.Instrumentation.Wpf` 0.1.0 を揃える）。ワイヤの互換は NuGet 版とは別の整数 `ProtocolVersion.Current` で、完全一致しないと `protocol.versionMismatch` になります。メッセージには双方のパッケージ版とプロトコル版が出ます。

| パッケージ | 誰が参照するか |
| --- | --- |
| `Graft.Instrumentation.Wpf` | 対象アプリ。`Graft.Instrumentation` と `Graft.Protocol` が依存として付く。GRAFT001 の DLL は `analyzers/dotnet/cs` に同梱 |
| `Graft.Instrumentation` | WPF パッケージの依存。直接参照しても GRAFT001 は同梱される |
| `Graft.Instrumentation.Analyzer` | 単体でも pack する。アプリは上のパッケージ経由で足りる |
| `Graft.Protocol` | ワイヤ／ツリーの共有スキーマ。`Graft.Core` と `Graft.Instrumentation.Wpf` が自動で参照する |
| `Graft.Core` | テスト。`Graft.Protocol` は依存として付く |
| `Graft.TestUtilities` | テスト（任意）。xUnit の共有フィクスチャ |
| `Graft.McpServer` | LLM / エージェント向けの stdio MCP ホスト。`graft-mcp` .NET ツールとして pack する（`IncludeSymbols=false`） |

```powershell
dotnet add package Graft.Instrumentation.Wpf --version 0.1.0
dotnet add package Graft.Core --version 0.1.0
```

NuGet の `Graft.Instrumentation` / `Graft.Instrumentation.Wpf` は `lib/` にエージェントや Harmony パッチを含まない `Release` アセンブリを格納します（`Lib.Harmony` は `PrivateAssets="all"`）。`GraftTest` アセンブリと `0Harmony.dll` は `grafttest/<tfm>/` に同梱され、`GraftTest=true` のときだけ `buildTransitive` ターゲットで差し替えられます。呼び出し側の `#if GRAFT_TEST` と GRAFT001 は、これまでどおり利用プロジェクト側の記号で決まります。このリポジトリを `ProjectReference` するときは Debug / Release の出力にエージェントが入らないため、エージェントが要る参照は `Configuration=GraftTest` にしてください。

### 1. 対象アプリ（WPF）

NuGet 参照では `PackageReference` だけで props / targets が入ります。このリポジトリを直接参照する場合の csproj:

```xml
<Import Project="path\to\src\Graft.Instrumentation.Wpf\build\Graft.props" />

<PropertyGroup>
  <TargetFramework>net8.0-windows</TargetFramework>
  <UseWPF>true</UseWPF>
</PropertyGroup>

<ItemGroup>
  <ProjectReference Include="path\to\src\Graft.Instrumentation.Wpf\Graft.Instrumentation.Wpf.csproj" />
</ItemGroup>

<Import Project="path\to\src\Graft.Instrumentation.Wpf\build\Graft.targets" />
```

起動（`App.xaml.cs` など）:

```csharp
protected override void OnStartup(StartupEventArgs e)
{
    base.OnStartup(e);

#if GRAFT_TEST
    Graft.Instrumentation.Wpf.WpfGraft.Use();
    Graft.Instrumentation.Agent.Start();
#endif
}

protected override void OnExit(ExitEventArgs e)
{
#if GRAFT_TEST
    Graft.Instrumentation.Agent.Stop();
#endif
    base.OnExit(e);
}
```

商用コントロールなど、組み込みの対応表に無い型は `WpfControlActions` で操作を足します。ハンドラが `true` を返すとその操作は終わり、`false` なら従来のネイティブ → Peer → SendInput に進みます。より具体的な型の登録が優先されます。Telerik / DevExpress / Syncfusion の実装は同梱しません。

```csharp
#if GRAFT_TEST
Graft.Instrumentation.Wpf.WpfControlActions.RegisterInvoke<MyVendorGrid>(grid =>
{
    grid.CommitEdit();
    return true;
});
#endif
```

有効化:

```powershell
dotnet build -p:GraftTest=true
# またはサンプルと同じ便利構成名
dotnet build -c GraftTest
```

`GraftTest=true`（または `-c GraftTest`）のときだけ、対象アプリと `Graft.Instrumentation` / `Graft.Instrumentation.Wpf` に記号 `GRAFT_TEST` が付きます。Debug / Release の参照には `Agent.Start`、パイプサーバー、WPF の Harmony パッチは入りません。`GRAFT_TEST` が無いコンパイルで `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` を呼び出すか参照すると（デリゲート参照を含む）Analyzer **GRAFT001** がエラーになります。Debug 構成への自動紐づけはありません。

実行時はさらに `GRAFT_ENABLE=1` が無い限りパイプを立てません。`Application.LaunchAsync` がこの環境変数（パイプ名・トークン含む）を付与します。

### 2. テスト側

テストプロジェクトは `Graft.Core` だけを参照します。

```csharp
using Graft.Core;

await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = @"path\to\YourApp.csproj",
        Configuration = "GraftTest",
        Timeout = TimeSpan.FromSeconds(60),
    }
);

await app.GetByAutomationId("SampleButton").InvokeAsync();
await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");
```

`AppPath` に `.csproj` を渡すと `dotnet run -c GraftTest` 相当で起動します。exe パスも渡せます。

### 既に起動しているプロセスへ接続する

公開の主経路は `Application.LaunchAsync` です。別のランチャーが既にエージェント有効で対象アプリを起動しており、呼び出し側がパイプ名と接続トークンを知っているときは、`Application.ConnectAsync` を使います。

`GraftTest=true`（または `-c GraftTest`）でビルドした対象アプリに、次の環境変数を渡して起動します。

```powershell
$env:GRAFT_ENABLE = "1"
$env:GRAFT_PIPE_NAME = "my-app-pipe"
$env:GRAFT_CONNECT_TOKEN = "your-secret-token"
```

テスト側から接続します。

```csharp
using Graft.Core;

await using var connection = await Application.ConnectAsync(
    pipeName: "my-app-pipe",
    token: "your-secret-token",
    timeout: TimeSpan.FromSeconds(10)
);

var tree = await connection.GetTreeAsync();
await connection.InvokeAsync("SampleButton");
```

`ConnectAsync` が返すのは低レベル RPC 面の `AgentConnection` で、`GraftSession` ではありません。`GetBy*`、Wait/Expect ポーリング、自己修復、`treeDiff`、`SoftAssert`、`Timeline` は付きません。エージェントの同時接続は 1 クライアントのみ（同一ユーザー ACL）で、切断後の再接続とハンドシェイクはできます。`AgentConnection` の Dispose はパイプだけを閉じ、対象プロセスは終了しません。

## よく使う操作

```csharp
// 探索（リレーショナルな絞り込みも含む）
app.GetByAutomationId("SaveButton");
app.GetByName("OK");
app.GetByControlType("Button");
app.GetByControlType("ListBoxItem").HasText("Buy milk").ChildByName("Delete");

// 操作
await app.GetByAutomationId("NameBox").SetValueAsync("hello");
await app.GetByAutomationId("AgreeCheck").ToggleAsync();
await app.GetByAutomationId("ItemList").SelectAsync(0);
await app.GetByAutomationId("ItemList").SelectAsync("表示名");
await app.GetByAutomationId("FileMenu").SelectMenuAsync("id1/id2/leaf");

// モーダル（素の InvokeAsync で ShowDialog を開くとハングしうる）
var detail = await app.GetByAutomationId("AddButton").InvokeOpeningWindowAsync();

// OS ダイアログはアプリ側の素の API のまま。テスト側で Arm
await app.ArmOpenFileAsync(@"C:\data\import.json");
_ = await app.GetByAutomationId("ImportButton")
    .InvokeOpeningWindowAsync(waitForNewWindow: false);

// 期待
await app.GetByAutomationId("StatusText").ExpectNameAsync("Saved");
await app.GetByControlType("ListBoxItem").ExpectCountAsync(3);
await app.GetByAutomationId("Row").WaitForAsync();
var toast = await app.GetByAutomationId("ToastBanner").WaitForTransientAsync();
await app.WaitForWindowAsync(automationId: "Main");
await app.ExpectScreenshotAsync(@"baselines\main.png");
```

既定タイムアウトはアクション前待ち 5 秒 / Expect 10 秒 / 起動+Handshake 30 秒（`LaunchOptions` / `WaitOptions` で上書き可）。

失敗時は `GraftException.Report` にステップ・期待値・セレクタ・直近操作・ツリー・スクリーンショット参照が付きます。直前に成功した操作があるときは `treeDiff`（追加・削除・属性変更）も付きます。`GraftSession.IncludeTreeDiff = false` で外せます。セレクタ解決に失敗すると、信頼できる代替がある場合だけ一度自己修復します。

複数の Expect を 1 回の実行でまとめて見るときは `SoftAssert` を使います。`Check` は `GraftException` だけを貯め、スコープの破棄時に `expect.failed` を 1 回投げます。集約レポートの `failures` に個別の `FailureReport` が入ります。`Check` の外は従来どおり最初の失敗で止まります。

```csharp
await using (var soft = app.SoftAssert())
{
    await soft.Check(app.GetByAutomationId("StatusText").ExpectNameAsync("Saved"));
    await soft.Check(app.GetByAutomationId("CountText").ExpectNameAsync("1"));
}
```

`SetValueAsync` と `SendKeysAsync` は待ちません。入力の途中でデバウンスを動かしたいときは `TypeHumanAsync` を使います。1文字ずつ送り、文字の間だけ待ちます。その待ちは UI スレッドの外なので、`TextChanged` のタイマーが文字の間に動きます。既存の文字は消しません。

```csharp
await app.GetByAutomationId("SearchBox").TypeHumanAsync("tokyo", TimeSpan.FromMilliseconds(40));
```

UI スレッドを止めずに滑らかなカーソル移動・長押しクリック・段階的ホイール操作を行いたいときは、`MoveHumanAsync` / `ClickHumanAsync` / `DoubleClickHumanAsync` / `DragHumanAsync` / `WheelHumanAsync` を使います。既存の即時操作（`InvokeAsync` / `RightClickAsync` / `DoubleClickAsync` / `HoverAsync` / `DragAsync` / `ClickAtAsync` / `WheelAsync`）は変更しません。

Windows Explorer を操作せずに WPF の `AllowDrop="True"` ターゲット（`DataFormats.FileDrop`）をテストしたいときは、`DropFilesAsync(paths)`（Scenario `dropFiles`、MCP `graft_drop_files` — `McpPathPolicy` によるパス制限あり）を使います。

`SendInput` やフォアグラウンドフォーカスを使わずにクリップボード経由で in-process 貼り付けを行うには、`PasteAsync(text, options?)`（Scenario `paste`、MCP `graft_paste`）を使います。既定では貼り付け後に元のクリップボード内容を復元し（`PasteOptions.RestoreClipboard = true`）、`PasswordBox` 対象または `Redact = true` のときはログ・タイムライン・失敗レポート・MCP 出力から貼り付けテキストをマスクします。

### 操作タイムライン（任意）

```csharp
Timeline = new TimelineOptions
{
    OutputDirectory = timelineDir,
    Retention = TimelineRetention.Always, // または OnFailure
}
```

Dispose 後に `index.html` と `frames/*.png` が出力されます。

## アーキテクチャ

```
[Graft.Core / Graft.McpServer]
   │  名前付きパイプ（同一ユーザー ACL）
   │  4 byte 長さプレフィックス + JSON
   ▼
[対象アプリ内: Graft.Instrumentation.Wpf]
   ├─ Visual Tree Walker
   ├─ ネイティブ API → Peer → SendInput
   └─ パイプサーバー（GRAFT_ENABLE=1 のときだけ）
```

本番誤混入防止は 3 段です。

1. **コンパイル時:** `GRAFT_TEST` 外では `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` API 自体が存在しない
2. **Analyzer:** `GRAFT_TEST` 未定義での `Agent.Start`、`WpfGraft.Use`、`WpfControlActions` の呼び出し・参照（デリゲート参照を含む）は GRAFT001（Error）
3. **実行時:** `GRAFT_ENABLE=1` が無い限りパイプを立てない

### 既知の制限

- **一般の `HwndHost`（WebView2 以外）配下:** Visual Tree Walker は WPF のビジュアルツリーを歩くため、WinForms やネイティブ Win32 子ウィンドウをホストする `HwndHost` はホスト要素までしか見えません。`WebView2`（`Microsoft.Web.WebView2.Wpf.WebView2`）は、`CoreWebView2` 初期化済みのときにリフレクション経由のインプロセス CDP で `getTree` への DOM サブツリー統合と基本操作（`invoke` / `setValue`）に対応します。
- **SendInput 系の操作:** 実デスクトップへの入力注入のため、対話セッションが必要で、複数アプリを並列起動するとフレークします。テストプロジェクトをまたぐ実行は `-m:1` が必要です。1 つのテストプロジェクト内は `Graft.TestUtilities` のコレクションで直列化できます（下記）。

テストプロジェクト（`Graft.Core` と `Graft.TestUtilities` を参照）での雛形です。`CollectionDefinition` はテストアセンブリに置きます。

```csharp
public sealed class TodoAppFixture : Graft.TestUtilities.GraftAppFixture
{
    protected override Graft.Core.LaunchOptions CreateLaunchOptions() => new()
    {
        AppPath = @"path\to\App.csproj",
        Configuration = "GraftTest",
    };
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TodoAppCollection : ICollectionFixture<TodoAppFixture>
{
    public const string Name = "TodoApp";
}

[Collection(TodoAppCollection.Name)]
public sealed class TodoTests
{
    private readonly Graft.Core.GraftSession _session;

    public TodoTests(TodoAppFixture fixture) => _session = fixture.Session;
}
```

## その他の入口

Fluent API と同じ内部操作モデルに、次も載ります。

| 入口          | 場所                                                                       | 用途                                                                                                |
| ------------- | -------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------- |
| Scenario JSON | `ScenarioJson.ParseFile` → `ScenarioRunner.RunAsync`                       | 宣言的シナリオ（`group` ステップ対応）。契約は [`docs/scenario.schema.json`](docs/scenario.schema.json) |
| MCP           | `Graft.McpServer`（`graft-mcp` .NET ツール、`src/Graft.McpServer`、stdio） | LLM / エージェント向け。`graft_launch`、`graft_get_diagnostics`、`graft_advance_time` など原子ツール |

MCP サーバーは呼び出し元（LLM）を半信頼として扱い、受け取ったファイルパス（起動する `appPath` と `workingDirectory`、Scenario の `launch.workingDirectory`、読み込む Scenario、スクリーンショットの保存先、`expectScreenshot` のベースラインと差分出力先、ダイアログ Arm のパス）を**許可ルート配下**に制限します。既定の許可ルートはサーバーの作業ディレクトリです。追加する場合は `GRAFT_MCP_ALLOWED_ROOTS`（`Path.PathSeparator` 区切り）、制限を外す場合は `GRAFT_MCP_ALLOW_ANY_PATH=1` をサーバーの環境変数に設定してください。

## リポジトリ構成

```
src/
  Graft.Instrumentation/         共有エージェント（パイプ、入力、契約）
  Graft.Instrumentation.Wpf/     WPF アダプタ + Graft.props/targets
  Graft.Instrumentation.Analyzer GRAFT001
  Graft.Protocol/                ワイヤ／ツリーの共有スキーマ
  Graft.Core/                    Launch、セレクタ、Wait/Expect、Scenario
  Graft.TestUtilities/           xUnit の共有アプリフィクスチャ
  Graft.McpServer/               MCP ホスト（stdio、`graft-mcp` .NET ツール）
tests/sample-apps/               SampleApp.Core / SampleCliApp / SampleWpfApp (+ .Tests / .FlaUI.Tests)
tools/Graft.SmokeClient/         Handshake + GetTree の手動検証
```

設計の正本は [`docs/design.md`](docs/design.md) です。WPF 機能ギャップ表は [`docs/competitive-gap.md`](docs/competitive-gap.md) です。

## 開発

```powershell
dotnet tool restore
dotnet csharpier format .
dotnet build Graft.slnx
dotnet test Graft.slnx -m:1
```

- フォーマッタ: CSharpier
- コミット: Conventional Commits（`type(scope): 件名`。件名は英語）
- `src/` の公開 API は XML ドキュメント必須
- テストの Fact / Theory は `summary` + `remarks`（Preconditions / Steps / Expected）
- 貢献手順: [CONTRIBUTING.ja.md](CONTRIBUTING.ja.md)

### CI

GitHub Actions の **CI**（`windows-latest`）はフォーマット、ビルド、アプリ起動なしのテストです。SendInput を使う全解 E2E はインタラクティブな Windows セッションが必要なため、セルフホスト runner を用意したときだけ **UI** workflow が `main` で走ります（fork の PR では動きません）。Graft は仮想ディスプレイを提供しません。詳細は [CONTRIBUTING.ja.md](CONTRIBUTING.ja.md#ci) です。

## ライセンス

[MIT](LICENSE)

脆弱性の報告は [SECURITY.md](SECURITY.md) へお願いします。
