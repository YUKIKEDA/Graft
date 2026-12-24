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
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "target": { "controlType": "Button", "hasText": "Save" } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "label": "Hi", "target": { "controlType": "Panel", "has": { "name": "Save" } } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "step": 1, "target": { "controlType": "Panel", "child": { "name": "Save" } } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "arrow", "fromAutomationId": "A", "to": { "controlType": "Panel", "descendant": { "name": "Save" } } } ] } ] }"""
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

        var (options, targetMap) = ScenarioRunner.BuildScreenshotCaptureOptions(op);

        Assert.NotNull(options.Targets);
        Assert.Equal(["target-1", "target-2", "target-3"], options.Targets.Select(t => t.Id));
        Assert.Equal("target-1", targetMap.Annotations[0].TargetId);
        Assert.Equal("target-2", targetMap.Annotations[1].TargetId);
        Assert.Equal("target-3", targetMap.Annotations[2].TargetId);
        Assert.Equal("target-1", targetMap.Annotations[3].TargetId);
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

        var childOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: new Selector { ControlType = "Row", Child = Selector.ByName("Edit") })]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(childOp));

        var descendantOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations:
            [
                new ScreenshotAnnotationSpec("highlight", Target: new Selector { ControlType = "Row", Descendant = Selector.ByName("Edit") }),
            ]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(descendantOp));

        var emptyOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: new Selector())]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(emptyOp));

        var nullEntryOp = new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg, Annotations: [null!]);
        var (options, targetMap) = ScenarioRunner.BuildScreenshotCaptureOptions(nullEntryOp);
        Assert.Null(options.Targets);
        Assert.Equal((null, null, null), targetMap.ToLegacyDictionary()[0]);
    }

    /// <summary>
    /// ScreenshotRect validates basic coordinate invariants and 64-bit overflow-safe image containment.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid, boundary, negative, zero-size, and 32-bit-overflowing ScreenshotRect instances
    ///
    /// Steps:
    /// - Evaluate IsValid and IsWithin(400, 240) for each rectangle
    ///
    /// Expected:
    /// - Valid rectangles inside 400x240 return true; negative, zero-sized, out-of-bounds, and overflowing rectangles return false
    /// </remarks>
    [Fact]
    public void ScreenshotRect_ValidatesBoundsWith64BitArithmetic()
    {
        Assert.True(new ScreenshotRect(0, 0, 400, 240).IsValid);
        Assert.True(new ScreenshotRect(0, 0, 400, 240).IsWithin(400, 240));
        Assert.True(new ScreenshotRect(10, 20, 100, 50).IsWithin(400, 240));

        Assert.False(new ScreenshotRect(-1, 0, 10, 10).IsValid);
        Assert.False(new ScreenshotRect(0, -1, 10, 10).IsValid);
        Assert.False(new ScreenshotRect(0, 0, 0, 10).IsValid);
        Assert.False(new ScreenshotRect(0, 0, 10, 0).IsValid);
        Assert.False(new ScreenshotRect(350, 0, 100, 10).IsWithin(400, 240));
        Assert.False(new ScreenshotRect(0, 200, 10, 50).IsWithin(400, 240));
        Assert.False(new ScreenshotRect(int.MaxValue - 5, 0, 10, 10).IsWithin(400, 240));
        Assert.False(new ScreenshotRect(0, int.MaxValue - 5, 10, 10).IsWithin(400, 240));
    }

    /// <summary>
    /// ScenarioJson parses highlight borderPlacement/borderOffsetPx and unified targets/rect targeting across all five annotation types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v:1 Scenario JSON using borderPlacement, borderOffsetPx, targets arrays, explicit pixel rects, and mixed arrow sides
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse and inspect each compiled ScreenshotAnnotationSpec
    ///
    /// Expected:
    /// - Version remains 1 and all border placement, offset, union targets, and pixel rect properties compile accurately
    /// </remarks>
    [Fact]
    public void Parse_HighlightBorderPlacementAndUnifiedTargetsOrRects_CompilesAllFields()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "screenshot",
                  "path": "out/unified.svg",
                  "format": "svg",
                  "annotations": [
                    {
                      "type": "highlight",
                      "targets": [{ "automationId": "FieldA" }, { "name": "FieldB", "controlType": "Edit" }],
                      "spotlight": true,
                      "borderPlacement": "outside",
                      "borderOffsetPx": 4.5
                    },
                    {
                      "type": "highlight",
                      "rect": { "x": 10, "y": 20, "width": 120, "height": 40 },
                      "borderPlacement": "inside",
                      "borderOffsetPx": 0
                    },
                    {
                      "type": "callout",
                      "targets": [{ "automationId": "FieldA" }, { "automationId": "FieldB" }],
                      "label": "Combined input",
                      "placement": "bottom"
                    },
                    {
                      "type": "badge",
                      "rect": { "x": 5, "y": 15, "width": 30, "height": 20 },
                      "step": 2
                    },
                    {
                      "type": "redact",
                      "rect": { "x": 100, "y": 50, "width": 80, "height": 25 },
                      "mode": "Blur"
                    },
                    {
                      "type": "arrow",
                      "fromTargets": [{ "automationId": "FieldA" }, { "name": "FieldB" }],
                      "toRect": { "x": 200, "y": 100, "width": 60, "height": 30 },
                      "label": "To area"
                    },
                    {
                      "type": "arrow",
                      "fromRect": { "x": 1, "y": 2, "width": 10, "height": 12 },
                      "toTargets": [{ "automationId": "SaveBtn" }]
                    }
                  ]
                }
              ]
            }
            """;

        Assert.Equal(1, ProtocolVersion.Current);
        Assert.Equal(1, ScenarioDocument.CurrentVersion);

        var scenario = ScenarioJson.Parse(json);
        var op = Assert.IsType<ScreenshotOperation>(scenario.Operations[1]);
        Assert.NotNull(op.Annotations);
        Assert.Equal(7, op.Annotations.Count);

        var h1 = op.Annotations[0];
        Assert.Null(h1.Target);
        Assert.Null(h1.Rect);
        Assert.NotNull(h1.Targets);
        Assert.Equal(2, h1.Targets.Count);
        Assert.Equal("FieldA", h1.Targets[0].AutomationId);
        Assert.Equal("FieldB", h1.Targets[1].Name);
        Assert.Equal("Edit", h1.Targets[1].ControlType);
        Assert.True(h1.Spotlight);
        Assert.Equal("outside", h1.BorderPlacement);
        Assert.Equal(4.5, h1.BorderOffsetPx);

        var h2 = op.Annotations[1];
        Assert.Equal(new ScreenshotRect(10, 20, 120, 40), h2.Rect);
        Assert.Equal("inside", h2.BorderPlacement);
        Assert.Equal(0.0, h2.BorderOffsetPx);

        Assert.Equal(2, op.Annotations[2].Targets!.Count);
        Assert.Equal(new ScreenshotRect(5, 15, 30, 20), op.Annotations[3].Rect);
        Assert.Equal(new ScreenshotRect(100, 50, 80, 25), op.Annotations[4].Rect);
        Assert.Equal("Blur", op.Annotations[4].Mode);

        var arrow1 = op.Annotations[5];
        Assert.Equal(2, arrow1.FromTargets!.Count);
        Assert.Equal(new ScreenshotRect(200, 100, 60, 30), arrow1.ToRect);
        Assert.Equal("To area", arrow1.Label);

        var arrow2 = op.Annotations[6];
        Assert.Equal(new ScreenshotRect(1, 2, 10, 12), arrow2.FromRect);
        Assert.Single(arrow2.ToTargets!);
    }

    /// <summary>
    /// ScenarioJson rejects invalid borderPlacement/borderOffsetPx, mutual-exclusion conflicts, empty/filtered targets arrays, and invalid rects.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid Scenario JSON payloads covering border options, 4-way target mutual exclusion, wire-only selector validation, and rect constraints
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Every payload throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "borderPlacement": "outer" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "borderPlacement": "Outside" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "borderOffsetPx": -1 } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "borderOffsetPx": 1e309 } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "automationId": "A", "label": "Hi", "borderPlacement": "outside" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "targets": [ { "automationId": "B" } ] } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "rect": { "x": 0, "y": 0, "width": 10, "height": 10 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "targets": [ { "automationId": "A" } ], "rect": { "x": 0, "y": 0, "width": 10, "height": 10 }, "label": "Hi" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "targets": [], "step": 1 } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "redact", "targets": [ { "automationId": "A", "hasText": "Secret" } ] } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "targets": [ { "nth": 0 } ] } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "rect": { "x": -1, "y": 0, "width": 10, "height": 10 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "rect": { "x": 0, "y": 0, "width": 0, "height": 10 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "arrow", "fromAutomationId": "A", "fromRect": { "x": 0, "y": 0, "width": 10, "height": 10 }, "toAutomationId": "B" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "arrow", "fromAutomationId": "A", "toTargets": [] } ] } ] }"""
    )]
    public void Parse_InvalidBorderPlacementTargetingOrRect_ThrowsActionFailed(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// BuildScreenshotCaptureOptions deduplicates multi-target selectors across union arrays, omits wire targets for pure rect annotations,
    /// and rejects filtered or negative-nth selectors inside targets arrays.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScreenshotOperation combining union targets, single targets, pure pixel rects, and mixed arrow sides
    /// - Additional invalid operations with Has/HasText/negative-Nth selectors inside targets, fromTargets, and toTargets
    ///
    /// Steps:
    /// - Call ScenarioRunner.BuildScreenshotCaptureOptions on valid and invalid operations
    ///
    /// Expected:
    /// - Shared selectors across single and union entries deduplicate into one wire target entry
    /// - Pure rect-only operation leaves ScreenshotCaptureOptions.Targets null
    /// - Filtered or negative-nth selectors in targets arrays throw ArgumentException
    /// </remarks>
    [Fact]
    public void BuildScreenshotCaptureOptions_DeduplicatesUnionTargetsSkipsRectsAndValidatesWireSelectors()
    {
        var mixedOp = new ScreenshotOperation(
            "out.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations:
            [
                new ScreenshotAnnotationSpec("highlight")
                {
                    Targets = [Selector.ByAutomationId("A"), Selector.ByName("Save")],
                    BorderPlacement = "outside",
                    BorderOffsetPx = 4,
                },
                new ScreenshotAnnotationSpec("arrow")
                {
                    FromTargets = [Selector.ByName("Save"), Selector.ByAutomationId("B")],
                    ToRect = new ScreenshotRect(10, 20, 30, 40),
                },
                new ScreenshotAnnotationSpec("redact") { Rect = new ScreenshotRect(0, 0, 20, 20) },
            ]
        );

        var (options, targetMap) = ScenarioRunner.BuildScreenshotCaptureOptions(mixedOp);
        Assert.NotNull(options.Targets);
        Assert.Equal(["A", "target-1", "B"], options.Targets.Select(t => t.Id));
        Assert.Equal(["A", "target-1"], targetMap.Annotations[0].TargetIds);
        Assert.Equal(["target-1", "B"], targetMap.Annotations[1].FromIds);
        Assert.Null(targetMap.Annotations[1].ToId);
        Assert.Null(targetMap.Annotations[1].ToIds);
        Assert.Null(targetMap.Annotations[2].TargetId);
        Assert.Null(targetMap.Annotations[2].TargetIds);

        var rectOnlyOp = new ScreenshotOperation(
            "rect.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight") { Rect = new ScreenshotRect(1, 2, 30, 40) }]
        );
        var (rectOptions, rectMap) = ScenarioRunner.BuildScreenshotCaptureOptions(rectOnlyOp);
        Assert.Null(rectOptions.Targets);
        Assert.True(rectMap.Annotations.ContainsKey(0));

        var filteredUnionOp = new ScreenshotOperation(
            "bad.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("highlight") { Targets = [Selector.ByAutomationId("A").Filter(hasText: "X")] }]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(filteredUnionOp));

        var filteredArrowFromOp = new ScreenshotOperation(
            "bad2.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations:
            [
                new ScreenshotAnnotationSpec("arrow", To: Selector.ByAutomationId("B"))
                {
                    FromTargets = [Selector.ByControlType("Row").Filter(has: Selector.ByName("Edit"))],
                },
            ]
        );
        Assert.Throws<ArgumentException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(filteredArrowFromOp));

        var negativeNthOp = new ScreenshotOperation(
            "bad3.svg",
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("badge", Step: 1) { Targets = [new Selector { AutomationId = "A", Nth = -1 }] }]
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => ScenarioRunner.BuildScreenshotCaptureOptions(negativeNthOp));
    }

    /// <summary>
    /// IScenarioAnnotationWriter default interface method delegates ScenarioScreenshotTargetMap calls to legacy single-target writers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - RecordingAnnotationWriter implementing only the legacy IReadOnlyDictionary overload of IScenarioAnnotationWriter
    /// - ScenarioScreenshotTargetMap containing single-target and arrow entries
    ///
    /// Steps:
    /// - Call IScenarioAnnotationWriter.WriteAsync with the ScenarioScreenshotTargetMap overload
    ///
    /// Expected:
    /// - The legacy WriteAsync method is invoked with matching converted tuple target ids
    /// </remarks>
    [Fact]
    public async Task IScenarioAnnotationWriter_DefaultInterfaceMethod_DelegatesToLegacyWriter()
    {
        IScenarioAnnotationWriter writer = new RecordingAnnotationWriter();
        var shot = new Screenshot("png", 100, 100, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var op = new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg);
        var map = new ScenarioScreenshotTargetMap(
            new Dictionary<int, ScenarioAnnotationTargets>
            {
                [0] = new() { TargetId = "SaveBtn" },
                [1] = new() { FromId = "A", ToId = "B" },
            }
        );

        await writer.WriteAsync(shot, op, "out.svg", "out.graft.json", map, CancellationToken.None);

        var recording = (RecordingAnnotationWriter)writer;
        Assert.True(recording.WasCalled);
        Assert.Equal("SaveBtn", recording.TargetIds![0].TargetId);
        Assert.Equal(("A", "B"), (recording.TargetIds[1].FromId, recording.TargetIds[1].ToId));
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
    /// ScenarioJson parses screenshot theme, string badge labels, calloutStyle variants, and per-annotation style overrides including shorthand padding and numeric fontWeight.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v:1 Scenario JSON screenshot step specifying theme, all four calloutStyle variants, string badge label "7-1", uniform and 4-side padding, and numeric/string font weights
    ///
    /// Steps:
    /// - Parse with ScenarioJson.Parse and inspect ScreenshotOperation.Theme and ScreenshotOperation.Annotations
    ///
    /// Expected:
    /// - Theme fields, calloutStyle, badge label "7-1", normalized fontWeight strings, and both padding forms are populated accurately
    /// </remarks>
    [Fact]
    public void Parse_ScreenshotThemeCalloutVariantsStringBadgeAndStyles_CompilesAllFields()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "screenshot",
                  "path": "out/styled.svg",
                  "format": "svg",
                  "theme": {
                    "accentColor": "#E11D48",
                    "strokeWidth": 3.5,
                    "fontFamily": "Noto Sans JP",
                    "badgeRadius": 16,
                    "cornerRadius": 8,
                    "highlightFillColor": "rgba(225, 29, 72, 0.15)",
                    "calloutStyle": "speech",
                    "calloutBorderColor": "#1E293B",
                    "calloutFontSize": 15,
                    "calloutFontWeight": 600,
                    "calloutPadding": { "top": 6, "right": 12, "bottom": 6, "left": 12 },
                    "badgeFillColor": "#0F172A",
                    "badgeBorderColor": "#F8FAFC",
                    "badgeFontSize": 14,
                    "badgeFontWeight": "bold",
                    "arrowFontSize": 12,
                    "arrowFontWeight": "500"
                  },
                  "annotations": [
                    {
                      "type": "highlight",
                      "automationId": "SaveButton",
                      "style": { "borderColor": "#16A34A", "fillColor": "#16A34A33", "strokeWidth": 4, "cornerRadius": 10 }
                    },
                    {
                      "type": "badge",
                      "automationId": "SaveButton",
                      "label": "7-1",
                      "style": { "fillColor": "#7C3AED", "textColor": "#FFFFFF", "padding": 10, "fontWeight": 800 }
                    },
                    {
                      "type": "callout",
                      "automationId": "SaveButton",
                      "label": "Save changes",
                      "placement": "top",
                      "calloutStyle": "tag",
                      "style": { "textColor": "#111827", "fontSize": 16, "fontWeight": "bold", "padding": { "top": 4, "left": 8 } }
                    },
                    {
                      "type": "callout",
                      "automationId": "SaveButton",
                      "label": "Plain note",
                      "calloutStyle": "plain"
                    },
                    {
                      "type": "arrow",
                      "fromAutomationId": "InputBox",
                      "toAutomationId": "SaveButton",
                      "label": "Next",
                      "style": { "borderColor": "#D97706", "textColor": "#92400E", "fontSize": 14, "fontWeight": "normal" }
                    },
                    {
                      "type": "redact",
                      "automationId": "SecretBox",
                      "mode": "Solid",
                      "style": { "fillColor": "#000000" }
                    }
                  ]
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var op = Assert.IsType<ScreenshotOperation>(scenario.Operations[0]);

        Assert.NotNull(op.Theme);
        Assert.Equal("#E11D48", op.Theme.AccentColor);
        Assert.Equal("rgba(225, 29, 72, 0.15)", op.Theme.HighlightFillColor);
        Assert.Equal("speech", op.Theme.CalloutStyle);
        Assert.Equal("600", op.Theme.CalloutFontWeight);
        Assert.Equal(new ScreenshotPaddingSpec(6, 12, 6, 12), op.Theme.CalloutPadding);
        Assert.Equal("bold", op.Theme.BadgeFontWeight);
        Assert.Equal("500", op.Theme.ArrowFontWeight);

        Assert.NotNull(op.Annotations);
        Assert.Equal(6, op.Annotations.Count);
        Assert.Equal("#16A34A33", op.Annotations[0].Style?.FillColor);
        Assert.Equal(10, op.Annotations[0].Style?.CornerRadius);

        Assert.Null(op.Annotations[1].Step);
        Assert.Equal("7-1", op.Annotations[1].Label);
        Assert.Equal(ScreenshotPaddingSpec.Uniform(10), op.Annotations[1].Style?.Padding);
        Assert.Equal("800", op.Annotations[1].Style?.FontWeight);

        Assert.Equal("tag", op.Annotations[2].CalloutStyle);
        Assert.Equal(new ScreenshotPaddingSpec(4, 0, 0, 8), op.Annotations[2].Style?.Padding);
        Assert.Equal("plain", op.Annotations[3].CalloutStyle);
        Assert.Equal("#D97706", op.Annotations[4].Style?.BorderColor);
        Assert.Equal("#000000", op.Annotations[5].Style?.FillColor);
    }

    /// <summary>
    /// ScenarioJson rejects invalid badge step/label combinations, unknown calloutStyle values, invalid CSS colors, invalid font weights, and negative or unknown padding fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Theory payloads exercising every invalid badge, calloutStyle, theme, and style validation branch
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each invalid JSON payload
    ///
    /// Expected:
    /// - Every payload throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "automationId": "A", "step": 1, "label": "1-a" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "automationId": "A" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "automationId": "A", "label": "   " } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "badge", "automationId": "A", "label": "7\u0007-1" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "automationId": "A", "label": "Hi", "calloutStyle": "bubble" } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "calloutStyle": "speech" } ] } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "accentColor": "red" } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "calloutFontWeight": "heavy" } } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "calloutFontWeight": 99 } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "calloutFontWeight": 901 } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "calloutPadding": -2 } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "calloutPadding": { "top": 4, "extra": 1 } } } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "theme": { "unknownToken": 1 } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "style": { "borderColor": "#12345" } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "style": { "strokeWidth": 0 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "highlight", "automationId": "A", "style": { "cornerRadius": -1 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "automationId": "A", "label": "Hi", "style": { "fontSize": -4 } } ] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "annotations": [ { "type": "callout", "automationId": "A", "label": "Hi", "style": { "fontWeight": 650.5 } } ] } ] }"""
    )]
    public void Parse_InvalidThemeStyleBadgeOrCalloutStyle_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioRunner validates programmatic ScreenshotOperation theme, badge exclusivity, calloutStyle, and per-annotation style before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocument instances containing an invalid theme color, dual badge step+label, invalid calloutStyle, and invalid style fontWeight
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunAsync with a launcher delegate that fails if invoked
    ///
    /// Expected:
    /// - Every invalid scenario throws GraftException with code action.failed without invoking the launcher
    /// </remarks>
    [Fact]
    public async Task RunAsync_ProgrammaticInvalidThemeOrAnnotationStyle_ThrowsBeforeLaunch()
    {
        ScreenshotOperation[] invalidOps =
        [
            new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg)
            {
                Theme = new ScreenshotThemeSpec { AccentColor = "not-a-color" },
            },
            new ScreenshotOperation(
                "out.svg",
                Format: ScreenshotOutputFormat.Svg,
                Annotations: [new ScreenshotAnnotationSpec("badge", Target: Selector.ByAutomationId("Btn"), Label: "1-a", Step: 1)]
            ),
            new ScreenshotOperation(
                "out.svg",
                Format: ScreenshotOutputFormat.Svg,
                Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("Btn")) { CalloutStyle = "speech" }]
            ),
            new ScreenshotOperation(
                "out.svg",
                Format: ScreenshotOutputFormat.Svg,
                Annotations:
                [
                    new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("Btn"), Label: "Save")
                    {
                        Style = new ScreenshotAnnotationStyleSpec { FontWeight = "999" },
                    },
                ]
            ),
        ];

        foreach (var badOp in invalidOps)
        {
            var launched = false;
            var scenario = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("App.exe"), badOp] };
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

    /// <summary>
    /// ScenarioRunner validates programmatic highlight borderPlacement and borderOffsetPx and rejects them on non-highlight annotations before launch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScreenshotOperation instances carrying valid and invalid highlight border settings
    /// - Non-highlight annotations (callout, badge, arrow, redact) carrying borderPlacement or borderOffsetPx
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync with a launcher delegate that records invocation and throws a sentinel InvalidOperationException
    ///
    /// Expected:
    /// - Valid highlight borderPlacement ('center', 'inside', 'outside') and finite non-negative borderOffsetPx pass pre-launch validation and invoke the launcher
    /// - Invalid borderPlacement values, negative or non-finite borderOffsetPx values, and non-highlight annotations with either field throw GraftException (action.failed) before launch
    /// </remarks>
    [Fact]
    public async Task RunAsync_ProgrammaticHighlightBorderValidation_EnforcesPlacementOffsetAndTypeRestriction()
    {
        static ScenarioDocument MakeScenario(ScreenshotAnnotationSpec spec) =>
            new()
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations =
                [
                    new LaunchOperation("App.exe"),
                    new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg, Annotations: [spec]),
                ],
            };

        ScreenshotAnnotationSpec[] validSpecs =
        [
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "center", BorderOffsetPx = 0.0 },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "inside", BorderOffsetPx = 2.5 },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "outside" },
        ];

        foreach (var valid in validSpecs)
        {
            var launched = false;
            var sentinel = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ScenarioRunner.RunAsync(
                    MakeScenario(valid),
                    options: null,
                    (_, _) =>
                    {
                        launched = true;
                        throw new InvalidOperationException("Reached launcher.");
                    }
                )
            );
            Assert.True(launched);
            Assert.Equal("Reached launcher.", sentinel.Message);
        }

        ScreenshotAnnotationSpec[] invalidSpecs =
        [
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "outer" },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "Outside" },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = string.Empty },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderOffsetPx = -0.5 },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderOffsetPx = double.NaN },
            new("highlight", Target: Selector.ByAutomationId("Btn")) { BorderOffsetPx = double.PositiveInfinity },
            new("callout", Target: Selector.ByAutomationId("Btn"), Label: "Hi") { BorderPlacement = "outside" },
            new("callout", Target: Selector.ByAutomationId("Btn"), Label: "Hi") { BorderOffsetPx = 1.0 },
            new("badge", Target: Selector.ByAutomationId("Btn"), Step: 1) { BorderPlacement = "inside" },
            new("badge", Target: Selector.ByAutomationId("Btn"), Label: "1-a") { BorderOffsetPx = 2.0 },
            new("arrow", From: Selector.ByAutomationId("A"), To: Selector.ByAutomationId("B")) { BorderPlacement = "center" },
            new("arrow", From: Selector.ByAutomationId("A"), To: Selector.ByAutomationId("B")) { BorderOffsetPx = 0.0 },
            new("redact", Target: Selector.ByAutomationId("Btn")) { BorderPlacement = "outside" },
            new("redact", Target: Selector.ByAutomationId("Btn")) { BorderOffsetPx = 1.5 },
        ];

        foreach (var invalid in invalidSpecs)
        {
            var launched = false;
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(
                    MakeScenario(invalid),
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
        }
    }

    /// <summary>
    /// Graft.Core remains completely free of SkiaSharp and Graft.Docs assembly dependencies.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.Core assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on typeof(ScreenshotOperation).Assembly
    ///
    /// Expected:
    /// - Neither SkiaSharp nor Graft.Docs appears in referenced assemblies
    /// </remarks>
    [Fact]
    public void GraftCore_HasNoSkiaSharpOrGraftDocsDependency()
    {
        var refs = typeof(ScreenshotOperation).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(refs, r => r.Name is not null && r.Name.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Name is not null && r.Name.Contains("Graft.Docs", StringComparison.OrdinalIgnoreCase));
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
