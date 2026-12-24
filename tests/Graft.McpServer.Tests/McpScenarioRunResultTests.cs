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
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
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
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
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
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, resultPath, (_, ct) => CreateSessionAsync(pipeName, ct));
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
        var response = await tool.RunScenarioAsync(scenarioJson, null, null, _root, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(response.IsError);
        using var doc = JsonDocument.Parse(GetText(response));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains("Failed to write scenario result", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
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
        string? echoSecretInDiagnostics = null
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
                                Root = new TreeNode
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
