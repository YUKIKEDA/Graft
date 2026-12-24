namespace Graft.Core;

/// <summary>
/// An axis-aligned pixel-space rectangle excluded from screenshot pixel comparison.
/// </summary>
/// <param name="X">Zero-based left coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Y">Zero-based top coordinate in PNG pixels (must be non-negative).</param>
/// <param name="Width">Width in PNG pixels (must be positive).</param>
/// <param name="Height">Height in PNG pixels (must be positive).</param>
public readonly record struct ScreenshotMaskRegion(int X, int Y, int Width, int Height);
