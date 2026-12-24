using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests verifying <see cref="McpPathPolicy.CanonicalizeScenario"/> and <see cref="GraftRunScenarioTool"/>
/// preserve and enforce Scenario root <c>waitOptions</c> and per-step <c>timeoutMs</c> (#399).
/// </summary>
[Collection(McpUiCollection.Name)]
public sealed class McpTimeoutOverridesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-timeout-" + Guid.NewGuid().ToString("N"));

    public McpTimeoutOverridesTests()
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
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// McpPathPolicy.CanonicalizeScenario preserves root WaitOptions and per-step TimeoutMs on rewritten and nested operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to _root
    /// - ScenarioDocument with root WaitOptions and TimeoutMs on screenshot, expectScreenshot, dropFiles, and a nested invoke inside a group
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null)
    ///
    /// Expected:
    /// - Canonicalized document preserves WaitOptions identically
    /// - ScreenshotOperation, ExpectScreenshotOperation, DropFilesOperation, and nested InvokeOperation preserve TimeoutMs while paths are canonicalized
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_PreservesRootWaitOptionsAndStepTimeoutMs()
    {
        var waitOptions = new ScenarioWaitOptions(
            ActionTimeout: TimeSpan.FromMilliseconds(1500),
            ExpectTimeout: TimeSpan.FromMilliseconds(3000),
            PollInterval: TimeSpan.FromMilliseconds(25)
        );
        var appPath = Path.Combine(_root, "sub", "..", "App.exe");
        var shotPath = Path.Combine(_root, "sub", "..", "shot.png");
        var baselinePath = Path.Combine(_root, "sub", "..", "base.png");
        var dropPath = Path.Combine(_root, "sub", "..", "file.txt");

        var doc = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Name = "canonicalize-timeouts",
            WaitOptions = waitOptions,
            Operations =
            [
                new LaunchOperation(appPath),
                new ScreenshotOperation(shotPath, Selector.ByAutomationId("Panel")) { TimeoutMs = 1200 },
                new ExpectScreenshotOperation(baselinePath, Selector.ByAutomationId("Panel")) { TimeoutMs = 1300 },
                new DropFilesOperation(Selector.ByAutomationId("DropZone"), [dropPath]) { TimeoutMs = 1400 },
                new GroupOperation("Nested", [new InvokeOperation(Selector.ByAutomationId("Btn")) { TimeoutMs = 900 }]),
            ],
        };

        var canonical = McpPathPolicy.CanonicalizeScenario(doc, appPathOverride: null);

        Assert.Equal(waitOptions, canonical.WaitOptions);
        var shot = Assert.IsType<ScreenshotOperation>(canonical.Operations[1]);
        Assert.Equal(Path.GetFullPath(shotPath), shot.Path);
        Assert.Equal(1200, shot.TimeoutMs);

        var expectShot = Assert.IsType<ExpectScreenshotOperation>(canonical.Operations[2]);
        Assert.Equal(Path.GetFullPath(baselinePath), expectShot.BaselinePath);
        Assert.Equal(1300, expectShot.TimeoutMs);

        var drop = Assert.IsType<DropFilesOperation>(canonical.Operations[3]);
        Assert.Equal([Path.GetFullPath(dropPath)], drop.Paths);
        Assert.Equal(1400, drop.TimeoutMs);

        var group = Assert.IsType<GroupOperation>(canonical.Operations[4]);
        var invoke = Assert.IsType<InvokeOperation>(Assert.Single(group.Steps));
        Assert.Equal(900, invoke.TimeoutMs);
    }

    /// <summary>
    /// graft_run_scenario honors Scenario root waitOptions and per-step timeoutMs over a fake agent session.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning an empty tree so waitFor times out
    /// - Scenario 1 sets root waitOptions expectTimeoutMs=80, pollIntervalMs=15
    /// - Scenario 2 sets root waitOptions expectTimeoutMs=5000, pollIntervalMs=15 with per-step waitFor timeoutMs=65
    ///
    /// Steps:
    /// - Run both scenarios through GraftRunScenarioTool.RunScenarioAsync
    ///
    /// Expected:
    /// - Scenario 1 returns IsError=true with code action.timeout mentioning 0.08s
    /// - Scenario 2 returns IsError=true with code action.timeout mentioning 0.065s
    /// </remarks>
    [Fact]
    public async Task RunScenario_HonorsRootWaitOptionsAndPerStepTimeoutMs()
    {
        var appPath = Path.Combine(_root, "Fake.exe");
        var rootBudgetJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-root-timeout",
                waitOptions = new { expectTimeoutMs = 80, pollIntervalMs = 15 },
                steps = new object[] { new { action = "launch", appPath }, new { action = "waitFor", automationId = "Missing" } },
            }
        );

        var rootResponse = await RunWithEmptyTreeAgentAsync(rootBudgetJson);
        Assert.True(rootResponse.IsError);
        using (var doc = JsonDocument.Parse(GetText(rootResponse)))
        {
            Assert.Equal(GraftErrorCodes.ActionTimeout, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("0.08s", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        var stepOverrideJson = JsonSerializer.Serialize(
            new
            {
                v = 1,
                name = "mcp-step-timeout",
                waitOptions = new { expectTimeoutMs = 5000, pollIntervalMs = 15 },
                steps = new object[]
                {
                    new { action = "launch", appPath },
                    new
                    {
                        action = "waitFor",
                        automationId = "Missing",
                        timeoutMs = 65,
                    },
                },
            }
        );

        var stepResponse = await RunWithEmptyTreeAgentAsync(stepOverrideJson);
        Assert.True(stepResponse.IsError);
        using (var doc = JsonDocument.Parse(GetText(stepResponse)))
        {
            Assert.Equal(GraftErrorCodes.ActionTimeout, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("0.065s", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// graft_run_scenario rejects invalid waitOptions and timeoutMs on excluded steps before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON with non-positive waitOptions.actionTimeoutMs and scenario JSON with timeoutMs on listWindows
    ///
    /// Steps:
    /// - Call GraftRunScenarioTool.RunScenarioAsync with a launcher delegate that throws if invoked
    ///
    /// Expected:
    /// - Both return IsError=true with code action.failed and never invoke the launcher
    /// </remarks>
    [Fact]
    public async Task RunScenario_InvalidWaitOptionsOrExcludedTimeoutMs_ReturnsErrorWithoutLaunching()
    {
        var appPath = Path.Combine(_root, "Fake.exe");
        var launchCount = 0;
        var invalidPayloads = new[]
        {
            JsonSerializer.Serialize(
                new
                {
                    v = 1,
                    waitOptions = new { actionTimeoutMs = 0 },
                    steps = new object[] { new { action = "launch", appPath } },
                }
            ),
            JsonSerializer.Serialize(
                new { v = 1, steps = new object[] { new { action = "launch", appPath }, new { action = "listWindows", timeoutMs = 500 } } }
            ),
        };

        await using var hub = new GraftSessionHub();
        var tool = new GraftRunScenarioTool(hub);

        foreach (var json in invalidPayloads)
        {
            var result = await tool.RunScenarioAsync(
                json,
                scenarioPath: null,
                appPath: null,
                environment: null,
                resultPath: null,
                launcher: (_, _) =>
                {
                    launchCount++;
                    throw new InvalidOperationException("Launcher must not run.");
                }
            );

            Assert.True(result.IsError);
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, launchCount);
    }

    private static async Task<CallToolResult> RunWithEmptyTreeAgentAsync(string scenarioJson)
    {
        var pipeName = "graft-mcp-to-" + Guid.NewGuid().ToString("N");
        var emptyTree = new TreeNode
        {
            ControlType = "Window",
            Name = "Main",
            AutomationId = "Main",
            Bounds = new ElementBounds(),
            Enabled = true,
            Visible = true,
            Children = [],
        };

        var server = Task.Run(async () =>
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await pipe.WaitForConnectionAsync();
            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(pipe);
                await JsonMessageCodec.WriteResponseAsync(
                    pipe,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = handshake.Id,
                        Ok = true,
                    }
                );

                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(pipe);
                    var response =
                        req.Method == ProtocolMethods.GetTree
                            ? new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = emptyTree }, JsonMessageCodec.Options),
                            }
                            : new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Unexpected {req.Method}" },
                            };
                    await JsonMessageCodec.WriteResponseAsync(pipe, response);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

        try
        {
            await using var hub = new GraftSessionHub();
            var tool = new GraftRunScenarioTool(hub);
            return await tool.RunScenarioAsync(
                scenarioJson,
                scenarioPath: null,
                appPath: null,
                environment: null,
                resultPath: null,
                launcher: async (_, ct) =>
                {
                    var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), ct);
                    var process =
                        Process.Start(
                            new ProcessStartInfo
                            {
                                FileName = "cmd.exe",
                                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                                CreateNoWindow = true,
                                UseShellExecute = false,
                            }
                        ) ?? throw new InvalidOperationException("Failed to start placeholder process.");
                    var instance = Activator.CreateInstance(
                        typeof(GraftSession),
                        BindingFlags.Instance | BindingFlags.NonPublic,
                        binder: null,
                        args: [process, connection, null],
                        culture: null
                    );
                    return (GraftSession)instance!;
                }
            );
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
