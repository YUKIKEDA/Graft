using Graft.Core.Selectors;
using Graft.Protocol;

namespace Graft.Core.Scenario;

/// <summary>
/// Deduplicates screenshot target selectors and assigns collision-free target identifiers.
/// </summary>
internal sealed class ScreenshotTargetRegistry
{
    private readonly List<ScreenshotTarget> _targets = [];
    private readonly Dictionary<string, string> _idsByKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedIds = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the registered targets in first-seen order.
    /// </summary>
    public IReadOnlyList<ScreenshotTarget> Targets => _targets;

    /// <summary>
    /// Validates that <paramref name="selector"/> can cross the wire as a screenshot annotation target.
    /// </summary>
    /// <param name="selector">Selector to validate.</param>
    /// <param name="paramName">Parameter name reported when validation throws.</param>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="selector"/> uses <see cref="Selector.Has"/>, <see cref="Selector.HasText"/>, <see cref="Selector.Child"/>, or <see cref="Selector.Descendant"/>, or specifies no criteria.</exception>
    public static void Validate(Selector selector, string paramName = "selector")
    {
        ArgumentNullException.ThrowIfNull(selector, paramName);

        if (selector.HasFilter)
        {
            throw new ArgumentException(
                "Selectors with Has, HasText, Child, or Descendant filters cannot be used as screenshot annotation targets.",
                paramName
            );
        }

        if (!selector.HasAnyCriterion())
        {
            throw new ArgumentException("Selector must specify at least one of automationId, name, controlType, or nearAutomationId.", paramName);
        }

        if (selector.Nth is < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, selector.Nth, "Selector nth must be non-negative.");
        }
    }

    /// <summary>
    /// Registers <paramref name="selector"/> and returns its stable target identifier.
    /// </summary>
    /// <param name="selector">Wire-compatible selector without Core-side filters.</param>
    /// <param name="paramName">Parameter name reported when validation throws.</param>
    /// <returns>The unique or deduplicated target identifier.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="selector"/> uses <see cref="Selector.Has"/>, <see cref="Selector.HasText"/>, <see cref="Selector.Child"/>, or <see cref="Selector.Descendant"/>, or specifies no criteria.</exception>
    public string Register(Selector selector, string paramName = "selector")
    {
        Validate(selector, paramName);

        var query = selector.ToQuery();
        var key = BuildKey(query);
        if (_idsByKey.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var id = !string.IsNullOrWhiteSpace(query.AutomationId) && _usedIds.Add(query.AutomationId) ? query.AutomationId : AllocateFallbackId();

        _idsByKey[key] = id;
        _targets.Add(new ScreenshotTarget { Id = id, Selector = query });
        return id;
    }

    internal static string BuildKey(SelectorQuery query) =>
        $"{query.AutomationId}\0{query.Name}\0{query.ControlType}\0{query.NearAutomationId}\0{query.Nth}";

    private string AllocateFallbackId()
    {
        var index = _targets.Count;
        while (true)
        {
            var candidate = $"target-{index++}";
            if (_usedIds.Add(candidate))
            {
                return candidate;
            }
        }
    }
}
