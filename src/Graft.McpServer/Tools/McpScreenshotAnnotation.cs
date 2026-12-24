using System.ComponentModel;
using System.Text.Json.Serialization;
using Graft.Core.Scenario;
using Graft.Core.Selectors;

namespace Graft.McpServer.Tools;

/// <summary>
/// Declarative annotation entry accepted by the MCP <c>graft_screenshot</c> tool.
/// </summary>
public sealed class McpScreenshotAnnotation
{
    /// <summary>
    /// Gets or sets the annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).
    /// </summary>
    [JsonPropertyName("type")]
    [Description("Annotation type: highlight, callout, badge, arrow, or redact.")]
    public required string Type { get; set; }

    /// <summary>
    /// Gets or sets the target automation id for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("automationId")]
    [Description("Target automation id (omit when target is set).")]
    public string? AutomationId { get; set; }

    /// <summary>
    /// Gets or sets the public selector target for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("target")]
    [Description("Target public selector (omit when automationId is set).")]
    public Selector? Target { get; set; }

    /// <summary>
    /// Gets or sets the source automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromAutomationId")]
    [Description("Arrow source automation id (omit when from is set).")]
    public string? FromAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the source selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("from")]
    [Description("Arrow source public selector (omit when fromAutomationId is set).")]
    public Selector? From { get; set; }

    /// <summary>
    /// Gets or sets the destination automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toAutomationId")]
    [Description("Arrow destination automation id (omit when to is set).")]
    public string? ToAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the destination selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("to")]
    [Description("Arrow destination public selector (omit when toAutomationId is set).")]
    public Selector? To { get; set; }

    /// <summary>
    /// Gets or sets the text label for <c>callout</c>, <c>badge</c> (mutually exclusive with <see cref="Step"/>), or <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("label")]
    [Description("Text label for callout (required), badge (mutually exclusive with step, e.g. '7-1'), or arrow (optional).")]
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the callout placement (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).
    /// </summary>
    [JsonPropertyName("placement")]
    [Description("Callout placement: auto, top, bottom, left, or right.")]
    public string? Placement { get; set; }

    /// <summary>
    /// Gets or sets the callout shape variant (<c>leader</c>, <c>speech</c>, <c>tag</c>, or <c>plain</c>).
    /// </summary>
    [JsonPropertyName("calloutStyle")]
    [Description("Callout shape style for callout: leader (default), speech, tag, or plain.")]
    public string? CalloutStyle { get; set; }

    /// <summary>
    /// Gets or sets the positive step numeral for <c>badge</c> (mutually exclusive with <see cref="Label"/>).
    /// </summary>
    [JsonPropertyName("step")]
    [Description("Positive step number for badge (mutually exclusive with label).")]
    public int? Step { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <c>highlight</c> dims the surrounding image.
    /// </summary>
    [JsonPropertyName("spotlight")]
    [Description("Dim the image outside the highlight target.")]
    public bool Spotlight { get; set; }

    /// <summary>
    /// Gets or sets the redaction mode (<c>Solid</c>, <c>Blur</c>, or <c>Pixelate</c>).
    /// </summary>
    [JsonPropertyName("mode")]
    [Description("Redaction mode: Solid, Blur, or Pixelate.")]
    public string? Mode { get; set; }

    /// <summary>
    /// Gets or sets optional per-annotation visual style overrides.
    /// </summary>
    [JsonPropertyName("style")]
    [Description(
        "Optional per-annotation visual style overrides (borderColor, strokeWidth, fillColor, textColor, fontSize, fontWeight, padding, cornerRadius)."
    )]
    public ScreenshotAnnotationStyleSpec? Style { get; set; }
}
