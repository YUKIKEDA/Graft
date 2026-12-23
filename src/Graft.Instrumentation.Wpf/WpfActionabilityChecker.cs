using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Checks WPF element bounding-box stability across frames and visual hit-test occlusion.
/// </summary>
internal sealed class WpfActionabilityChecker : IActionabilityChecker
{
    private const string ShutdownCanceledMessage = "The waitForStable operation was canceled because the agent is shutting down.";

    private static readonly TimeSpan ZeroIntervalIdleCap = TimeSpan.FromMilliseconds(16);

    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfActionabilityChecker"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfActionabilityChecker(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void WaitForStable(ElementSelector selector, ActionabilityCheckOptions options)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(options);
        if (options.CheckStability && options.StableFrames < 2)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "stableFrames must be an integer >= 2.");
        }

        if (options.FrameIntervalMs < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "frameIntervalMs must be zero or positive.");
        }

        if (options.TimeoutMs <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "timeoutMs must be a positive integer.");
        }

        if (!double.IsFinite(options.Tolerance) || options.Tolerance < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "tolerance must be a finite non-negative number.");
        }

        var dispatcher =
            Application.Current?.Dispatcher
            ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot waitForStable.");

        var tracker = options.CheckStability ? new ActionabilityStabilityTracker(options.StableFrames, options.Tolerance) : null;
        var started = Stopwatch.GetTimestamp();
        var timeout = TimeSpan.FromMilliseconds(options.TimeoutMs);
        var interval = TimeSpan.FromMilliseconds(options.FrameIntervalMs);
        var lastAutomationId = selector.AutomationId ?? string.Empty;
        string? lastOccluder = null;

        while (true)
        {
            ThrowIfShutdown();

            var (automationId, bounds, occluder) = SampleOnUiThread(dispatcher, selector, options.CheckStability, options.CheckOcclusion);
            lastAutomationId = automationId;
            lastOccluder = occluder;

            var stable = tracker is null || tracker.RecordSample(bounds);
            if (stable && (!options.CheckOcclusion || occluder is null))
            {
                return;
            }

            var remaining = timeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                if (options.CheckOcclusion && lastOccluder is not null)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"Element '{lastAutomationId}' is not actionable (occluded by {lastOccluder})."
                    );
                }

                throw new ElementActionException(GraftErrorCodes.ElementNotActionable, tracker!.FormatTimeoutMessage(lastAutomationId));
            }

            WaitBeforeNextSample(dispatcher, interval < remaining ? interval : remaining, remaining);
        }
    }

    /// <summary>
    /// Verifies that <paramref name="element"/> is not occluded at its visible center point by an unrelated visual or open popup.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>Occluder identity string when occluded or non-hit-testable; otherwise <see langword="null"/>.</returns>
    internal static string? DetectOccluder(FrameworkElement element) =>
        DetectOccluder(element, AutomationProperties.GetAutomationId(element) ?? string.Empty);

    /// <summary>
    /// Verifies that <paramref name="element"/> is not occluded at its visible center point by an unrelated visual or open popup.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="automationId">Automation id included in not-actionable error messages.</param>
    /// <returns>Occluder identity string when occluded or non-hit-testable; otherwise <see langword="null"/>.</returns>
    internal static string? DetectOccluder(FrameworkElement element, string automationId)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{automationId}' is not actionable (empty bounds).");
        }

        var targetSource = PresentationSource.FromVisual(element);
        if (targetSource?.RootVisual is not Visual root || targetSource.CompositionTarget is null)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{automationId}' is not actionable (detached from visual tree)."
            );
        }

        Rect elementBounds;
        Rect visibleRect;
        try
        {
            elementBounds = WpfInputInjection.GetElementBoundsInRoot(element, root);
            visibleRect = WpfInputInjection.ComputeVisibleViewportRect(element, root, elementBounds);
        }
        catch (InvalidOperationException ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{automationId}' is not actionable (detached from visual tree): {ex.Message}"
            );
        }

        if (visibleRect.IsEmpty || visibleRect.Width <= 0 || visibleRect.Height <= 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{automationId}' is not actionable (clipped outside its visible viewport)."
            );
        }

        var visibleCenter = new Point(visibleRect.Left + (visibleRect.Width / 2.0), visibleRect.Top + (visibleRect.Height / 2.0));
        if (root is Window targetWindow)
        {
            Point screenPoint;
            try
            {
                screenPoint = root.PointToScreen(visibleCenter);
            }
            catch (InvalidOperationException ex)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{automationId}' is not actionable (detached from visual tree): {ex.Message}"
                );
            }

            var popupOccluder = DetectPopupOccluder(element, targetSource, targetWindow, screenPoint);
            if (popupOccluder is not null)
            {
                return popupOccluder;
            }
        }

        var hitResult = VisualTreeHelper.HitTest(root, visibleCenter);
        var hitVisual = hitResult?.VisualHit;
        if (hitVisual is null)
        {
            return "no hit-testable visual";
        }

        if (IsSameOrDescendant(hitVisual, element))
        {
            return null;
        }

        return DescribeOccluder(hitVisual);
    }

    internal static BoundsSnapshot SampleBounds(FrameworkElement element, string automationId)
    {
        var source = PresentationSource.FromVisual(element);
        if (source?.RootVisual is null || source.CompositionTarget is null)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{automationId}' is not actionable (detached from visual tree)."
            );
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{automationId}' is not actionable (empty bounds).");
        }

        try
        {
            var fromDevice = source.CompositionTarget.TransformFromDevice;
            var p0 = fromDevice.Transform(element.PointToScreen(new Point(0, 0)));
            var p1 = fromDevice.Transform(element.PointToScreen(new Point(element.ActualWidth, 0)));
            var p2 = fromDevice.Transform(element.PointToScreen(new Point(0, element.ActualHeight)));
            var p3 = fromDevice.Transform(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
            var minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
            var minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
            var maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
            var maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
            return new BoundsSnapshot(minX, minY, maxX - minX, maxY - minY);
        }
        catch (InvalidOperationException ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{automationId}' is not actionable (detached from visual tree): {ex.Message}"
            );
        }
    }

    internal static bool IsSameOrDescendant(DependencyObject candidate, DependencyObject ancestor)
    {
        DependencyObject? current = candidate;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null;
        }

        return false;
    }

    internal static string DescribeOccluder(DependencyObject hit)
    {
        DependencyObject? current = hit;
        while (current is not null)
        {
            var id = AutomationProperties.GetAutomationId(current);
            if (!string.IsNullOrWhiteSpace(id))
            {
                return $"{current.GetType().Name}({id})";
            }

            if (WpfScreenshotProvider.IsPopupRoot(current) && current is FrameworkElement popupRoot)
            {
                var popup = popupRoot.Parent as Popup ?? LogicalTreeHelper.GetParent(popupRoot) as Popup;
                if (popup is not null)
                {
                    var popupId = AutomationProperties.GetAutomationId(popup);
                    if (!string.IsNullOrWhiteSpace(popupId))
                    {
                        return $"{nameof(Popup)}({popupId})";
                    }
                }
            }

            current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null;
        }

        return hit.GetType().Name;
    }

    private static string? DetectPopupOccluder(FrameworkElement element, PresentationSource targetSource, Window targetWindow, Point screenPoint)
    {
        foreach (PresentationSource candidateSource in PresentationSource.CurrentSources)
        {
            if (
                ReferenceEquals(candidateSource, targetSource)
                || candidateSource.IsDisposed
                || candidateSource.CompositionTarget is null
                || candidateSource.RootVisual is not Visual overlayRoot
                || !WpfScreenshotProvider.IsPopupRoot(overlayRoot)
                || !ReferenceEquals(overlayRoot.Dispatcher, element.Dispatcher)
            )
            {
                continue;
            }

            if (overlayRoot is UIElement { IsVisible: false })
            {
                continue;
            }

            var popup = overlayRoot is FrameworkElement fe ? fe.Parent as Popup ?? LogicalTreeHelper.GetParent(fe) as Popup : null;
            if (popup is { IsOpen: false })
            {
                continue;
            }

            var ownerWindow = FindPopupOwnerWindow(popup);
            if (ownerWindow is not null && !ReferenceEquals(ownerWindow, targetWindow))
            {
                continue;
            }

            Point pointInOverlay;
            try
            {
                pointInOverlay = overlayRoot.PointFromScreen(screenPoint);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            var hitResult = VisualTreeHelper.HitTest(overlayRoot, pointInOverlay);
            var hitVisual = hitResult?.VisualHit;
            if (hitVisual is not null && !IsSameOrDescendant(hitVisual, element))
            {
                return DescribeOccluder(hitVisual);
            }
        }

        return null;
    }

    private static Window? FindPopupOwnerWindow(Popup? popup)
    {
        if (popup?.PlacementTarget is DependencyObject placementTarget && FindOwningWindow(placementTarget) is { } ownerFromTarget)
        {
            return ownerFromTarget;
        }

        if (popup is not null && FindOwningWindow(popup) is { } ownerFromPopup)
        {
            return ownerFromPopup;
        }

        return null;
    }

    private static Window? FindOwningWindow(DependencyObject obj)
    {
        DependencyObject? current = obj;
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        while (current is not null && visited.Add(current))
        {
            if (current is Window window)
            {
                return window;
            }

            var visualParent = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null;
            current = visualParent ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static void ThrowIfShutdown()
    {
        if (Agent.ShutdownToken.IsCancellationRequested)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, ShutdownCanceledMessage);
        }
    }

    private static void WaitBeforeNextSample(Dispatcher dispatcher, TimeSpan delay, TimeSpan remaining)
    {
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "The WPF dispatcher is shutting down; cannot waitForStable.");
        }

        if (dispatcher.CheckAccess())
        {
            if (delay > TimeSpan.Zero)
            {
                WpfDispatch.Delay(dispatcher, delay, Agent.ShutdownToken);
            }
            else
            {
                // Yield to layout, storyboards, and queued work without stalling on continuous animations.
                var maxIdle = remaining < ZeroIntervalIdleCap ? remaining : ZeroIntervalIdleCap;
                WpfDispatch.Idle(dispatcher, maxIdle);
            }

            ThrowIfShutdown();
            return;
        }

        if (delay > TimeSpan.Zero)
        {
            if (Agent.ShutdownToken.CanBeCanceled)
            {
                if (Agent.ShutdownToken.WaitHandle.WaitOne(delay))
                {
                    throw new ElementActionException(GraftErrorCodes.ActionFailed, ShutdownCanceledMessage);
                }

                return;
            }

            Thread.Sleep(delay);
            return;
        }

        Thread.Yield();
        ThrowIfShutdown();
    }

    private (string AutomationId, BoundsSnapshot Bounds, string? Occluder) SampleOnUiThread(
        Dispatcher dispatcher,
        ElementSelector selector,
        bool checkStability,
        bool checkOcclusion
    )
    {
        (string AutomationId, BoundsSnapshot Bounds, string? Occluder) Sample()
        {
            var resolved = WpfElementResolve.Lookup(_resolver, selector);
            FrameworkElement element;
            string automationId;

            if (resolved.Target is Hyperlink hyperlink)
            {
                automationId = resolved.AutomationId;
                if (!hyperlink.IsEnabled)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"Element '{automationId}' is not actionable (enabled=false)."
                    );
                }

                element =
                    WpfElementResolve.FindEnclosingFrameworkElement(hyperlink)
                    ?? throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"Element '{automationId}' is not actionable (detached hyperlink)."
                    );
                WpfElementResolve.RequireActionable(element, automationId);
            }
            else
            {
                (element, automationId) = WpfElementResolve.CastActionable(resolved);
            }

            if (checkOcclusion)
            {
                WpfElementResolve.RequireHitTestVisible(element);
            }

            var bounds = checkStability ? SampleBounds(element, automationId) : default;
            var occluder = checkOcclusion ? DetectOccluder(element, automationId) : null;
            return (automationId, bounds, occluder);
        }

        if (dispatcher.CheckAccess())
        {
            return Sample();
        }

        return dispatcher.InvokeWithTimeout(Sample);
    }
}
