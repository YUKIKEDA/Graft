using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific <c>invoke</c> action (e.g. button click).
/// </summary>
public interface IElementInvoker
{
    /// <summary>
    /// Invokes the element matched by <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable or invoke failed.</exception>
    void Invoke(ElementSelector selector);

    /// <summary>
    /// Invokes the element matched by <paramref name="selector"/> asynchronously, allowing off-dispatcher work such as WebView2 CDP actions.
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the invoke finishes.</returns>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable or invoke failed.</exception>
    Task InvokeAsync(ElementSelector selector, CancellationToken cancellationToken = default)
    {
        Invoke(selector);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Queues an invoke on the UI dispatcher without waiting for completion.
    /// </summary>
    /// <remarks>
    /// Use when the invoke may open a modal (<c>ShowDialog</c>) that would otherwise
    /// block a synchronous <see cref="Invoke"/> until the dialog closes.
    /// </remarks>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures before queueing.</exception>
    /// <exception cref="ElementActionException">Dispatcher unavailable.</exception>
    void BeginInvoke(ElementSelector selector);

    /// <summary>
    /// Right-clicks the element matched by <paramref name="selector"/> (SendInput).
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable or right-click failed.</exception>
    void RightClick(ElementSelector selector);

    /// <summary>
    /// Double-clicks the element matched by <paramref name="selector"/> (SendInput).
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    void DoubleClick(ElementSelector selector);

    /// <summary>
    /// Moves the cursor over the element matched by <paramref name="selector"/> (SendInput).
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    void Hover(ElementSelector selector);

    /// <summary>
    /// Drags from <paramref name="from"/> to <paramref name="to"/> with the left button (SendInput).
    /// </summary>
    /// <param name="from">Source element selector.</param>
    /// <param name="to">Target element selector.</param>
    void Drag(ElementSelector from, ElementSelector to);

    /// <summary>
    /// Drags from <paramref name="from"/> to optional <paramref name="to"/> (same element when <see langword="null"/>) using <paramref name="options"/> (SendInput).
    /// </summary>
    /// <param name="from">Source element selector.</param>
    /// <param name="to">Optional destination element selector, or <see langword="null"/> for a same-element drag.</param>
    /// <param name="options">Drag button, modifier keys, and start/destination point specifications.</param>
    void Drag(ElementSelector from, ElementSelector? to, DragActionOptions options)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(options);
        if (to is not null && options.IsPlainLeftDrag)
        {
            Drag(from, to);
            return;
        }

        throw new ElementActionException(
            Protocol.GraftErrorCodes.ActionFailed,
            "Extended drag options (same-element drag, non-left button, modifiers, or explicit drag points) are not supported by this IElementInvoker."
        );
    }

    /// <summary>
    /// Left-clicks at the element's clickable point plus DIP offsets (SendInput).
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <param name="offsetX">Horizontal offset in DIP from the clickable point.</param>
    /// <param name="offsetY">Vertical offset in DIP from the clickable point.</param>
    void ClickAt(ElementSelector selector, double offsetX, double offsetY);

    /// <summary>
    /// Scrolls the mouse wheel over the element matched by <paramref name="selector"/> (SendInput).
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <param name="delta">Wheel delta (typically multiples of 120).</param>
    void Wheel(ElementSelector selector, int delta);

    /// <summary>
    /// Moves the cursor to the element matched by <paramref name="selector"/> along an eased trajectory (SendInput).
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="motion">Motion timing, easing, curvature, and DIP offsets.</param>
    void MoveHuman(ElementSelector selector, HumanMouseMotion motion);

    /// <summary>
    /// Moves the cursor to the element matched by <paramref name="selector"/> along an eased trajectory and clicks (SendInput).
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="motion">Motion timing, easing, curvature, and DIP offsets.</param>
    /// <param name="button">Mouse button (<c>left</c>, <c>right</c>, or <c>middle</c>).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs);

    /// <summary>
    /// Moves the cursor to the element matched by <paramref name="selector"/> along an eased trajectory and double-clicks (SendInput).
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="motion">Motion timing, easing, curvature, and DIP offsets.</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    /// <param name="intervalMs">Pause between the two clicks in milliseconds.</param>
    void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs);

    /// <summary>
    /// Drags from <paramref name="from"/> to <paramref name="to"/> along an eased trajectory (SendInput).
    /// </summary>
    /// <param name="from">Source element selector.</param>
    /// <param name="to">Drop-target element selector.</param>
    /// <param name="motion">Drag motion timing, easing, and curvature.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the source before pressing.</param>
    /// <param name="holdMs">Dwell duration in milliseconds after pressing and before releasing.</param>
    void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs);

    /// <summary>
    /// Drags from <paramref name="from"/> to optional <paramref name="to"/> (same element when <see langword="null"/>) along an eased trajectory using <paramref name="options"/> (SendInput).
    /// </summary>
    /// <param name="from">Source element selector.</param>
    /// <param name="to">Optional destination element selector, or <see langword="null"/> for a same-element drag.</param>
    /// <param name="motion">Drag motion timing, easing, and curvature.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the source before pressing.</param>
    /// <param name="holdMs">Dwell duration in milliseconds after pressing and before releasing.</param>
    /// <param name="options">Drag button, modifier keys, and start/destination point specifications.</param>
    void DragHuman(ElementSelector from, ElementSelector? to, HumanMouseMotion motion, int moveDurationMs, int holdMs, DragActionOptions options)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(options);
        if (to is not null && options.IsPlainLeftDrag)
        {
            DragHuman(from, to, motion, moveDurationMs, holdMs);
            return;
        }

        throw new ElementActionException(
            Protocol.GraftErrorCodes.ActionFailed,
            "Extended dragHuman options (same-element drag, non-left button, modifiers, or explicit drag points) are not supported by this IElementInvoker."
        );
    }

    /// <summary>
    /// Moves to the element matched by <paramref name="selector"/> and scrolls the wheel in paced steps (SendInput).
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="delta">Total wheel delta.</param>
    /// <param name="steps">Number of wheel steps (must be positive).</param>
    /// <param name="intervalMs">Pause between wheel steps in milliseconds.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the element before scrolling.</param>
    void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs);
}

#endif
