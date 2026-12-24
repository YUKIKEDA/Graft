using System.Text.Json;
using Graft.Core.Scenario;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.TestSupport;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

[Collection(McpUiCollection.Name)]
public sealed class McpScenarioEnvironmentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-env-" + Guid.NewGuid().ToString("N"));

    public McpScenarioEnvironmentTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// McpPathPolicy.CanonicalizeScenario preserves launch.Environment with and without appPathOverride and inside nested groups.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root.
    /// - Scenario documents with LaunchOperation carrying Environment at root and inside a nested GroupOperation.
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario with null and non-null appPathOverride.
    ///
    /// Expected:
    /// - Canonicalized LaunchOperation instances retain the exact Environment dictionary and values.
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_PreservesLaunchEnvironment()
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["APP_MODE"] = "test", ["EMPTY_VAR"] = string.Empty };
        var appPath = Path.Combine(_root, "App.exe");
        var document = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(appPath, WorkingDirectory: _root, Environment: env)],
        };

        var canonical = McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null);
        var launch = Assert.IsType<LaunchOperation>(Assert.Single(canonical.Operations));
        Assert.Same(env, launch.Environment);

        var overridden = McpPathPolicy.CanonicalizeScenario(
            new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new GroupOperation("outer", [new LaunchOperation(@"C:\ignored\override.exe", Environment: env)])],
            },
            appPathOverride: appPath
        );
        var group = Assert.IsType<GroupOperation>(Assert.Single(overridden.Operations));
        var overriddenLaunch = Assert.IsType<LaunchOperation>(Assert.Single(group.Steps));
        Assert.Same(env, overriddenLaunch.Environment);
    }

    /// <summary>
    /// graft_launch rejects invalid environment dictionaries with action.failed without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root.
    /// - Invalid environment dictionaries covering blank key, null value, case-insensitive duplicates, and reserved GRAFT_* keys.
    ///
    /// Steps:
    /// - Call GraftAtomicTools.Launch with an allowed-root appPath and each invalid dictionary.
    ///
    /// Expected:
    /// - Returns IsError=true, ok=false, code=action.failed, and omits secret values from the response text.
    /// </remarks>
    [Theory]
    [InlineData("blank")]
    [InlineData("nullValue")]
    [InlineData("duplicate")]
    [InlineData("reservedEnable")]
    [InlineData("reservedPipe")]
    [InlineData("reservedToken")]
    public async Task Launch_InvalidEnvironment_ReturnsActionFailedWithoutLeakingValue(string kind)
    {
        var (env, secrets) = BuildInvalidEnvironment(kind);
        var result = await new GraftAtomicTools(new GraftSessionHub()).Launch(appPath: Path.Combine(_root, "Missing.exe"), environment: env);

        AssertActionFailedWithoutSecrets(result, secrets);
    }

    /// <summary>
    /// graft_run_scenario rejects invalid environment option dictionaries with action.failed without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root.
    /// - Valid scenario JSON pointing to an allowed-root appPath.
    ///
    /// Steps:
    /// - Call GraftRunScenarioTool.RunScenario with each invalid environment dictionary.
    ///
    /// Expected:
    /// - Returns IsError=true, ok=false, code=action.failed, and omits secret values from the response text.
    /// </remarks>
    [Theory]
    [InlineData("blank")]
    [InlineData("nullValue")]
    [InlineData("duplicate")]
    [InlineData("reservedEnable")]
    [InlineData("reservedPipe")]
    [InlineData("reservedToken")]
    public async Task RunScenario_InvalidOptionsEnvironment_ReturnsActionFailedWithoutLeakingValue(string kind)
    {
        var (env, secrets) = BuildInvalidEnvironment(kind);
        var appJson = JsonSerializer.Serialize(Path.Combine(_root, "Missing.exe"));
        var scenarioJson = $$"""{ "v": 1, "steps": [ { "action": "launch", "appPath": {{appJson}} } ] }""";

        var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(scenarioJson: scenarioJson, environment: env);

        AssertActionFailedWithoutSecrets(result, secrets);
    }

    /// <summary>
    /// graft_run_scenario rejects invalid launch.environment payloads in scenarioJson without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root.
    /// - Scenario JSON documents containing blank keys, non-string values, exact or case-insensitive duplicate keys, or reserved GRAFT_* keys.
    ///
    /// Steps:
    /// - Call GraftRunScenarioTool.RunScenario with each scenarioJson payload.
    ///
    /// Expected:
    /// - Returns IsError=true, ok=false, code=action.failed, and omits secret values from the response text.
    /// </remarks>
    [Theory]
    [InlineData("""{ "   ": "mcp-secret-blank" }""", "mcp-secret-blank")]
    [InlineData("""{ "KEY": 123456 }""", "123456")]
    [InlineData("""{ "KEY": null }""", "")]
    [InlineData("""{ "API_KEY": "mcp-dup-1", "API_KEY": "mcp-dup-2" }""", "mcp-dup-1|mcp-dup-2")]
    [InlineData("""{ "API_KEY": "mcp-dup-3", "api_key": "mcp-dup-4" }""", "mcp-dup-3|mcp-dup-4")]
    [InlineData("""{ "GRAFT_ENABLE": "mcp-reserved-enable" }""", "mcp-reserved-enable")]
    public async Task RunScenario_InvalidScenarioJsonEnvironment_ReturnsActionFailedWithoutLeakingValue(string envJson, string secretPipe)
    {
        var appJson = JsonSerializer.Serialize(Path.Combine(_root, "Missing.exe"));
        var scenarioJson = $$"""{ "v": 1, "steps": [ { "action": "launch", "appPath": {{appJson}}, "environment": {{envJson}} } ] }""";

        var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(scenarioJson: scenarioJson);

        var secrets = string.IsNullOrEmpty(secretPipe) ? [] : secretPipe.Split('|');
        AssertActionFailedWithoutSecrets(result, secrets);
    }

    /// <summary>
    /// Valid environment values do not leak into graft_launch or graft_run_scenario error responses when launch fails.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root.
    /// - Allowed-root appPath that does not exist on disk.
    ///
    /// Steps:
    /// - Call GraftAtomicTools.Launch with a secret environment value.
    /// - Call GraftRunScenarioTool.RunScenario with distinct secret values in launch.environment and environment override.
    ///
    /// Expected:
    /// - Both return IsError=true with code action.failed and neither response contains any environment value.
    /// </remarks>
    [Fact]
    public async Task LaunchAndRunScenario_MissingAppWithValidEnvironment_DoesNotLeakValues()
    {
        const string launchSecret = "mcp-launch-secret-4411";
        const string scenarioSecret = "mcp-scenario-secret-5522";
        const string overrideSecret = "mcp-override-secret-6633";
        var missingApp = Path.Combine(_root, "DoesNotExist.exe");

        var launchResult = await new GraftAtomicTools(new GraftSessionHub()).Launch(
            appPath: missingApp,
            environment: new Dictionary<string, string> { ["API_TOKEN"] = launchSecret }
        );
        AssertActionFailedWithoutSecrets(launchResult, [launchSecret]);

        var scenarioJson = $$"""
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": {{JsonSerializer.Serialize(missingApp)}},
                  "environment": { "API_TOKEN": "{{scenarioSecret}}" }
                }
              ]
            }
            """;
        var scenarioResult = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(
            scenarioJson: scenarioJson,
            environment: new Dictionary<string, string> { ["api_token"] = overrideSecret }
        );
        AssertActionFailedWithoutSecrets(scenarioResult, [scenarioSecret, overrideSecret]);
    }

    /// <summary>
    /// MCP tool metadata exposes the optional environment object property on graft_launch and graft_run_scenario.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built beside the test assembly.
    ///
    /// Steps:
    /// - Connect over stdio transport and call ListToolsAsync.
    /// - Inspect JsonSchema properties for graft_launch and graft_run_scenario.
    ///
    /// Expected:
    /// - Both tools expose an environment property in their input schema.
    /// </remarks>
    [Fact]
    public async Task ListTools_ExposesEnvironmentSchemaOnLaunchAndRunScenario()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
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
        var tools = await client.ListToolsAsync();

        var launchTool = Assert.Single(tools, t => t.Name == "graft_launch");
        var runScenarioTool = Assert.Single(tools, t => t.Name == "graft_run_scenario");

        Assert.True(launchTool.JsonSchema.GetProperty("properties").TryGetProperty("environment", out _));
        Assert.True(runScenarioTool.JsonSchema.GetProperty("properties").TryGetProperty("environment", out _));
    }

    private static (Dictionary<string, string> Env, string[] Secrets) BuildInvalidEnvironment(string kind)
    {
        const string firstSecret = "mcp-secret-one-7711";
        const string secondSecret = "mcp-secret-two-8822";
        return kind switch
        {
            "blank" => (new Dictionary<string, string>(StringComparer.Ordinal) { ["  "] = firstSecret }, [firstSecret]),
            "nullValue" => (new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = null! }, []),
            "duplicate" => (
                new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = firstSecret, ["token"] = secondSecret },
                [firstSecret, secondSecret]
            ),
            "reservedEnable" => (new Dictionary<string, string>(StringComparer.Ordinal) { ["graft_enable"] = firstSecret }, [firstSecret]),
            "reservedPipe" => (
                new Dictionary<string, string>(StringComparer.Ordinal) { [GraftEnvironmentNames.PipeName] = firstSecret },
                [firstSecret]
            ),
            "reservedToken" => (new Dictionary<string, string>(StringComparer.Ordinal) { ["Graft_Connect_Token"] = firstSecret }, [firstSecret]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static void AssertActionFailedWithoutSecrets(CallToolResult result, string[] secrets)
    {
        Assert.True(result.IsError);
        var text = string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        using var doc = JsonDocument.Parse(text);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }
}
