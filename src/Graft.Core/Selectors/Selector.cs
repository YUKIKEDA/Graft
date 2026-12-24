using Graft.Protocol;

namespace Graft.Core.Selectors;

/// <summary>
/// Composite selector scored against a <see cref="Protocol.Messages.TreeNode"/> tree.
/// </summary>
public sealed class Selector
{
    /// <summary>
    /// Maximum allowed nesting depth across <see cref="Has"/>, <see cref="Child"/>, and <see cref="Descendant"/> (root selector is depth 0).
    /// </summary>
    public const int MaxNestingDepth = 8;

    /// <summary>
    /// Gets the automation id criterion (exact match; hard when set).
    /// </summary>
    public string? AutomationId { get; init; }

    /// <summary>
    /// Gets the name criterion (exact match; hard when set).
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the control type criterion (exact match; hard when set).
    /// </summary>
    public string? ControlType { get; init; }

    /// <summary>
    /// Gets a near-path stub: score when an ancestor has this automation id.
    /// </summary>
    public string? NearAutomationId { get; init; }

    /// <summary>
    /// Gets an optional zero-based index among qualifying matches in tree order.
    /// </summary>
    public int? Nth { get; init; }

    /// <summary>
    /// Gets an optional descendant selector filter; matches only elements containing a strict descendant matching this selector.
    /// </summary>
    /// <remarks>
    /// Evaluated on the Core side over <c>getTree</c>; not sent on the wire protocol (v1).
    /// </remarks>
    public Selector? Has { get; init; }

    /// <summary>
    /// Gets an optional display-text filter; matches only elements whose own or descendant <c>Name</c> or <c>Value</c> contains this substring (ordinal).
    /// </summary>
    /// <remarks>
    /// Evaluated on the Core side over <c>getTree</c>; not sent on the wire protocol (v1).
    /// </remarks>
    public string? HasText { get; init; }

    /// <summary>
    /// Gets an optional direct child selector; narrows each matched element to matching direct children. Mutually exclusive with <see cref="Descendant"/>.
    /// </summary>
    /// <remarks>
    /// Evaluated on the Core side over <c>getTree</c>; not sent on the wire protocol (v1).
    /// </remarks>
    public Selector? Child { get; init; }

    /// <summary>
    /// Gets an optional strict descendant selector; narrows each matched element to matching descendants anywhere in its subtree. Mutually exclusive with <see cref="Child"/>.
    /// </summary>
    /// <remarks>
    /// Evaluated on the Core side over <c>getTree</c>; not sent on the wire protocol (v1).
    /// </remarks>
    public Selector? Descendant { get; init; }

    /// <summary>
    /// Creates a shorthand selector that matches <paramref name="automationId"/> only.
    /// </summary>
    /// <param name="automationId">Automation id to match.</param>
    /// <returns>A selector with hard automation id match.</returns>
    public static Selector ByAutomationId(string automationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationId);
        return new Selector { AutomationId = automationId };
    }

    /// <summary>
    /// Creates a shorthand selector that matches <paramref name="name"/> only.
    /// </summary>
    /// <param name="name">Automation / display name to match.</param>
    /// <returns>A selector with hard name match.</returns>
    public static Selector ByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Selector { Name = name };
    }

    /// <summary>
    /// Creates a shorthand selector that matches <paramref name="controlType"/> only.
    /// </summary>
    /// <param name="controlType">Control type label (e.g. <c>Button</c>).</param>
    /// <returns>A selector with hard control type match.</returns>
    public static Selector ByControlType(string controlType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlType);
        return new Selector { ControlType = controlType };
    }

    /// <summary>
    /// Returns a copy of this selector narrowed by a descendant selector and/or substring text match.
    /// </summary>
    /// <param name="has">Optional descendant selector filter.</param>
    /// <param name="hasText">Optional ordinal substring to match against own or descendant <c>Name</c> or <c>Value</c>.</param>
    /// <returns>A new selector with the filter applied.</returns>
    /// <exception cref="ArgumentException">Neither <paramref name="has"/> nor <paramref name="hasText"/> was provided, <paramref name="hasText"/> is whitespace, or <paramref name="has"/> or <paramref name="hasText"/> is already set on this selector.</exception>
    public Selector Filter(Selector? has = null, string? hasText = null)
    {
        if (has is null && hasText is null)
        {
            throw new ArgumentException("Filter requires at least one of 'has' or 'hasText'.");
        }

        if (hasText is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hasText);
        }

        if (has is not null && Has is not null)
        {
            throw new ArgumentException(
                "Filter 'has' is already set on this Selector. Use ElementQuery.Filter to chain multiple 'has' predicates.",
                nameof(has)
            );
        }

        if (hasText is not null && HasText is not null)
        {
            throw new ArgumentException(
                "Filter 'hasText' is already set on this Selector. Use ElementQuery.Filter to chain multiple 'hasText' predicates.",
                nameof(hasText)
            );
        }

        return new Selector
        {
            AutomationId = AutomationId,
            Name = Name,
            ControlType = ControlType,
            NearAutomationId = NearAutomationId,
            Nth = Nth,
            Has = has ?? Has,
            HasText = hasText ?? HasText,
            Child = Child,
            Descendant = Descendant,
        };
    }

    internal bool HasFilter => Has is not null || HasText is not null || Child is not null || Descendant is not null;

    internal Selector WithNth(int? index) =>
        new()
        {
            AutomationId = AutomationId,
            Name = Name,
            ControlType = ControlType,
            NearAutomationId = NearAutomationId,
            Nth = index,
            Has = Has,
            HasText = HasText,
            Child = Child,
            Descendant = Descendant,
        };

    internal SelectorQuery ToQuery() =>
        new()
        {
            AutomationId = AutomationId,
            Name = Name,
            ControlType = ControlType,
            NearAutomationId = NearAutomationId,
            Nth = Nth,
        };

    internal bool HasAnyCriterion() =>
        !string.IsNullOrWhiteSpace(AutomationId)
        || !string.IsNullOrWhiteSpace(Name)
        || !string.IsNullOrWhiteSpace(ControlType)
        || !string.IsNullOrWhiteSpace(NearAutomationId);
}
