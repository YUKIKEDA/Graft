# Configure MSBuild and keep production clean

Install the Graft packages, opt in to `GraftTest` builds, guard agent calls with `GRAFT_TEST`, and confirm that `Release` outputs contain no agent code or `0Harmony.dll`.

## Install packages

1. Add the WPF instrumentation package to the app under test.

   ```powershell
   dotnet add MyApp/MyApp.csproj package Graft.Instrumentation.Wpf
   ```

   `Graft.Instrumentation.Wpf` brings in `Graft.Instrumentation` and embeds analyzer rule `GRAFT001`, so you do not need to install `Graft.Instrumentation.Analyzer` separately.

2. Add the controller package to the test project.

   ```powershell
   dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Core
   ```

Install matching versions of `Graft.Core`, `Graft.Instrumentation`, and `Graft.Instrumentation.Wpf`. During startup handshake, a protocol version mismatch terminates the session with error code `protocol.versionMismatch`.

## Enable `GraftTest` builds

Normal `Debug` and `Release` builds use the stripped `lib/` assemblies and omit the agent, the named pipe server, Harmony patches, and `0Harmony.dll`. Enable the agent explicitly for test builds.

Add a conditional `PropertyGroup` to the app under test `.csproj` so `dotnet build -c GraftTest` and `Application.LaunchAsync` (which defaults to configuration `GraftTest`) enable `GraftTest`.

```xml
<PropertyGroup Condition="'$(Configuration)' == 'GraftTest'">
  <GraftTest>true</GraftTest>
</PropertyGroup>
```

You can also opt in from the command line without editing the project file.

```powershell
dotnet build MyApp/MyApp.csproj -p:GraftTest=true
dotnet build MyApp/MyApp.csproj -c GraftTest
```

There is no automatic tie to `Debug`. Only `GraftTest=true` defines `GRAFT_TEST` and swaps in the instrumented `grafttest/` assemblies.

## Guard startup and shutdown calls

Wrap every call to protected agent APIs in `#if GRAFT_TEST` so non-`GraftTest` builds compile cleanly and pass analyzer rule `GRAFT001`.

In `App.OnStartup`, register the WPF adapter before starting the agent.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#startup-hook -->
```csharp
#if GRAFT_TEST
        Graft.Instrumentation.Wpf.WpfGraft.Use();
        Graft.Instrumentation.Agent.Start();
#endif
```

In `App.OnExit`, stop the agent.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#shutdown-hook -->
```csharp
#if GRAFT_TEST
        Graft.Instrumentation.Agent.Stop();
#endif
```

Keep `Graft.Instrumentation.Wpf` references fully qualified inside `#if GRAFT_TEST` (or guard their `using` directive with `#if GRAFT_TEST`), because `Release` builds compile against the stripped assembly where `WpfGraft`, `WpfControlActions`, `WpfDialogHooks`, and `Agent.Start` are absent.

## Verify production outputs stay clean

Build the app in `Release` mode (and publish it if you ship published outputs), then confirm that `0Harmony.dll` is absent.

```powershell
dotnet build MyApp/MyApp.csproj -c Release
Get-ChildItem MyApp/bin/Release -Recurse -Filter 0Harmony.dll
```

The search must return no files. When you toggle `GraftTest` on or off within the same configuration, packaged MSBuild targets write `<IntermediateOutputPath>graft.test.state` to invalidate `*.deps.json` in both directions and force incremental publish to copy the matching DLL.

Even inside a `GraftTest` build, `Agent.Start()` returns immediately without opening a named pipe unless the environment variable `GRAFT_ENABLE` equals `1`.

## Use a `ProjectReference` inside this repository

When consuming `Graft.Instrumentation.Wpf` as a direct `ProjectReference` inside the Graft repository, NuGet `buildTransitive/` auto-import does not apply. Import `Graft.props` and `Graft.targets` explicitly in the app under test `.csproj`.

```xml
<Import Project="...\src\Graft.Instrumentation.Wpf\build\Graft.props" />
<!-- ProjectReference to Graft.Instrumentation.Wpf -->
<Import Project="...\src\Graft.Instrumentation.Wpf\build\Graft.targets" />
```

On test projects that reference `Graft.Instrumentation` or `Graft.Instrumentation.Wpf` by `ProjectReference`, set `AdditionalProperties="Configuration=GraftTest"` on the reference so solution builds do not mix `Debug` and `GraftTest` outputs.

## Related reference

- [Packages and MSBuild](../reference/packages-and-msbuild.md) lists every package, MSBuild property, target, `GRAFT001` protected member, and environment variable.
- [Instrumentation API](../reference/instrumentation-api.md) lists which members exist with and without `GraftTest`.
