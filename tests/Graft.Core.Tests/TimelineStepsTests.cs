using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for structured test steps in <see cref="OperationTimeline"/>, <see cref="FailureReport"/>, and Scenario JSON.
/// </summary>
public sealed class TimelineStepsTests
{
    /// <summary>
    /// Nested steps group frames in timeline.json and render collapsible details groups in index.html.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - OperationTimeline backed by a StepTracker and stub PNG bytes
    ///
    /// Steps:
    /// - Open outer step "Checkout" and capture a frame
    /// - Open inner step "Confirm address", capture a frame, mark active failed, and dispose both handles
    /// - FinalizeArtifacts
    ///
    /// Expected:
    /// - timeline.json includes steps with parentId, frame ranges, durationMs, and failed status
    /// - index.html contains details.step-group markup and both step labels
    /// </remarks>
    [Fact]
    public async Task OperationTimeline_NestedSteps_WritesManifestAndCollapsibleHtml()
    {
        var dir = Path.Combine(Path.GetTempPath(), "graft-steps-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tracker = new StepTracker();
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3 };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always },
                _ => Task.FromResult(png),
                tracker
            );

            using (tracker.Begin("Checkout"))
            {
                await timeline.CaptureAfterAsync("invoke", "CartButton");
                using (tracker.Begin("Confirm address"))
                {
                    await timeline.CaptureAfterAsync("invoke", "ConfirmButton");
                    tracker.MarkActiveFailed();
                }
            }

            var indexPath = timeline.FinalizeArtifacts();
            Assert.NotNull(indexPath);

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "timeline.json")));
            var steps = manifest.RootElement.GetProperty("steps");
            Assert.Equal(2, steps.GetArrayLength());

            var outer = steps[0];
            var inner = steps[1];
            Assert.Equal("Checkout", outer.GetProperty("name").GetString());
            Assert.Equal("failed", outer.GetProperty("status").GetString());
            Assert.Equal(1, outer.GetProperty("startFrameIndex").GetInt32());
            Assert.Equal(2, outer.GetProperty("endFrameIndex").GetInt32());

            Assert.Equal("Confirm address", inner.GetProperty("name").GetString());
            Assert.Equal(outer.GetProperty("id").GetInt32(), inner.GetProperty("parentId").GetInt32());
            Assert.Equal("failed", inner.GetProperty("status").GetString());
            Assert.Equal(2, inner.GetProperty("startFrameIndex").GetInt32());
            Assert.Equal(2, inner.GetProperty("endFrameIndex").GetInt32());

            var frames = manifest.RootElement.GetProperty("frames");
            Assert.Equal(2, frames.GetArrayLength());
            Assert.Equal<string>(
                ["Checkout", "Confirm address"],
                frames[1].GetProperty("stepPath").EnumerateArray().Select(e => e.GetString()!).ToArray()
            );

            var html = await File.ReadAllTextAsync(indexPath);
            Assert.Contains("details.step-group", html, StringComparison.Ordinal);
            Assert.Contains("Checkout", html, StringComparison.Ordinal);
            Assert.Contains("Confirm address", html, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// FailureReport JSON round-trips stepPath breadcrumbs and StepAsync attaches them on failure.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent returning action.failed for listWindows
    ///
    /// Steps:
    /// - Nest session.StepAsync("Checkout", () => session.StepAsync("Confirm address", () => session.ListWindowsAsync()))
    /// - Serialize and deserialize the resulting FailureReport
    ///
    /// Expected:
    /// - FailureReport.StepPath equals ["Checkout", "Confirm address"] before and after JSON round-trip
    /// </remarks>
    [Fact]
    public async Task GraftSession_StepAsync_PropagatesStepPathToFailureReport()
    {
        var pipeName = "graft-step-fail-" + Guid.NewGuid().ToString("N");
        var server = RunFailingAgentAsync(pipeName);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        )!;
        await using var session = new GraftSession(process, connection);
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                session.StepAsync("Checkout", () => session.StepAsync("Confirm address", () => session.ListWindowsAsync()))
            );
            Assert.NotNull(ex.Report?.StepPath);
            Assert.Equal(["Checkout", "Confirm address"], ex.Report.StepPath);

            var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(ex.Report));
            Assert.Equal(["Checkout", "Confirm address"], decoded.StepPath);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ScenarioJson compiles nested group blocks and rejects empty step lists or blank names.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid scenario JSON with nested group blocks
    /// - Invalid scenario JSON with empty group.steps and blank group.name
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Valid payload produces nested GroupOperation instances
    /// - Invalid payloads throw GraftException (action.failed)
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesNestedGroups_AndRejectsInvalid()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "group",
                  "name": "Sign in",
                  "steps": [
                    { "action": "listWindows" },
                    {
                      "action": "group",
                      "name": "Verify",
                      "steps": [
                        { "action": "expectNoBindingErrors" }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(validJson);
        var outer = Assert.IsType<GroupOperation>(Assert.Single(doc.Operations));
        Assert.Equal("Sign in", outer.Name);
        Assert.Equal(2, outer.Steps.Count);
        var inner = Assert.IsType<GroupOperation>(outer.Steps[1]);
        Assert.Equal("Verify", inner.Name);
        Assert.IsType<ExpectNoBindingErrorsOperation>(Assert.Single(inner.Steps));

        var emptyStepsEx = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "group", "name": "Empty", "steps": [] } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, emptyStepsEx.Code);

        var blankNameEx = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "group", "name": "  ", "steps": [ { "action": "listWindows" } ] } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, blankNameEx.Code);
    }

    /// <summary>
    /// BeginStep returns StepScope so callers record failed status on non-GraftException and passed status on normal disposal.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session configured with TimelineOptions (Always retention) backed by a fake agent handling listWindows and screenshot
    ///
    /// Steps:
    /// - Open a StepScope with session.BeginStep("Pass"), call ListWindowsAsync, dispose, then call MarkFailed and Dispose again
    /// - Open a StepScope with session.BeginStep("Fail"), call ListWindowsAsync, throw InvalidOperationException, catch it, call MarkFailed, and dispose
    /// - Dispose the session to finalize timeline.json and index.html
    ///
    /// Expected:
    /// - BeginStep returns StepScope
    /// - "Pass" records status "passed" with frame 1 (post-dispose MarkFailed and double Dispose do not change it)
    /// - "Fail" records status "failed" with frame 2 in both timeline.json and index.html
    /// </remarks>
    [Fact]
    public async Task GraftSession_BeginStep_MarkFailedRecordsFailedOnNonGraftException()
    {
        var dir = Path.Combine(Path.GetTempPath(), "graft-begin-step-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-begin-step-" + Guid.NewGuid().ToString("N");
        var server = RunOkAgentAsync(pipeName);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        )!;
        await using var session = new GraftSession(
            process,
            connection,
            new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always }
        );
        try
        {
            StepScope passedScope = session.BeginStep("Pass");
            using (passedScope)
            {
                _ = await session.ListWindowsAsync();
            }

            passedScope.MarkFailed();
            passedScope.Dispose();

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                using var failedScope = session.BeginStep("Fail");
                try
                {
                    _ = await session.ListWindowsAsync();
                    throw new InvalidOperationException("Simulated non-Graft failure.");
                }
                catch
                {
                    failedScope.MarkFailed();
                    throw;
                }
            });
            Assert.Equal("Simulated non-Graft failure.", thrown.Message);

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            var indexPath = session.TimelineIndexPath;
            Assert.NotNull(indexPath);

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "timeline.json")));
            var steps = manifest.RootElement.GetProperty("steps");
            Assert.Equal(2, steps.GetArrayLength());

            Assert.Equal("Pass", steps[0].GetProperty("name").GetString());
            Assert.Equal("passed", steps[0].GetProperty("status").GetString());
            Assert.Equal(1, steps[0].GetProperty("startFrameIndex").GetInt32());
            Assert.Equal(1, steps[0].GetProperty("endFrameIndex").GetInt32());

            Assert.Equal("Fail", steps[1].GetProperty("name").GetString());
            Assert.Equal("failed", steps[1].GetProperty("status").GetString());
            Assert.Equal(2, steps[1].GetProperty("startFrameIndex").GetInt32());
            Assert.Equal(2, steps[1].GetProperty("endFrameIndex").GetInt32());

            var html = await File.ReadAllTextAsync(indexPath);
            Assert.Contains("\"name\": \"Pass\"", html, StringComparison.Ordinal);
            Assert.Contains("\"status\": \"passed\"", html, StringComparison.Ordinal);
            Assert.Contains("\"name\": \"Fail\"", html, StringComparison.Ordinal);
            Assert.Contains("\"status\": \"failed\"", html, StringComparison.Ordinal);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static async Task RunOkAgentAsync(string pipeName)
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
                if (request.Method == ProtocolMethods.ListWindows)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(
                                new ListWindowsResult
                                {
                                    Windows =
                                    [
                                        new WindowInfo
                                        {
                                            WindowId = 1,
                                            Title = "Sample",
                                            AutomationId = "Main",
                                        },
                                    ],
                                },
                                JsonMessageCodec.Options
                            ),
                        }
                    );
                    continue;
                }

                if (request.Method == ProtocolMethods.Screenshot)
                {
                    var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3 };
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
                    continue;
                }

                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = false,
                        Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Unexpected method '{request.Method}'." },
                    }
                );
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static async Task RunFailingAgentAsync(string pipeName)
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
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = false,
                        Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "Simulated failure." },
                    }
                );
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
