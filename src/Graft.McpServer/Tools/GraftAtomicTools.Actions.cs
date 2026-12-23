using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using Graft.McpServer.Security;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Pointer, click, invoke, toggle, expand, collapse, scroll, and screenshot MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Invokes an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_invoke")]
    [Description("Invoke (click) an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Invoke(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).InvokeAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Right-clicks an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_right_click")]
    [Description("rightClick an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> RightClick(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).RightClickAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Double-clicks an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_double_click")]
    [Description("doubleClick an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> DoubleClick(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).DoubleClickAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Hovers over an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_hover")]
    [Description("hover over an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Hover(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).HoverAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Drags from one element to another by automation id.
    /// </summary>
    /// <param name="automationId">Source automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="toAutomationId">Target automation id.</param>
    /// <param name="to">Destination selector. Omit when <paramref name="toAutomationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_drag")]
    [Description("drag from automationId or target selector to toAutomationId or to selector in the open session.")]
    public partial Task<CallToolResult> Drag(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Destination automation id. Omit when to is set.")] string? toAutomationId = null,
        [Description("Destination selector. Omit when toAutomationId is set.")] Selector? to = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var source = McpSelectors.Require(automationId, target);
                var destination = McpSelectors.RequireSide(toAutomationId, to, "toAutomationId", "to");
                await session.GetBy(source).DragAsync(destination, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject();
                McpSelectors.ApplyTarget(payload, source);
                McpSelectors.ApplyTarget(payload, destination, "toAutomationId", "to");
                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Left-clicks at clickable point plus DIP offsets.
    /// </summary>
    /// <param name="offsetX">Horizontal DIP offset from clickable point.</param>
    /// <param name="offsetY">Vertical DIP offset from clickable point.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_click_at")]
    [Description("clickAt an element with DIP offsets in the open session.")]
    public partial Task<CallToolResult> ClickAt(
        [Description("Horizontal DIP offset from clickable point.")] double offsetX,
        [Description("Vertical DIP offset from clickable point.")] double offsetY,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ClickAtAsync(offsetX, offsetY, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["offsetX"] = offsetX, ["offsetY"] = offsetY }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Scrolls the mouse wheel over an element.
    /// </summary>
    /// <param name="delta">Wheel delta (typically multiples of 120).</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wheel")]
    [Description("wheel over an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Wheel(
        [Description("Wheel delta (typically multiples of 120).")] int delta,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).WheelAsync(delta, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["delta"] = delta }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Toggles an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_toggle")]
    [Description("Toggle an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Toggle(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ToggleAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Scrolls an element or list item into view.
    /// </summary>
    /// <param name="automationId">Element or list automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="index">Optional list item index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result including realized identity.</returns>
    [McpServerTool(Name = "graft_scroll_into_view")]
    [Description("scrollIntoView for an element or list item (optional index) in the open session.")]
    public partial Task<CallToolResult> ScrollIntoView(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional zero-based list item index.")] int? index = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var identity = index is null
                    ? await query.ScrollIntoViewAsync(cancellationToken).ConfigureAwait(false)
                    : await query.ScrollIntoViewAsync(index.Value, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject { ["automationId"] = identity.AutomationId };
                if (identity.RuntimeId is { } runtimeId)
                {
                    payload["runtimeId"] = runtimeId;
                }

                if (index is { } itemIndex)
                {
                    McpSelectors.ApplyTarget(payload, selector, "listAutomationId");
                    payload["index"] = itemIndex;
                }
                else
                {
                    payload["target"] = McpSelectors.ToSummary(selector);
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Expands an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expand")]
    [Description("Expand an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Expand(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpandAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Collapses an element by automation id.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_collapse")]
    [Description("Collapse an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Collapse(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).CollapseAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Captures a PNG screenshot of the current target window (or an element clip) and writes it to a path.
    /// </summary>
    /// <param name="path">Destination PNG path (optional; temp file when omitted).</param>
    /// <param name="automationId">Optional element to clip; window when omitted.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with meta and path.</returns>
    [McpServerTool(Name = "graft_screenshot")]
    [Description(
        "Capture the current target window, or an element when automationId or target is set, as PNG. Optional path (inside the allowed roots); when omitted writes a temp file."
    )]
    public partial Task<CallToolResult> Screenshot(
        [Description("Destination PNG path inside the allowed roots (optional; temp when omitted).")] string? path = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                // Validate before capturing so a rejected path has no side effects.
                var dest = string.IsNullOrWhiteSpace(path)
                    ? Path.Combine(Path.GetTempPath(), $"graft-mcp-{Guid.NewGuid():N}.png")
                    : McpPathPolicy.EnsureAllowed(path, "path");
                var clip = McpSelectors.Optional(automationId, target);
                var shot = clip is null
                    ? await session.ScreenshotAsync(cancellationToken).ConfigureAwait(false)
                    : await session.GetBy(clip).ScreenshotAsync(cancellationToken).ConfigureAwait(false);
                await shot.SaveAsync(dest, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject
                {
                    ["format"] = shot.Format,
                    ["width"] = shot.Width,
                    ["height"] = shot.Height,
                    ["byteLength"] = shot.PngBytes.Length,
                    ["path"] = Path.GetFullPath(dest),
                };
                if (clip is not null)
                {
                    McpSelectors.ApplyTarget(payload, clip);
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );
}
