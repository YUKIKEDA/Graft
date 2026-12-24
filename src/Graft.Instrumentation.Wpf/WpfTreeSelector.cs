using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Walks TreeView AutomationId paths on the UI dispatcher.
/// </summary>
internal sealed class WpfTreeSelector : ITreeSelector
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfTreeSelector"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfTreeSelector(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void SelectTree(ElementSelector selector, string path)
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
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot selectTree.");
        }

        if (dispatcher.CheckAccess())
        {
            SelectTreeOnUiThread(selector, path, segments);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SelectTreeOnUiThread(selector, path, segments));
    }

    private void SelectTreeOnUiThread(ElementSelector selector, string path, string[] segments)
    {
        var root = ResolveTreeRoot(selector);
        ItemsControl current = root;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var item = FindTreeItem(current, segment, path);
            var isVisible = WpfElementResolve.IsEffectivelyVisible(item);
            if (!item.IsEnabled || !isVisible)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Tree item '{segment}' is not actionable (enabled={item.IsEnabled}, visible={isVisible}) for path '{path}'."
                );
            }

            var isLast = i == segments.Length - 1;
            if (isLast)
            {
                item.IsSelected = true;
                item.BringIntoView();
                WpfDispatch.Idle(item);
                return;
            }

            if (!item.HasItems)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"Tree item '{segment}' has no children; cannot continue path '{path}'."
                );
            }

            item.IsExpanded = true;
            item.UpdateLayout();
            WpfItemContainers.WaitForContainersGenerated(item);
            current = item;
        }
    }

    private TreeView ResolveTreeRoot(ElementSelector selector)
    {
        var (element, automationId) = WpfElementResolve.Resolve(_resolver, selector);
        if (element is not TreeView treeView)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"selectTree root must be TreeView (got {element.GetType().Name}).");
        }

        WpfElementResolve.RequireActionable(treeView, automationId);
        return treeView;
    }

    private static TreeViewItem FindTreeItem(ItemsControl parent, string segment, string path)
    {
        var byAutomationId = WpfItemContainers.TryFindUniqueContainer<TreeViewItem>(
            parent,
            (container, _) => string.Equals(AutomationProperties.GetAutomationId(container), segment, StringComparison.Ordinal),
            $"AutomationId '{segment}'",
            "Tree",
            path
        );
        if (byAutomationId is not null)
        {
            return byAutomationId;
        }

        var byDisplayText = WpfItemContainers.TryFindUniqueContainer<TreeViewItem>(
            parent,
            (container, item) => string.Equals(WpfDisplayText.ResolveItemDisplayText(parent, container, item), segment, StringComparison.Ordinal),
            $"display text '{segment}'",
            "Tree",
            path
        );
        if (byDisplayText is not null)
        {
            return byDisplayText;
        }

        throw new ElementResolveException(
            GraftErrorCodes.ElementNotFound,
            $"Tree item '{segment}' was not found under current node for path '{path}'."
        );
    }

    private static string[] SplitPath(string path)
    {
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
