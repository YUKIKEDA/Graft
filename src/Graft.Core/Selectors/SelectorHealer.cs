using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core.Selectors;

/// <summary>
/// Produces alternate selectors when the intended selector fails to resolve (Phase 4).
/// </summary>
public static class SelectorHealer
{
    /// <summary>
    /// Maximum number of candidates attached to a failure report.
    /// </summary>
    public const int MaxCandidates = 5;

    /// <summary>
    /// Reason for a criterion-subset (relaxed) candidate.
    /// </summary>
    public const string ReasonRelaxed = "relaxed";

    /// <summary>
    /// Reason for a Name + ControlType + Near identity candidate.
    /// </summary>
    public const string ReasonStableIdentity = "stableIdentity";

    /// <summary>
    /// Builds ranked healing candidates for <paramref name="failedSelector"/> against <paramref name="root"/>.
    /// </summary>
    /// <param name="root">Tree root.</param>
    /// <param name="failedSelector">Selector that failed to resolve.</param>
    /// <returns>Up to <see cref="MaxCandidates"/> candidates, highest score first.</returns>
    public static IReadOnlyList<HealingCandidate> ProposeCandidates(TreeNode root, Selector failedSelector)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(failedSelector);

        return CollectSuccessful(root, failedSelector)
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Reason, StringComparer.Ordinal)
            .Take(MaxCandidates)
            .Select(c => new HealingCandidate
            {
                Score = c.Score,
                Selector = FailureReportSelector.FromSelector(c.Selector),
                Reason = c.Reason,
            })
            .ToList();
    }

    /// <summary>
    /// Returns a unique high-confidence healed selector when auto-retry is safe.
    /// </summary>
    /// <param name="root">Tree root.</param>
    /// <param name="failedSelector">Selector that failed to resolve.</param>
    /// <param name="healed">Healed selector when the method returns <c>true</c>.</param>
    /// <returns>
    /// <c>true</c> when exactly one best-scoring <em>relaxed</em> candidate (a strict subset of the
    /// original criteria) uniquely resolves a node that has a non-empty automation id and score ≥ threshold.
    /// </returns>
    /// <remarks>
    /// Stable-identity candidates (Name + ControlType + Near of arbitrary tree nodes) are never
    /// auto-applied: they share nothing with the failed selector, so for a single-criterion
    /// selector such as <c>ByAutomationId</c> they could silently redirect the action to an
    /// unrelated element. They are still listed in <see cref="ProposeCandidates"/> for the report.
    /// </remarks>
    public static bool TryGetAutoHeal(TreeNode root, Selector failedSelector, out Selector healed)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(failedSelector);

        healed = null!;

        // Filtered selectors express relational intent that cannot be safely relaxed by dropping criteria.
        if (failedSelector.HasFilter)
        {
            return false;
        }

        // Only relaxed (criterion-subset) candidates are related to the failed selector by
        // construction; stable-identity suggestions are report-only.
        var pool = CollectSuccessful(root, failedSelector).Where(c => c.Reason == ReasonRelaxed).ToList();
        if (pool.Count == 0)
        {
            return false;
        }

        var bestScore = pool.Max(c => c.Score);
        if (bestScore < SelectorWeights.Threshold)
        {
            return false;
        }

        var top = pool.Where(c => c.Score == bestScore).ToList();
        if (top.Count != 1)
        {
            return false;
        }

        var winner = top[0];
        try
        {
            var node = TreeSelector.Resolve(root, winner.Selector);
            if (string.IsNullOrWhiteSpace(node.AutomationId))
            {
                return false;
            }
        }
        catch (GraftException)
        {
            return false;
        }

        healed = winner.Selector;
        return true;
    }

    private static List<(Selector Selector, int Score, string Reason)> CollectSuccessful(TreeNode root, Selector failedSelector)
    {
        var results = new List<(Selector Selector, int Score, string Reason)>();
        var seen = new HashSet<(string? AutomationId, string? Name, string? ControlType, string? NearAutomationId, int? Nth)>();

        foreach (var variant in EnumerateRelaxedVariants(failedSelector))
        {
            if (!TryResolveUnique(root, variant, out var score, out _))
            {
                continue;
            }

            if (!seen.Add(SelectorKey(variant)))
            {
                continue;
            }

            results.Add((variant, score, ReasonRelaxed));
        }

        foreach (var (selector, score) in EnumerateStableIdentityCandidates(root))
        {
            if (SelectorEquals(selector, failedSelector))
            {
                continue;
            }

            if (!seen.Add(SelectorKey(selector)))
            {
                continue;
            }

            results.Add((selector, score, ReasonStableIdentity));
        }

        return results;
    }

    private static IEnumerable<Selector> EnumerateRelaxedVariants(Selector original)
    {
        var slots = new List<(string Kind, string Value)>();
        AddSlot(slots, "automationId", original.AutomationId);
        AddSlot(slots, "name", original.Name);
        AddSlot(slots, "controlType", original.ControlType);
        AddSlot(slots, "near", original.NearAutomationId);

        if (slots.Count == 0)
        {
            yield break;
        }

        var fullMask = (1 << slots.Count) - 1;
        for (var mask = 1; mask <= fullMask; mask++)
        {
            if (mask == fullMask)
            {
                continue;
            }

            string? automationId = null;
            string? name = null;
            string? controlType = null;
            string? near = null;
            for (var i = 0; i < slots.Count; i++)
            {
                if ((mask & (1 << i)) == 0)
                {
                    continue;
                }

                switch (slots[i].Kind)
                {
                    case "automationId":
                        automationId = slots[i].Value;
                        break;
                    case "name":
                        name = slots[i].Value;
                        break;
                    case "controlType":
                        controlType = slots[i].Value;
                        break;
                    case "near":
                        near = slots[i].Value;
                        break;
                }
            }

            yield return new Selector
            {
                AutomationId = automationId,
                Name = name,
                ControlType = controlType,
                NearAutomationId = near,
                Nth = original.Nth,
            };
        }
    }

    private static void AddSlot(List<(string Kind, string Value)> slots, string kind, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            slots.Add((kind, value));
        }
    }

    private static IEnumerable<(Selector Selector, int Score)> EnumerateStableIdentityCandidates(TreeNode root)
    {
        foreach (var (node, ancestors) in WalkWithAncestors(root, []))
        {
            if (!node.Enabled || !node.Visible || string.IsNullOrWhiteSpace(node.AutomationId))
            {
                continue;
            }

            var name = NullIfWhiteSpace(node.Name);
            var controlType = NullIfWhiteSpace(node.ControlType);
            var near = ancestors.LastOrDefault(id => !string.IsNullOrWhiteSpace(id));
            if (name is null || controlType is null || near is null)
            {
                continue;
            }

            var selector = new Selector
            {
                Name = name,
                ControlType = controlType,
                NearAutomationId = near,
            };

            if (!TryResolveUnique(root, selector, out var score, out var resolved))
            {
                continue;
            }

            if (!string.Equals(resolved.AutomationId, node.AutomationId, StringComparison.Ordinal))
            {
                continue;
            }

            yield return (selector, score);
        }
    }

    private static bool TryResolveUnique(TreeNode root, Selector selector, out int score, out TreeNode resolved)
    {
        score = 0;
        resolved = null!;
        if (!selector.HasAnyCriterion())
        {
            return false;
        }

        try
        {
            var node = TreeSelector.Resolve(root, selector);
            var ancestors = TreeSelector.FindAncestors(root, node);
            score = TreeSelector.Score(node, selector, ancestors);
            if (score >= SelectorWeights.Threshold && !string.IsNullOrWhiteSpace(node.AutomationId))
            {
                resolved = node;
                return true;
            }

            return false;
        }
        catch (GraftException)
        {
            return false;
        }
    }

    private static IEnumerable<(TreeNode Node, IReadOnlyList<string> Ancestors)> WalkWithAncestors(TreeNode node, List<string> ancestors)
    {
        yield return (node, ancestors);
        var next = new List<string>(ancestors) { node.AutomationId };
        foreach (var child in node.Children)
        {
            foreach (var entry in WalkWithAncestors(child, next))
            {
                yield return entry;
            }
        }
    }

    private static (string? AutomationId, string? Name, string? ControlType, string? NearAutomationId, int? Nth) SelectorKey(Selector s) =>
        (NullIfWhiteSpace(s.AutomationId), NullIfWhiteSpace(s.Name), NullIfWhiteSpace(s.ControlType), NullIfWhiteSpace(s.NearAutomationId), s.Nth);

    private static bool SelectorEquals(Selector a, Selector b) =>
        string.Equals(NullIfWhiteSpace(a.AutomationId), NullIfWhiteSpace(b.AutomationId), StringComparison.Ordinal)
        && string.Equals(NullIfWhiteSpace(a.Name), NullIfWhiteSpace(b.Name), StringComparison.Ordinal)
        && string.Equals(NullIfWhiteSpace(a.ControlType), NullIfWhiteSpace(b.ControlType), StringComparison.Ordinal)
        && string.Equals(NullIfWhiteSpace(a.NearAutomationId), NullIfWhiteSpace(b.NearAutomationId), StringComparison.Ordinal)
        && a.Nth == b.Nth;

    private static string? NullIfWhiteSpace(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
