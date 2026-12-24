namespace Graft.Core;

/// <summary>
/// An axis-aligned pixel-space rectangle in captured PNG pixel coordinates with origin (0, 0) at the top-left corner.
/// </summary>
/// <param name="X">Zero-based left coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Y">Zero-based top coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Width">Width in PNG pixels (must be positive).</param>
/// <param name="Height">Height in PNG pixels (must be positive).</param>
public readonly record struct ScreenshotRect(int X, int Y, int Width, int Height);
