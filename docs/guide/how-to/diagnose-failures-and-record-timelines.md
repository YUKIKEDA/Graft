# Diagnose failures and record timelines

When a UI test fails, collect structured breadcrumbs, runtime WPF diagnostics, failure reports, timeline frames, and screenshot diffs so you can pinpoint the cause on the first review. For complete type tables and error codes, see [Core API](../reference/core-api.md), [Protocol and error codes](../reference/protocol-and-error-codes.md), and [Packages and MSBuild](../reference/packages-and-msbuild.md).

## Label steps and collect soft assertions

Wrap multi-action flows in `StepAsync` or `BeginStep` so failure reports record `StepPath` and `StepDescription`, and timeline viewers group actions under each step name.

- Use `StepAsync` when a block throws `GraftException` or any other exception you want to propagate after marking the step failed.
- Use `BeginStep` with `MarkFailed` when you wrap synchronous or third-party assertions (such as xUnit `Assert.Equal`) without a lambda.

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

Use `SoftAssert` when you want to verify several controls before failing once. Each `Check` stores a `GraftException` and lets the remaining checks run; disposing the scope throws one aggregate `GraftException` (`expect.failed`) with every report in `FailureReport.Failures`. Non-`GraftException` errors still propagate immediately.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#soft-assert -->
```csharp
await using var soft = session.SoftAssert();
await soft.Check(session.GetByAutomationId("TitleText").ExpectNameAsync("Dashboard"));
await soft.Check(session.GetByAutomationId("SaveButton").ExpectEnabledAsync(true));
await soft.Check(session.GetByAutomationId("StatusText").ExpectVisibleAsync(true));
```

## Read and serialize failure reports

Controller-side failures attach a `FailureReport` to `GraftException.Report`. Serialize it with `FailureReportJson.Serialize` to store it as a CI artifact or attach it to a bug report.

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

Inspect these fields first when triaging a failure:

- `Step`, `StepPath`, and `StepDescription` identify the failed operation and active logical step.
- `Expected`, `Actual`, and `TimedOut` show the assertion mismatch or timeout reason.
- `RecentOperations` lists up to 32 recent actions oldest first (redacted values appear as `[redacted]`).
- `Tree` and `TreeDiff` compare the failure-time visual tree against the last successful snapshot (`Added`, `Removed`, and `Changed`).
- `HealingCandidates` lists up to 5 ranked alternate selectors when resolution failed.
- `ScreenshotPath` points to `%TEMP%\graft-fail-<guid>.png` when capture succeeded. Graft does not delete this file automatically.
- `AppDiagnostics` lists buffered WPF binding errors and unhandled exceptions recorded before the failure.

Both `IncludeTreeDiff` and `IncludeAppDiagnostics` default to `true`. Set either property to `false` to skip those attachments; setting `IncludeTreeDiff` to `false` also clears the stored baseline tree.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#failure-report-toggles -->
```csharp
session.IncludeTreeDiff = false;
session.IncludeAppDiagnostics = false;
```

## Assert zero binding errors and unhandled exceptions

Clear buffered diagnostics before a scenario if startup emits expected trace noise, inspect entries with `GetDiagnosticsAsync`, and call `ExpectNoBindingErrorsAsync` and `ExpectNoUnhandledExceptionsAsync` at the end of the flow.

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

`AppDiagnosticCategories` exposes `Binding`, `DispatcherException`, and `UnhandledException`.

## Record an operation timeline

Pass `TimelineOptions` inside `LaunchOptions` to write `frames/`, `timeline.json`, and an interactive `index.html` viewer.

- Choose `TimelineRetention.Always` to keep every session's frames for review.
- Choose `TimelineRetention.OnFailure` to discard artifacts on a clean dispose and keep them only when a Graft failure occurs.
- Enable `AutoHighlight` to outline action targets during timeline capture, or call `HighlightAsync` directly to emphasize one element.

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

`SaveTimeline` is safe to call more than once and also runs during `DisposeAsync`. Read `session.TimelineIndexPath` after finalization to locate `index.html` when artifacts were kept.

![Operation timeline HTML viewer](../assets/timeline-viewer-example.png)

## Compare screenshots against a baseline

Call `ExpectScreenshotAsync` on a `GraftSession` or an `ElementQuery` to detect visual regressions. Set `MaskRegions` to exclude dynamic areas such as clocks or avatars, and tune `ChannelTolerance`, `MaxDiffPixelRatio`, or `MaxDiffPixels` for font-smoothing differences across machines.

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

When a comparison fails with matching dimensions, Graft writes `.actual.png` and `.diff.png` into `DiffOutputDirectory` (or beside `baselinePath` when `DiffOutputDirectory` is `null`). The diff image highlights changed pixels so you can review regressions without flipping between files.

![Visual diff generated by ExpectScreenshotAsync](../assets/screenshot-diff-example.png)

To regenerate baselines intentionally on your workstation, set `GRAFT_UPDATE_SNAPSHOTS=1` (or `true`, case-insensitive) and run the test suite. Do not set `GRAFT_UPDATE_SNAPSHOTS` in CI verification jobs, because it overwrites baselines instead of failing on mismatches.

```powershell
$env:GRAFT_UPDATE_SNAPSHOTS = "1"
dotnet test tests/MyApp.Tests/MyApp.Tests.csproj
Remove-Item Env:GRAFT_UPDATE_SNAPSHOTS
```
