# 時間、待機、一時的な要素を制御する

タイマーや有効期限のロジックを実時間の待機なしでテストするには `GraftClock` を使い、応答の遅いコントロールやアニメーション中のコントロールには `WaitOptions` を調整します。すぐ消える通知メッセージの検証には `WaitForTransientAsync` が使えます。各メンバーの詳細は [Core API](../reference/core-api.md)、[Instrumentation API](../reference/instrumentation-api.md)、[Scenario JSON](../reference/scenario-json.md) を参照してください。

## 決定論的な仮想時間を進める

対象アプリに `Graft.Instrumentation` を導入し、時刻取得とタイマー生成を `GraftClock.Current` 経由にまとめます。通常のビルドでは `GraftClock.Current` は `TimeProvider.System` を返します。`GraftTest` ビルドでは、テスト側から名前付きパイプ経由で停止・進行できる登録済みの `GraftClock` インスタンスを返します。

1. アプリコード内の `DateTimeOffset.UtcNow` や `System.Threading.Timer` の直接呼び出しを `GraftClock.Current` に置き換えます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#clock-app-usage -->
```csharp
TimeProvider clock = GraftClock.Current;
DateTimeOffset createdUtc = clock.GetUtcNow();
using ITimer timer = clock.CreateTimer(_ => { }, state: null, dueTime: TimeSpan.FromMinutes(5), period: Timeout.InfiniteTimeSpan);
return createdUtc;
```

2. テスト側で時計を UTC タイムスタンプに固定し、UI 操作を実行してから仮想時間を進めて期限を迎えたタイマーを順に発火させます。テスト終了時には実時間へ戻します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#clock-control -->
```csharp
var start = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
await session.SetFixedTimeAsync(start);

await session.GetByAutomationId("StartTimerButton").InvokeAsync();
await session.AdvanceTimeAsync(TimeSpan.FromSeconds(30));
await session.GetByAutomationId("StatusText").ExpectNameAsync("Elapsed: 30s");

await session.ResetClockAsync();
```

`AdvanceTimeAsync` に負の時間を渡すと `ArgumentOutOfRangeException` がスローされます。独自のインスタンスを `GraftClock.Register` で登録する場合は、テストが `SetFixedTimeAsync` または `AdvanceTimeAsync` を送る前に呼び出してください。

## 待機時間と安定性の既定値を設定する

各 `GraftSession` は、ポーリング間隔やタイムアウトの既定値を `WaitOptions` から読み込みます（`ActionTimeout` は 5 秒、`ExpectTimeout` は 10 秒、`PollInterval` は 100 ms）。この既定値はセッション全体で差し替えることも、セッションを変更せずに特定の `ElementQuery` だけ上書きすることもできます。

- セッション内の全クエリでタイムアウト延長、ポーリング短縮、またはポインター／呼び出し操作前の自動安定性チェックが必要な場合は `session.WaitOptions` を設定します。
- 他の項目はそのままに、1 つの操作またはアサーションだけ `ActionTimeout` と `ExpectTimeout` を変えたい場合は `ElementQuery` で `WithTimeout` を呼びます。
- 1 つのクエリで `WaitOptions` 全体を差し替えたい場合は `WithWaitOptions` を呼びます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#wait-options-session -->
```csharp
session.WaitOptions = new WaitOptions
{
    ActionTimeout = TimeSpan.FromSeconds(5),
    ExpectTimeout = TimeSpan.FromSeconds(15),
    PollInterval = TimeSpan.FromMilliseconds(50),
    RequireStable = true,
    RequireUnoccluded = true,
    StableFrames = 3,
    StabilitySampleInterval = TimeSpan.FromMilliseconds(16),
    StabilityTolerance = 0.01,
};

var slowQuery = session.GetByAutomationId("ReportButton").WithTimeout(TimeSpan.FromSeconds(30));
await slowQuery.InvokeAsync();

var fastOptions = new WaitOptions { ActionTimeout = TimeSpan.FromSeconds(2), ExpectTimeout = TimeSpan.FromSeconds(2) };
await session.GetByAutomationId("QuickBadge").WithWaitOptions(fastOptions).ExpectVisibleAsync(true);
```

`WaitOptions` で有効にすると、`RequireStable` と `RequireUnoccluded` は invoke 操作とポインター操作に適用されます。既定値はどちらも `false` なので、通常のコントロールでは余分なフレーム待機は発生しません。

## アニメーション中のコントロールが落ち着くまで待つ

特定のコントロールについて、移動が止まり、前面に重なった要素も消えてから操作したい場合は `WaitForStableAsync` を直接呼びます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#wait-for-stable -->
```csharp
await session
    .GetByAutomationId("SlidingSaveButton")
    .WaitForStableAsync(
        stableFrames: 4,
        sampleInterval: TimeSpan.FromMilliseconds(20),
        checkOcclusion: true,
        tolerance: 0.05,
        timeout: TimeSpan.FromSeconds(5)
    );
await session.GetByAutomationId("SlidingSaveButton").InvokeAsync();
```

`tolerance` は連続するサンプル間で許容する境界の最大変化量（DIP 単位）です。ストーリーボードのアニメーションが遅く、隣接する 2 フレーム間で静止したように見えてしまう場合は、`stableFrames` または `sampleInterval` を大きくしてください。

## トーストやバナーなど一時的な要素を捉える

トーストメッセージやインラインの確認バナーのように、短時間だけ表示されて自動で消える要素には `WaitForTransientAsync` を使います。

- 要素の表示時間が 1 秒未満の場合は、`Appear` の `PollInterval` を短くします。
- 要素がビジュアルツリーから外れるか非表示になるまで待つには `Disappear` を設定します。
- 表示されたノードを取得するだけでよい場合は `ExpectDisappear` を `false` にします。
- 表示・消失の両フェーズでテキストや他の `TreeNode` フィールドを絞り込むには `Predicate` を渡します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#wait-for-transient -->
```csharp
TreeNode toast = await session
    .GetByAutomationId("ToastBanner")
    .WaitForTransientAsync(
        new TransientWaitOptions
        {
            Appear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(5), PollInterval = TimeSpan.FromMilliseconds(25) },
            Disappear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(10), PollInterval = TimeSpan.FromMilliseconds(50) },
            ExpectDisappear = true,
            Predicate = node => node.Name.Contains("Saved", StringComparison.Ordinal),
        }
    );
Assert.Contains("Saved", toast.Name, StringComparison.Ordinal);
```

セレクターと `Predicate` の両方に一致する表示要素が 2 つ以上ある場合、`WaitForTransientAsync` はエラーコード `element.ambiguous` の `GraftException` をスローします。

## Scenario JSON で時間制御と待機を使う

宣言型シナリオでも `waitOptions`、`setFixedTime`、`advanceTime`、`waitForStable`、`waitForTransient` をそのまま指定できます。

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Control time and waits",
  "waitOptions": {
    "actionTimeoutMs": 5000,
    "expectTimeoutMs": 10000,
    "pollIntervalMs": 50
  },
  "steps": [
    {
      "action": "launch",
      "appPath": "path/to/MyApp.csproj",
      "noBuild": true
    },
    {
      "action": "setFixedTime",
      "utcTime": "2026-06-01T09:00:00Z"
    },
    {
      "action": "waitForStable",
      "automationId": "SlidingSaveButton",
      "stableFrames": 4,
      "frameIntervalMs": 20,
      "checkOcclusion": true,
      "tolerance": 0.05,
      "timeoutMs": 5000
    },
    {
      "action": "invoke",
      "automationId": "SlidingSaveButton"
    },
    {
      "action": "advanceTime",
      "deltaMs": 30000
    },
    {
      "action": "waitForTransient",
      "automationId": "ToastBanner",
      "appearTimeoutMs": 5000,
      "disappearTimeoutMs": 10000,
      "expectDisappear": true,
      "expectedNameContains": "Saved"
    }
  ]
}
```
