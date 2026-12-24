using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Input;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// WPF helpers that map elements to screen coordinates and drive <see cref="InputInjector"/>.
/// </summary>
internal static class WpfInputInjection
{
    public static void ActivateWindow(FrameworkElement element)
    {
        var window = Window.GetWindow(element) ?? Application.Current?.MainWindow;
        if (window is null)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        if (!window.IsActive)
        {
            window.Activate();
        }

        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (!InputInjector.SetForegroundWindow(handle))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Failed to bring window (HWND 0x{handle:X}) to the foreground; SendInput was aborted."
            );
        }
    }

    public static void LeftClickElement(FrameworkElement element)
    {
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        var point = ResolveClickScreenPoint(element);
        InputInjector.LeftClick((int)Math.Round(point.X), (int)Math.Round(point.Y));
        FlushIdle(element);
    }

    public static void RightClickElement(FrameworkElement element)
    {
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        var point = ResolveClickScreenPoint(element);
        InputInjector.RightClick((int)Math.Round(point.X), (int)Math.Round(point.Y));
        FlushIdle(element);
    }

    public static void DoubleClickElement(FrameworkElement element)
    {
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        var point = ResolveClickScreenPoint(element);
        InputInjector.DoubleClick((int)Math.Round(point.X), (int)Math.Round(point.Y));
        FlushIdle(element);
    }

    public static void HoverElement(FrameworkElement element)
    {
        var point = PrepareHover(element);
        WpfDispatch.RunOffUiThread(
            element.Dispatcher,
            () =>
            {
                InputInjector.MoveTo((int)Math.Round(point.X), (int)Math.Round(point.Y));
                Thread.Sleep(100);
            }
        );

        CompleteHover(element);
    }

    public static Point PrepareHover(FrameworkElement element)
    {
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        return ResolveClickScreenPoint(element);
    }

    public static void CompleteHover(FrameworkElement element)
    {
        // Ensure ToolTip opens for ExpectToolTip (SendInput alone is flaky with ToolTipService delay).
        OpenToolTipIfPresent(element);
        FlushIdle(element);
    }

    public static void DragElement(FrameworkElement from, FrameworkElement to)
    {
        var (fromPoint, toPoint) = PrepareDrag(from, to);
        WpfDispatch.RunOffUiThread(
            to.Dispatcher,
            () =>
                InputInjector.Drag((int)Math.Round(fromPoint.X), (int)Math.Round(fromPoint.Y), (int)Math.Round(toPoint.X), (int)Math.Round(toPoint.Y))
        );
        CompleteDrag(to);
    }

    public static (Point FromPoint, Point ToPoint) PrepareDrag(
        FrameworkElement from,
        FrameworkElement? to,
        DragPointSpec? fromPoint = null,
        DragPointSpec? toPoint = null
    )
    {
        WpfElementResolve.RequireHitTestVisible(from);
        if (to is not null && !ReferenceEquals(from, to))
        {
            WpfElementResolve.RequireHitTestVisible(to);
        }

        ActivateWindow(from);
        return ResolveDragScreenPointsWithOptions(from, to, fromPoint, toPoint);
    }

    public static void CompleteDrag(FrameworkElement to) => FlushIdle(to);

    public static void ClickAtElement(FrameworkElement element, double offsetXDip, double offsetYDip)
    {
        InputInjector.ValidateFinite(offsetXDip, "offsetX");
        InputInjector.ValidateFinite(offsetYDip, "offsetY");
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        var point = ResolveClickScreenPoint(element, offsetXDip, offsetYDip);
        InputInjector.LeftClick((int)Math.Round(point.X), (int)Math.Round(point.Y));
        FlushIdle(element);
    }

    public static void WheelElement(FrameworkElement element, int delta)
    {
        WpfElementResolve.RequireHitTestVisible(element);
        ActivateWindow(element);
        var point = ResolveClickScreenPoint(element);
        InputInjector.Wheel((int)Math.Round(point.X), (int)Math.Round(point.Y), delta);
        FlushIdle(element);
    }

    public static (int X, int Y) PrepareScreenPoint(
        FrameworkElement element,
        double offsetXDip = 0,
        double offsetYDip = 0,
        bool activateWindow = true
    )
    {
        WpfElementResolve.RequireHitTestVisible(element);
        if (activateWindow)
        {
            ActivateWindow(element);
        }

        var point = ResolveClickScreenPoint(element, offsetXDip, offsetYDip);
        return ((int)Math.Round(point.X), (int)Math.Round(point.Y));
    }

    public static void FocusAndType(FrameworkElement element, string text, bool clearFirst)
    {
        ActivateWindow(element);
        if (!element.Focusable)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Element is not focusable; cannot send keys.");
        }

        element.Focus();
        Keyboard.Focus(element);
        FlushIdle(element);
        EnsureKeyboardFocus(element, "send keys");

        if (clearFirst)
        {
            InputInjector.SelectAllAndDelete();
            FlushIdle(element);
        }

        InputInjector.TypeText(text);
        FlushIdle(element);
    }

    /// <summary>
    /// Types <paramref name="text"/> into an element that is already focused.
    /// </summary>
    /// <param name="element">Focused element.</param>
    /// <param name="text">One or more characters.</param>
    public static void TypeIntoFocused(FrameworkElement element, string text)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(text);
        EnsureKeyboardFocus(element, "type text");
        InputInjector.TypeText(text);
        FlushIdle(element);
    }

    public static void FocusAndPress(FrameworkElement element, string keys)
    {
        ActivateWindow(element);
        if (!element.Focusable)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Element is not focusable; cannot press keys.");
        }

        element.Focus();
        Keyboard.Focus(element);
        FlushIdle(element);
        EnsureKeyboardFocus(element, "press keys");

        KeyChord chord;
        try
        {
            chord = KeyChordParser.Parse(keys);
        }
        catch (ArgumentException ex)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, ex.Message);
        }

        InputInjector.PressChord(chord);
        FlushIdle(element);
    }

    internal static void TryActivateWindow(Window? window) => TryActivateWindowCore(window, InputInjector.SetForegroundWindow);

    internal static void TryActivateWindowCore(Window? window, Func<IntPtr, bool> setForegroundWindow)
    {
        ArgumentNullException.ThrowIfNull(setForegroundWindow);

        var dispatcher = window?.Dispatcher;
        if (window is null || dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            if (!window.IsActive)
            {
                _ = window.Activate();
            }

            var handle = new WindowInteropHelper(window).EnsureHandle();
            if (handle != IntPtr.Zero)
            {
                _ = setForegroundWindow(handle);
            }
        }
        catch (InvalidOperationException)
        {
            // Best-effort: closing or unshown windows may reject activation or handle creation.
        }

        WpfDispatch.Idle(window);
    }

    internal static void EnsureKeyboardFocus(FrameworkElement element, string operation)
    {
        if (element.IsKeyboardFocused || element.IsKeyboardFocusWithin)
        {
            return;
        }

        throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element did not acquire keyboard focus; cannot {operation}.");
    }

    /// <summary>
    /// Opens an existing <see cref="ToolTip"/> instance without replacing <see cref="FrameworkElement.ToolTip"/>.
    /// </summary>
    /// <remarks>
    /// String and arbitrary <see cref="FrameworkElement"/> ToolTip values are left untouched so
    /// app templates, bindings, and resource references are never overwritten.
    /// </remarks>
    internal static void OpenToolTipIfPresent(FrameworkElement element)
    {
        if (element.ToolTip is ToolTip toolTip)
        {
            toolTip.IsOpen = true;
        }
    }

    internal static void FlushIdle(FrameworkElement element) => WpfDispatch.Idle(element);

    internal static (Point FromPoint, Point ToPoint) ResolveDragScreenPoints(FrameworkElement from, FrameworkElement to) =>
        ResolveDragScreenPointsWithOptions(from, to, fromPoint: null, toPoint: null);

    internal static (Point FromPoint, Point ToPoint) ResolveDragScreenPointsWithOptions(
        FrameworkElement from,
        FrameworkElement? to,
        DragPointSpec? fromPoint,
        DragPointSpec? toPoint
    )
    {
        InputInjector.ValidateDragPoint(fromPoint, "from");
        InputInjector.ValidateDragPoint(toPoint, "to");

        if (to is null || ReferenceEquals(from, to))
        {
            return ResolveSameElementDragScreenPoints(from, fromPoint, toPoint);
        }

        _ = ResolveDragPointScreenPoint(from, fromPoint, allowScroll: true);
        var resolvedTo = ResolveDragPointScreenPoint(to, toPoint, allowScroll: true);
        var resolvedFrom = ResolveDragPointScreenPoint(from, fromPoint, allowScroll: false);
        return (resolvedFrom, resolvedTo);
    }

    internal static (Point FromPoint, Point ToPoint) ResolveSameElementDragScreenPoints(
        FrameworkElement element,
        DragPointSpec? fromPoint,
        DragPointSpec? toPoint
    )
    {
        InputInjector.ValidateDragPoint(fromPoint, "from");
        InputInjector.ValidateDragPoint(toPoint, "to");
        RequireBoundsIfLocalOrigin(element, fromPoint);
        RequireBoundsIfLocalOrigin(element, toPoint);

        var rootVisual = PresentationSource.FromVisual(element)?.RootVisual;
        var visibleRect = rootVisual is null ? Rect.Empty : EnsureVisibleViewportRect(element, rootVisual, allowScroll: true);
        var start = ResolveDragPointAgainstVisibleRect(element, fromPoint, rootVisual, visibleRect);
        var end = ResolveDragPointAgainstVisibleRect(element, toPoint, rootVisual, visibleRect);
        return (start, end);
    }

    internal static Point ResolveClickScreenPoint(FrameworkElement element, double offsetXDip = 0, double offsetYDip = 0, bool allowScroll = true)
    {
        var rootVisual = PresentationSource.FromVisual(element)?.RootVisual;
        var visibleRect = rootVisual is null ? Rect.Empty : EnsureVisibleViewportRect(element, rootVisual, allowScroll);
        return ResolveCenterScreenPointAgainstVisibleRect(element, offsetXDip, offsetYDip, rootVisual, visibleRect);
    }

    internal static Rect GetElementBoundsInRoot(FrameworkElement element, Visual rootVisual)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return Rect.Empty;
        }

        return element.TransformToAncestor(rootVisual).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
    }

    internal static Rect ComputeVisibleViewportRect(FrameworkElement element, Visual rootVisual, Rect elementBounds)
    {
        if (elementBounds.IsEmpty)
        {
            return Rect.Empty;
        }

        var visible = elementBounds;
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is Visual visual && VisualTreeHelper.GetClip(visual) is Geometry clipGeometry)
            {
                var clipBounds = ReferenceEquals(visual, rootVisual)
                    ? clipGeometry.Bounds
                    : visual.TransformToAncestor(rootVisual).TransformBounds(clipGeometry.Bounds);
                visible.Intersect(clipBounds);
            }

            if (
                current is FrameworkElement fe
                && !ReferenceEquals(current, element)
                && !ReferenceEquals(current, rootVisual)
                && (fe is ScrollContentPresenter || fe.ClipToBounds)
            )
            {
                // Use ScrollContentPresenter RenderSize (DIPs), not ScrollViewer.ViewportWidth/Height (which can be item units).
                if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
                {
                    return Rect.Empty;
                }

                var ancestorBounds = fe.TransformToAncestor(rootVisual).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                visible.Intersect(ancestorBounds);
            }

            if (ReferenceEquals(current, rootVisual))
            {
                if (TryGetRootViewportBounds(current) is { } rootBounds)
                {
                    if (rootBounds.IsEmpty || rootBounds.Width <= 0 || rootBounds.Height <= 0)
                    {
                        return Rect.Empty;
                    }

                    visible.Intersect(rootBounds);
                }

                if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0)
                {
                    return Rect.Empty;
                }

                break;
            }

            if (visible.IsEmpty || visible.Width <= 0 || visible.Height <= 0)
            {
                return Rect.Empty;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return visible;
    }

    private static Point ResolveDragPointScreenPoint(FrameworkElement element, DragPointSpec? pointSpec, bool allowScroll)
    {
        RequireBoundsIfLocalOrigin(element, pointSpec);
        var rootVisual = PresentationSource.FromVisual(element)?.RootVisual;
        var visibleRect = rootVisual is null ? Rect.Empty : EnsureVisibleViewportRect(element, rootVisual, allowScroll);
        return ResolveDragPointAgainstVisibleRect(element, pointSpec, rootVisual, visibleRect);
    }

    private static void RequireBoundsIfLocalOrigin(FrameworkElement element, DragPointSpec? pointSpec)
    {
        if (pointSpec is { Origin: DragPointOrigins.TopLeft or DragPointOrigins.Ratio } && (element.ActualWidth <= 0 || element.ActualHeight <= 0))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Element has empty bounds; cannot compute '{pointSpec.Origin}' drag point."
            );
        }
    }

    private static Point ResolveDragPointAgainstVisibleRect(FrameworkElement element, DragPointSpec? pointSpec, Visual? rootVisual, Rect visibleRect)
    {
        if (pointSpec is null || string.Equals(pointSpec.Origin, DragPointOrigins.Center, StringComparison.Ordinal))
        {
            var offsetX = pointSpec?.X ?? 0.0;
            var offsetY = pointSpec?.Y ?? 0.0;
            return ResolveCenterScreenPointAgainstVisibleRect(element, offsetX, offsetY, rootVisual, visibleRect);
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Element has empty bounds; cannot compute '{pointSpec.Origin}' drag point."
            );
        }

        Point targetPoint;
        if (string.Equals(pointSpec.Origin, DragPointOrigins.TopLeft, StringComparison.Ordinal))
        {
            targetPoint = element.PointToScreen(new Point(pointSpec.X, pointSpec.Y));
        }
        else if (string.Equals(pointSpec.Origin, DragPointOrigins.Ratio, StringComparison.Ordinal))
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            var localX = Math.Min(pointSpec.X * element.ActualWidth, Math.Max(0.0, element.ActualWidth - (1.0 / scaleX)));
            var localY = Math.Min(pointSpec.Y * element.ActualHeight, Math.Max(0.0, element.ActualHeight - (1.0 / scaleY)));
            targetPoint = element.PointToScreen(new Point(localX, localY));
        }
        else
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Unsupported drag origin '{pointSpec.Origin}'. Expected '{DragPointOrigins.Center}', '{DragPointOrigins.TopLeft}', or '{DragPointOrigins.Ratio}'."
            );
        }

        if (rootVisual is not null && !IsPointWithinVisibleRect(rootVisual, visibleRect, targetPoint))
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                "Target input point is outside the element's visible clipped viewport."
            );
        }

        return targetPoint;
    }

    private static Point ResolveCenterScreenPointAgainstVisibleRect(
        FrameworkElement element,
        double offsetXDip,
        double offsetYDip,
        Visual? rootVisual,
        Rect visibleRect
    )
    {
        var basePoint = ResolveBaseClickScreenPoint(element, rootVisual, visibleRect);

        Point targetPoint;
        if (offsetXDip == 0 && offsetYDip == 0)
        {
            targetPoint = basePoint;
        }
        else
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            targetPoint = new Point(basePoint.X + (offsetXDip * dpi.DpiScaleX), basePoint.Y + (offsetYDip * dpi.DpiScaleY));
        }

        if (rootVisual is not null && !IsPointWithinVisibleRect(rootVisual, visibleRect, targetPoint))
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                "Target input point is outside the element's visible clipped viewport."
            );
        }

        return targetPoint;
    }

    private static Rect? TryGetRootViewportBounds(DependencyObject rootVisual)
    {
        // Use the HWND client rect for HwndSource-backed roots so Window non-client chrome is excluded.
        if (
            rootVisual is Visual visual
            && PresentationSource.FromVisual(visual) is HwndSource hwndSource
            && hwndSource.Handle != IntPtr.Zero
            && hwndSource.CompositionTarget is { } compositionTarget
            && NativeMethods.GetClientRect(hwndSource.Handle, out var clientRect)
        )
        {
            var widthPx = clientRect.Right - clientRect.Left;
            var heightPx = clientRect.Bottom - clientRect.Top;
            if (widthPx <= 0 || heightPx <= 0)
            {
                return Rect.Empty;
            }

            var clientDip = Rect.Transform(new Rect(0, 0, widthPx, heightPx), compositionTarget.TransformFromDevice);
            if (double.IsFinite(clientDip.Width) && double.IsFinite(clientDip.Height) && clientDip.Width > 0 && clientDip.Height > 0)
            {
                return new Rect(0, 0, clientDip.Width, clientDip.Height);
            }
        }

        if (rootVisual is FrameworkElement rootFe)
        {
            return rootFe.ActualWidth <= 0 || rootFe.ActualHeight <= 0 ? Rect.Empty : new Rect(0, 0, rootFe.ActualWidth, rootFe.ActualHeight);
        }

        if (rootVisual is UIElement rootUi)
        {
            return rootUi.RenderSize.Width <= 0 || rootUi.RenderSize.Height <= 0
                ? Rect.Empty
                : new Rect(0, 0, rootUi.RenderSize.Width, rootUi.RenderSize.Height);
        }

        return null;
    }

    private static Rect EnsureVisibleViewportRect(FrameworkElement element, Visual rootVisual, bool allowScroll)
    {
        var elementBounds = GetElementBoundsInRoot(element, rootVisual);
        var visibleRect = ComputeVisibleViewportRect(element, rootVisual, elementBounds);
        if (allowScroll && (visibleRect.IsEmpty || !ApproximatelyContains(visibleRect, elementBounds)))
        {
            element.BringIntoView();
            if (rootVisual is UIElement rootUi)
            {
                rootUi.UpdateLayout();
            }
            else
            {
                element.UpdateLayout();
            }

            FlushIdle(element);
            elementBounds = GetElementBoundsInRoot(element, rootVisual);
            visibleRect = ComputeVisibleViewportRect(element, rootVisual, elementBounds);
        }

        if (visibleRect.IsEmpty || visibleRect.Width <= 0 || visibleRect.Height <= 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                "Element is clipped outside its visible viewport; cannot compute SendInput click point."
            );
        }

        return visibleRect;
    }

    private static bool ApproximatelyContains(Rect container, Rect inner)
    {
        const double epsilon = 0.5;
        return inner.Left >= container.Left - epsilon
            && inner.Top >= container.Top - epsilon
            && inner.Right <= container.Right + epsilon
            && inner.Bottom <= container.Bottom + epsilon;
    }

    private static bool IsPointWithinVisibleRect(Visual rootVisual, Rect visibleRect, Point screenPoint)
    {
        const double epsilon = 0.5;
        var pointInRoot = rootVisual.PointFromScreen(screenPoint);
        var expanded = visibleRect;
        expanded.Inflate(epsilon, epsilon);
        return expanded.Contains(pointInRoot);
    }

    private static Point ResolveBaseClickScreenPoint(FrameworkElement element, Visual? rootVisual, Rect visibleRect)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element);
        if (peer is null && element is UIElement uiElement)
        {
            peer = UIElementAutomationPeer.CreatePeerForElement(uiElement);
        }

        if (peer is not null)
        {
            try
            {
                var clickable = peer.GetClickablePoint();
                if (
                    double.IsFinite(clickable.X)
                    && double.IsFinite(clickable.Y)
                    && (rootVisual is null || IsPointWithinVisibleRect(rootVisual, visibleRect, clickable))
                )
                {
                    return clickable;
                }
            }
            catch (ElementNotAvailableException)
            {
                // Fall through to visible bounds center.
            }
            catch (InvalidOperationException)
            {
                // Fall through to visible bounds center.
            }
        }

        if (rootVisual is not null && !visibleRect.IsEmpty && visibleRect.Width > 0 && visibleRect.Height > 0)
        {
            var visibleCenter = new Point(visibleRect.Left + (visibleRect.Width / 2), visibleRect.Top + (visibleRect.Height / 2));
            return rootVisual.PointToScreen(visibleCenter);
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Element has empty bounds; cannot compute SendInput click point.");
        }

        var local = new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        return element.PointToScreen(local);
    }
}
