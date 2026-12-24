using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Graft.McpServer.Tools;

/// <summary>
/// Explicit obstacle entry accepted by MCP <c>graft_screenshot</c> <c>avoid</c>, specified as either
/// a wire-compatible element selector (<c>automationId</c>/<c>name</c>/<c>controlType</c>/<c>nearAutomationId</c>/<c>nth</c>)
/// or a pixel-space rectangle (<c>x</c>, <c>y</c>, <c>width</c>, <c>height</c>).
/// </summary>
public sealed class McpScreenshotAvoid
{
    /// <summary>
    /// Gets or sets the element automation id to avoid (selector form; omit pixel rectangle properties).
    /// </summary>
    [JsonPropertyName("automationId")]
    [Description("Element automation id to avoid (selector form; omit x, y, width, height).")]
    public string? AutomationId { get; set; }

    /// <summary>
    /// Gets or sets the element display name to avoid (selector form).
    /// </summary>
    [JsonPropertyName("name")]
    [Description("Element name to avoid (selector form).")]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the element control type to avoid (selector form).
    /// </summary>
    [JsonPropertyName("controlType")]
    [Description("Element control type to avoid (selector form).")]
    public string? ControlType { get; set; }

    /// <summary>
    /// Gets or sets the ancestor automation id hint (selector form).
    /// </summary>
    [JsonPropertyName("nearAutomationId")]
    [Description("Ancestor automation id hint (selector form).")]
    public string? NearAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the zero-based match index (selector form).
    /// </summary>
    [JsonPropertyName("nth")]
    [Description("Zero-based match index (selector form; >= 0).")]
    public int? Nth { get; set; }

    /// <summary>
    /// Gets or sets the left edge in pixels for an explicit pixel rectangle (rect form; omit selector properties).
    /// </summary>
    [JsonPropertyName("x")]
    [Description("Left pixel coordinate >= 0 (rect form; omit selector fields).")]
    public int? X { get; set; }

    /// <summary>
    /// Gets or sets the top edge in pixels for an explicit pixel rectangle (rect form).
    /// </summary>
    [JsonPropertyName("y")]
    [Description("Top pixel coordinate >= 0 (rect form).")]
    public int? Y { get; set; }

    /// <summary>
    /// Gets or sets the width in pixels for an explicit pixel rectangle (rect form; &gt;= 1).
    /// </summary>
    [JsonPropertyName("width")]
    [Description("Width in pixels >= 1 (rect form).")]
    public int? Width { get; set; }

    /// <summary>
    /// Gets or sets the height in pixels for an explicit pixel rectangle (rect form; &gt;= 1).
    /// </summary>
    [JsonPropertyName("height")]
    [Description("Height in pixels >= 1 (rect form).")]
    public int? Height { get; set; }
}
