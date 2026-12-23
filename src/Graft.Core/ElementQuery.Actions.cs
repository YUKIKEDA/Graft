using System.Globalization;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Pointer, click, invoke, scroll, toggle, expand, and collapse actions for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the element is present and actionable, then invokes it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when invoke succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or invoke failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task InvokeAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.Invoke, id => _session.Connection.InvokeAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then right-clicks it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when rightClick succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or rightClick failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task RightClickAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.RightClick, id => _session.Connection.RightClickAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then double-clicks it (SendInput).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when doubleClick succeeds.</returns>
    public Task DoubleClickAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.DoubleClick, id => _session.Connection.DoubleClickAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then moves the cursor over it (SendInput).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when hover succeeds.</returns>
    public Task HoverAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.Hover, id => _session.Connection.HoverAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until this element is actionable, then drags to <paramref name="toAutomationId"/> (SendInput).
    /// </summary>
    /// <param name="toAutomationId">Drop target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when drag succeeds.</returns>
    public Task DragAsync(string toAutomationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toAutomationId);
        return DragAsync(Selector.ByAutomationId(toAutomationId), cancellationToken);
    }

    /// <summary>
    /// Waits until this element is actionable, then drags to <paramref name="to"/> (SendInput).
    /// </summary>
    /// <param name="to">Drop target selector.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when drag succeeds.</returns>
    public Task DragAsync(Selector to, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(to);
        var label = !string.IsNullOrWhiteSpace(to.AutomationId) ? to.AutomationId : to.Name ?? to.ControlType ?? "(selector)";
        return RunActionAsync(
            FailureSteps.Drag,
            target => _session.Connection.DragAsync(target, to.ToQuery(), cancellationToken),
            cancellationToken,
            detail: id => $"{id}->{label}"
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then left-clicks at the clickable point plus DIP offsets.
    /// </summary>
    /// <param name="offsetX">Horizontal DIP offset from the clickable point.</param>
    /// <param name="offsetY">Vertical DIP offset from the clickable point.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickAt succeeds.</returns>
    public Task ClickAtAsync(double offsetX, double offsetY, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(offsetX))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetX), offsetX, "Offset must be a finite number.");
        }

        if (!double.IsFinite(offsetY))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetY), offsetY, "Offset must be a finite number.");
        }

        return RunActionAsync(
            FailureSteps.ClickAt,
            id => _session.Connection.ClickAtAsync(id, offsetX, offsetY, cancellationToken),
            cancellationToken,
            detail: id => string.Create(CultureInfo.InvariantCulture, $"{id}@({offsetX},{offsetY})")
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then scrolls the mouse wheel over it (SendInput).
    /// </summary>
    /// <param name="delta">Wheel delta (typically multiples of 120; positive = away from user).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when wheel succeeds.</returns>
    public Task WheelAsync(int delta, CancellationToken cancellationToken = default) =>
        RunActionAsync(
            FailureSteps.Wheel,
            id => _session.Connection.WheelAsync(id, delta, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{delta}"
        );

    /// <summary>
    /// Invokes the element via <c>invokeOpeningWindow</c> (BeginInvoke), optionally waiting for a new window.
    /// </summary>
    /// <remarks>
    /// Use this when the click opens a modal (<c>ShowDialog</c>). A plain <see cref="InvokeAsync"/>
    /// may hang until the dialog closes because the agent UI thread is blocked.
    /// For Graft dialog seams (OpenFile, SaveFile, OpenFolder, or MessageBox; no new WPF window), call the overload with
    /// <c>waitForNewWindow: false</c>.
    /// </remarks>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The newly opened window (already selected as the agent target).</returns>
    /// <exception cref="GraftException">Wait, resolve, invoke, or window wait failed.</exception>
    public Task<WindowInfo?> InvokeOpeningWindowAsync(CancellationToken cancellationToken = default) =>
        InvokeOpeningWindowAsync(waitForNewWindow: true, cancellationToken);

    /// <summary>
    /// Invokes the element via <c>invokeOpeningWindow</c> (BeginInvoke), optionally waiting for a new window.
    /// </summary>
    /// <param name="waitForNewWindow">
    /// When true, waits for a new WPF window and switches to it.
    /// When false, only queues BeginInvoke (OpenFile, SaveFile, OpenFolder, or MessageBox seam / no new window) and returns null.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The newly opened window when <paramref name="waitForNewWindow"/> is true; otherwise
    /// <see langword="null"/>.
    /// </returns>
    /// <exception cref="GraftException">Wait, resolve, invoke, or window wait failed.</exception>
    public async Task<WindowInfo?> InvokeOpeningWindowAsync(bool waitForNewWindow, CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => InvokeOpeningWindowAsync(waitForNewWindow, cancellationToken)).ConfigureAwait(false);
        }

        HashSet<int>? knownIds = null;
        if (waitForNewWindow)
        {
            var before = await _session.Connection.ListWindowsAsync(cancellationToken).ConfigureAwait(false);
            knownIds = before.Windows.Select(w => w.WindowId).ToHashSet();
        }

        var automationId = await SendActionAsync(
                FailureSteps.InvokeOpeningWindow,
                id => _session.Connection.InvokeOpeningWindowAsync(id, cancellationToken),
                cancellationToken
            )
            .ConfigureAwait(false);

        if (!waitForNewWindow)
        {
            await RecordSuccessAsync(FailureSteps.InvokeOpeningWindow, $"{automationId};waitForNewWindow=false", cancellationToken)
                .ConfigureAwait(false);
            return null;
        }

        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        WindowInfo? opened = null;
        var found = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    var listed = await _session.Connection.ListWindowsAsync(ct).ConfigureAwait(false);
                    var newborn = listed.Windows.FirstOrDefault(w => !knownIds!.Contains(w.WindowId));
                    if (newborn is null)
                    {
                        return false;
                    }

                    try
                    {
                        await _session.Connection.SwitchWindowAsync(newborn.WindowId, ct).ConfigureAwait(false);
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.WindowNotFound)
                    {
                        // The newborn window closed between listWindows and switchWindow; keep polling until timeout.
                        return false;
                    }
                    catch (GraftException ex) when (ex.Report is null)
                    {
                        throw await CreateFailureAsync(
                                ex.Code,
                                ex.Message,
                                FailureSteps.InvokeOpeningWindow,
                                cancellationToken: ct,
                                innerException: ex
                            )
                            .ConfigureAwait(false);
                    }

                    Call.SuccessRoot = null;
                    _session.TreeBaseline.Clear();
                    await RecordSuccessAsync(FailureSteps.InvokeOpeningWindow, $"{automationId}->windowId={newborn.WindowId}", ct)
                        .ConfigureAwait(false);
                    opened = newborn;
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (found)
        {
            return opened;
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timed out after {timeout.TotalSeconds:0.###}s waiting for a new window after invokeOpeningWindow."
                ),
                FailureSteps.InvokeOpeningWindow,
                timedOut: true,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until the element is present and actionable, then toggles it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when toggle succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or toggle failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ToggleAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.Toggle, id => _session.Connection.ToggleAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the element is present, then scrolls it into view.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Identity of the scrolled element.</returns>
    /// <exception cref="GraftException">Wait, resolve, or scrollIntoView failed.</exception>
    public Task<ElementIdentity> ScrollIntoViewAsync(CancellationToken cancellationToken = default) =>
        ScrollIntoViewCoreAsync(index: null, cancellationToken);

    /// <summary>
    /// Waits until the list/combo is present, then scrolls the item at
    /// <paramref name="index"/> into view (realizing virtualized containers).
    /// </summary>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Identity of the realized list item.</returns>
    /// <exception cref="GraftException">Wait, resolve, or scrollIntoView failed.</exception>
    public Task<ElementIdentity> ScrollIntoViewAsync(int index, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return ScrollIntoViewCoreAsync(index, cancellationToken);
    }

    /// <summary>
    /// Waits until the element is actionable, then expands it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when expand succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or expand failed.</exception>
    public Task ExpandAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.Expand, id => _session.Connection.ExpandAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the element is actionable, then collapses it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when collapse succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or collapse failed.</exception>
    public Task CollapseAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.Collapse, id => _session.Connection.CollapseAsync(id, cancellationToken), cancellationToken);

    private Task<ElementIdentity> ScrollIntoViewCoreAsync(int? index, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.ScrollIntoView,
            id => _session.Connection.ScrollIntoViewAsync(id, index, cancellationToken),
            cancellationToken,
            detail: (id, identity) => index is null ? id : $"{id}[{index}]->{identity.AutomationId}"
        );
}
