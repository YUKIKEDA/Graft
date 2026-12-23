using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.Protocol;
using Graft.Protocol.Framing;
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
    /// Captures a PNG or annotated documentation screenshot (SVG, baked PNG, and optional sidecar JSON).
    /// </summary>
    /// <param name="path">Destination output path (optional; temp file when omitted).</param>
    /// <param name="automationId">Optional element to clip; window when omitted.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding around an element clip.</param>
    /// <param name="background">Optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).</param>
    /// <param name="format">Optional output format (<c>png</c>, <c>svg</c>, or <c>bakedPng</c>).</param>
    /// <param name="sidecarPath">Optional path for the versioned (<c>v: 1</c>) sidecar JSON file inside allowed roots.</param>
    /// <param name="annotations">Optional declarative annotations to render.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with pixel dimensions, DPI, bounds, and written paths.</returns>
    [McpServerTool(Name = "graft_screenshot")]
    [Description(
        "Capture the current target window, or an element when automationId or target is set, as PNG, SVG overlay, or baked PNG with optional sidecar JSON. "
            + "All output paths must be inside the allowed roots."
    )]
    public partial Task<CallToolResult> Screenshot(
        [Description("Destination output path inside the allowed roots (optional; temp when omitted).")] string? path = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional non-negative padding in pixels around an element clip.")] int? paddingPx = null,
        [Description("Optional background mode: transparent, theme, or white.")] string? background = null,
        [Description("Optional output format: png (default), svg, or bakedPng.")] string? format = null,
        [Description("Optional path for the v:1 sidecar JSON file inside the allowed roots.")] string? sidecarPath = null,
        [Description("Optional array of annotation specs (highlight, callout, badge, arrow, redact).")] McpScreenshotAnnotation[]? annotations = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (!ScreenshotOutputFormat.TryNormalize(format, out var normalizedFormat))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, "format must be 'png', 'svg', or 'bakedPng'.");
                }

                var resolvedFormat = normalizedFormat ?? ScreenshotOutputFormat.Png;
                McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(resolvedFormat, annotations is { Length: > 0 });
                if (string.Equals(resolvedFormat, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal) && _annotationRenderer is null)
                {
                    throw new GraftException(
                        GraftErrorCodes.ActionFailed,
                        "format='bakedPng' requires an IAnnotationRenderer (for example Graft.Docs.Skia.SkiaAnnotationRenderer) to be registered."
                    );
                }

                // Validate all paths and annotation options before capturing so rejected requests have no side effects.
                var defaultExt = string.Equals(resolvedFormat, ScreenshotOutputFormat.Svg, StringComparison.Ordinal) ? ".svg" : ".png";
                var dest = string.IsNullOrWhiteSpace(path)
                    ? Path.Combine(Path.GetTempPath(), $"graft-mcp-{Guid.NewGuid():N}{defaultExt}")
                    : McpPathPolicy.EnsureAllowed(path, "path");
                var resolvedSidecar = string.IsNullOrWhiteSpace(sidecarPath) ? null : McpPathPolicy.EnsureAllowed(sidecarPath, "sidecarPath");

                var (captureOptions, compiledAnnotations) = McpScreenshotAnnotationHelper.Prepare(annotations, paddingPx, background);
                var hasOptions =
                    captureOptions.PaddingPx is not null || captureOptions.Background is not null || captureOptions.Targets is { Count: > 0 };

                var clip = McpSelectors.Optional(automationId, target);
                var shot = clip is null
                    ? (
                        hasOptions
                            ? await session.ScreenshotAsync(captureOptions, cancellationToken).ConfigureAwait(false)
                            : await session.ScreenshotAsync(cancellationToken).ConfigureAwait(false)
                    )
                    : (
                        hasOptions
                            ? await session.GetBy(clip).ScreenshotAsync(captureOptions, cancellationToken).ConfigureAwait(false)
                            : await session.GetBy(clip).ScreenshotAsync(cancellationToken).ConfigureAwait(false)
                    );

                await McpScreenshotAnnotationHelper
                    .WriteOutputsAsync(
                        shot,
                        dest,
                        resolvedFormat,
                        resolvedSidecar,
                        captureOptions.Background,
                        compiledAnnotations,
                        _annotationRenderer,
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                var payload = new JsonObject
                {
                    ["format"] = resolvedFormat,
                    ["width"] = shot.Width,
                    ["height"] = shot.Height,
                    ["pixelWidth"] = shot.PixelWidth,
                    ["pixelHeight"] = shot.PixelHeight,
                    ["byteLength"] = shot.PngBytes.Length,
                    ["path"] = Path.GetFullPath(dest),
                };
                if (shot.DpiX is double dpiX)
                {
                    payload["dpiX"] = dpiX;
                }

                if (shot.DpiY is double dpiY)
                {
                    payload["dpiY"] = dpiY;
                }

                if (shot.Bounds.Count > 0)
                {
                    payload["bounds"] = JsonSerializer.SerializeToNode(shot.Bounds, JsonMessageCodec.Options);
                }

                if (resolvedSidecar is not null)
                {
                    payload["sidecarPath"] = Path.GetFullPath(resolvedSidecar);
                }

                if (clip is not null)
                {
                    McpSelectors.ApplyTarget(payload, clip);
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );
}
