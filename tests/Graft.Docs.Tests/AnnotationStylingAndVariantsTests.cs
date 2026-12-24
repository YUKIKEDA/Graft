using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Docs.Tests;

public sealed class AnnotationStylingAndVariantsTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";

    /// <summary>
    /// Badges with 1-2 fitting text elements render as circles while 3+ characters and wide CJK strings auto-expand into horizontal pills without clipping.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 800x600 screenshot with bounds for "save"
    /// - Integer step badges (1, 99), 1-char CJK badge ("次"), 3-char sub-numbered badges ("7-1", "100"), and 2-char wide CJK badge ("完了")
    ///
    /// Steps:
    /// - Render SVG for each badge and inspect the emitted shape element inside the badge group
    ///
    /// Expected:
    /// - "1", "99", and "次" emit a circle with r=14
    /// - "7-1", "100", and "完了" emit a rounded rect pill with height=28, rx=ry=14, and width strictly greater than 28
    /// - Overriding AnnotationStyle.Padding expands pill width further
    /// </remarks>
    [Fact]
    public void Badges_CircleVsPillGeometry_ExpandsCleanlyForMultiCharAndWideCjk()
    {
        var shot = CreateSampleScreenshot();

        // Short fitting labels stay circular.
        foreach (var label in new[] { "1", "99", "次" })
        {
            var doc = XDocument.Parse(shot.Annotate().Badge("save", label).ToSvg());
            var group = doc.Descendants(SvgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge");
            var circle = group.Element(SvgNs + "circle");
            Assert.NotNull(circle);
            Assert.Null(group.Element(SvgNs + "rect"));
            Assert.Equal("14", circle.Attribute("r")?.Value);
            Assert.Equal(label, group.Element(SvgNs + "text")?.Value);
        }

        // Deliberate non-ASCII Japanese badge ("完了") to verify wide CJK pill auto-expansion.
        foreach (var pillLabel in new[] { "7-1", "1-a", "100", "完了" })
        {
            var doc = XDocument.Parse(shot.Annotate().Badge("save", pillLabel).ToSvg());
            var group = doc.Descendants(SvgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge");
            Assert.Null(group.Element(SvgNs + "circle"));
            var rect = group.Element(SvgNs + "rect");
            Assert.NotNull(rect);
            var width = double.Parse(rect.Attribute("width")!.Value, CultureInfo.InvariantCulture);
            var height = double.Parse(rect.Attribute("height")!.Value, CultureInfo.InvariantCulture);
            Assert.Equal(28.0, height);
            Assert.True(width > 28.0, $"Expected pill width > 28 for '{pillLabel}', got {width}.");
            Assert.Equal("14", rect.Attribute("rx")?.Value);
            Assert.Equal("14", rect.Attribute("ry")?.Value);
            Assert.Equal(pillLabel, group.Element(SvgNs + "text")?.Value);
        }

        var defaultPill = XDocument
            .Parse(shot.Annotate().Badge("save", "7-1").ToSvg())
            .Descendants(SvgNs + "g")
            .Single(g => g.Attribute("data-graft-annotation")?.Value == "badge")
            .Element(SvgNs + "rect")!;
        var widePadPill = XDocument
            .Parse(shot.Annotate().Badge("save", "7-1", new AnnotationStyle { Padding = AnnotationPadding.Uniform(18) }).ToSvg())
            .Descendants(SvgNs + "g")
            .Single(g => g.Attribute("data-graft-annotation")?.Value == "badge")
            .Element(SvgNs + "rect")!;

        Assert.True(
            double.Parse(widePadPill.Attribute("width")!.Value, CultureInfo.InvariantCulture)
                > double.Parse(defaultPill.Attribute("width")!.Value, CultureInfo.InvariantCulture)
        );
    }

    /// <summary>
    /// Badge validation rejects empty, whitespace, control-character, dual step+label, and missing step/label specifications.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample Screenshot with bounds for "save"
    ///
    /// Steps:
    /// - Invoke AnnotatedScreenshotBuilder.Badge and SessionScreenshotAnnotator.Badge with empty, whitespace, and control-char labels
    /// - Render directly constructed AnnotatedScreenshot instances with both step+label and with neither
    ///
    /// Expected:
    /// - Every invalid badge throws ArgumentException
    /// </remarks>
    [Fact]
    public void Badges_InvalidStepOrLabel_ThrowsArgumentException()
    {
        var shot = CreateSampleScreenshot();
        var annotator = new SessionScreenshotAnnotator();

        foreach (var badLabel in new[] { string.Empty, "   ", "7\0-1", "7\n-1", "7\u0007-1" })
        {
            Assert.Throws<ArgumentException>(() => shot.Annotate().Badge("save", badLabel));
            Assert.Throws<ArgumentException>(() => annotator.Badge("save", badLabel));
            Assert.Throws<ArgumentException>(() => annotator.Badge(Selector.ByAutomationId("save"), badLabel));
        }

        var bounds = new[]
        {
            new SidecarBounds
            {
                Id = "save",
                X = 200,
                Y = 200,
                Width = 100,
                Height = 36,
            },
        };

        var bothSpec = new AnnotatedScreenshot(
            shot,
            bounds,
            [
                new AnnotationSpec
                {
                    Type = AnnotationSpec.BadgeType,
                    TargetId = "save",
                    Step = 1,
                    Label = "1-a",
                },
            ]
        );
        Assert.Throws<ArgumentException>(() => bothSpec.ToSvg());

        var neitherSpec = new AnnotatedScreenshot(shot, bounds, [new AnnotationSpec { Type = AnnotationSpec.BadgeType, TargetId = "save" }]);
        Assert.Throws<ArgumentException>(() => neitherSpec.ToSvg());
    }

    /// <summary>
    /// SvgRenderer renders all four CalloutStyle variants (Leader, Speech, Tag, Plain) with expected SVG elements, continuous paths, and theme/per-annotation precedence.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample Screenshot with centered target "save"
    /// - Callouts configured across Leader, Speech (all four sides), Tag (all four sides), and Plain
    ///
    /// Steps:
    /// - Render SVG for each CalloutStyle variant and inspect emitted leader lines, paths, rects, and data-graft-callout-style attributes
    ///
    /// Expected:
    /// - Leader emits both a callout-leader line and a callout rect
    /// - Speech and Tag emit a single closed path ending in Z with no callout-leader line, and Tag is more compact than Leader
    /// - Plain emits a callout rect with no callout-leader line and no path
    /// - Per-annotation CalloutStyle overrides AnnotationTheme.CalloutStyle
    /// </remarks>
    [Fact]
    public void CalloutStyles_AllFourVariants_EmitExpectedSvgElementsAndPrecedence()
    {
        var shot = CreateSampleScreenshot();

        var leaderDoc = XDocument.Parse(shot.Annotate().Callout("save", "Save", CalloutPlacement.Top, CalloutStyle.Leader).ToSvg());
        Assert.Single(leaderDoc.Descendants(SvgNs + "line"), e => e.Attribute("data-graft-annotation")?.Value == "callout-leader");
        var leaderRect = leaderDoc.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
        Assert.Equal("leader", leaderRect.Attribute("data-graft-callout-style")?.Value);

        foreach (var placement in new[] { CalloutPlacement.Top, CalloutPlacement.Bottom, CalloutPlacement.Left, CalloutPlacement.Right })
        {
            var speechDoc = XDocument.Parse(shot.Annotate().Callout("save", "Save changes", placement, CalloutStyle.Speech).ToSvg());
            Assert.DoesNotContain(speechDoc.Descendants(SvgNs + "line"), e => e.Attribute("data-graft-annotation")?.Value == "callout-leader");
            var speechPath = speechDoc.Descendants(SvgNs + "path").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
            Assert.Equal("speech", speechPath.Attribute("data-graft-callout-style")?.Value);
            var d = speechPath.Attribute("d")!.Value;
            Assert.StartsWith("M", d, StringComparison.Ordinal);
            Assert.EndsWith("Z", d, StringComparison.Ordinal);

            var tagDoc = XDocument.Parse(shot.Annotate().Callout("save", "OK", placement, CalloutStyle.Tag).ToSvg());
            Assert.DoesNotContain(tagDoc.Descendants(SvgNs + "line"), e => e.Attribute("data-graft-annotation")?.Value == "callout-leader");
            var tagPath = tagDoc.Descendants(SvgNs + "path").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
            Assert.Equal("tag", tagPath.Attribute("data-graft-callout-style")?.Value);
            Assert.EndsWith("Z", tagPath.Attribute("d")!.Value, StringComparison.Ordinal);
        }

        // Tag uses compact default padding (4, 8, 4, 8) compared to Leader (8, 10, 8, 10).
        var leaderSize = CalloutLayoutEngine.EstimateBubbleSize("OK", 14.0, AnnotationStyleResolver.DefaultCalloutPadding, 400, CalloutStyle.Leader);
        var tagSize = CalloutLayoutEngine.EstimateBubbleSize("OK", 14.0, AnnotationStyleResolver.DefaultTagCalloutPadding, 400, CalloutStyle.Tag);
        Assert.True(tagSize.Width < leaderSize.Width);
        Assert.True(tagSize.Height < leaderSize.Height);

        var plainDoc = XDocument.Parse(shot.Annotate().Callout("save", "Note", CalloutPlacement.Top, CalloutStyle.Plain).ToSvg());
        Assert.DoesNotContain(plainDoc.Descendants(SvgNs + "line"), e => e.Attribute("data-graft-annotation")?.Value == "callout-leader");
        Assert.DoesNotContain(plainDoc.Descendants(SvgNs + "path"), e => e.Attribute("data-graft-annotation")?.Value == "callout");
        var plainRect = plainDoc.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
        Assert.Equal("plain", plainRect.Attribute("data-graft-callout-style")?.Value);

        // Theme default CalloutStyle applies unless overridden per-annotation.
        var speechTheme = new AnnotationTheme { CalloutStyle = CalloutStyle.Speech };
        var precedenceDoc = XDocument.Parse(
            shot.Annotate(speechTheme)
                .Callout("save", "From theme", CalloutPlacement.Top)
                .Callout("token", "Override plain", CalloutPlacement.Bottom, CalloutStyle.Plain)
                .ToSvg()
        );
        Assert.Single(precedenceDoc.Descendants(SvgNs + "path"), e => e.Attribute("data-graft-callout-style")?.Value == "speech");
        Assert.Single(precedenceDoc.Descendants(SvgNs + "rect"), e => e.Attribute("data-graft-callout-style")?.Value == "plain");
    }

    /// <summary>
    /// Theme tokens and per-annotation AnnotationStyle overrides follow documented precedence across highlights, callouts, badges, arrows, and redactions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Custom AnnotationTheme setting highlight fill, callout border/font/weight/padding, badge colors/weight, and arrow font/weight
    /// - Per-annotation AnnotationStyle overrides on each annotation type
    ///
    /// Steps:
    /// - Render SVG and inspect fill, fill-opacity, stroke, stroke-width, rx, font-size, font-weight, and arrow marker definitions
    ///
    /// Expected:
    /// - Per-annotation styles override annotation-specific theme tokens which override generic theme tokens
    /// - Highlight translucent rgba fill emits fill and fill-opacity
    /// - Custom arrow border color generates a dedicated matching SVG marker in defs
    /// </remarks>
    [Fact]
    public void StylingPrecedence_ThemeAndPerAnnotationOverrides_ApplyAcrossAllAnnotationTypes()
    {
        var shot = CreateSampleScreenshot();
        var theme = new AnnotationTheme
        {
            AccentColor = "#2563EB",
            HighlightFillColor = "rgba(37, 99, 235, 0.2)",
            CalloutBorderColor = "#475569",
            CalloutFontSize = 15,
            CalloutFontWeight = "600",
            BadgeFillColor = "#0F172A",
            BadgeBorderColor = "#E2E8F0",
            BadgeFontWeight = "normal",
            ArrowFontSize = 12,
            ArrowFontWeight = "500",
        };

        var svg = shot.Annotate(theme)
            .Highlight("token")
            .Highlight(
                "save",
                new AnnotationStyle
                {
                    BorderColor = "#16A34A",
                    FillColor = "rgba(22, 163, 74, 0.35)",
                    StrokeWidth = 5,
                    CornerRadius = 12,
                }
            )
            .Callout(
                "save",
                "Styled",
                CalloutPlacement.Top,
                CalloutStyle.Plain,
                new AnnotationStyle
                {
                    BorderColor = "#DC2626",
                    FillColor = "#FEF2F2",
                    TextColor = "#991B1B",
                    StrokeWidth = 2.5,
                    FontSize = 18,
                    FontWeight = "bold",
                    Padding = new AnnotationPadding(12, 20, 12, 20),
                    CornerRadius = 2,
                }
            )
            .Badge(
                "save",
                "7-1",
                new AnnotationStyle
                {
                    FillColor = "#7C3AED",
                    BorderColor = "#FDE047",
                    TextColor = "#FFFFFF",
                    StrokeWidth = 3,
                    FontSize = 16,
                    FontWeight = "800",
                }
            )
            .Arrow(
                "token",
                "save",
                "Flow",
                new AnnotationStyle
                {
                    BorderColor = "#EA580C",
                    TextColor = "#9A3412",
                    StrokeWidth = 4,
                    FontSize = 15,
                    FontWeight = "700",
                }
            )
            .Redact("token", RedactionMode.Solid, new AnnotationStyle { FillColor = "#111827" })
            .ToSvg();

        var doc = XDocument.Parse(svg);

        var tokenHighlight = doc.Descendants(SvgNs + "rect")
            .Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight" && e.Attribute("data-graft-target")?.Value == "token");
        Assert.Equal("rgb(37, 99, 235)", tokenHighlight.Attribute("fill")?.Value);
        Assert.Equal("0.2", tokenHighlight.Attribute("fill-opacity")?.Value);

        var saveHighlight = doc.Descendants(SvgNs + "rect")
            .Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight" && e.Attribute("data-graft-target")?.Value == "save");
        Assert.Equal("#16A34A", saveHighlight.Attribute("stroke")?.Value);
        Assert.Equal("rgb(22, 163, 74)", saveHighlight.Attribute("fill")?.Value);
        Assert.Equal("0.35", saveHighlight.Attribute("fill-opacity")?.Value);
        Assert.Equal("5", saveHighlight.Attribute("stroke-width")?.Value);
        Assert.Equal("12", saveHighlight.Attribute("rx")?.Value);

        var calloutRect = doc.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
        Assert.Equal("#DC2626", calloutRect.Attribute("stroke")?.Value);
        Assert.Equal("#FEF2F2", calloutRect.Attribute("fill")?.Value);
        Assert.Equal("2.5", calloutRect.Attribute("stroke-width")?.Value);
        Assert.Equal("2", calloutRect.Attribute("rx")?.Value);

        var calloutText = doc.Descendants(SvgNs + "text").Single(e => e.Value == "Styled");
        Assert.Equal("#991B1B", calloutText.Attribute("fill")?.Value);
        Assert.Equal("18", calloutText.Attribute("font-size")?.Value);
        Assert.Equal("bold", calloutText.Attribute("font-weight")?.Value);

        var badgeGroup = doc.Descendants(SvgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge");
        var badgeRect = badgeGroup.Element(SvgNs + "rect")!;
        Assert.Equal("#7C3AED", badgeRect.Attribute("fill")?.Value);
        Assert.Equal("#FDE047", badgeRect.Attribute("stroke")?.Value);
        Assert.Equal("3", badgeRect.Attribute("stroke-width")?.Value);
        var badgeText = badgeGroup.Element(SvgNs + "text")!;
        Assert.Equal("16", badgeText.Attribute("font-size")?.Value);
        Assert.Equal("800", badgeText.Attribute("font-weight")?.Value);

        var arrowLine = doc.Descendants(SvgNs + "line").Single(e => e.Attribute("data-graft-annotation")?.Value == "arrow");
        Assert.Equal("#EA580C", arrowLine.Attribute("stroke")?.Value);
        Assert.Equal("4", arrowLine.Attribute("stroke-width")?.Value);
        var markerUrl = arrowLine.Attribute("marker-end")?.Value;
        Assert.NotNull(markerUrl);
        var markerId = markerUrl["url(#".Length..^1];
        var marker = doc.Descendants(SvgNs + "marker").Single(m => m.Attribute("id")?.Value == markerId);
        Assert.Equal("#EA580C", marker.Element(SvgNs + "path")?.Attribute("fill")?.Value);

        var arrowText = doc.Descendants(SvgNs + "text").Single(e => e.Value == "Flow");
        Assert.Equal("#9A3412", arrowText.Attribute("fill")?.Value);
        Assert.Equal("15", arrowText.Attribute("font-size")?.Value);
        Assert.Equal("700", arrowText.Attribute("font-weight")?.Value);

        var redactRect = doc.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "redact");
        Assert.Equal("#111827", redactRect.Attribute("fill")?.Value);
    }

    /// <summary>
    /// AnnotationPadding, AnnotationColorParser, and FontWeight validation reject invalid values consistently.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid padding values (negative, NaN, Infinity), invalid CSS colors, and invalid font weights
    ///
    /// Steps:
    /// - Construct invalid AnnotationPadding values and render SVG with invalid colors and font weights
    ///
    /// Expected:
    /// - AnnotationPadding throws ArgumentOutOfRangeException
    /// - Invalid colors and font weights throw ArgumentException
    /// - Supported "transparent" and "none" keywords succeed cleanly
    /// </remarks>
    [Fact]
    public void Validation_InvalidPaddingColorsAndFontWeights_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AnnotationPadding.Uniform(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnnotationPadding.Uniform(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnnotationPadding(0, double.PositiveInfinity, 0, 0));

        var shot = CreateSampleScreenshot();
        foreach (var badColor in new[] { "red", "#12345", "#GGGGGG", "hsl(0, 100%, 50%)", "rgba(1, 2, 3, 1.5)" })
        {
            Assert.Throws<ArgumentException>(() => shot.Annotate().Highlight("save", new AnnotationStyle { BorderColor = badColor }).ToSvg());
        }

        foreach (var badWeight in new[] { "bolder", "lighter", "99", "901", "0700", string.Empty, "  " })
        {
            Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { CalloutFontWeight = badWeight }).ToSvg());
            Assert.Throws<ArgumentException>(() =>
                shot.Annotate().Callout("save", "Hi", CalloutPlacement.Top, null, new AnnotationStyle { FontWeight = badWeight }).ToSvg()
            );
        }

        // "transparent" and "none" are accepted and emit SVG fill="none".
        var transparentSvg = XDocument.Parse(shot.Annotate().Highlight("save", new AnnotationStyle { FillColor = "transparent" }).ToSvg());
        var hl = transparentSvg.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal("none", hl.Attribute("fill")?.Value);
    }

    /// <summary>
    /// SidecarJson preserves default v:1 output without extra keys and round-trips additive theme, calloutStyle, badge label, and per-annotation style fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Default AnnotatedScreenshot and richly styled AnnotatedScreenshot with string badge, speech callout, custom padding, and numeric fontWeight
    ///
    /// Steps:
    /// - Serialize default theme to JSON and confirm none of the additive nullable keys appear
    /// - Serialize and deserialize the richly styled document through SidecarJson
    /// - Deserialize shorthand numeric padding and integer fontWeight in sidecar JSON
    /// - Deserialize invalid sidecar styling payloads
    ///
    /// Expected:
    /// - Default sidecar omits all new nullable theme fields
    /// - Rich sidecar round-trips every additive field with V == 1
    /// - Shorthand numeric padding and integer fontWeight deserialize into normalized domain values
    /// - Invalid calloutStyle, fontWeight, padding, and dual badge step+label throw InvalidDataException
    /// </remarks>
    [Fact]
    public void SidecarJson_AdditiveStylingAndBadgeLabels_RoundTripAndValidate()
    {
        var shot = CreateSampleScreenshot();
        var defaultJson = shot.Annotate().Highlight("save").ToSidecarJson();
        using (var raw = JsonDocument.Parse(defaultJson))
        {
            var themeEl = raw.RootElement.GetProperty("theme");
            Assert.False(themeEl.TryGetProperty("calloutStyle", out _));
            Assert.False(themeEl.TryGetProperty("highlightFillColor", out _));
            Assert.False(themeEl.TryGetProperty("calloutPadding", out _));
        }

        var richTheme = new AnnotationTheme
        {
            HighlightFillColor = "rgba(37, 99, 235, 0.15)",
            CalloutStyle = CalloutStyle.Speech,
            CalloutFontSize = 15,
            CalloutFontWeight = "600",
            CalloutPadding = new AnnotationPadding(6, 12, 6, 12),
            BadgeFillColor = "#7C3AED",
            BadgeFontWeight = "bold",
            ArrowFontWeight = "normal",
        };
        var richJson = shot.Annotate(richTheme)
            .Badge("save", "7-1", new AnnotationStyle { Padding = AnnotationPadding.Uniform(10), FontWeight = "800" })
            .Callout("save", "Save", CalloutPlacement.Top, CalloutStyle.Tag, new AnnotationStyle { BorderColor = "#DC2626" })
            .ToSidecarJson();

        var parsed = SidecarJson.Deserialize(richJson);
        Assert.Equal(SidecarDocument.CurrentVersion, parsed.V);
        Assert.Equal(CalloutStyle.Speech, parsed.Theme.CalloutStyle);
        Assert.Equal("600", parsed.Theme.CalloutFontWeight);
        Assert.Equal(new AnnotationPadding(6, 12, 6, 12), parsed.Theme.CalloutPadding);
        Assert.Equal("7-1", parsed.Annotations[0].Label);
        Assert.Null(parsed.Annotations[0].Step);
        Assert.Equal(AnnotationPadding.Uniform(10), parsed.Annotations[0].Style?.Padding);
        Assert.Equal("800", parsed.Annotations[0].Style?.FontWeight);
        Assert.Equal("tag", parsed.Annotations[1].CalloutStyle);
        Assert.Equal("#DC2626", parsed.Annotations[1].Style?.BorderColor);

        // Shorthand numeric padding and integer fontWeight deserialize cleanly.
        const string shorthandSidecar = """
            {
              "v": 1,
              "image": { "path": "a.png", "format": "png", "pixelWidth": 100, "pixelHeight": 100 },
              "theme": { "calloutStyle": "plain", "calloutPadding": 8, "calloutFontWeight": 500 },
              "annotations": [
                { "type": "badge", "targetId": "save", "label": "1-a", "style": { "fontWeight": 700, "padding": { "left": 6, "right": 6 } } }
              ]
            }
            """;
        var parsedShorthand = SidecarJson.Deserialize(shorthandSidecar);
        Assert.Equal(CalloutStyle.Plain, parsedShorthand.Theme.CalloutStyle);
        Assert.Equal(AnnotationPadding.Uniform(8), parsedShorthand.Theme.CalloutPadding);
        Assert.Equal("500", parsedShorthand.Theme.CalloutFontWeight);
        Assert.Equal("700", parsedShorthand.Annotations[0].Style?.FontWeight);
        Assert.Equal(new AnnotationPadding(0, 6, 0, 6), parsedShorthand.Annotations[0].Style?.Padding);

        string[] invalidSidecars =
        [
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"calloutStyle":"bubble"}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"calloutFontWeight":999}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"calloutPadding":-1}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"callout","targetId":"a","label":"x","calloutStyle":"unknown"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"badge","targetId":"a","step":1,"label":"1-a"}]}""",
        ];
        foreach (var bad in invalidSidecars)
        {
            Assert.Throws<InvalidDataException>(() => SidecarJson.Deserialize(bad));
        }
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter applies ScreenshotThemeSpec, string badge labels, calloutStyle, and per-annotation style when writing SVG and sidecar JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot with bounds for SaveButton
    /// - ScreenshotOperation with Theme, string badge "7-1", speech callout, and highlight fill style
    ///
    /// Steps:
    /// - Write SVG and sidecar JSON via DocsScenarioAnnotationWriter.WriteAsync
    ///
    /// Expected:
    /// - SVG contains a pill rect for badge "7-1", a speech callout path, and highlight fill-opacity
    /// - Sidecar JSON preserves theme overrides, calloutStyle, badge label, and annotation styles
    /// </remarks>
    [Fact]
    public async Task DocsScenarioAnnotationWriter_ThemeCalloutVariantsAndBadgeLabel_WritesStyledSvgAndSidecar()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "graft-docs-style-writer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var shot = CreateSampleScreenshot();
            var svgPath = Path.Combine(tempDir, "styled.svg");
            var sidecarPath = Path.Combine(tempDir, "styled.graft.json");
            var op = new ScreenshotOperation(
                svgPath,
                Format: ScreenshotOutputFormat.Svg,
                SidecarPath: sidecarPath,
                Annotations:
                [
                    new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("save"))
                    {
                        Style = new ScreenshotAnnotationStyleSpec { FillColor = "rgba(255, 0, 0, 0.25)", BorderColor = "#DC2626" },
                    },
                    new ScreenshotAnnotationSpec("badge", Target: Selector.ByAutomationId("save"), Label: "7-1"),
                    new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("save"), Label: "Save now", Placement: "top")
                    {
                        CalloutStyle = "speech",
                        Style = new ScreenshotAnnotationStyleSpec { FontWeight = "600" },
                    },
                ]
            )
            {
                Theme = new ScreenshotThemeSpec { AccentColor = "#0EA5E9", CalloutStyle = "plain" },
            };
            var targetIds = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)>
            {
                [0] = ("save", null, null),
                [1] = ("save", null, null),
                [2] = ("save", null, null),
            };

            await new DocsScenarioAnnotationWriter().WriteAsync(shot, op, svgPath, sidecarPath, targetIds, CancellationToken.None);

            var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
            var badgeGroup = svgDoc.Descendants(SvgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge");
            Assert.NotNull(badgeGroup.Element(SvgNs + "rect"));
            Assert.Equal("7-1", badgeGroup.Element(SvgNs + "text")?.Value);

            var speechPath = svgDoc.Descendants(SvgNs + "path").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
            Assert.Equal("speech", speechPath.Attribute("data-graft-callout-style")?.Value);

            var hlRect = svgDoc.Descendants(SvgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
            Assert.Equal("0.25", hlRect.Attribute("fill-opacity")?.Value);

            var sidecar = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal("#0EA5E9", sidecar.Theme.AccentColor);
            Assert.Equal(CalloutStyle.Plain, sidecar.Theme.CalloutStyle);
            Assert.Equal("7-1", sidecar.Annotations[1].Label);
            Assert.Equal("speech", sidecar.Annotations[2].CalloutStyle);
            Assert.Equal("600", sidecar.Annotations[2].Style?.FontWeight);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// ComputeLayout sizes pill badges, styled callouts, and tag pointer clearances using #408 style resolution so strict placement stays collision-free.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 420x260 screenshot with a target box and obstacles near its top edge
    /// - Pill badge "7-1" with wide padding, a Tag callout, and a large-font padded callout
    ///
    /// Steps:
    /// - Compute layout via CalloutLayoutEngine.ComputeLayout under Strict mode
    /// - Verify pill badge dimensions, tag pointer clearance, and zero overlap between all placed annotations and obstacles
    ///
    /// Expected:
    /// - Pill badge sets IsPill=true with width strictly greater than height and matches SVG rect coordinates
    /// - Tag callout pointer footprint does not overlap obstacles or the pill badge
    /// - Styled callout footprint reflects custom font size and padding
    /// </remarks>
    [Fact]
    public void ComputeLayout_StyledPillBadgeAndTagCallout_AvoidsObstaclesUsingActualFootprints()
    {
        var shot = new Screenshot(
            "png",
            420,
            260,
            MinimalPng,
            pixelWidth: 420,
            pixelHeight: 260,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 160,
                    Y = 120,
                    Width = 100,
                    Height = 36,
                },
            ],
            obstacles:
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "TopObstacle",
                    X = 160,
                    Y = 108,
                    Width = 100,
                    Height = 10,
                },
            ]
        );

        var largeStyle = new AnnotationStyle
        {
            FontSize = 20,
            Padding = new AnnotationPadding(12, 18, 12, 18),
            StrokeWidth = 4,
        };
        var doc = shot.Annotate()
            .Badge("save", "7-1", new AnnotationStyle { Padding = AnnotationPadding.Uniform(12) })
            .Callout("save", "OK", CalloutPlacement.Top, CalloutStyle.Tag)
            .Callout("save", "Styled", CalloutPlacement.Auto, CalloutStyle.Plain, largeStyle)
            .Build();

        var plan = CalloutLayoutEngine.ComputeLayout(doc);
        var badge = plan.Badges[0];
        var tagCallout = plan.Callouts[1];
        var largeCallout = plan.Callouts[2];

        Assert.True(badge.IsPill);
        Assert.True(badge.Bounds.Width > badge.Bounds.Height);
        Assert.Equal(0, badge.Bounds.OverlapArea(new PixelRect(160, 120, 100, 36)));
        Assert.Equal(0, badge.Bounds.OverlapArea(new PixelRect(160, 108, 100, 10)));

        var tagWithPointer = new PixelRect(
            tagCallout.Bubble.X,
            tagCallout.Bubble.Y,
            tagCallout.Bubble.Width,
            tagCallout.Bubble.Height + CalloutPathGeometry.TagPointerHeight
        );
        Assert.Equal(0, tagWithPointer.OverlapArea(new PixelRect(160, 108, 100, 10)));
        Assert.Equal(0, tagWithPointer.OverlapArea(badge.Bounds));

        var expectedLarge = CalloutLayoutEngine.EstimateBubbleSize("Styled", 20, largeStyle.Padding!.Value, 400, CalloutStyle.Plain);
        Assert.InRange(Math.Abs(largeCallout.Bubble.Width - expectedLarge.Width), 0, 0.01);
        Assert.InRange(Math.Abs(largeCallout.Bubble.Height - expectedLarge.Height), 0, 0.01);
        Assert.Equal(0, largeCallout.Bubble.OverlapArea(badge.Bounds));
        Assert.Equal(0, largeCallout.Bubble.OverlapArea(tagWithPointer));

        var svg = XDocument.Parse(doc.ToSvg());
        var svgBadgeRect = svg.Descendants(SvgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge").Element(SvgNs + "rect")!;
        Assert.InRange(Math.Abs(double.Parse(svgBadgeRect.Attribute("x")!.Value, CultureInfo.InvariantCulture) - badge.Bounds.X), 0, 0.02);
        Assert.InRange(Math.Abs(double.Parse(svgBadgeRect.Attribute("width")!.Value, CultureInfo.InvariantCulture) - badge.Bounds.Width), 0, 0.02);
    }

    private static Screenshot CreateSampleScreenshot() =>
        new(
            "png",
            800,
            600,
            MinimalPng,
            pixelWidth: 800,
            pixelHeight: 600,
            dpiX: 144,
            dpiY: 144,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "token",
                    AutomationId = "ApiTokenBox",
                    X = 40,
                    Y = 60,
                    Width = 220,
                    Height = 32,
                },
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 320,
                    Y = 260,
                    Width = 120,
                    Height = 36,
                },
            ]
        );
}
