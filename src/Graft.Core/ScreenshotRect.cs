using System.Globalization;
using System.Text.Json.Serialization;

namespace Graft.Core;

/// <summary>
/// An axis-aligned pixel-space rectangle in PNG coordinates with origin <c>(0, 0)</c> at the top-left corner.
/// </summary>
/// <param name="X">Zero-based left coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Y">Zero-based top coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Width">Width in PNG pixels (must be positive).</param>
/// <param name="Height">Height in PNG pixels (must be positive).</param>
public readonly record struct ScreenshotRect(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
)
{
    /// <summary>
    /// Gets a value indicating whether the coordinates are non-negative and both dimensions are positive.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => X >= 0 && Y >= 0 && Width > 0 && Height > 0;

    /// <summary>
    /// Checks whether this rectangle has valid non-negative coordinates, positive dimensions,
    /// and lies completely within <paramref name="imageWidth"/> by <paramref name="imageHeight"/>.
    /// </summary>
    /// <param name="imageWidth">Captured image width in pixels.</param>
    /// <param name="imageHeight">Captured image height in pixels.</param>
    /// <returns><see langword="true"/> when valid and within image bounds; otherwise <see langword="false"/>.</returns>
    public bool IsWithin(int imageWidth, int imageHeight) =>
        IsValid && imageWidth > 0 && imageHeight > 0 && (long)X + Width <= imageWidth && (long)Y + Height <= imageHeight;

    internal void ValidateBasic(string paramName)
    {
        if (!IsValid)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                this,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pixel rectangle ({X}, {Y}, {Width}, {Height}) must have X >= 0, Y >= 0, Width > 0, and Height > 0."
                )
            );
        }
    }

    internal void ValidateWithin(int imageWidth, int imageHeight, string paramName)
    {
        ValidateBasic(paramName);
        if ((long)X + Width > imageWidth || (long)Y + Height > imageHeight)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                this,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pixel rectangle ({X}, {Y}, {Width}, {Height}) exceeds captured image bounds ({imageWidth}x{imageHeight})."
                )
            );
        }
    }
}
