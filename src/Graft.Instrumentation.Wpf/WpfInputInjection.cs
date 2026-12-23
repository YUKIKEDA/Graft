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
        element.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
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

    public static (Point FromPoint, Point ToPoint) PrepareDrag(FrameworkElement from, FrameworkElement to)
    {
        WpfElementResolve.RequireHitTestVisible(from);
        WpfElementResolve.RequireHitTestVisible(to);
        ActivateWindow(from);
        return (ResolveClickScreenPoint(from), ResolveClickScreenPoint(to));
    }

    public static void CompleteDrag(FrameworkElement to) => FlushIdle(to);

    public static void ClickAtElement(FrameworkElement element, double offsetXDip, double offsetYDip)
    {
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

    public static void FocusAndType(FrameworkElement element, string text, bool clearFirst)
    {
        ActivateWindow(element);
        if (!element.Focusable)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Element is not focusable; cannot send keys.");
        }

        element.Focus();
        Keyboard.Focus(element);
        element.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        EnsureKeyboardFocus(element, "send keys");

        if (clearFirst)
        {
            InputInjector.SelectAllAndDelete();
            element.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        InputInjector.TypeText(text);
        element.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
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
        element.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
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

    private static void FlushIdle(FrameworkElement element) => WpfDispatch.Idle(element);

    private static Point ResolveClickScreenPoint(FrameworkElement element, double offsetXDip = 0, double offsetYDip = 0)
    {
        var basePoint = ResolveBaseClickScreenPoint(element);
        if (offsetXDip == 0 && offsetYDip == 0)
        {
            return basePoint;
        }

        var dpi = VisualTreeHelper.GetDpi(element);
        return new Point(basePoint.X + (offsetXDip * dpi.DpiScaleX), basePoint.Y + (offsetYDip * dpi.DpiScaleY));
    }

    private static Point ResolveBaseClickScreenPoint(FrameworkElement element)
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
                if (!double.IsNaN(clickable.X) && !double.IsNaN(clickable.Y))
                {
                    return clickable;
                }
            }
            catch (ElementNotAvailableException)
            {
                // Fall through to bounds center.
            }
            catch (InvalidOperationException)
            {
                // Fall through to bounds center.
            }
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Element has empty bounds; cannot compute SendInput click point.");
        }

        var local = new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        return element.PointToScreen(local);
    }
}
