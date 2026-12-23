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
    /// Gets optional relative traversal steps (<c>child</c>, <c>sibling</c>, <c>nth</c>) appended to this selector.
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
        };
}
