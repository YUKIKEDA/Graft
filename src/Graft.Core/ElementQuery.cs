using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Lazy element query: wait + resolve against getTree, then act or expect.
/// </summary>
/// <remarks>
/// <see cref="Child"/>, <see cref="Sibling"/>, and <see cref="Nth"/> return a new query.
/// A self-heal applies only for the rest of the call that found it. The next call on the same query starts from the original selector, so reusing a query matches a fresh one.
/// </remarks>
public sealed class ElementQuery
{
    internal static readonly TimeSpan NameMatchTimeout = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> ActionabilityCheckedSteps = new(StringComparer.Ordinal)
    {
        FailureSteps.Invoke,
        FailureSteps.InvokeOpeningWindow,
        FailureSteps.RightClick,
        FailureSteps.DoubleClick,
        FailureSteps.Hover,
        FailureSteps.Drag,
        FailureSteps.ClickAt,
        FailureSteps.Wheel,
        FailureSteps.MoveHuman,
        FailureSteps.ClickHuman,
        FailureSteps.DoubleClickHuman,
        FailureSteps.DragHuman,
        FailureSteps.WheelHuman,
        FailureSteps.Toggle,
    };

    private readonly AsyncLocal<CallState?> _call = new();
    private readonly SessionContext _session;
    private readonly Selector _selector;
    private readonly IReadOnlyList<RelativeStep> _relativeSteps;
    private bool _lastInputRedacted;

    internal ElementQuery(SessionContext session, Selector selector, IReadOnlyList<RelativeStep>? relativeSteps = null)
    {
        _session = session;
        _selector = selector;
        _relativeSteps = relativeSteps ?? [];
    }

    /// <summary>
    /// Narrows to a direct child matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Child criteria.</param>
    /// <returns>A new query scoped to the child.</returns>
    public ElementQuery Child(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return WithRelative(new ChildStep(selector));
    }

    /// <summary>
    /// Narrows to a direct child with the given automation id.
    /// </summary>
    /// <param name="automationId">Child automation id.</param>
    /// <returns>A new query scoped to the child.</returns>
    public ElementQuery ChildByAutomationId(string automationId) => Child(Selector.ByAutomationId(automationId));

    /// <summary>
    /// Narrows to a direct child with the given name.
    /// </summary>
    /// <param name="name">Child name.</param>
    /// <returns>A new query scoped to the child.</returns>
    public ElementQuery ChildByName(string name) => Child(Selector.ByName(name));

    /// <summary>
    /// Narrows to a sibling matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Sibling criteria.</param>
    /// <returns>A new query scoped to the sibling.</returns>
    public ElementQuery Sibling(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return WithRelative(new SiblingStep(selector));
    }

    /// <summary>
    /// Narrows to a sibling with the given automation id.
    /// </summary>
    /// <param name="automationId">Sibling automation id.</param>
    /// <returns>A new query scoped to the sibling.</returns>
    public ElementQuery SiblingByAutomationId(string automationId) => Sibling(Selector.ByAutomationId(automationId));

    /// <summary>
    /// Picks the zero-based Nth match among the current scope (or best-score ties).
    /// </summary>
    /// <param name="index">Zero-based index.</param>
    /// <returns>A new query with Nth applied.</returns>
    public ElementQuery Nth(int index)
    {
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "Nth index must be >= 0.");
        }

        if (_relativeSteps.Count == 0)
        {
            return new ElementQuery(
                _session,
                new Selector
                {
                    AutomationId = _selector.AutomationId,
                    Name = _selector.Name,
                    ControlType = _selector.ControlType,
                    NearAutomationId = _selector.NearAutomationId,
                    Nth = index,
                },
                _relativeSteps
            );
        }

        var last = _relativeSteps[^1];
        if (last is ChildStep child)
        {
            return ReplaceLastRelative(new ChildStep(WithNth(child.Selector, index)));
        }

        if (last is SiblingStep sibling)
        {
            return ReplaceLastRelative(new SiblingStep(WithNth(sibling.Selector, index)));
        }

        if (last is NthStep)
        {
            return ReplaceLastRelative(new NthStep(index));
        }

        return WithRelative(new NthStep(index));
    }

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
    /// Waits until the element is actionable, then moves the cursor to it along a deterministic eased trajectory (SendInput).
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and DIP offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when moveHuman succeeds.</returns>
    public Task MoveHumanAsync(int durationMs, HumanMouseOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        var opts = AgentConnection.ValidateHumanMouseOptions(options);
        return RunActionAsync(
            FailureSteps.MoveHuman,
            id => _session.Connection.MoveHumanAsync(id, durationMs, opts, cancellationToken),
            cancellationToken,
            detail: id => $"{id};durationMs={durationMs}"
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then moves the cursor along an eased trajectory and clicks (SendInput).
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/> default, or <see cref="MouseButtons.Right"/>).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and DIP offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickHuman succeeds.</returns>
    public Task ClickHumanAsync(
        int durationMs,
        string button = MouseButtons.Left,
        int pressMs = 50,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(pressMs);
        if (button is not (MouseButtons.Left or MouseButtons.Right))
        {
            throw new ArgumentOutOfRangeException(nameof(button), button, $"Button must be '{MouseButtons.Left}' or '{MouseButtons.Right}'.");
        }

        var opts = AgentConnection.ValidateHumanMouseOptions(options);
        return RunActionAsync(
            FailureSteps.ClickHuman,
            id => _session.Connection.ClickHumanAsync(id, durationMs, button, pressMs, opts, cancellationToken),
            cancellationToken,
            detail: id => $"{id};button={button};durationMs={durationMs}"
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then moves the cursor along an eased trajectory and double-clicks (SendInput).
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds (must be non-negative).</param>
    /// <param name="intervalMs">Pause between the two clicks in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and DIP offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when doubleClickHuman succeeds.</returns>
    public Task DoubleClickHumanAsync(
        int durationMs,
        int pressMs = 50,
        int intervalMs = 80,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(pressMs);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMs);
        var opts = AgentConnection.ValidateHumanMouseOptions(options);
        return RunActionAsync(
            FailureSteps.DoubleClickHuman,
            id => _session.Connection.DoubleClickHumanAsync(id, durationMs, pressMs, intervalMs, opts, cancellationToken),
            cancellationToken,
            detail: id => $"{id};durationMs={durationMs}"
        );
    }

    /// <summary>
    /// Waits until this element is actionable, then drags to <paramref name="toAutomationId"/> along an eased trajectory (SendInput).
    /// </summary>
    /// <param name="toAutomationId">Drop target automation id.</param>
    /// <param name="durationMs">Drag duration in milliseconds (must be non-negative).</param>
    /// <param name="moveDurationMs">Optional duration to move to the source before pressing (must be non-negative).</param>
    /// <param name="holdMs">Optional dwell duration after pressing and before releasing (must be non-negative).</param>
    /// <param name="options">Optional trajectory settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dragHuman succeeds.</returns>
    public Task DragHumanAsync(
        string toAutomationId,
        int durationMs,
        int moveDurationMs = 0,
        int holdMs = 30,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toAutomationId);
        return DragHumanAsync(Selector.ByAutomationId(toAutomationId), durationMs, moveDurationMs, holdMs, options, cancellationToken);
    }

    /// <summary>
    /// Waits until this element is actionable, then drags to <paramref name="to"/> along an eased trajectory (SendInput).
    /// </summary>
    /// <param name="to">Drop target selector.</param>
    /// <param name="durationMs">Drag duration in milliseconds (must be non-negative).</param>
    /// <param name="moveDurationMs">Optional duration to move to the source before pressing (must be non-negative).</param>
    /// <param name="holdMs">Optional dwell duration after pressing and before releasing (must be non-negative).</param>
    /// <param name="options">Optional trajectory settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dragHuman succeeds.</returns>
    public Task DragHumanAsync(
        Selector to,
        int durationMs,
        int moveDurationMs = 0,
        int holdMs = 30,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(moveDurationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(holdMs);
        var opts = AgentConnection.ValidateHumanMouseOptions(options);
        var label = !string.IsNullOrWhiteSpace(to.AutomationId) ? to.AutomationId : to.Name ?? to.ControlType ?? "(selector)";
        return RunActionAsync(
            FailureSteps.DragHuman,
            target => _session.Connection.DragHumanAsync(target, to.ToQuery(), durationMs, moveDurationMs, holdMs, opts, cancellationToken),
            cancellationToken,
            detail: id => $"{id}->{label};durationMs={durationMs}"
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then scrolls the mouse wheel over it in paced steps (SendInput).
    /// </summary>
    /// <param name="delta">Total wheel delta.</param>
    /// <param name="steps">Number of wheel steps (must be positive).</param>
    /// <param name="intervalMs">Pause between wheel steps in milliseconds (must be non-negative).</param>
    /// <param name="moveDurationMs">Optional duration to move to the element before scrolling (must be non-negative).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when wheelHuman succeeds.</returns>
    public Task WheelHumanAsync(int delta, int steps, int intervalMs, int moveDurationMs = 0, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMs);
        ArgumentOutOfRangeException.ThrowIfNegative(moveDurationMs);
        return RunActionAsync(
            FailureSteps.WheelHuman,
            id => _session.Connection.WheelHumanAsync(id, delta, steps, intervalMs, moveDurationMs, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{delta}x{steps}"
        );
    }

    /// <summary>
    /// Waits until the element is present, its bounding box stabilizes across consecutive frames,
    /// and optionally verifies the click point is not occluded by another visual.
    /// </summary>
    /// <param name="stableFrames">Optional consecutive stationary sample count (&gt;= 2).</param>
    /// <param name="sampleInterval">Optional delay between samples.</param>
    /// <param name="checkOcclusion">Whether to verify visual hit-test occlusion.</param>
    /// <param name="tolerance">Optional maximum allowed bounds delta.</param>
    /// <param name="timeout">Optional maximum wait budget (defaults to <see cref="WaitOptions.ActionTimeout"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the element is stable (and unoccluded when requested).</returns>
    public Task WaitForStableAsync(
        int? stableFrames = null,
        TimeSpan? sampleInterval = null,
        bool checkOcclusion = false,
        double? tolerance = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default
    )
    {
        var opts = _session.WaitOptions;
        var resolvedFrames = stableFrames ?? opts.StableFrames;
        var resolvedIntervalMs = (int)Math.Max(0, (sampleInterval ?? opts.StabilitySampleInterval).TotalMilliseconds);
        var resolvedTimeoutMs = (int)Math.Max(1, Math.Min(int.MaxValue, (timeout ?? opts.ResolvedActionTimeout).TotalMilliseconds));
        var resolvedTolerance = tolerance ?? opts.StabilityTolerance;
        return RunActionAsync(
            FailureSteps.WaitForStable,
            id =>
                _session.Connection.WaitForStableAsync(
                    id,
                    resolvedFrames,
                    resolvedIntervalMs,
                    resolvedTimeoutMs,
                    checkOcclusion,
                    resolvedTolerance,
                    cancellationToken
                ),
            cancellationToken,
            detail: id => $"{id};frames={resolvedFrames};occlusion={checkOcclusion}"
        );
    }

    /// <summary>
    /// Waits until the element is present, then renders a non-hit-testable adorner highlight around it.
    /// </summary>
    /// <param name="durationMs">Optional auto-removal duration in milliseconds. Null or 0 keeps it until <see cref="GraftSession.ClearHighlightAsync"/>.</param>
    /// <param name="label">Optional caption label rendered above the highlight.</param>
    /// <param name="color">Optional border color string (e.g. <c>#FF3B30</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when highlight succeeds.</returns>
    public Task HighlightAsync(int? durationMs = null, string? label = null, string? color = null, CancellationToken cancellationToken = default)
    {
        if (durationMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "DurationMs must be zero or positive.");
        }

        return RunActionAsync(
            FailureSteps.Highlight,
            id => _session.Connection.HighlightAsync(id, durationMs, label, color, cancellationToken),
            cancellationToken,
            detail: id => label is null ? id : $"{id};label={label}"
        );
    }

    /// <summary>
    /// Waits until the element is actionable, then simulates dropping file paths onto it (<c>DataFormats.FileDrop</c>).
    /// </summary>
    /// <param name="paths">Non-empty list of file paths.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dropFiles succeeds.</returns>
    public Task DropFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("paths must contain at least one file path.", nameof(paths));
        }

        return RunActionAsync(
            FailureSteps.DropFiles,
            id => _session.Connection.DropFilesAsync(id, paths, cancellationToken),
            cancellationToken,
            detail: id => $"{id};count={paths.Count}"
        );
    }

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
    /// Waits until the element is present and actionable, then replaces its value.
    /// For <c>Slider</c>, <paramref name="value"/> is parsed as an invariant-culture double.
    /// </summary>
    /// <param name="value">Replacement text (empty string clears TextBox). Slider: invariant number string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setValue failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SetValueAsync(string value, CancellationToken cancellationToken = default) => SetValueAsync(value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then replaces its value.
    /// For <c>Slider</c>, <paramref name="value"/> is parsed as an invariant-culture double.
    /// </summary>
    /// <param name="value">Replacement text (empty string clears TextBox). Slider: invariant number string.</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setValue failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SetValueAsync(string value, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return RunTextInputAsync(
            FailureSteps.SetValue,
            id => _session.Connection.SetValueAsync(id, value, cancellationToken),
            value,
            redact,
            static (id, displayed) => $"{id}={displayed}",
            cancellationToken
        );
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
    /// Waits until the element is present and actionable, then types literal text.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when sendKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or sendKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SendKeysAsync(string text, CancellationToken cancellationToken = default) => SendKeysAsync(text, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types literal text.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="text"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when sendKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or sendKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SendKeysAsync(string text, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunTextInputAsync(
            FailureSteps.SendKeys,
            id => _session.Connection.SendKeysAsync(id, text, cancellationToken),
            text,
            redact,
            static (id, displayed) => $"{id}={displayed}",
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element is present and actionable, then types text one character at a time.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL). Existing text is left in place.</param>
    /// <param name="delay">Wait between Unicode scalars. Zero still types one scalar per input.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when typeHuman succeeds.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is negative or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="GraftException">Wait, resolve, or typeHuman failed (may include <see cref="GraftException.Report"/>).</exception>
    /// <remarks>
    /// The agent waits on its request thread, so the UI dispatcher can run debounce between characters.
    /// <see cref="SetValueAsync(string, CancellationToken)"/> and <see cref="SendKeysAsync(string, CancellationToken)"/> stay immediate.
    /// </remarks>
    public Task TypeHumanAsync(string text, TimeSpan delay, CancellationToken cancellationToken = default) =>
        TypeHumanAsync(text, delay, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types text one character at a time.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL). Existing text is left in place.</param>
    /// <param name="delay">Wait between Unicode scalars. Zero still types one scalar per input.</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="text"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when typeHuman succeeds.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is negative or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="GraftException">Wait, resolve, or typeHuman failed (may include <see cref="GraftException.Report"/>).</exception>
    /// <remarks>
    /// The agent waits on its request thread, so the UI dispatcher can run debounce between characters.
    /// <see cref="SetValueAsync(string, CancellationToken)"/> and <see cref="SendKeysAsync(string, CancellationToken)"/> stay immediate.
    /// </remarks>
    public Task TypeHumanAsync(string text, TimeSpan delay, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (delay < TimeSpan.Zero || delay.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(delay));
        }

        var delayMs = (int)delay.TotalMilliseconds;
        return RunTextInputAsync(
            FailureSteps.TypeHuman,
            id => _session.Connection.TypeHumanAsync(id, text, delayMs, cancellationToken),
            text,
            redact,
            (id, displayed) => $"{id}={displayed};delayMs={delayMs}",
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element is present and actionable, then presses one keyboard chord.
    /// </summary>
    /// <param name="keys">Chord DSL (e.g. <c>Control+A</c>, <c>Delete</c>). One call = one chord.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when pressKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, invalid chord, or pressKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task PressAsync(string keys, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);

        try
        {
            _ = KeyChordParser.Parse(keys);
        }
        catch (ArgumentException ex)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
        }

        return RunActionAsync(
            FailureSteps.PressKeys,
            id => _session.Connection.PressKeysAsync(id, keys, cancellationToken),
            cancellationToken,
            expected: keys,
            detail: id => $"{id}={keys}"
        );
    }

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
    /// Waits until the list/combo is actionable, then selects the item at
    /// <paramref name="index"/> (auto scroll/realize when needed).
    /// </summary>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or select failed.</exception>
    public Task SelectAsync(int index, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return RunActionAsync(
            FailureSteps.Select,
            id => _session.Connection.SelectAsync(id, index, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{index}]"
        );
    }

    /// <summary>
    /// Waits until the list/combo is actionable, then selects the item whose name equals
    /// <paramref name="key"/>.
    /// </summary>
    /// <param name="key">Item display / automation name (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or select failed.</exception>
    public Task SelectAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RunActionAsync(
            FailureSteps.Select,
            id => _session.Connection.SelectByKeyAsync(id, key, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[key={key}]"
        );
    }

    /// <summary>
    /// Waits until the TreeView is actionable, then expands along a slash-separated AutomationId
    /// path and selects the leaf.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId segments (root TreeView not included).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectTree succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectTree failed.</exception>
    public Task SelectTreeAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunActionAsync(
            FailureSteps.SelectTree,
            id => _session.Connection.SelectTreeAsync(id, path, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{path}"
        );
    }

    /// <summary>
    /// Waits until the ListBox or DataGrid is actionable, then replaces multi-selection with
    /// <paramref name="indexes"/> (auto scroll/realize when needed). Empty clears.
    /// </summary>
    /// <param name="indexes">Zero-based item indexes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMany succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectMany failed.</exception>
    public Task SelectManyAsync(IReadOnlyList<int> indexes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        return RunActionAsync(
            FailureSteps.SelectMany,
            id => _session.Connection.SelectManyAsync(id, indexes, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{string.Join(',', indexes)}]"
        );
    }

    /// <summary>
    /// Waits until the menu root is actionable, then selects a slash-separated AutomationId path.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId segments (this query is the Menu / ContextMenu root).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMenu succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectMenu failed.</exception>
    public Task SelectMenuAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunActionAsync(
            FailureSteps.SelectMenu,
            id => _session.Connection.SelectMenuAsync(id, path, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{path}"
        );
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(int row, int column, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return GetCellTextCoreAsync(row, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return GetCellTextCoreAsync(row, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, int column, string value, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SetCellValueCoreAsync(row, column, columnKey: null, value, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, string columnKey, string value, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SetCellValueCoreAsync(row, column: null, columnKey, value, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(int row, int column, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SelectCellCoreAsync(row, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SelectCellCoreAsync(row, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects the row whose cell at
    /// <paramref name="columnKey"/> equals <paramref name="value"/>.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public Task SelectRowAsync(string columnKey, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(value);
        return RunActionAsync(
            FailureSteps.SelectRow,
            id => _session.Connection.SelectRowAsync(id, columnKey, value, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{columnKey}={value}]"
        );
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then clicks a column header (sort UI).
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickColumnHeader succeeds.</returns>
    public Task ClickColumnHeaderAsync(string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return RunActionAsync(
            FailureSteps.ClickColumnHeader,
            id => _session.Connection.ClickColumnHeaderAsync(id, columnKey, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{columnKey}"
        );
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then adds a new row.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when addRow succeeds.</returns>
    public Task AddRowAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.AddRow, id => _session.Connection.AddRowAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then deletes selected rows.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when deleteSelectedRows succeeds.</returns>
    public Task DeleteSelectedRowsAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.DeleteSelectedRows, id => _session.Connection.DeleteSelectedRowsAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the DataGrid cell text equals <paramref name="expectedText"/> (column index).
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the cell never matches in time.
    /// </exception>
    public Task ExpectCellTextAsync(int row, int column, string expectedText, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return ExpectCellTextCoreAsync(row, column, columnKey: null, expectedText, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid cell text equals <paramref name="expectedText"/> (column Header).
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the cell never matches in time.
    /// </exception>
    public Task ExpectCellTextAsync(int row, string columnKey, string expectedText, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return ExpectCellTextCoreAsync(row, column: null, columnKey, expectedText, cancellationToken);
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

    /// <summary>
    /// Waits until the element's <c>name</c> equals <paramref name="expectedName"/>.
    /// </summary>
    /// <param name="expectedName">Expected tree node name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the name differs after the element is found;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// Includes <see cref="GraftException.Report"/> with diagnostics attachments when available.
    /// </exception>
    public Task<TreeNode> ExpectNameAsync(string expectedName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedName);
        return ExpectAsync(
            FailureSteps.ExpectName,
            expectedName,
            node => (string.Equals(node.Name, expectedName, StringComparison.Ordinal), node.Name),
            actual => $"Expected name '{expectedName}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name '{expectedName}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's tree <c>selected</c> equals <paramref name="expectedSelected"/>.
    /// </summary>
    /// <param name="expectedSelected">Expected selection state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectSelectedAsync(bool expectedSelected, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedSelected, static node => node.Selected, FailureSteps.ExpectSelected, "selected", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>expanded</c> equals <paramref name="expectedExpanded"/>.
    /// </summary>
    /// <param name="expectedExpanded">Expected expand state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectExpandedAsync(bool expectedExpanded, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedExpanded, static node => node.Expanded, FailureSteps.ExpectExpanded, "expanded", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>checked</c> equals <paramref name="expectedChecked"/>.
    /// </summary>
    /// <param name="expectedChecked">Expected checked state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectCheckedAsync(bool expectedChecked, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedChecked, static node => node.Checked, FailureSteps.ExpectChecked, "checked", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>enabled</c> equals <paramref name="expectedEnabled"/>.
    /// </summary>
    /// <param name="expectedEnabled">Expected enabled state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectEnabledAsync(bool expectedEnabled, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedEnabled, static node => (bool?)node.Enabled, FailureSteps.ExpectEnabled, "enabled", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>visible</c> equals <paramref name="expectedVisible"/>.
    /// </summary>
    /// <param name="expectedVisible">Expected visible state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectVisibleAsync(bool expectedVisible, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedVisible, static node => (bool?)node.Visible, FailureSteps.ExpectVisible, "visible", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>focused</c> is <c>true</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectFocusedAsync(CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expected: true, static node => node.Focused, FailureSteps.ExpectFocused, "focused", cancellationToken);

    /// <summary>
    /// Waits until the element's <c>name</c> contains <paramref name="substring"/>.
    /// </summary>
    /// <param name="substring">Expected non-empty ordinal substring.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectNameContainsAsync(string substring, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(substring);
        return ExpectAsync(
            FailureSteps.ExpectNameContains,
            substring,
            node => (node.Name.Contains(substring, StringComparison.Ordinal), node.Name),
            actual => $"Expected name to contain '{substring}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name containing '{substring}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's <c>name</c> matches <paramref name="pattern"/>.
    /// </summary>
    /// <param name="pattern">.NET regular expression pattern.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public async Task<TreeNode> ExpectNameMatchesAsync(string pattern, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        if (_call.Value is null)
        {
            return await InCallAsync(() => ExpectNameMatchesAsync(pattern, cancellationToken)).ConfigureAwait(false);
        }

        var regex = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline, NameMatchTimeout);
        try
        {
            return await ExpectAsync(
                    FailureSteps.ExpectNameMatches,
                    pattern,
                    node => (regex.IsMatch(node.Name), node.Name),
                    actual => $"Expected name to match /{pattern}/ but was '{actual}'.",
                    seconds =>
                        string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name matching /{pattern}/."),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ActionTimeout,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Regex /{pattern}/ timed out after {NameMatchTimeout.TotalSeconds:0.###}s while matching element name."
                    ),
                    FailureSteps.ExpectNameMatches,
                    expected: pattern,
                    actual: ex.Input,
                    timedOut: true,
                    treeRoot: Call.SuccessRoot,
                    innerException: ex,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until the element's tree <c>value</c> equals <paramref name="expectedValue"/>.
    /// </summary>
    /// <param name="expectedValue">Expected tree value (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the value differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectValueAsync(string expectedValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedValue);
        return ExpectAsync(
            FailureSteps.ExpectValue,
            expectedValue,
            node => (node.Value is not null && string.Equals(node.Value, expectedValue, StringComparison.Ordinal), node.Value ?? "n/a"),
            actual => $"Expected value '{expectedValue}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for value '{expectedValue}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's open ToolTip display text equals <paramref name="expectedToolTip"/>.
    /// </summary>
    /// <param name="expectedToolTip">Expected ToolTip text (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when a mismatched ToolTip is observed until timeout, or
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectToolTipAsync(string expectedToolTip, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedToolTip);
        return ExpectAsync(
            FailureSteps.ExpectToolTip,
            expectedToolTip,
            node => (node.ToolTip is not null && string.Equals(node.ToolTip, expectedToolTip, StringComparison.Ordinal), node.ToolTip ?? "n/a"),
            actual => $"Expected toolTip '{expectedToolTip}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for toolTip '{expectedToolTip}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element is present in the visual tree.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when found.</returns>
    public Task<TreeNode> WaitForAsync(CancellationToken cancellationToken = default) => WaitForCoreAsync(recordSuccess: true, cancellationToken);

    /// <summary>
    /// Waits until the element is present and returns its display text (<see cref="TreeNode.Name"/>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The element name/text.</returns>
    public async Task<string> GetTextAsync(CancellationToken cancellationToken = default)
    {
        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        return node.Name;
    }

    /// <summary>
    /// Waits until the element is present and returns its value (<see cref="TreeNode.Value"/>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The element value, or <see langword="null"/> when unavailable.</returns>
    public async Task<string?> GetValueAsync(CancellationToken cancellationToken = default)
    {
        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        return node.Value;
    }

    /// <summary>
    /// Counts all elements currently matching this query (including chained relative steps).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of matched nodes in the current visual tree snapshot.</returns>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
        return ResolveAllNodes(tree.Root).Count;
    }

    /// <summary>
    /// Returns whether the element is currently present and visible (without waiting).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if found and visible; <see langword="false"/> if not found or hidden.</returns>
    public async Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => IsVisibleAsync(cancellationToken)).ConfigureAwait(false);
        }

        try
        {
            var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
            var node = ResolveNode(tree.Root);
            return node.Visible;
        }
        catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns whether the element is currently present and enabled (without waiting).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if found and enabled; <see langword="false"/> if not found or disabled.</returns>
    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => IsEnabledAsync(cancellationToken)).ConfigureAwait(false);
        }

        try
        {
            var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
            var node = ResolveNode(tree.Root);
            return node.Enabled;
        }
        catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// Waits until the element is present (<see cref="WaitForAsync"/> / ExpectTimeout), then captures a PNG clip of it.
    /// Open ToolTips and Popup overlays of this element or its descendants are composited in screen space.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">Wait, resolve, or screenshot failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<Screenshot> ScreenshotAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => ScreenshotAsync(cancellationToken)).ConfigureAwait(false);
        }

        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        var target = TargetFor(node);
        try
        {
            var (meta, pngBytes) = await _session.Connection.ScreenshotAsync(target, cancellationToken).ConfigureAwait(false);
            var shot = new Screenshot(meta.Format, meta.Width, meta.Height, pngBytes);
            await RecordSuccessAsync(FailureSteps.Screenshot, $"{shot.Width}x{shot.Height}:{shot.PngBytes.Length}", cancellationToken, shot.PngBytes)
                .ConfigureAwait(false);
            return shot;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await CreateFailureAsync(ex.Code, ex.Message, FailureSteps.Screenshot, cancellationToken: cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until the element is not found or not visible.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the element is gone.</returns>
    public async Task ExpectGoneAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await ExpectGoneAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                })
                .ConfigureAwait(false);
            return;
        }

        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        TreeNode? lastRoot = null;
        string? lastActual = null;
        var gone = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var node = ResolveNode(tree.Root);
                        if (!node.Visible)
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectGone, "not-visible", ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual = $"visible={node.Visible}";
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound)
                    {
                        await RecordSuccessAsync(FailureSteps.ExpectGone, "not-found", ct).ConfigureAwait(false);
                        return true;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ActionFailed or GraftErrorCodes.ElementAmbiguous)
                    {
                        if (ex.Code is GraftErrorCodes.ElementAmbiguous)
                        {
                            lastActual = ex.Message;
                        }

                        // Keep polling.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (gone)
        {
            return;
        }

        var goneTimeoutMessage =
            string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for element to be gone")
            + (lastActual is null ? "." : $" ({lastActual}).");
        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                goneTimeoutMessage,
                FailureSteps.ExpectGone,
                actual: lastActual,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    private Task<string> GetCellTextCoreAsync(int row, int? column, string? columnKey, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.GetCellText,
            id =>
                columnKey is null
                    ? _session.Connection.GetCellTextAsync(id, row, column!.Value, cancellationToken)
                    : _session.Connection.GetCellTextAsync(id, row, columnKey, cancellationToken),
            cancellationToken,
            detail: (id, _) => columnKey is null ? $"{id}[{row},{column}]" : $"{id}[{row},{columnKey}]"
        );

    private Task SetCellValueCoreAsync(int row, int? column, string? columnKey, string value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        return RunActionAsync(
            FailureSteps.SetCellValue,
            id =>
                columnKey is null
                    ? _session.Connection.SetCellValueAsync(id, row, column!.Value, value, cancellationToken)
                    : _session.Connection.SetCellValueAsync(id, row, columnKey, value, cancellationToken),
            cancellationToken,
            expected: value,
            detail: id => columnKey is null ? $"{id}[{row},{column}]={value}" : $"{id}[{row},{columnKey}]={value}"
        );
    }

    private Task SelectCellCoreAsync(int row, int? column, string? columnKey, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.SelectCell,
            id =>
                columnKey is null
                    ? _session.Connection.SelectCellAsync(id, row, column!.Value, cancellationToken)
                    : _session.Connection.SelectCellAsync(id, row, columnKey, cancellationToken),
            cancellationToken,
            detail: id => columnKey is null ? $"{id}[{row},{column}]" : $"{id}[{row},{columnKey}]"
        );

    private async Task ExpectCellTextCoreAsync(int row, int? column, string? columnKey, string expectedText, CancellationToken cancellationToken)
    {
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await ExpectCellTextCoreAsync(row, column, columnKey, expectedText, cancellationToken).ConfigureAwait(false);
                    return true;
                })
                .ConfigureAwait(false);
            return;
        }

        ArgumentNullException.ThrowIfNull(expectedText);
        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        SelectorQuery? host = null;
        string? lastActual = null;
        TreeNode? lastRoot = null;
        var sawCell = false;
        var matched = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        if (host is null)
                        {
                            var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                            lastRoot = tree.Root;
                            var node = ResolveNode(tree.Root);
                            if (!node.Enabled || !node.Visible)
                            {
                                return false;
                            }

                            host = TargetFor(node);
                        }

                        var actual = columnKey is null
                            ? await _session.Connection.GetCellTextAsync(host, row, column!.Value, ct).ConfigureAwait(false)
                            : await _session.Connection.GetCellTextAsync(host, row, columnKey, ct).ConfigureAwait(false);
                        sawCell = true;
                        if (string.Equals(actual, expectedText, StringComparison.Ordinal))
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectCellText, expectedText, ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual = actual;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        if (ex.Code is GraftErrorCodes.ElementNotFound)
                        {
                            host = null;
                        }

                        // Still waiting for the cell / grid to be ready.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (matched)
        {
            return;
        }

        if (sawCell && lastActual is not null)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ExpectFailed,
                    $"Expected cell text '{expectedText}' but was '{lastActual}'.",
                    FailureSteps.ExpectCellText,
                    expected: expectedText,
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for cell text '{expectedText}'."),
                FailureSteps.ExpectCellText,
                expected: expectedText,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    private Task<TreeNode> ExpectBoolPropertyAsync(
        bool expected,
        Func<TreeNode, bool?> getter,
        string step,
        string propertyName,
        CancellationToken cancellationToken
    )
    {
        var expectedText = expected ? "true" : "false";
        return ExpectAsync(
            step,
            expectedText,
            node =>
            {
                var actual = getter(node);
                var text = actual is null ? "n/a" : (actual.Value ? "true" : "false");
                return (actual is { } value && value == expected, text);
            },
            actual => $"Expected {propertyName} '{expectedText}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for {propertyName} '{expectedText}'."),
            cancellationToken
        );
    }

    private async Task<TreeNode> ExpectAsync(
        string step,
        string expected,
        Func<TreeNode, (bool Ok, string? Actual)> check,
        Func<string, string> mismatchMessage,
        Func<double, string> timeoutMessage,
        CancellationToken cancellationToken
    )
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => ExpectAsync(step, expected, check, mismatchMessage, timeoutMessage, cancellationToken))
                .ConfigureAwait(false);
        }

        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        string? lastActual = null;
        TreeNode? lastRoot = null;
        var sawElement = false;
        TreeNode? matched = null;
        var found = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var node = ResolveNode(tree.Root);
                        sawElement = true;
                        var (ok, actual) = check(node);
                        if (ok)
                        {
                            await RecordSuccessAsync(step, expected, ct).ConfigureAwait(false);
                            matched = node;
                            return true;
                        }

                        lastActual = actual;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        // Still waiting for the element to appear / tree to be ready.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (found)
        {
            return matched!;
        }

        if (sawElement && lastActual is not null)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ExpectFailed,
                    mismatchMessage(lastActual),
                    step,
                    expected: expected,
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                timeoutMessage(timeout.TotalSeconds),
                step,
                expected: expected,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    private async Task<bool> PollUntilAsync(TimeSpan timeout, Func<CancellationToken, Task<bool>> attempt, CancellationToken cancellationToken)
    {
        var poll = _session.WaitOptions.ResolvedPollInterval;
        var started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started) < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await attempt(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            var remaining = timeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < poll ? remaining : poll, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private async Task<TreeNode> WaitForCoreAsync(bool recordSuccess, CancellationToken cancellationToken)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => WaitForCoreAsync(recordSuccess, cancellationToken)).ConfigureAwait(false);
        }

        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        TreeNode? lastRoot = null;
        TreeNode? found = null;
        var matched = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var node = ResolveNode(tree.Root);
                        if (recordSuccess)
                        {
                            await RecordSuccessAsync(FailureSteps.WaitFor, node.AutomationId, ct).ConfigureAwait(false);
                        }

                        found = node;
                        return true;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        // Keep polling.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (matched)
        {
            return found!;
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for element to appear."),
                FailureSteps.WaitFor,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    internal bool LastInputRedacted => _lastInputRedacted;

    private async Task RunTextInputAsync(
        string step,
        Func<SelectorQuery, Task> send,
        string input,
        bool redact,
        Func<string, string, string> detail,
        CancellationToken cancellationToken
    )
    {
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await RunTextInputAsync(step, send, input, redact, detail, cancellationToken).ConfigureAwait(false);
                    return true;
                })
                .ConfigureAwait(false);
            return;
        }

        _lastInputRedacted = redact;
        var (target, node) = await RequireTargetNodeAsync(cancellationToken).ConfigureAwait(false);
        var shouldRedact = redact || string.Equals(node.ControlType, "PasswordBox", StringComparison.Ordinal);
        _lastInputRedacted = shouldRedact;
        var recorded = shouldRedact ? OperationLog.RedactedValue : input;
        var label = DescribeQuery(target);
        try
        {
            await send(target).ConfigureAwait(false);
            await RecordSuccessAsync(step, detail(label, recorded), cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await CreateFailureAsync(ex.Code, ex.Message, step, expected: recorded, cancellationToken: cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }
    }

    private Task RunActionAsync(
        string step,
        Func<SelectorQuery, Task> send,
        CancellationToken cancellationToken,
        string? expected = null,
        Func<string, string>? detail = null
    ) =>
        RunActionAsync<object?>(
            step,
            async target =>
            {
                await send(target).ConfigureAwait(false);
                return null;
            },
            cancellationToken,
            expected,
            detail is null ? null : (id, _) => detail(id)
        );

    private async Task<T> RunActionAsync<T>(
        string step,
        Func<SelectorQuery, Task<T>> send,
        CancellationToken cancellationToken,
        string? expected = null,
        Func<string, T, string>? detail = null,
        bool recordSuccess = true
    )
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => RunActionAsync(step, send, cancellationToken, expected, detail, recordSuccess)).ConfigureAwait(false);
        }

        var target = await RequireTargetAsync(cancellationToken).ConfigureAwait(false);
        var label = DescribeQuery(target);
        try
        {
            var waitOpts = _session.WaitOptions;
            if ((waitOpts.RequireStable || waitOpts.RequireUnoccluded) && ActionabilityCheckedSteps.Contains(step))
            {
                var timeoutMs = (int)Math.Max(1, Math.Min(int.MaxValue, waitOpts.ResolvedActionTimeout.TotalMilliseconds));
                var intervalMs = (int)Math.Max(0, waitOpts.StabilitySampleInterval.TotalMilliseconds);
                await _session
                    .Connection.WaitForStableAsync(
                        target,
                        waitOpts.RequireStable ? waitOpts.StableFrames : 2,
                        intervalMs,
                        timeoutMs,
                        waitOpts.RequireUnoccluded,
                        waitOpts.StabilityTolerance,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            if (_session.TimelineOptions?.AutoHighlight == true && ActionabilityCheckedSteps.Contains(step))
            {
                try
                {
                    await _session
                        .Connection.HighlightAsync(target, Math.Max(0, _session.TimelineOptions.HighlightDurationMs), step, null, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (GraftException)
                {
                    // Auto-highlight is purely visual and must not fail the action itself.
                }
            }

            var result = await send(target).ConfigureAwait(false);
            if (recordSuccess)
            {
                await RecordSuccessAsync(step, detail?.Invoke(label, result) ?? label, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await CreateFailureAsync(ex.Code, ex.Message, step, expected: expected, cancellationToken: cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }
    }

    private Task<string> SendActionAsync(string step, Func<SelectorQuery, Task> send, CancellationToken cancellationToken) =>
        RunActionAsync(
            step,
            async target =>
            {
                await send(target).ConfigureAwait(false);
                return DescribeQuery(target);
            },
            cancellationToken,
            recordSuccess: false
        );

    private async Task<SelectorQuery> RequireTargetAsync(CancellationToken cancellationToken)
    {
        var (target, _) = await RequireTargetNodeAsync(cancellationToken).ConfigureAwait(false);
        return target;
    }

    private async Task<(SelectorQuery Target, TreeNode Node)> RequireTargetNodeAsync(CancellationToken cancellationToken)
    {
        var node = await WaitForActionableAsync(cancellationToken).ConfigureAwait(false);
        return (TargetFor(node), node);
    }

    private SelectorQuery TargetFor(TreeNode node)
    {
        if (_relativeSteps.Count == 0)
        {
            return Call.EffectiveSelector.ToQuery();
        }

        var root = Call.SuccessRoot;
        if (!string.IsNullOrWhiteSpace(node.AutomationId))
        {
            var idQuery = new SelectorQuery { AutomationId = node.AutomationId };
            if (root is null)
            {
                return idQuery;
            }

            var (idIndex, idCount) = SelectorScoring.Place(root, node, idQuery);
            if (idCount == 1 && idIndex == 0)
            {
                return idQuery;
            }

            return DisambiguateTarget(root, node, idQuery);
        }

        var query = new SelectorQuery
        {
            Name = string.IsNullOrWhiteSpace(node.Name) ? null : node.Name,
            ControlType = string.IsNullOrWhiteSpace(node.ControlType) ? null : node.ControlType,
        };
        if (root is null || !query.HasCriterion)
        {
            return query;
        }

        return DisambiguateTarget(root, node, query);
    }

    private static SelectorQuery DisambiguateTarget(TreeNode root, TreeNode node, SelectorQuery baseQuery)
    {
        var near = TreeSelector.FindAncestors(root, node)?.LastOrDefault(static id => !string.IsNullOrWhiteSpace(id));
        var query = near is null
            ? baseQuery
            : new SelectorQuery
            {
                AutomationId = baseQuery.AutomationId,
                Name = baseQuery.Name,
                ControlType = baseQuery.ControlType,
                NearAutomationId = near,
            };

        var (index, count) = SelectorScoring.Place(root, node, query);
        if (count == 1 && index == 0)
        {
            return query;
        }

        if (count > 1 && index >= 0)
        {
            return new SelectorQuery
            {
                AutomationId = query.AutomationId,
                Name = query.Name,
                ControlType = query.ControlType,
                NearAutomationId = query.NearAutomationId,
                Nth = index,
            };
        }

        var (baseIndex, baseCount) = SelectorScoring.Place(root, node, baseQuery);
        if (baseCount > 1 && baseIndex >= 0)
        {
            return new SelectorQuery
            {
                AutomationId = baseQuery.AutomationId,
                Name = baseQuery.Name,
                ControlType = baseQuery.ControlType,
                NearAutomationId = baseQuery.NearAutomationId,
                Nth = baseIndex,
            };
        }

        return baseQuery;
    }

    private static string DescribeQuery(SelectorQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.AutomationId))
        {
            return query.AutomationId;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Name))
        {
            parts.Add($"name={query.Name}");
        }

        if (!string.IsNullOrWhiteSpace(query.ControlType))
        {
            parts.Add($"controlType={query.ControlType}");
        }

        if (!string.IsNullOrWhiteSpace(query.NearAutomationId))
        {
            parts.Add($"near={query.NearAutomationId}");
        }

        if (query.Nth is { } nth)
        {
            parts.Add($"nth={nth}");
        }

        return parts.Count == 0 ? "(selector)" : string.Join(',', parts);
    }

    private async Task<TreeNode> WaitForActionableAsync(CancellationToken cancellationToken)
    {
        var timeout = _session.WaitOptions.ResolvedActionTimeout;
        string? lastActual = null;
        TreeNode? lastRoot = null;
        var sawNotActionable = false;
        TreeNode? actionable = null;
        var found = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var node = ResolveNode(tree.Root);
                        if (node.Enabled && node.Visible)
                        {
                            actionable = node;
                            return true;
                        }

                        lastActual = $"enabled={node.Enabled}, visible={node.Visible}";
                        sawNotActionable = true;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        // Keep polling.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (found)
        {
            return actionable!;
        }

        if (sawNotActionable && lastActual is not null)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element is not actionable ({lastActual}).",
                    FailureSteps.Wait,
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for an actionable element."),
                FailureSteps.Wait,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    private Task<GraftException> CreateFailureAsync(
        string code,
        string message,
        string step,
        string? expected = null,
        string? actual = null,
        bool timedOut = false,
        TreeNode? treeRoot = null,
        Exception? innerException = null,
        CancellationToken cancellationToken = default
    )
    {
        Call.SuccessRoot = null;
        return _session.Reports.CreateAsync(
            code,
            message,
            step,
            BuildReportSelector(),
            expected,
            actual,
            timedOut,
            treeRoot,
            tree =>
            {
                if (tree is null)
                {
                    return null;
                }

                var proposed = SelectorHealer.ProposeCandidates(tree, _selector);
                return proposed.Count == 0 ? null : proposed;
            },
            innerException,
            cancellationToken
        );
    }

    private FailureReportSelector BuildReportSelector()
    {
        var baseSelector = FailureReportSelector.FromSelector(_selector);
        if (_relativeSteps.Count == 0)
        {
            return baseSelector;
        }

        var steps = new List<FailureReportRelativeStep>(_relativeSteps.Count);
        foreach (var step in _relativeSteps)
        {
            switch (step)
            {
                case ChildStep child:
                    steps.Add(new FailureReportRelativeStep { Kind = "child", Selector = FailureReportSelector.FromSelector(child.Selector) });
                    break;
                case SiblingStep sibling:
                    steps.Add(new FailureReportRelativeStep { Kind = "sibling", Selector = FailureReportSelector.FromSelector(sibling.Selector) });
                    break;
                case NthStep nth:
                    steps.Add(new FailureReportRelativeStep { Kind = "nth", Index = nth.Index });
                    break;
            }
        }

        return new FailureReportSelector
        {
            AutomationId = baseSelector.AutomationId,
            Name = baseSelector.Name,
            ControlType = baseSelector.ControlType,
            NearAutomationId = baseSelector.NearAutomationId,
            Nth = baseSelector.Nth,
            RelativeSteps = steps,
        };
    }

    private Task<ElementIdentity> ScrollIntoViewCoreAsync(int? index, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.ScrollIntoView,
            id => _session.Connection.ScrollIntoViewAsync(id, index, cancellationToken),
            cancellationToken,
            detail: (id, identity) => index is null ? id : $"{id}[{index}]->{identity.AutomationId}"
        );

    private async Task RecordSuccessAsync(string action, string? detail, CancellationToken cancellationToken, byte[]? pngBytes = null)
    {
        if (Call.SuccessRoot is not null)
        {
            _session.TreeBaseline.Remember(Call.SuccessRoot);
            Call.SuccessRoot = null;
        }

        _session.OperationLog.Record(action, detail);
        if (_session.Timeline is not null)
        {
            await _session.Timeline.CaptureAfterAsync(action, detail, cancellationToken, pngBytes).ConfigureAwait(false);
        }
    }

    private TreeNode ResolveNode(TreeNode root)
    {
        Call.SuccessRoot = root;
        TreeNode node;
        try
        {
            node = TreeSelector.Resolve(root, Call.EffectiveSelector);
        }
        catch (GraftException ex) when (ex.Code == GraftErrorCodes.ElementNotFound && !Call.HealApplied)
        {
            if (!SelectorHealer.TryGetAutoHeal(root, Call.EffectiveSelector, out var healed))
            {
                throw;
            }

            Call.EffectiveSelector = healed;
            Call.HealApplied = true;
            _session.OperationLog.Record("heal", DescribeSelector(healed));
            node = TreeSelector.Resolve(root, Call.EffectiveSelector);
        }

        for (var i = 0; i < _relativeSteps.Count; )
        {
            var step = _relativeSteps[i];
            var nth = i + 1 < _relativeSteps.Count && _relativeSteps[i + 1] is NthStep n ? n.Index : (int?)null;

            switch (step)
            {
                case ChildStep child:
                    node = TreeSelector.ResolveChild(node, child.Selector, nth);
                    i += nth is null ? 1 : 2;
                    break;
                case SiblingStep sibling:
                    node = TreeSelector.ResolveSibling(root, node, sibling.Selector, nth);
                    i += nth is null ? 1 : 2;
                    break;
                case NthStep alone:
                    // Positional among siblings of current (same parent).
                    node = TreeSelector.ResolveSibling(root, node, new Selector(), alone.Index);
                    i++;
                    break;
                default:
                    i++;
                    break;
            }
        }

        return node;
    }

    private IReadOnlyList<TreeNode> ResolveAllNodes(TreeNode root)
    {
        var nodes = TreeSelector.ResolveAll(root, _selector);
        for (var i = 0; i < _relativeSteps.Count && nodes.Count > 0; )
        {
            var step = _relativeSteps[i];
            var nth = i + 1 < _relativeSteps.Count && _relativeSteps[i + 1] is NthStep n ? n.Index : (int?)null;
            var next = new List<TreeNode>();
            switch (step)
            {
                case ChildStep child:
                    foreach (var current in nodes)
                    {
                        next.AddRange(TreeSelector.ResolveChildren(current, child.Selector, nth));
                    }

                    i += nth is null ? 1 : 2;
                    break;
                case SiblingStep sibling:
                    foreach (var current in nodes)
                    {
                        next.AddRange(TreeSelector.ResolveSiblings(root, current, sibling.Selector, nth));
                    }

                    i += nth is null ? 1 : 2;
                    break;
                case NthStep alone:
                    if (alone.Index >= 0 && alone.Index < nodes.Count)
                    {
                        next.Add(nodes[alone.Index]);
                    }

                    i++;
                    break;
                default:
                    next.AddRange(nodes);
                    i++;
                    break;
            }

            nodes = next;
        }

        return nodes;
    }

    private ElementQuery ReplaceLastRelative(RelativeStep step)
    {
        var steps = new List<RelativeStep>(_relativeSteps);
        steps[^1] = step;
        return new ElementQuery(_session, _selector, steps);
    }

    private static Selector WithNth(Selector selector, int index) =>
        new()
        {
            AutomationId = selector.AutomationId,
            Name = selector.Name,
            ControlType = selector.ControlType,
            NearAutomationId = selector.NearAutomationId,
            Nth = index,
        };

    private ElementQuery WithRelative(RelativeStep step)
    {
        var steps = new List<RelativeStep>(_relativeSteps.Count + 1);
        steps.AddRange(_relativeSteps);
        steps.Add(step);
        return new ElementQuery(_session, _selector, steps);
    }

    internal abstract record RelativeStep;

    internal sealed record ChildStep(Selector Selector) : RelativeStep;

    internal sealed record SiblingStep(Selector Selector) : RelativeStep;

    internal sealed record NthStep(int Index) : RelativeStep;

    private static string DescribeSelector(Selector selector)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(selector.AutomationId))
        {
            parts.Add($"automationId={selector.AutomationId}");
        }

        if (!string.IsNullOrWhiteSpace(selector.Name))
        {
            parts.Add($"name={selector.Name}");
        }

        if (!string.IsNullOrWhiteSpace(selector.ControlType))
        {
            parts.Add($"controlType={selector.ControlType}");
        }

        if (!string.IsNullOrWhiteSpace(selector.NearAutomationId))
        {
            parts.Add($"near={selector.NearAutomationId}");
        }

        return string.Join(',', parts);
    }

    private async Task<T> InCallAsync<T>(Func<Task<T>> body)
    {
        var state = new CallState(_selector);
        _call.Value = state;
        try
        {
            return await body().ConfigureAwait(false);
        }
        finally
        {
            _call.Value = null;
        }
    }

    private CallState Call => _call.Value ?? throw new InvalidOperationException("An element query call is not active.");

    /// <summary>
    /// Mutable resolve state for one call.
    /// </summary>
    /// <remarks>
    /// A self-heal stays here and does not stick to the query.
    /// </remarks>
    private sealed class CallState
    {
        public CallState(Selector selector) => EffectiveSelector = selector;

        public Selector EffectiveSelector { get; set; }

        public bool HealApplied { get; set; }

        public TreeNode? SuccessRoot { get; set; }
    }
}
