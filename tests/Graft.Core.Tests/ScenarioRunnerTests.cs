using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ScenarioRunnerTests
{
    /// <summary>
    /// Runner rejects scenarios that do not start with launch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with only invoke
    ///
    /// Steps:
    /// - ScenarioRunner.RunAsync
    ///
    /// Expected:
    /// - GraftException action.failed about launch first
    /// </remarks>
    [Fact]
    public async Task RunAsync_WithoutLeadingLaunch_Throws()
    {
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new InvokeOperation(Selector.ByAutomationId("SampleButton"))],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("launch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner rejects a duplicate launch step before launching the first app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with two LaunchOperation entries pointing to a missing app path
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync
    ///
    /// Expected:
    /// - Throws GraftException action.failed mentioning only one launch step (not app path not found)
    /// </remarks>
    [Fact]
    public async Task RunAsync_DuplicateLaunch_ThrowsBeforeLaunch()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, null, null), new LaunchOperation(missing, null, null)],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("only one launch step", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner pre-validates programmatic select and grid operations missing both key/name and index/column.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document starting with a LaunchOperation pointing to a missing app path followed by an invalid SelectOperation or grid operation
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync for each invalid operation
    ///
    /// Expected:
    /// - Throws GraftException action.failed before attempting to start the app
    /// </remarks>
    [Theory]
    [InlineData("select")]
    [InlineData("getCellText")]
    [InlineData("setCellValue")]
    [InlineData("selectCell")]
    [InlineData("expectCellText")]
    public async Task RunAsync_ProgrammaticMissingKeyOrIndex_ThrowsBeforeLaunch(string action)
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var target = Selector.ByAutomationId("Grid");
        ScenarioOperation invalid = action switch
        {
            "select" => new SelectOperation(target, Index: null, Key: null),
            "getCellText" => new GetCellTextOperation(target, Row: 0, Column: null, ColumnKey: null),
            "setCellValue" => new SetCellValueOperation(target, Row: 0, Column: null, ColumnKey: null, Value: "x"),
            "selectCell" => new SelectCellOperation(target, Row: 0, Column: null, ColumnKey: null),
            "expectCellText" => new ExpectCellTextOperation(target, Row: 0, Column: null, ColumnKey: null, Text: "x"),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, null, null), invalid],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("requires either", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner pre-validates programmatic LaunchOperation initial window bounds before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with a LaunchOperation targeting a missing app path and invalid initial window bounds (partial width/height pair, partial X/Y pair, or non-positive size)
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync for each invalid geometry case
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed before attempting to start the app, rather than ArgumentException or ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(800, null, null, null, "initialWindowHeight")]
    [InlineData(null, 600, null, null, "initialWindowWidth")]
    [InlineData(null, null, 100, null, "initialWindowY")]
    [InlineData(null, null, null, 50, "initialWindowX")]
    [InlineData(0, 600, null, null, "must be positive")]
    [InlineData(800, -10, null, null, "must be positive")]
    public async Task RunAsync_ProgrammaticInvalidInitialWindowBounds_ThrowsBeforeLaunch(
        int? width,
        int? height,
        int? x,
        int? y,
        string expectedMention
    )
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, InitialWindowWidth: width, InitialWindowHeight: height, InitialWindowX: x, InitialWindowY: y)],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains(expectedMention, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ResolveScreenshotPath resolves relative paths against WorkingDirectory or cwd and leaves rooted paths unchanged.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Private static ScenarioRunner.ResolveScreenshotPath helper resolved via reflection
    /// - Relative path "shots/out.png" and a rooted temp path
    ///
    /// Steps:
    /// - Invoke ResolveScreenshotPath with relative path + WorkingDirectory, relative path + null options, and rooted path + WorkingDirectory
    ///
    /// Expected:
    /// - Relative path with WorkingDirectory resolves under WorkingDirectory
    /// - Relative path without WorkingDirectory resolves under the current directory
    /// - Rooted path is returned unchanged
    /// </remarks>
    [Fact]
    public void ResolveScreenshotPath_HandlesRelativeAndRootedPaths()
    {
        var method = typeof(ScenarioRunner).GetMethod("ResolveScreenshotPath", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var workDir = Path.Combine(Path.GetTempPath(), "graft-scenario-wd");
        var rooted = Path.Combine(Path.GetTempPath(), "graft-abs", "shot.png");

        var withWorkDir = (string)method!.Invoke(null, ["shots/out.png", new ScenarioRunOptions { WorkingDirectory = workDir }])!;
        var withoutWorkDir = (string)method.Invoke(null, ["shots/out.png", null])!;
        var rootedResult = (string)method.Invoke(null, [rooted, new ScenarioRunOptions { WorkingDirectory = workDir }])!;

        Assert.Equal(Path.GetFullPath(Path.Combine(workDir, "shots/out.png")), withWorkDir);
        Assert.Equal(Path.GetFullPath("shots/out.png"), withoutWorkDir);
        Assert.Equal(rooted, rootedResult);
    }

    /// <summary>
    /// Runner pre-validates programmatic DragOperation, DragHumanOperation, and ClickHumanOperation invalid options before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocument instances with invalid drag button, modifiers, origin, ratio bounds, and clickHuman button
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync for each invalid document
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed before launching the app
    /// </remarks>
    [Theory]
    [InlineData("drag-button")]
    [InlineData("drag-modifier")]
    [InlineData("drag-ratio")]
    [InlineData("dragHuman-partial-topLeft")]
    [InlineData("clickHuman-button")]
    public async Task RunAsync_ProgrammaticInvalidDragOrClickHumanOptions_ThrowsBeforeLaunch(string kind)
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var target = Selector.ByAutomationId("Canvas");
        ScenarioOperation invalid = kind switch
        {
            "drag-button" => new DragOperation(target, Button: "xbutton1"),
            "drag-modifier" => new DragOperation(target, Modifiers: ["Ctrl", "Control"]),
            "drag-ratio" => new DragOperation(target, Origin: DragPointOrigins.Ratio, FromOffsetX: 1.5, FromOffsetY: 0.5),
            "dragHuman-partial-topLeft" => new DragHumanOperation(
                target,
                To: null,
                DurationMs: 50,
                Origin: DragPointOrigins.TopLeft,
                FromOffsetX: 10
            ),
            "clickHuman-button" => new ClickHumanOperation(target, DurationMs: 50, Button: "xbutton1"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, null, null), invalid],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioRunner executes parsed same-element drag, extended dragHuman, and middle-button clickHuman steps and forwards exact wire fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Parsed Scenario JSON containing launch, same-element ratio middle drag with modifiers, element-to-element topLeft right dragHuman with modifiers, and middle clickHuman
    /// - Fake named-pipe agent serving Canvas and Target elements and recording wire requests
    ///
    /// Steps:
    /// - Run ScenarioRunner.RunWithResultAsync with a fake launcher connected to the fake agent
    ///
    /// Expected:
    /// - Result passes with all 4 leaf steps passed
    /// - Agent receives expected drag, dragHuman, and clickHuman wire payloads including omitted toAutomationId for same-element drag
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_ExtendedDragAndMiddleClickHuman_ForwardsWirePayloads()
    {
        const string json = """
            {
              "v": 1,
              "name": "extended-drag-scenario",
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                {
                  "action": "drag",
                  "automationId": "Canvas",
                  "button": "middle",
                  "modifiers": ["Ctrl", "Shift"],
                  "origin": "ratio",
                  "fromOffsetX": 0.1,
                  "fromOffsetY": 0.5,
                  "toOffsetX": 0.9,
                  "toOffsetY": 0.5
                },
                {
                  "action": "dragHuman",
                  "automationId": "Canvas",
                  "toAutomationId": "Target",
                  "durationMs": 80,
                  "button": "right",
                  "modifiers": ["Alt"],
                  "origin": "topLeft",
                  "fromOffsetX": 12,
                  "fromOffsetY": 16,
                  "toOffsetX": 40,
                  "toOffsetY": 24
                },
                {
                  "action": "clickHuman",
                  "automationId": "Canvas",
                  "durationMs": 30,
                  "button": "middle"
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var pipeName = "graft-runner-extdrag-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement? Params)>();
        var server = RunExtendedDragFakeAgentAsync(pipeName, recorded);

        var result = await ScenarioRunner.RunWithResultAsync(scenario, options: null, (_, ct) => CreateFakeSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        result.ThrowIfFailed();
        Assert.Equal(4, result.PassedSteps);

        var dragWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.Drag).Params!.Value;
        Assert.Equal("Canvas", dragWire.GetProperty("automationId").GetString());
        Assert.False(dragWire.TryGetProperty("toAutomationId", out _));
        Assert.Equal(MouseButtons.Middle, dragWire.GetProperty("button").GetString());
        Assert.Equal(["Control", "Shift"], dragWire.GetProperty("modifiers").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(DragPointOrigins.Ratio, dragWire.GetProperty("origin").GetString());

        var dragHumanWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.DragHuman).Params!.Value;
        Assert.Equal("Target", dragHumanWire.GetProperty("toAutomationId").GetString());
        Assert.Equal(MouseButtons.Right, dragHumanWire.GetProperty("button").GetString());
        Assert.Equal(["Alt"], dragHumanWire.GetProperty("modifiers").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(DragPointOrigins.TopLeft, dragHumanWire.GetProperty("origin").GetString());

        var clickWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.ClickHuman).Params!.Value;
        Assert.Equal(MouseButtons.Middle, clickWire.GetProperty("button").GetString());
    }

    private static async Task<GraftSession> CreateFakeSessionAsync(string pipeName, CancellationToken cancellationToken)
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
            ) ?? throw new InvalidOperationException("Failed to start placeholder process.");
        return new GraftSession(process, connection, timeline: null, gracefulShutdown: false, shutdownTimeout: TimeSpan.Zero);
    }

    private static async Task RunExtendedDragFakeAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> recorded)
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

            var tree = new GetTreeResult
            {
                Root = new TreeNode
                {
                    ControlType = "Window",
                    Name = "Main",
                    AutomationId = "Main",
                    Enabled = true,
                    Visible = true,
                    Bounds = new ElementBounds(),
                    Children =
                    [
                        new TreeNode
                        {
                            ControlType = "Border",
                            Name = "Canvas",
                            AutomationId = "Canvas",
                            Enabled = true,
                            Visible = true,
                            Bounds = new ElementBounds(),
                            Children = [],
                        },
                        new TreeNode
                        {
                            ControlType = "Border",
                            Name = "Target",
                            AutomationId = "Target",
                            Enabled = true,
                            Visible = true,
                            Bounds = new ElementBounds(),
                            Children = [],
                        },
                    ],
                },
            };

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                recorded.Add((request.Method, request.Params?.Clone()));
                if (request.Method == ProtocolMethods.GetTree)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(tree, JsonMessageCodec.Options),
                        }
                    );
                }
                else
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                        }
                    );
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
