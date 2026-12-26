# 最初の WPF アプリをテストする

このチュートリアルでは、WPF アプリに Graft を導入し、3 つのコントロールに自動化 ID を付け、xUnit テストを書いて失敗レポートまで確認します。完了すると、UI テストが通り、エージェントコードを含まないクリーンな `Release` ビルドが得られます。

## 前提条件

- .NET 8 SDK 以降がインストールされた Windows 環境。
- `net8.0-windows` または `net10.0-windows` をターゲットにした既存の WPF アプリケーションプロジェクト（`MyApp.csproj`）。
- `net8.0` または `net10.0` をターゲットにした xUnit テストプロジェクト（`MyApp.Tests.csproj`）。

## 1. パッケージをインストールする

WPF アプリプロジェクトに `Graft.Instrumentation.Wpf` を、テストプロジェクトに `Graft.Core` をインストールします。プロトコルのハンドシェイクを成功させるため、Graft パッケージのバージョンはすべて揃えてください。

```powershell
dotnet add MyApp/MyApp.csproj package Graft.Instrumentation.Wpf
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Core
```

両方の `.csproj` に同じバージョンの `PackageReference` が追加されていれば準備完了です。全パッケージの一覧とバージョンのルールは[パッケージと MSBuild](../reference/packages-and-msbuild.md)を参照してください。

## 2. `GraftTest` ビルド構成を有効にする

`MyApp/MyApp.csproj` を開き、`GraftTest` 構成でビルドしたときだけ `GraftTest` プロパティを `true` にする条件付き `PropertyGroup` を追加します。

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
  <GraftTest>true</GraftTest>
</PropertyGroup>
```

一度 `GraftTest` 構成でビルドして、MSBuild ターゲットが正しく解決されるか確かめます。

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
```

ビルドが通り、`MyApp/bin/GraftTest/` 配下に `0Harmony.dll` がコピーされていれば正常です。通常の `Debug` と `Release` ビルドでは `GraftTest` が未設定のため、NuGet は中身を削ぎ落とした `lib/` アセンブリを使います。アセット切り替えの仕組みは[パッケージと MSBuild](../reference/packages-and-msbuild.md)で確認できます。

## 3. `#if GRAFT_TEST` の内側でエージェントを起動・停止する

`MyApp/App.xaml.cs` を開き、`Graft.Instrumentation` と `Graft.Instrumentation.Wpf` をインポートしたうえで、`#if GRAFT_TEST` 内に WPF プロバイダーの登録とエージェントの起動・停止を書きます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#first-app-startup -->
```csharp
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

#if GRAFT_TEST
            WpfGraft.Use();
            Agent.Start();
#endif
        }

        protected override void OnExit(ExitEventArgs e)
        {
#if GRAFT_TEST
            Agent.Stop();
#endif
            base.OnExit(e);
        }
```

`WpfGraft.Use()` は WPF のビジュアルツリー走査、アクションディスパッチ、スクリーンショット撮影、ダイアログフックを登録します。`Agent.Start()` は、ランチャー側で `GRAFT_ENABLE=1` が設定されていない限り即座に戻ります。

`GraftTest` と `Release` の両方でビルドし直して動作を確認します。

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
dotnet build MyApp/MyApp.csproj -c Release
```

どちらのビルドも成功するはずです。もし `#if GRAFT_TEST` を外すと、同梱のアナライザーがコンパイルエラー `GRAFT001` を出すため、エージェントの呼び出しが本番ビルドに混入しません。`GRAFT001` で保護されるメソッド一覧は[Instrumentation API](../reference/instrumentation-api.md)を参照してください。

`Release` ビルド後に `MyApp/bin/Release/` を確認し、`0Harmony.dll` がどこにも出力されていないことを確かめてください。

## 4. XAML に自動化 ID を付ける

`MyApp/MainWindow.xaml` を開き、入力欄・ボタン・出力ラベルに `AutomationProperties.AutomationId` を割り当てます。

```xml
<StackPanel Margin="16">
  <TextBox x:Name="NameInput" AutomationProperties.AutomationId="NameInput" />
  <Button
    x:Name="GreetButton"
    AutomationProperties.AutomationId="GreetButton"
    Content="Greet"
    Click="OnGreetClick"
  />
  <TextBlock x:Name="GreetingText" AutomationProperties.AutomationId="GreetingText" />
</StackPanel>
```

`MyApp/MainWindow.xaml.cs` にクリックハンドラーを実装し、`GreetButton` を押したら `GreetingText.Text` に `$"Hello, {NameInput.Text}"` を設定するようにします。

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
```

エラーなしでビルドが通り、アプリを起動すると挨拶ウィンドウが動くはずです。

## 5. 最初の UI テストを書いて実行する

`MyApp.Tests` にテストメソッドを追加し、`appPath` に `MyApp/MyApp.csproj` のフルパスを渡します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#first-app-test -->
```csharp
await using var app = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = appPath,
        Configuration = LaunchOptions.DefaultConfiguration,
        Timeout = TimeSpan.FromSeconds(60),
    }
);

await app.GetByAutomationId("NameInput").SetValueAsync("Ada");
await app.GetByAutomationId("GreetButton").InvokeAsync();
await app.GetByAutomationId("GreetingText").ExpectNameAsync("Hello, Ada");
await app.ExpectNoBindingErrorsAsync();
```

`Application.LaunchAsync` は `GRAFT_ENABLE=1`、一意な名前付きパイプ、接続トークンを設定して対象アプリを起動し、ハンドシェイクを完了します。`ExpectNoBindingErrorsAsync` は、一連の操作中に WPF がデータバインディングエラーを記録していた場合にテストを失敗させます。

ソリューションルートからテストを実行します。

```powershell
dotnet test MyApp.Tests/MyApp.Tests.csproj
```

1 件のテストが成功するはずです。`await using` ブロックを抜けると、`GraftSession.DisposeAsync` がグレースフルシャットダウンを要求して名前付きパイプを閉じます。

## 6. 失敗レポートを確認する

タイムアウト内に期待値と一致しない場合、Graft は安定したエラーコードと任意の `FailureReport` を持つ `GraftException` をスローします。例外をキャッチすると、シリアライズした失敗レポートを出力できます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#first-app-failure-report -->
```csharp
try
{
    await app.GetByAutomationId("GreetingText").ExpectNameAsync("Unexpected");
}
catch (GraftException ex)
{
    Console.WriteLine($"Error code: {ex.Code}");
    if (ex.Report is not null)
    {
        Console.WriteLine(FailureReportJson.Serialize(ex.Report));
    }
}
```

このコードを実行すると、`Error code: expect.failed` に続いて JSON が出力されます。JSON には `step`、`expected`、`actual`、`recentOperations`、`tree`、`treeDiff`、そして失敗時に撮影した PNG を指す `screenshotPath` が含まれます。`FailureReport` の各フィールドは[Core API](../reference/core-api.md)、すべてのエラーコードは[プロトコルとエラーコード](../reference/protocol-and-error-codes.md)を参照してください。

## 次のステップ

次は[ダイアログ、ウィンドウ、グリッドをテストする](test-dialogs-windows-and-grids.md)に進み、OS のファイルダイアログ、モーダルウィンドウ、仮想化 `DataGrid` の操作を学びましょう。
