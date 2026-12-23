using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Walks Menu / ContextMenu AutomationId paths on the UI dispatcher.
/// </summary>
internal sealed class WpfMenuSelector : IMenuSelector
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfMenuSelector"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfMenuSelector(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void SelectMenu(ElementSelector selector, string path)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var segments = SplitPath(path);
        if (segments.Length == 0)
        {
            throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "params.path must contain at least one AutomationId segment.");
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot selectMenu.");
        }

        if (dispatcher.CheckAccess())
        {
            SelectMenuOnUiThread(selector, path, segments);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SelectMenuOnUiThread(selector, path, segments));
    }

    private void SelectMenuOnUiThread(ElementSelector selector, string path, string[] segments)
    {
        var root = ResolveMenuRoot(selector);
        ItemsControl current = root;
        var openedSubmenus = new List<MenuItem>();
        var succeeded = false;

        try
        {
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                var item = FindMenuItem(current, segment, path);
                if (!item.IsEnabled || item.Visibility != Visibility.Visible)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"Menu item '{segment}' is not actionable (enabled={item.IsEnabled}, visibility={item.Visibility}) for path '{path}'."
                    );
                }

                var isLast = i == segments.Length - 1;
                if (isLast)
                {
                    ActivateLeaf(item);
                    succeeded = true;
                    return;
                }

                if (!item.HasItems)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ActionFailed,
                        $"Menu item '{segment}' has no submenu; cannot continue path '{path}'."
                    );
                }

                var wasOpen = item.IsSubmenuOpen;
                item.IsSubmenuOpen = true;
                if (!wasOpen)
                {
                    openedSubmenus.Add(item);
                }

                item.UpdateLayout();
                WpfItemContainers.WaitForContainersGenerated(item);
                current = item;
            }
        }
        finally
        {
            if (!succeeded)
            {
                for (var i = openedSubmenus.Count - 1; i >= 0; i--)
                {
                    openedSubmenus[i].IsSubmenuOpen = false;
                }

                if (openedSubmenus.Count > 0)
                {
                    WpfDispatch.Idle(root);
                }
            }
        }
    }

    private ItemsControl ResolveMenuRoot(ElementSelector selector)
    {
        var (element, automationId) = WpfElementResolve.Resolve(_resolver, selector);
        if (element is not Menu and not ContextMenu)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"selectMenu root must be Menu or ContextMenu (got {element.GetType().Name})."
            );
        }

        if (element is ContextMenu { IsOpen: false })
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"ContextMenu '{automationId}' is not open; RightClick the owner first."
            );
        }

        WpfElementResolve.RequireActionable(element, automationId);
        return (ItemsControl)element;
    }

    private static MenuItem FindMenuItem(ItemsControl parent, string automationId, string path) =>
        WpfItemContainers.FindUniqueContainer<MenuItem>(parent, automationId, "Menu", path);

    private static void ActivateLeaf(MenuItem menuItem)
    {
        if (menuItem.HasItems)
        {
            menuItem.IsSubmenuOpen = true;
            menuItem.UpdateLayout();
            WpfItemContainers.WaitForContainersGenerated(menuItem);
            return;
        }

        if (TryInvokeViaAutomationPeer(menuItem))
        {
            return;
        }

        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
        WpfDispatch.Idle(menuItem);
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
            WpfDispatch.Idle(element);
            return true;
        }

        return false;
    }

    private static string[] SplitPath(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts;
    }
}
