using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for structured <see cref="ScenarioRunResult"/> output, <c>resultPath</c> confinement,
/// and secret non-leakage on MCP <c>graft_run_scenario</c>.
/// </summary>
[Collection(McpUiCollection.Name)]
public sealed class McpScenarioRunResultTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-result-" + Guid.NewGuid().ToString("N"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "graft-mcp-outside-" + Guid.NewGuid().ToString("N"));

    public McpScenarioRunResultTests()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_outside);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        TryDelete(_root);
        TryDelete(_outside);
    }

    /// <summary>
    /// graft_run_scenario rejects resultPath values outside GRAFT_MCP_ALLOWED_ROOTS or blank before launching.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to _root
    /// - Scenario launching an app inside _root
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath outside _root, empty string, and whitespace string
    ///
    /// Expected:
    /// - Every call returns IsError=true with ok=false and code action.failed
    /// - The launcher delegate is never invoked
    /// </remarks>
    [Fact]
    public async Task RunScenario_InvalidOrDisallowedResultPath_ReturnsErrorWithoutLaunching()
    {
        var appPath = Path.Combine(_root, "Fake.exe");
        var scenarioJson = JsonSerializer.Serialize(new { v = 1, steps = new object[] { new { action = "launch", appPath } } });
        var outsideResultPath = Path.Combine(_outside, "result.json");
        var launchCount = 0;

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);

        foreach (var badPath in new[] { outsideResultPath, string.Empty, "   " })
        {
            var result = await tool.RunScenarioAsync(
                scenarioJson,
                scenarioPath: null,
                appPath: null,
                environment: null,
                resultPath: badPath,
                launcher: (_, _) =>
                {
                    launchCount++;
                    throw new InvalidOperationException("Launcher must not run.");
                }
            );

            Assert.True(result.IsError);
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, launchCount);
        Assert.False(File.Exists(outsideResultPath));
    }

    /// <summary>
    /// Passing graft_run_scenario returns the structured v:1 result payload while preserving name and operations, and exports resultPath.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Allowed root _root with a target resultPath inside _root
    /// - Valid scenario JSON with name, description, launch, and a described group containing listWindows
    /// - Fake agent returning OK for listWindows
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath set
    /// - Inspect MCP response JSON and exported file JSON
    ///
    /// Expected:
    /// - IsError is false, ok is true, v is 1, name and operations (2 top-level ops) are preserved
    /// - totalSteps and passedSteps equal 2 (leaves only), failedSteps is 0, and nested group metadata is present
    /// - Exported resultPath JSON deserializes cleanly as v:1
    /// </remarks>
    [Fact]
    public async Task RunScenario_PassingWithResultPath_PreservesNameOperationsAndExportsJson()
    {
        var pipeName = "graft-mcp-res-pass-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: false);
        var appPath = Path.Combine(_root, "Fake.exe");
        var resultPath = Path.Combine(_root, "out", "run-result.json");
        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-pass",
                description = "MCP structured result test.",
                steps = new object[]
                {
                    new { action = "launch", appPath },
                    new
                    {
                        action = "group",
                        name = "Verify",
                        description = "Checks windows.",
                        steps = new object[] { new { action = "listWindows" } },
                    },
                },
            }
        );

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(response.IsError, GetText(response));
        using var doc = JsonDocument.Parse(GetText(response));
        var root = doc.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal("mcp-pass", root.GetProperty("name").GetString());
        Assert.Equal(2, root.GetProperty("operations").GetInt32());
        Assert.Equal("MCP structured result test.", root.GetProperty("description").GetString());
        Assert.Equal(ScenarioRunStatuses.Passed, root.GetProperty("status").GetString());
        Assert.Equal(2, root.GetProperty("totalSteps").GetInt32());
        Assert.Equal(2, root.GetProperty("passedSteps").GetInt32());
        Assert.Equal(0, root.GetProperty("failedSteps").GetInt32());

        var group = root.GetProperty("steps")[1];
        Assert.Equal(ScenarioActions.Group, group.GetProperty("action").GetString());
        Assert.Equal("Verify", group.GetProperty("name").GetString());
        Assert.Equal("Checks windows.", group.GetProperty("description").GetString());
        Assert.Equal(1, group.GetProperty("steps").GetArrayLength());

        Assert.True(File.Exists(resultPath));
        var exported = ScenarioRunResultJson.Deserialize(await File.ReadAllTextAsync(resultPath));
        Assert.Equal(ScenarioRunStatuses.Passed, exported.Status);
        Assert.Equal(2, exported.TotalSteps);
    }

    /// <summary>
    /// Failing graft_run_scenario returns IsError=true with code, message, report, and structured result fields, and writes resultPath.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid scenario JSON with a described group containing a failing listWindows step
    /// - Fake agent returning action.failed for listWindows
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath inside _root
    ///
    /// Expected:
    /// - IsError is true, ok is false, name and operations are preserved
    /// - code, message, report (with stepPath and stepDescription), status="failed", steps, and error are all returned
    /// - Exported resultPath JSON exists and records status="failed"
    /// </remarks>
    [Fact]
    public async Task RunScenario_FailingWithResultPath_ReturnsStructuredErrorAndExportsJson()
    {
        var pipeName = "graft-mcp-res-fail-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: true, failMessage: "list failed");
        var appPath = Path.Combine(_root, "Fake.exe");
        var resultPath = Path.Combine(_root, "fail-result.json");
        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-fail",
                steps = new object[]
                {
                    new { action = "launch", appPath },
                    new
                    {
                        action = "group",
                        name = "Inspect",
                        description = "Inspects open windows.",
                        steps = new object[] { new { action = "listWindows" } },
                    },
                },
            }
        );

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(response.IsError);
        using var doc = JsonDocument.Parse(GetText(response));
        var root = doc.RootElement;
        Assert.False(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal("mcp-fail", root.GetProperty("name").GetString());
        Assert.Equal(2, root.GetProperty("operations").GetInt32());
        Assert.Equal(ScenarioRunStatuses.Failed, root.GetProperty("status").GetString());
        Assert.Equal(GraftErrorCodes.ActionFailed, root.GetProperty("code").GetString());
        Assert.Contains("list failed", root.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, root.GetProperty("totalSteps").GetInt32());
        Assert.Equal(1, root.GetProperty("passedSteps").GetInt32());
        Assert.Equal(1, root.GetProperty("failedSteps").GetInt32());

        var report = root.GetProperty("report");
        Assert.Equal(["Inspect"], report.GetProperty("stepPath").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("Inspects open windows.", report.GetProperty("stepDescription").GetString());
        Assert.True(root.TryGetProperty("error", out _));

        Assert.True(File.Exists(resultPath));
        Assert.Equal(ScenarioRunStatuses.Failed, ScenarioRunResultJson.Deserialize(await File.ReadAllTextAsync(resultPath)).Status);
    }

    /// <summary>
    /// graft_run_scenario never leaks PasswordBox or redact:true input secrets in the MCP payload or exported result file.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario performing a PasswordBox setValue (redact=false) and a TextBox paste (redact=true) before a failing listWindows step
    /// - Fake agent echoing both secrets in the error message, tree, and app diagnostics
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath inside _root
    ///
    /// Expected:
    /// - Neither secret appears in the MCP response JSON or exported resultPath JSON
    /// - "[redacted]" appears and FailureReport preserves stepPath and stepDescription while stripping tree/screenshotPath/appDiagnostics
    /// </remarks>
    [Fact]
    public async Task RunScenario_SecretsInPasswordBoxAndRedactTrue_NeverLeakInResponseOrFile()
    {
        const string pwdSecret = "mcp-scen-pwd-8844";
        const string pasteSecret = "mcp-scen-paste-7733";
        var pipeName = "graft-mcp-res-sec-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(
            pipeName,
            failListWindows: true,
            failMessage: $"echo {pwdSecret} and {pasteSecret}",
            echoSecretInDiagnostics: $"{pwdSecret}/{pasteSecret}"
        );
        var appPath = Path.Combine(_root, "Fake.exe");
        var resultPath = Path.Combine(_root, "secret-result.json");
        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-secret",
                steps = new object[]
                {
                    new { action = "launch", appPath },
                    new
                    {
                        action = "group",
                        name = "Auth",
                        description = "Submits credentials.",
                        steps = new object[]
                        {
                            new
                            {
                                action = "setValue",
                                automationId = "PwdBox",
                                value = pwdSecret,
                                redact = false,
                            },
                            new
                            {
                                action = "paste",
                                automationId = "ApiKeyBox",
                                text = pasteSecret,
                                redact = true,
                            },
                            new { action = "listWindows" },
                        },
                    },
                },
            }
        );

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        var responseText = GetText(response);
        var fileText = await File.ReadAllTextAsync(resultPath);
        Assert.True(response.IsError);
        Assert.DoesNotContain(pwdSecret, responseText, StringComparison.Ordinal);
        Assert.DoesNotContain(pasteSecret, responseText, StringComparison.Ordinal);
        Assert.DoesNotContain(pwdSecret, fileText, StringComparison.Ordinal);
        Assert.DoesNotContain(pasteSecret, fileText, StringComparison.Ordinal);
        Assert.Contains(OperationLog.RedactedValue, responseText, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(responseText);
        var report = doc.RootElement.GetProperty("report");
        Assert.Equal(["Auth"], report.GetProperty("stepPath").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("Submits credentials.", report.GetProperty("stepDescription").GetString());
        Assert.False(report.TryGetProperty("tree", out _));
        Assert.False(report.TryGetProperty("screenshotPath", out _));
        Assert.False(report.TryGetProperty("appDiagnostics", out _));
    }

    /// <summary>
    /// graft_run_scenario surfaces a resultPath write failure as IsError=true with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - resultPath points to the existing allowed root directory _root (unwritable as a file)
    /// - Fake agent returning OK
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath=_root
    ///
    /// Expected:
    /// - Returns IsError=true, ok=false, and code action.failed mentioning result write failure
    /// </remarks>
    [Fact]
    public async Task RunScenario_UnwritableResultPath_ReturnsActionFailed()
    {
        var pipeName = "graft-mcp-res-unwritable-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: false);
        var appPath = Path.Combine(_root, "Fake.exe");
        var scenarioJson = JsonSerializer.Serialize(new { v = 1, steps = new object[] { new { action = "launch", appPath } } });

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, null, _root, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(response.IsError);
        using var doc = JsonDocument.Parse(GetText(response));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains("Failed to write scenario result", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// graft_run_scenario forwards environment, resultPath, and DocsScenarioAnnotationWriter together and never leaks environment values on pass or failure.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Allowed root _root with target SVG screenshot, sidecar, and resultPath inside _root
    /// - Scenario JSON containing launch.environment, an SVG + sidecar screenshot step, and listWindows
    /// - MCP environment override replacing SHARED case-insensitively and adding OPTIONS_ONLY
    /// - Fake agent responding to screenshot and listWindows (first passing, then failing)
    ///
    /// Steps:
    /// - Call RunScenarioAsync with both environment and resultPath on a passing scenario
    /// - Call RunScenarioAsync with both environment and resultPath on a failing scenario
    ///
    /// Expected:
    /// - Launcher receives the merged case-insensitive environment with MCP override precedence
    /// - DocsScenarioAnnotationWriter writes the SVG and sidecar files and step artifacts record both paths
    /// - Both passing and failing runs export v:1 resultPath JSON and omit every environment value from MCP payloads and files
    /// </remarks>
    [Fact]
    public async Task RunScenario_WithEnvironmentResultPathAndAnnotatedScreenshot_IntegratesWithoutLeakingValues()
    {
        const string scenarioSharedSecret = "mcp-env-shared-scenario-101";
        const string scenarioOnlySecret = "mcp-env-only-scenario-202";
        const string overrideSharedSecret = "mcp-env-shared-override-303";
        const string overrideOnlySecret = "mcp-env-only-override-404";

        var appPath = Path.Combine(_root, "Fake.exe");
        var svgPath = Path.Combine(_root, "shots", "annotated.svg");
        var sidecarPath = Path.Combine(_root, "shots", "annotated.sidecar.json");
        var passResultPath = Path.Combine(_root, "out", "env-pass.json");
        var failResultPath = Path.Combine(_root, "out", "env-fail.json");

        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-env-and-result",
                steps = new object[]
                {
                    new
                    {
                        action = "launch",
                        appPath,
                        environment = new Dictionary<string, string> { ["SHARED"] = scenarioSharedSecret, ["SCENARIO_ONLY"] = scenarioOnlySecret },
                    },
                    new
                    {
                        action = "screenshot",
                        path = svgPath,
                        format = ScreenshotOutputFormat.Svg,
                        sidecarPath,
                    },
                    new { action = "listWindows" },
                },
            }
        );

        var envOverride = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["shared"] = overrideSharedSecret,
            ["OPTIONS_ONLY"] = overrideOnlySecret,
        };

        var passPipe = "graft-mcp-env-res-pass-" + Guid.NewGuid().ToString("N");
        var passServer = RunFakeAgentAsync(passPipe, failListWindows: false);
        LaunchOptions? capturedLaunch = null;

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var passResponse = await tool.RunScenarioAsync(
            scenarioJson,
            scenarioPath: null,
            appPath: null,
            environment: envOverride,
            resultPath: passResultPath,
            launcher: (launchOptions, ct) =>
            {
                capturedLaunch = launchOptions;
                return CreateSessionAsync(passPipe, ct);
            }
        );
        await passServer.WaitAsync(TimeSpan.FromSeconds(5));

        var passResponseText = GetText(passResponse);
        Assert.False(passResponse.IsError, passResponseText);
        Assert.NotNull(capturedLaunch?.Environment);
        Assert.Equal(3, capturedLaunch.Environment.Count);
        Assert.Equal(overrideSharedSecret, capturedLaunch.Environment["SHARED"]);
        Assert.Equal(scenarioOnlySecret, capturedLaunch.Environment["SCENARIO_ONLY"]);
        Assert.Equal(overrideOnlySecret, capturedLaunch.Environment["OPTIONS_ONLY"]);

        Assert.True(File.Exists(svgPath));
        Assert.True(File.Exists(sidecarPath));
        Assert.True(File.Exists(passResultPath));

        var passFileText = await File.ReadAllTextAsync(passResultPath);
        var passExported = ScenarioRunResultJson.Deserialize(passFileText);
        Assert.Equal(ScenarioRunStatuses.Passed, passExported.Status);
        Assert.Equal(Path.GetFullPath(svgPath), passExported.Steps[1].Artifacts?.ScreenshotPath);
        Assert.Equal(Path.GetFullPath(sidecarPath), passExported.Steps[1].Artifacts?.SidecarPath);

        var failPipe = "graft-mcp-env-res-fail-" + Guid.NewGuid().ToString("N");
        var failServer = RunFakeAgentAsync(failPipe, failListWindows: true, failMessage: "windows failed");
        var failResponse = await tool.RunScenarioAsync(
            scenarioJson,
            scenarioPath: null,
            appPath: null,
            environment: envOverride,
            resultPath: failResultPath,
            launcher: (_, ct) => CreateSessionAsync(failPipe, ct)
        );
        await failServer.WaitAsync(TimeSpan.FromSeconds(5));

        var failResponseText = GetText(failResponse);
        Assert.True(failResponse.IsError);
        Assert.True(File.Exists(failResultPath));
        var failFileText = await File.ReadAllTextAsync(failResultPath);
        Assert.Equal(ScenarioRunStatuses.Failed, ScenarioRunResultJson.Deserialize(failFileText).Status);

        foreach (var secret in new[] { scenarioSharedSecret, scenarioOnlySecret, overrideSharedSecret, overrideOnlySecret })
        {
            Assert.DoesNotContain(secret, passResponseText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, passFileText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, failResponseText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, failFileText, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Failing graft_run_scenario round-trips a depth-50 FailureReport.Tree through the MCP payload, top-level report field, and exported resultPath file.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Allowed root _root with target resultPath inside _root
    /// - Scenario JSON with launch and a described group containing a failing listWindows step
    /// - Fake named-pipe agent returning action.failed for listWindows and a depth-50 TreeNode chain for getTree
    ///
    /// Steps:
    /// - Call RunScenarioAsync with resultPath set
    /// - Parse the MCP response JSON with JsonDocumentOptions { MaxDepth = 256 }
    /// - Deserialize the exported resultPath file with ScenarioRunResultJson.Deserialize
    ///
    /// Expected:
    /// - RunScenarioAsync returns IsError=true with ok=false, status="failed", and code action.failed without throwing JsonException or JsonReaderException
    /// - Top-level report.tree, error.report.tree, and nested failing leaf steps[1].steps[0].error.report.tree all preserve the depth-50 leaf AutomationId
    /// - Exported resultPath JSON deserializes cleanly and preserves the depth-50 leaf AutomationId
    /// </remarks>
    [Fact]
    public async Task RunScenario_FailingWithDepth50Tree_RoundTripsPayloadReportAndResultFile()
    {
        var pipeName = "graft-mcp-res-depth50-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: true, failMessage: "deep tree list failed", treeRootOverride: BuildDeepTree(50));
        var appPath = Path.Combine(_root, "Fake.exe");
        var resultPath = Path.Combine(_root, "out", "depth50-result.json");
        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-depth-50",
                steps = new object[]
                {
                    new { action = "launch", appPath },
                    new
                    {
                        action = "group",
                        name = "DeepInspect",
                        description = "Inspects a depth-50 tree.",
                        steps = new object[] { new { action = "listWindows" } },
                    },
                },
            }
        );

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        var responseText = GetText(response);
        Assert.True(response.IsError);
        using var doc = JsonDocument.Parse(responseText, new JsonDocumentOptions { MaxDepth = 256 });
        var root = doc.RootElement;
        Assert.False(root.GetProperty("ok").GetBoolean());
        Assert.Equal(ScenarioRunStatuses.Failed, root.GetProperty("status").GetString());
        Assert.Equal(GraftErrorCodes.ActionFailed, root.GetProperty("code").GetString());
        Assert.Contains("deep tree list failed", root.GetProperty("message").GetString(), StringComparison.Ordinal);

        Assert.Equal((50, "Depth50Leaf"), WalkJsonTreeToDeepestLeaf(root.GetProperty("report").GetProperty("tree")));
        Assert.Equal((50, "Depth50Leaf"), WalkJsonTreeToDeepestLeaf(root.GetProperty("error").GetProperty("report").GetProperty("tree")));
        var leafErrorTree = root.GetProperty("steps")[1].GetProperty("steps")[0].GetProperty("error").GetProperty("report").GetProperty("tree");
        Assert.Equal((50, "Depth50Leaf"), WalkJsonTreeToDeepestLeaf(leafErrorTree));

        Assert.True(File.Exists(resultPath));
        var exported = ScenarioRunResultJson.Deserialize(await File.ReadAllTextAsync(resultPath));
        Assert.Equal(ScenarioRunStatuses.Failed, exported.Status);
        Assert.NotNull(exported.Error?.Report?.Tree);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(exported.Error.Report.Tree));
    }

    /// <summary>
    /// Unexpected non-GraftException errors escaping ScenarioRunner have redacted and environment secrets scrubbed from the MCP response and exported result file.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON containing a launch.environment secret and a redact:true paste step secret
    /// - MCP environment override containing a distinct secret value
    /// - Custom launcher throwing InvalidOperationException with a message echoing all three secret values
    ///
    /// Steps:
    /// - Call RunScenarioAsync with environment override and resultPath inside _root
    /// - Inspect the MCP response text and the exported resultPath JSON
    ///
    /// Expected:
    /// - Returns IsError=true with ok=false and code action.failed
    /// - None of the three secrets appear in the MCP response or the exported resultPath file, and "[redacted]" appears
    /// </remarks>
    [Fact]
    public async Task RunScenario_UnexpectedExceptionEscapingRunner_ScrubsRedactedAndEnvironmentSecrets()
    {
        const string redactSecret = "mcp-unexpected-redact-9111";
        const string launchEnvSecret = "mcp-unexpected-launch-env-9222";
        const string overrideEnvSecret = "mcp-unexpected-override-env-9333";

        var appPath = Path.Combine(_root, "Fake.exe");
        var resultPath = Path.Combine(_root, "out", "unexpected-error.json");
        var scenarioJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-unexpected-secret",
                steps = new object[]
                {
                    new
                    {
                        action = "launch",
                        appPath,
                        environment = new Dictionary<string, string> { ["LAUNCH_SECRET"] = launchEnvSecret },
                    },
                    new
                    {
                        action = "paste",
                        automationId = "SecretBox",
                        text = redactSecret,
                        redact = true,
                    },
                },
            }
        );

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);
        var response = await tool.RunScenarioAsync(
            scenarioJson,
            scenarioPath: null,
            appPath: null,
            environment: new Dictionary<string, string> { ["OVERRIDE_SECRET"] = overrideEnvSecret },
            resultPath: resultPath,
            launcher: (_, _) =>
                throw new InvalidOperationException($"launcher crashed with {redactSecret}, {launchEnvSecret}, and {overrideEnvSecret}")
        );

        var responseText = GetText(response);
        Assert.True(response.IsError);
        using var doc = JsonDocument.Parse(responseText);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains(OperationLog.RedactedValue, responseText, StringComparison.Ordinal);

        Assert.True(File.Exists(resultPath));
        var fileText = await File.ReadAllTextAsync(resultPath);
        Assert.Contains(OperationLog.RedactedValue, fileText, StringComparison.Ordinal);

        foreach (var secret in new[] { redactSecret, launchEnvSecret, overrideEnvSecret })
        {
            Assert.DoesNotContain(secret, responseText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, fileText, StringComparison.Ordinal);
        }
    }

    private static TreeNode BuildDeepTree(int depth)
    {
        var current = new TreeNode
        {
            ControlType = "Button",
            Name = $"Leaf {depth}",
            AutomationId = $"Depth{depth}Leaf",
            Bounds = new ElementBounds(),
            Children = [],
        };

        for (var level = depth - 1; level >= 0; level--)
        {
            current = new TreeNode
            {
                ControlType = level == 0 ? "Window" : "Border",
                Name = $"Level {level}",
                AutomationId = $"Level{level}",
                Bounds = new ElementBounds(),
                Children = [current],
            };
        }

        return current;
    }

    private static (int Depth, string AutomationId) WalkToDeepestLeaf(TreeNode root)
    {
        var depth = 0;
        var current = root;
        while (current.Children.Count > 0)
        {
            current = current.Children[0];
            depth++;
        }

        return (depth, current.AutomationId);
    }

    private static (int Depth, string AutomationId) WalkJsonTreeToDeepestLeaf(JsonElement root)
    {
        var depth = 0;
        var current = root;
        while (current.TryGetProperty("children", out var children) && children.GetArrayLength() > 0)
        {
            current = children[0];
            depth++;
        }

        return (depth, current.GetProperty("automationId").GetString()!);
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, CancellationToken cancellationToken)
    {
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), cancellationToken);
        var process =
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                }
            ) ?? throw new InvalidOperationException("Failed to start the placeholder process.");
        var instance = Activator.CreateInstance(
            typeof(GraftSession),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [process, connection, null],
            culture: null
        );
        return (GraftSession)instance!;
    }

    private static async Task RunFakeAgentAsync(
        string pipeName,
        bool failListWindows,
        string failMessage = "boom",
        string? echoSecretInDiagnostics = null,
        TreeNode? treeRootOverride = null
    )
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await server.WaitForConnectionAsync();

        try
        {
            var handshake = await JsonMessageCodec.ReadRequestAsync(server);
            await JsonMessageCodec.WriteResponseAsync(
                server,
                new ResponseMessage
                {
                    V = ProtocolVersion.Current,
                    Id = handshake.Id,
                    Ok = true,
                }
            );

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                switch (request.Method)
                {
                    case ProtocolMethods.ListWindows:
                        if (failListWindows)
                        {
                            await JsonMessageCodec.WriteResponseAsync(
                                server,
                                new ResponseMessage
                                {
                                    V = ProtocolVersion.Current,
                                    Id = request.Id,
                                    Ok = false,
                                    Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = failMessage },
                                }
                            );
                        }
                        else
                        {
                            await WriteOkAsync(server, request.Id, new ListWindowsResult { Windows = [] });
                        }

                        break;

                    case ProtocolMethods.GetDiagnostics:
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new GetDiagnosticsResult
                            {
                                Entries = echoSecretInDiagnostics is null
                                    ? []
                                    :
                                    [
                                        new AppDiagnosticEntry
                                        {
                                            Timestamp = DateTimeOffset.UtcNow,
                                            Category = AppDiagnosticCategories.Binding,
                                            Message = $"diag {echoSecretInDiagnostics}",
                                        },
                                    ],
                            }
                        );
                        break;

                    case ProtocolMethods.GetTree:
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new GetTreeResult
                            {
                                Root =
                                    treeRootOverride
                                    ?? new TreeNode
                                    {
                                        ControlType = "Window",
                                        Name = echoSecretInDiagnostics ?? "Main",
                                        AutomationId = "Main",
                                        Bounds = new ElementBounds(),
                                        Children =
                                        [
                                            new TreeNode
                                            {
                                                ControlType = "PasswordBox",
                                                Name = "Password",
                                                AutomationId = "PwdBox",
                                                Enabled = true,
                                                Visible = true,
                                                Bounds = new ElementBounds(),
                                                Children = [],
                                            },
                                            new TreeNode
                                            {
                                                ControlType = "TextBox",
                                                Name = "ApiKey",
                                                AutomationId = "ApiKeyBox",
                                                Enabled = true,
                                                Visible = true,
                                                Bounds = new ElementBounds(),
                                                Children = [],
                                            },
                                        ],
                                    },
                            }
                        );
                        break;

                    case ProtocolMethods.Screenshot:
                        var png = Convert.FromBase64String(
                            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
                        );
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(
                                    new ScreenshotResult
                                    {
                                        Format = "png",
                                        Width = 1,
                                        Height = 1,
                                        ByteLength = png.Length,
                                    },
                                    JsonMessageCodec.Options
                                ),
                            }
                        );
                        await FrameIO.WriteAsync(server, png);
                        break;

                    default:
                        await WriteOkAsync(server, request.Id, new { });
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static Task WriteOkAsync<T>(Stream stream, string id, T result) =>
        JsonMessageCodec.WriteResponseAsync(
            stream,
            new ResponseMessage
            {
                V = ProtocolVersion.Current,
                Id = id,
                Ok = true,
                Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
            }
        );

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }
}
