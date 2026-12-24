using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Selector formatting, failure report creation, and timeline recording helpers for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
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

    private Task<GraftException> CreateFailureAsync(
        string code,
        string message,
        string step,
        string? expected = null,
        string? actual = null,
        bool timedOut = false,
        TreeNode? treeRoot = null,
        Exception? innerException = null,
        CancellationToken cancellationToken = default,
        bool redactDiagnostics = false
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
            cancellationToken,
            redactDiagnostics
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
                case DescendantStep descendant:
                    steps.Add(
                        new FailureReportRelativeStep { Kind = "descendant", Selector = FailureReportSelector.FromSelector(descendant.Selector) }
                    );
                    break;
                case SiblingStep sibling:
                    steps.Add(new FailureReportRelativeStep { Kind = "sibling", Selector = FailureReportSelector.FromSelector(sibling.Selector) });
                    break;
                case FilterStep filter:
                    steps.Add(
                        new FailureReportRelativeStep
                        {
                            Kind = "filter",
                            Selector = filter.Has is null ? null : FailureReportSelector.FromSelector(filter.Has),
                            Text = filter.HasText,
                        }
                    );
                    break;
                case LastStep:
                    steps.Add(new FailureReportRelativeStep { Kind = "last" });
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
            Has = baseSelector.Has,
            HasText = baseSelector.HasText,
            Child = baseSelector.Child,
            Descendant = baseSelector.Descendant,
            RelativeSteps = steps,
        };
    }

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
}
