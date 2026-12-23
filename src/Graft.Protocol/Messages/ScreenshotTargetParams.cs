using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Target selector entry inside <see cref="ScreenshotParams.Targets"/> measured in the same UI dispatcher frame as the screenshot.
/// </summary>
public sealed class ScreenshotTargetParams
{
    /// <summary>
    /// Gets or sets an optional caller-assigned identifier echoed in <see cref="ScreenshotElementBounds.Id"/>.
    /// </summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the automation id criterion.
    /// </summary>
    [JsonPropertyName("automationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutomationId { get; set; }

    /// <summary>
    /// Gets or sets the name criterion.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the control type criterion.
    /// </summary>
    [JsonPropertyName("controlType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ControlType { get; set; }

    /// <summary>
    /// Gets or sets the ancestor automation id used as a near-path score.
    /// </summary>
    [JsonPropertyName("nearAutomationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NearAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the zero-based index among best-score ties.
    /// </summary>
    [JsonPropertyName("nth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Nth { get; set; }

    /// <summary>
    /// Copies the public selector fields into a <see cref="SelectorQuery"/>.
    /// </summary>
    /// <returns>The selector query.</returns>
    public SelectorQuery ToQuery() =>
        new()
        {
            AutomationId = AutomationId,
            Name = Name,
            ControlType = ControlType,
            NearAutomationId = NearAutomationId,
            Nth = Nth,
        };
}
