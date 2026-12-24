using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ScenarioScreenshotAnnotationsTests
{
    /// <summary>
    /// ScenarioJson parses a screenshot step with paddingPx, background, format, sidecarPath, and all five annotation types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v:1 Scenario JSON containing a launch step and an annotated screenshot step
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse and inspect the resulting ScreenshotOperation
    ///
    /// Expected:
    /// - All optional fields and all five annotation entries (highlight, callout, badge, arrow, redact) parse accurately
    /// </remarks>
    [Fact]
    public void Parse_AnnotatedScreenshotStep_CompilesAllFieldsAndAnnotations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "screenshot",
                  "path": "out/settings.svg",
                  "paddingPx": 8,
                  "background": "transparent",
                  "format": "svg",
                  "sidecarPath": "out/settings.graft.json",
                  "annotations": [
                    { "type": "redact", "automationId": "ApiTokenBox", "mode": "Pixelate" },
                    { "type": "highlight", "target": { "name": "Save", "controlType": "Button" }, "spotlight": true },
                    { "type": "badge", "automationId": "SaveButton", "step": 1 },
                    { "type": "callout", "automationId": "SaveButton", "label": "Save changes", "placement": "top" },
                    { "type": "arrow", "fromAutomationId": "ApiTokenBox", "to": { "automationId": "SaveButton" }, "label": "Next" }
                  ]
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var op = Assert.IsType<ScreenshotOperation>(scenario.Operations[1]);
        Assert.Equal("out/settings.svg", op.Path);
        Assert.Equal(8, op.PaddingPx);
        Assert.Equal("transparent", op.Background);
        Assert.Equal("svg", op.Format);
        Assert.Equal("out/settings.graft.json", op.SidecarPath);
        Assert.NotNull(op.Annotations);
        Assert.Equal(5, op.Annotations.Count);
        Assert.Equal("redact", op.Annotations[0].Type);
        Assert.Equal("Pixelate", op.Annotations[0].Mode);
        Assert.Equal("highlight", op.Annotations[1].Type);
        Assert.True(op.Annotations[1].Spotlight);
        Assert.Equal("Save", op.Annotations[1].Target?.Name);
        Assert.Equal("badge", op.Annotations[2].Type);
        Assert.Equal(1, op.Annotations[2].Step);
        Assert.Equal("callout", op.Annotations[3].Type);
        Assert.Equal("Save changes", op.Annotations[3].Label);
        Assert.Equal("top", op.Annotations[3].Placement);
        Assert.Equal("arrow", op.Annotations[4].Type);
        Assert.Equal("ApiTokenBox", op.Annotations[4].From?.AutomationId);
        Assert.Equal("SaveButton", op.Annotations[4].To?.AutomationId);
    }

    /// <summary>
    /// ScenarioJson rejects invalid screenshot padding, background, format, and annotation payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid Scenario JSON payloads for paddingPx, background, format, annotation type, badge step, and dual target
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "paddingPx": -2 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "background": "neon" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "format": "webp" } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "annotations": [ { "type": "stamp", "automationId": "A" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "annotations": [ { "type": "badge", "automationId": "A", "step": 0 } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "annotations": [ { "type": "highlight", "automationId": "A", "target": { "automationId": "B" } } ] } ] }"""
    )]
    public void Parse_InvalidAnnotatedScreenshot_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScreenshotOutputFormat.TryNormalize validates png, svg, and bakedPng case-insensitively.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null, valid formats in varied casing, and an unknown format string
    ///
    /// Steps:
    /// - Call ScreenshotOutputFormat.TryNormalize
    ///
    /// Expected:
    /// - Valid formats normalize to canonical constants and unknown strings return false
    /// </remarks>
    [Theory]
    [InlineData(null, true, null)]
    [InlineData("png", true, "png")]
    [InlineData("SVG", true, "svg")]
    [InlineData("bakedpng", true, "bakedPng")]
    [InlineData("jpeg", false, null)]
    public void ScreenshotOutputFormat_TryNormalize_ValidatesSupportedFormats(string? raw, bool expectedOk, string? expectedNormalized)
    {
        var ok = ScreenshotOutputFormat.TryNormalize(raw, out var normalized);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedNormalized, normalized);
    }

    /// <summary>
    /// ScenarioJson rejects non-empty annotations when format is omitted or set to png.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON screenshot steps with a redact annotation and omitted, png, or PNG format
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed instructing callers to use svg or bakedPng
    /// </remarks>
    [Theory]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "annotations": [ { "type": "redact", "automationId": "Secret" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "format": "png", "annotations": [ { "type": "redact", "automationId": "Secret" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "format": "PNG", "annotations": [ { "type": "highlight", "automationId": "Btn" } ] } ] }"""
    )]
    public void Parse_AnnotationsWithPngOrOmittedFormat_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("svg", ex.Message, StringComparison.Ordinal);
        Assert.Contains("bakedPng", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioJson allows bounds-only sidecarPath when format is omitted or png and annotations are omitted or empty.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON screenshot steps with sidecarPath, omitted or png format, and omitted or empty annotations
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Each parses successfully and preserves SidecarPath
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "sidecarPath": "a.graft.json" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "format": "png", "sidecarPath": "a.graft.json" } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "format": "png", "sidecarPath": "a.graft.json", "annotations": [] } ] }"""
    )]
    public void Parse_PngOrOmittedFormatWithBoundsOnlySidecar_Succeeds(string json)
    {
        var scenario = ScenarioJson.Parse(json);
        var op = Assert.IsType<ScreenshotOperation>(scenario.Operations[0]);
        Assert.Equal("a.graft.json", op.SidecarPath);
    }

    /// <summary>
    /// ScenarioRunner rejects programmatic ScreenshotOperation annotations when Format is null, png, or PNG before launching.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScenarioDocument with a LaunchOperation and a ScreenshotOperation carrying a redact annotation
    /// - Format set to null, "png", or "PNG"
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync with a launcher delegate that tracks invocation
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed without calling the launcher
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("png")]
    [InlineData("PNG")]
    public async Task RunAsync_ProgrammaticAnnotationsWithPngOrOmittedFormat_ThrowsBeforeLaunch(string? format)
    {
        var launched = false;
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new LaunchOperation("App.exe"),
                new ScreenshotOperation(
                    "out.png",
                    Format: format,
                    Annotations: [new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("ApiTokenBox"))]
                ),
            ],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(
                scenario,
                options: null,
                (_, _) =>
                {
                    launched = true;
                    throw new InvalidOperationException("Launcher should not be called.");
                }
            )
        );
        Assert.False(launched);
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("svg", ex.Message, StringComparison.Ordinal);
        Assert.Contains("bakedPng", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// BuildScreenshotCaptureOptions avoids target id collisions when an automation id equals a fallback target-N name.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Annotation 0 targets automationId "target-1"
    /// - Annotation 1 targets name "Save" with no automationId
    /// - Annotation 2 targets automationId "target-1" with nth 1
    /// - Annotation 3 repeats annotation 0
    ///
    /// Steps:
    /// - Call ScenarioRunner.BuildScreenshotCaptureOptions
    ///
    /// Expected:
    /// - Distinct targets receive ids "target-1", "target-2", and "target-3"
    /// - Annotation 3 reuses "target-1"
    /// </remarks>
    [Fact]
    public void BuildScreenshotCaptureOptions_TargetIdCollisionWithFallback_AllocatesDistinctIds()
    {
        var op = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations:
            [
                new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("target-1")),
                new ScreenshotAnnotationSpec("callout", Target: Selector.ByName("Save"), Label: "Save"),
                new ScreenshotAnnotationSpec("badge", Target: new Selector { AutomationId = "target-1", Nth = 1 }, Step: 2),
                new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("target-1")),
            ]
        );

        var (options, targetIds) = ScenarioRunner.BuildScreenshotCaptureOptions(op);

        Assert.NotNull(options.Targets);
        Assert.Equal(["target-1", "target-2", "target-3"], options.Targets.Select(t => t.Id));
        Assert.Equal("target-1", targetIds[0].TargetId);
        Assert.Equal("target-2", targetIds[1].TargetId);
        Assert.Equal("target-3", targetIds[2].TargetId);
        Assert.Equal("target-1", targetIds[3].TargetId);
    }

    /// <summary>
    /// BuildScreenshotCaptureOptions rejects filtered or empty selectors and skips null annotation entries cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScreenshotOperation entries containing a Has/HasText filtered selector, an empty selector, and a null annotation entry
    ///
    /// Steps:
    /// - Call ScenarioRunner.BuildScreenshotCaptureOptions for each case
    ///
    /// Expected:
    /// - Filtered and empty selectors throw ArgumentException
    /// - Null entry yields (null, null, null) in targetIds without throwing NullReferenceException
    /// </remarks>
    [Fact]
    public void BuildScreenshotCaptureOptions_FilteredEmptyOrNullEntries_EnforcesContract()
    {
        var hasTextOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("Item").Filter(hasText: "Save"))]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(hasTextOp));

        var hasOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByControlType("Row").Filter(has: Selector.ByName("Edit")))]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(hasOp));

        var emptyOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: new Selector())]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(emptyOp));

        var nullEntryOp = new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg, Annotations: [null!]);
        var (options, targetIds) = ScenarioRunner.BuildScreenshotCaptureOptions(nullEntryOp);
        Assert.Null(options.Targets);
        Assert.Equal((null, null, null), targetIds[0]);
    }

    /// <summary>
    /// ScenarioRunner.RunAsync executes an annotated SVG screenshot step and passes distinct target ids and resolved paths to IScenarioAnnotationWriter.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Parsed Scenario JSON with launch and an annotated svg screenshot step targeting automationId "target-1" and name "Save"
    /// - In-memory named-pipe fake agent returning minimal PNG bytes and matching bounds
    /// - Recording IScenarioAnnotationWriter passed in ScenarioRunOptions
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunAsync through the internal launcher overload
    ///
    /// Expected:
    /// - The screenshot RPC receives distinct targets "target-1" and "target-2"
    /// - IScenarioAnnotationWriter receives the resolved outputPath, sidecarPath, bounds, and target id map
    /// </remarks>
    [Fact]
    public async Task RunAsync_AnnotatedSvgScreenshotStep_InvokesWriterWithDistinctTargetIdsAndResolvedPaths()
    {
        var workingDir = Path.Combine(Path.GetTempPath(), "graft-scen-annot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workingDir);
        try
        {
            const string json = """
                {
                  "v": 1,
                  "steps": [
                    { "action": "launch", "appPath": "App.exe" },
                    {
                      "action": "screenshot",
                      "path": "out/doc.svg",
                      "format": "svg",
                      "sidecarPath": "out/doc.graft.json",
                      "annotations": [
                        { "type": "redact", "automationId": "target-1", "mode": "Solid" },
                        { "type": "callout", "target": { "name": "Save" }, "label": "Save changes", "placement": "top" }
                      ]
                    }
                  ]
                }
                """;

            var scenario = ScenarioJson.Parse(json);
            var pipeName = "graft-scen-annot-" + Guid.NewGuid().ToString("N");
            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
            List<string> receivedTargetIds = [];

            var agentTask = RunFakeScreenshotAgentAsync(pipeName, pngBytes, receivedTargetIds);
            var writer = new RecordingAnnotationWriter();

            await ScenarioRunner.RunAsync(
                scenario,
                new ScenarioRunOptions { WorkingDirectory = workingDir, AnnotationWriter = writer },
                async (_, ct) =>
                {
                    var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5), ct);
                    return new GraftSession(new Process(), connection);
                }
            );

            await agentTask;

            Assert.Equal(["target-1", "target-2"], receivedTargetIds);
            Assert.True(writer.WasCalled);
            Assert.Equal(Path.GetFullPath(Path.Combine(workingDir, "out/doc.svg")), writer.OutputPath);
            Assert.Equal(Path.GetFullPath(Path.Combine(workingDir, "out/doc.graft.json")), writer.SidecarPath);
            Assert.Equal("target-1", writer.TargetIds![0].TargetId);
            Assert.Equal("target-2", writer.TargetIds[1].TargetId);
            Assert.Equal(2, writer.BoundsCount);
        }
        finally
        {
            if (Directory.Exists(workingDir))
            {
                Directory.Delete(workingDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// ScenarioJson parses layoutMode, autoObstacles, and mixed selector/pixelRect avoid entries on screenshot steps, and rejects invalid values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid Scenario JSON with layoutMode="bestEffort", autoObstacles=false, and avoid containing a selector and a pixelRect
    /// - Invalid Scenario JSON payloads covering bad layoutMode, non-boolean autoObstacles, mixed avoid object, negative rect, and empty avoid selector
    ///
    /// Steps:
    /// - Parse the valid payload via ScenarioJson.Parse and inspect ScreenshotOperation fields
    /// - Call ScenarioJson.Parse on each invalid payload
    ///
    /// Expected:
    /// - Valid payload populates LayoutMode, AutoObstacles, and both Avoid specs accurately
    /// - Every invalid payload throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void Parse_LayoutModeAutoObstaclesAndAvoid_ValidatesAndCompiles()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "screenshot",
                  "path": "out/doc.svg",
                  "format": "svg",
                  "layoutMode": "bestEffort",
                  "autoObstacles": false,
                  "avoid": [
                    { "automationId": "HeaderBanner" },
                    { "name": "StatusText", "controlType": "TextBlock", "nth": 1 },
                    { "x": 10, "y": 20, "width": 120, "height": 30 }
                  ],
                  "annotations": [
                    { "type": "callout", "automationId": "SaveButton", "label": "Save" }
                  ]
                }
              ]
            }
            """;

        var parsed = ScenarioJson.Parse(validJson);
        var op = Assert.IsType<ScreenshotOperation>(parsed.Operations[0]);
        Assert.Equal(ScreenshotLayoutModes.BestEffort, op.LayoutMode);
        Assert.False(op.AutoObstacles);
        Assert.NotNull(op.Avoid);
        Assert.Equal(3, op.Avoid.Count);
        Assert.Equal("HeaderBanner", op.Avoid[0].Target?.AutomationId);
        Assert.Null(op.Avoid[0].Rect);
        Assert.Equal("StatusText", op.Avoid[1].Target?.Name);
        Assert.Equal("TextBlock", op.Avoid[1].Target?.ControlType);
        Assert.Equal(1, op.Avoid[1].Target?.Nth);
        Assert.Null(op.Avoid[2].Target);
        Assert.Equal(new ScreenshotRect(10, 20, 120, 30), op.Avoid[2].Rect);

        string[] invalidPayloads =
        [
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "layoutMode": "relaxed" } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "layoutMode": "" } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "autoObstacles": "true" } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": {} } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ {} ] } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ { "automationId": "A", "x": 0, "y": 0, "width": 10, "height": 10 } ] } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ { "x": -1, "y": 0, "width": 10, "height": 10 } ] } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ { "x": 0, "y": 0, "width": 0, "height": 10 } ] } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ { "nth": 0 } ] } ] }""",
            """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "avoid": [ { "unknown": 1 } ] } ] }""",
        ];

        foreach (var bad in invalidPayloads)
        {
            var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(bad));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// BuildScreenshotCaptureOptions defaults IncludeObstacles to true when callout or badge exists, false otherwise, honors explicit autoObstacles overrides, and registers avoid selectors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScreenshotOperation instances with highlight-only, callout, badge, explicit autoObstacles overrides, and selector/rect avoid entries
    ///
    /// Steps:
    /// - Call ScenarioRunner.BuildScreenshotCaptureOptionsWithAvoid for each case
    ///
    /// Expected:
    /// - IncludeObstacles defaults to false for highlight-only and true for callout or badge
    /// - Explicit AutoObstacles overrides the default in both directions
    /// - Avoid selector targets are registered alongside annotation targets without colliding
    /// </remarks>
    [Fact]
    public void BuildScreenshotCaptureOptions_AutoObstaclesDefaultAndAvoidRegistration_MatchesContract()
    {
        var highlightOnly = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("Btn"))]
        );
        Assert.False(ScenarioRunner.BuildScreenshotCaptureOptions(highlightOnly).Options.IncludeObstacles);

        var withCallout = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("Btn"), Label: "Click")]
        );
        Assert.True(ScenarioRunner.BuildScreenshotCaptureOptions(withCallout).Options.IncludeObstacles);

        var withBadge = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("badge", Target: Selector.ByAutomationId("Btn"), Step: 1)]
        );
        Assert.True(ScenarioRunner.BuildScreenshotCaptureOptions(withBadge).Options.IncludeObstacles);

        var disabledOverride = withCallout with { AutoObstacles = false };
        Assert.False(ScenarioRunner.BuildScreenshotCaptureOptions(disabledOverride).Options.IncludeObstacles);

        var enabledOverride = highlightOnly with { AutoObstacles = true };
        Assert.True(ScenarioRunner.BuildScreenshotCaptureOptions(enabledOverride).Options.IncludeObstacles);

        var withAvoid = withCallout with
        {
            Avoid =
            [
                ScreenshotAvoidSpec.FromTarget(Selector.ByAutomationId("Banner")),
                ScreenshotAvoidSpec.FromTarget(Selector.ByName("Status")),
                ScreenshotAvoidSpec.FromRect(new ScreenshotRect(0, 0, 100, 20)),
            ],
        };
        var (opts, _, avoidTargetIds) = ScenarioRunner.BuildScreenshotCaptureOptionsWithAvoid(withAvoid);
        Assert.NotNull(opts.Targets);
        Assert.Equal(["Btn", "Banner", "target-2"], opts.Targets.Select(t => t.Id));
        Assert.Equal("Banner", avoidTargetIds[0]);
        Assert.Equal("target-2", avoidTargetIds[1]);
        Assert.False(avoidTargetIds.ContainsKey(2));
    }

    /// <summary>
    /// GraftSession.ScreenshotAsync and ElementQuery.ScreenshotAsync forward IncludeObstacles over the wire and expose returned Obstacles on Screenshot.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - In-memory named-pipe fake agent recording includeObstacles on screenshot requests and returning Obstacles when requested
    /// - Connected GraftSession
    ///
    /// Steps:
    /// - Call session.ScreenshotAsync() without options, then session.ScreenshotAsync(new ScreenshotCaptureOptions { IncludeObstacles = true })
    ///
    /// Expected:
    /// - Plain ScreenshotAsync omits includeObstacles on the wire and returns empty Screenshot.Obstacles
    /// - IncludeObstacles=true sends includeObstacles=true and populates Screenshot.Obstacles
    /// </remarks>
    [Fact]
    public async Task ScreenshotAsync_IncludeObstacles_ForwardsOverWireAndPopulatesScreenshotObstacles()
    {
        var pipeName = "graft-core-obstacles-" + Guid.NewGuid().ToString("N");
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
        var receivedIncludeFlags = new List<bool?>();

        var serverTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();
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

            for (var i = 0; i < 2; i++)
            {
                var req = await JsonMessageCodec.ReadRequestAsync(server);
                bool? flag = null;
                if (req.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("includeObstacles", out var prop))
                {
                    flag = prop.GetBoolean();
                }

                receivedIncludeFlags.Add(flag);

                var result = new ScreenshotResult
                {
                    Format = "png",
                    Width = 200,
                    Height = 100,
                    PixelWidth = 200,
                    PixelHeight = 100,
                    ByteLength = pngBytes.Length,
                    Obstacles =
                        flag == true
                            ?
                            [
                                new ScreenshotElementBounds
                                {
                                    AutomationId = "LeafBtn",
                                    X = 12,
                                    Y = 14,
                                    Width = 60,
                                    Height = 24,
                                },
                            ]
                            : null,
                };
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = req.Id,
                        Ok = true,
                        Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                    }
                );
                await FrameIO.WriteAsync(server, pngBytes);
            }
        });

        await using var connection = await AgentConnection.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = new Process();
        var session = new GraftSession(process, connection);

        var plain = await session.ScreenshotAsync();
        var withObstacles = await session.ScreenshotAsync(new ScreenshotCaptureOptions { IncludeObstacles = true });
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([null, true], receivedIncludeFlags);
        Assert.Empty(plain.Obstacles);
        var obstacle = Assert.Single(withObstacles.Obstacles);
        Assert.Equal("LeafBtn", obstacle.AutomationId);
        Assert.Equal(12, obstacle.X);
        Assert.Equal(14, obstacle.Y);
        Assert.Equal(60, obstacle.Width);
        Assert.Equal(24, obstacle.Height);
    }

    private static async Task RunFakeScreenshotAgentAsync(string pipeName, byte[] pngBytes, List<string> receivedTargetIds)
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await server.WaitForConnectionAsync();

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

        var shotRequest = await JsonMessageCodec.ReadRequestAsync(server);
        var bounds = new List<ScreenshotElementBounds>();
        if (shotRequest.Params is { } paramsEl && paramsEl.TryGetProperty("targets", out var targetsEl))
        {
            var offset = 10;
            foreach (var target in targetsEl.EnumerateArray())
            {
                var id = target.GetProperty("id").GetString()!;
                receivedTargetIds.Add(id);
                bounds.Add(
                    new ScreenshotElementBounds
                    {
                        Id = id,
                        X = offset,
                        Y = 20,
                        Width = 80,
                        Height = 30,
                    }
                );
                offset += 100;
            }
        }

        var result = new ScreenshotResult
        {
            Format = "png",
            Width = 300,
            Height = 120,
            PixelWidth = 300,
            PixelHeight = 120,
            ByteLength = pngBytes.Length,
            Bounds = bounds,
        };
        await JsonMessageCodec.WriteResponseAsync(
            server,
            new ResponseMessage
            {
                V = ProtocolVersion.Current,
                Id = shotRequest.Id,
                Ok = true,
                Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
            }
        );
        await FrameIO.WriteAsync(server, pngBytes);
    }

    private sealed class RecordingAnnotationWriter : IScenarioAnnotationWriter
    {
        public bool WasCalled { get; private set; }

        public string? OutputPath { get; private set; }

        public string? SidecarPath { get; private set; }

        public IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)>? TargetIds { get; private set; }

        public int BoundsCount { get; private set; }

        public Task WriteAsync(
            Screenshot screenshot,
            ScreenshotOperation operation,
            string outputPath,
            string? sidecarPath,
            IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds,
            CancellationToken cancellationToken = default
        )
        {
            WasCalled = true;
            OutputPath = outputPath;
            SidecarPath = sidecarPath;
            TargetIds = targetIds;
            BoundsCount = screenshot.Bounds.Count;
            return Task.CompletedTask;
        }
    }
}
