# パッケージと MSBuild

Graft は [MIT License](https://github.com/YUKIKEDA/Graft/blob/main/LICENSE) の下、9 つの NuGet パッケージを統一バージョン `0.1.0` で公開しています。このページでは、各パッケージ、`GRAFT_TEST` ビルドを制御する MSBuild プロパティとターゲット、アナライザールール `GRAFT001`、およびパッケージ全体で使用される環境変数の一覧を示します。

ドキュメントの索引は[ドキュメントホーム](../README.md)、コントローラーとエージェント間で共有されるワイヤ契約は[プロトコルとエラーコード](protocol-and-error-codes.md)を参照してください。

## パッケージ

すべてのライブラリパッケージは、特に注記がない限り、null 許容参照型を有効にし、XML ドキュメントを出力し、決定論的ソースを含め、シンボルを `.snupkg` としてパックします。

| パッケージ ID | ターゲットフレームワーク | パッケージ種別 | シンボル（`.snupkg`） | プロジェクトと主な依存関係 | 役割 |
| --- | --- | --- | --- | --- | --- |
| `Graft.Protocol` | `net8.0`, `net10.0` | ライブラリ | あり | なし | ワイヤメッセージのエンベロープ、メソッド名、エラーコード、フレーミング、キーコードの解析、セレクターのスコアリングを提供します。 |
| `Graft.Core` | `net8.0`, `net10.0` | ライブラリ | あり | `Graft.Protocol` | アプリの起動、要素の検索、シナリオの実行、PNG ベースラインの比較を行うフレームワーク非依存のコントローラー SDK です。 |
| `Graft.Docs` | `net8.0`, `net10.0` | ライブラリ | あり | `Graft.Core` | スクリーンショット注釈ビルダー、SVG オーバーレイレンダラー、サイドカー JSON モデルを提供する純マネージドライブラリです。 |
| `Graft.Docs.Skia` | `net8.0`, `net10.0` | ライブラリ | あり | `Graft.Docs`, `SkiaSharp`, `SkiaSharp.NativeAssets.Win32`, `SkiaSharp.NativeAssets.Linux` | ピクセル単位の墨消し（レダクション）と CJK フォントフォールバックを備え、焼き込み済み PNG を生成するオプションの SkiaSharp レンダラーです。 |
| `Graft.Instrumentation` | `net8.0`, `net10.0` | `buildTransitive/` およびアナライザー付きライブラリ | あり | `Graft.Protocol`, 埋め込み `Graft.Instrumentation.Analyzer` | 共通のインプロセスエージェントコア、名前付きパイプサーバー、ダイアログフックを提供します。 |
| `Graft.Instrumentation.Analyzer` | `netstandard2.0` | Roslyn アナライザー（`DevelopmentDependency`） | なし（`IncludeBuildOutput=false`） | `Microsoft.CodeAnalysis.CSharp`（`PrivateAssets="all"`） | `analyzers/dotnet/cs` 配下に `GRAFT001` を同梱します。 |
| `Graft.Instrumentation.Wpf` | `net8.0-windows`, `net10.0-windows` | `buildTransitive/` およびアナライザー付き WPF ライブラリ（`UseWPF=true`） | あり | `Graft.Instrumentation`, プライベート `Lib.Harmony`, 埋め込み `Graft.Instrumentation.Analyzer` | インプロセスエージェント向けの WPF アダプター、ビジュアルツリー走査、スクリーンショット取得、Harmony ダイアログパッチを提供します。 |
| `Graft.McpServer` | `net8.0`（`RollForward=Major`） | .NET ツール（`PackAsTool=true`, コマンド `graft-mcp`） | なし | `Graft.Core`, `Graft.Docs`, `Microsoft.Extensions.Hosting`, `ModelContextProtocol` | stdio トランスポート上で動作する Model Context Protocol ホストです。 |
| `Graft.TestUtilities` | `net8.0`, `net10.0` | ライブラリ | あり | `Graft.Core`, `xunit.extensibility.core` | 起動済みアプリのテストをコレクション単位で直列実行するための xUnit フィクスチャヘルパーです。 |

各ライブラリの API 詳細は、[Core API](core-api.md)、[Instrumentation API](instrumentation-api.md)、[ドキュメント注釈 API](docs-annotation-api.md)、および [MCP サーバー](mcp-server.md)を参照してください。

## バージョニングとプロトコル互換性

9 つのパッケージはすべて統一バージョン `0.1.0` を共有します。`1.0.0` より前のマイナーリリースでは、パブリック API に破壊的変更が入る場合があります。

`Graft.Core`、`Graft.Instrumentation`、`Graft.Instrumentation.Wpf` は必ず一致するバージョンをインストールしてください。セッション開始時にコントローラーとエージェントが `ProtocolVersion.Current`（現在は `1`）を比較し、不一致の場合はエラーコード `protocol.versionMismatch` で `handshake` 呼び出しを終了します。ハンドシェイク契約の詳細は[プロトコルとエラーコード](protocol-and-error-codes.md)を参照してください。

## MSBuild プロパティとシンボル

通常の `Debug` および `Release` ビルドではインプロセスエージェントは無効です。`GraftTest` プロパティまたは `GraftTest` 構成で明示的に有効化する必要があります。

| 名前 | 種別 | 既定値 | 動作 |
| --- | --- | --- | --- |
| `Configuration` | MSBuild プロパティ | SDK 既定値（`Debug`） | `GraftTest` が設定されており、かつ `GraftTest` プロパティが空の場合、同梱の `.props` ファイルが `GraftTest` を `true` に設定します。`Debug` と `Release` では `GraftTest` を設定しません。 |
| `GraftTest` | MSBuild プロパティ | 空（無効） | `true` に設定すると、同梱の `.targets` ファイルが `GRAFT_TEST` を定義し、`lib/` の DLL を計装済み `grafttest/` の DLL に差し替えます。 |
| `GRAFT_TEST` | プリプロセッサシンボル | 未定義 | `GraftTest` が `true` のときに `DefineConstants` へ追加されます。コンパイルされたエージェント API のガードになり、`GRAFT001` を満たします。 |
| `GraftEmbedAnalyzer` | 内部 MSBuild プロパティ | `Graft.Instrumentation` と `Graft.Instrumentation.Wpf` では `true` | これら 2 つの NuGet パッケージ内の `analyzers/dotnet/cs` へ `Graft.Instrumentation.Analyzer.dll` をパックするかどうかを制御します。 |
| `_GraftInstrumentationTestTfm` | 内部 MSBuild プロパティ | `TargetFrameworkVersion >= 10.0` の場合は `net10.0`、それ以外は `net8.0` | `Graft.Instrumentation` の `grafttest/` サブフォルダーを選択します。 |
| `_GraftWpfTestTfm` | 内部 MSBuild プロパティ | `TargetFrameworkVersion >= 10.0` の場合は `net10.0-windows`、それ以外は `net8.0-windows` | `Graft.Instrumentation.Wpf` の `grafttest/` サブフォルダーを選択します。 |

利用側の `.csproj` では、条件付きプロパティグループで有効化します。

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
	<GraftTest>true</GraftTest>
</PropertyGroup>
```

プロジェクトファイルを変更せず、コマンドラインから有効化することもできます。

```powershell
dotnet build -p:GraftTest=true
dotnet build -c GraftTest
```

## パッケージアセット構成と差し替え動作

`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` はどちらも、縮小版アセンブリを `lib/` に、計装済みアセンブリを `grafttest/` に格納しています。NuGet は既定で `lib/` を参照するため、`Release` ビルドにはエージェントコード、名前付きパイプサーバー、Harmony パッチ、および `0Harmony.dll` が含まれません。

| パッケージ | `lib/` の内容（既定のビルド） | `grafttest/` の内容（`GraftTest=true`） |
| --- | --- | --- |
| `Graft.Instrumentation` | `Agent.Start` やパイプサーバーのロジックを含まない縮小版 `Graft.Instrumentation.dll` | `grafttest/net8.0/Graft.Instrumentation.dll` および `grafttest/net10.0/Graft.Instrumentation.dll` |
| `Graft.Instrumentation.Wpf` | 内部マーカー型 `WpfInstrumentationAssembly` のみを含む縮小版 `Graft.Instrumentation.Wpf.dll` | `grafttest/net8.0-windows/` および `grafttest/net10.0-windows/`（それぞれ `Graft.Instrumentation.Wpf.dll` と `0Harmony.dll` を格納） |

`Graft.Instrumentation.Wpf.csproj` では `Lib.Harmony` が `PrivateAssets="all"` で宣言されているため、利用側の `Release` ビルドに推移的 NuGet 依存として `Lib.Harmony` が入ったり、`0Harmony.dll` が出力へコピーされたりすることはありません。

```mermaid
flowchart TD
	Start["利用者側のビルド開始"]
	Check{"GraftTest == true?"}
	Lib["lib/<tfm>/ の縮小 DLL を使用（エージェントなし、0Harmony.dll なし）"]
	Swap["UseGraftTest* ターゲットが grafttest/<tfm>/ の DLL と 0Harmony.dll に差し替え"]
	Define["DefineConstants に GRAFT_TEST を定義"]
	State["*.deps.json を無効化するため graft.test.state を書き込み"]

	Start --> Check
	Check -- "いいえ (Debug, Release)" --> Lib --> State
	Check -- "はい (GraftTest=true)" --> Define --> Swap --> State
```

### パッケージに同梱される MSBuild ファイル

リポジトリ内のソースファイルは、直接および推移的な利用者に NuGet が自動インポートできるよう、`buildTransitive/` へパックする際にリネームされます。

| パッケージ | ソースパス | パッケージ内パス |
| --- | --- | --- |
| `Graft.Instrumentation` | `src/Graft.Instrumentation/build/Graft.Instrumentation.props` | `buildTransitive/Graft.Instrumentation.props` |
| `Graft.Instrumentation` | `src/Graft.Instrumentation/build/Graft.Instrumentation.targets` | `buildTransitive/Graft.Instrumentation.targets` |
| `Graft.Instrumentation.Wpf` | `src/Graft.Instrumentation.Wpf/build/Graft.props` | `buildTransitive/Graft.Instrumentation.Wpf.props` |
| `Graft.Instrumentation.Wpf` | `src/Graft.Instrumentation.Wpf/build/Graft.targets` | `buildTransitive/Graft.Instrumentation.Wpf.targets` |

Graft リポジトリ内では、`Graft.Instrumentation.csproj` と `Graft.Instrumentation.Wpf.csproj` が `src/Graft.Instrumentation/build/GraftAgent.props` を直接インポートしているため、ローカルビルドでも同じ `Configuration=GraftTest` と `GRAFT_TEST` の規則が適用されます。

### 差し替えと無効化のターゲット

同梱の `.targets` ファイルには、次の MSBuild ターゲットが定義されています。

| ターゲット | パッケージ | 実行タイミング | 動作 |
| --- | --- | --- | --- |
| `UseGraftTestWpfAssets` | `Graft.Instrumentation.Wpf` | `AfterTargets="ResolvePackageAssets"` | `RuntimeCopyLocalItems` から `lib/` のランタイムエントリを削除し、`grafttest/<tfm>/Graft.Instrumentation.Wpf.dll` および存在する場合は `0Harmony.dll` を追加します。 |
| `UseGraftTestWpfReferences` | `Graft.Instrumentation.Wpf` | `BeforeTargets="ResolveAssemblyReferences"` | コンパイル時の `Reference` エントリを `grafttest/<tfm>/Graft.Instrumentation.Wpf.dll`（`Private="false"`）に置き換えます。 |
| `_WriteGraftWpfTestState` | `Graft.Instrumentation.Wpf` | `BeforeTargets="GenerateBuildDependencyFile;GeneratePublishDependencyFile"` | `<IntermediateOutputPath>graft.test.state` に `true` または `false` を書き込み、`MSBuildAllProjects` に追加して、`GraftTest` の切り替え時に双方向で `*.deps.json` を無効化します。 |
| `_ForceGraftWpfPublishCopy` | `Graft.Instrumentation.Wpf` | `AfterTargets="ComputeResolvedFilesToPublishList"`, `BeforeTargets="_ComputeResolvedFilesToPublishTypes"` | 差し替え後の DLL のタイムスタンプが古くても増分パブリッシュでスキップされないよう、`Graft.Instrumentation.Wpf.dll` の `CopyToPublishDirectory` を `Always` に設定します。 |
| `PassGraftTestToInstrumentation` | `Graft.Instrumentation.Wpf` | `DependsOnTargets="IncludeTransitiveProjectReferences"`, `BeforeTargets="AssignProjectConfiguration"` | `GraftTest` が `true` かつ `ProjectAssetsFile` が存在するときに実行されます。ファイル名が `Graft.Instrumentation` または `Graft.Instrumentation.Wpf` の直接・推移的 `ProjectReference` 項目の `AdditionalProperties` に `Configuration=GraftTest` を追記します。 |
| `UseGraftTestInstrumentationAssets` | `Graft.Instrumentation` | `AfterTargets="ResolvePackageAssets"` | `RuntimeCopyLocalItems` 内の `lib/` ランタイムエントリを `grafttest/<tfm>/Graft.Instrumentation.dll` に置き換えます。 |
| `UseGraftTestInstrumentationReferences` | `Graft.Instrumentation` | `BeforeTargets="ResolveAssemblyReferences"` | コンパイル時の `Reference` エントリを `grafttest/<tfm>/Graft.Instrumentation.dll`（`Private="false"`）に置き換えます。 |
| `_WriteGraftInstrumentationTestState` | `Graft.Instrumentation` | `BeforeTargets="GenerateBuildDependencyFile;GeneratePublishDependencyFile"` | `<IntermediateOutputPath>graft.test.state` に `true` または `false` を書き込み、`MSBuildAllProjects` に追加して `*.deps.json` を無効化します。 |
| `_ForceGraftInstrumentationPublishCopy` | `Graft.Instrumentation` | `AfterTargets="ComputeResolvedFilesToPublishList"`, `BeforeTargets="_ComputeResolvedFilesToPublishTypes"` | 増分パブリッシュを正しく機能させるため、`Graft.Instrumentation.dll` の `CopyToPublishDirectory` を `Always` に設定します。 |

### `ProjectReference` の転送

利用側の `.csproj` 内に書かれた非グローバルの `<GraftTest>true</GraftTest>` プロパティは、参照先プロジェクトへ自動的には伝播しません。`PassGraftTestToInstrumentation` は、`Graft.Instrumentation` または `Graft.Instrumentation.Wpf` への直接または推移的 `ProjectReference` を持つ NuGet 利用者に対し、`AdditionalProperties` に `Configuration=GraftTest` を設定してこの伝播を行います。

`Graft.Instrumentation.Wpf.csproj` 内でも、`GraftTest` が `true` または `Configuration` が `GraftTest` のとき、`Graft.Instrumentation.csproj` への `ProjectReference` に `Configuration=GraftTest` を渡します。これにより、ソリューションビルドで WPF アダプターだけが `GraftTest` になり、`Graft.Instrumentation` が `Debug` のままになる事態を防ぎます。

Graft リポジトリ内で `Graft.Instrumentation.Wpf` を直接 `ProjectReference` してビルドする場合、NuGet の `buildTransitive/` ターゲットはインポートされません。代わりにルートの `Directory.Build.targets` が `AddGraft001Analyzer`（`BeforeTargets="AssignProjectConfiguration"`）で `Graft.Instrumentation.Analyzer` を接続し、`GraftEmbedAnalyzer` が `true` のときに `IncludeGraftAnalyzerInPackage` でアナライザー DLL を `analyzers/dotnet/cs` へパックします。

## アナライザールール `GRAFT001`

`Graft.Instrumentation.Analyzer` は Roslyn アナライザー `AgentStartRequiresGraftTestAnalyzer` を同梱しています。`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` の両方が `analyzers/dotnet/cs` にこのアナライザーを埋め込んでいるため、NuGet 利用者はアナライザーパッケージを個別に参照しなくても `GRAFT001` を受け取ります。

| 項目 | 値 |
| --- | --- |
| ルール ID | `GRAFT001` |
| タイトル | `Graft instrumentation API requires GRAFT_TEST` |
| カテゴリ | `Graft.Safety` |
| 既定の重大度 | `Error` |
| 既定で有効 | `true` |
| メッセージ形式 | `{0} requires the GRAFT_TEST preprocessor symbol. Enable GraftTest=true (or define GRAFT_TEST) for builds that reference it.` |

このアナライザーは、診断ノードを含む構文木にプリプロセッサシンボル `GRAFT_TEST` が定義されているかどうかだけを確認します。MSBuild 構成名を検査したり、`#if` 条件を構文的に解釈したりはしません。保護対象 API への呼び出し、メソッドグループ参照、デリゲートバインド、動的呼び出しは、`GraftTest` でない縮小アセンブリに対してコンパイルされた未解決の参照であっても `GRAFT001` を報告します。`nameof(...)` 内の式は対象外です。

| 保護対象の型 | 保護対象のメソッド |
| --- | --- |
| `Graft.Instrumentation.Agent` | `Start`, `Stop`, `Use`, `Reset` |
| `Graft.Instrumentation.Wpf.WpfGraft` | `Use`, `ResetForTests` |
| `Graft.Instrumentation.Wpf.WpfControlActions` | 解決できた場合はすべてのメソッド（未解決の縮小参照では `RegisterInvoke`, `RegisterSetValue`, `RegisterToggle`, `Clear`） |
| `Graft.Instrumentation.Wpf.WpfDialogHooks` | `RegisterOpenFolder`, `RegisterOpenFile`, `RegisterSaveFile`, `TryConsumeOpenFolder`, `TryConsumeOpenFile`, `TryConsumeSaveFile`, `Clear` |

## 環境変数

Graft はエージェント、コントローラー、および MCP サーバー全体で 6 つの環境変数を参照します。

| 変数 | 定義定数 | 受け付ける値 | 既定値 | コンポーネント | 動作 |
| --- | --- | --- | --- | --- | --- |
| `GRAFT_ENABLE` | `GraftEnvironmentNames.Enable` | `1` | 未設定（無効） | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | この変数が `1`（序数比較）と一致しない限り、`Agent.Start` は名前付きパイプを開かずに戻ります。 |
| `GRAFT_PIPE_NAME` | `GraftEnvironmentNames.PipeName` | 空でないパイプ名文字列 | 未設定 | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | エージェントが待ち受ける名前付きパイプ名です。`GRAFT_ENABLE=1` のときに未設定または空白のみの場合、`Agent.Start` は `InvalidOperationException` をスローします。 |
| `GRAFT_CONNECT_TOKEN` | `GraftEnvironmentNames.ConnectToken` | 空でないシークレット文字列 | 未設定 | `Graft.Instrumentation`, `Graft.Instrumentation.Wpf` | `handshake` 呼び出し時に必要なトークンです。`GRAFT_ENABLE=1` のときに未設定または空白のみの場合、`Agent.Start` は `InvalidOperationException` をスローします。 |
| `GRAFT_UPDATE_SNAPSHOTS` | `ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable` | `1` または `true`（大文字・小文字を区別しない） | 未設定（比較のみ） | `Graft.Core` | 設定されている場合、`ExpectScreenshotAsync` は不一致時に失敗する代わりにベースライン PNG を作成または上書きします。 |
| `GRAFT_MCP_ALLOWED_ROOTS` | `McpPathPolicy.AllowedRootsEnvironmentVariable` | `Path.PathSeparator`（Windows では `;`）区切りのディレクトリパス | MCP サーバーのカレント作業ディレクトリ | `Graft.McpServer` | アプリ起動パス、シナリオファイル、スクリーンショット出力先、ベースラインパス、ドロップパス、およびアーム済みダイアログパスを、指定ルート配下の正規パスに制限します。空または空白のみのリストを設定すると `GraftException`（`action.failed`）をスローします。 |
| `GRAFT_MCP_ALLOW_ANY_PATH` | `McpPathPolicy.AllowAnyPathEnvironmentVariable` | `1` | 未設定（制限有効） | `Graft.McpServer` | `1` のとき、許可ルートによるパス制限を無効化します。Windows デバイスパス（`\\?\`, `\\.\`）と NTFS 代替データストリームは引き続き拒否されます。 |

## 最小の起動例

以下のコンパイル済みスニペットは、`GraftTest=true` でビルドした対象アプリを起動し、`Graft.Core` 経由でコントロールを呼び出す最小例です。

<!-- sample: tests/Graft.Guide.Tests/Snippets/ReferenceSnippets.cs#launch-basic -->
```csharp
await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = appPath,
        Configuration = LaunchOptions.DefaultConfiguration,
        Timeout = TimeSpan.FromSeconds(60),
    }
);

await app.GetByAutomationId("SampleButton").InvokeAsync();
await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");
```
