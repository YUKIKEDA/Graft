using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="ScenarioRunResult"/>, <see cref="ScenarioRunResultJson"/>,
/// <see cref="ScenarioRunner.RunWithResultAsync"/>, and <see cref="ScenarioRunOptions.ResultOutputPath"/>.
/// </summary>
public sealed class ScenarioRunResultTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "graft-scenario-result-" + Guid.NewGuid().ToString("N"));

    public ScenarioRunResultTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// RunWithResultAsync emits nested group entries while counting only leaf operations in summary totals.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScenarioDocument with root description, outer and inner GroupOperations with descriptions, and described leaf operations
    /// - Fake agent returning OK for listWindows and expectNoBindingErrors
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunWithResultAsync with a fake launcher
    /// - Call ThrowIfFailed() on the returned result
    ///
    /// Expected:
    /// - Version is 1, Status is "passed", Error is null, and ThrowIfFailed() does not throw
    /// - TotalSteps and PassedSteps equal 3 (launch + listWindows + expectNoBindingErrors); FailedSteps is 0
    /// - Groups emit action="group", name, description, enclosing groupPath, and nested steps[]
    /// - Leaves carry enclosing groupPath ordered outermost to innermost and null steps
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_PassingNestedGroupsWithDescriptions_CountsLeavesAndEmitsGroupNodes()
    {
        var pipeName = "graft-res-pass-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: false);

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Name = "nested-pass",
            Description = "Checks nested group reporting.",
            Operations =
            [
                new LaunchOperation("Fake.exe") { Description = "Starts the app." },
                new GroupOperation(
                    "Outer",
                    [
                        new ListWindowsOperation { Description = "Lists open windows." },
                        new GroupOperation("Inner", [new ExpectNoBindingErrorsOperation { Description = "Confirms clean bindings." }])
                        {
                            Description = "Verifies diagnostics.",
                        },
                    ]
                )
                {
                    Description = "Runs post-launch checks.",
                },
            ],
        };

        var result = await ScenarioRunner.RunWithResultAsync(scenario, options: null, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        result.ThrowIfFailed();
        Assert.Equal(ScenarioRunResult.CurrentVersion, result.Version);
        Assert.Equal("nested-pass", result.Name);
        Assert.Equal("Checks nested group reporting.", result.Description);
        Assert.Equal(ScenarioRunStatuses.Passed, result.Status);
        Assert.True(result.FinishedAt >= result.StartedAt);
        Assert.True(result.DurationMs >= 0);
        Assert.Equal(3, result.TotalSteps);
        Assert.Equal(3, result.PassedSteps);
        Assert.Equal(0, result.FailedSteps);
        Assert.Null(result.Error);

        Assert.Equal(2, result.Steps.Count);
        Assert.Equal(ScenarioActions.Launch, result.Steps[0].Action);
        Assert.Equal("Starts the app.", result.Steps[0].Description);
        Assert.Null(result.Steps[0].GroupPath);
        Assert.Null(result.Steps[0].Steps);

        var outer = result.Steps[1];
        Assert.Equal(ScenarioActions.Group, outer.Action);
        Assert.Equal("Outer", outer.Name);
        Assert.Equal("Runs post-launch checks.", outer.Description);
        Assert.Null(outer.GroupPath);
        Assert.Equal(ScenarioRunStatuses.Passed, outer.Status);
        Assert.NotNull(outer.Steps);
        Assert.Equal(2, outer.Steps!.Count);

        Assert.Equal(ScenarioActions.ListWindows, outer.Steps[0].Action);
        Assert.Equal(["Outer"], outer.Steps[0].GroupPath);
        Assert.Equal("Lists open windows.", outer.Steps[0].Description);
        Assert.Null(outer.Steps[0].Steps);

        var inner = outer.Steps[1];
        Assert.Equal(ScenarioActions.Group, inner.Action);
        Assert.Equal("Inner", inner.Name);
        Assert.Equal("Verifies diagnostics.", inner.Description);
        Assert.Equal(["Outer"], inner.GroupPath);
        Assert.Equal(ScenarioRunStatuses.Passed, inner.Status);

        var leaf = Assert.Single(inner.Steps!);
        Assert.Equal(ScenarioActions.ExpectNoBindingErrors, leaf.Action);
        Assert.Equal(["Outer", "Inner"], leaf.GroupPath);
        Assert.Equal("Confirms clean bindings.", leaf.Description);
        Assert.Null(leaf.Steps);
    }

    /// <summary>
    /// RunWithResultAsync captures GraftException failures with step context and ThrowIfFailed rethrows with the original stack trace.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario with launch followed by nested Outer/Inner groups failing on listWindows
    /// - Fake agent returning action.failed for listWindows
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunWithResultAsync
    /// - Inspect result counts, nested step status/error, and invoke ThrowIfFailed()
    ///
    /// Expected:
    /// - Status is "failed", TotalSteps=2, PassedSteps=1, FailedSteps=1
    /// - Only the failing leaf and top-level result carry Error (enclosing groups have Status="failed" and Error=null)
    /// - ThrowIfFailed() throws GraftException with matching Code, Message, Report.StepPath/StepDescription, and preserved stack trace
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_FailingLeafInsideGroup_RecordsErrorAndPreservesStackTrace()
    {
        var pipeName = "graft-res-fail-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: true, failMessage: "window lookup failed");

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Name = "nested-fail",
            Operations =
            [
                new LaunchOperation("Fake.exe"),
                new GroupOperation(
                    "Outer",
                    [
                        new GroupOperation("Inner", [new ListWindowsOperation { Description = "Enumerates windows." }])
                        {
                            Description = "Inner description",
                        },
                    ]
                )
                {
                    Description = "Outer description",
                },
            ],
        };

        var result = await ScenarioRunner.RunWithResultAsync(scenario, options: null, (_, ct) => CreateSessionAsync(pipeName, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScenarioRunStatuses.Failed, result.Status);
        Assert.Equal(2, result.TotalSteps);
        Assert.Equal(1, result.PassedSteps);
        Assert.Equal(1, result.FailedSteps);
        Assert.NotNull(result.Error);
        Assert.Equal(GraftErrorCodes.ActionFailed, result.Error!.Code);
        Assert.Contains("window lookup failed", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(["Outer", "Inner"], result.Error.Report?.StepPath);
        Assert.Equal("Inner description", result.Error.Report?.StepDescription);

        var outer = result.Steps[1];
        Assert.Equal(ScenarioRunStatuses.Failed, outer.Status);
        Assert.Null(outer.Error);

        var inner = Assert.Single(outer.Steps!);
        Assert.Equal(ScenarioRunStatuses.Failed, inner.Status);
        Assert.Null(inner.Error);

        var leaf = Assert.Single(inner.Steps!);
        Assert.Equal(ScenarioRunStatuses.Failed, leaf.Status);
        Assert.NotNull(leaf.Error);
        Assert.Equal("Enumerates windows.", leaf.Description);
        Assert.Equal(["Outer", "Inner"], leaf.GroupPath);

        var rethrown = Assert.Throws<GraftException>(result.ThrowIfFailed);
        Assert.Equal(result.Error.Code, rethrown.Code);
        Assert.Equal(result.Error.Message, rethrown.Message);
        Assert.Equal(["Outer", "Inner"], rethrown.Report?.StepPath);
        Assert.Equal("Inner description", rethrown.Report?.StepDescription);
        Assert.Contains(nameof(GraftSession.ListWindowsAsync), rethrown.StackTrace, StringComparison.Ordinal);
    }

    /// <summary>
    /// RunWithResultAsync captures validation GraftExceptions and exports UTF-8 JSON without BOM, creating missing parent directories.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario with no launch step and ResultOutputPath inside a non-existent nested directory
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunWithResultAsync
    /// - Read the exported file bytes and deserialize with ScenarioRunResultJson.Deserialize
    ///
    /// Expected:
    /// - Returns Status="failed", TotalSteps=0, empty Steps, and action.failed Error
    /// - Exported file exists without a UTF-8 BOM and round-trips the failed result
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_ValidationFailure_CapturesIntoResultAndWritesOutput()
    {
        var outputPath = Path.Combine(_tempDir, "nested", "dir", "result.json");
        var scenario = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new ListWindowsOperation()] };

        var result = await ScenarioRunner.RunWithResultAsync(scenario, new ScenarioRunOptions { ResultOutputPath = outputPath });

        Assert.Equal(ScenarioRunStatuses.Failed, result.Status);
        Assert.Equal(0, result.TotalSteps);
        Assert.Equal(0, result.PassedSteps);
        Assert.Equal(0, result.FailedSteps);
        Assert.Empty(result.Steps);
        Assert.Equal(GraftErrorCodes.ActionFailed, result.Error?.Code);

        Assert.True(File.Exists(outputPath));
        var bytes = await File.ReadAllBytesAsync(outputPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var decoded = ScenarioRunResultJson.Deserialize(Encoding.UTF8.GetString(bytes));
        Assert.Equal(ScenarioRunResult.CurrentVersion, decoded.Version);
        Assert.Equal(ScenarioRunStatuses.Failed, decoded.Status);
        Assert.Equal(GraftErrorCodes.ActionFailed, decoded.Error?.Code);
    }

    /// <summary>
    /// RunWithResultAsync never swallows ArgumentNullException or OperationCanceledException, and still writes best-effort output on cancellation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null scenario document
    /// - Valid scenario with a pre-canceled CancellationToken and both writable and unwritable ResultOutputPath values
    ///
    /// Steps:
    /// - Call RunWithResultAsync with null scenario
    /// - Call RunWithResultAsync with a canceled token and writable ResultOutputPath
    /// - Call RunWithResultAsync with a canceled token and an existing directory as ResultOutputPath
    ///
    /// Expected:
    /// - Null scenario throws ArgumentNullException
    /// - Canceled runs throw OperationCanceledException
    /// - Writable ResultOutputPath receives a failed result JSON; unwritable ResultOutputPath does not mask OperationCanceledException
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_ArgumentNullAndCancellation_Propagate()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ScenarioRunner.RunWithResultAsync(null!));

        var scenario = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("Fake.exe")] };

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var writablePath = Path.Combine(_tempDir, "canceled.json");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ScenarioRunner.RunWithResultAsync(scenario, new ScenarioRunOptions { ResultOutputPath = writablePath }, cts.Token)
        );
        Assert.True(File.Exists(writablePath));
        var canceledResult = ScenarioRunResultJson.Deserialize(await File.ReadAllTextAsync(writablePath));
        Assert.Equal(ScenarioRunStatuses.Failed, canceledResult.Status);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ScenarioRunner.RunWithResultAsync(scenario, new ScenarioRunOptions { ResultOutputPath = _tempDir }, cts.Token)
        );
    }

    /// <summary>
    /// Screenshot and expectScreenshot steps record written artifact paths on both pass and mismatch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 4x4 PNG returned by a fake agent
    /// - Matching and mismatching 4x4 baseline PNG files
    /// - Stub IScenarioAnnotationWriter that records sidecar output
    ///
    /// Steps:
    /// - Run a passing scenario with plain screenshot, annotated screenshot + sidecar, and matching expectScreenshot
    /// - Run a failing scenario with a mismatching expectScreenshot
    ///
    /// Expected:
    /// - Plain screenshot records screenshotPath only
    /// - Annotated screenshot records screenshotPath and sidecarPath
    /// - Matching expectScreenshot records baselinePath with null actualPath/diffPath
    /// - Mismatching expectScreenshot records baselinePath, actualPath, and diffPath for the files written on disk
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_ScreenshotAndExpectScreenshot_RecordsArtifacts()
    {
        var actualPng = CreateSolidPng(4, 4, 10, 20, 30, 255);
        var differentPng = CreateSolidPng(4, 4, 200, 20, 30, 255);
        var plainShotPath = Path.Combine(_tempDir, "plain.png");
        var svgShotPath = Path.Combine(_tempDir, "annotated.svg");
        var sidecarPath = Path.Combine(_tempDir, "annotated.sidecar.json");
        var matchingBaseline = Path.Combine(_tempDir, "match.png");
        var mismatchBaseline = Path.Combine(_tempDir, "mismatch.png");
        var diffDir = Path.Combine(_tempDir, "diffs");

        await File.WriteAllBytesAsync(matchingBaseline, actualPng);
        await File.WriteAllBytesAsync(mismatchBaseline, differentPng);

        var okPipe = "graft-res-artifacts-ok-" + Guid.NewGuid().ToString("N");
        var okServer = RunFakeAgentAsync(okPipe, failListWindows: false, screenshotPng: actualPng);
        var passScenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new LaunchOperation("Fake.exe"),
                new ScreenshotOperation(plainShotPath),
                new ScreenshotOperation(svgShotPath, Format: ScreenshotOutputFormat.Svg, SidecarPath: sidecarPath),
                new ExpectScreenshotOperation(matchingBaseline),
            ],
        };

        var writer = new StubAnnotationWriter();
        var passResult = await ScenarioRunner.RunWithResultAsync(
            passScenario,
            new ScenarioRunOptions { AnnotationWriter = writer },
            (_, ct) => CreateSessionAsync(okPipe, ct)
        );
        await okServer.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScenarioRunStatuses.Passed, passResult.Status);
        Assert.Equal(plainShotPath, passResult.Steps[1].Artifacts?.ScreenshotPath);
        Assert.Null(passResult.Steps[1].Artifacts?.SidecarPath);
        Assert.Equal(svgShotPath, passResult.Steps[2].Artifacts?.ScreenshotPath);
        Assert.Equal(sidecarPath, passResult.Steps[2].Artifacts?.SidecarPath);
        Assert.Equal(Path.GetFullPath(matchingBaseline), passResult.Steps[3].Artifacts?.BaselinePath);
        Assert.Null(passResult.Steps[3].Artifacts?.ActualPath);
        Assert.Null(passResult.Steps[3].Artifacts?.DiffPath);

        var failPipe = "graft-res-artifacts-fail-" + Guid.NewGuid().ToString("N");
        var failServer = RunFakeAgentAsync(failPipe, failListWindows: false, screenshotPng: actualPng);
        var failScenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation("Fake.exe"), new ExpectScreenshotOperation(mismatchBaseline, DiffOutputDir: diffDir)],
        };

        var failResult = await ScenarioRunner.RunWithResultAsync(failScenario, options: null, (_, ct) => CreateSessionAsync(failPipe, ct));
        await failServer.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScenarioRunStatuses.Failed, failResult.Status);
        var expectArtifacts = failResult.Steps[1].Artifacts;
        Assert.NotNull(expectArtifacts);
        Assert.Equal(Path.GetFullPath(mismatchBaseline), expectArtifacts!.BaselinePath);
        Assert.Equal(Path.Combine(diffDir, "mismatch.actual.png"), expectArtifacts.ActualPath);
        Assert.Equal(Path.Combine(diffDir, "mismatch.diff.png"), expectArtifacts.DiffPath);
        Assert.True(File.Exists(expectArtifacts.ActualPath));
        Assert.True(File.Exists(expectArtifacts.DiffPath));
    }

    /// <summary>
    /// ResultOutputPath write failures follow the distinct RunAsync and RunWithResultAsync contracts.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Passing and failing scenarios with an existing directory used as an unwritable ResultOutputPath
    /// - Failing scenario with a valid writable ResultOutputPath for RunAsync
    ///
    /// Steps:
    /// - Call RunAsync (passing) with unwritable ResultOutputPath
    /// - Call RunAsync (failing) with unwritable ResultOutputPath
    /// - Call RunAsync (failing) with writable ResultOutputPath
    /// - Call RunWithResultAsync (passing) with unwritable ResultOutputPath and whitespace ResultOutputPath
    /// - Call RunWithResultAsync (failing) with unwritable ResultOutputPath
    ///
    /// Expected:
    /// - Passing RunAsync throws GraftException action.failed with InnerException
    /// - Failing RunAsync with unwritable path rethrows the primary scenario error without masking it
    /// - Failing RunAsync with writable path writes the failed result JSON and rethrows the primary error
    /// - RunWithResultAsync throws GraftException action.failed with InnerException for broken paths on both pass and fail
    /// </remarks>
    [Fact]
    public async Task ResultOutputPath_WriteFailureRules_MatchDesignContract()
    {
        var passScenario = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("Fake.exe")] };
        var failScenario = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new ListWindowsOperation()] };

        var passPipe1 = "graft-res-wr1-" + Guid.NewGuid().ToString("N");
        var passServer1 = RunFakeAgentAsync(passPipe1, failListWindows: false);
        var runAsyncPassWriteEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(
                passScenario,
                new ScenarioRunOptions { ResultOutputPath = _tempDir },
                (_, ct) => CreateSessionAsync(passPipe1, ct)
            )
        );
        await passServer1.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GraftErrorCodes.ActionFailed, runAsyncPassWriteEx.Code);
        Assert.NotNull(runAsyncPassWriteEx.InnerException);

        var runAsyncFailUnwritableEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(failScenario, new ScenarioRunOptions { ResultOutputPath = _tempDir })
        );
        Assert.Contains("launch step", runAsyncFailUnwritableEx.Message, StringComparison.OrdinalIgnoreCase);

        var failJsonPath = Path.Combine(_tempDir, "runasync-fail.json");
        var runAsyncFailWritableEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(failScenario, new ScenarioRunOptions { ResultOutputPath = failJsonPath })
        );
        Assert.Contains("launch step", runAsyncFailWritableEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ScenarioRunStatuses.Failed, ScenarioRunResultJson.Deserialize(await File.ReadAllTextAsync(failJsonPath)).Status);

        var passPipe2 = "graft-res-wr2-" + Guid.NewGuid().ToString("N");
        var passServer2 = RunFakeAgentAsync(passPipe2, failListWindows: false);
        var runWithResultPassWriteEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunWithResultAsync(
                passScenario,
                new ScenarioRunOptions { ResultOutputPath = _tempDir },
                (_, ct) => CreateSessionAsync(passPipe2, ct)
            )
        );
        await passServer2.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GraftErrorCodes.ActionFailed, runWithResultPassWriteEx.Code);
        Assert.NotNull(runWithResultPassWriteEx.InnerException);

        var passPipe3 = "graft-res-wr3-" + Guid.NewGuid().ToString("N");
        var passServer3 = RunFakeAgentAsync(passPipe3, failListWindows: false);
        var whitespaceEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunWithResultAsync(
                passScenario,
                new ScenarioRunOptions { ResultOutputPath = "   " },
                (_, ct) => CreateSessionAsync(passPipe3, ct)
            )
        );
        await passServer3.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GraftErrorCodes.ActionFailed, whitespaceEx.Code);
        Assert.NotNull(whitespaceEx.InnerException);

        var runWithResultFailWriteEx = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunWithResultAsync(failScenario, new ScenarioRunOptions { ResultOutputPath = _tempDir })
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, runWithResultFailWriteEx.Code);
        Assert.Contains("Failed to write scenario result", runWithResultFailWriteEx.Message, StringComparison.Ordinal);
        Assert.NotNull(runWithResultFailWriteEx.InnerException);
    }

    /// <summary>
    /// ScenarioRunResultJson round-trips v:1 results, omits null fields, rejects invalid versions, and supports ThrowIfFailed after deserialization.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A failed ScenarioRunResult with nested group, artifacts, and FailureReport containing StepPath and StepDescription
    ///
    /// Steps:
    /// - Serialize and inspect JSON properties
    /// - Deserialize and verify round-tripped fields and ThrowIfFailed()
    /// - Attempt to deserialize payloads with v=2, missing v, and empty text
    ///
    /// Expected:
    /// - JSON emits v=1 and camelCase names and omits null properties
    /// - Round-tripped ThrowIfFailed() throws GraftException matching code, message, and report metadata
    /// - Invalid versions and empty payloads throw JsonException / ArgumentException
    /// </remarks>
    [Fact]
    public void ScenarioRunResultJson_RoundTripsV1_OmitsNulls_AndRejectsWrongVersion()
    {
        var original = new ScenarioRunResult
        {
            Name = "roundtrip",
            Status = ScenarioRunStatuses.Failed,
            StartedAt = new DateTimeOffset(2026, 12, 24, 7, 0, 0, TimeSpan.Zero),
            FinishedAt = new DateTimeOffset(2026, 12, 24, 7, 0, 1, TimeSpan.Zero),
            DurationMs = 1000.0,
            TotalSteps = 1,
            PassedSteps = 0,
            FailedSteps = 1,
            Steps =
            [
                new ScenarioStepResult
                {
                    Action = ScenarioActions.Group,
                    Name = "G1",
                    Description = "Group desc",
                    Status = ScenarioRunStatuses.Failed,
                    DurationMs = 1000.0,
                    Steps =
                    [
                        new ScenarioStepResult
                        {
                            Action = ScenarioActions.Screenshot,
                            GroupPath = ["G1"],
                            Status = ScenarioRunStatuses.Failed,
                            DurationMs = 1000.0,
                            Artifacts = new ScenarioStepArtifacts { ScreenshotPath = @"C:\tmp\a.png" },
                        },
                    ],
                },
            ],
            Error = new ScenarioRunError
            {
                Code = GraftErrorCodes.ExpectFailed,
                Message = "mismatch",
                Report = new FailureReport
                {
                    Step = FailureSteps.ExpectName,
                    StepPath = ["G1"],
                    StepDescription = "Group desc",
                    Selector = new FailureReportSelector { AutomationId = "Title" },
                },
            },
        };

        var json = ScenarioRunResultJson.Serialize(original);
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("v").GetInt32());
            Assert.False(root.TryGetProperty("description", out _));
            var group = root.GetProperty("steps")[0];
            Assert.False(group.TryGetProperty("groupPath", out _));
            Assert.False(group.TryGetProperty("artifacts", out _));
            Assert.False(group.TryGetProperty("error", out _));
            var leaf = group.GetProperty("steps")[0];
            Assert.False(leaf.TryGetProperty("steps", out _));
            Assert.False(leaf.GetProperty("artifacts").TryGetProperty("sidecarPath", out _));
        }

        var decoded = ScenarioRunResultJson.Deserialize(json);
        Assert.Equal(1, decoded.Version);
        Assert.Equal("roundtrip", decoded.Name);
        Assert.Equal("Group desc", decoded.Steps[0].Description);
        Assert.Equal(@"C:\tmp\a.png", decoded.Steps[0].Steps![0].Artifacts?.ScreenshotPath);

        var thrown = Assert.Throws<GraftException>(decoded.ThrowIfFailed);
        Assert.Equal(GraftErrorCodes.ExpectFailed, thrown.Code);
        Assert.Equal("mismatch", thrown.Message);
        Assert.Equal(["G1"], thrown.Report?.StepPath);
        Assert.Equal("Group desc", thrown.Report?.StepDescription);

        Assert.Throws<JsonException>(() => ScenarioRunResultJson.Deserialize(json.Replace("\"v\":1", "\"v\":2", StringComparison.Ordinal)));
        Assert.Throws<JsonException>(() => ScenarioRunResultJson.Deserialize(json.Replace("\"v\":1,", string.Empty, StringComparison.Ordinal)));
        Assert.Throws<ArgumentException>(() => ScenarioRunResultJson.Deserialize("   "));
    }

    /// <summary>
    /// ScenarioRunResultJson round-trips a depth-50 FailureReport.Tree through Serialize, Deserialize, and WriteAsync without exceeding JSON depth limits.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScenarioRunResultJson.Options configured with MaxDepth 256 and frozen read-only
    /// - Failed ScenarioRunResult with a nested group step and a depth-50 TreeNode chain attached to both step and top-level FailureReport.Tree
    ///
    /// Steps:
    /// - Assert ScenarioRunResultJson.Options.MaxDepth is 256 and IsReadOnly is true
    /// - Call ScenarioRunResultJson.Serialize and ScenarioRunResultJson.Deserialize
    /// - Call ScenarioRunResultJson.WriteAsync to a temp file, read back the raw bytes, and deserialize
    ///
    /// Expected:
    /// - Serialize, Deserialize, and WriteAsync succeed without throwing JsonException or JsonReaderException
    /// - Both round-tripped results preserve the depth-50 leaf AutomationId on top-level Error.Report.Tree and nested failing leaf Error.Report.Tree
    /// - The written file has no UTF-8 BOM
    /// </remarks>
    [Fact]
    public async Task ScenarioRunResultJson_Depth50FailureReportTree_RoundTripsSerializeDeserializeAndWriteAsync()
    {
        Assert.Equal(256, ScenarioRunResultJson.Options.MaxDepth);
        Assert.True(ScenarioRunResultJson.Options.IsReadOnly);

        var deepTree = BuildDeepTree(depth: 50);
        var report = new FailureReport
        {
            Step = FailureSteps.ListWindows,
            StepPath = ["Inspect"],
            StepDescription = "Inspects open windows.",
            Selector = new FailureReportSelector(),
            Tree = deepTree,
        };
        var error = new ScenarioRunError
        {
            Code = GraftErrorCodes.ActionFailed,
            Message = "deep tree failure",
            Report = report,
        };
        var original = new ScenarioRunResult
        {
            Name = "depth-50-roundtrip",
            Status = ScenarioRunStatuses.Failed,
            StartedAt = new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero),
            FinishedAt = new DateTimeOffset(2026, 12, 24, 8, 0, 1, TimeSpan.Zero),
            DurationMs = 1000.0,
            TotalSteps = 1,
            PassedSteps = 0,
            FailedSteps = 1,
            Steps =
            [
                new ScenarioStepResult
                {
                    Action = ScenarioActions.Group,
                    Name = "Inspect",
                    Description = "Inspects open windows.",
                    Status = ScenarioRunStatuses.Failed,
                    DurationMs = 1000.0,
                    Steps =
                    [
                        new ScenarioStepResult
                        {
                            Action = ScenarioActions.ListWindows,
                            GroupPath = ["Inspect"],
                            Status = ScenarioRunStatuses.Failed,
                            DurationMs = 1000.0,
                            Error = error,
                        },
                    ],
                },
            ],
            Error = error,
        };

        var json = ScenarioRunResultJson.Serialize(original);
        var decoded = ScenarioRunResultJson.Deserialize(json);

        Assert.NotNull(decoded.Error?.Report?.Tree);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(decoded.Error.Report.Tree));
        var decodedLeafTree = decoded.Steps[0].Steps![0].Error?.Report?.Tree;
        Assert.NotNull(decodedLeafTree);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(decodedLeafTree));

        var outputPath = Path.Combine(_tempDir, "depth50", "result.json");
        await ScenarioRunResultJson.WriteAsync(original, outputPath);
        Assert.True(File.Exists(outputPath));
        var bytes = await File.ReadAllBytesAsync(outputPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var fileDecoded = ScenarioRunResultJson.Deserialize(Encoding.UTF8.GetString(bytes));
        Assert.NotNull(fileDecoded.Error?.Report?.Tree);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(fileDecoded.Error.Report.Tree));
        var fileLeafTree = fileDecoded.Steps[0].Steps![0].Error?.Report?.Tree;
        Assert.NotNull(fileLeafTree);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(fileLeafTree));
    }

    /// <summary>
    /// Redacted secrets echoed by a subsequent failing step are scrubbed from ScenarioRunResult, exported JSON, and ThrowIfFailed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario performing a PasswordBox setValue (redact=false) and a TextBox paste (redact=true), followed by a failing listWindows step
    /// - Fake agent whose listWindows error message and FailureReport embed both secret values
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunWithResultAsync with ResultOutputPath
    /// - Inspect returned result, exported JSON, and exception thrown by ThrowIfFailed()
    ///
    /// Expected:
    /// - Neither secret appears in the result, exported JSON, or rethrown GraftException
    /// - FailureReport strips Tree, ScreenshotPath, and AppDiagnostics while preserving StepPath and StepDescription
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_RedactedSecretsEchoedByLaterStep_AreScrubbedEverywhere()
    {
        const string pwdSecret = "core-pwd-secret-111";
        const string pasteSecret = "core-paste-secret-222";
        var pipeName = "graft-res-secret-" + Guid.NewGuid().ToString("N");
        var outputPath = Path.Combine(_tempDir, "scrubbed.json");
        var server = RunFakeAgentAsync(
            pipeName,
            failListWindows: true,
            failMessage: $"echo {pwdSecret} and {pasteSecret}",
            echoSecretInDiagnostics: $"{pwdSecret}/{pasteSecret}"
        );

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new LaunchOperation("Fake.exe"),
                new GroupOperation(
                    "Login",
                    [
                        new SetValueOperation(Selector.ByAutomationId("PwdBox"), pwdSecret, Redact: false),
                        new PasteOperation(Selector.ByAutomationId("ApiKeyBox"), pasteSecret, Redact: true),
                        new ListWindowsOperation(),
                    ]
                )
                {
                    Description = "Authenticates and checks windows.",
                },
            ],
        };

        var result = await ScenarioRunner.RunWithResultAsync(
            scenario,
            new ScenarioRunOptions { ResultOutputPath = outputPath },
            (_, ct) => CreateSessionAsync(pipeName, ct)
        );
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        var fileJson = await File.ReadAllTextAsync(outputPath);
        Assert.DoesNotContain(pwdSecret, fileJson, StringComparison.Ordinal);
        Assert.DoesNotContain(pasteSecret, fileJson, StringComparison.Ordinal);
        Assert.Contains(OperationLog.RedactedValue, fileJson, StringComparison.Ordinal);

        Assert.Equal(["Login"], result.Error?.Report?.StepPath);
        Assert.Equal("Authenticates and checks windows.", result.Error?.Report?.StepDescription);
        Assert.Null(result.Error?.Report?.Tree);
        Assert.Null(result.Error?.Report?.ScreenshotPath);
        Assert.Null(result.Error?.Report?.AppDiagnostics);

        var ex = Assert.Throws<GraftException>(result.ThrowIfFailed);
        Assert.DoesNotContain(pwdSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(pasteSecret, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// RunWithResultAsync merges launch and options environment variables, exports ResultOutputPath, validates options environment before launch, and never leaks values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario launch step with SHARED and SCENARIO_ONLY secret environment values
    /// - ScenarioRunOptions supplying both Environment (overriding shared case-insensitively plus OPTIONS_ONLY) and ResultOutputPath
    /// - A second run with a reserved GRAFT_ENABLE entry in ScenarioRunOptions.Environment and ResultOutputPath set
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunWithResultAsync for the valid merged run and inspect captured LaunchOptions, returned result JSON, and exported file JSON
    /// - Execute ScenarioRunner.RunWithResultAsync for the invalid options environment run with a launcher that fails if invoked
    ///
    /// Expected:
    /// - Valid run passes merged case-insensitive environment to the launcher, returns status="passed", exports v:1 JSON, and omits all environment values from result and file JSON
    /// - Invalid options environment fails validation before launch with status="failed", TotalSteps=0, action.failed, exports failed JSON, and omits the secret value
    /// </remarks>
    [Fact]
    public async Task RunWithResultAsync_EnvironmentAndResultOutputPath_MergesValidatesExportsWithoutLeakingValues()
    {
        const string scenarioSharedSecret = "core-env-shared-scenario-111";
        const string scenarioOnlySecret = "core-env-only-scenario-222";
        const string optionsSharedSecret = "core-env-shared-options-333";
        const string optionsOnlySecret = "core-env-only-options-444";
        const string reservedSecret = "core-env-reserved-555";

        var pipeName = "graft-res-env-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, failListWindows: false);
        var outputPath = Path.Combine(_tempDir, "env-pass.json");
        LaunchOptions? capturedLaunch = null;

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Name = "env-result",
            Operations =
            [
                new LaunchOperation(
                    "Fake.exe",
                    Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["SHARED"] = scenarioSharedSecret,
                        ["SCENARIO_ONLY"] = scenarioOnlySecret,
                    }
                ),
                new ListWindowsOperation(),
            ],
        };

        var options = new ScenarioRunOptions
        {
            ResultOutputPath = outputPath,
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["shared"] = optionsSharedSecret,
                ["OPTIONS_ONLY"] = optionsOnlySecret,
            },
        };

        var result = await ScenarioRunner.RunWithResultAsync(
            scenario,
            options,
            (launchOptions, ct) =>
            {
                capturedLaunch = launchOptions;
                return CreateSessionAsync(pipeName, ct);
            }
        );
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScenarioRunStatuses.Passed, result.Status);
        Assert.Equal(2, result.TotalSteps);
        Assert.NotNull(capturedLaunch?.Environment);
        Assert.Equal(3, capturedLaunch.Environment.Count);
        Assert.Equal(optionsSharedSecret, capturedLaunch.Environment["SHARED"]);
        Assert.Equal(scenarioOnlySecret, capturedLaunch.Environment["SCENARIO_ONLY"]);
        Assert.Equal(optionsOnlySecret, capturedLaunch.Environment["OPTIONS_ONLY"]);

        var serialized = ScenarioRunResultJson.Serialize(result);
        var fileJson = await File.ReadAllTextAsync(outputPath);
        foreach (var secret in new[] { scenarioSharedSecret, scenarioOnlySecret, optionsSharedSecret, optionsOnlySecret })
        {
            Assert.DoesNotContain(secret, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, fileJson, StringComparison.Ordinal);
        }

        var invalidOutputPath = Path.Combine(_tempDir, "env-invalid.json");
        var launcherCalled = false;
        var invalidResult = await ScenarioRunner.RunWithResultAsync(
            new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("Fake.exe")] },
            new ScenarioRunOptions
            {
                ResultOutputPath = invalidOutputPath,
                Environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["graft_enable"] = reservedSecret },
            },
            (_, _) =>
            {
                launcherCalled = true;
                throw new InvalidOperationException("Launcher must not run.");
            }
        );

        Assert.False(launcherCalled);
        Assert.Equal(ScenarioRunStatuses.Failed, invalidResult.Status);
        Assert.Equal(0, invalidResult.TotalSteps);
        Assert.Equal(GraftErrorCodes.ActionFailed, invalidResult.Error?.Code);
        Assert.DoesNotContain(reservedSecret, invalidResult.Error?.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.True(File.Exists(invalidOutputPath));
        var invalidFileJson = await File.ReadAllTextAsync(invalidOutputPath);
        Assert.DoesNotContain(reservedSecret, invalidFileJson, StringComparison.Ordinal);
        Assert.Equal(ScenarioRunStatuses.Failed, ScenarioRunResultJson.Deserialize(invalidFileJson).Status);
    }

    private sealed class StubAnnotationWriter : IScenarioAnnotationWriter
    {
        public Task WriteAsync(
            Screenshot screenshot,
            ScreenshotOperation operation,
            string outputPath,
            string? sidecarPath,
            IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds,
            CancellationToken cancellationToken = default
        )
        {
            File.WriteAllText(outputPath, "<svg/>");
            if (sidecarPath is not null)
            {
                File.WriteAllText(sidecarPath, "{}");
            }

            return Task.CompletedTask;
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

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var p = i * 4;
            rgba[p] = r;
            rgba[p + 1] = g;
            rgba[p + 2] = b;
            rgba[p + 3] = a;
        }

        return PngCodec.EncodeRgba(width, height, rgba);
    }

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
        return new GraftSession(process, connection);
    }

    private static async Task RunFakeAgentAsync(
        string pipeName,
        bool failListWindows,
        string failMessage = "boom",
        byte[]? screenshotPng = null,
        string? echoSecretInDiagnostics = null
    )
    {
        var png = screenshotPng ?? CreateSolidPng(1, 1, 0, 0, 0, 255);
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

                    case ProtocolMethods.SetValue:
                    case ProtocolMethods.Paste:
                        await WriteOkAsync(server, request.Id, new { });
                        break;

                    case ProtocolMethods.Screenshot:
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
                                        Width = 4,
                                        Height = 4,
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
}
