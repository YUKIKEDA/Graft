using System.ComponentModel;
using System.Text.Json.Serialization;
using Graft.Core;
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
    [Description("Target automation id (mutually exclusive with target, targets, and rect).")]
    public string? AutomationId { get; set; }

    /// <summary>
    /// Gets or sets the wire-compatible selector target for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("target")]
    [Description("Target wire-compatible selector (mutually exclusive with automationId, targets, and rect).")]
    public Selector? Target { get; set; }

    /// <summary>
    /// Gets or sets the multi-element union selectors for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("targets")]
    [Description(
        "Non-empty array of wire-compatible selectors whose union bounds are targeted (mutually exclusive with automationId, target, and rect)."
    )]
    public Selector[]? Targets { get; set; }

    /// <summary>
    /// Gets or sets the explicit pixel-space rectangle for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("rect")]
    [Description(
        "Explicit pixel rectangle {x, y, width, height} in captured PNG coordinates (mutually exclusive with automationId, target, and targets)."
    )]
    public ScreenshotRect? Rect { get; set; }

    /// <summary>
    /// Gets or sets the source automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromAutomationId")]
    [Description("Arrow source automation id (mutually exclusive with from, fromTargets, and fromRect).")]
    public string? FromAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the source selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("from")]
    [Description("Arrow source wire-compatible selector (mutually exclusive with fromAutomationId, fromTargets, and fromRect).")]
    public Selector? From { get; set; }

    /// <summary>
    /// Gets or sets the multi-element union source selectors for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromTargets")]
    [Description("Non-empty array of wire-compatible source selectors for arrow (mutually exclusive with fromAutomationId, from, and fromRect).")]
    public Selector[]? FromTargets { get; set; }

    /// <summary>
    /// Gets or sets the explicit pixel-space source rectangle for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromRect")]
    [Description(
        "Explicit source pixel rectangle {x, y, width, height} for arrow (mutually exclusive with fromAutomationId, from, and fromTargets)."
    )]
    public ScreenshotRect? FromRect { get; set; }

    /// <summary>
    /// Gets or sets the destination automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toAutomationId")]
    [Description("Arrow destination automation id (mutually exclusive with to, toTargets, and toRect).")]
    public string? ToAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the destination selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("to")]
    [Description("Arrow destination wire-compatible selector (mutually exclusive with toAutomationId, toTargets, and toRect).")]
    public Selector? To { get; set; }

    /// <summary>
    /// Gets or sets the multi-element union destination selectors for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toTargets")]
    [Description("Non-empty array of wire-compatible destination selectors for arrow (mutually exclusive with toAutomationId, to, and toRect).")]
    public Selector[]? ToTargets { get; set; }

    /// <summary>
    /// Gets or sets the explicit pixel-space destination rectangle for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toRect")]
    [Description("Explicit destination pixel rectangle {x, y, width, height} for arrow (mutually exclusive with toAutomationId, to, and toTargets).")]
    public ScreenshotRect? ToRect { get; set; }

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
    /// Gets or sets the border placement override for <c>highlight</c> (<c>center</c>, <c>inside</c>, or <c>outside</c>).
    /// </summary>
    [JsonPropertyName("borderPlacement")]
    [Description("Highlight border placement: center (default), inside, or outside.")]
    public string? BorderPlacement { get; set; }

    /// <summary>
    /// Gets or sets the finite non-negative border offset in pixels for <c>highlight</c>.
    /// </summary>
    [JsonPropertyName("borderOffsetPx")]
    [Description("Optional non-negative pixel offset for highlight border placement.")]
    public double? BorderOffsetPx { get; set; }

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
