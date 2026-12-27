# Reuse sessions and serialize UI tests

Launching a WPF process for every test guarantees isolation, but it increases runtime on large suites. Reuse one launched app across tests in an xUnit collection with `GraftAppFixture`, reset state between tests, and serialize multi-assembly UI runs with `-m:1`. For full member tables, see [Core API](../reference/core-api.md) and [Packages and MSBuild](../reference/packages-and-msbuild.md).

## Choose per-test launch or shared fixture

- Launch inside each test with `Application.LaunchAsync` when tests modify global process state, test startup flags, or run in small suites where isolation matters more than speed.
- Subclass `GraftAppFixture` when multiple tests share the same startup configuration and can return the app to a known state through UI actions or diagnostics resets.

## Define a collection fixture

`CollectionDefinitionAttribute` is sealed and is not inherited, so declare both your `GraftAppFixture` subclass and your `[CollectionDefinition]` class in the test assembly. Set `DisableParallelization = true` so xUnit does not run tests in the collection concurrently.

1. Override `CreateLaunchOptions` to return the `LaunchOptions` for your app under test.
2. Optionally override `OnResetAsync` to clear diagnostics or return the app to its initial view.
3. Attach the fixture to a `public` collection definition class implementing `ICollectionFixture<T>`.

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

Apply `[Collection(SampleAppCollection.Name)]` to each test class that accepts `SampleAppFixture` in its constructor. xUnit calls `InitializeAsync` once before the first test in the collection and `DisposeAsync` once after the last test finishes.

## Reset state between tests

Call `fixture.ResetAsync()` at the start or end of each test to run any callback registered via `ConfigureReset` followed by `OnResetAsync`. Pass `null` to `ConfigureReset` to clear the callback.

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

Keep reset logic idempotent. If a previous test left a modal dialog or secondary window open, close it in `OnResetAsync` before invoking controls on the main window.

## Serialize UI test assemblies

`DisableParallelization = true` disables parallel test execution only within one test assembly. When your solution contains two or more test projects that drive `SendInput`, window focus, or the clipboard, MSBuild still runs those assemblies concurrently unless you restrict node parallelism.

Pass `-m:1` to `dotnet test` to execute test assemblies one at a time.

```powershell
dotnet test MyApp.slnx -m:1
```

If you run Graft's own solution tests, use the same flag.

```powershell
dotnet test Graft.slnx -m:1
```

To keep feedback fast, separate non-UI unit test projects from launched-app UI projects, or filter unit tests with `--filter "Category!=UI"` so only UI suites need `-m:1`.
