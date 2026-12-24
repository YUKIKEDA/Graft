using System.Diagnostics;
using System.Globalization;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Presence, actionability, and disappearance waits for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the element is present in the visual tree.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when found.</returns>
    public Task<TreeNode> WaitForAsync(CancellationToken cancellationToken = default) => WaitForCoreAsync(recordSuccess: true, cancellationToken);

    /// <summary>
    /// Waits for a transient element (such as a toast or notification) to appear, captures its node,
    /// and optionally waits for it to disappear.
    /// </summary>
    /// <param name="options">Optional appear/disappear timeouts, disappearance toggle, and node predicate.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The <see cref="TreeNode"/> captured during the appearance phase.</returns>
    /// <exception cref="GraftException">
    /// <c>action.timeout</c> with <see cref="FailureSteps.WaitForTransient"/> when either the appear or disappear phase times out.
    /// </exception>
    public async Task<TreeNode> WaitForTransientAsync(TransientWaitOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => WaitForTransientAsync(options, cancellationToken)).ConfigureAwait(false);
        }

        var appearOptions = options?.Appear ?? _session.WaitOptions;
        var disappearOptions = options?.Disappear ?? _session.WaitOptions;
        var expectDisappear = options?.ExpectDisappear ?? true;
        var predicate = options?.Predicate;

        var appearTimeout = appearOptions.ResolvedExpectTimeout;
        var appearPoll = appearOptions.ResolvedPollInterval;
        TreeNode? lastRoot = null;
        TreeNode? captured = null;
        string? lastActual = null;

        var appeared = await PollUntilAsync(
                appearTimeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        Call.SuccessRoot = tree.Root;

                        if (predicate is null)
                        {
                            var node = ResolveNode(tree.Root);
                            if (!node.Visible)
                            {
                                lastActual = "visible=False";
                                return false;
                            }

                            captured = node;
                            return true;
                        }

                        var nodes = ResolveAllEffectiveNodes(tree.Root);
                        if (nodes.Count == 0)
                        {
                            lastActual = "not-found";
                            return false;
                        }

                        var visibleNodes = nodes.Where(static n => n.Visible).ToList();
                        if (visibleNodes.Count == 0)
                        {
                            lastActual = "visible=False";
                            return false;
                        }

                        var matching = visibleNodes.Where(predicate).ToList();
                        if (matching.Count == 0)
                        {
                            lastActual = $"predicate=false (name='{visibleNodes[0].Name}')";
                            return false;
                        }

                        if (matching.Count > 1)
                        {
                            throw await CreateFailureAsync(
                                    GraftErrorCodes.ElementAmbiguous,
                                    $"Multiple visible elements matched selector and predicate ({matching.Count}).",
                                    FailureSteps.WaitForTransient,
                                    expected: "appear",
                                    actual: $"matching={matching.Count}",
                                    treeRoot: lastRoot,
                                    cancellationToken: ct
                                )
                                .ConfigureAwait(false);
                        }

                        captured = matching[0];
                        return true;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        lastActual = ex.Code == GraftErrorCodes.ElementNotFound ? "not-found" : ex.Message;
                        return false;
                    }
                },
                cancellationToken,
                appearPoll
            )
            .ConfigureAwait(false);

        if (!appeared)
        {
            var appearTimeoutMessage =
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timed out after {appearTimeout.TotalSeconds:0.###}s waiting for transient element to appear"
                ) + (lastActual is null ? "." : $" ({lastActual}).");
            throw await CreateFailureAsync(
                    GraftErrorCodes.ActionTimeout,
                    appearTimeoutMessage,
                    FailureSteps.WaitForTransient,
                    expected: "appear",
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (expectDisappear)
        {
            var disappearTimeout = disappearOptions.ResolvedExpectTimeout;
            var disappearPoll = disappearOptions.ResolvedPollInterval;
            lastActual = null;
            var disappeared = await PollUntilAsync(
                    disappearTimeout,
                    async ct =>
                    {
                        try
                        {
                            var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                            lastRoot = tree.Root;
                            Call.SuccessRoot = tree.Root;

                            var nodes = ResolveAllEffectiveNodes(tree.Root);
                            var visibleNodes = nodes.Where(static n => n.Visible).ToList();
                            if (visibleNodes.Count == 0)
                            {
                                return true;
                            }

                            if (predicate is not null)
                            {
                                var stillMatching = visibleNodes.Where(predicate).ToList();
                                if (stillMatching.Count == 0)
                                {
                                    return true;
                                }

                                lastActual =
                                    stillMatching.Count == 1
                                        ? $"visible=True, name='{stillMatching[0].Name}'"
                                        : $"Multiple matching elements still visible ({stillMatching.Count}).";
                                return false;
                            }

                            lastActual =
                                visibleNodes.Count == 1
                                    ? $"visible=True, name='{visibleNodes[0].Name}'"
                                    : $"Multiple elements still visible ({visibleNodes.Count}).";
                            return false;
                        }
                        catch (GraftException ex) when (ex.Code is GraftErrorCodes.ActionFailed)
                        {
                            return false;
                        }
                    },
                    cancellationToken,
                    disappearPoll
                )
                .ConfigureAwait(false);

            if (!disappeared)
            {
                var disappearTimeoutMessage =
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Timed out after {disappearTimeout.TotalSeconds:0.###}s waiting for transient element to disappear"
                    ) + (lastActual is null ? "." : $" ({lastActual}).");
                throw await CreateFailureAsync(
                        GraftErrorCodes.ActionTimeout,
                        disappearTimeoutMessage,
                        FailureSteps.WaitForTransient,
                        expected: "disappear",
                        actual: lastActual,
                        timedOut: true,
                        treeRoot: lastRoot,
                        cancellationToken: cancellationToken
                    )
                    .ConfigureAwait(false);
            }
        }

        var label = !string.IsNullOrWhiteSpace(captured!.AutomationId) ? captured.AutomationId : captured.Name;
        await RecordSuccessAsync(FailureSteps.WaitForTransient, $"{label};disappeared={(expectDisappear ? "true" : "false")}", cancellationToken)
            .ConfigureAwait(false);
        return captured;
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
        var resolved = ResolveStabilityParams(opts, stableFrames, sampleInterval, tolerance, timeout, checkStability: true);
        var totalBudget = TimeSpan.FromMilliseconds(resolved.TimeoutMs);
        var started = Stopwatch.GetTimestamp();
        return RunActionAsync(
            FailureSteps.WaitForStable,
            async id =>
            {
                var remainingMs = RemainingTimeoutMs(started, totalBudget);
                if (remainingMs <= 0)
                {
                    throw new GraftException(
                        GraftErrorCodes.ActionTimeout,
                        string.Create(CultureInfo.InvariantCulture, $"Timed out after {totalBudget.TotalSeconds:0.###}s waiting for stable element.")
                    );
                }

                await _session
                    .Connection.WaitForStableAsync(
                        id,
                        resolved.StableFrames,
                        resolved.IntervalMs,
                        remainingMs,
                        checkOcclusion,
                        resolved.Tolerance,
                        checkStability: true,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            },
            cancellationToken,
            detail: id => $"{id};frames={resolved.StableFrames};occlusion={checkOcclusion}",
            actionTimeout: totalBudget,
            startedTimestamp: started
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
                        Call.SuccessRoot = tree.Root;
                        var nodes = ResolveAllNodes(tree.Root);
                        if (nodes.Count == 0)
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectGone, "not-found", ct).ConfigureAwait(false);
                            return true;
                        }

                        var visibleNodes = nodes.Where(static node => node.Visible).ToList();
                        if (visibleNodes.Count == 0)
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectGone, "not-visible", ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual =
                            visibleNodes.Count == 1
                                ? $"visible={visibleNodes[0].Visible}"
                                : $"Multiple elements matched selector ({visibleNodes.Count} visible).";
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ActionFailed)
                    {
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

    private async Task<TreeNode> WaitForActionableAsync(CancellationToken cancellationToken, TimeSpan? timeoutOverride = null)
    {
        var timeout = timeoutOverride ?? _session.WaitOptions.ResolvedActionTimeout;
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
}
