# Control time, waits, and transients

Use `GraftClock` to test timers and expiration logic without real-time delays, configure `WaitOptions` to match slow or animated controls, and use `WaitForTransientAsync` to assert short-lived notifications. For full member lists, see [Core API](../reference/core-api.md), [Instrumentation API](../reference/instrumentation-api.md), and [Scenario JSON](../reference/scenario-json.md).

## Drive deterministic virtual time

Install `Graft.Instrumentation` in the app under test and route clock reads and timers through `GraftClock.Current`. In normal builds, `GraftClock.Current` returns `TimeProvider.System`. In `GraftTest` builds, it returns a registered `GraftClock` instance that tests can freeze and advance over the named pipe.

1. Replace direct `DateTimeOffset.UtcNow` and `System.Threading.Timer` calls in app code with `GraftClock.Current`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#clock-app-usage -->
```csharp
TimeProvider clock = GraftClock.Current;
DateTimeOffset createdUtc = clock.GetUtcNow();
using ITimer timer = clock.CreateTimer(_ => { }, state: null, dueTime: TimeSpan.FromMinutes(5), period: Timeout.InfiniteTimeSpan);
return createdUtc;
```

2. From the test, pin the clock to a UTC timestamp, trigger the UI action, advance virtual time to fire due timers in order, and reset the clock back to live system time when finished.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#clock-control -->
```csharp
var start = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
await session.SetFixedTimeAsync(start);

await session.GetByAutomationId("StartTimerButton").InvokeAsync();
await session.AdvanceTimeAsync(TimeSpan.FromSeconds(30));
await session.GetByAutomationId("StatusText").ExpectNameAsync("Elapsed: 30s");

await session.ResetClockAsync();
```

`AdvanceTimeAsync` rejects negative deltas with `ArgumentOutOfRangeException`. If you call `GraftClock.Register` with a custom instance, call it before the test sends `SetFixedTimeAsync` or `AdvanceTimeAsync`.

## Configure wait and stability defaults

Every `GraftSession` reads its polling and timeout defaults from `WaitOptions` (5 seconds for `ActionTimeout`, 10 seconds for `ExpectTimeout`, and 100 ms for `PollInterval`). You can replace those defaults on the session, or override them on one `ElementQuery` without mutating the session.

- Set `session.WaitOptions` when every query in a session needs longer timeouts, tighter polling, or automatic stability checks before pointer and invoke actions.
- Call `WithTimeout` on an `ElementQuery` when only one action or expectation needs a different `ActionTimeout` and `ExpectTimeout` while keeping the other fields.
- Call `WithWaitOptions` when one query needs a full `WaitOptions` replacement.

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

`RequireStable` and `RequireUnoccluded` apply to invoke and pointer actions when enabled on `WaitOptions`. Both default to `false` so standard controls do not wait extra frames.

## Wait for an animated control to settle

Call `WaitForStableAsync` directly when you want one specific control to stop moving and clear any covering overlay before you act on it.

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

`tolerance` sets the maximum bounds change in DIPs allowed between consecutive samples. Raise `stableFrames` or `sampleInterval` if a storyboard animates slowly enough to look stationary for two adjacent frames.

## Capture transient toasts and banners

Use `WaitForTransientAsync` for elements that appear briefly and disappear on their own, such as toast messages or inline confirmation banners.

- Set `Appear` with a tighter `PollInterval` if the element stays visible for under one second.
- Set `Disappear` to wait until the element leaves the visual tree or turns hidden.
- Set `ExpectDisappear` to `false` when you only want to capture the node during appearance.
- Pass `Predicate` to filter by text or other `TreeNode` fields during both phases.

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

If more than one visible element matches both the selector and `Predicate`, `WaitForTransientAsync` throws `GraftException` with code `element.ambiguous`.

## Use time and wait actions in Scenario JSON

Declarative scenarios expose `waitOptions`, `setFixedTime`, `advanceTime`, `waitForStable`, and `waitForTransient` directly.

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
