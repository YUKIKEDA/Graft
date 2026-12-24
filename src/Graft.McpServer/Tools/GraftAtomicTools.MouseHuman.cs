using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Selectors;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Human-paced mouse movement, click, drag, and wheel MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Moves the cursor to an element along a deterministic eased trajectory.
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="offsetX">Optional horizontal DIP offset from clickable point.</param>
    /// <param name="offsetY">Optional vertical DIP offset from clickable point.</param>
    /// <param name="steps">Optional explicit step count (positive integer).</param>
    /// <param name="easing">Optional easing mode (easeInOut or linear).</param>
    /// <param name="curvature">Optional quadratic Bezier curvature offset ratio.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_move_human")]
    [Description("moveHuman to an element along a deterministic eased trajectory in the open session.")]
    public partial Task<CallToolResult> MoveHuman(
        [Description("Total move duration in milliseconds (non-negative).")] int durationMs,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional horizontal DIP offset from clickable point.")] double offsetX = 0,
        [Description("Optional vertical DIP offset from clickable point.")] double offsetY = 0,
        [Description("Optional explicit step count (positive integer).")] int? steps = null,
        [Description("Optional easing mode: 'easeInOut' (default) or 'linear'.")] string? easing = null,
        [Description("Optional quadratic Bezier curvature ratio (0 = straight line).")] double curvature = 0,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var options = new HumanMouseOptions
                {
                    OffsetX = offsetX,
                    OffsetY = offsetY,
                    Steps = steps,
                    Easing = easing ?? MouseEasings.EaseInOut,
                    Curvature = curvature,
                };
                await session.GetBy(selector).MoveHumanAsync(durationMs, options, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["durationMs"] = durationMs }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Moves the cursor to an element along an eased trajectory and clicks with a press dwell.
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="button">Mouse button (left default, right, or middle).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    /// <param name="offsetX">Optional horizontal DIP offset from clickable point.</param>
    /// <param name="offsetY">Optional vertical DIP offset from clickable point.</param>
    /// <param name="steps">Optional explicit step count (positive integer).</param>
    /// <param name="easing">Optional easing mode (easeInOut or linear).</param>
    /// <param name="curvature">Optional quadratic Bezier curvature offset ratio.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_click_human")]
    [Description("clickHuman on an element along a deterministic eased trajectory in the open session.")]
    public partial Task<CallToolResult> ClickHuman(
        [Description("Total move duration in milliseconds (non-negative).")] int durationMs,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Mouse button: 'left' (default), 'right', or 'middle'.")] string button = "left",
        [Description("Button press dwell duration in milliseconds (default 50).")] int pressMs = 50,
        [Description("Optional horizontal DIP offset from clickable point.")] double offsetX = 0,
        [Description("Optional vertical DIP offset from clickable point.")] double offsetY = 0,
        [Description("Optional explicit step count (positive integer).")] int? steps = null,
        [Description("Optional easing mode: 'easeInOut' (default) or 'linear'.")] string? easing = null,
        [Description("Optional quadratic Bezier curvature ratio (0 = straight line).")] double curvature = 0,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var options = new HumanMouseOptions
                {
                    OffsetX = offsetX,
                    OffsetY = offsetY,
                    Steps = steps,
                    Easing = easing ?? MouseEasings.EaseInOut,
                    Curvature = curvature,
                };
                await session.GetBy(selector).ClickHumanAsync(durationMs, button, pressMs, options, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["durationMs"] = durationMs, ["button"] = button }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Moves the cursor to an element along an eased trajectory and double-clicks.
    /// </summary>
    /// <param name="durationMs">Total move duration in milliseconds.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    /// <param name="intervalMs">Pause between the two clicks in milliseconds.</param>
    /// <param name="offsetX">Optional horizontal DIP offset from clickable point.</param>
    /// <param name="offsetY">Optional vertical DIP offset from clickable point.</param>
    /// <param name="steps">Optional explicit step count (positive integer).</param>
    /// <param name="easing">Optional easing mode (easeInOut or linear).</param>
    /// <param name="curvature">Optional quadratic Bezier curvature offset ratio.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_double_click_human")]
    [Description("doubleClickHuman on an element along a deterministic eased trajectory in the open session.")]
    public partial Task<CallToolResult> DoubleClickHuman(
        [Description("Total move duration in milliseconds (non-negative).")] int durationMs,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Button press dwell duration in milliseconds (default 50).")] int pressMs = 50,
        [Description("Pause between the two clicks in milliseconds (default 80).")] int intervalMs = 80,
        [Description("Optional horizontal DIP offset from clickable point.")] double offsetX = 0,
        [Description("Optional vertical DIP offset from clickable point.")] double offsetY = 0,
        [Description("Optional explicit step count (positive integer).")] int? steps = null,
        [Description("Optional easing mode: 'easeInOut' (default) or 'linear'.")] string? easing = null,
        [Description("Optional quadratic Bezier curvature ratio (0 = straight line).")] double curvature = 0,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var options = new HumanMouseOptions
                {
                    OffsetX = offsetX,
                    OffsetY = offsetY,
                    Steps = steps,
                    Easing = easing ?? MouseEasings.EaseInOut,
                    Curvature = curvature,
                };
                await session
                    .GetBy(selector)
                    .DoubleClickHumanAsync(durationMs, pressMs, intervalMs, options, cancellationToken)
                    .ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["durationMs"] = durationMs }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Drags from source element to optional drop target (or within the same element when destination is omitted) along a deterministic eased trajectory.
    /// </summary>
    /// <param name="durationMs">Drag move duration in milliseconds.</param>
    /// <param name="automationId">Source automation id.</param>
    /// <param name="target">Source selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="toAutomationId">Optional destination automation id. Omit when <paramref name="to"/> is set or for same-element drag.</param>
    /// <param name="to">Optional destination selector. Omit when <paramref name="toAutomationId"/> is set or for same-element drag.</param>
    /// <param name="moveDurationMs">Optional move-to-source duration in milliseconds.</param>
    /// <param name="holdMs">Optional dwell duration after press and before release in milliseconds.</param>
    /// <param name="steps">Optional explicit step count (positive integer).</param>
    /// <param name="easing">Optional easing mode (easeInOut or linear).</param>
    /// <param name="curvature">Optional quadratic Bezier curvature offset ratio.</param>
    /// <param name="button">Mouse button (<c>left</c> default, <c>right</c>, or <c>middle</c>).</param>
    /// <param name="modifiers">Optional modifier keys held during drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).</param>
    /// <param name="origin">Coordinate origin (<c>center</c> default, <c>topLeft</c>, or <c>ratio</c>).</param>
    /// <param name="fromOffsetX">Optional start horizontal coordinate or DIP offset.</param>
    /// <param name="fromOffsetY">Optional start vertical coordinate or DIP offset.</param>
    /// <param name="toOffsetX">Optional destination horizontal coordinate or DIP offset.</param>
    /// <param name="toOffsetY">Optional destination vertical coordinate or DIP offset.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_drag_human")]
    [Description(
        "dragHuman from source element to optional destination element (same-element drag when destination is omitted) along a deterministic eased trajectory in the open session."
    )]
    public partial Task<CallToolResult> DragHuman(
        [Description("Drag move duration in milliseconds (non-negative).")] int durationMs,
        [Description("Source automation id. Omit when target is set.")] string? automationId = null,
        [Description("Source selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional destination automation id. Omit when to is set or for same-element drag.")] string? toAutomationId = null,
        [Description("Optional destination selector. Omit when toAutomationId is set or for same-element drag.")] Selector? to = null,
        [Description("Optional duration in milliseconds to move to the source before pressing.")] int moveDurationMs = 0,
        [Description("Optional dwell duration in milliseconds after press and before release (default 30).")] int holdMs = 30,
        [Description("Optional explicit step count (positive integer).")] int? steps = null,
        [Description("Optional easing mode: 'easeInOut' (default) or 'linear'.")] string? easing = null,
        [Description("Optional quadratic Bezier curvature ratio (0 = straight line).")] double curvature = 0,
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
                var options = new HumanMouseOptions
                {
                    Steps = steps,
                    Easing = easing ?? MouseEasings.EaseInOut,
                    Curvature = curvature,
                };
                var query = session.GetBy(source);
                if (destination is null)
                {
                    await query.DragHumanAsync(durationMs, dragOptions, moveDurationMs, holdMs, options, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await query
                        .DragHumanAsync(destination, durationMs, dragOptions, moveDurationMs, holdMs, options, cancellationToken)
                        .ConfigureAwait(false);
                }

                var payload = new JsonObject
                {
                    ["durationMs"] = durationMs,
                    ["button"] = button,
                    ["origin"] = origin,
                };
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
    /// Scrolls the mouse wheel over an element in paced steps.
    /// </summary>
    /// <param name="delta">Total wheel delta.</param>
    /// <param name="steps">Number of wheel steps (positive integer).</param>
    /// <param name="intervalMs">Pause between wheel steps in milliseconds.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="moveDurationMs">Optional move duration to target before scrolling.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wheel_human")]
    [Description("wheelHuman over an element in paced steps in the open session.")]
    public partial Task<CallToolResult> WheelHuman(
        [Description("Total wheel delta (typically multiples of 120).")] int delta,
        [Description("Number of wheel steps (positive integer).")] int steps,
        [Description("Pause between wheel steps in milliseconds (non-negative).")] int intervalMs,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional move duration in milliseconds before scrolling.")] int moveDurationMs = 0,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).WheelHumanAsync(delta, steps, intervalMs, moveDurationMs, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["delta"] = delta, ["steps"] = steps }, selector));
            },
            cancellationToken
        );
}
