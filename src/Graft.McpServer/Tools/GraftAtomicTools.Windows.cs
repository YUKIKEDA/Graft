using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using Graft.Protocol.Framing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Tree inspection and window lifecycle MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Captures the live visual tree for the current target window.
    /// </summary>
    /// <param name="depth">Optional maximum tree depth (0..50; defaults to 50).</param>
    /// <param name="maxNodes">Optional maximum node count (1..4000; defaults to 4000).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result containing the serialized tree root and truncation metadata.</returns>
    [McpServerTool(Name = "graft_get_tree")]
    [Description("Inspect the live visual tree of the current target window without triggering a failure report.")]
    public partial Task<CallToolResult> GetTree(
        [Description("Optional maximum tree depth (0 to 50; default 50).")] int? depth = null,
        [Description("Optional maximum node count (1 to 4000; default 4000).")] int? maxNodes = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var (resolvedDepth, resolvedMaxNodes) = ResolveGetTreeLimits(depth, maxNodes);
                var result = await session.GetTreeAsync(resolvedDepth, resolvedMaxNodes, cancellationToken).ConfigureAwait(false);
                var rootNode = JsonSerializer.SerializeToNode(result.Root, JsonMessageCodec.Options);
                return ToolResults.Ok(
                    new JsonObject
                    {
                        ["root"] = rootNode,
                        ["truncated"] = result.Truncated,
                        ["depth"] = resolvedDepth,
                        ["maxNodes"] = resolvedMaxNodes,
                    }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Lists open windows in the target process.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_list_windows")]
    [Description("List open windows with session-local windowId values.")]
    public partial Task<CallToolResult> ListWindows(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var result = await session.ListWindowsAsync(cancellationToken).ConfigureAwait(false);
                var windows = new JsonArray();
                foreach (var window in result.Windows)
                {
                    windows.Add(
                        new JsonObject
                        {
                            ["windowId"] = window.WindowId,
                            ["title"] = window.Title,
                            ["automationId"] = window.AutomationId,
                            ["isModal"] = window.IsModal,
                            ["isActive"] = window.IsActive,
                        }
                    );
                }

                return ToolResults.Ok(new JsonObject { ["windows"] = windows });
            },
            cancellationToken
        );

    /// <summary>
    /// Switches the agent target window.
    /// </summary>
    /// <param name="windowId">Session-local window id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_switch_window")]
    [Description("Switch the agent target window by session-local windowId.")]
    public partial Task<CallToolResult> SwitchWindow(
        [Description("Session-local window id from graft_list_windows.")] int windowId,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.SwitchToWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["windowId"] = windowId });
            },
            cancellationToken
        );

    /// <summary>
    /// Performs best-effort activation on a window without changing the current target window.
    /// </summary>
    /// <param name="windowId">Optional session-local window id. Defaults to the current target window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_activate_window")]
    [Description("Bring a window to the foreground (best-effort) without changing the current target window. Defaults to the current target window.")]
    public partial Task<CallToolResult> ActivateWindow(
        [Description("Optional session-local window id from graft_list_windows.")] int? windowId = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.ActivateWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject();
                if (windowId is not null)
                {
                    payload["windowId"] = windowId.Value;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Resizes a window in device-independent pixels.
    /// </summary>
    /// <param name="width">Positive target width in DIP.</param>
    /// <param name="height">Positive target height in DIP.</param>
    /// <param name="windowId">Optional session-local window id. Defaults to the current target window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_resize_window")]
    [Description("Resize a window to width x height in device-independent pixels (DIP). Defaults to the current target window.")]
    public partial Task<CallToolResult> ResizeWindow(
        [Description("Positive target width in DIP.")] double width,
        [Description("Positive target height in DIP.")] double height,
        [Description("Optional session-local window id from graft_list_windows.")] int? windowId = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.ResizeWindowAsync(width, height, windowId, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject { ["width"] = width, ["height"] = height };
                if (windowId is not null)
                {
                    payload["windowId"] = windowId.Value;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Moves a window in device-independent pixels.
    /// </summary>
    /// <param name="left">Target left edge coordinate in DIP.</param>
    /// <param name="top">Target top edge coordinate in DIP.</param>
    /// <param name="windowId">Optional session-local window id. Defaults to the current target window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_move_window")]
    [Description("Move a window to (left, top) in device-independent pixels (DIP). Defaults to the current target window.")]
    public partial Task<CallToolResult> MoveWindow(
        [Description("Target left edge coordinate in DIP.")] double left,
        [Description("Target top edge coordinate in DIP.")] double top,
        [Description("Optional session-local window id from graft_list_windows.")] int? windowId = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.MoveWindowAsync(left, top, windowId, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject { ["left"] = left, ["top"] = top };
                if (windowId is not null)
                {
                    payload["windowId"] = windowId.Value;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Sets a window's state (normal, minimized, or maximized).
    /// </summary>
    /// <param name="state">Target window state: normal, minimized, or maximized.</param>
    /// <param name="windowId">Optional session-local window id. Defaults to the current target window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_window_state")]
    [Description("Set a window's state to normal, minimized, or maximized. Defaults to the current target window.")]
    public partial Task<CallToolResult> SetWindowState(
        [Description("Target window state: normal, minimized, or maximized.")] string state,
        [Description("Optional session-local window id from graft_list_windows.")] int? windowId = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.SetWindowStateAsync(state, windowId, cancellationToken).ConfigureAwait(false);
                var payload = new JsonObject { ["state"] = state };
                if (windowId is not null)
                {
                    payload["windowId"] = windowId.Value;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Waits for a window by title and/or automation id.
    /// </summary>
    /// <param name="title">Optional exact title.</param>
    /// <param name="automationId">Optional exact automation id.</param>
    /// <param name="switchTo">When true (default), switches to the matched window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wait_for_window")]
    [Description("Wait for a window by title and/or automationId. Defaults to switching the target to the match.")]
    public partial Task<CallToolResult> WaitForWindow(
        [Description("Exact title (optional).")] string? title = null,
        [Description("Exact automation id (optional).")] string? automationId = null,
        [Description("Switch to match (default true).")] bool switchTo = true,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var window = await session.WaitForWindowAsync(title, automationId, switchTo, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    new JsonObject
                    {
                        ["windowId"] = window.WindowId,
                        ["title"] = window.Title,
                        ["automationId"] = window.AutomationId,
                        ["isModal"] = window.IsModal,
                        ["isActive"] = window.IsActive,
                        ["switched"] = switchTo,
                    }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Waits until a window by title and/or automation id is closed.
    /// </summary>
    /// <param name="title">Optional exact title.</param>
    /// <param name="automationId">Optional exact automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wait_for_window_closed")]
    [Description("Wait until a window by title and/or automationId is closed.")]
    public partial Task<CallToolResult> WaitForWindowClosed(
        [Description("Exact title (optional).")] string? title = null,
        [Description("Exact automation id (optional).")] string? automationId = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.WaitForWindowClosedAsync(title, automationId, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    new JsonObject
                    {
                        ["title"] = title,
                        ["automationId"] = automationId,
                        ["closed"] = true,
                    }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Invokes an element that may open a window (modal-safe BeginInvoke path).
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="waitForNewWindow">When true (default), wait for a new WPF window and switch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_invoke_opening_window")]
    [Description(
        "Invoke an element that may open a window (BeginInvoke). By default waits for a new WPF window. Set waitForNewWindow=false for OpenFile, SaveFile, OpenFolder, or MessageBox seams."
    )]
    public partial Task<CallToolResult> InvokeOpeningWindow(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Wait for new WPF window (default true).")] bool waitForNewWindow = true,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var window = await session.GetBy(selector).InvokeOpeningWindowAsync(waitForNewWindow, cancellationToken).ConfigureAwait(false);
                if (window is null)
                {
                    return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["waitForNewWindow"] = false }, selector));
                }

                return ToolResults.Ok(
                    McpSelectors.ApplyTarget(
                        new JsonObject
                        {
                            ["windowId"] = window.WindowId,
                            ["title"] = window.Title,
                            ["windowAutomationId"] = window.AutomationId,
                            ["isModal"] = window.IsModal,
                        },
                        selector
                    )
                );
            },
            cancellationToken
        );
}
