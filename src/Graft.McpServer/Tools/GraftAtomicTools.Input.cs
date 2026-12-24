using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Text input, keyboard chord, and selection MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Sets an element's value by automation id.
    /// </summary>
    /// <param name="value">Replacement text.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="redact">When true, mask the value in logs, timelines, failure reports, and tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_value")]
    [Description("setValue on an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> SetValue(
        [Description("Replacement text.")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Mask the value in logs, timelines, failure reports, and tool output. PasswordBox is always redacted.")] bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var wasRedacted = await query.SetValueWithRedactionInfoAsync(value, redact, cancellationToken).ConfigureAwait(false);
                var displayed = wasRedacted ? OperationLog.RedactedValue : value;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["value"] = displayed }, selector));
            },
            cancellationToken,
            secretToScrub: redact ? value : null
        );

    /// <summary>
    /// Types literal text into an element by automation id.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="redact">When true, mask the text in logs, timelines, failure reports, and tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_send_keys")]
    [Description("sendKeys (literal text) to an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> SendKeys(
        [Description("Literal text to type.")] string text,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Mask the text in logs, timelines, failure reports, and tool output. PasswordBox is always redacted.")] bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var wasRedacted = await query.SendKeysWithRedactionInfoAsync(text, redact, cancellationToken).ConfigureAwait(false);
                var displayed = wasRedacted ? OperationLog.RedactedValue : text;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["text"] = displayed }, selector));
            },
            cancellationToken,
            secretToScrub: redact ? text : null
        );

    /// <summary>
    /// Types literal text one Unicode scalar at a time, waiting between scalars.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="delayMs">Milliseconds to wait between scalars. Zero is allowed.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="redact">When true, mask the text in logs, timelines, failure reports, and tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_type_human")]
    [Description("typeHuman (literal text with a delay between characters) on an element by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> TypeHuman(
        [Description("Literal text to type.")] string text,
        [Description("Milliseconds to wait between characters. Zero types one character at a time with no extra pause.")] int delayMs,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Mask the text in logs, timelines, failure reports, and tool output. PasswordBox is always redacted.")] bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var wasRedacted = await query
                    .TypeHumanWithRedactionInfoAsync(text, TimeSpan.FromMilliseconds(delayMs), redact, cancellationToken)
                    .ConfigureAwait(false);
                var displayed = wasRedacted ? OperationLog.RedactedValue : text;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["text"] = displayed, ["delayMs"] = delayMs }, selector));
            },
            cancellationToken,
            secretToScrub: redact ? text : null
        );

    /// <summary>
    /// Presses one keyboard chord on an element by automation id.
    /// </summary>
    /// <param name="keys">Chord DSL (e.g. <c>Control+A</c>).</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_press_keys")]
    [Description("pressKeys: one keyboard chord (e.g. Control+A, Delete) on an element by automationId or target selector.")]
    public partial Task<CallToolResult> PressKeys(
        [Description("Chord DSL (one chord per call).")] string keys,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).PressAsync(keys, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["keys"] = keys }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Pastes text into an element via the clipboard without SendInput.
    /// </summary>
    /// <param name="text">Text to paste.</param>
    /// <param name="automationId">Target automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="restoreClipboard">When <see langword="true"/>, restores the previous clipboard contents after pasting.</param>
    /// <param name="redact">When <see langword="true"/>, masks the text in logs, timelines, failure reports, and tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_paste")]
    [Description("Paste text into an element via the clipboard (no SendInput) by automationId or target selector in the open session.")]
    public partial Task<CallToolResult> Paste(
        [Description("Text to paste.")] string text,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Restore the previous clipboard contents after pasting (default true).")] bool restoreClipboard = true,
        [Description("Mask the text in logs, timelines, failure reports, and tool output. PasswordBox is always redacted.")] bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var wasRedacted = await query
                    .PasteWithRedactionInfoAsync(text, new PasteOptions { RestoreClipboard = restoreClipboard, Redact = redact }, cancellationToken)
                    .ConfigureAwait(false);
                var displayed = wasRedacted ? OperationLog.RedactedValue : text;
                return ToolResults.Ok(
                    McpSelectors.ApplyTarget(new JsonObject { ["text"] = displayed, ["restoreClipboard"] = restoreClipboard }, selector)
                );
            },
            cancellationToken,
            secretToScrub: redact ? text : null
        );

    /// <summary>
    /// Selects a list/combo item by index.
    /// </summary>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="automationId">List or combo automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select")]
    [Description("Select a single list/combo item by index in the open session.")]
    public partial Task<CallToolResult> Select(
        [Description("Zero-based item index.")] int index,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectAsync(index, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["index"] = index }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a list/combo/tab item by display name key.
    /// </summary>
    /// <param name="key">Item name key.</param>
    /// <param name="automationId">List or combo automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_by_key")]
    [Description("Select a list/combo/tab item by name key in the open session.")]
    public partial Task<CallToolResult> SelectByKey(
        [Description("Item display / automation name.")] string key,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectAsync(key, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["key"] = key }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a TreeView path under a TreeView root.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId path.</param>
    /// <param name="automationId">TreeView automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_tree")]
    [Description("selectTree under TreeView automationId via slash-separated AutomationId path.")]
    public partial Task<CallToolResult> SelectTree(
        [Description("Slash-separated AutomationId path (root not included).")] string path,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectTreeAsync(path, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["path"] = path }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Replaces ListBox or DataGrid multi-selection by indexes (empty clears).
    /// </summary>
    /// <param name="indexes">Zero-based item/row indexes.</param>
    /// <param name="automationId">ListBox or DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_many")]
    [Description("Replace ListBox or DataGrid multi-selection by indexes in the open session (empty clears).")]
    public partial Task<CallToolResult> SelectMany(
        [Description("Zero-based item/row indexes (empty clears selection).")] int[] indexes,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                ArgumentNullException.ThrowIfNull(indexes);
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectManyAsync(indexes, cancellationToken).ConfigureAwait(false);
                var indexesJson = new JsonArray();
                foreach (var index in indexes)
                {
                    indexesJson.Add(index);
                }

                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["indexes"] = indexesJson }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a menu path under a Menu or open ContextMenu by automation id.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId segments (root not included).</param>
    /// <param name="automationId">Menu or open ContextMenu automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_menu")]
    [Description("selectMenu under Menu/ContextMenu automationId via slash-separated AutomationId path.")]
    public partial Task<CallToolResult> SelectMenu(
        [Description("Slash-separated AutomationId path (root not included).")] string path,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectMenuAsync(path, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["path"] = path }, selector));
            },
            cancellationToken
        );
}
