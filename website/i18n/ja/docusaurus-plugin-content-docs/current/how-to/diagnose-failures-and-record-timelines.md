# 失敗を診断し、タイムラインを記録する

UI テストが失敗したとき、構造化された操作履歴、WPF の実行時診断、失敗レポート、タイムラインフレーム、スクリーンショット差分を集めておくと、最初の確認で原因を絞り込みやすくなります。型の一覧やエラーコードは [Core API](../reference/core-api.md)、[Protocol and error codes](../reference/protocol-and-error-codes.md)、[Packages and MSBuild](../reference/packages-and-msbuild.md) を参照してください。

## ステップにラベルを付けてソフトアサーションをまとめる

複数操作の流れを `StepAsync` または `BeginStep` で囲むと、失敗レポートに `StepPath` と `StepDescription` が記録され、タイムラインビューアーでもステップ名ごとに操作がまとまります。

- ブロック内で `GraftException` やその他の例外が投げられたときに、ステップを失敗扱いにしてから再スローしたい場合は `StepAsync` を使います。
- xUnit の `Assert.Equal` のような同期または外部のアサーションをラムダなしで囲む場合は、`BeginStep` と `MarkFailed` を組み合わせます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#structured-steps -->
```csharp
await session.StepAsync(
    "Sign in",
    "Enters credentials and submits the form.",
    async () =>
    {
        await session.GetByAutomationId("UserBox").SetValueAsync("alice");
        await session.GetByAutomationId("SignInButton").InvokeAsync();
    }
);

using var verifyStep = session.BeginStep("Verify greeting");
try
{
    string greeting = await session.GetByAutomationId("GreetingText").GetTextAsync();
    Assert.Equal("Welcome, alice", greeting);
}
catch
{
    verifyStep.MarkFailed();
    throw;
}
```

複数のコントロールを検証してからまとめて失敗させたい場合は `SoftAssert` を使います。各 `Check` は `GraftException` を記録して残りの検証を続け、スコープの dispose 時にすべての失敗レポートを `FailureReport.Failures` に収めた 1 つの `GraftException`（`expect.failed`）をスローします。`GraftException` 以外の例外はその場で伝播します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#soft-assert -->
```csharp
await using var soft = session.SoftAssert();
await soft.Check(session.GetByAutomationId("TitleText").ExpectNameAsync("Dashboard"));
await soft.Check(session.GetByAutomationId("SaveButton").ExpectEnabledAsync(true));
await soft.Check(session.GetByAutomationId("StatusText").ExpectVisibleAsync(true));
```

## 失敗レポートを読み取り JSON に保存する

コントローラー側の失敗では `GraftException.Report` に `FailureReport` が添付されます。`FailureReportJson.Serialize` でシリアライズすると、CI の成果物や不具合報告に添付できます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#failure-report-inspect -->
```csharp
try
{
    await session.GetByAutomationId("MissingButton").InvokeAsync();
}
catch (GraftException ex) when (ex.Report is { } report)
{
    string json = FailureReportJson.Serialize(report);
    await File.WriteAllTextAsync(Path.Combine(outputDir, "failure-report.json"), json);
    string? screenshotPath = report.ScreenshotPath;
    int candidateCount = report.HealingCandidates?.Count ?? 0;
    int addedNodes = report.TreeDiff?.Added.Count ?? 0;
    int diagnosticCount = report.AppDiagnostics?.Count ?? 0;
    Console.WriteLine(
        $"Step={report.Step} Screenshot={screenshotPath} Candidates={candidateCount} Added={addedNodes} Diagnostics={diagnosticCount}"
    );
}
```

原因を調べるときは、まず次のフィールドを確認します。

- `Step`、`StepPath`、`StepDescription`: 失敗した操作と、その時点で実行中だった論理ステップ。
- `Expected`、`Actual`、`TimedOut`: アサーションの不一致やタイムアウト理由。
- `RecentOperations`: 直近の操作を最大 32 件まで古い順に並べた履歴（伏字対象の値は `[redacted]`）。
- `Tree` と `TreeDiff`: 失敗時点のビジュアルツリーと、最後に成功したスナップショットとのツリー差分（`Added`、`Removed`、`Changed`）。
- `HealingCandidates`: 要素解決に失敗した際の代替セレクター候補（優先度順に最大 5 件）。
- `ScreenshotPath`: キャプチャ成功時の保存先（`%TEMP%\graft-fail-<guid>.png`）。Graft はこのファイルを自動削除しません。
- `AppDiagnostics`: 失敗前に記録された WPF のバインディングエラーと未処理例外のバッファ。

`IncludeTreeDiff` と `IncludeAppDiagnostics` の既定値はどちらも `true` です。添付を省きたい場合は `false` に設定します。`IncludeTreeDiff` を `false` にすると、保持しているベースラインツリーもクリアされます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#failure-report-toggles -->
```csharp
session.IncludeTreeDiff = false;
session.IncludeAppDiagnostics = false;
```

## バインディングエラーと未処理例外がないことを検証する

起動時に想定内のトレースノイズが出る場合は、シナリオ開始前に診断バッファをクリアします。その後 `GetDiagnosticsAsync` で内容を確認し、フローの末尾で `ExpectNoBindingErrorsAsync` と `ExpectNoUnhandledExceptionsAsync` を呼びます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#app-diagnostics -->
```csharp
await session.ClearDiagnosticsAsync();
await session.GetByAutomationId("LoadOrdersButton").InvokeAsync();

GetDiagnosticsResult diagnostics = await session.GetDiagnosticsAsync();
int bindingErrors = diagnostics.Entries.Count(entry =>
    string.Equals(entry.Category, AppDiagnosticCategories.Binding, StringComparison.Ordinal)
);
Console.WriteLine($"Binding errors observed: {bindingErrors}");

await session.ExpectNoBindingErrorsAsync();
await session.ExpectNoUnhandledExceptionsAsync();
```

`AppDiagnosticCategories` には `Binding`、`DispatcherException`、`UnhandledException` が定義されています。

## 操作タイムラインを記録する

`LaunchOptions` 内の `TimelineOptions` を指定すると、`frames/`、`timeline.json`、および対話式の `index.html` ビューアーが出力されます。

- すべてのセッションのフレームを保存して確認したい場合は `TimelineRetention.Always` を選びます。
- 正常終了時は破棄し、Graft の失敗が起きたときだけ残したい場合は `TimelineRetention.OnFailure` を選びます。
- タイムライン撮影中に操作対象を枠で囲むには `AutoHighlight` を有効にします。特定の要素だけ強調したい場合は `HighlightAsync` を直接呼びます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#timeline-recording -->
```csharp
await using var session = await Application.LaunchAsync(
    new LaunchOptions
    {
        AppPath = appPath,
        Configuration = LaunchOptions.DefaultConfiguration,
        Timeline = new TimelineOptions
        {
            OutputDirectory = timelineDir,
            Retention = TimelineRetention.OnFailure,
            FrameDelayMilliseconds = 600,
            MaxFrames = 300,
            AutoHighlight = true,
            HighlightDurationMs = 500,
        },
    }
);

await session.GetByAutomationId("SubmitButton").HighlightAsync(durationMs: 800, label: "Primary action", color: "#FF3B30");
await session.GetByAutomationId("SubmitButton").InvokeAsync();
await session.ClearHighlightAsync();

string? indexPath = session.SaveTimeline();
Console.WriteLine($"Timeline index: {indexPath ?? "discarded"}");
```

`SaveTimeline` は複数回呼んでも安全で、`DisposeAsync` 内でも自動実行されます。確定後に成果物が保持されていれば、`session.TimelineIndexPath` から `index.html` のパスを取得できます。

![操作タイムラインの HTML ビューアー](../../../../../../docs/guide/assets/timeline-viewer-example.png)

## スクリーンショットをベースラインと比較する

見た目の退行を検出するには、`GraftSession` または `ElementQuery` で `ExpectScreenshotAsync` を呼びます。時計やアバターなど動的な領域を除外するには `MaskRegions` を指定し、マシン間のフォントスムージング差には `ChannelTolerance`、`MaxDiffPixelRatio`、`MaxDiffPixels` を調整します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#screenshot-diff -->
```csharp
ScreenshotDiffResult diff = await session.ExpectScreenshotAsync(
    baselinePath,
    new ScreenshotExpectOptions
    {
        ChannelTolerance = 2,
        MaxDiffPixelRatio = 0.005,
        MaxDiffPixels = 250,
        MaskRegions = [new ScreenshotMaskRegion(X: 0, Y: 0, Width: 160, Height: 28)],
        DiffOutputDirectory = diffDir,
        UpdateBaseline = false,
    }
);
Console.WriteLine($"Matched={diff.Matched} Diff={diff.DiffPixelCount}/{diff.TotalPixelCount}");
```

画像サイズが一致した状態で差分が見つかった場合、Graft は `.actual.png` と `.diff.png` を `DiffOutputDirectory`（`null` の場合は `baselinePath` と同じディレクトリ）へ出力します。差分画像では変更されたピクセルが強調表示されるため、ファイルを切り替えなくても退行箇所を確認できます。

![ExpectScreenshotAsync が生成するビジュアル差分](../../../../../../docs/guide/assets/screenshot-diff-example.png)

ローカル環境でベースラインを意図的に作り直すときは、`GRAFT_UPDATE_SNAPSHOTS=1`（または大文字・小文字を区別しない `true`）を設定してテストを実行します。CI の検証ジョブでは `GRAFT_UPDATE_SNAPSHOTS` を設定しないでください。不一致で失敗する代わりにベースラインを上書きしてしまいます。

```powershell
$env:GRAFT_UPDATE_SNAPSHOTS = "1"
dotnet test tests/MyApp.Tests/MyApp.Tests.csproj
Remove-Item Env:GRAFT_UPDATE_SNAPSHOTS
```
