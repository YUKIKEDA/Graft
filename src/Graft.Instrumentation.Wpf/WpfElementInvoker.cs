using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Input;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Invokes WPF elements on the UI dispatcher (Button / IInvokeProvider first).
/// </summary>
internal sealed class WpfElementInvoker : IElementInvoker
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementInvoker"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementInvoker(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void Invoke(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot invoke.");
        }

        if (dispatcher.CheckAccess())
        {
            InvokeOnUiThread(selector);
            return;
        }

        dispatcher.InvokeWithTimeout(() => InvokeOnUiThread(selector));
    }

    /// <inheritdoc />
    public void BeginInvoke(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot invoke.");
        }

        // Resolve and validate actionability synchronously so selector/state errors return to the caller.
        var target = dispatcher.CheckAccess() ? ResolveInvokeTarget(selector) : dispatcher.InvokeWithTimeout(() => ResolveInvokeTarget(selector));

        // Do not wait: ShowDialog inside the callback would hang a sync Invoke forever.
        _ = dispatcher.BeginInvoke(
            () =>
            {
                try
                {
                    ValidateInvokeTarget(target);
                    InvokeValidatedTarget(target);
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"Graft WPF BeginInvoke failed for '{target.AutomationId}': {ex}");
                }
            },
            DispatcherPriority.Normal
        );
    }

    /// <inheritdoc />
    public void RightClick(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot rightClick.");
        }

        if (dispatcher.CheckAccess())
        {
            RightClickOnUiThread(selector);
            return;
        }

        dispatcher.InvokeWithTimeout(() => RightClickOnUiThread(selector));
    }

    /// <inheritdoc />
    public void DoubleClick(ElementSelector selector) =>
        RunOnUiThread(selector, s => WpfInputInjection.DoubleClickElement(ResolveActionableFrameworkElement(s)), ProtocolMethods.DoubleClick);

    /// <inheritdoc />
    public void Hover(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WPF Application.Current is not available; cannot {ProtocolMethods.Hover}."
            );
        }

        var (element, point) = InvokeOnUi(
            dispatcher,
            () =>
            {
                var target = ResolveActionableFrameworkElement(selector);
                return (target, WpfInputInjection.PrepareHover(target));
            }
        );

        WpfDispatch.RunOffUiThread(
            dispatcher,
            () =>
            {
                InputInjector.MoveTo((int)Math.Round(point.X), (int)Math.Round(point.Y));
                Thread.Sleep(100);
            }
        );

        InvokeOnUi(dispatcher, () => WpfInputInjection.CompleteHover(element));
    }

    /// <inheritdoc />
    public void Drag(ElementSelector from, ElementSelector to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot drag.");
        }

        var (toElement, fromPoint, toPoint) = InvokeOnUi(
            dispatcher,
            () =>
            {
                var fromElement = ResolveActionableFrameworkElement(from);
                var target = ResolveActionableFrameworkElement(to);
                var (start, end) = WpfInputInjection.PrepareDrag(fromElement, target);
                return (target, start, end);
            }
        );

        WpfDispatch.RunOffUiThread(
            dispatcher,
            () =>
                InputInjector.Drag((int)Math.Round(fromPoint.X), (int)Math.Round(fromPoint.Y), (int)Math.Round(toPoint.X), (int)Math.Round(toPoint.Y))
        );

        InvokeOnUi(dispatcher, () => WpfInputInjection.CompleteDrag(toElement));
    }

    /// <inheritdoc />
    public void ClickAt(ElementSelector selector, double offsetX, double offsetY) =>
        RunOnUiThread(
            selector,
            s => WpfInputInjection.ClickAtElement(ResolveActionableFrameworkElement(s), offsetX, offsetY),
            ProtocolMethods.ClickAt
        );

    /// <inheritdoc />
    public void Wheel(ElementSelector selector, int delta) =>
        RunOnUiThread(selector, s => WpfInputInjection.WheelElement(ResolveActionableFrameworkElement(s), delta), ProtocolMethods.Wheel);

    private static T InvokeOnUi<T>(Dispatcher dispatcher, Func<T> action) =>
        dispatcher.CheckAccess() ? action() : dispatcher.InvokeWithTimeout(action);

    private static void InvokeOnUi(Dispatcher dispatcher, Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.InvokeWithTimeout(action);
    }

    private static void RunOnUiThread(ElementSelector selector, Action<ElementSelector> action, string operationName)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WPF Application.Current is not available; cannot {operationName}.");
        }

        if (dispatcher.CheckAccess())
        {
            action(selector);
            return;
        }

        dispatcher.InvokeWithTimeout(() => action(selector));
    }

    private void InvokeOnUiThread(ElementSelector selector)
    {
        var target = ResolveInvokeTarget(selector);
        InvokeValidatedTarget(target);
    }

    private InvokeTarget ResolveInvokeTarget(ElementSelector selector)
    {
        var resolved = WpfElementResolve.Lookup(_resolver, selector);
        if (resolved.Target is Hyperlink hyperlink)
        {
            var hyperlinkTarget = new InvokeTarget(hyperlink, null, resolved.AutomationId);
            ValidateInvokeTarget(hyperlinkTarget);
            return hyperlinkTarget;
        }

        var (element, automationId) = WpfElementResolve.CastActionable(resolved);
        return new InvokeTarget(null, element, automationId);
    }

    private static void ValidateInvokeTarget(InvokeTarget target)
    {
        if (target.Hyperlink is Hyperlink hyperlink)
        {
            if (!hyperlink.IsEnabled)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{target.AutomationId}' is not actionable (enabled=false)."
                );
            }

            var hostElement = FindEnclosingFrameworkElement(hyperlink);
            if (hostElement is not null && (!hostElement.IsVisible || !hostElement.IsEnabled))
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{target.AutomationId}' is not actionable (visible={hostElement.IsVisible}, enabled={hostElement.IsEnabled})."
                );
            }

            return;
        }

        if (target.Element is FrameworkElement element)
        {
            WpfElementResolve.RequireActionable(element, target.AutomationId);
        }
    }

    private static void InvokeValidatedTarget(InvokeTarget target)
    {
        if (target.Hyperlink is Hyperlink hyperlink)
        {
            if (WpfControlActions.TryInvoke(hyperlink))
            {
                return;
            }

            hyperlink.DoClick();
            WpfDispatch.Idle(hyperlink);
            return;
        }

        var element = target.Element!;
        if (WpfControlActions.TryInvoke(element))
        {
            return;
        }

        // MenuItem: submenu headers use ExpandCollapse (not Invoke). Open via IsSubmenuOpen /
        // Click before Peer/SendInput so Menu bar File→item stays sync (Phase 20).
        if (element is MenuItem menuItem)
        {
            InvokeMenuItem(menuItem);
            return;
        }

        if (TryInvokeViaAutomationPeer(element))
        {
            return;
        }

        // CheckBox, RadioButton, and ToggleButton implement IToggleProvider rather than IInvokeProvider;
        // raising ButtonBase.ClickEvent alone skips OnToggle()/IsChecked updates.
        if (element is ToggleButton toggleButton)
        {
            WpfElementToggler.ToggleControl(toggleButton);
            return;
        }

        if (element is ButtonBase buttonBase)
        {
            buttonBase.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, buttonBase));
            return;
        }

        // Native / Peer failed — SendInput click (project.md Q40 / Q52).
        WpfInputInjection.LeftClickElement(element);
    }

    private readonly record struct InvokeTarget(Hyperlink? Hyperlink, FrameworkElement? Element, string AutomationId);

    private static void InvokeMenuItem(MenuItem menuItem)
    {
        if (menuItem.HasItems)
        {
            menuItem.IsSubmenuOpen = true;
            menuItem.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            return;
        }

        if (TryInvokeViaAutomationPeer(menuItem))
        {
            return;
        }

        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
        menuItem.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private void RightClickOnUiThread(ElementSelector selector)
    {
        var element = ResolveActionableFrameworkElement(selector);
        WpfInputInjection.RightClickElement(element);
    }

    private FrameworkElement ResolveActionableFrameworkElement(ElementSelector selector) =>
        WpfElementResolve.ResolveActionable(_resolver, selector).Element;

    private static FrameworkElement? FindEnclosingFrameworkElement(DependencyObject element)
    {
        DependencyObject? current = LogicalTreeHelper.GetParent(element);
        while (current is not null)
        {
            if (current is FrameworkElement frameworkElement)
            {
                return frameworkElement;
            }

            current = LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool TryInvokeViaAutomationPeer(FrameworkElement element)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element);
        if (peer is null && element is UIElement uiElement)
        {
            peer = UIElementAutomationPeer.CreatePeerForElement(uiElement);
        }

        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invokeProvider)
        {
            invokeProvider.Invoke();

            // ButtonAutomationPeer queues OnClick via BeginInvoke; flush so Graft invoke stays sync.
            element.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            return true;
        }

        return false;
    }
}
