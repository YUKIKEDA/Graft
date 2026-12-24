using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Lazy element query: wait + resolve against getTree, then act or expect.
/// </summary>
/// <remarks>
/// <see cref="Child"/>, <see cref="Descendant"/>, <see cref="Sibling"/>, <see cref="Filter"/>, <see cref="Has"/>, <see cref="HasText"/>, <see cref="First"/>, <see cref="Last"/>, <see cref="Nth"/>, <see cref="WithWaitOptions"/>, and <see cref="WithTimeout"/> return a new query.
/// A self-heal applies only for the rest of the call that found it. The next call on the same query starts from the original selector, so reusing a query matches a fresh one.
/// </remarks>
public sealed partial class ElementQuery
{
    internal static readonly TimeSpan NameMatchTimeout = TimeSpan.FromSeconds(1);

    private readonly AsyncLocal<CallState?> _call = new();

    private readonly SessionContext _session;

    private readonly Selector _selector;

    private readonly IReadOnlyList<RelativeStep> _relativeSteps;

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
    /// Narrows to a strict descendant matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Descendant criteria.</param>
    /// <returns>A new query scoped to the descendant.</returns>
    public ElementQuery Descendant(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return WithRelative(new DescendantStep(selector));
    }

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
    /// Narrows matches to elements containing a strict descendant matching <paramref name="has"/> and/or whose own or descendant <c>Name</c> or <c>Value</c> contains <paramref name="hasText"/> (ordinal).
    /// </summary>
    /// <param name="has">Optional descendant selector filter.</param>
    /// <param name="hasText">Optional ordinal substring to match against own or descendant <c>Name</c> or <c>Value</c>.</param>
    /// <returns>A new query with the filter step applied.</returns>
    /// <exception cref="ArgumentException">Neither <paramref name="has"/> nor <paramref name="hasText"/> was provided, or <paramref name="hasText"/> is whitespace.</exception>
    public ElementQuery Filter(Selector? has = null, string? hasText = null)
    {
        if (has is null && hasText is null)
        {
            throw new ArgumentException("Filter requires at least one of 'has' or 'hasText'.");
        }

        if (hasText is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hasText);
        }

        return WithRelative(new FilterStep(has, hasText));
    }

    /// <summary>
    /// Narrows matches to elements containing a strict descendant matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Descendant selector criteria.</param>
    /// <returns>A new query with the descendant filter applied.</returns>
    public ElementQuery Has(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return Filter(has: selector);
    }

    /// <summary>
    /// Narrows matches to elements whose own or descendant <c>Name</c> or <c>Value</c> contains <paramref name="text"/> (ordinal).
    /// </summary>
    /// <param name="text">Non-empty substring to match.</param>
    /// <returns>A new query with the text filter applied.</returns>
    public ElementQuery HasText(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return Filter(hasText: text);
    }

    /// <summary>
    /// Picks the first match among the current scope.
    /// </summary>
    /// <returns>A new query selecting index 0.</returns>
    public ElementQuery First() => Nth(0);

    /// <summary>
    /// Picks the last match among the current scope.
    /// </summary>
    /// <returns>A new query selecting the last matching element.</returns>
    public ElementQuery Last() => WithRelative(new LastStep());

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
            return new ElementQuery(_session, _selector.WithNth(index), _relativeSteps);
        }

        var last = _relativeSteps[^1];
        if (last is NthStep)
        {
            return ReplaceLastRelative(new NthStep(index));
        }

        return WithRelative(new NthStep(index));
    }

    /// <summary>
    /// Returns a new query bound to <paramref name="waitOptions"/>, preserving the selector and relative steps.
    /// </summary>
    /// <param name="waitOptions">Wait and polling options for the returned query.</param>
    /// <returns>A new query using <paramref name="waitOptions"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="waitOptions"/> is <see langword="null"/>.</exception>
    public ElementQuery WithWaitOptions(WaitOptions waitOptions)
    {
        ArgumentNullException.ThrowIfNull(waitOptions);
        return new ElementQuery(_session.WithWaitOptions(waitOptions), _selector, _relativeSteps);
    }

    /// <summary>
    /// Returns a new query whose action and expect timeouts are set to <paramref name="timeout"/>,
    /// preserving poll interval, stability settings, selector, and relative steps.
    /// </summary>
    /// <param name="timeout">Positive wait budget at most <c>4294967.294</c> seconds (<c>uint.MaxValue - 1</c> ms).</param>
    /// <returns>A new query with both <see cref="WaitOptions.ActionTimeout"/> and <see cref="WaitOptions.ExpectTimeout"/> set to <paramref name="timeout"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive or exceeds the maximum supported timeout.</exception>
    public ElementQuery WithTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > AgentConnection.MaxTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "Timeout must be positive and at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }

        var current = _session.WaitOptions;
        var updated = new WaitOptions
        {
            ActionTimeout = timeout,
            ExpectTimeout = timeout,
            PollInterval = current.PollInterval,
            RequireStable = current.RequireStable,
            RequireUnoccluded = current.RequireUnoccluded,
            StableFrames = current.StableFrames,
            StabilitySampleInterval = current.StabilitySampleInterval,
            StabilityTolerance = current.StabilityTolerance,
        };
        return new ElementQuery(_session.WithWaitOptions(updated), _selector, _relativeSteps);
    }

    internal static string ScrubSecret(string message, string secret) =>
        string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(message)
            ? message
            : message.Replace(secret, OperationLog.RedactedValue, StringComparison.Ordinal);

    private ElementQuery ReplaceLastRelative(RelativeStep step)
    {
        var steps = new List<RelativeStep>(_relativeSteps);
        steps[^1] = step;
        return new ElementQuery(_session, _selector, steps);
    }

    private ElementQuery WithRelative(RelativeStep step)
    {
        var steps = new List<RelativeStep>(_relativeSteps.Count + 1);
        steps.AddRange(_relativeSteps);
        steps.Add(step);
        return new ElementQuery(_session, _selector, steps);
    }

    internal abstract record RelativeStep;

    internal sealed record ChildStep(Selector Selector) : RelativeStep;

    internal sealed record DescendantStep(Selector Selector) : RelativeStep;

    internal sealed record SiblingStep(Selector Selector) : RelativeStep;

    internal sealed record FilterStep(Selector? Has, string? HasText) : RelativeStep;

    internal sealed record NthStep(int Index) : RelativeStep;

    internal sealed record LastStep : RelativeStep;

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
