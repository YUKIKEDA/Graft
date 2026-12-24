using System.Text.Json.Serialization;
using Graft.Protocol;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>drag</c>.
/// </summary>
public sealed class DragParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the drop-target automation id.
    /// </summary>
    [JsonPropertyName("toAutomationId")]
    public string? ToAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the drop-target name criterion.
    /// </summary>
    [JsonPropertyName("toName")]
    public string? ToName { get; set; }

    /// <summary>
    /// Gets or sets the drop-target control type criterion.
    /// </summary>
    [JsonPropertyName("toControlType")]
    public string? ToControlType { get; set; }

    /// <summary>
    /// Gets or sets the drop-target near-path automation id.
    /// </summary>
    [JsonPropertyName("toNearAutomationId")]
    public string? ToNearAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the drop-target index among best-score ties.
    /// </summary>
    [JsonPropertyName("toNth")]
    public int? ToNth { get; set; }

    /// <summary>
    /// Gets or sets the drop-target runtime id.
    /// </summary>
    [JsonPropertyName("toRuntimeId")]
    public int? ToRuntimeId { get; set; }

    /// <summary>
    /// Gets or sets the optional mouse button (<c>left</c> default, <c>right</c>, or <c>middle</c>).
    /// </summary>
    [JsonPropertyName("button")]
    public string? Button { get; set; }

    /// <summary>
    /// Gets or sets the optional modifier keys held during the drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).
    /// </summary>
    [JsonPropertyName("modifiers")]
    public IReadOnlyList<string>? Modifiers { get; set; }

    /// <summary>
    /// Gets or sets the optional coordinate origin (<c>center</c> default, <c>topLeft</c>, or <c>ratio</c>).
    /// </summary>
    [JsonPropertyName("origin")]
    public string? Origin { get; set; }

    /// <summary>
    /// Gets or sets the optional start horizontal coordinate or offset.
    /// </summary>
    [JsonPropertyName("fromOffsetX")]
    public double? FromOffsetX { get; set; }

    /// <summary>
    /// Gets or sets the optional start vertical coordinate or offset.
    /// </summary>
    [JsonPropertyName("fromOffsetY")]
    public double? FromOffsetY { get; set; }

    /// <summary>
    /// Gets or sets the optional destination horizontal coordinate or offset.
    /// </summary>
    [JsonPropertyName("toOffsetX")]
    public double? ToOffsetX { get; set; }

    /// <summary>
    /// Gets or sets the optional destination vertical coordinate or offset.
    /// </summary>
    [JsonPropertyName("toOffsetY")]
    public double? ToOffsetY { get; set; }

    /// <summary>
    /// Copies the drop target into a <see cref="SelectorQuery"/>.
    /// </summary>
    /// <returns>The drop-target query.</returns>
    public SelectorQuery ToTargetQuery() =>
        new()
        {
            AutomationId = ToAutomationId,
            Name = ToName,
            ControlType = ToControlType,
            NearAutomationId = ToNearAutomationId,
            Nth = ToNth,
        };
}
