using System.Diagnostics;
using System.Windows;
using Graft.Instrumentation.Tree;
using Graft.Instrumentation.Wpf.WebView2;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Captures the WPF visual tree on the UI dispatcher and merges any WebView2 DOM subtrees
/// off the dispatcher via <see cref="IWebView2CdpBridge"/>.
/// </summary>
internal sealed class WpfUiTreeProvider : IUiTreeProvider
{
    private readonly WpfWindowHost _windows;
    private readonly IWebView2CdpBridge _cdpBridge;
    private readonly WebView2DomRegistry _domRegistry;

    /// <summary>
    /// Initializes a new provider bound to <paramref name="windows"/>.
    /// </summary>
    /// <param name="windows">Window catalog / target host.</param>
    /// <param name="cdpBridge">Optional WebView2 CDP bridge; defaults to <see cref="ReflectionWebView2CdpBridge.Instance"/>.</param>
    /// <param name="domRegistry">Optional synthetic DOM runtime ID registry.</param>
    public WpfUiTreeProvider(WpfWindowHost windows, IWebView2CdpBridge? cdpBridge = null, WebView2DomRegistry? domRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(windows);
        _windows = windows;
        _cdpBridge = cdpBridge ?? ReflectionWebView2CdpBridge.Instance;
        _domRegistry = domRegistry ?? new WebView2DomRegistry();
    }

    /// <summary>
    /// Gets the CDP bridge used by this provider.
    /// </summary>
    internal IWebView2CdpBridge CdpBridge => _cdpBridge;

    /// <summary>
    /// Gets the synthetic DOM registry populated by <see cref="GetTreeAsync"/>.
    /// </summary>
    internal WebView2DomRegistry DomRegistry => _domRegistry;

    /// <inheritdoc />
    public GetTreeResult GetTree(GetTreeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new InvalidOperationException("WPF Application.Current is not available; cannot capture the UI tree.");
        }

        if (dispatcher.CheckAccess())
        {
            return CaptureOnUiThread(options);
        }

        return dispatcher.InvokeWithTimeout(() => CaptureOnUiThread(options));
    }

    /// <inheritdoc />
    public async Task<GetTreeResult> GetTreeAsync(GetTreeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new InvalidOperationException("WPF Application.Current is not available; cannot capture the UI tree.");
        }

        var capture = dispatcher.CheckAccess()
            ? CaptureWithHostsOnUiThread(options)
            : dispatcher.InvokeWithTimeout(() => CaptureWithHostsOnUiThread(options), cancellationToken);

        return await MergeWebView2SubtreesAsync(capture, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Captures a merged WPF + WebView2 tree for a specific <paramref name="window"/> (used by unit tests without <see cref="Application.Current"/>).
    /// </summary>
    /// <param name="window">Target window (must be accessed on its UI thread).</param>
    /// <param name="options">Depth and node limits.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The merged tree result.</returns>
    internal async Task<GetTreeResult> CaptureMergedTreeAsync(Window window, GetTreeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(options);

        var dispatcher = window.Dispatcher;
        var capture = dispatcher.CheckAccess()
            ? CaptureWindowWithHosts(window, options)
            : dispatcher.InvokeWithTimeout(() => CaptureWindowWithHosts(window, options), cancellationToken);

        return await MergeWebView2SubtreesAsync(capture, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Captures the merged WPF + WebView2 tree using resolve walk limits when the target window hosts WebView2.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The merged tree result, or <see langword="null"/> when the target window has no WebView2 host.</returns>
    internal async Task<GetTreeResult?> TryCaptureMergedForResolveAsync(CancellationToken cancellationToken = default)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return null;
        }

        WpfVisualTreeWalker.WpfTreeCapture? capture;
        try
        {
            capture = dispatcher.CheckAccess()
                ? CaptureIfWebView2HostOnUiThread()
                : dispatcher.InvokeWithTimeout(CaptureIfWebView2HostOnUiThread, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (capture is null)
        {
            _domRegistry.Reset();
            return null;
        }

        return await MergeWebView2SubtreesAsync(capture, WpfVisualTreeWalker.ResolveOptions, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<GetTreeResult> MergeWebView2SubtreesAsync(
        WpfVisualTreeWalker.WpfTreeCapture capture,
        GetTreeOptions options,
        CancellationToken cancellationToken
    )
    {
        _domRegistry.Reset();

        if (capture.WebView2Hosts.Count == 0)
        {
            return new GetTreeResult { Root = capture.Root, Truncated = capture.Truncated };
        }

        var nodeCount = capture.NodeCount;
        var truncated = capture.Truncated;

        foreach (var host in capture.WebView2Hosts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!host.IsReady)
            {
                // Graceful degradation: CoreWebView2 is null/uninitialized; leave the host node in the WPF tree.
                continue;
            }

            if (host.HostDepth >= options.MaxDepth || nodeCount >= options.MaxNodes)
            {
                truncated = true;
                continue;
            }

            try
            {
                var snapshotJson = await _cdpBridge
                    .CallDevToolsProtocolMethodAsync(
                        host.HostControl,
                        WebView2DomMapper.CaptureSnapshotMethod,
                        WebView2DomMapper.CaptureSnapshotParameters,
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                WebView2DomMapper.MergeSnapshot(
                    snapshotJson,
                    host.HostControl,
                    host.HostBounds,
                    host.HostDepth,
                    host.HostChildren,
                    options,
                    _domRegistry,
                    ref nodeCount,
                    ref truncated
                );
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Graceful degradation: CDP failure leaves the WebView2 host node in the WPF tree without failing getTree.
                Trace.TraceWarning($"Graft WebView2 CDP getTree failed; leaving host node intact: {ex.Message}");
            }
        }

        _domRegistry.SetLastMergedTree(capture.Root);
        return new GetTreeResult { Root = capture.Root, Truncated = truncated };
    }

    private GetTreeResult CaptureOnUiThread(GetTreeOptions options)
    {
        var window = _windows.GetTargetWindow();
        window.UpdateLayout();
        return WpfVisualTreeWalker.Capture(window, options);
    }

    private WpfVisualTreeWalker.WpfTreeCapture CaptureWithHostsOnUiThread(GetTreeOptions options)
    {
        var window = _windows.GetTargetWindow();
        return CaptureWindowWithHosts(window, options);
    }

    private WpfVisualTreeWalker.WpfTreeCapture CaptureWindowWithHosts(Window window, GetTreeOptions options)
    {
        window.UpdateLayout();
        return WpfVisualTreeWalker.CaptureWithWebView2Hosts(window, options, _cdpBridge);
    }

    private WpfVisualTreeWalker.WpfTreeCapture? CaptureIfWebView2HostOnUiThread()
    {
        var window = _windows.GetTargetWindow();
        if (!WpfVisualTreeWalker.HasWebView2Host(window, _cdpBridge))
        {
            return null;
        }

        window.UpdateLayout();
        return WpfVisualTreeWalker.CaptureWithWebView2Hosts(window, WpfVisualTreeWalker.ResolveOptions, _cdpBridge);
    }
}
