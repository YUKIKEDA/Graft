using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core.Selectors;

/// <summary>
/// Resolves a <see cref="Selector"/> against a visual tree via scoring.
/// </summary>
public static class TreeSelector
{
    /// <summary>
    /// Finds the unique best-scoring node at or above the threshold.
    /// </summary>
    /// <param name="root">Tree root (typically getTree root).</param>
    /// <param name="selector">Composite selector.</param>
    /// <returns>The matched node.</returns>
    /// <exception cref="GraftException">
    /// <c>selector.invalid</c>, <c>element.notFound</c>, or <c>element.ambiguous</c>.
    /// </exception>
    public static TreeNode Resolve(TreeNode root, Selector selector)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(selector);

        if (!selector.HasFilter)
        {
            try
            {
                return SelectorScoring.Resolve(root, selector.ToQuery());
            }
            catch (SelectorMatchException ex)
            {
                throw new GraftException(ex.Code, ex.Message);
            }
        }

        ValidateSelector(selector);
        var tied = FindBestTies([root], [], selector);
        if (tied.Count == 0)
        {
            throw new GraftException(GraftErrorCodes.ElementNotFound, "No element scored at or above the selector threshold.");
        }

        if (selector.Nth is { } nth)
        {
            if (nth >= tied.Count)
            {
                throw new GraftException(GraftErrorCodes.ElementNotFound, $"Selector.Nth {nth} is out of range (count={tied.Count}).");
            }

            return tied[nth];
        }

        if (tied.Count > 1)
        {
            throw new GraftException(GraftErrorCodes.ElementAmbiguous, $"Multiple elements tied for best selector score ({tied.Count} matches).");
        }

        return tied[0];
    }

    /// <summary>
    /// Returns all nodes tied for the best score at or above the threshold, or an empty list when none match.
    /// </summary>
    /// <param name="root">Tree root (typically getTree root).</param>
    /// <param name="selector">Composite selector.</param>
    /// <returns>Matching nodes in tree order.</returns>
    /// <exception cref="GraftException"><c>selector.invalid</c>.</exception>
    public static IReadOnlyList<TreeNode> ResolveAll(TreeNode root, Selector selector)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(selector);

        if (!selector.HasFilter)
        {
            try
            {
                return SelectorScoring.ResolveAll(root, selector.ToQuery());
            }
            catch (SelectorMatchException ex)
            {
                throw new GraftException(ex.Code, ex.Message);
            }
        }

        ValidateSelector(selector);
        var tied = FindBestTies([root], [], selector);
        if (tied.Count == 0)
        {
            return [];
        }

        if (selector.Nth is { } nth)
        {
            return nth < tied.Count ? [tied[nth]] : [];
        }

        return tied;
    }

    /// <summary>
    /// Picks a unique child of <paramref name="parent"/> matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="parent">Parent node.</param>
    /// <param name="selector">Child criteria (Name / ControlType / AutomationId).</param>
    /// <param name="nth">Optional zero-based index among matches.</param>
    /// <returns>Matched child.</returns>
    public static TreeNode ResolveChild(TreeNode parent, Selector selector, int? nth = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(selector);
        return ResolveAmong(parent.Children, selector, nth, "child", []);
    }

    internal static IReadOnlyList<TreeNode> ResolveChildren(TreeNode root, TreeNode parent, Selector selector, int? nth = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(selector);
        var ancestors = selector.Has is null ? [] : WithParent(FindAncestors(root, parent), parent);
        return FilterAmong(parent.Children, selector, nth, ancestors);
    }

    /// <summary>
    /// Picks a unique sibling of <paramref name="node"/> matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="root">Tree root (to locate parent).</param>
    /// <param name="node">Current node.</param>
    /// <param name="selector">Sibling criteria.</param>
    /// <param name="nth">Optional zero-based index among matches.</param>
    /// <returns>Matched sibling.</returns>
    public static TreeNode ResolveSibling(TreeNode root, TreeNode node, Selector selector, int? nth = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(selector);

        if (!TryFindParent(root, node, out var parent) || parent is null)
        {
            throw new GraftException(GraftErrorCodes.ElementNotFound, "Current element has no parent; cannot resolve sibling.");
        }

        var siblings = parent.Children.Where(c => !SameNode(c, node)).ToList();
        var ancestors = selector.Has is null ? [] : WithParent(FindAncestors(root, parent), parent);
        return ResolveAmong(siblings, selector, nth, "sibling", ancestors);
    }

    internal static IReadOnlyList<TreeNode> ResolveSiblings(TreeNode root, TreeNode node, Selector selector, int? nth = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(selector);

        if (!TryFindParent(root, node, out var parent) || parent is null)
        {
            return [];
        }

        var siblings = parent.Children.Where(c => !SameNode(c, node)).ToList();
        var ancestors = selector.Has is null ? [] : WithParent(FindAncestors(root, parent), parent);
        return FilterAmong(siblings, selector, nth, ancestors);
    }

    /// <summary>
    /// Computes the score for a single node (testing / diagnostics).
    /// </summary>
    /// <param name="node">Candidate node.</param>
    /// <param name="selector">Selector.</param>
    /// <param name="ancestorAutomationIds">Automation ids of ancestors (root → parent).</param>
    /// <returns>Score contribution for this node.</returns>
    public static int Score(TreeNode node, Selector selector, IReadOnlyList<string>? ancestorAutomationIds = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(selector);

        return SelectorScoring.Score(node, selector.ToQuery(), ancestorAutomationIds);
    }

    internal static void ValidateFilter(Selector? has, string? hasText)
    {
        if (hasText is not null && string.IsNullOrWhiteSpace(hasText))
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector.HasText must be non-empty when specified.");
        }

        if (has is not null)
        {
            ValidateSelector(has);
        }
    }

    internal static bool MatchesFilter(TreeNode root, TreeNode candidate, Selector? has, string? hasText)
    {
        ValidateFilter(has, hasText);
        var ancestors = has is null ? [] : (FindAncestors(root, candidate) ?? []);
        return MatchesFilterCore(candidate, has, hasText, ancestors);
    }

    internal static IReadOnlyList<string>? FindAncestors(TreeNode root, TreeNode target)
    {
        List<string>? found = null;
        void Walk(TreeNode node, List<string> ancestors)
        {
            if (found is not null)
            {
                return;
            }

            if (SameNode(node, target))
            {
                found = ancestors;
                return;
            }

            var next = new List<string>(ancestors) { node.AutomationId };
            foreach (var child in node.Children)
            {
                Walk(child, next);
            }
        }

        Walk(root, []);
        return found;
    }

    internal static bool SameNode(TreeNode a, TreeNode b) =>
        ReferenceEquals(a, b)
        || (a.RuntimeId != 0 && a.RuntimeId == b.RuntimeId && string.Equals(a.AutomationId, b.AutomationId, StringComparison.Ordinal));

    internal static void ValidateSelector(Selector selector)
    {
        if (!HasMatchCriterion(selector))
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector must specify at least one criterion.");
        }

        if (selector.Nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector.Nth must be >= 0 when specified.");
        }

        ValidateFilter(selector.Has, selector.HasText);
    }

    internal static void ValidateRelativeSelector(Selector selector)
    {
        if (selector.Nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector.Nth must be >= 0 when specified.");
        }

        if (!HasMatchCriterion(selector) && selector.Nth is null)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector must specify at least one criterion.");
        }

        ValidateFilter(selector.Has, selector.HasText);
    }

    private static IReadOnlyList<string> WithParent(IReadOnlyList<string>? parentAncestors, TreeNode parent) =>
        parentAncestors is null ? [parent.AutomationId] : [.. parentAncestors, parent.AutomationId];

    private static List<TreeNode> FindBestTies(IReadOnlyList<TreeNode> roots, IReadOnlyList<string> initialAncestors, Selector selector)
    {
        var candidates = new List<(TreeNode Node, int Score)>();
        foreach (var root in roots)
        {
            WalkFiltered(root, initialAncestors, selector, candidates);
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        var bestScore = candidates.Max(c => c.Score);
        return candidates.Where(c => c.Score == bestScore).Select(c => c.Node).ToList();
    }

    private static void WalkFiltered(TreeNode node, IReadOnlyList<string> ancestors, Selector selector, List<(TreeNode Node, int Score)> candidates)
    {
        var score = SelectorScoring.Score(node, selector.ToQuery(), ancestors);
        if (score >= SelectorWeights.Threshold && MatchesFilterCore(node, selector.Has, selector.HasText, ancestors))
        {
            candidates.Add((node, score));
        }

        if (node.Children.Count == 0)
        {
            return;
        }

        var nextAncestors = new List<string>(ancestors) { node.AutomationId };
        foreach (var child in node.Children)
        {
            WalkFiltered(child, nextAncestors, selector, candidates);
        }
    }

    private static bool MatchesFilterCore(TreeNode candidate, Selector? has, string? hasText, IReadOnlyList<string> ancestors)
    {
        if (hasText is not null && !ContainsText(candidate, hasText))
        {
            return false;
        }

        if (has is not null)
        {
            if (candidate.Children.Count == 0)
            {
                return false;
            }

            var descendantAncestors = new List<string>(ancestors) { candidate.AutomationId };
            var tied = FindBestTies(candidate.Children, descendantAncestors, has);
            if (has.Nth is { } nth)
            {
                return nth < tied.Count;
            }

            return tied.Count > 0;
        }

        return true;
    }

    private static bool ContainsText(TreeNode node, string text)
    {
        if (node.Name.Contains(text, StringComparison.Ordinal) || (node.Value is not null && node.Value.Contains(text, StringComparison.Ordinal)))
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (ContainsText(child, text))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<TreeNode> FilterAmong(IReadOnlyList<TreeNode> nodes, Selector selector, int? nth, IReadOnlyList<string> ancestors)
    {
        ValidateRelativeSelector(selector);
        if (nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector.Nth must be >= 0 when specified.");
        }

        var index = nth ?? selector.Nth;
        var filtered = HasMatchCriterion(selector);
        if (!filtered && index is null)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector must specify at least one criterion.");
        }

        var matches = filtered
            ? nodes.Where(node => Score(node, selector) > 0 && MatchesFilterCore(node, selector.Has, selector.HasText, ancestors)).ToList()
            : nodes.Where(node => MatchesFilterCore(node, selector.Has, selector.HasText, ancestors)).ToList();
        if (index is { } i)
        {
            return i < matches.Count ? [matches[i]] : [];
        }

        return matches;
    }

    private static TreeNode ResolveAmong(IReadOnlyList<TreeNode> nodes, Selector selector, int? nth, string label, IReadOnlyList<string> ancestors)
    {
        ValidateRelativeSelector(selector);
        if (nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector.Nth must be >= 0 when specified.");
        }

        var index = nth ?? selector.Nth;
        var filtered = HasMatchCriterion(selector);
        if (!filtered && index is null)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector must specify at least one criterion.");
        }

        var matches = filtered
            ? nodes.Where(node => Score(node, selector) > 0 && MatchesFilterCore(node, selector.Has, selector.HasText, ancestors)).ToList()
            : nodes.Where(node => MatchesFilterCore(node, selector.Has, selector.HasText, ancestors)).ToList();

        if (index is { } i)
        {
            if (i >= matches.Count)
            {
                throw new GraftException(GraftErrorCodes.ElementNotFound, $"No {label} at Nth {i} (count={matches.Count}).");
            }

            return matches[i];
        }

        if (matches.Count == 0)
        {
            throw new GraftException(GraftErrorCodes.ElementNotFound, $"No matching {label} element.");
        }

        if (matches.Count > 1)
        {
            throw new GraftException(GraftErrorCodes.ElementAmbiguous, $"Multiple matching {label} elements ({matches.Count}).");
        }

        return matches[0];
    }

    private static bool HasMatchCriterion(Selector selector) =>
        !string.IsNullOrWhiteSpace(selector.AutomationId)
        || !string.IsNullOrWhiteSpace(selector.Name)
        || !string.IsNullOrWhiteSpace(selector.ControlType)
        || !string.IsNullOrWhiteSpace(selector.NearAutomationId);

    private static bool TryFindParent(TreeNode root, TreeNode target, out TreeNode? parent)
    {
        parent = null;
        foreach (var child in root.Children)
        {
            if (SameNode(child, target))
            {
                parent = root;
                return true;
            }

            if (TryFindParent(child, target, out parent))
            {
                return true;
            }
        }

        return false;
    }
}
