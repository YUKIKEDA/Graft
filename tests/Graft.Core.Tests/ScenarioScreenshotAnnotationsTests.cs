using Graft.Core.Scenario;
using Graft.Protocol;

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
}
