using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>waitForStable</c>.
/// </summary>
public sealed class WaitForStableParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the required number of consecutive stationary samples (default 3; must be &gt;= 2).
    /// </summary>
    [JsonPropertyName("stableFrames")]
    public int? StableFrames { get; set; }

    /// <summary>
    /// Gets or sets the delay between samples in milliseconds (default 16; must be non-negative).
    /// </summary>
    [JsonPropertyName("frameIntervalMs")]
    public int? FrameIntervalMs { get; set; }

    /// <summary>
    /// Gets or sets the maximum wait budget in milliseconds (default 5000; must be positive).
    /// </summary>
    [JsonPropertyName("timeoutMs")]
    public int? TimeoutMs { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to verify bounding-box stability across consecutive samples (defaults to <see langword="true"/>).
    /// </summary>
    [JsonPropertyName("checkStability")]
    public bool? CheckStability { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to verify the click point is not occluded via hit-testing.
    /// </summary>
    [JsonPropertyName("checkOcclusion")]
    public bool? CheckOcclusion { get; set; }

    /// <summary>
    /// Gets or sets the maximum allowed bounds delta in DIPs for two samples to count as stationary (default 0.01).
    /// </summary>
    [JsonPropertyName("tolerance")]
    public double? Tolerance { get; set; }
}
