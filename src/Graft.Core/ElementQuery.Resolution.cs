using System.Diagnostics;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Action dispatch, polling, self-heal, and tree resolution helpers for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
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

    private async Task<bool> PollUntilAsync(
        TimeSpan timeout,
        Func<CancellationToken, Task<bool>> attempt,
        CancellationToken cancellationToken,
        TimeSpan? pollInterval = null
    )
    {
        var poll = pollInterval ?? _session.WaitOptions.ResolvedPollInterval;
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
        if (_relativeSteps.Count == 0 && !Call.EffectiveSelector.HasFilter)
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

    private TreeNode ResolveNode(TreeNode root)
    {
        Call.SuccessRoot = root;
        var baseNodes = TreeSelector.ResolveAll(root, Call.EffectiveSelector);
        if (baseNodes.Count == 0 && !Call.HealApplied && !Call.EffectiveSelector.HasFilter)
        {
            if (SelectorHealer.TryGetAutoHeal(root, Call.EffectiveSelector, out var healed))
            {
                Call.EffectiveSelector = healed;
                Call.HealApplied = true;
                _session.OperationLog.Record("heal", DescribeSelector(healed));
                baseNodes = TreeSelector.ResolveAll(root, Call.EffectiveSelector);
            }
        }

        var nodes = ApplyRelativeSteps(root, baseNodes);
        if (nodes.Count == 0)
        {
            throw new GraftException(GraftErrorCodes.ElementNotFound, "No element scored at or above the selector threshold.");
        }

        if (nodes.Count > 1)
        {
            throw new GraftException(GraftErrorCodes.ElementAmbiguous, $"Multiple elements matched selector ({nodes.Count}).");
        }

        return nodes[0];
    }

    private IReadOnlyList<TreeNode> ResolveAllNodes(TreeNode root)
    {
        var nodes = TreeSelector.ResolveAll(root, _selector);
        return ApplyRelativeSteps(root, nodes);
    }

    private IReadOnlyList<TreeNode> ApplyRelativeSteps(TreeNode root, IReadOnlyList<TreeNode> initialNodes)
    {
        // Validate Filter steps upfront so invalid nested selectors fail even when the base query matches nothing.
        foreach (var step in _relativeSteps)
        {
            if (step is FilterStep filter)
            {
                TreeSelector.ValidateFilter(filter.Has, filter.HasText);
            }
        }

        var nodes = initialNodes;
        for (var i = 0; i < _relativeSteps.Count && nodes.Count > 0; )
        {
            var step = _relativeSteps[i];
            var nextNth = i + 1 < _relativeSteps.Count && _relativeSteps[i + 1] is NthStep n ? n.Index : (int?)null;
            var next = new List<TreeNode>();
            switch (step)
            {
                case ChildStep child:
                    if (nextNth is { } childNth && child.Selector.Nth is null)
                    {
                        foreach (var current in nodes)
                        {
                            next.AddRange(TreeSelector.ResolveChildren(current, child.Selector));
                        }

                        next = childNth >= 0 && childNth < next.Count ? [next[childNth]] : [];
                    }
                    else
                    {
                        foreach (var current in nodes)
                        {
                            next.AddRange(TreeSelector.ResolveChildren(current, child.Selector, nextNth));
                        }
                    }

                    i += nextNth is null ? 1 : 2;
                    break;
                case SiblingStep sibling:
                    if (nextNth is { } siblingNth && sibling.Selector.Nth is null)
                    {
                        foreach (var current in nodes)
                        {
                            next.AddRange(TreeSelector.ResolveSiblings(root, current, sibling.Selector));
                        }

                        next = siblingNth >= 0 && siblingNth < next.Count ? [next[siblingNth]] : [];
                    }
                    else
                    {
                        foreach (var current in nodes)
                        {
                            next.AddRange(TreeSelector.ResolveSiblings(root, current, sibling.Selector, nextNth));
                        }
                    }

                    i += nextNth is null ? 1 : 2;
                    break;
                case FilterStep filter:
                    foreach (var current in nodes)
                    {
                        if (TreeSelector.MatchesFilter(root, current, filter.Has, filter.HasText))
                        {
                            next.Add(current);
                        }
                    }

                    i++;
                    break;
                case NthStep alone:
                    if (alone.Index >= 0 && alone.Index < nodes.Count)
                    {
                        next.Add(nodes[alone.Index]);
                    }

                    i++;
                    break;
                case LastStep:
                    next.Add(nodes[^1]);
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
}
