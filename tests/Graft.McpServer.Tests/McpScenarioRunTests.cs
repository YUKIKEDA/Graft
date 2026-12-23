using System.Text.Json;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.TestSupport;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

[Collection(McpUiCollection.Name)]
public sealed class McpScenarioRunTests
{
    /// <summary>
    /// Invalid scenario input returns IsError with a stable code (no UI launch).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Neither scenarioJson nor scenarioPath provided
    ///
    /// Steps:
    /// - Call GraftRunScenarioTool.RunScenario
    ///
    /// Expected:
    /// - IsError true; JSON ok=false and code action.failed
    /// </remarks>
    [Fact]
    public async Task RunScenario_MissingInput_ReturnsErrorJson()
    {
        var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario();
        Assert.True(result.IsError);
        var text = GetText(result);
        using var doc = JsonDocument.Parse(text);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("action.failed", doc.RootElement.GetProperty("code").GetString());
    }

    /// <summary>
    /// MCP client runs sample-main-window.scenario.json against SampleWpfApp.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fixtures/sample-main-window.scenario.json copied to output
    /// - SampleWpfApp.csproj can build with GraftTest
    ///
    /// Steps:
    /// - CallToolAsync graft_run_scenario with scenarioPath + appPath
    ///
    /// Expected:
    /// - IsError false; JSON ok=true and name sample-main-window
    /// </remarks>
    [Fact]
    [Trait("Category", "UI")]
    public async Task RunScenario_SampleMainWindow_ViaMcp_Succeeds()
    {
        var scenarioPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-main-window.scenario.json");
        Assert.True(File.Exists(scenarioPath), $"Missing fixture: {scenarioPath}");

        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);

        var result = await client.CallToolAsync(
            "graft_run_scenario",
            new Dictionary<string, object?> { ["scenarioPath"] = scenarioPath, ["appPath"] = SampleWpfAppLocator.ResolveProjectPath() },
            cancellationToken: CancellationToken.None
        );

        Assert.False(result.IsError);
        var text = GetText(result);
        using var doc = JsonDocument.Parse(text);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("sample-main-window", doc.RootElement.GetProperty("name").GetString());
    }

    /// <summary>
    /// GraftRunScenarioTool rejects a null GraftSessionHub.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null hub reference
    ///
    /// Steps:
    /// - Construct GraftRunScenarioTool with null
    ///
    /// Expected:
    /// - Throws ArgumentNullException
    /// </remarks>
    [Fact]
    public void Constructor_NullHub_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new GraftRunScenarioTool(null!));
    }

    /// <summary>
    /// RunScenario waits for an in-flight GraftSessionHub operation before proceeding.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub lock held by an in-flight RunAsync call
    /// - Invalid scenario JSON so RunScenario completes without launching a WPF app
    ///
    /// Steps:
    /// - Start RunScenario while the hub lock is held
    /// - Verify RunScenario has not completed before the holder releases the lock
    /// - Release the holder and await RunScenario
    ///
    /// Expected:
    /// - RunScenario blocks until the lock is released and then returns IsError=true
    /// </remarks>
    [Fact]
    public async Task RunScenario_HubBusy_WaitsForLock()
    {
        await using var hub = new GraftSessionHub();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var holder = hub.RunAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });

        await entered.Task;

        var tool = new GraftRunScenarioTool(hub);
        var runTask = tool.RunScenario(scenarioJson: "{}");

        await Task.Delay(50);
        Assert.False(runTask.IsCompleted);

        release.SetResult();
        Assert.True(await holder);

        var result = await runTask;
        Assert.True(result.IsError);
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
