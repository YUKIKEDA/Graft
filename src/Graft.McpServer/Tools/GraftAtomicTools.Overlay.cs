using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Atomic element highlight overlay MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Renders a non-hit-testable adorner highlight around an element.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="durationMs">Optional auto-removal duration in milliseconds.</param>
    /// <param name="label">Optional caption label.</param>
    /// <param name="color">Optional border color string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_highlight")]
    [Description("Render a non-hit-testable adorner highlight around an element in the open session.")]
    public partial Task<CallToolResult> Highlight(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional auto-clear duration in milliseconds. Omit or 0 to keep until graft_clear_highlight.")] int? durationMs = null,
        [Description("Optional caption label rendered above the element.")] string? label = null,
        [Description("Optional color string (e.g. '#FF3B30' or 'DodgerBlue').")] string? color = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).HighlightAsync(durationMs, label, color, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Removes all active adorner highlights.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_clear_highlight")]
    [Description("Remove all active adorner highlights in the open session.")]
    public partial Task<CallToolResult> ClearHighlight(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ClearHighlightAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject());
            },
            cancellationToken
        );
}
