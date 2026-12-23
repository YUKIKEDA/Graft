using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using Graft.McpServer.Security;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Atomic file drag-and-drop MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Simulates dropping files onto a WPF <c>AllowDrop</c> target (<c>DataFormats.FileDrop</c>).
    /// </summary>
    /// <param name="paths">Non-empty array of file paths (each enforced against <see cref="McpPathPolicy"/>).</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_drop_files")]
    [Description(
        "Simulate WPF file drag-and-drop (DataFormats.FileDrop) onto an AllowDrop target in the open session. "
            + "All paths must be under the server's allowed roots (GRAFT_MCP_ALLOWED_ROOTS)."
    )]
    public partial Task<CallToolResult> DropFiles(
        [Description("Non-empty array of file paths inside the allowed roots.")] string[] paths,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (paths is null || paths.Length == 0)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "paths must contain at least one file path.");
                }

                var allowedPaths = new string[paths.Length];
                for (var i = 0; i < paths.Length; i++)
                {
                    allowedPaths[i] = McpPathPolicy.EnsureAllowed(paths[i], $"paths[{i}]");
                }

                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).DropFilesAsync(allowedPaths, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject { ["count"] = allowedPaths.Length };
                McpSelectors.ApplyTarget(payload, selector);
                return ToolResults.Ok(payload);
            },
            cancellationToken
        );
}
