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
);
