using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Element-local coordinate specification for a drag start or destination point.
/// </summary>
/// <param name="X">Horizontal coordinate or offset according to <paramref name="Origin"/>.</param>
/// <param name="Y">Vertical coordinate or offset according to <paramref name="Origin"/>.</param>
/// <param name="Origin">Coordinate origin (<see cref="DragPointOrigins.Center"/>, <see cref="DragPointOrigins.TopLeft"/>, or <see cref="DragPointOrigins.Ratio"/>).</param>
public sealed record DragPointSpec(double X, double Y, string Origin = DragPointOrigins.Center);

#endif
