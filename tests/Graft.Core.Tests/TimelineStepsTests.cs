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
    /// ScenarioJson parses optional descriptions on the root, groups, and leaf operations, preserving ScenarioDocument.CurrentVersion.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid scenario JSON specifying description on root, outer group, inner group, and leaf steps
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on the payload
    ///
    /// Expected:
    /// - ScenarioDocument.CurrentVersion remains 1
    /// - Descriptions are populated on ScenarioDocument, GroupOperation, and leaf ScenarioOperation records
    /// - Operations without description remain null
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesDescriptionsOnRootGroupsAndLeaves()
    {
        Assert.Equal(1, ScenarioDocument.CurrentVersion);

        const string json = """
            {
              "v": 1,
              "name": "Order flow",
              "description": "Verifies checkout end to end.",
              "steps": [
                {
                  "action": "group",
                  "name": "Sign in",
                  "description": "Opens the session for checkout.",
                  "steps": [
                    { "action": "listWindows", "description": "Ensures the main window is open." },
                    {
                      "action": "group",
                      "name": "Verify",
                      "description": "Checks diagnostics.",
                      "steps": [
                        { "action": "expectNoBindingErrors" },
                        { "action": "invoke", "automationId": "SubmitButton", "description": "Submits the order." }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);
        Assert.Equal("Verifies checkout end to end.", doc.Description);

        var outer = Assert.IsType<GroupOperation>(Assert.Single(doc.Operations));
        Assert.Equal("Opens the session for checkout.", outer.Description);

        var listWindows = Assert.IsType<ListWindowsOperation>(outer.Steps[0]);
        Assert.Equal("Ensures the main window is open.", listWindows.Description);

        var inner = Assert.IsType<GroupOperation>(outer.Steps[1]);
        Assert.Equal("Checks diagnostics.", inner.Description);

        var noBindingErrors = Assert.IsType<ExpectNoBindingErrorsOperation>(inner.Steps[0]);
        Assert.Null(noBindingErrors.Description);

        var invoke = Assert.IsType<InvokeOperation>(inner.Steps[1]);
        Assert.Equal("SubmitButton", invoke.Target.AutomationId);
        Assert.Equal("Submits the order.", invoke.Description);
    }

    /// <summary>
    /// ScenarioJson rejects null, non-string, empty, and whitespace-only description values on root, group, and leaf objects.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON payloads with invalid description values on root, group, and leaf steps
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Every payload throws GraftException with code action.failed mentioning description
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "description": null, "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "description": "", "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "description": "   \t ", "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "description": 123, "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "description": true, "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "description": {}, "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "group", "name": "G", "description": null, "steps": [ { "action": "listWindows" } ] } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "group", "name": "G", "description": "  ", "steps": [ { "action": "listWindows" } ] } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "group", "name": "G", "description": 42, "steps": [ { "action": "listWindows" } ] } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "listWindows", "description": null } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "listWindows", "description": "" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "listWindows", "description": "\r\n  " } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "listWindows", "description": false } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "listWindows", "description": [] } ] }""")]
    public void ScenarioJson_InvalidDescription_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("description", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// OperationTimeline writes step descriptions to timeline.json, omits null descriptions, and renders descriptions safely with textContent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - OperationTimeline backed by a StepTracker and stub PNG bytes
    ///
    /// Steps:
    /// - Begin an outer step with an XSS-like description payload containing HTML and script tags
    /// - Begin an inner step without a description
    /// - Capture frames and call FinalizeArtifacts
    ///
    /// Expected:
    /// - timeline.json includes description on the outer step and omits the description property on the inner step
    /// - index.html uses textContent (not innerHTML) and never emits unescaped script/img tags from the description
    /// </remarks>
    [Fact]
    public async Task OperationTimeline_StepDescriptions_OmitsNullAndRendersSafeHtml()
    {
        const string payload = "</script><script>alert(1)</script><img src=x onerror=alert(2)>";
        var dir = Path.Combine(Path.GetTempPath(), "graft-steps-desc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tracker = new StepTracker();
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3 };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always },
                _ => Task.FromResult(png),
                tracker
            );

            using (tracker.Begin("Outer", payload))
            {
                await timeline.CaptureAfterAsync("invoke", "OuterButton");
                using (tracker.Begin("Inner"))
                {
                    await timeline.CaptureAfterAsync("invoke", "InnerButton");
                }
            }

            var indexPath = timeline.FinalizeArtifacts();
            Assert.NotNull(indexPath);

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "timeline.json")));
            var steps = manifest.RootElement.GetProperty("steps");
            Assert.Equal(2, steps.GetArrayLength());

            Assert.Equal(payload, steps[0].GetProperty("description").GetString());
            Assert.False(steps[1].TryGetProperty("description", out _));

            var html = await File.ReadAllTextAsync(indexPath);
            Assert.Contains("desc.textContent = s.description;", html, StringComparison.Ordinal);
            Assert.DoesNotContain("innerHTML", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(payload, html, StringComparison.Ordinal);
            Assert.DoesNotContain("</script><script>", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<img src=x", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(@"\u003C/script\u003E", html, StringComparison.Ordinal);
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
    /// GraftSession.BeginStep and StepAsync validate non-null descriptions and record descriptions in timeline.json.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session configured with TimelineOptions (Always retention) backed by an OK fake agent
    ///
    /// Steps:
    /// - Call BeginStep and StepAsync with empty and whitespace descriptions, and StepAsync with null action
    /// - Run one BeginStep with a description, one StepAsync with a description, and one BeginStep without a description
    /// - Dispose the session to finalize timeline.json
    ///
    /// Expected:
    /// - Empty and whitespace descriptions throw ArgumentException; null action throws ArgumentNullException
    /// - timeline.json records descriptions for the described steps and omits description for the undescribed step
    /// </remarks>
    [Fact]
    public async Task GraftSession_BeginStepAndStepAsync_ValidatesAndRecordsDescriptions()
    {
        var dir = Path.Combine(Path.GetTempPath(), "graft-step-overloads-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-step-overloads-" + Guid.NewGuid().ToString("N");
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
            Assert.Throws<ArgumentException>(() => session.BeginStep("Bad", string.Empty));
            Assert.Throws<ArgumentException>(() => session.BeginStep("Bad", "   "));
            await Assert.ThrowsAsync<ArgumentException>(() => session.StepAsync("Bad", string.Empty, () => Task.CompletedTask));
            await Assert.ThrowsAsync<ArgumentException>(() => session.StepAsync("Bad", " \t ", () => Task.CompletedTask));
            await Assert.ThrowsAsync<ArgumentNullException>(() => session.StepAsync("Bad", "Valid", null!));

            using (session.BeginStep("First", "Opened via BeginStep"))
            {
                _ = await session.ListWindowsAsync();
            }

            await session.StepAsync("Second", "Opened via StepAsync", () => session.ListWindowsAsync());

            using (session.BeginStep("Third"))
            {
                _ = await session.ListWindowsAsync();
            }

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "timeline.json")));
            var steps = manifest.RootElement.GetProperty("steps");
            Assert.Equal(3, steps.GetArrayLength());
            Assert.Equal("Opened via BeginStep", steps[0].GetProperty("description").GetString());
            Assert.Equal("Opened via StepAsync", steps[1].GetProperty("description").GetString());
            Assert.False(steps[2].TryGetProperty("description", out _));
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

    /// <summary>
    /// FailureReport.StepDescription uses only the innermost active step's description and omits null values in JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent returning action.failed for listWindows
    ///
    /// Steps:
    /// - Fail inside nested steps where both outer and inner have descriptions
    /// - Fail inside nested steps where only the outer step has a description
    /// - Serialize and inspect JSON for both reports
    ///
    /// Expected:
    /// - When the innermost step has a description, StepDescription equals it, StepPath remains name-only, and JSON round-trips both
    /// - When the innermost step has no description, StepDescription is null and omitted from JSON even though the outer step has one
    /// </remarks>
    [Fact]
    public async Task GraftSession_StepAsync_PropagatesInnermostStepDescriptionOnly()
    {
        var pipeName = "graft-step-desc-fail-" + Guid.NewGuid().ToString("N");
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
            var bothDescribed = await Assert.ThrowsAsync<GraftException>(() =>
                session.StepAsync(
                    "Checkout",
                    "Outer description",
                    () => session.StepAsync("Confirm", "Inner description", () => session.ListWindowsAsync())
                )
            );
            Assert.Equal(["Checkout", "Confirm"], bothDescribed.Report!.StepPath);
            Assert.Equal("Inner description", bothDescribed.Report.StepDescription);

            var bothJson = FailureReportJson.Serialize(bothDescribed.Report);
            using (var bothDoc = JsonDocument.Parse(bothJson))
            {
                Assert.Equal("Inner description", bothDoc.RootElement.GetProperty("stepDescription").GetString());
            }

            var bothDecoded = FailureReportJson.Deserialize(bothJson);
            Assert.Equal(["Checkout", "Confirm"], bothDecoded.StepPath);
            Assert.Equal("Inner description", bothDecoded.StepDescription);

            var innerUndescribed = await Assert.ThrowsAsync<GraftException>(() =>
                session.StepAsync("Checkout", "Outer description", () => session.StepAsync("Confirm", () => session.ListWindowsAsync()))
            );
            Assert.Equal(["Checkout", "Confirm"], innerUndescribed.Report!.StepPath);
            Assert.Null(innerUndescribed.Report.StepDescription);

            var innerUndescribedJson = FailureReportJson.Serialize(innerUndescribed.Report);
            using var innerDoc = JsonDocument.Parse(innerUndescribedJson);
            Assert.False(innerDoc.RootElement.TryGetProperty("stepDescription", out _));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ScenarioRunner forwards GroupOperation.Description into session.StepAsync for both timeline output and FailureReport.StepDescription.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Two ScenarioDocuments with a launch step followed by a group carrying a description
    /// - Fake launchers returning sessions backed by an OK agent (with TimelineOptions Always) and a failing agent
    ///
    /// Steps:
    /// - Run the passing scenario via ScenarioRunner.RunAsync and inspect timeline.json
    /// - Run the failing scenario via ScenarioRunner.RunAsync and inspect GraftException.Report
    ///
    /// Expected:
    /// - timeline.json records the group's description
    /// - FailureReport.StepPath contains the group name only and StepDescription matches group.Description
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_GroupWithDescription_FlowsToTimelineAndFailureReport()
    {
        var dir = Path.Combine(Path.GetTempPath(), "graft-runner-desc-" + Guid.NewGuid().ToString("N"));
        var okPipe = "graft-runner-ok-" + Guid.NewGuid().ToString("N");
        var failPipe = "graft-runner-fail-" + Guid.NewGuid().ToString("N");
        var okServer = RunOkAgentAsync(okPipe);
        var failServer = RunFailingAgentAsync(failPipe);

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Description = "Top-level scenario",
            Operations =
            [
                new LaunchOperation("App.exe"),
                new GroupOperation("Verify window", [new ListWindowsOperation()]) { Description = "Checks main window presence." },
            ],
        };

        try
        {
            await ScenarioRunner.RunAsync(
                scenario,
                options: null,
                async (_, ct) =>
                {
                    var connection = await Application.ConnectAsync(okPipe, "secret", TimeSpan.FromSeconds(5), ct);
                    var process = Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )!;
                    return new GraftSession(process, connection, new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always });
                }
            );
            await okServer.WaitAsync(TimeSpan.FromSeconds(5));

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "timeline.json")));
            var step = Assert.Single(manifest.RootElement.GetProperty("steps").EnumerateArray());
            Assert.Equal("Verify window", step.GetProperty("name").GetString());
            Assert.Equal("Checks main window presence.", step.GetProperty("description").GetString());

            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(
                    scenario,
                    options: null,
                    async (_, ct) =>
                    {
                        var connection = await Application.ConnectAsync(failPipe, "secret", TimeSpan.FromSeconds(5), ct);
                        var process = Process.Start(
                            new ProcessStartInfo
                            {
                                FileName = "cmd.exe",
                                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                                CreateNoWindow = true,
                                UseShellExecute = false,
                            }
                        )!;
                        return new GraftSession(process, connection);
                    }
                )
            );
            await failServer.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(["Verify window"], ex.Report?.StepPath);
            Assert.Equal("Checks main window presence.", ex.Report?.StepDescription);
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
