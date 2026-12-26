# MSBuild を設定して本番ビルドをクリーンに保つ

Graft のパッケージを導入し、`GraftTest` ビルドを明示的に有効化します。エージェント呼び出しを `GRAFT_TEST` でガードし、`Release` 出力にエージェントコードや `0Harmony.dll` が混入しないことを確認します。

## パッケージを導入する

1. 対象アプリに WPF 用計装パッケージを追加します。

   ```powershell
   dotnet add MyApp/MyApp.csproj package Graft.Instrumentation.Wpf
   ```

   `Graft.Instrumentation.Wpf` は `Graft.Instrumentation` を推移的に取り込み、アナライザー規則 `GRAFT001` も同梱します。`Graft.Instrumentation.Analyzer` を個別に導入する必要はありません。

2. テストプロジェクトにコントローラーパッケージを追加します。

   ```powershell
   dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Core
   ```

`Graft.Core`、`Graft.Instrumentation`、`Graft.Instrumentation.Wpf` は同じバージョンを揃えて導入してください。起動時のハンドシェイクでプロトコルバージョンが一致しない場合、セッションはエラーコード `protocol.versionMismatch` で終了します。

## `GraftTest` ビルドを有効化する

通常の `Debug` と `Release` のビルドでは、エージェント、名前付きパイプサーバー、Harmony パッチ、`0Harmony.dll` を除いた軽量な `lib/` アセンブリが使われます。テストビルドではエージェントを明示的に有効化します。

対象アプリの `.csproj` に条件付き `PropertyGroup` を追加します。これで `dotnet build -c GraftTest` と `Application.LaunchAsync`（既定の構成は `GraftTest`）の両方で `GraftTest` が有効になります。

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
  <GraftTest>true</GraftTest>
</PropertyGroup>
```

プロジェクトファイルを編集せず、コマンドラインから有効化することもできます。

```powershell
dotnet build MyApp/MyApp.csproj -p:GraftTest=true
dotnet build MyApp/MyApp.csproj -c GraftTest
```

`Debug` 構成への自動連動はありません。`GraftTest=true` を指定したときだけ `GRAFT_TEST` が定義され、計装済みの `grafttest/` アセンブリへ切り替わります。

## 起動と終了の呼び出しをガードする

非 `GraftTest` ビルドでコンパイルエラーを防ぎ、アナライザー規則 `GRAFT001` を満たすため、保護対象のエージェント API 呼び出しはすべて `#if GRAFT_TEST` で囲みます。

`App.OnStartup` では、エージェントを起動する前に WPF アダプターを登録します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#startup-hook -->
```csharp
#if GRAFT_TEST
        Graft.Instrumentation.Wpf.WpfGraft.Use();
        Graft.Instrumentation.Agent.Start();
#endif
```

`App.OnExit` ではエージェントを停止します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#shutdown-hook -->
```csharp
#if GRAFT_TEST
        Graft.Instrumentation.Agent.Stop();
#endif
```

`Release` ビルドでは `WpfGraft`、`WpfControlActions`、`WpfDialogHooks`、`Agent.Start` を持たない削除済みアセンブリを参照してコンパイルします。`Graft.Instrumentation.Wpf` の参照は `#if GRAFT_TEST` 内で完全修飾するか、`using` ディレクティブごと `#if GRAFT_TEST` で囲んでください。

## 本番出力がクリーンであることを確認する

アプリを `Release` 構成でビルドし（発行済み出力を配布する場合は publish も実行し）、`0Harmony.dll` が含まれていないことを確認します。

```powershell
dotnet build MyApp/MyApp.csproj -c Release
Get-ChildItem MyApp/bin/Release -Recurse -Filter 0Harmony.dll
```

検索結果が 0 件になれば問題ありません。同じ構成のまま `GraftTest` のオン・オフを切り替えた場合、パッケージ同梱の MSBuild ターゲットが `<IntermediateOutputPath>graft.test.state` を書き出して双方向で `*.deps.json` を無効化し、差分 publish でも正しい DLL がコピーされるようにします。

`GraftTest` ビルドであっても、環境変数 `GRAFT_ENABLE` が `1` でない限り、`Agent.Start()` は名前付きパイプを開かずに即座に戻ります。

## このリポジトリ内で `ProjectReference` を使う

Graft リポジトリ内で `Graft.Instrumentation.Wpf` を `ProjectReference` として直接参照する場合、NuGet の `buildTransitive/` 自動インポートは効きません。対象アプリの `.csproj` で `Graft.props` と `Graft.targets` を明示的にインポートしてください。

```xml
<Import Project="...\src\Graft.Instrumentation.Wpf\build\Graft.props" />
<!-- ProjectReference to Graft.Instrumentation.Wpf -->
<Import Project="...\src\Graft.Instrumentation.Wpf\build\Graft.targets" />
```

テストプロジェクトから `Graft.Instrumentation` や `Graft.Instrumentation.Wpf` を `ProjectReference` で参照する場合は、ソリューションビルドで `Debug` 出力と `GraftTest` 出力が混在しないよう、参照に `AdditionalProperties="Configuration=GraftTest"` を付けてください。

## 関連リファレンス

- [Packages and MSBuild](../reference/packages-and-msbuild.md) では、全パッケージ、MSBuild プロパティ、ターゲット、`GRAFT001` の保護対象メンバー、環境変数を一覧にしています。
- [Instrumentation API](../reference/instrumentation-api.md) では、`GraftTest` の有無で存在するメンバーの違いをまとめています。
