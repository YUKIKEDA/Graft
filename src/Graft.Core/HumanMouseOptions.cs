using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Optional trajectory and offset parameters for human-paced mouse actions.
/// </summary>
public sealed record HumanMouseOptions
{
    /// <summary>
    /// Gets the default motion options (straight ease-in-out trajectory, zero DIP offset).
    /// </summary>
    public static HumanMouseOptions Default { get; } = new();

    /// <summary>
    /// Gets the optional explicit step count (must be positive when set). When <see langword="null"/>, derived from duration at ~60 Hz.
    /// </summary>
    public int? Steps { get; init; }

    /// <summary>
    /// Gets the easing curve (<see cref="MouseEasings.EaseInOut"/> default, or <see cref="MouseEasings.Linear"/>).
    /// </summary>
    public string Easing { get; init; } = MouseEasings.EaseInOut;

    /// <summary>
    /// Gets the quadratic Bezier curvature offset ratio (0 = straight line).
    /// </summary>
    public double Curvature { get; init; }

    /// <summary>
    /// Gets the horizontal DIP offset from the element's clickable point.
    /// </summary>
    public double OffsetX { get; init; }

    /// <summary>
    /// Gets the vertical DIP offset from the element's clickable point.
    /// </summary>
    public double OffsetY { get; init; }
}
