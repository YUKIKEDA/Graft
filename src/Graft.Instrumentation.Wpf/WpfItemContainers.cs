using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Realizes and locates <see cref="ItemsControl"/> item containers on the UI dispatcher.
/// </summary>
internal static class WpfItemContainers
{
    /// <summary>
    /// Default bounded wait for <see cref="ItemContainerGenerator.Status"/> to reach <see cref="GeneratorStatus.ContainersGenerated"/>.
    /// </summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Waits (bounded) until <paramref name="itemsControl"/> finishes generating item containers.
    /// </summary>
    /// <param name="itemsControl">Parent items control.</param>
    /// <param name="timeout">Optional override for <see cref="DefaultTimeout"/>.</param>
    internal static void WaitForContainersGenerated(ItemsControl itemsControl, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(itemsControl);

        if (itemsControl.Items.Count == 0)
        {
            return;
        }

        var generator = itemsControl.ItemContainerGenerator;
        if (generator.Status == GeneratorStatus.ContainersGenerated)
        {
            return;
        }

        var deadline = Stopwatch.StartNew();
        var effectiveTimeout = timeout ?? DefaultTimeout;

        itemsControl.ApplyTemplate();
        itemsControl.UpdateLayout();
        WpfDispatch.Idle(itemsControl);

        while (generator.Status != GeneratorStatus.ContainersGenerated && deadline.Elapsed < effectiveTimeout)
        {
            WpfDispatch.Delay(itemsControl.Dispatcher, TimeSpan.FromMilliseconds(15));
            itemsControl.UpdateLayout();
            WpfDispatch.Idle(itemsControl);
        }
    }

    /// <summary>
    /// Realizes the container at <paramref name="index"/>, bringing virtualized items into view when needed.
    /// </summary>
    /// <param name="itemsControl">Parent items control.</param>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="timeout">Optional override for <see cref="DefaultTimeout"/>.</param>
    /// <returns>The realized container, or <see langword="null"/> if it could not be realized.</returns>
    internal static FrameworkElement? RealizeContainer(ItemsControl itemsControl, int index, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(itemsControl);

        if (index < 0 || index >= itemsControl.Items.Count)
        {
            return null;
        }

        WaitForContainersGenerated(itemsControl, timeout);
        var container = itemsControl.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
        if (container is not null && VisualTreeHelper.GetParent(container) is not null)
        {
            return container;
        }

        var virtualPanel = FindItemsHostVirtualizingPanel(itemsControl);
        if (virtualPanel is not null)
        {
            virtualPanel.BringIndexIntoViewPublic(index);
            itemsControl.UpdateLayout();
            WpfDispatch.Idle(itemsControl);
            container = itemsControl.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
        }

        return container;
    }

    /// <summary>
    /// Finds the unique sibling container under <paramref name="parent"/> whose automation id matches <paramref name="automationId"/>.
    /// </summary>
    /// <typeparam name="TContainer">Expected container type (for example <see cref="MenuItem"/> or <see cref="TreeViewItem"/>).</typeparam>
    /// <param name="parent">Parent items control.</param>
    /// <param name="automationId">Expected sibling automation id.</param>
    /// <param name="itemKind">Human-readable item noun for error messages.</param>
    /// <param name="path">Full navigation path for error messages.</param>
    /// <param name="timeout">Optional override for <see cref="DefaultTimeout"/>.</param>
    /// <returns>The unique matching container, re-realized if virtualization recycled it during duplicate checks.</returns>
    /// <exception cref="ElementResolveException">Thrown when zero (<c>element.notFound</c>) or multiple (<c>element.ambiguous</c>) siblings match.</exception>
    internal static TContainer FindUniqueContainer<TContainer>(
        ItemsControl parent,
        string automationId,
        string itemKind,
        string path,
        TimeSpan? timeout = null
    )
        where TContainer : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrEmpty(automationId);

        var match = TryFindUniqueContainer<TContainer>(
            parent,
            (container, _) => string.Equals(AutomationProperties.GetAutomationId(container), automationId, StringComparison.Ordinal),
            $"AutomationId '{automationId}'",
            itemKind,
            path,
            timeout
        );

        if (match is null)
        {
            throw new ElementResolveException(
                GraftErrorCodes.ElementNotFound,
                $"{itemKind} item '{automationId}' was not found under current node for path '{path}'."
            );
        }

        return match;
    }

    /// <summary>
    /// Finds the unique sibling container under <paramref name="parent"/> matching <paramref name="predicate"/>,
    /// returning <see langword="null"/> when no sibling matches and throwing on duplicates.
    /// </summary>
    /// <typeparam name="TContainer">Expected container type (for example <see cref="MenuItem"/> or <see cref="TreeViewItem"/>).</typeparam>
    /// <param name="parent">Parent items control.</param>
    /// <param name="predicate">Matcher receiving the realized container and its backing item.</param>
    /// <param name="ambiguousDescription">Description placed in the ambiguous-match message.</param>
    /// <param name="itemKind">Human-readable item noun for error messages.</param>
    /// <param name="path">Full navigation path for error messages.</param>
    /// <param name="timeout">Optional override for <see cref="DefaultTimeout"/>.</param>
    /// <returns>The unique matching container (re-realized if recycled), or <see langword="null"/> when none matched.</returns>
    /// <exception cref="ElementResolveException">Thrown with <c>element.ambiguous</c> when multiple siblings match.</exception>
    internal static TContainer? TryFindUniqueContainer<TContainer>(
        ItemsControl parent,
        Func<TContainer, object?, bool> predicate,
        string ambiguousDescription,
        string itemKind,
        string path,
        TimeSpan? timeout = null
    )
        where TContainer : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(predicate);

        WaitForContainersGenerated(parent, timeout);

        var itemCount = parent.Items.Count;
        TContainer? match = null;
        var matchIndex = -1;
        var matchCount = 0;
        VirtualizingPanel? virtualPanel = null;
        var searchedForVirtualPanel = false;

        for (var i = 0; i < itemCount; i++)
        {
            var item = parent.Items[i];
            var container = item as TContainer ?? parent.ItemContainerGenerator.ContainerFromIndex(i) as TContainer;
            if (container is null)
            {
                if (!searchedForVirtualPanel)
                {
                    virtualPanel = FindItemsHostVirtualizingPanel(parent);
                    searchedForVirtualPanel = true;
                }

                if (virtualPanel is not null)
                {
                    virtualPanel.BringIndexIntoViewPublic(i);
                    parent.UpdateLayout();
                    WpfDispatch.Idle(parent);
                    container = parent.ItemContainerGenerator.ContainerFromIndex(i) as TContainer;
                }
            }

            if (container is null)
            {
                continue;
            }

            if (VisualTreeHelper.GetChildrenCount(container) == 0 && VisualTreeHelper.GetParent(container) is not null)
            {
                container.ApplyTemplate();
                container.UpdateLayout();
            }

            if (!predicate(container, item))
            {
                continue;
            }

            matchCount++;
            if (matchCount > 1)
            {
                throw new ElementResolveException(
                    GraftErrorCodes.ElementAmbiguous,
                    $"Multiple {itemKind} items share {ambiguousDescription} under current node for path '{path}'."
                );
            }

            match = container;
            matchIndex = i;
        }

        if (matchCount == 0 || match is null)
        {
            return null;
        }

        if (parent.Items[matchIndex] is not TContainer && parent.ItemContainerGenerator.ContainerFromIndex(matchIndex) is not TContainer)
        {
            if (!searchedForVirtualPanel)
            {
                virtualPanel = FindItemsHostVirtualizingPanel(parent);
            }

            if (virtualPanel is not null)
            {
                virtualPanel.BringIndexIntoViewPublic(matchIndex);
                parent.UpdateLayout();
                WpfDispatch.Idle(parent);
            }

            match = parent.ItemContainerGenerator.ContainerFromIndex(matchIndex) as TContainer ?? match;
        }

        return match;
    }

    private static VirtualizingPanel? FindItemsHostVirtualizingPanel(ItemsControl itemsControl)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(itemsControl);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            // ComboBox items live inside a Popup whose Child is not a visual child of Popup.
            if (current is Popup { Child: { } popupChild })
            {
                queue.Enqueue(popupChild);
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < childCount; i++)
            {
                var child = VisualTreeHelper.GetChild(current, i);
                if (
                    child is VirtualizingPanel virtualPanel
                    && virtualPanel.IsItemsHost
                    && ReferenceEquals(ItemsControl.GetItemsOwner(virtualPanel), itemsControl)
                )
                {
                    return virtualPanel;
                }

                // Do not walk into nested ItemsControls; their panels belong to child items.
                if (child is ItemsControl && !ReferenceEquals(child, itemsControl))
                {
                    continue;
                }

                queue.Enqueue(child);
            }
        }

        return null;
    }
}
