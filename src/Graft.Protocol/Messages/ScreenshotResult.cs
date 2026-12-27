using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Success JSON payload for <c>screenshot</c> (raw PNG follows as the next frame).
/// </summary>
public sealed class ScreenshotResult
{
    /// <summary>
    /// Gets the image format (for example, <c>png</c>).
    /// </summary>
    [JsonPropertyName("format")]
    public required string Format { get; init; }

    /// <summary>
    /// Gets the image width in pixels.
    /// </summary>
    [JsonPropertyName("width")]
    public int Width { get; init; }

    /// <summary>
    /// Gets the image height in pixels.
    /// </summary>
    [JsonPropertyName("height")]
    public int Height { get; init; }

    /// <summary>
    /// Gets the length of the following raw frame in bytes.
    /// </summary>
    [JsonPropertyName("byteLength")]
    public int ByteLength { get; init; }

    /// <summary>
    /// Gets the exact integer pixel width of the encoded PNG.
    /// </summary>
    [JsonPropertyName("pixelWidth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PixelWidth { get; init; }

    /// <summary>
    /// Gets the exact integer pixel height of the encoded PNG.
    /// </summary>
    [JsonPropertyName("pixelHeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PixelHeight { get; init; }

    /// <summary>
    /// Gets the horizontal DPI of the captured visual.
    /// </summary>
    [JsonPropertyName("dpiX")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiX { get; init; }

    /// <summary>
    /// Gets the vertical DPI of the captured visual.
    /// </summary>
    [JsonPropertyName("dpiY")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiY { get; init; }

    /// <summary>
    /// Gets resolved element bounds measured in the same UI dispatcher frame as the screenshot render.
    /// </summary>
    [JsonPropertyName("bounds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ScreenshotElementBounds>? Bounds { get; init; }

    /// <summary>
    /// Gets visible leaf UI element bounds collected in the same UI dispatcher frame as the screenshot render when requested.
    /// </summary>
    [JsonPropertyName("obstacles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ScreenshotElementBounds>? Obstacles { get; init; }
}
