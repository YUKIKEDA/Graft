using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Graft.Instrumentation;

namespace Graft.Instrumentation.Wpf.WebView2;

/// <summary>
/// Reflection-based <see cref="IWebView2CdpBridge"/> for <c>Microsoft.Web.WebView2.Wpf.WebView2</c>
/// with zero compile-time dependency on WebView2 packages.
/// </summary>
internal sealed class ReflectionWebView2CdpBridge : IWebView2CdpBridge
{
    /// <summary>
    /// Full type name of the WPF WebView2 host control.
    /// </summary>
    public const string WebView2TypeFullName = "Microsoft.Web.WebView2.Wpf.WebView2";

    /// <summary>
    /// Shared singleton instance.
    /// </summary>
    public static readonly ReflectionWebView2CdpBridge Instance = new();

    private static readonly TimeSpan DefaultCdpTimeout = TimeSpan.FromSeconds(15);

    private ReflectionWebView2CdpBridge() { }

    /// <inheritdoc />
    public bool IsWebView2Control(object element)
    {
        ArgumentNullException.ThrowIfNull(element);
        for (var type = element.GetType(); type is not null; type = type.BaseType)
        {
            if (string.Equals(type.FullName, WebView2TypeFullName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool IsReady(object webView2Control)
    {
        ArgumentNullException.ThrowIfNull(webView2Control);
        try
        {
            return GetCoreWebView2(webView2Control) is not null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<string> CallDevToolsProtocolMethodAsync(
        object webView2Control,
        string methodName,
        string parametersAsJson,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(webView2Control);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        ArgumentNullException.ThrowIfNull(parametersAsJson);

        var effectiveToken = cancellationToken.CanBeCanceled ? cancellationToken : Agent.ShutdownToken;
        effectiveToken.ThrowIfCancellationRequested();

        var dispatcher = (webView2Control as DispatcherObject)?.Dispatcher ?? Application.Current?.Dispatcher;
        Task<string> cdpTask;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            cdpTask = InvokeCoreWebView2Method(webView2Control, methodName, parametersAsJson);
        }
        else
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                throw new InvalidOperationException("The WPF dispatcher is shutting down; cannot invoke WebView2 CDP.");
            }

            // InvokeAsync returns DispatcherOperation<Task<string>>; unwrapping releases the UI thread immediately
            // so CoreWebView2 COM callbacks can pump on the dispatcher while we await off-thread.
            cdpTask = dispatcher
                .InvokeAsync(() => InvokeCoreWebView2Method(webView2Control, methodName, parametersAsJson), DispatcherPriority.Normal)
                .Task.Unwrap();
        }

        return await cdpTask.WaitAsync(DefaultCdpTimeout, effectiveToken).ConfigureAwait(false);
    }

    private static object? GetCoreWebView2(object webView2Control)
    {
        var prop = webView2Control.GetType().GetProperty("CoreWebView2", BindingFlags.Public | BindingFlags.Instance);
        return prop?.GetValue(webView2Control);
    }

    private static Task<string> InvokeCoreWebView2Method(object webView2Control, string methodName, string parametersAsJson)
    {
        var coreWebView2 = GetCoreWebView2(webView2Control);
        if (coreWebView2 is null)
        {
            throw new InvalidOperationException("CoreWebView2 is not initialized.");
        }

        var method = coreWebView2
            .GetType()
            .GetMethod(
                "CallDevToolsProtocolMethodAsync",
                BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                types: [typeof(string), typeof(string)],
                modifiers: null
            );

        if (method is null)
        {
            throw new InvalidOperationException(
                $"CoreWebView2 type '{coreWebView2.GetType().FullName}' does not expose CallDevToolsProtocolMethodAsync(string, string)."
            );
        }

        object? result;
        try
        {
            result = method.Invoke(coreWebView2, [methodName, parametersAsJson]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }

        if (result is not Task<string> task)
        {
            throw new InvalidOperationException("CallDevToolsProtocolMethodAsync did not return Task<string>.");
        }

        return task;
    }
}
