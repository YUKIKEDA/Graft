# Set up CI for WPF UI tests

Run formatting, builds, and non-UI tests on hosted Windows runners, and run `SendInput`-based UI tests on a self-hosted interactive Windows runner with `-m:1`. For MSBuild properties, environment variables, and tool installation options, see [Packages and MSBuild](../reference/packages-and-msbuild.md) and [MCP server](../reference/mcp-server.md).

## Separate hosted and interactive jobs

Hosted CI runners run without an active interactive desktop session. Pointer and keyboard tests that rely on `SendInput`, foreground focus, or the clipboard require a logged-in interactive Windows desktop.

| Job | Runner | Commands | Purpose |
| --- | --- | --- | --- |
| Build and non-UI tests | `windows-latest` | `dotnet build`, `dotnet test --filter "Category!=UI"` | Verifies formatting, compilation, `Release` builds (without `GRAFT_TEST`), and unit tests on every pull request. |
| Launched-app UI tests | `[self-hosted, windows, interactive]` | `dotnet build -c GraftTest`, `dotnet test -m:1` | Runs full WPF UI tests against an active desktop session without cross-assembly contention. |

## Add a hosted CI workflow

Add `.github/workflows/ci.yml` to build both your `Release` configuration (confirming `GRAFT_TEST` stays off) and your non-UI unit tests on `windows-latest`.

```yaml
name: CI

on:
  push:
    branches: [main]
  pull_request:

permissions:
  contents: read

jobs:
  verify:
    runs-on: windows-latest
    timeout-minutes: 30
    defaults:
      run:
        shell: pwsh
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: |
            8.0.x
            10.0.x

      - name: Restore and build Release
        run: |
          dotnet restore MyApp.slnx
          dotnet build MyApp.slnx --no-restore -c Release

      - name: Run non-UI tests
        run: dotnet test MyApp.slnx --no-restore -c Debug --filter "Category!=UI" --logger "trx;LogFileName=unit.trx"
```

Keep `Graft.Instrumentation` and `Graft.Instrumentation.Wpf` at the same package version as `Graft.Core` (for example, install matching versions with `dotnet add package`). During handshake, a protocol mismatch aborts the session with `protocol.versionMismatch`.

If your test project builds a WPF app under test, verify that `Release` output does not contain `0Harmony.dll`. `Graft.Instrumentation.Wpf` strips the agent and excludes `Lib.Harmony` unless `GraftTest=true` or `Configuration=GraftTest` is set.

## Add a self-hosted interactive UI workflow

Configure a Windows machine as a self-hosted GitHub Actions runner with labels `self-hosted`, `windows`, and `interactive`, signed into an unlocked desktop session at a consistent display resolution and DPI scale (such as 100%, or 96 DPI) if you run screenshot comparisons.

Add `.github/workflows/ui.yml` to run UI tests sequentially with `-m:1`.

```yaml
name: UI

on:
  push:
    branches: [main]
  workflow_dispatch:

concurrency:
  group: ui-${{ github.workflow }}-${{ github.ref }}
  cancel-in-progress: true

permissions:
  contents: read

jobs:
  e2e:
    if: github.event_name == 'workflow_dispatch' || vars.GRAFT_ENABLE_UI_CI == 'true'
    runs-on: [self-hosted, windows, interactive]
    timeout-minutes: 60
    defaults:
      run:
        shell: pwsh
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: |
            8.0.x
            10.0.x

      - name: Build app under test with GraftTest
        run: dotnet build src/MyApp/MyApp.csproj -c GraftTest

      - name: Run UI tests sequentially
        run: dotnet test MyApp.slnx -m:1 -c Debug --logger "trx;LogFileName=ui.trx"

      - name: Upload failure artifacts
        if: failure()
        uses: actions/upload-artifact@v4
        with:
          name: ui-test-artifacts
          path: |
            **/TestResults/**
            **/timelines/**
            **/*.actual.png
            **/*.diff.png
            **/failure-report.json
```

In this repository, the full solution UI suite uses the same flag as `dotnet test Graft.slnx -m:1`. Always pass `-m:1` when a solution includes more than one UI test assembly, because `GraftAppFixture` disables parallelization only inside a single assembly.

## Manage screenshot baselines and artifacts

- Do not set `GRAFT_UPDATE_SNAPSHOTS` in CI verification jobs. Leaving it unset causes `ExpectScreenshotAsync` to fail on pixel mismatches and emit `.actual.png` and `.diff.png` artifacts instead of silently overwriting baselines.
- Upload `TestResults/` (`.trx` files), timeline directories (`index.html`, `timeline.json`, `frames/`), `.actual.png`, `.diff.png`, and serialized `FailureReport` JSON when a job fails.
- If your tests store `FailureReport.ScreenshotPath` under `%TEMP%`, copy that PNG into your test output directory during catch or teardown if you want `actions/upload-artifact` to capture it.
- Keep the interactive runner's DPI scale, theme, and installed fonts pinned so baseline comparisons stay repeatable.

## Run declarative scenarios or MCP checks in CI

If your CI pipeline validates declarative scenario files or runs the `graft-mcp` .NET tool without launching a WPF UI, install `Graft.McpServer` on a hosted runner and test initialization or schema checks there.

```powershell
dotnet tool install --global Graft.McpServer
```

Set `GRAFT_MCP_ALLOWED_ROOTS` to your workspace directory if the runner executes `graft-mcp` against repository files, and leave `GRAFT_MCP_ALLOW_ANY_PATH` unset.
