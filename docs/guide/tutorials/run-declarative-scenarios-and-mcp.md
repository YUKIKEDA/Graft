# Run declarative scenarios and MCP

In this tutorial, you author a `v: 1` Scenario JSON file, execute it from C# with structured result output, and run the same app through `graft-mcp` (`Graft.McpServer`) with directory confinement.

## Prerequisites

- An instrumented WPF app from [Test your first WPF app](test-your-first-wpf-app.md) with `NameInput`, `GreetButton`, and `GreetingText`.
- A test or console project referencing `Graft.Core`.

## 1. Write a Scenario JSON file

Create a file named `greet.scenario.json`. Root objects require `v: 1` and a non-empty `steps` array. Use `group` to organize related actions into a named logical step in the run result.

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Greet user",
  "description": "Launches the app, enters a name, verifies the greeting, and checks binding diagnostics.",
  "waitOptions": {
    "actionTimeoutMs": 5000,
    "expectTimeoutMs": 10000,
    "pollIntervalMs": 100
  },
  "steps": [
    {
      "action": "launch",
      "appPath": "MyApp/MyApp.csproj",
      "configuration": "GraftTest",
      "timeoutSeconds": 60,
      "environment": {
        "SAMPLE_MODE": "tutorial"
      }
    },
    {
      "action": "group",
      "name": "Submit greeting",
      "steps": [
        {
          "action": "setValue",
          "automationId": "NameInput",
          "value": "Ada",
          "redact": false
        },
        {
          "action": "invoke",
          "automationId": "GreetButton"
        },
        {
          "action": "expectName",
          "automationId": "GreetingText",
          "name": "Hello, Ada"
        }
      ]
    },
    {
      "action": "expectNoBindingErrors"
    }
  ]
}
```

Do not put `GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, or `GRAFT_CONNECT_TOKEN` inside `launch.environment`. `ScenarioJson` rejects reserved Graft variables and blank keys. See [Scenario JSON](../reference/scenario-json.md) for all 75 actions and validation rules.

## 2. Run the scenario and write a result file

Parse `greet.scenario.json` with `ScenarioJson.ParseFile` and run it with `ScenarioRunner.RunWithResultAsync`. Pass `ResultOutputPath` in `ScenarioRunOptions` to save the `v: 1` `ScenarioRunResult` JSON even when a step fails.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#scenario-run-with-result -->
```csharp
var scenario = ScenarioJson.ParseFile(scenarioPath);
var result = await ScenarioRunner.RunWithResultAsync(
    scenario,
    new ScenarioRunOptions
    {
        AppPath = appPath,
        ResultOutputPath = resultPath,
        Environment = new Dictionary<string, string> { ["SAMPLE_MODE"] = "tutorial" },
    }
);

Console.WriteLine($"Status: {result.Status} ({result.PassedSteps}/{result.TotalSteps} passed)");
result.ThrowIfFailed();
```

`ScenarioRunOptions.Environment` overrides `launch.environment` case-insensitively. Passing `AppPath` overrides `launch.appPath` so tests can resolve the project path at runtime.

Run the program. You should see `Status: passed (5/5 passed)` on standard output (the `group` container does not count as a leaf step) and a compact UTF-8 JSON file at `resultPath`.

## 3. Read the structured run result

Deserialize the saved JSON with `ScenarioRunResultJson.Deserialize` in CI summaries or follow-up checks.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#scenario-read-result -->
```csharp
var json = await File.ReadAllTextAsync(resultPath);
var loaded = ScenarioRunResultJson.Deserialize(json);
foreach (var step in loaded.Steps)
{
    Console.WriteLine($"{step.Action}: {step.Status} ({step.DurationMs:0.#} ms)");
}
```

Run that snippet against `resultPath`. You should see one line per top-level step (`launch`, `group`, and `expectNoBindingErrors`) with status `passed` and its elapsed duration in milliseconds.

## 4. Install and confine `graft-mcp`

Install `Graft.McpServer` as a global .NET tool to expose Graft actions over stdio to Model Context Protocol clients.

```powershell
dotnet tool install -g Graft.McpServer
```

Confirm the executable is on your `PATH`.

```powershell
Get-Command graft-mcp
```

You should see the installed path to `graft-mcp.exe`. Set `GRAFT_MCP_ALLOWED_ROOTS` to the directories the server may read or write, separated by `;` on Windows. Add the server entry to your MCP client configuration.

```json
{
  "mcpServers": {
    "graft": {
      "command": "graft-mcp",
      "env": {
        "GRAFT_MCP_ALLOWED_ROOTS": "C:\\work\\MyApp;C:\\work\\artifacts"
      }
    }
  }
}
```

When `GRAFT_MCP_ALLOWED_ROOTS` is unset, `graft-mcp` confines all paths to its current working directory. See [MCP server](../reference/mcp-server.md) for all path validation rules and the full list of 82 tools.

## 5. Call MCP tools against your app

In your MCP client, run a health check, execute the scenario file, and inspect one atomic session:

1. Call `graft_ping`. You should receive `{"ok":true,"server":"Graft.McpServer"}`.
2. Call `graft_run_scenario` with `scenarioPath` pointing to `greet.scenario.json` inside an allowed root. You should receive a JSON payload with `"ok": true` and the `v: 1` `ScenarioRunResult` fields.
3. For step-by-step exploration, call `graft_launch` with `appPath`, then `graft_get_tree`, `graft_set_value`, `graft_invoke`, and `graft_expect_name`. Finish with `graft_dispose`.

`graft_run_scenario` cannot run while an atomic session from `graft_launch` is open. Call `graft_dispose` before switching back to scenario mode.

## Next steps

Continue to [Capture annotated documentation screenshots](capture-annotated-documentation-screenshots.md) to generate SVG overlays, sidecar JSON, and redacted baked PNG images.
