using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Image metadata section of <see cref="SidecarDocument"/>.
/// </summary>
public sealed class SidecarImage
{
    /// <summary>
    /// Gets the relative or display image path.
    /// </summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    /// <summary>
    /// Gets the image format (for example <c>png</c>).
    /// </summary>
    [JsonPropertyName("format")]
    public string Format { get; init; } = "png";

    /// <summary>
    /// Gets the exact integer pixel width of the image.
    /// </summary>
    [JsonPropertyName("pixelWidth")]
    public int PixelWidth { get; init; }

    /// <summary>
    /// Gets the exact integer pixel height of the image.
    /// </summary>
    [JsonPropertyName("pixelHeight")]
    public int PixelHeight { get; init; }

    /// <summary>
    /// Gets the horizontal DPI of the captured visual, when known.
    /// </summary>
    [JsonPropertyName("dpiX")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiX { get; init; }

    /// <summary>
    /// Gets the vertical DPI of the captured visual, when known.
    /// </summary>
    [JsonPropertyName("dpiY")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiY { get; init; }

    /// <summary>
    /// Gets the background mode used during capture, when specified.
    /// </summary>
    [JsonPropertyName("background")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Background { get; init; }
}
