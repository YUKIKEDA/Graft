using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Expands / collapses WPF TreeViewItem, Expander, and ComboBox drop-downs.
/// </summary>
internal sealed class WpfElementExpander : IElementExpander
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementExpander"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementExpander(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void Expand(ElementSelector selector) => SetExpanded(selector, expanded: true);

    /// <inheritdoc />
    public void Collapse(ElementSelector selector) => SetExpanded(selector, expanded: false);

    private void SetExpanded(ElementSelector selector, bool expanded)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot expand/collapse.");
        }

        if (dispatcher.CheckAccess())
        {
            SetExpandedOnUiThread(selector, expanded);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SetExpandedOnUiThread(selector, expanded));
    }

    private void SetExpandedOnUiThread(ElementSelector selector, bool expanded)
    {
        var (element, _) = WpfElementResolve.ResolveActionable(_resolver, selector);

        if (TrySetViaAutomationPeer(element, expanded))
        {
            return;
        }

        switch (element)
        {
            case TreeViewItem treeItem:
                if (!treeItem.HasItems)
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"TreeViewItem has no child items; cannot {(expanded ? "expand" : "collapse")}."
                    );
                }

                treeItem.IsExpanded = expanded;
                break;
            case Expander expander:
                expander.IsExpanded = expanded;
                break;
            case ComboBox comboBox:
                comboBox.IsDropDownOpen = expanded;
                break;
            default:
                if (TrySetIsExpandedProperty(element, expanded))
                {
                    break;
                }

                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"expand/collapse is not supported for control type '{element.GetType().Name}'."
                );
        }

        WpfDispatch.Idle(element);
    }

    /// <summary>
    /// Sets a public <c>IsExpanded</c> bool property when present (e.g. WPF UI NavigationViewItem).
    /// </summary>
    private static bool TrySetIsExpandedProperty(FrameworkElement element, bool expanded)
    {
        var prop = element.GetType().GetProperty("IsExpanded");
        if (prop is null || prop.PropertyType != typeof(bool) || !prop.CanWrite)
        {
            return false;
        }

        prop.SetValue(element, expanded);
        return true;
    }

    private static bool TrySetViaAutomationPeer(FrameworkElement element, bool expanded)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element);
        if (peer is null && element is UIElement uiElement)
        {
            peer = UIElementAutomationPeer.CreatePeerForElement(uiElement);
        }

        if (peer?.GetPattern(PatternInterface.ExpandCollapse) is not IExpandCollapseProvider provider)
        {
            return false;
        }

        if (provider.ExpandCollapseState == ExpandCollapseState.LeafNode)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element is a leaf node and cannot be {(expanded ? "expanded" : "collapsed")}."
            );
        }

        if (expanded)
        {
            provider.Expand();
        }
        else
        {
            provider.Collapse();
        }

        WpfDispatch.Idle(element);
        return true;
    }
}
