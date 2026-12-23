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
}
