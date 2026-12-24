using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: capture a window or element screenshot and compare it against a baseline PNG.
/// </summary>
/// <param name="BaselinePath">Path to the baseline PNG file.</param>
/// <param name="Target">Optional element to clip; full target window when omitted.</param>
/// <param name="ChannelTolerance">Maximum allowed per-channel absolute difference (<c>0</c>–<c>255</c>).</param>
/// <param name="MaxDiffPixelRatio">Optional maximum allowed ratio of mismatched pixels (<c>0.0</c>–<c>1.0</c>).</param>
/// <param name="MaxDiffPixels">Optional maximum allowed mismatched pixel count (&gt;= 0).</param>
/// <param name="MaskRegions">Optional pixel-space rectangles excluded from comparison.</param>
/// <param name="UpdateBaseline">When <see langword="true"/>, creates or overwrites the baseline PNG instead of comparing.</param>
/// <param name="DiffOutputDir">Optional directory for mismatch artifacts (<c>.actual.png</c> and <c>.diff.png</c>).</param>
/// <param name="PaddingPx">Optional non-negative pixel padding around an element clip.</param>
/// <param name="Background">Optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).</param>
/// <param name="Dpi">Optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.</param>
public sealed record ExpectScreenshotOperation(
    string BaselinePath,
    Selector? Target = null,
    int ChannelTolerance = 0,
    double? MaxDiffPixelRatio = null,
    int? MaxDiffPixels = null,
    IReadOnlyList<ScreenshotMaskRegion>? MaskRegions = null,
    bool UpdateBaseline = false,
    string? DiffOutputDir = null,
    int? PaddingPx = null,
    string? Background = null,
    double? Dpi = null
) : TimedScenarioOperation(ScenarioActions.ExpectScreenshot);
