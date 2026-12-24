using System.Text.Json;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;
using Graft.Protocol.Messages;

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
        + "const type = (this.type || 'text').trim().toLowerCase(); "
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

        try
        {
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
        finally
        {
            await TryReleaseObjectBestEffortAsync(bridge, host, objectId).ConfigureAwait(false);
        }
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

        try
        {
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
        finally
        {
            await TryReleaseObjectBestEffortAsync(bridge, host, objectId).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves <paramref name="selector"/> to either a validated WebView2 DOM entry or a native WPF selector.
    /// </summary>
    /// <remarks>
    /// Negative synthetic runtime IDs validate against <paramref name="domRegistry"/> without re-walking or
    /// renumbering. Non-negative runtime IDs take the native WPF fast path with zero CDP calls.
    /// </remarks>
    /// <param name="treeProvider">WPF tree provider capable of merging WebView2 subtrees.</param>
    /// <param name="domRegistry">Synthetic DOM runtime ID registry.</param>
    /// <param name="selector">Incoming element selector.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved DOM entry (when targeting WebView2) and the selector to pass to the native fallback.</returns>
    public static async Task<(WebView2DomRegistry.Entry? DomEntry, ElementSelector NativeSelector)> TryResolveTargetAsync(
        WpfUiTreeProvider treeProvider,
        WebView2DomRegistry domRegistry,
        ElementSelector selector,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(treeProvider);
        ArgumentNullException.ThrowIfNull(domRegistry);
        ArgumentNullException.ThrowIfNull(selector);

        if (selector.RuntimeId is < 0)
        {
            var runtimeId = selector.RuntimeId.Value;
            if (!domRegistry.TryGet(runtimeId, out var directEntry))
            {
                // Do not fall through to a re-walk that resets and reassigns synthetic IDs from -1.
                throw new ElementResolveException(GraftErrorCodes.ElementNotFound, $"No element matched runtimeId {runtimeId}.");
            }

            ValidateDirectSyntheticEntry(directEntry, domRegistry, selector, runtimeId);
            return (directEntry, selector);
        }

        if (selector.RuntimeId is >= 0)
        {
            // Positive/zero runtime IDs belong strictly to native WPF elements.
            return (null, selector);
        }

        var merged = await treeProvider.TryCaptureMergedForResolveAsync(cancellationToken).ConfigureAwait(false);
        if (merged is null)
        {
            return (null, selector);
        }

        var matched = WpfVisualTreeWalker.ResolveFromMergedTree(merged.Root, merged.Truncated, WpfVisualTreeWalker.ResolveOptions, selector);
        if (matched.RuntimeId < 0)
        {
            if (!domRegistry.TryGet(matched.RuntimeId, out var entry))
            {
                throw new ElementResolveException(
                    GraftErrorCodes.ElementNotFound,
                    $"WebView2 element '{matched.AutomationId}' is no longer available."
                );
            }

            return (entry, selector);
        }

        // Reuse the resolved native runtimeId so ResolveCore hits LastCaptures instead of re-walking the tree.
        var nativeSelector = !string.IsNullOrWhiteSpace(matched.AutomationId)
            ? new ElementSelector { AutomationId = matched.AutomationId, RuntimeId = matched.RuntimeId }
            : selector;
        return (null, nativeSelector);
    }

    private static void ValidateDirectSyntheticEntry(
        WebView2DomRegistry.Entry directEntry,
        WebView2DomRegistry domRegistry,
        ElementSelector selector,
        int runtimeId
    )
    {
        var node = directEntry.Node;
        if (!selector.HasScoringField)
        {
            var automationId = string.IsNullOrWhiteSpace(selector.AutomationId) ? null : selector.AutomationId.Trim();
            if (automationId is not null && !string.Equals(node.AutomationId, automationId, StringComparison.Ordinal))
            {
                throw new ElementResolveException(
                    GraftErrorCodes.ElementNotFound,
                    $"No element matched runtimeId {runtimeId} and automationId '{automationId}'."
                );
            }

            return;
        }

        if (selector.Nth is < 0)
        {
            throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "Selector.Nth must be >= 0 when specified.");
        }

        if (!string.IsNullOrWhiteSpace(selector.AutomationId) && !string.Equals(node.AutomationId, selector.AutomationId, StringComparison.Ordinal))
        {
            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"No element matched runtimeId {runtimeId} and automationId '{selector.AutomationId}'."
            );
        }

        if (!string.IsNullOrWhiteSpace(selector.Name) && !string.Equals(node.Name, selector.Name, StringComparison.Ordinal))
        {
            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"No element matched runtimeId {runtimeId} and name '{selector.Name}'."
            );
        }

        if (!string.IsNullOrWhiteSpace(selector.ControlType) && !string.Equals(node.ControlType, selector.ControlType, StringComparison.Ordinal))
        {
            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"No element matched runtimeId {runtimeId} and controlType '{selector.ControlType}'."
            );
        }

        if (string.IsNullOrWhiteSpace(selector.NearAutomationId) && selector.Nth is null)
        {
            return;
        }

        var query = new SelectorQuery
        {
            AutomationId = selector.AutomationId,
            Name = selector.Name,
            ControlType = selector.ControlType,
            NearAutomationId = selector.NearAutomationId,
            Nth = selector.Nth,
        };

        if (domRegistry.TryGetLastMergedTree(out var lastMergedRoot))
        {
            (int Index, int Count) place;
            try
            {
                place = SelectorScoring.Place(lastMergedRoot, node, query);
            }
            catch (SelectorMatchException ex)
            {
                throw new ElementResolveException(ex.Code, ex.Message);
            }

            if (place.Index < 0)
            {
                throw new ElementResolveException(
                    GraftErrorCodes.ElementNotFound,
                    $"No element matched runtimeId {runtimeId} for the requested selector."
                );
            }

            if (selector.Nth is { } nth && place.Index != nth)
            {
                throw new ElementResolveException(
                    GraftErrorCodes.ElementNotFound,
                    $"Selector.Nth {nth} does not match runtimeId {runtimeId} (index={place.Index}, count={place.Count})."
                );
            }

            return;
        }

        var hasHardCriterion =
            !string.IsNullOrWhiteSpace(selector.AutomationId)
            || !string.IsNullOrWhiteSpace(selector.Name)
            || !string.IsNullOrWhiteSpace(selector.ControlType);
        if (!hasHardCriterion)
        {
            if (string.IsNullOrWhiteSpace(selector.NearAutomationId))
            {
                throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "Selector must specify at least one criterion.");
            }

            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"No element matched runtimeId {runtimeId} and nearAutomationId '{selector.NearAutomationId}'."
            );
        }

        if (selector.Nth is > 0)
        {
            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"Selector.Nth {selector.Nth} is out of range for runtimeId {runtimeId}."
            );
        }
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

    private static async Task TryReleaseObjectBestEffortAsync(IWebView2CdpBridge bridge, object host, string objectId)
    {
        try
        {
            var releaseParams = JsonSerializer.Serialize(new { objectId });
            _ = await bridge
                .CallDevToolsProtocolMethodAsync(host, "Runtime.releaseObject", releaseParams, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort cleanup: never mask the primary action result or error.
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
