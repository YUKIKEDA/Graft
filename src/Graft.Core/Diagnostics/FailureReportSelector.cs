using System.Text.Json.Serialization;
using Graft.Core.Selectors;

namespace Graft.Core.Diagnostics;

/// <summary>
/// Selector criteria snapshot embedded in a <see cref="FailureReport"/>.
/// </summary>
public sealed class FailureReportSelector
{
    /// <summary>
    /// Gets the automation id criterion when set.
    /// </summary>
    [JsonPropertyName("automationId")]
    public string? AutomationId { get; init; }

    /// <summary>
    /// Gets the name criterion when set.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the control type criterion when set.
    /// </summary>
    [JsonPropertyName("controlType")]
    public string? ControlType { get; init; }

    /// <summary>
    /// Gets the near-path automation id criterion when set.
    /// </summary>
    [JsonPropertyName("nearAutomationId")]
    public string? NearAutomationId { get; init; }

    /// <summary>
    /// Gets the zero-based index among qualifying matches when set.
    /// </summary>
    [JsonPropertyName("nth")]
    public int? Nth { get; init; }

    /// <summary>
    /// Gets the optional descendant selector filter when set.
    /// </summary>
    [JsonPropertyName("has")]
    public FailureReportSelector? Has { get; init; }

    /// <summary>
    /// Gets the optional display-text filter substring when set.
    /// </summary>
    [JsonPropertyName("hasText")]
    public string? HasText { get; init; }

    /// <summary>
    /// Gets the optional direct child selector when set.
    /// </summary>
    [JsonPropertyName("child")]
    public FailureReportSelector? Child { get; init; }

    /// <summary>
    /// Gets the optional strict descendant selector when set.
    /// </summary>
    [JsonPropertyName("descendant")]
    public FailureReportSelector? Descendant { get; init; }

    /// <summary>
    /// Gets optional relative traversal steps (<c>child</c>, <c>descendant</c>, <c>sibling</c>, <c>filter</c>, <c>nth</c>, <c>last</c>) appended to this selector.
    /// </summary>
    [JsonPropertyName("relativeSteps")]
    public IReadOnlyList<FailureReportRelativeStep>? RelativeSteps { get; init; }

    /// <summary>
    /// Creates a report selector from a live <see cref="Selector"/>.
    /// </summary>
    /// <param name="selector">Source selector.</param>
    /// <returns>A serializable snapshot.</returns>
    public static FailureReportSelector FromSelector(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new FailureReportSelector
        {
            AutomationId = selector.AutomationId,
            Name = selector.Name,
            ControlType = selector.ControlType,
            NearAutomationId = selector.NearAutomationId,
            Nth = selector.Nth,
            Has = selector.Has is null ? null : FromSelector(selector.Has),
            HasText = selector.HasText,
            Child = selector.Child is null ? null : FromSelector(selector.Child),
            Descendant = selector.Descendant is null ? null : FromSelector(selector.Descendant),
        };
    }

    /// <summary>
    /// Creates a live <see cref="Selector"/> from this snapshot.
    /// </summary>
    /// <returns>A selector with the same criteria.</returns>
    public Selector ToSelector() =>
        new()
        {
            AutomationId = AutomationId,
            Name = Name,
            ControlType = ControlType,
            NearAutomationId = NearAutomationId,
            Nth = Nth,
            Has = Has?.ToSelector(),
            HasText = HasText,
            Child = Child?.ToSelector(),
            Descendant = Descendant?.ToSelector(),
        };
}
