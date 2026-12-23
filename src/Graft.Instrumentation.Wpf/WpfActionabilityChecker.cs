using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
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
        if (options.StableFrames < 2)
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

        var tracker = new ActionabilityStabilityTracker(options.StableFrames, options.Tolerance);
        var deadline = Stopwatch.GetTimestamp() + (long)(options.TimeoutMs / 1000.0 * Stopwatch.Frequency);
        string lastAutomationId = selector.AutomationId ?? string.Empty;
        string? lastOccluder = null;

        while (true)
        {
            var (automationId, bounds, occluder) = SampleOnUiThread(dispatcher, selector, options.CheckOcclusion);
            lastAutomationId = automationId;
            lastOccluder = occluder;

            var stable = tracker.RecordSample(bounds);
            if (stable && (!options.CheckOcclusion || occluder is null))
            {
                return;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
            {
                if (options.CheckOcclusion && lastOccluder is not null)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"Element '{lastAutomationId}' is not actionable (occluded by {lastOccluder})."
                    );
                }

                throw new ElementActionException(GraftErrorCodes.ElementNotActionable, tracker.FormatTimeoutMessage(lastAutomationId));
            }

            if (options.FrameIntervalMs > 0)
            {
                Thread.Sleep(options.FrameIntervalMs);
            }
        }
    }

    /// <summary>
    /// Verifies that <paramref name="element"/> is not occluded at its center point by an unrelated visual.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>Occluder identity string when occluded; otherwise <see langword="null"/>.</returns>
    internal static string? DetectOccluder(FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return null;
        }

        var root = Window.GetWindow(element) as Visual ?? PresentationSource.FromVisual(element)?.RootVisual;
        if (root is null)
        {
            return null;
        }

        var localCenter = new Point(element.ActualWidth / 2.0, element.ActualHeight / 2.0);
        Point pointInRoot;
        try
        {
            pointInRoot = element.TransformToVisual(root).Transform(localCenter);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var hitResult = VisualTreeHelper.HitTest(root, pointInRoot);
        var hitVisual = hitResult?.VisualHit;
        if (hitVisual is null || IsSameOrDescendant(hitVisual, element))
        {
            return null;
        }

        return DescribeOccluder(hitVisual);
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

            current = VisualTreeHelper.GetParent(current);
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

            current = VisualTreeHelper.GetParent(current);
        }

        return hit.GetType().Name;
    }

    private (string AutomationId, BoundsSnapshot Bounds, string? Occluder) SampleOnUiThread(
        Dispatcher dispatcher,
        ElementSelector selector,
        bool checkOcclusion
    )
    {
        (string AutomationId, BoundsSnapshot Bounds, string? Occluder) Sample()
        {
            var (element, automationId) = WpfElementResolve.ResolveActionable(_resolver, selector);
            var origin = element.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(element);
            var bounds = new BoundsSnapshot(origin.X, origin.Y, element.ActualWidth * dpi.DpiScaleX, element.ActualHeight * dpi.DpiScaleY);
            var occluder = checkOcclusion ? DetectOccluder(element) : null;
            return (automationId, bounds, occluder);
        }

        if (dispatcher.CheckAccess())
        {
            return Sample();
        }

        return dispatcher.InvokeWithTimeout(Sample);
    }
}
