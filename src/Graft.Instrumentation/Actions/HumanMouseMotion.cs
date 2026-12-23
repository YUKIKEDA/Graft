using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Motion profile parameters shared by human-paced mouse actions.
/// </summary>
/// <param name="DurationMs">Total motion duration in milliseconds (must be non-negative).</param>
/// <param name="Steps">Optional explicit step count (must be positive when set).</param>
/// <param name="Easing">Easing mode (<see cref="MouseEasings.EaseInOut"/> or <see cref="MouseEasings.Linear"/>).</param>
/// <param name="Curvature">Quadratic Bezier curvature offset ratio (0 = straight line).</param>
/// <param name="OffsetX">Optional horizontal DIP offset from the element's clickable point.</param>
/// <param name="OffsetY">Optional vertical DIP offset from the element's clickable point.</param>
public sealed record HumanMouseMotion(
    int DurationMs,
    int? Steps = null,
    string Easing = MouseEasings.EaseInOut,
    double Curvature = 0.0,
    double OffsetX = 0.0,
    double OffsetY = 0.0
);

#endif
