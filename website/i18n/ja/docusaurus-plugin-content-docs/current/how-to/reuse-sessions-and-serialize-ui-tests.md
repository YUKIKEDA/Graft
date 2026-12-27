# セッションを再利用し、UI テストを直列実行する

テストごとに WPF プロセスを起動すれば分離は確実ですが、テスト数が増えると実行時間が伸びます。xUnit コレクション内で `GraftAppFixture` を使って起動済みのアプリを共有し、テスト間で状態をリセットします。複数アセンブリにまたがる UI テストは `-m:1` で直列実行してください。メンバー一覧は [Core API](../reference/core-api.md) と [Packages and MSBuild](../reference/packages-and-msbuild.md) を参照してください。

## テストごとの起動と共有フィクスチャを使い分ける

- グローバルなプロセス状態を変更するテスト、起動フラグを検証するテスト、または速度より分離を優先する小規模なスイートでは、各テスト内で `Application.LaunchAsync` を呼びます。
- 複数のテストが同じ起動構成を使い、UI 操作や診断クリアで既知の初期状態へ戻せる場合は、`GraftAppFixture` を継承して共有します。

## コレクションフィクスチャを定義する

`CollectionDefinitionAttribute` は sealed で継承されないため、`GraftAppFixture` のサブクラスと `[CollectionDefinition]` クラスの両方をテストアセンブリ内に定義します。コレクション内のテストが同時実行されないよう、`DisableParallelization = true` を設定してください。

1. `CreateLaunchOptions` をオーバーライドし、対象アプリの `LaunchOptions` を返します。
2. 必要に応じて `OnResetAsync` をオーバーライドし、診断バッファのクリアや初期画面への復帰処理を実装します。
3. `ICollectionFixture<T>` を実装する `public` なコレクション定義クラスにフィクスチャを紐づけます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#app-fixture-definition -->
```csharp
/// <summary>
/// Launches and resets the sample app once per collection.
/// </summary>
public sealed class SampleAppFixture : GraftAppFixture
{
    protected override LaunchOptions CreateLaunchOptions() =>
        new()
        {
            AppPath = Path.Combine(AppContext.BaseDirectory, "SampleApp.csproj"),
            Configuration = LaunchOptions.DefaultConfiguration,
            Timeout = TimeSpan.FromSeconds(60),
        };

    protected override async Task OnResetAsync(GraftSession session, CancellationToken cancellationToken)
    {
        await session.ClearDiagnosticsAsync(cancellationToken);
        await session.GetByAutomationId("ResetButton").InvokeAsync(cancellationToken);
    }
}

/// <summary>
/// Serializes tests that share <see cref="SampleAppFixture"/>.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SampleAppCollection : ICollectionFixture<SampleAppFixture>
{
    public const string Name = "SampleApp";
}
```

コンストラクターで `SampleAppFixture` を受け取る各テストクラスに `[Collection(SampleAppCollection.Name)]` を付与します。xUnit はコレクションの最初のテストの前に `InitializeAsync` を 1 回だけ呼び、最後のテストが終わった後に `DisposeAsync` を 1 回だけ呼びます。

## テスト間で状態をリセットする

各テストの冒頭または末尾で `fixture.ResetAsync()` を呼ぶと、`ConfigureReset` で登録したコールバックに続いて `OnResetAsync` が実行されます。コールバックを解除するときは `ConfigureReset` に `null` を渡してください。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#app-fixture-configure-reset -->
```csharp
fixture.ConfigureReset(
    async (session, ct) =>
    {
        await session.ResetClockAsync(ct);
        await session.GetByAutomationId("InputBox").SetValueAsync(string.Empty, ct);
    }
);

await fixture.ResetAsync();
await fixture.Session.GetByAutomationId("InputBox").ExpectValueAsync(string.Empty);
```

リセット処理はべき等に保ちます。前のテストがモーダルダイアログやサブウィンドウを開いたまま残す可能性がある場合は、メインウィンドウ上のコントロールを操作する前に `OnResetAsync` で閉じておきます。

## UI テストアセンブリを直列実行する

`DisableParallelization = true` が無効にするのは、1 つのテストアセンブリ内の並列実行だけです。ソリューションに `SendInput`、ウィンドウフォーカス、クリップボードを使うテストプロジェクトが 2 つ以上含まれていると、ノード並列数を制限しない限り MSBuild がアセンブリ同士を同時に実行してしまいます。

`dotnet test` に `-m:1` を渡して、テストアセンブリを 1 つずつ実行します。

```powershell
dotnet test MyApp.slnx -m:1
```

Graft 自体のソリューションテストを実行する場合も同じフラグを使います。

```powershell
dotnet test Graft.slnx -m:1
```

フィードバックを速く保つには、UI を伴わない単体テストプロジェクトとアプリ起動を伴う UI テストプロジェクトを分けるか、`--filter "Category!=UI"` で単体テストを絞り込み、UI スイートだけに `-m:1` を使う構成にしてください。
