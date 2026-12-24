namespace Graft.Instrumentation.Wpf.WebView2;

/// <summary>
/// Abstraction over WebView2 DevTools Protocol calls so unit tests can inject a mock bridge
/// without depending on the WebView2 NuGet package or runtime.
/// </summary>
internal interface IWebView2CdpBridge
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="element"/> is a WPF <c>WebView2</c> host control.
    /// </summary>
    /// <param name="element">Candidate WPF visual element.</param>
    /// <returns><see langword="true"/> if the element is a WebView2 control.</returns>
    bool IsWebView2Control(object element);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="webView2Control"/> has an initialized <c>CoreWebView2</c>.
    /// </summary>
    /// <param name="webView2Control">WebView2 host control (expected to be queried on the UI thread).</param>
    /// <returns><see langword="true"/> if CDP calls can be issued against this host.</returns>
    bool IsReady(object webView2Control);

    /// <summary>
    /// Invokes <c>CoreWebView2.CallDevToolsProtocolMethodAsync</c> without blocking the WPF UI dispatcher.
    /// </summary>
    /// <param name="webView2Control">WebView2 host control.</param>
    /// <param name="methodName">Chrome DevTools Protocol method name (for example <c>DOMSnapshot.captureSnapshot</c>).</param>
    /// <param name="parametersAsJson">JSON-encoded CDP parameters object.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The raw JSON string returned by CDP.</returns>
    Task<string> CallDevToolsProtocolMethodAsync(
        object webView2Control,
        string methodName,
        string parametersAsJson,
        CancellationToken cancellationToken = default
    );
}
