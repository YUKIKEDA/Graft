using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Extended drag configuration for <see cref="IElementInvoker"/> drag actions.
/// </summary>
/// <param name="Button">Mouse button (<see cref="MouseButtons.Left"/> default, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
/// <param name="Modifiers">Optional canonical modifier tokens held during the drag.</param>
/// <param name="FromPoint">Optional start-point coordinate specification on the source element.</param>
/// <param name="ToPoint">Optional destination-point coordinate specification on the destination (or source) element.</param>
public sealed record DragActionOptions(
    string Button = MouseButtons.Left,
    IReadOnlyList<string>? Modifiers = null,
    DragPointSpec? FromPoint = null,
    DragPointSpec? ToPoint = null
)
{
    /// <summary>
    /// Gets the default drag options (left button, no modifiers, default element centers).
    /// </summary>
    public static DragActionOptions Default { get; } = new();

    internal bool IsPlainLeftDrag =>
        string.Equals(Button, MouseButtons.Left, StringComparison.Ordinal)
        && (Modifiers is null || Modifiers.Count == 0)
        && FromPoint is null
        && ToPoint is null;
}

#endif
