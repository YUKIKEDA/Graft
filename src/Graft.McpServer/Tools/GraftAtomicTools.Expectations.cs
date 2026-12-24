using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core.Selectors;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Element wait and expectation MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Expects an element's tree name.
    /// </summary>
    /// <param name="name">Expected name.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_name")]
    [Description("Expect an element's tree name in the open session.")]
    public partial Task<CallToolResult> ExpectName(
        [Description("Expected tree name.")] string name,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectNameAsync(name, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["name"] = name }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree selected state.
    /// </summary>
    /// <param name="selected">Expected selection state.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_selected")]
    [Description("Expect an element's tree selected state in the open session.")]
    public partial Task<CallToolResult> ExpectSelected(
        [Description("Expected selected state.")] bool selected,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectSelectedAsync(selected, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["selected"] = selected }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree expanded state.
    /// </summary>
    /// <param name="expanded">Expected expand state.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_expanded")]
    [Description("Expect an element's tree expanded state in the open session.")]
    public partial Task<CallToolResult> ExpectExpanded(
        [Description("Expected expanded state.")] bool expanded,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectExpandedAsync(expanded, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["expanded"] = expanded }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree checked state.
    /// </summary>
    /// <param name="checkedState">Expected checked state.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_checked")]
    [Description("Expect an element's tree checked state in the open session.")]
    public partial Task<CallToolResult> ExpectChecked(
        [Description("Expected checked state.")] bool checkedState,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectCheckedAsync(checkedState, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["checked"] = checkedState }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree enabled state.
    /// </summary>
    /// <param name="enabled">Expected enabled state.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_enabled")]
    [Description("Expect an element's tree enabled state in the open session.")]
    public partial Task<CallToolResult> ExpectEnabled(
        [Description("Expected enabled state.")] bool enabled,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectEnabledAsync(enabled, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["enabled"] = enabled }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree visible state.
    /// </summary>
    /// <param name="visible">Expected visible state.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_visible")]
    [Description("Expect an element's tree visible state in the open session.")]
    public partial Task<CallToolResult> ExpectVisible(
        [Description("Expected visible state.")] bool visible,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectVisibleAsync(visible, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["visible"] = visible }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element to be focused.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_focused")]
    [Description("Expect an element to be focused in the open session.")]
    public partial Task<CallToolResult> ExpectFocused(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectFocusedAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's open ToolTip display text.
    /// </summary>
    /// <param name="toolTip">Expected ToolTip text.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_tooltip")]
    [Description("Expect an element's open ToolTip text in the open session.")]
    public partial Task<CallToolResult> ExpectToolTip(
        [Description("Expected ToolTip text.")] string toolTip,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectToolTipAsync(toolTip, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["toolTip"] = toolTip }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree name contains a substring.
    /// </summary>
    /// <param name="substring">Expected ordinal substring.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_name_contains")]
    [Description("Expect an element's tree name contains a substring in the open session.")]
    public partial Task<CallToolResult> ExpectNameContains(
        [Description("Expected ordinal substring.")] string substring,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectNameContainsAsync(substring, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["substring"] = substring }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree name matches a regex pattern.
    /// </summary>
    /// <param name="pattern">.NET regular expression pattern.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_name_matches")]
    [Description("Expect an element's tree name matches a regex in the open session.")]
    public partial Task<CallToolResult> ExpectNameMatches(
        [Description(".NET regular expression pattern.")] string pattern,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectNameMatchesAsync(pattern, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["pattern"] = pattern }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects an element's tree value.
    /// </summary>
    /// <param name="value">Expected tree value.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_value")]
    [Description("Expect an element's tree value in the open session.")]
    public partial Task<CallToolResult> ExpectValue(
        [Description("Expected tree value.")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectValueAsync(value, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["value"] = value }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Waits until an element is present in the visual tree.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_wait_for")]
    [Description("Wait until an element is present in the open session.")]
    public partial Task<CallToolResult> WaitFor(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).WaitForAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Waits for a transient element (such as a toast or notification) to appear and optionally disappear.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="appearTimeoutMs">Optional timeout in milliseconds for the appearance phase (&gt; 0).</param>
    /// <param name="disappearTimeoutMs">Optional timeout in milliseconds for the disappearance phase (&gt; 0).</param>
    /// <param name="expectDisappear">Whether to wait for the element to disappear after appearing (default <see langword="true"/>).</param>
    /// <param name="expectedName">Optional exact ordinal node name predicate.</param>
    /// <param name="expectedNameContains">Optional non-empty ordinal substring predicate for node name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result containing the captured node metadata and disappearance flag.</returns>
    [McpServerTool(Name = "graft_wait_for_transient")]
    [Description("Wait for a transient element (such as a toast or notification) to appear and optionally disappear in the open session.")]
    public partial Task<CallToolResult> WaitForTransient(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Optional timeout in milliseconds for the appearance phase (> 0).")] int? appearTimeoutMs = null,
        [Description("Optional timeout in milliseconds for the disappearance phase (> 0).")] int? disappearTimeoutMs = null,
        [Description("When true (default), wait for the matched element to disappear after it appears.")] bool expectDisappear = true,
        [Description("Optional exact ordinal node name filter.")] string? expectedName = null,
        [Description("Optional non-empty ordinal substring filter for node name.")] string? expectedNameContains = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                if (appearTimeoutMs is <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(appearTimeoutMs), appearTimeoutMs, "appearTimeoutMs must be a positive integer.");
                }

                if (disappearTimeoutMs is <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(disappearTimeoutMs),
                        disappearTimeoutMs,
                        "disappearTimeoutMs must be a positive integer."
                    );
                }

                if (expectedNameContains is { Length: 0 })
                {
                    throw new ArgumentException("expectedNameContains must be non-empty when specified.", nameof(expectedNameContains));
                }

                var pollInterval = session.WaitOptions.ResolvedPollInterval;
                Func<Graft.Protocol.Messages.TreeNode, bool>? predicate =
                    expectedName is null && expectedNameContains is null
                        ? null
                        : node =>
                            (expectedName is null || string.Equals(node.Name, expectedName, StringComparison.Ordinal))
                            && (expectedNameContains is null || node.Name.Contains(expectedNameContains, StringComparison.Ordinal));

                var options = new Graft.Core.TransientWaitOptions
                {
                    Appear = appearTimeoutMs is { } appearMs
                        ? new Graft.Core.WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(appearMs), PollInterval = pollInterval }
                        : null,
                    Disappear = disappearTimeoutMs is { } disappearMs
                        ? new Graft.Core.WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(disappearMs), PollInterval = pollInterval }
                        : null,
                    ExpectDisappear = expectDisappear,
                    Predicate = predicate,
                };

                var node = await session.GetBy(selector).WaitForTransientAsync(options, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    new JsonObject
                    {
                        ["name"] = node.Name,
                        ["automationId"] = node.AutomationId,
                        ["runtimeId"] = node.RuntimeId,
                        ["controlType"] = node.ControlType,
                        ["disappeared"] = expectDisappear,
                    }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Waits until an element is not found or not visible.
    /// </summary>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_gone")]
    [Description("Wait until an element is gone or not visible in the open session.")]
    public partial Task<CallToolResult> ExpectGone(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectGoneAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Waits until the number of elements matching the selector equals <paramref name="count"/>.
    /// </summary>
    /// <param name="count">Expected matching element count (&gt;= 0).</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_count")]
    [Description("Wait until the number of elements matching automationId or target selector equals count in the open session.")]
    public partial Task<CallToolResult> ExpectCount(
        [Description("Expected matching element count (>= 0).")] int count,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ExpectCountAsync(count, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["count"] = count }, selector));
            },
            cancellationToken
        );
}
