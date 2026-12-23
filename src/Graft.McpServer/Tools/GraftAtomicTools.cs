using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.Protocol;
using Graft.Protocol.Framing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Session-scoped atomic MCP tools wrapping Fluent Core APIs.
/// </summary>
[McpServerToolType]
public sealed partial class GraftAtomicTools
{
    internal const int MaxGetTreeDepth = AgentConnection.DefaultTreeDepth;
    internal const int MaxGetTreeMaxNodes = AgentConnection.DefaultTreeMaxNodes;

    private readonly GraftSessionHub _hub;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraftAtomicTools"/> class.
    /// </summary>
    /// <param name="hub">Process-wide session hub.</param>
    public GraftAtomicTools(GraftSessionHub hub)
    {
        _hub = hub;
    }

    /// <summary>
    /// Launches an instrumented app and opens the MCP session.
    /// </summary>
    /// <param name="appPath">Absolute path to exe or csproj.</param>
    /// <param name="configuration">MSBuild configuration when <paramref name="appPath"/> is a csproj.</param>
    /// <param name="timeoutSeconds">Launch + handshake budget in seconds.</param>
    /// <param name="workingDirectory">Optional working directory under the allowed roots.</param>
    /// <param name="arguments">Optional command-line arguments passed via ArgumentList.</param>
    /// <param name="noBuild">When true and launching a csproj, passes --no-build.</param>
    /// <param name="initialWindowWidth">Optional initial window width in pixels.</param>
    /// <param name="initialWindowHeight">Optional initial window height in pixels.</param>
    /// <param name="initialWindowX">Optional initial window X coordinate in pixels.</param>
    /// <param name="initialWindowY">Optional initial window Y coordinate in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_launch")]
    [Description(
        "Launch an instrumented app and open a Graft session. Fails if a session is already open. "
            + "appPath and workingDirectory must be under the server's allowed roots (default: its working directory; see GRAFT_MCP_ALLOWED_ROOTS)."
    )]
    public partial Task<CallToolResult> Launch(
        [Description("Absolute path to the app exe or csproj, inside the allowed roots.")] string appPath,
        [Description("MSBuild configuration (default GraftTest).")] string? configuration = null,
        [Description("Launch timeout in seconds (default 30).")] double? timeoutSeconds = null,
        [Description("Optional working directory inside the allowed roots.")] string? workingDirectory = null,
        [Description("Optional command-line arguments.")] string[]? arguments = null,
        [Description("Pass --no-build when launching a csproj.")] bool noBuild = false,
        [Description("Optional initial window width in pixels.")] int? initialWindowWidth = null,
        [Description("Optional initial window height in pixels.")] int? initialWindowHeight = null,
        [Description("Optional initial window X coordinate in pixels.")] int? initialWindowX = null,
        [Description("Optional initial window Y coordinate in pixels.")] int? initialWindowY = null,
        CancellationToken cancellationToken = default
    ) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is not null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "A session is already open. Call graft_dispose first.");
                }

                if (string.IsNullOrWhiteSpace(appPath))
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "appPath must be non-empty.");
                }

                return await InvokeGuardedAsync(async () =>
                    {
                        var fullAppPath = McpPathPolicy.EnsureAllowed(appPath, "appPath");
                        var fullWorkingDir = string.IsNullOrWhiteSpace(workingDirectory)
                            ? null
                            : McpPathPolicy.EnsureAllowed(workingDirectory, "workingDirectory");
                        var options = new LaunchOptions
                        {
                            AppPath = fullAppPath,
                            Configuration = LaunchOptions.NormalizeConfiguration(configuration),
                            Timeout = ResolveLaunchTimeout(timeoutSeconds),
                            WorkingDirectory = fullWorkingDir,
                            Arguments = arguments,
                            NoBuild = noBuild,
                            InitialWindowWidth = initialWindowWidth,
                            InitialWindowHeight = initialWindowHeight,
                            InitialWindowX = initialWindowX,
                            InitialWindowY = initialWindowY,
                        };

                        var launched = await Application.LaunchAsync(options, cancellationToken).ConfigureAwait(false);
                        _hub.SetSession(launched);
                        return ToolResults.Ok(new JsonObject { ["processId"] = launched.ProcessId, ["appPath"] = fullAppPath });
                    })
                    .ConfigureAwait(false);
            },
            cancellationToken
        );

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
        [Description("When true, mask the value in logs, timelines, failure reports, and tool output. PasswordBox inputs are always redacted.")]
            bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                await query.SetValueAsync(value, redact, cancellationToken).ConfigureAwait(false);
                var displayed = redact || query.LastInputRedacted ? OperationLog.RedactedValue : value;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["value"] = displayed }, selector));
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
        [Description("When true, mask the text in logs, timelines, failure reports, and tool output. PasswordBox inputs are always redacted.")]
            bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                await query.SendKeysAsync(text, redact, cancellationToken).ConfigureAwait(false);
                var displayed = redact || query.LastInputRedacted ? OperationLog.RedactedValue : text;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["text"] = displayed }, selector));
            },
            cancellationToken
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
        [Description("When true, mask the text in logs, timelines, failure reports, and tool output. PasswordBox inputs are always redacted.")]
            bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                await query.TypeHumanAsync(text, TimeSpan.FromMilliseconds(delayMs), redact, cancellationToken).ConfigureAwait(false);
                var displayed = redact || query.LastInputRedacted ? OperationLog.RedactedValue : text;
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["text"] = displayed, ["delayMs"] = delayMs }, selector));
            },
            cancellationToken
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

    /// <summary>
    /// Reads DataGrid cell display text by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with text.</returns>
    [McpServerTool(Name = "graft_get_cell_text")]
    [Description("Get DataGrid cell text by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> GetCellText(
        [Description("Zero-based row index.")] int row,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var text = columnKey is null
                    ? await session.GetBy(selector).GetCellTextAsync(row, column!.Value, cancellationToken).ConfigureAwait(false)
                    : await session.GetBy(selector).GetCellTextAsync(row, columnKey, cancellationToken).ConfigureAwait(false);
                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["text"] = text }, selector);
                if (columnKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = columnKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Sets a DataGrid cell value by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="value">Replacement text (CheckBox: True/False).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_cell_value")]
    [Description("Set DataGrid cell value by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> SetCellValue(
        [Description("Zero-based row index.")] int row,
        [Description("Replacement text (CheckBox: True/False).")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (columnKey is null)
                {
                    await session.GetBy(selector).SetCellValueAsync(row, column!.Value, value, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).SetCellValueAsync(row, columnKey, value, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["value"] = value }, selector);
                if (columnKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = columnKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a DataGrid cell by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_cell")]
    [Description("selectCell on a DataGrid by row and column/columnKey in the open session.")]
    public Task<CallToolResult> SelectCell(
        [Description("Zero-based row index.")] int row,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (columnKey is null)
                {
                    await session.GetBy(selector).SelectCellAsync(row, column!.Value, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).SelectCellAsync(row, columnKey, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row }, selector);
                if (columnKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = columnKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a DataGrid row by column Header key and cell value.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_row")]
    [Description("selectRow on a DataGrid by columnKey + value in the open session.")]
    public Task<CallToolResult> SelectRow(
        [Description("Column Header.")] string columnKey,
        [Description("Exact cell display text.")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectRowAsync(columnKey, value, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["columnKey"] = columnKey, ["value"] = value }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Clicks a DataGrid column header (sort UI).
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_click_column_header")]
    [Description("clickColumnHeader on a DataGrid in the open session.")]
    public Task<CallToolResult> ClickColumnHeader(
        [Description("Column Header.")] string columnKey,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ClickColumnHeaderAsync(columnKey, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["columnKey"] = columnKey }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Adds a DataGrid row.
    /// </summary>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_add_row")]
    [Description("addRow on a DataGrid in the open session.")]
    public Task<CallToolResult> AddRow(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).AddRowAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Deletes selected DataGrid rows.
    /// </summary>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_delete_selected_rows")]
    [Description("deleteSelectedRows on a DataGrid in the open session.")]
    public Task<CallToolResult> DeleteSelectedRows(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).DeleteSelectedRowsAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects DataGrid cell display text by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="text">Expected cell text.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_cell_text")]
    [Description("Expect DataGrid cell text by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> ExpectCellText(
        [Description("Zero-based row index.")] int row,
        [Description("Expected cell text.")] string text,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (columnKey is null)
                {
                    await session.GetBy(selector).ExpectCellTextAsync(row, column!.Value, text, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).ExpectCellTextAsync(row, columnKey, text, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["text"] = text }, selector);
                if (columnKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = columnKey;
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

    /// <summary>
    /// Captures the live visual tree for the current target window.
    /// </summary>
    /// <param name="depth">Optional maximum tree depth (0..25; defaults to 25).</param>
    /// <param name="maxNodes">Optional maximum node count (1..2000; defaults to 2000).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result containing the serialized tree root and truncation metadata.</returns>
    [McpServerTool(Name = "graft_get_tree")]
    [Description("Inspect the live visual tree of the current target window without triggering a failure report.")]
    public Task<CallToolResult> GetTree(
        [Description("Optional maximum tree depth (0 to 25; default 25).")] int? depth = null,
        [Description("Optional maximum node count (1 to 2000; default 2000).")] int? maxNodes = null,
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
    /// Pins the app's registered <c>GraftClock</c> to an ISO-8601 UTC timestamp.
    /// </summary>
    /// <param name="utcTime">ISO-8601 UTC timestamp string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_fixed_time")]
    [Description("Pin the app's registered GraftClock (TimeProvider) to an ISO-8601 UTC timestamp.")]
    public partial Task<CallToolResult> SetFixedTime(
        [Description("ISO-8601 UTC timestamp (e.g. 2026-01-01T00:00:00Z).")] string utcTime,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (
                    !DateTimeOffset.TryParse(
                        utcTime,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.RoundtripKind | System.Globalization.DateTimeStyles.AssumeUniversal,
                        out var timestamp
                    )
                )
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "utcTime must be a valid ISO-8601 timestamp.");
                }

                await session.SetFixedTimeAsync(timestamp, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    new JsonObject { ["utcTime"] = timestamp.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Advances the app's registered <c>GraftClock</c> by a non-negative delta in milliseconds.
    /// </summary>
    /// <param name="deltaMs">Non-negative duration in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_advance_time")]
    [Description("Advance the app's registered GraftClock (TimeProvider) by deltaMs milliseconds, firing due timers deterministically in order.")]
    public partial Task<CallToolResult> AdvanceTime(
        [Description("Non-negative duration in milliseconds.")] double deltaMs,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (!double.IsFinite(deltaMs) || deltaMs < 0)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "deltaMs must be a non-negative finite number.");
                }

                await session.AdvanceTimeAsync(TimeSpan.FromMilliseconds(deltaMs), cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["deltaMs"] = deltaMs });
            },
            cancellationToken
        );

    /// <summary>
    /// Returns buffered application-side runtime diagnostics (binding errors and unhandled exceptions).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_get_diagnostics")]
    [Description("Return buffered WPF data-binding errors and unhandled exceptions captured by the in-process agent.")]
    public partial Task<CallToolResult> GetDiagnostics(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var result = await session.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
                var entries = new JsonArray();
                foreach (var entry in result.Entries)
                {
                    var obj = new JsonObject
                    {
                        ["timestamp"] = entry.Timestamp,
                        ["category"] = entry.Category,
                        ["message"] = entry.Message,
                    };
                    if (entry.Source is not null)
                    {
                        obj["source"] = entry.Source;
                    }

                    entries.Add(obj);
                }

                return ToolResults.Ok(new JsonObject { ["entries"] = entries });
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

    /// <summary>
    /// Arms the next Graft OpenFile seam with a file path (OK, one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_file")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) to return a path (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFile(
        [Description("File path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmOpenFileAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFile seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_file_cancel")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFileCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmOpenFileCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft SaveFile seam with a file path (OK, one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_save_file")]
    [Description("Arm the next SaveFileDialog.ShowDialog (RunDialog seam) to return a path (one-shot).")]
    public partial Task<CallToolResult> ArmSaveFile(
        [Description("File path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmSaveFileAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft SaveFile seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_save_file_cancel")]
    [Description("Arm the next SaveFileDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmSaveFileCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmSaveFileCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFolder seam with a folder path (OK, one-shot).
    /// </summary>
    /// <param name="path">Folder path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_folder")]
    [Description("Arm the next OpenFolderDialog.ShowDialog (RunDialog seam) to return a folder path (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFolder(
        [Description("Folder path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmOpenFolderAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFolder seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_folder_cancel")]
    [Description("Arm the next OpenFolderDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFolderCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmOpenFolderCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFile seam with multiple file paths (OK, one-shot).
    /// </summary>
    /// <param name="paths">File paths to return when <c>Multiselect</c> is enabled.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_files")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) to return multiple paths when Multiselect is enabled (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFiles(
        [Description("File paths to return (inside the allowed roots).")] string[] paths,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (paths is null || paths.Length == 0)
                {
                    throw new ArgumentException("At least one path is required.", nameof(paths));
                }

                var allowedPaths = new string[paths.Length];
                for (var i = 0; i < paths.Length; i++)
                {
                    allowedPaths[i] = McpPathPolicy.EnsureAllowed(paths[i], $"paths[{i}]");
                }

                await session.ArmOpenFileAsync(allowedPaths, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["paths"] = new JsonArray(allowedPaths.Select(p => JsonValue.Create(p)).ToArray()) });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next MessageBox.Show with a MessageBoxResult (one-shot).
    /// </summary>
    /// <param name="result">MessageBoxResult name: None, OK, Cancel, Yes, or No.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_message_box")]
    [Description("Arm the next MessageBox.Show to return a MessageBoxResult (None/OK/Cancel/Yes/No, one-shot).")]
    public partial Task<CallToolResult> ArmMessageBox(
        [Description("MessageBoxResult name: None, OK, Cancel, Yes, or No.")] string result,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmMessageBoxAsync(result, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["result"] = result });
            },
            cancellationToken
        );

    /// <summary>
    /// Returns the payload captured from the most recent intercepted <c>MessageBox.Show</c> call.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_get_last_message_box")]
    [Description("Return the text, caption, button, and icon captured from the most recent intercepted MessageBox.Show call.")]
    public partial Task<CallToolResult> GetLastMessageBox(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var capture = await session.GetLastMessageBoxAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    capture is null
                        ? new JsonObject { ["captured"] = false }
                        : new JsonObject
                        {
                            ["captured"] = true,
                            ["text"] = capture.Text,
                            ["caption"] = capture.Caption,
                            ["button"] = capture.Button,
                            ["icon"] = capture.Icon,
                        }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Disposes the open Graft session (pipe + child process).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_dispose")]
    [Description("Dispose the open Graft session (closes pipe and kills the app process).")]
    public partial Task<CallToolResult> DisposeSession(CancellationToken cancellationToken = default) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "No open session to dispose.");
                }

                try
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                    return ToolResults.Ok(new JsonObject { ["disposed"] = true });
                }
                catch (GraftException ex)
                {
                    return ToolResults.FromException(ex);
                }
                finally
                {
                    _hub.SetSession(null);
                }
            },
            cancellationToken
        );

    internal static TimeSpan ResolveLaunchTimeout(double? timeoutSeconds)
    {
        if (timeoutSeconds is not { } seconds)
        {
            return LaunchOptions.DefaultTimeout;
        }

        if (!double.IsFinite(seconds) || seconds <= 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), timeoutSeconds, "timeoutSeconds must be a finite positive number.");
        }

        return TimeSpan.FromSeconds(seconds);
    }

    internal static (int Depth, int MaxNodes) ResolveGetTreeLimits(int? depth, int? maxNodes)
    {
        var resolvedDepth = depth ?? MaxGetTreeDepth;
        if (resolvedDepth < 0 || resolvedDepth > MaxGetTreeDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, $"depth must be between 0 and {MaxGetTreeDepth}.");
        }

        var resolvedMaxNodes = maxNodes ?? MaxGetTreeMaxNodes;
        if (resolvedMaxNodes <= 0 || resolvedMaxNodes > MaxGetTreeMaxNodes)
        {
            throw new ArgumentOutOfRangeException(nameof(maxNodes), maxNodes, $"maxNodes must be between 1 and {MaxGetTreeMaxNodes}.");
        }

        return (resolvedDepth, resolvedMaxNodes);
    }

    internal static async Task<CallToolResult> InvokeGuardedAsync(Func<Task<CallToolResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (GraftException ex)
        {
            return ToolResults.FromException(ex);
        }
        catch (ArgumentException ex)
        {
            return ToolResults.Error(GraftErrorCodes.ActionFailed, ex.Message);
        }
    }

    private static void EnsureColumnXor(int? column, string? columnKey)
    {
        var hasColumn = column is not null;
        var hasKey = !string.IsNullOrWhiteSpace(columnKey);
        if (hasColumn == hasKey)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Exactly one of column or columnKey is required.");
        }
    }

    private Task<CallToolResult> WithSessionAsync(Func<GraftSession, Task<CallToolResult>> action, CancellationToken cancellationToken) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "No open session. Call graft_launch first.");
                }

                return await InvokeGuardedAsync(() => action(session)).ConfigureAwait(false);
            },
            cancellationToken
        );
}
