using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Optional button, modifier key, and coordinate-origin settings for <c>drag</c> and <c>dragHuman</c>.
/// </summary>
public sealed record DragOptions
{
    /// <summary>
    /// Gets the default drag options (left button, no modifiers, element-center origin, no offsets).
    /// </summary>
    public static DragOptions Default { get; } = new();

    /// <summary>
    /// Gets the mouse button (<see cref="MouseButtons.Left"/> default, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).
    /// </summary>
    public string Button { get; init; } = MouseButtons.Left;

    /// <summary>
    /// Gets the optional modifier keys held during the drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).
    /// </summary>
    public IReadOnlyList<string>? Modifiers { get; init; }

    /// <summary>
    /// Gets the coordinate origin (<see cref="DragPointOrigins.Center"/> default, <see cref="DragPointOrigins.TopLeft"/>, or <see cref="DragPointOrigins.Ratio"/>).
    /// </summary>
    public string Origin { get; init; } = DragPointOrigins.Center;

    /// <summary>
    /// Gets the optional start horizontal coordinate or DIP offset.
    /// </summary>
    public double? FromOffsetX { get; init; }

    /// <summary>
    /// Gets the optional start vertical coordinate or DIP offset.
    /// </summary>
    public double? FromOffsetY { get; init; }

    /// <summary>
    /// Gets the optional destination horizontal coordinate or DIP offset.
    /// </summary>
    public double? ToOffsetX { get; init; }

    /// <summary>
    /// Gets the optional destination vertical coordinate or DIP offset.
    /// </summary>
    public double? ToOffsetY { get; init; }

    /// <summary>
    /// Creates drag options using DIP offsets from the start and destination centers.
    /// </summary>
    /// <param name="fromOffsetX">Start horizontal DIP offset from center.</param>
    /// <param name="fromOffsetY">Start vertical DIP offset from center.</param>
    /// <param name="toOffsetX">Destination horizontal DIP offset from center.</param>
    /// <param name="toOffsetY">Destination vertical DIP offset from center.</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/> default, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="modifiers">Optional modifier keys held during the drag.</param>
    /// <returns>Validated drag options with <see cref="DragPointOrigins.Center"/> origin.</returns>
    public static DragOptions ByCenterOffset(
        double fromOffsetX,
        double fromOffsetY,
        double toOffsetX,
        double toOffsetY,
        string button = MouseButtons.Left,
        IReadOnlyList<string>? modifiers = null
    ) =>
        new DragOptions
        {
            Button = button,
            Modifiers = modifiers,
            Origin = DragPointOrigins.Center,
            FromOffsetX = fromOffsetX,
            FromOffsetY = fromOffsetY,
            ToOffsetX = toOffsetX,
            ToOffsetY = toOffsetY,
        }.ValidateAndNormalize();

    /// <summary>
    /// Creates drag options using non-negative DIP coordinates relative to the element's top-left corner.
    /// </summary>
    /// <param name="fromX">Start X coordinate in DIPs from top-left (&gt;= 0).</param>
    /// <param name="fromY">Start Y coordinate in DIPs from top-left (&gt;= 0).</param>
    /// <param name="toX">Destination X coordinate in DIPs from top-left (&gt;= 0).</param>
    /// <param name="toY">Destination Y coordinate in DIPs from top-left (&gt;= 0).</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/> default, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="modifiers">Optional modifier keys held during the drag.</param>
    /// <returns>Validated drag options with <see cref="DragPointOrigins.TopLeft"/> origin.</returns>
    public static DragOptions ByTopLeft(
        double fromX,
        double fromY,
        double toX,
        double toY,
        string button = MouseButtons.Left,
        IReadOnlyList<string>? modifiers = null
    ) =>
        new DragOptions
        {
            Button = button,
            Modifiers = modifiers,
            Origin = DragPointOrigins.TopLeft,
            FromOffsetX = fromX,
            FromOffsetY = fromY,
            ToOffsetX = toX,
            ToOffsetY = toY,
        }.ValidateAndNormalize();

    /// <summary>
    /// Creates drag options using normalized coordinates in <c>[0.0, 1.0]</c> relative to element width and height.
    /// </summary>
    /// <param name="fromX">Start horizontal ratio in <c>[0.0, 1.0]</c>.</param>
    /// <param name="fromY">Start vertical ratio in <c>[0.0, 1.0]</c>.</param>
    /// <param name="toX">Destination horizontal ratio in <c>[0.0, 1.0]</c>.</param>
    /// <param name="toY">Destination vertical ratio in <c>[0.0, 1.0]</c>.</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/> default, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="modifiers">Optional modifier keys held during the drag.</param>
    /// <returns>Validated drag options with <see cref="DragPointOrigins.Ratio"/> origin.</returns>
    public static DragOptions ByRatio(
        double fromX,
        double fromY,
        double toX,
        double toY,
        string button = MouseButtons.Left,
        IReadOnlyList<string>? modifiers = null
    ) =>
        new DragOptions
        {
            Button = button,
            Modifiers = modifiers,
            Origin = DragPointOrigins.Ratio,
            FromOffsetX = fromX,
            FromOffsetY = fromY,
            ToOffsetX = toX,
            ToOffsetY = toY,
        }.ValidateAndNormalize();

    internal DragOptions ValidateAndNormalize()
    {
        if (!MouseButtons.IsValid(Button))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Button),
                Button,
                $"Button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
            );
        }

        if (!DragPointOrigins.IsValid(Origin))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Origin),
                Origin,
                $"Origin must be '{DragPointOrigins.Center}', '{DragPointOrigins.TopLeft}', or '{DragPointOrigins.Ratio}'."
            );
        }

        var normalizedModifiers = KeyChordParser.NormalizeModifiers(Modifiers);
        ValidateSideCoordinates(FromOffsetX, FromOffsetY, Origin, nameof(FromOffsetX), nameof(FromOffsetY));
        ValidateSideCoordinates(ToOffsetX, ToOffsetY, Origin, nameof(ToOffsetX), nameof(ToOffsetY));

        return new DragOptions
        {
            Button = Button,
            Modifiers = normalizedModifiers.Count == 0 ? null : normalizedModifiers,
            Origin = Origin,
            FromOffsetX = FromOffsetX,
            FromOffsetY = FromOffsetY,
            ToOffsetX = ToOffsetX,
            ToOffsetY = ToOffsetY,
        };
    }

    private static void ValidateSideCoordinates(double? x, double? y, string origin, string xName, string yName)
    {
        if (x is { } xVal && !double.IsFinite(xVal))
        {
            throw new ArgumentOutOfRangeException(xName, xVal, $"{xName} must be a finite number.");
        }

        if (y is { } yVal && !double.IsFinite(yVal))
        {
            throw new ArgumentOutOfRangeException(yName, yVal, $"{yName} must be a finite number.");
        }

        if (x is null && y is null)
        {
            return;
        }

        if (string.Equals(origin, DragPointOrigins.Center, StringComparison.Ordinal))
        {
            return;
        }

        if (x is null || y is null)
        {
            throw new ArgumentException($"{xName} and {yName} must both be set when Origin is '{origin}'.");
        }

        if (string.Equals(origin, DragPointOrigins.TopLeft, StringComparison.Ordinal))
        {
            if (x.Value < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    xName,
                    x.Value,
                    $"{xName} must be zero or positive when Origin is '{DragPointOrigins.TopLeft}'."
                );
            }

            if (y.Value < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    yName,
                    y.Value,
                    $"{yName} must be zero or positive when Origin is '{DragPointOrigins.TopLeft}'."
                );
            }

            return;
        }

        if (x.Value is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(xName, x.Value, $"{xName} must be between 0.0 and 1.0 when Origin is '{DragPointOrigins.Ratio}'.");
        }

        if (y.Value is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(yName, y.Value, $"{yName} must be between 0.0 and 1.0 when Origin is '{DragPointOrigins.Ratio}'.");
        }
    }
}
