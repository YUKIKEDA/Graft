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
using Graft.Instrumentation.Wpf.WebView2;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Invokes WPF elements on the UI dispatcher (Button / IInvokeProvider first).
/// </summary>
internal sealed class WpfElementInvoker : IElementInvoker
{
    private readonly IElementResolver _resolver;
    private readonly WpfUiTreeProvider? _treeProvider;
    private readonly IWebView2CdpBridge? _cdpBridge;
    private readonly WebView2DomRegistry? _domRegistry;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementInvoker"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    /// <param name="treeProvider">Optional tree provider for merged WPF + WebView2 selector resolution.</param>
    /// <param name="cdpBridge">Optional WebView2 CDP bridge for DOM invoke actions.</param>
    /// <param name="domRegistry">Optional synthetic DOM runtime ID registry.</param>
    public WpfElementInvoker(
        IElementResolver resolver,
        WpfUiTreeProvider? treeProvider = null,
        IWebView2CdpBridge? cdpBridge = null,
        WebView2DomRegistry? domRegistry = null
    )
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
        _treeProvider = treeProvider;
        _cdpBridge = cdpBridge;
        _domRegistry = domRegistry;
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
    public async Task InvokeAsync(ElementSelector selector, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var nativeSelector = selector;
        if (_treeProvider is not null && _cdpBridge is not null && _domRegistry is not null)
        {
            var resolved = await WebView2CdpActions
                .TryResolveTargetAsync(_treeProvider, _domRegistry, selector, cancellationToken)
                .ConfigureAwait(false);
            if (resolved.DomEntry is { } domEntry)
            {
                await WebView2CdpActions.InvokeAsync(_cdpBridge, domEntry, cancellationToken).ConfigureAwait(false);
                return;
            }

            nativeSelector = resolved.NativeSelector;
        }

        Invoke(nativeSelector);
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
                    WpfInputInjection.TryActivateWindow(ResolveEnclosingWindow(target));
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
        ArgumentNullException.ThrowIfNull(to);
        Drag(from, to, DragActionOptions.Default);
    }

    /// <inheritdoc />
    public void Drag(ElementSelector from, ElementSelector? to, DragActionOptions options)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(options);
        var normalizedModifiers = InputInjector.ValidateDragActionOptions(options);

        var dispatcher = RequireDispatcher(ProtocolMethods.Drag);
        var (toElement, fromPoint, toPoint) = InvokeOnUi(
            dispatcher,
            () =>
            {
                var fromElement = ResolveActionableFrameworkElement(from);
                var target = to is null ? null : ResolveActionableFrameworkElement(to);
                var (start, end) = WpfInputInjection.PrepareDrag(fromElement, target, options.FromPoint, options.ToPoint);
                return (target ?? fromElement, start, end);
            }
        );

        WpfDispatch.RunOffUiThread(
            dispatcher,
            () =>
                InputInjector.Drag(
                    (int)Math.Round(fromPoint.X),
                    (int)Math.Round(fromPoint.Y),
                    (int)Math.Round(toPoint.X),
                    (int)Math.Round(toPoint.Y),
                    options.Button,
                    normalizedModifiers
                )
        );

        InvokeOnUi(dispatcher, () => WpfInputInjection.CompleteDrag(toElement));
    }

    /// <inheritdoc />
    public void ClickAt(ElementSelector selector, double offsetX, double offsetY)
    {
        InputInjector.ValidateFinite(offsetX, "offsetX");
        InputInjector.ValidateFinite(offsetY, "offsetY");
        RunOnUiThread(
            selector,
            s => WpfInputInjection.ClickAtElement(ResolveActionableFrameworkElement(s), offsetX, offsetY),
            ProtocolMethods.ClickAt
        );
    }

    /// <inheritdoc />
    public void Wheel(ElementSelector selector, int delta) =>
        RunOnUiThread(selector, s => WpfInputInjection.WheelElement(ResolveActionableFrameworkElement(s), delta), ProtocolMethods.Wheel);

    /// <inheritdoc />
    public void MoveHuman(ElementSelector selector, HumanMouseMotion motion)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(motion);
        InputInjector.ValidateMotion(motion);
        var (dispatcher, element, point) = PrepareSinglePoint(selector, motion.OffsetX, motion.OffsetY, ProtocolMethods.MoveHuman);
        WpfDispatch.RunOffUiThread(dispatcher, () => InputInjector.MoveHuman(point.X, point.Y, motion));
        InvokeOnUi(dispatcher, () => WpfInputInjection.FlushIdle(element));
    }

    /// <inheritdoc />
    public void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(motion);
        InputInjector.ValidateMotion(motion);
        InputInjector.ValidateButton(button);
        InputInjector.ValidateDuration(pressMs, "pressMs");
        var (dispatcher, element, point) = PrepareSinglePoint(selector, motion.OffsetX, motion.OffsetY, ProtocolMethods.ClickHuman);
        WpfDispatch.RunOffUiThread(dispatcher, () => InputInjector.ClickHuman(point.X, point.Y, motion, button, pressMs));
        InvokeOnUi(dispatcher, () => WpfInputInjection.FlushIdle(element));
    }

    /// <inheritdoc />
    public void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(motion);
        InputInjector.ValidateMotion(motion);
        InputInjector.ValidateDuration(pressMs, "pressMs");
        InputInjector.ValidateDuration(intervalMs, "intervalMs");
        var (dispatcher, element, point) = PrepareSinglePoint(selector, motion.OffsetX, motion.OffsetY, ProtocolMethods.DoubleClickHuman);
        WpfDispatch.RunOffUiThread(dispatcher, () => InputInjector.DoubleClickHuman(point.X, point.Y, motion, pressMs, intervalMs));
        InvokeOnUi(dispatcher, () => WpfInputInjection.FlushIdle(element));
    }

    /// <inheritdoc />
    public void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs)
    {
        ArgumentNullException.ThrowIfNull(to);
        DragHuman(from, to, motion, moveDurationMs, holdMs, DragActionOptions.Default);
    }

    /// <inheritdoc />
    public void DragHuman(
        ElementSelector from,
        ElementSelector? to,
        HumanMouseMotion motion,
        int moveDurationMs,
        int holdMs,
        DragActionOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(options);
        InputInjector.ValidateMotion(motion);
        InputInjector.ValidateDuration(moveDurationMs, "moveDurationMs");
        InputInjector.ValidateDuration(holdMs, "holdMs");
        var normalizedModifiers = InputInjector.ValidateDragActionOptions(options);

        var dispatcher = RequireDispatcher(ProtocolMethods.DragHuman);
        var (toElement, fromPoint, toPoint) = InvokeOnUi(
            dispatcher,
            () =>
            {
                var fromElement = ResolveActionableFrameworkElement(from);
                var target = to is null ? null : ResolveActionableFrameworkElement(to);
                var (start, end) = WpfInputInjection.PrepareDrag(fromElement, target, options.FromPoint, options.ToPoint);
                return (target ?? fromElement, start, end);
            }
        );

        WpfDispatch.RunOffUiThread(
            dispatcher,
            () =>
                InputInjector.DragHuman(
                    (int)Math.Round(fromPoint.X),
                    (int)Math.Round(fromPoint.Y),
                    (int)Math.Round(toPoint.X),
                    (int)Math.Round(toPoint.Y),
                    motion,
                    moveDurationMs,
                    holdMs,
                    options.Button,
                    normalizedModifiers
                )
        );
        InvokeOnUi(dispatcher, () => WpfInputInjection.FlushIdle(toElement));
    }

    /// <inheritdoc />
    public void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs)
    {
        ArgumentNullException.ThrowIfNull(selector);
        InputInjector.ValidateSteps(steps, "steps");
        InputInjector.ValidateDuration(intervalMs, "intervalMs");
        InputInjector.ValidateDuration(moveDurationMs, "moveDurationMs");
        var (dispatcher, element, point) = PrepareSinglePoint(selector, 0, 0, ProtocolMethods.WheelHuman);
        WpfDispatch.RunOffUiThread(dispatcher, () => InputInjector.WheelHuman(point.X, point.Y, delta, steps, intervalMs, moveDurationMs));
        InvokeOnUi(dispatcher, () => WpfInputInjection.FlushIdle(element));
    }

    private (Dispatcher Dispatcher, FrameworkElement Element, (int X, int Y) Point) PrepareSinglePoint(
        ElementSelector selector,
        double offsetX,
        double offsetY,
        string operationName
    )
    {
        var dispatcher = RequireDispatcher(operationName);
        var (element, point) = InvokeOnUi(
            dispatcher,
            () =>
            {
                var target = ResolveActionableFrameworkElement(selector);
                return (target, WpfInputInjection.PrepareScreenPoint(target, offsetX, offsetY));
            }
        );

        return (dispatcher, element, point);
    }

    private static Dispatcher RequireDispatcher(string operationName) =>
        Application.Current?.Dispatcher
        ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WPF Application.Current is not available; cannot {operationName}.");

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
        WpfInputInjection.TryActivateWindow(ResolveEnclosingWindow(target));
        InvokeValidatedTarget(target);
    }

    private static Window? ResolveEnclosingWindow(InvokeTarget target)
    {
        var host = target.Element ?? (target.Hyperlink is { } hyperlink ? WpfElementResolve.FindEnclosingFrameworkElement(hyperlink) : null);
        return (host is not null ? Window.GetWindow(host) : null) ?? Application.Current?.MainWindow;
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

            var hostElement = WpfElementResolve.FindEnclosingFrameworkElement(hyperlink);
            var hostVisible = hostElement is not null && WpfElementResolve.IsEffectivelyVisible(hostElement);
            if (hostElement is null || !hostElement.IsEnabled || !hostVisible)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{target.AutomationId}' is not actionable (hostFound={hostElement is not null}, visible={hostVisible}, enabled={hostElement?.IsEnabled ?? false})."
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
            WpfDispatch.Idle(menuItem);
            return;
        }

        if (TryInvokeViaAutomationPeer(menuItem))
        {
            return;
        }

        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
        WpfDispatch.Idle(menuItem);
    }

    private void RightClickOnUiThread(ElementSelector selector)
    {
        var element = ResolveActionableFrameworkElement(selector);
        WpfInputInjection.RightClickElement(element);
    }

    private FrameworkElement ResolveActionableFrameworkElement(ElementSelector selector) =>
        WpfElementResolve.ResolveActionable(_resolver, selector).Element;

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
            WpfDispatch.Idle(element);
            return true;
        }

        return false;
    }
}
