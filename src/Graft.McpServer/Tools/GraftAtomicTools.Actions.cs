using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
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
    /// Drags from one element to another, or within the same element when destination is omitted.
    /// </summary>
    /// <param name="automationId">Source automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="toAutomationId">Optional destination automation id. Omit when <paramref name="to"/> is set or for same-element drag.</param>
    /// <param name="to">Optional destination selector. Omit when <paramref name="toAutomationId"/> is set or for same-element drag.</param>
    /// <param name="button">Mouse button (<c>left</c> default, <c>right</c>, or <c>middle</c>).</param>
    /// <param name="modifiers">Optional modifier keys held during drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).</param>
    /// <param name="origin">Coordinate origin (<c>center</c> default, <c>topLeft</c>, or <c>ratio</c>).</param>
    /// <param name="fromOffsetX">Optional start horizontal coordinate or DIP offset.</param>
    /// <param name="fromOffsetY">Optional start vertical coordinate or DIP offset.</param>
    /// <param name="toOffsetX">Optional destination horizontal coordinate or DIP offset.</param>
    /// <param name="toOffsetY">Optional destination vertical coordinate or DIP offset.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_drag")]
    [Description(
        "drag from automationId or target selector to optional toAutomationId or to selector (same-element drag when destination is omitted) in the open session."
    )]
    public partial Task<CallToolResult> Drag(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional destination automation id. Omit when to is set or for same-element drag.")] string? toAutomationId = null,
        [Description("Optional destination selector. Omit when toAutomationId is set or for same-element drag.")] Selector? to = null,
        [Description("Mouse button: 'left' (default), 'right', or 'middle'.")] string button = "left",
        [Description("Optional modifier keys held during drag ('Control'/'Ctrl', 'Shift', 'Alt').")] string[]? modifiers = null,
        [Description("Coordinate origin: 'center' (default), 'topLeft', or 'ratio'.")] string origin = "center",
        [Description("Optional start horizontal coordinate or DIP offset.")] double? fromOffsetX = null,
        [Description("Optional start vertical coordinate or DIP offset.")] double? fromOffsetY = null,
        [Description("Optional destination horizontal coordinate or DIP offset.")] double? toOffsetX = null,
        [Description("Optional destination vertical coordinate or DIP offset.")] double? toOffsetY = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var source = McpSelectors.Require(automationId, target);
                var destination = McpSelectors.OptionalSide(toAutomationId, to, "toAutomationId", "to");
                var dragOptions = new DragOptions
                {
                    Button = button,
                    Modifiers = modifiers,
                    Origin = origin,
                    FromOffsetX = fromOffsetX,
                    FromOffsetY = fromOffsetY,
                    ToOffsetX = toOffsetX,
                    ToOffsetY = toOffsetY,
                };
                var query = session.GetBy(source);
                if (destination is null)
                {
                    await query.DragAsync(dragOptions, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await query.DragAsync(destination, dragOptions, cancellationToken).ConfigureAwait(false);
                }

                var payload = new JsonObject { ["button"] = button, ["origin"] = origin };
                var normalizedModifiers = KeyChordParser.NormalizeModifiers(modifiers);
                if (normalizedModifiers.Count > 0)
                {
                    payload["modifiers"] = new JsonArray(normalizedModifiers.Select(m => (JsonNode)m).ToArray());
                }

                McpSelectors.ApplyTarget(payload, source);
                if (destination is not null)
                {
                    McpSelectors.ApplyTarget(payload, destination, "toAutomationId", "to");
                }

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
    /// <param name="dpi">Optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.</param>
    /// <param name="layoutMode">Optional annotation auto-layout mode (<c>strict</c> default, or <c>bestEffort</c>).</param>
    /// <param name="autoObstacles">Optional override for automatic same-frame leaf UI obstacle capture (defaults to <see langword="true"/> when callouts or badges exist).</param>
    /// <param name="avoid">Optional extra element selectors or pixel-space rectangles to avoid during annotation auto-layout.</param>
    /// <param name="theme">Optional visual theme overrides for SVG, baked PNG, and sidecar outputs.</param>
    /// <param name="crop">Optional post-capture crop specification (pixel rectangle, element union, or annotation auto-crop).</param>
    /// <param name="canvasPadding">Optional outer canvas padding (non-negative integer or <c>{ top?, right?, bottom?, left? }</c>).</param>
    /// <param name="canvasBackground">Optional CSS background color for outer canvas padding (defaults to <c>"transparent"</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with post-crop, post-padding pixel dimensions, DPI, bounds, and written paths.</returns>
    [McpServerTool(Name = "graft_screenshot")]
    [Description(
        "Capture the current target window, or an element when automationId or target is set, as PNG, SVG overlay, or baked PNG with optional crop, outer canvas padding, and sidecar JSON. "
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
        [Description("Optional fixed capture DPI override (24.0-960.0), applied to both axes.")] double? dpi = null,
        [Description("Optional annotation auto-layout mode: strict (default) or bestEffort.")] string? layoutMode = null,
        [Description("Override automatic leaf UI obstacle capture (default true for callouts/badges).")] bool? autoObstacles = null,
        [Description("Extra selector targets or pixel rects ({x, y, width, height}) to avoid.")] McpScreenshotAvoid[]? avoid = null,
        [Description("Optional visual theme overrides for SVG, baked PNG, and sidecar outputs.")] ScreenshotThemeSpec? theme = null,
        [Description("Optional crop: {x, y, width, height}, {targets, paddingPx?}, or {mode: 'annotations', paddingPx?}.")] JsonElement? crop = null,
        [Description("Optional outer canvas padding: non-negative int or {top?, right?, bottom?, left?}.")] JsonElement? canvasPadding = null,
        [Description("Optional CSS color for outer canvas padding (default 'transparent').")] string? canvasBackground = null,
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
                DocsScenarioAnnotationWriter.EnsureAnnotationsSupportedForFormat(resolvedFormat, annotations is { Length: > 0 });
                DocsScenarioAnnotationWriter.EnsureRendererAvailable(resolvedFormat, _annotationRenderer);

                // Validate all paths and annotation options before capturing so rejected requests have no side effects.
                var defaultExt = string.Equals(resolvedFormat, ScreenshotOutputFormat.Svg, StringComparison.Ordinal) ? ".svg" : ".png";
                var dest = string.IsNullOrWhiteSpace(path)
                    ? Path.Combine(Path.GetTempPath(), $"graft-mcp-{Guid.NewGuid():N}{defaultExt}")
                    : McpPathPolicy.EnsureAllowed(path, "path");
                var resolvedSidecar = string.IsNullOrWhiteSpace(sidecarPath) ? null : McpPathPolicy.EnsureAllowed(sidecarPath, "sidecarPath");

                var (captureOptions, operation, targetMap) = McpScreenshotAnnotationHelper.PreparePlan(
                    annotations,
                    paddingPx,
                    background,
                    resolvedFormat,
                    dest,
                    resolvedSidecar,
                    dpi,
                    theme,
                    crop,
                    canvasPadding,
                    canvasBackground,
                    layoutMode,
                    autoObstacles,
                    avoid
                );
                var hasOptions =
                    captureOptions.PaddingPx is not null
                    || captureOptions.Background is not null
                    || captureOptions.Dpi is not null
                    || captureOptions.IncludeObstacles
                    || captureOptions.Targets is { Count: > 0 };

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

                var finalShot = await _annotationWriter
                    .WriteAndTransformAsync(shot, operation, dest, resolvedSidecar, targetMap, cancellationToken)
                    .ConfigureAwait(false);

                var payload = new JsonObject
                {
                    ["format"] = resolvedFormat,
                    ["width"] = finalShot.Width,
                    ["height"] = finalShot.Height,
                    ["pixelWidth"] = finalShot.PixelWidth,
                    ["pixelHeight"] = finalShot.PixelHeight,
                    ["byteLength"] = finalShot.PngBytes.Length,
                    ["path"] = Path.GetFullPath(dest),
                };
                if (finalShot.DpiX is double dpiX)
                {
                    payload["dpiX"] = dpiX;
                }

                if (finalShot.DpiY is double dpiY)
                {
                    payload["dpiY"] = dpiY;
                }

                if (finalShot.Bounds.Count > 0)
                {
                    payload["bounds"] = JsonSerializer.SerializeToNode(finalShot.Bounds, JsonMessageCodec.Options);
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

    /// <summary>
    /// Captures a window or element screenshot and compares it against a baseline PNG inside the allowed roots.
    /// </summary>
    /// <param name="baselinePath">Path to the baseline PNG file inside the allowed roots.</param>
    /// <param name="automationId">Optional element to clip; full target window when omitted.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="channelTolerance">Maximum allowed per-channel absolute difference (<c>0</c>–<c>255</c>, default <c>0</c>).</param>
    /// <param name="maxDiffPixelRatio">Optional maximum allowed ratio of mismatched pixels (<c>0.0</c>–<c>1.0</c>).</param>
    /// <param name="maxDiffPixels">Optional maximum allowed mismatched pixel count (&gt;= 0).</param>
    /// <param name="maskRegions">Optional pixel-space rectangles excluded from comparison.</param>
    /// <param name="updateBaseline">When <see langword="true"/>, creates or overwrites <paramref name="baselinePath"/> inside the allowed roots.</param>
    /// <param name="diffOutputDir">Optional directory inside the allowed roots for mismatch artifacts.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding around an element clip.</param>
    /// <param name="background">Optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).</param>
    /// <param name="dpi">Optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with comparison metrics and paths.</returns>
    [McpServerTool(Name = "graft_expect_screenshot")]
    [Description(
        "Capture the current target window (or an element when automationId or target is set) and compare it pixel-by-pixel against a baseline PNG. "
            + "baselinePath and diffOutputDir must be inside the allowed roots."
    )]
    public partial Task<CallToolResult> ExpectScreenshot(
        [Description("Path to the baseline PNG file inside the allowed roots.")] string baselinePath,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Maximum allowed per-channel absolute difference (0-255, default 0).")] int channelTolerance = 0,
        [Description("Optional maximum allowed ratio of mismatched pixels (0.0-1.0).")] double? maxDiffPixelRatio = null,
        [Description("Optional maximum allowed count of mismatched pixels (>= 0).")] int? maxDiffPixels = null,
        [Description("Optional pixel-space rectangles excluded from comparison ({x, y, width, height}).")] ScreenshotMaskRegion[]? maskRegions = null,
        [Description("When true, creates or overwrites baselinePath inside the allowed roots.")] bool updateBaseline = false,
        [Description("Optional directory inside the allowed roots for .actual.png and .diff.png mismatch artifacts.")] string? diffOutputDir = null,
        [Description("Optional non-negative padding in pixels around an element clip.")] int? paddingPx = null,
        [Description("Optional background mode: transparent, theme, or white.")] string? background = null,
        [Description("Optional fixed capture DPI override (24.0-960.0), applied to both axes.")] double? dpi = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var resolvedBaseline = McpPathPolicy.EnsureAllowed(baselinePath, "baselinePath");
                var resolvedDiffDir = string.IsNullOrWhiteSpace(diffOutputDir) ? null : McpPathPolicy.EnsureAllowed(diffOutputDir, "diffOutputDir");

                string? normalizedBackground = null;
                if (background is not null)
                {
                    if (!ScreenshotBackground.TryNormalize(background, out normalizedBackground) || normalizedBackground is null)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, "background must be 'transparent', 'theme', or 'white'.");
                    }
                }

                if (!ScreenshotDpi.IsValid(dpi))
                {
                    throw new GraftException(
                        GraftErrorCodes.ActionFailed,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}."
                        )
                    );
                }

                var captureOptions =
                    paddingPx is not null || normalizedBackground is not null || dpi is not null
                        ? new ScreenshotCaptureOptions
                        {
                            PaddingPx = paddingPx,
                            Background = normalizedBackground,
                            Dpi = dpi,
                        }
                        : null;

                var expectOptions = maxDiffPixelRatio is { } ratio
                    ? new ScreenshotExpectOptions
                    {
                        ChannelTolerance = channelTolerance,
                        MaxDiffPixelRatio = ratio,
                        MaxDiffPixels = maxDiffPixels,
                        MaskRegions = maskRegions,
                        UpdateBaseline = updateBaseline,
                        DiffOutputDirectory = resolvedDiffDir,
                        CaptureOptions = captureOptions,
                    }
                    : new ScreenshotExpectOptions
                    {
                        ChannelTolerance = channelTolerance,
                        MaxDiffPixels = maxDiffPixels,
                        MaskRegions = maskRegions,
                        UpdateBaseline = updateBaseline,
                        DiffOutputDirectory = resolvedDiffDir,
                        CaptureOptions = captureOptions,
                    };

                var clip = McpSelectors.Optional(automationId, target);
                var result = clip is null
                    ? await session.ExpectScreenshotAsync(resolvedBaseline, expectOptions, cancellationToken).ConfigureAwait(false)
                    : await session.GetBy(clip).ExpectScreenshotAsync(resolvedBaseline, expectOptions, cancellationToken).ConfigureAwait(false);

                var payload = new JsonObject
                {
                    ["matched"] = result.Matched,
                    ["width"] = result.Width,
                    ["height"] = result.Height,
                    ["diffPixelCount"] = result.DiffPixelCount,
                    ["totalPixelCount"] = result.TotalPixelCount,
                    ["diffPixelRatio"] = result.DiffPixelRatio,
                    ["baselinePath"] = result.BaselinePath,
                    ["baselineUpdated"] = result.BaselineUpdated,
                };
                if (result.ActualPath is not null)
                {
                    payload["actualPath"] = result.ActualPath;
                }

                if (result.DiffPath is not null)
                {
                    payload["diffPath"] = result.DiffPath;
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
