using System.Text.Json;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Protocol.Tests;

public sealed class ScreenshotProtocolTests
{
    /// <summary>
    /// ScreenshotParams round-trips targets, paddingPx, and background while omitting null fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A ScreenshotParams instance with one target, paddingPx, and background
    ///
    /// Steps:
    /// - Serialize with JsonMessageCodec.Options and deserialize back
    ///
    /// Expected:
    /// - All populated fields match after round-trip
    /// - Unset selector fields are omitted from JSON
    /// </remarks>
    [Fact]
    public void ScreenshotParams_RoundTripsAtomicFields()
    {
        var input = new ScreenshotParams
        {
            AutomationId = "PanelRoot",
            PaddingPx = 12,
            Background = ScreenshotBackground.Transparent,
            Targets =
            [
                new ScreenshotTargetParams { Id = "save", AutomationId = "SaveButton" },
                new ScreenshotTargetParams
                {
                    Id = "cancel",
                    Name = "Cancel",
                    ControlType = "Button",
                    Nth = 0,
                },
            ],
        };

        var json = JsonSerializer.Serialize(input, JsonMessageCodec.Options);
        var roundTrip = JsonSerializer.Deserialize<ScreenshotParams>(json, JsonMessageCodec.Options);

        Assert.NotNull(roundTrip);
        Assert.Equal("PanelRoot", roundTrip.AutomationId);
        Assert.Equal(12, roundTrip.PaddingPx);
        Assert.Equal("transparent", roundTrip.Background);
        Assert.NotNull(roundTrip.Targets);
        Assert.Equal(2, roundTrip.Targets.Count);
        Assert.Equal("save", roundTrip.Targets[0].Id);
        Assert.Equal("SaveButton", roundTrip.Targets[0].AutomationId);
        Assert.Equal("cancel", roundTrip.Targets[1].Id);
        Assert.Equal("Cancel", roundTrip.Targets[1].Name);
        Assert.Equal("Button", roundTrip.Targets[1].ControlType);
        Assert.Equal(0, roundTrip.Targets[1].Nth);
    }

    /// <summary>
    /// ScreenshotResult remains backward-compatible when atomic DPI and bounds fields are absent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Legacy JSON containing only format, width, height, and byteLength
    ///
    /// Steps:
    /// - Deserialize as ScreenshotResult with JsonMessageCodec.Options
    ///
    /// Expected:
    /// - Core fields populate and optional atomic fields are null
    /// </remarks>
    [Fact]
    public void ScreenshotResult_LegacyPayload_DeserializesWithNullOptionalFields()
    {
        const string legacyJson = """{"format":"png","width":800,"height":600,"byteLength":1234}""";
        var result = JsonSerializer.Deserialize<ScreenshotResult>(legacyJson, JsonMessageCodec.Options);

        Assert.NotNull(result);
        Assert.Equal("png", result.Format);
        Assert.Equal(800, result.Width);
        Assert.Equal(600, result.Height);
        Assert.Equal(1234, result.ByteLength);
        Assert.Null(result.PixelWidth);
        Assert.Null(result.PixelHeight);
        Assert.Null(result.DpiX);
        Assert.Null(result.DpiY);
        Assert.Null(result.Bounds);
        Assert.Null(result.Obstacles);
    }

    /// <summary>
    /// ScreenshotResult serializes and deserializes pixel dimensions, DPI, and element bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A ScreenshotResult containing pixelWidth, pixelHeight, dpiX, dpiY, and one bounds entry
    ///
    /// Steps:
    /// - Serialize and deserialize with JsonMessageCodec.Options
    ///
    /// Expected:
    /// - All atomic metadata fields match after round-trip
    /// </remarks>
    [Fact]
    public void ScreenshotResult_AtomicMetadata_RoundTrips()
    {
        var input = new ScreenshotResult
        {
            Format = "png",
            Width = 1200,
            Height = 800,
            PixelWidth = 1200,
            PixelHeight = 800,
            DpiX = 144,
            DpiY = 144,
            ByteLength = 5000,
            Bounds =
            [
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 960,
                    Y = 710,
                    Width = 180,
                    Height = 54,
                },
            ],
        };

        var json = JsonSerializer.Serialize(input, JsonMessageCodec.Options);
        var result = JsonSerializer.Deserialize<ScreenshotResult>(json, JsonMessageCodec.Options);

        Assert.NotNull(result);
        Assert.Equal(1200, result.PixelWidth);
        Assert.Equal(800, result.PixelHeight);
        Assert.Equal(144, result.DpiX);
        Assert.Equal(144, result.DpiY);
        Assert.NotNull(result.Bounds);
        var box = Assert.Single(result.Bounds);
        Assert.Equal("save", box.Id);
        Assert.Equal("SaveButton", box.AutomationId);
        Assert.Equal(960, box.X);
        Assert.Equal(710, box.Y);
        Assert.Equal(180, box.Width);
        Assert.Equal(54, box.Height);
    }

    /// <summary>
    /// ScreenshotBackground.TryNormalize accepts valid modes case-insensitively and rejects unknown strings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null, whitespace, valid background names in mixed case, and an invalid mode name
    ///
    /// Steps:
    /// - Call ScreenshotBackground.TryNormalize for each input
    ///
    /// Expected:
    /// - Null/whitespace succeed with null normalized value
    /// - Valid names normalize to lowercase constants
    /// - Invalid names return false
    /// </remarks>
    [Theory]
    [InlineData(null, true, null)]
    [InlineData("  ", true, null)]
    [InlineData("transparent", true, "transparent")]
    [InlineData("THEME", true, "theme")]
    [InlineData("White", true, "white")]
    [InlineData("black", false, null)]
    public void ScreenshotBackground_TryNormalize_ValidatesExpectedModes(string? input, bool expectedValid, string? expectedNormalized)
    {
        var ok = ScreenshotBackground.TryNormalize(input, out var normalized);
        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedNormalized, normalized);
    }

    /// <summary>
    /// ScreenshotParams round-trips optional dpi and omits the property when null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScreenshotParams instances with Dpi set to 144.0 and with Dpi omitted
    ///
    /// Steps:
    /// - Serialize both instances with JsonMessageCodec.Options and deserialize the populated instance back
    ///
    /// Expected:
    /// - Populated JSON contains "dpi":144 and round-trips to 144.0
    /// - Null Dpi is omitted from serialized JSON
    /// </remarks>
    [Fact]
    public void ScreenshotParams_Dpi_RoundTripsAndOmitsNull()
    {
        var withDpi = new ScreenshotParams { Dpi = 144.0 };
        var jsonWithDpi = JsonSerializer.Serialize(withDpi, JsonMessageCodec.Options);
        using (var doc = JsonDocument.Parse(jsonWithDpi))
        {
            Assert.Equal(144.0, doc.RootElement.GetProperty("dpi").GetDouble());
        }

        var roundTrip = JsonSerializer.Deserialize<ScreenshotParams>(jsonWithDpi, JsonMessageCodec.Options);
        Assert.NotNull(roundTrip);
        Assert.Equal(144.0, roundTrip.Dpi);

        var withoutDpi = new ScreenshotParams();
        var jsonWithoutDpi = JsonSerializer.Serialize(withoutDpi, JsonMessageCodec.Options);
        Assert.DoesNotContain("\"dpi\"", jsonWithoutDpi, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScreenshotDpi.IsValid accepts null and finite values in [24.0, 960.0] and rejects all other values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null, boundary values (24.0, 960.0), typical DPI values, out-of-range values, zero, negative, NaN, and infinities
    ///
    /// Steps:
    /// - Call ScreenshotDpi.IsValid for each input
    ///
    /// Expected:
    /// - Null and values in [24.0, 960.0] return true
    /// - Non-finite and out-of-range values return false
    /// </remarks>
    [Theory]
    [InlineData(null, true)]
    [InlineData(24.0, true)]
    [InlineData(96.0, true)]
    [InlineData(144.0, true)]
    [InlineData(960.0, true)]
    [InlineData(23.999, false)]
    [InlineData(960.001, false)]
    [InlineData(0.0, false)]
    [InlineData(-96.0, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    public void ScreenshotDpi_IsValid_EnforcesInclusiveRange(double? dpi, bool expected)
    {
        Assert.Equal(expected, ScreenshotDpi.IsValid(dpi));
    }

    /// <summary>
    /// ScreenshotParams.IncludeObstacles and ScreenshotResult.Obstacles round-trip over JSON and omit null values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScreenshotParams with IncludeObstacles set to true and with IncludeObstacles omitted
    /// - ScreenshotResult with one obstacle entry and with Obstacles omitted
    ///
    /// Steps:
    /// - Serialize and deserialize both DTOs with JsonMessageCodec.Options
    ///
    /// Expected:
    /// - Populated includeObstacles and obstacles round-trip accurately
    /// - Null properties are omitted from serialized JSON
    /// </remarks>
    [Fact]
    public void ScreenshotObstacles_WireFields_RoundTripAndOmitNull()
    {
        var withObstacles = new ScreenshotParams { IncludeObstacles = true };
        var paramsJson = JsonSerializer.Serialize(withObstacles, JsonMessageCodec.Options);
        using (var doc = JsonDocument.Parse(paramsJson))
        {
            Assert.True(doc.RootElement.GetProperty("includeObstacles").GetBoolean());
        }

        var parsedParams = JsonSerializer.Deserialize<ScreenshotParams>(paramsJson, JsonMessageCodec.Options);
        Assert.NotNull(parsedParams);
        Assert.True(parsedParams.IncludeObstacles);

        var withoutObstacles = new ScreenshotParams();
        Assert.DoesNotContain("\"includeObstacles\"", JsonSerializer.Serialize(withoutObstacles, JsonMessageCodec.Options), StringComparison.Ordinal);

        var resultWithObstacles = new ScreenshotResult
        {
            Format = "png",
            Width = 400,
            Height = 300,
            ByteLength = 100,
            Obstacles =
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "HeaderLabel",
                    X = 12,
                    Y = 16,
                    Width = 120,
                    Height = 24,
                },
            ],
        };
        var resultJson = JsonSerializer.Serialize(resultWithObstacles, JsonMessageCodec.Options);
        var parsedResult = JsonSerializer.Deserialize<ScreenshotResult>(resultJson, JsonMessageCodec.Options);
        Assert.NotNull(parsedResult);
        Assert.NotNull(parsedResult.Obstacles);
        var obstacle = Assert.Single(parsedResult.Obstacles);
        Assert.Null(obstacle.Id);
        Assert.Equal("HeaderLabel", obstacle.AutomationId);
        Assert.Equal(12, obstacle.X);
        Assert.Equal(16, obstacle.Y);
        Assert.Equal(120, obstacle.Width);
        Assert.Equal(24, obstacle.Height);

        var resultWithoutObstacles = new ScreenshotResult
        {
            Format = "png",
            Width = 400,
            Height = 300,
            ByteLength = 100,
        };
        Assert.DoesNotContain("\"obstacles\"", JsonSerializer.Serialize(resultWithoutObstacles, JsonMessageCodec.Options), StringComparison.Ordinal);
    }
}
