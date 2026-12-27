# Test your first WPF app

In this tutorial, you add Graft to a WPF application, expose three controls with automation ids, write an xUnit test, and inspect a failure report. You finish with a passing UI test and a clean `Release` build without agent code.

## Prerequisites

- Windows with the .NET 8 SDK or later.
- An existing WPF application project (`MyApp.csproj`) targeting `net8.0-windows` or `net10.0-windows`.
- An xUnit test project (`MyApp.Tests.csproj`) targeting `net8.0` or `net10.0`.

## 1. Install the packages

Install `Graft.Instrumentation.Wpf` in the WPF application project and `Graft.Core` in the test project. Keep all Graft packages on the same version so the protocol handshake succeeds.

```powershell
dotnet add MyApp/MyApp.csproj package Graft.Instrumentation.Wpf
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Core
```

You should see both `.csproj` files list a matching `PackageReference` version. See [Packages and MSBuild](../reference/packages-and-msbuild.md) for the full package list and version rules.

## 2. Enable the `GraftTest` build configuration

Open `MyApp/MyApp.csproj` and add a conditional property group that sets `GraftTest` to `true` only when building with the `GraftTest` configuration.

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
  <GraftTest>true</GraftTest>
</PropertyGroup>
```

Build the app once in `GraftTest` configuration to confirm the MSBuild targets resolve.

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
```

You should see the build succeed and copy `0Harmony.dll` under `MyApp/bin/GraftTest/`. Normal `Debug` and `Release` builds leave `GraftTest` unset, so NuGet uses the stripped `lib/` assembly instead. See [Packages and MSBuild](../reference/packages-and-msbuild.md) for the asset swap targets.

## 3. Start and stop the agent under `#if GRAFT_TEST`

Open `MyApp/App.xaml.cs`. Import `Graft.Instrumentation` and `Graft.Instrumentation.Wpf`, then register WPF providers and start the agent inside `#if GRAFT_TEST`.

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

`WpfGraft.Use()` installs the WPF visual tree walker, action dispatcher, screenshot capture, and dialog hooks. `Agent.Start()` returns immediately unless the launcher sets `GRAFT_ENABLE=1`.

Rebuild in `GraftTest` and in `Release` to verify both paths.

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
dotnet build MyApp/MyApp.csproj -c Release
```

Both builds should succeed. If you remove `#if GRAFT_TEST`, the embedded analyzer reports compiler error `GRAFT001` so agent calls cannot reach production builds. See [Instrumentation API](../reference/instrumentation-api.md) for all `GRAFT001`-protected methods.

Check `MyApp/bin/Release/` after the `Release` build. You should not see `0Harmony.dll` anywhere under that folder.

## 4. Add automation ids in XAML

Open `MyApp/MainWindow.xaml` and assign `AutomationProperties.AutomationId` to the input box, button, and output label.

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

Wire the click handler in `MyApp/MainWindow.xaml.cs` so clicking `GreetButton` sets `GreetingText.Text` to `$"Hello, {NameInput.Text}"`.

```powershell
dotnet build MyApp/MyApp.csproj -c GraftTest
```

You should see zero build errors and a working greeting window when you run the app.

## 5. Write and run your first UI test

Add a test method to `MyApp.Tests`. Pass the full path to `MyApp/MyApp.csproj` in `appPath`.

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

`Application.LaunchAsync` starts the app with `GRAFT_ENABLE=1`, a unique named pipe, and a connect token, then completes the handshake. `ExpectNoBindingErrorsAsync` fails the test if WPF logged any data-binding errors during the flow.

Run the test suite from the solution root.

```powershell
dotnet test MyApp.Tests/MyApp.Tests.csproj
```

You should see one passed test. When the test exits the `await using` block, `GraftSession.DisposeAsync` requests graceful shutdown and closes the pipe.

## 6. Inspect a failure report

When an expectation does not match before its timeout expires, Graft throws `GraftException` with a stable error code and an optional `FailureReport`. Catch the exception to print the serialized report.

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

Run that block against your app. You should see `Error code: expect.failed` followed by JSON containing `step`, `expected`, `actual`, `recentOperations`, `tree`, `treeDiff`, and `screenshotPath` pointing to a PNG captured at failure time. See [Core API](../reference/core-api.md) for `FailureReport` fields and [Protocol and error codes](../reference/protocol-and-error-codes.md) for every error code.

## Next steps

Continue to [Test dialogs, windows, and grids](test-dialogs-windows-and-grids.md) to drive OS file dialogs, modal windows, and virtualized `DataGrid` controls.
