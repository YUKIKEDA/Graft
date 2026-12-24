using System.Text.Json;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.WebView2;

/// <summary>
/// Executes <c>invoke</c> and <c>setValue</c> against WebView2 DOM nodes via CDP
/// <c>DOM.focus</c>, <c>DOM.resolveNode</c>, and <c>Runtime.callFunctionOn</c> with JSON-serialized arguments.
/// </summary>
internal static class WebView2CdpActions
{
    private const string InvokeFunctionDeclaration =
        "function() { "
        + "if (this.disabled) { return { ok: false, error: 'Element is disabled.' }; } "
        + "if (typeof this.focus === 'function') { this.focus(); } "
        + "if (typeof this.click === 'function') { this.click(); return { ok: true }; } "
        + "this.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true })); "
        + "return { ok: true }; }";

    private const string SetValueFunctionDeclaration =
        "function(val) { "
        + "const tag = (this.tagName || '').toUpperCase(); "
        + "const type = (this.type || 'text').toLowerCase(); "
        + "const isTextInput = tag === 'INPUT' && !['button','submit','reset','checkbox','radio','file','image','hidden'].includes(type); "
        + "const isTextArea = tag === 'TEXTAREA'; "
        + "const isSelect = tag === 'SELECT'; "
        + "const isContentEditable = Boolean(this.isContentEditable); "
        + "if (!isTextInput && !isTextArea && !isSelect && !isContentEditable) { return { ok: false, error: 'Element is not editable.' }; } "
        + "if (this.disabled || this.readOnly) { return { ok: false, error: 'Element is disabled or read-only.' }; } "
        + "if (typeof this.focus === 'function') { this.focus(); } "
        + "if (isContentEditable && !isTextInput && !isTextArea && !isSelect) { this.textContent = val; } else { "
        + "const proto = isTextArea ? HTMLTextAreaElement.prototype : (isSelect ? HTMLSelectElement.prototype : HTMLInputElement.prototype); "
        + "const setter = proto && Object.getOwnPropertyDescriptor(proto, 'value')?.set; "
        + "if (setter) { setter.call(this, val); } else { this.value = val; } } "
        + "this.dispatchEvent(new Event('input', { bubbles: true })); "
        + "this.dispatchEvent(new Event('change', { bubbles: true })); "
        + "return { ok: true }; }";

    /// <summary>
    /// Invokes (focuses and clicks) a WebView2 DOM node via CDP.
    /// </summary>
    /// <param name="bridge">CDP bridge.</param>
    /// <param name="entry">Resolved DOM entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the click finishes.</returns>
    public static async Task InvokeAsync(IWebView2CdpBridge bridge, WebView2DomRegistry.Entry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var host = RequireLiveHost(entry);
        RequireActionable(entry);

        await TryFocusBestEffortAsync(bridge, host, entry.BackendNodeId, cancellationToken).ConfigureAwait(false);
        var objectId = await ResolveObjectIdAsync(bridge, host, entry.BackendNodeId, "invoke", cancellationToken).ConfigureAwait(false);

        var callParams = JsonSerializer.Serialize(
            new
            {
                objectId,
                functionDeclaration = InvokeFunctionDeclaration,
                returnByValue = true,
            }
        );

        var responseJson = await CallCdpOrThrowAsync(bridge, host, "Runtime.callFunctionOn", callParams, "invoke", cancellationToken)
            .ConfigureAwait(false);
        ValidateCallFunctionResult(responseJson, entry, "invoke");
    }

    /// <summary>
    /// Sets the value of an editable WebView2 DOM node via CDP <c>Runtime.callFunctionOn</c>
    /// with JSON-serialized <c>arguments</c> (no JavaScript string interpolation).
    /// </summary>
    /// <param name="bridge">CDP bridge.</param>
    /// <param name="entry">Resolved DOM entry.</param>
    /// <param name="value">Replacement text value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the value is updated.</returns>
    public static async Task SetValueAsync(
        IWebView2CdpBridge bridge,
        WebView2DomRegistry.Entry entry,
        string value,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(value);
        var host = RequireLiveHost(entry);
        RequireActionable(entry);

        if (!entry.IsEditable)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WebView2 element '{DescribeTarget(entry)}' ({entry.Node.ControlType}) is not editable."
            );
        }

        await TryFocusBestEffortAsync(bridge, host, entry.BackendNodeId, cancellationToken).ConfigureAwait(false);
        var objectId = await ResolveObjectIdAsync(bridge, host, entry.BackendNodeId, "setValue", cancellationToken).ConfigureAwait(false);

        var callParams = JsonSerializer.Serialize(
            new
            {
                objectId,
                functionDeclaration = SetValueFunctionDeclaration,
                arguments = new object[] { new { value } },
                returnByValue = true,
            }
        );

        var responseJson = await CallCdpOrThrowAsync(bridge, host, "Runtime.callFunctionOn", callParams, "setValue", cancellationToken)
            .ConfigureAwait(false);
        ValidateCallFunctionResult(responseJson, entry, "setValue");
    }

    private static object RequireLiveHost(WebView2DomRegistry.Entry entry)
    {
        if (!entry.HostControl.TryGetTarget(out var host))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WebView2 host for element '{DescribeTarget(entry)}' is no longer available."
            );
        }

        return host;
    }

    private static void RequireActionable(WebView2DomRegistry.Entry entry)
    {
        if (!entry.Node.Enabled || !entry.Node.Visible)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{DescribeTarget(entry)}' is not actionable (visible={entry.Node.Visible}, enabled={entry.Node.Enabled})."
            );
        }
    }

    private static async Task TryFocusBestEffortAsync(IWebView2CdpBridge bridge, object host, int backendNodeId, CancellationToken cancellationToken)
    {
        try
        {
            var focusParams = JsonSerializer.Serialize(new { backendNodeId });
            _ = await bridge.CallDevToolsProtocolMethodAsync(host, "DOM.focus", focusParams, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Non-focusable elements may reject DOM.focus; Runtime.callFunctionOn still handles click/editability checks.
        }
    }

    private static async Task<string> ResolveObjectIdAsync(
        IWebView2CdpBridge bridge,
        object host,
        int backendNodeId,
        string actionName,
        CancellationToken cancellationToken
    )
    {
        var resolveParams = JsonSerializer.Serialize(new { backendNodeId });
        var json = await CallCdpOrThrowAsync(bridge, host, "DOM.resolveNode", resolveParams, actionName, cancellationToken).ConfigureAwait(false);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (
                doc.RootElement.TryGetProperty("object", out var obj)
                && obj.TryGetProperty("objectId", out var idEl)
                && idEl.ValueKind == JsonValueKind.String
            )
            {
                var objectId = idEl.GetString();
                if (!string.IsNullOrEmpty(objectId))
                {
                    return objectId;
                }
            }
        }
        catch (JsonException ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WebView2 {actionName} failed to parse DOM.resolveNode response: {ex.Message}"
            );
        }

        throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            $"WebView2 {actionName} could not resolve DOM node (backendNodeId={backendNodeId})."
        );
    }

    private static async Task<string> CallCdpOrThrowAsync(
        IWebView2CdpBridge bridge,
        object host,
        string methodName,
        string parametersAsJson,
        string actionName,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await bridge.CallDevToolsProtocolMethodAsync(host, methodName, parametersAsJson, cancellationToken).ConfigureAwait(false);
        }
        catch (ElementActionException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WebView2 {actionName} was canceled.");
        }
        catch (TimeoutException ex)
        {
            throw new ElementActionException(GraftErrorCodes.ActionTimeout, $"WebView2 {actionName} timed out: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WebView2 {actionName} CDP call '{methodName}' failed: {ex.Message}");
        }
    }

    private static void ValidateCallFunctionResult(string responseJson, WebView2DomRegistry.Entry entry, string actionName)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("exceptionDetails", out var exceptionDetails) && exceptionDetails.ValueKind == JsonValueKind.Object)
            {
                var text = exceptionDetails.TryGetProperty("text", out var textEl) ? textEl.GetString() : "Uncaught exception";
                throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WebView2 {actionName} on '{DescribeTarget(entry)}' failed: {text}");
            }

            if (
                root.TryGetProperty("result", out var result)
                && result.TryGetProperty("value", out var valueEl)
                && valueEl.ValueKind == JsonValueKind.Object
                && valueEl.TryGetProperty("ok", out var okEl)
                && okEl.ValueKind == JsonValueKind.False
            )
            {
                var errorText = valueEl.TryGetProperty("error", out var errEl) ? errEl.GetString() : "Action rejected by DOM.";
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"WebView2 {actionName} on '{DescribeTarget(entry)}' failed: {errorText}"
                );
            }
        }
        catch (JsonException ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WebView2 {actionName} failed to parse Runtime.callFunctionOn response: {ex.Message}"
            );
        }
    }

    private static string DescribeTarget(WebView2DomRegistry.Entry entry) =>
        !string.IsNullOrWhiteSpace(entry.Node.AutomationId) ? entry.Node.AutomationId : entry.Node.Name;
}
