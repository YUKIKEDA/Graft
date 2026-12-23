using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Toggles WPF elements on the UI dispatcher (TogglePattern / CheckBox first).
/// </summary>
internal sealed class WpfElementToggler : IElementToggler
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementToggler"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementToggler(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void Toggle(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot toggle.");
        }

        if (dispatcher.CheckAccess())
        {
            ToggleOnUiThread(selector);
            return;
        }

        dispatcher.InvokeWithTimeout(() => ToggleOnUiThread(selector));
    }

    /// <summary>
    /// Toggles a <see cref="ToggleButton"/> (or selects a <see cref="RadioButton"/>) and fires <c>Click</c> and <c>Command</c>.
    /// </summary>
    /// <param name="toggleButton">Target toggle control.</param>
    internal static void ToggleControl(ToggleButton toggleButton)
    {
        ArgumentNullException.ThrowIfNull(toggleButton);

        // Radio: select (do not flip off). Fire Click and Command so MVVM bindings run.
        if (toggleButton is RadioButton radioButton)
        {
            if (radioButton.IsChecked != true)
            {
                radioButton.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                FireClickAndCommand(radioButton);
            }

            WpfDispatch.Idle(radioButton);
            return;
        }

        // ToggleButton (including CheckBox): IToggleProvider.Toggle() calls OnToggle() without
        // OnClick(), bypassing Click handlers and Command bindings. Use SetCurrentValue so OneWay
        // bindings stay intact, and match ToggleButton.OnToggle() for non-three-state null (null -> false).
        bool? nextState = toggleButton.IsThreeState
            ? toggleButton.IsChecked switch
            {
                false => true,
                true => null,
                null => false,
            }
            : toggleButton.IsChecked == false;
        toggleButton.SetCurrentValue(ToggleButton.IsCheckedProperty, nextState);
        FireClickAndCommand(toggleButton);
        WpfDispatch.Idle(toggleButton);
    }

    private void ToggleOnUiThread(ElementSelector selector)
    {
        var (element, _) = WpfElementResolve.ResolveActionable(_resolver, selector);

        if (WpfControlActions.TryToggle(element))
        {
            return;
        }

        // ToggleButton subclasses (RadioButton, CheckBox, ToggleButton).
        if (element is ToggleButton toggleButton)
        {
            ToggleControl(toggleButton);
            return;
        }

        if (TryToggleViaAutomationPeer(element))
        {
            return;
        }

        WpfInputInjection.LeftClickElement(element);
    }

    private static void FireClickAndCommand(ButtonBase button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        if (button.Command is RoutedCommand routedCommand)
        {
            var target = button.CommandTarget ?? button;
            if (routedCommand.CanExecute(button.CommandParameter, target))
            {
                routedCommand.Execute(button.CommandParameter, target);
            }

            return;
        }

        if (button.Command is { } command && command.CanExecute(button.CommandParameter))
        {
            command.Execute(button.CommandParameter);
        }
    }

    private static bool TryToggleViaAutomationPeer(FrameworkElement element)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element);
        if (peer is null && element is UIElement uiElement)
        {
            peer = UIElementAutomationPeer.CreatePeerForElement(uiElement);
        }

        if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
        {
            toggleProvider.Toggle();
            WpfDispatch.Idle(element);
            return true;
        }

        return false;
    }
}
