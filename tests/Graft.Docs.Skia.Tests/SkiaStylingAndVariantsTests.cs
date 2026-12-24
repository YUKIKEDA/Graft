using Graft.Core;
using Graft.Docs;
using Graft.Protocol.Messages;
using SkiaSharp;

namespace Graft.Docs.Skia.Tests;

public sealed class SkiaStylingAndVariantsTests
{
    /// <summary>
    /// RenderPng draws all four CalloutStyle variants (Leader, Speech, Tag, Plain) with pixel parity matching SvgRenderer geometry.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 360x240 solid white PNG with target box centered at (130, 120, 100, 36)
    /// - Bright red border (#FF0000) and solid yellow fill (#FFFF00) for unambiguous pixel inspection
    ///
    /// Steps:
    /// - Render baked PNGs for Leader, Speech, Tag, and Plain placed above the target (CalloutPlacement.Top)
    /// - Sample pixels in the gap between the bubble bottom edge and target top edge, plus along the speech bubble base midpoint
    ///
    /// Expected:
    /// - Plain leaves the gap between bubble and target pure white (no leader or tail)
    /// - Leader draws a red leader line at the horizontal center of the gap
    /// - Speech fills the continuous tail interior yellow with no red interior seam across the bubble-tail base
    /// - Tag draws a 6px yellow/red pointer directly beneath the compact bubble touching target top edge
    /// </remarks>
    [Fact]
    public void RenderPng_CalloutStyleVariants_RenderDistinctContinuousGeometryWithoutSeam()
    {
        var shot = CreateWhiteScreenshot(360, 240, ("target", 130, 120, 100, 36));
        var renderer = new SkiaAnnotationRenderer();
        var style = new AnnotationStyle
        {
            BorderColor = "#FF0000",
            FillColor = "#FFFF00",
            TextColor = "#000000",
            StrokeWidth = 2.0,
        };

        // Plain: no leader line or tail between bubble and target.
        using (
            var plainBmp = SKBitmap.Decode(
                renderer.RenderPng(shot.Annotate().Callout("target", "Save", CalloutPlacement.Top, CalloutStyle.Plain, style).Build())
            )
        )
        {
            Assert.NotNull(plainBmp);
            var gapPixel = plainBmp.GetPixel(180, 117);
            Assert.True(gapPixel.Red > 240 && gapPixel.Green > 240 && gapPixel.Blue > 240, $"Expected white gap for Plain, got {gapPixel}.");
        }

        // Leader: red leader line crosses the gap center at x=180.
        using (
            var leaderBmp = SKBitmap.Decode(
                renderer.RenderPng(shot.Annotate().Callout("target", "Save", CalloutPlacement.Top, CalloutStyle.Leader, style).Build())
            )
        )
        {
            Assert.NotNull(leaderBmp);
            var linePixel = leaderBmp.GetPixel(180, 114);
            Assert.True(linePixel.Red > 180 && linePixel.Green < 80 && linePixel.Blue < 80, $"Expected red leader line, got {linePixel}.");
        }

        // Speech: single continuous contour with yellow fill across the bubble-tail join (y = bubbleBottom = 108) and inside tail (y = 112).
        using (
            var speechBmp = SKBitmap.Decode(
                renderer.RenderPng(shot.Annotate().Callout("target", "Save", CalloutPlacement.Top, CalloutStyle.Speech, style).Build())
            )
        )
        {
            Assert.NotNull(speechBmp);
            var joinPixel = speechBmp.GetPixel(180, 108);
            Assert.True(
                joinPixel.Red > 200 && joinPixel.Green > 200 && joinPixel.Blue < 60,
                $"Expected seam-free yellow fill across Speech tail base, got {joinPixel}."
            );
            var tailInterior = speechBmp.GetPixel(180, 112);
            Assert.True(
                tailInterior.Red > 200 && tailInterior.Green > 200 && tailInterior.Blue < 60,
                $"Expected yellow interior inside Speech tail, got {tailInterior}."
            );
        }

        // Tag: compact bubble 6px above target with 6px directional pointer touching y=120.
        using (
            var tagBmp = SKBitmap.Decode(
                renderer.RenderPng(shot.Annotate().Callout("target", "OK", CalloutPlacement.Top, CalloutStyle.Tag, style).Build())
            )
        )
        {
            Assert.NotNull(tagBmp);
            var pointerInterior = tagBmp.GetPixel(180, 116);
            Assert.True(
                pointerInterior.Red > 200 && pointerInterior.Green > 180 && pointerInterior.Blue < 80,
                $"Expected yellow/red Tag pointer at (180, 116), got {pointerInterior}."
            );
        }
    }

    /// <summary>
    /// RenderPng draws circular badges for short steps and horizontal pill badges for sub-numbered and wide CJK labels matching BadgeGeometry bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x180 solid white PNG with target box at (120, 80, 80, 36)
    /// - Bright blue fill (#0000FF) on badges for "1", "7-1", and wide CJK "完了"
    ///
    /// Steps:
    /// - Render baked PNGs for "1", "7-1", and "完了"
    /// - Sample pixels outside the circle radius (cx + 18, cy)
    ///
    /// Expected:
    /// - Circle badge "1" leaves (cx + 20, cy) white (outside radius 14 + stroke)
    /// - Pill badges "7-1" and "完了" paint blue pill fill at (cx + 18, cy)
    /// </remarks>
    [Fact]
    public void RenderPng_CircleVsPillBadges_ExpandsHorizontallyForStringAndCjkLabels()
    {
        var shot = CreateWhiteScreenshot(320, 180, ("target", 120, 80, 80, 36));
        var renderer = new SkiaAnnotationRenderer();
        var badgeStyle = new AnnotationStyle
        {
            FillColor = "#0000FF",
            BorderColor = "#0000FF",
            TextColor = "#FFFFFF",
        };

        var circleDoc = shot.Annotate().NumberedStep("target", 1, badgeStyle).Build();
        var circleBadge = CalloutLayoutEngine.ComputeLayout(circleDoc).Badges[0];
        using (var circleBmp = SKBitmap.Decode(renderer.RenderPng(circleDoc)))
        {
            Assert.NotNull(circleBmp);
            var outsideCircle = circleBmp.GetPixel((int)Math.Round(circleBadge.CenterX) + 20, (int)Math.Round(circleBadge.CenterY));
            Assert.True(
                outsideCircle.Red > 240 && outsideCircle.Green > 240 && outsideCircle.Blue > 240,
                $"Expected white outside circle, got {outsideCircle}."
            );
        }

        // Deliberate non-ASCII Japanese badge ("完了") to verify wide CJK pill rendering in SkiaSharp.
        foreach (var pillLabel in new[] { "7-1", "完了" })
        {
            var pillDoc = shot.Annotate().Badge("target", pillLabel, badgeStyle).Build();
            var pillBadge = CalloutLayoutEngine.ComputeLayout(pillDoc).Badges[0];
            using var pillBmp = SKBitmap.Decode(renderer.RenderPng(pillDoc));
            Assert.NotNull(pillBmp);
            var insidePillWing = pillBmp.GetPixel((int)Math.Round(pillBadge.CenterX) + 18, (int)Math.Round(pillBadge.CenterY));
            Assert.True(
                insidePillWing.Blue > 180 && insidePillWing.Red < 80,
                $"Expected blue pill fill at wing for '{pillLabel}', got {insidePillWing}."
            );
        }
    }

    /// <summary>
    /// RenderPng blends semi-transparent highlight fills over target pixels, honors custom opaque solid redaction fills, and applies bold/numeric font weights including CJK fallback.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 solid white PNG with target boxes "hl", "redact", and "cjk"
    ///
    /// Steps:
    /// - Render highlight with FillColor "rgba(255, 0, 0, 0.5)" and BorderColor "#00AA00"
    /// - Render solid redaction with translucent FillColor "rgba(16, 32, 48, 0.25)"
    /// - Render two CJK callouts ("保存して次へ") with FontWeight "normal" (400) and "bold" (700)
    ///
    /// Expected:
    /// - Highlight interior blends to ~(255, 127, 127) over white while border is green
    /// - Solid redaction overwrites target pixels opaquely with (16, 32, 48, 255)
    /// - Both normal and bold CJK callouts render visible dark glyph ink cleanly and differ or match platform bold availability without throwing
    /// </remarks>
    [Fact]
    public void RenderPng_HighlightFillOpaqueRedactionAndCjkFontWeights_RenderAccurately()
    {
        var shot = CreateWhiteScreenshot(320, 200, ("hl", 20, 20, 80, 50), ("redact", 120, 20, 80, 50), ("cjk", 100, 140, 120, 36));
        var renderer = new SkiaAnnotationRenderer();

        var styledDoc = shot.Annotate()
            .Highlight(
                "hl",
                new AnnotationStyle
                {
                    BorderColor = "#00AA00",
                    FillColor = "rgba(255, 0, 0, 0.5)",
                    StrokeWidth = 3,
                    CornerRadius = 0,
                }
            )
            .Redact("redact", RedactionMode.Solid, new AnnotationStyle { FillColor = "rgba(16, 32, 48, 0.25)" })
            .Build();

        using (var bmp = SKBitmap.Decode(renderer.RenderPng(styledDoc)))
        {
            Assert.NotNull(bmp);
            var interior = bmp.GetPixel(60, 45);
            Assert.Equal(255, interior.Alpha);
            Assert.InRange(interior.Red, 253, 255);
            Assert.InRange(interior.Green, 126, 129);
            Assert.InRange(interior.Blue, 126, 129);

            var border = bmp.GetPixel(60, 20);
            Assert.True(border.Green > 140 && border.Red < 60, $"Expected green highlight border, got {border}.");

            var redacted = bmp.GetPixel(160, 45);
            Assert.Equal(new SKColor(16, 32, 48, 255), redacted);
        }

        // Deliberate non-ASCII Japanese label to verify CJK fallback respects SKFontStyle weights without dropping glyphs.
        const string cjkLabel = "保存して次へ";
        var normalStyle = new AnnotationStyle
        {
            FillColor = "#FFFFFF",
            BorderColor = "#FFFFFF",
            TextColor = "#000000",
            FontSize = 18,
            FontWeight = "normal",
        };
        var boldStyle = normalStyle with { FontWeight = "bold" };
        var heavyStyle = normalStyle with { FontWeight = "900" };

        var normalInk = CountDarkPixels(
            renderer.RenderPng(shot.Annotate().Callout("cjk", cjkLabel, CalloutPlacement.Top, CalloutStyle.Plain, normalStyle).Build())
        );
        var boldInk = CountDarkPixels(
            renderer.RenderPng(shot.Annotate().Callout("cjk", cjkLabel, CalloutPlacement.Top, CalloutStyle.Plain, boldStyle).Build())
        );
        var heavyInk = CountDarkPixels(
            renderer.RenderPng(shot.Annotate().Callout("cjk", cjkLabel, CalloutPlacement.Top, CalloutStyle.Plain, heavyStyle).Build())
        );

        Assert.True(normalInk > 50, $"Expected visible CJK glyph pixels for normal weight, got {normalInk}.");
        Assert.True(boldInk >= normalInk, $"Expected bold CJK ink ({boldInk}) >= normal ink ({normalInk}).");
        Assert.True(heavyInk >= normalInk, $"Expected 900-weight CJK ink ({heavyInk}) >= normal ink ({normalInk}).");
    }

    /// <summary>
    /// RenderPng rejects invalid CSS colors, invalid font weights, and invalid badge specs consistently with SvgRenderer.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 100x100 white screenshot with target "box"
    ///
    /// Steps:
    /// - Call RenderPng with an invalid named color, invalid hex color, invalid fontWeight, and a badge specifying both step and label
    ///
    /// Expected:
    /// - Every invalid case throws ArgumentException
    /// </remarks>
    [Fact]
    public void RenderPng_InvalidColorsFontWeightsAndBadges_ThrowArgumentException()
    {
        var shot = CreateWhiteScreenshot(100, 100, ("box", 20, 20, 40, 30));
        var renderer = new SkiaAnnotationRenderer();

        Assert.Throws<ArgumentException>(() =>
            renderer.RenderPng(shot.Annotate().Highlight("box", new AnnotationStyle { BorderColor = "red" }).Build())
        );
        Assert.Throws<ArgumentException>(() =>
            renderer.RenderPng(shot.Annotate().Highlight("box", new AnnotationStyle { FillColor = "#12345" }).Build())
        );
        Assert.Throws<ArgumentException>(() =>
            renderer.RenderPng(
                shot.Annotate().Callout("box", "Hi", CalloutPlacement.Top, CalloutStyle.Plain, new AnnotationStyle { FontWeight = "999" }).Build()
            )
        );

        var badBadgeDoc = new AnnotatedScreenshot(
            shot,
            [
                new SidecarBounds
                {
                    Id = "box",
                    X = 20,
                    Y = 20,
                    Width = 40,
                    Height = 30,
                },
            ],
            [
                new AnnotationSpec
                {
                    Type = AnnotationSpec.BadgeType,
                    TargetId = "box",
                    Step = 1,
                    Label = "1-a",
                },
            ]
        );
        Assert.Throws<ArgumentException>(() => renderer.RenderPng(badBadgeDoc));
    }

    private static int CountDarkPixels(byte[] pngBytes)
    {
        using var bmp = SKBitmap.Decode(pngBytes);
        Assert.NotNull(bmp);
        var count = 0;
        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var p = bmp.GetPixel(x, y);
                if (p.Red < 128 && p.Green < 128 && p.Blue < 128)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static Screenshot CreateWhiteScreenshot(int width, int height, params (string Id, int X, int Y, int Width, int Height)[] bounds)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new Screenshot(
            "png",
            width,
            height,
            data.ToArray(),
            pixelWidth: width,
            pixelHeight: height,
            dpiX: 96,
            dpiY: 96,
            bounds: bounds
                .Select(b => new ScreenshotElementBounds
                {
                    Id = b.Id,
                    X = b.X,
                    Y = b.Y,
                    Width = b.Width,
                    Height = b.Height,
                })
                .ToArray()
        );
    }
}
