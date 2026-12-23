using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Atomic actionability stability and occlusion MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Waits until an element's bounding box stabilizes across consecutive frames and optionally checks hit-test occlusion.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="stableFrames">Optional consecutive stationary sample count (&gt;= 2).</param>
    /// <param name="frameIntervalMs">Optional delay between samples in milliseconds.</param>
    /// <param name="timeoutMs">Optional timeout budget in milliseconds.</param>
    /// <param name="checkOcclusion">Whether to check visual hit-test occlusion at the element center.</param>
    /// <param name="tolerance">Optional maximum allowed bounds delta.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wait_for_stable")]
    [Description("Wait until an element's bounding box stabilizes across consecutive frames and optionally verify it is not occluded.")]
    public partial Task<CallToolResult> WaitForStable(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional consecutive stationary sample count (default 3, >= 2).")] int? stableFrames = null,
        [Description("Optional delay between samples in milliseconds (default 16).")] int? frameIntervalMs = null,
        [Description("Optional maximum wait budget in milliseconds.")] int? timeoutMs = null,
        [Description("When true, fail with element.notActionable if another visual occludes the element center.")] bool checkOcclusion = false,
        [Description("Optional maximum allowed bounds delta in pixels/DIPs (default 0.01).")] double? tolerance = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session
                    .GetBy(selector)
                    .WaitForStableAsync(
                        stableFrames,
                        frameIntervalMs is { } fi ? TimeSpan.FromMilliseconds(fi) : null,
                        checkOcclusion,
                        tolerance,
                        timeoutMs is { } tm ? TimeSpan.FromMilliseconds(tm) : null,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["checkOcclusion"] = checkOcclusion }, selector));
            },
            cancellationToken
        );
}
