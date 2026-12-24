using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Selects WPF list/combo/tab/DataGrid items (single or multi) on the UI dispatcher.
/// </summary>
internal sealed class WpfElementChooser : IElementChooser
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementChooser"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementChooser(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void Select(ElementSelector selector, int index)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot select.");
        }

        if (dispatcher.CheckAccess())
        {
            SelectOnUiThread(selector, index);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SelectOnUiThread(selector, index));
    }

    /// <inheritdoc />
    public void Select(ElementSelector selector, string key)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot select.");
        }

        if (dispatcher.CheckAccess())
        {
            SelectByKeyOnUiThread(selector, key);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SelectByKeyOnUiThread(selector, key));
    }

    /// <inheritdoc />
    public void SelectMany(ElementSelector selector, IReadOnlyList<int> indexes)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(indexes);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot selectMany.");
        }

        if (dispatcher.CheckAccess())
        {
            SelectManyOnUiThread(selector, indexes);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SelectManyOnUiThread(selector, indexes));
    }

    private void SelectOnUiThread(ElementSelector selector, int index)
    {
        var element = ResolveActionable(selector);

        switch (element)
        {
            case TabControl tab:
                SelectTab(tab, index);
                break;
            default:
                if (element is DataGrid { SelectionUnit: DataGridSelectionUnit.Cell })
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"select requires DataGrid SelectionUnit FullRow or CellOrRowHeader (got Cell on '{selector.AutomationId}')."
                    );
                }

                // Realize / scroll first (virtualized lists).
                _ = WpfElementScroller.ScrollListItem(element, index);

                // DataGrid : MultiSelector : Selector — SelectedIndex covers FullRow single-select.
                if (element is Selector sel)
                {
                    if (sel is DataGrid && ReferenceEquals(sel.Items[index], CollectionView.NewItemPlaceholder))
                    {
                        throw new ElementActionException(
                            GraftErrorCodes.ElementNotActionable,
                            $"DataGrid row at index {index} targets CollectionView.NewItemPlaceholder."
                        );
                    }

                    var container = sel.Items[index] as FrameworkElement ?? sel.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                    if (container is not null && (!container.IsEnabled || container.Visibility != Visibility.Visible))
                    {
                        throw new ElementActionException(
                            GraftErrorCodes.ElementNotActionable,
                            $"Item at index {index} is not actionable (enabled={container.IsEnabled}, visibility={container.Visibility})."
                        );
                    }

                    sel.SelectedIndex = index;
                }
                else
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ActionFailed,
                        $"select is not supported for control type '{element.GetType().Name}'."
                    );
                }

                break;
        }

        WpfDispatch.Idle(element);
    }

    private void SelectByKeyOnUiThread(ElementSelector selector, string key)
    {
        var element = ResolveActionable(selector);

        switch (element)
        {
            case TabControl tab:
                SelectTabByKey(tab, key);
                break;
            case DataGrid:
                throw new ElementActionException(GraftErrorCodes.ActionFailed, "select by key is not supported for DataGrid.");
            case Selector sel:
                SelectSelectorByKey(sel, key);
                break;
            default:
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"select by key is not supported for control type '{element.GetType().Name}'."
                );
        }

        WpfDispatch.Idle(element);
    }

    private void SelectManyOnUiThread(ElementSelector selector, IReadOnlyList<int> indexes)
    {
        var element = ResolveActionable(selector);
        switch (element)
        {
            case ListBox listBox:
                SelectManyListBox(listBox, selector, indexes);
                break;
            case DataGrid dataGrid:
                SelectManyDataGrid(dataGrid, selector, indexes);
                break;
            default:
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"selectMany is not supported for control type '{element.GetType().Name}' (ListBox or DataGrid)."
                );
        }
    }

    private static void SelectManyListBox(ListBox listBox, ElementSelector selector, IReadOnlyList<int> indexes)
    {
        if (listBox.SelectionMode == SelectionMode.Single)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"selectMany requires SelectionMode Multiple or Extended (got Single on '{selector.AutomationId}')."
            );
        }

        ValidateIndexes(indexes, listBox.Items.Count, "List");

        var previousSelection = listBox.SelectedItems.Cast<object>().ToList();
        listBox.UnselectAll();

        try
        {
            // Stable order; duplicates collapse via SelectedItems.Add no-op when already selected.
            foreach (var index in indexes.Distinct().OrderBy(static i => i))
            {
                _ = WpfElementScroller.ScrollListItem(listBox, index);
                var container =
                    listBox.Items[index] as FrameworkElement ?? listBox.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (container is not null && (!container.IsEnabled || container.Visibility != Visibility.Visible))
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"List item at index {index} is not actionable (enabled={container.IsEnabled}, visibility={container.Visibility})."
                    );
                }

                listBox.SelectedItems.Add(listBox.Items[index]);
            }
        }
        catch
        {
            RestoreSelection(listBox.UnselectAll, listBox.SelectedItems, previousSelection);
            throw;
        }

        WpfDispatch.Idle(listBox);
    }

    private static void SelectManyDataGrid(DataGrid dataGrid, ElementSelector selector, IReadOnlyList<int> indexes)
    {
        if (dataGrid.SelectionUnit != DataGridSelectionUnit.FullRow)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"selectMany requires SelectionUnit FullRow (got {dataGrid.SelectionUnit} on '{selector.AutomationId}')."
            );
        }

        if (dataGrid.SelectionMode == DataGridSelectionMode.Single)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"selectMany requires SelectionMode Extended (got Single on '{selector.AutomationId}')."
            );
        }

        ValidateIndexes(indexes, dataGrid.Items.Count, "DataGrid row");

        var previousSelection = dataGrid.SelectedItems.Cast<object>().ToList();
        dataGrid.UnselectAll();

        try
        {
            foreach (var index in indexes.Distinct().OrderBy(static i => i))
            {
                _ = WpfElementScroller.ScrollListItem(dataGrid, index);
                if (ReferenceEquals(dataGrid.Items[index], CollectionView.NewItemPlaceholder))
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"DataGrid row at index {index} targets CollectionView.NewItemPlaceholder."
                    );
                }

                var container =
                    dataGrid.Items[index] as FrameworkElement ?? dataGrid.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (container is not null && (!container.IsEnabled || container.Visibility != Visibility.Visible))
                {
                    throw new ElementActionException(
                        GraftErrorCodes.ElementNotActionable,
                        $"DataGrid row at index {index} is not actionable (enabled={container.IsEnabled}, visibility={container.Visibility})."
                    );
                }

                dataGrid.SelectedItems.Add(dataGrid.Items[index]);
            }
        }
        catch
        {
            RestoreSelection(dataGrid.UnselectAll, dataGrid.SelectedItems, previousSelection);
            throw;
        }

        WpfDispatch.Idle(dataGrid);
    }

    private static void RestoreSelection(Action clear, System.Collections.IList selectedItems, List<object> previousSelection)
    {
        try
        {
            clear();
            foreach (var item in previousSelection)
            {
                selectedItems.Add(item);
            }
        }
        catch
        {
            // Best-effort rollback.
        }
    }

    private static void ValidateIndexes(IReadOnlyList<int> indexes, int count, string label)
    {
        foreach (var index in indexes)
        {
            if (index < 0)
            {
                throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "params.indexes entries must be >= 0.");
            }

            if (index >= count)
            {
                throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"{label} index {index} is out of range (count={count}).");
            }
        }
    }

    private FrameworkElement ResolveActionable(ElementSelector selector) => WpfElementResolve.ResolveActionable(_resolver, selector).Element;

    private static void SelectTab(TabControl tab, int index)
    {
        if (index < 0)
        {
            throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "params.index must be >= 0.");
        }

        if (index >= tab.Items.Count)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"Tab index {index} is out of range (count={tab.Items.Count}).");
        }

        var tabItem = tab.Items[index] as TabItem ?? tab.ItemContainerGenerator.ContainerFromIndex(index) as TabItem;
        if (tabItem is not null && (!tabItem.IsEnabled || tabItem.Visibility != Visibility.Visible))
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Tab item at index {index} is not actionable (enabled={tabItem.IsEnabled}, visibility={tabItem.Visibility})."
            );
        }

        tab.SelectedIndex = index;
    }

    private static void SelectTabByKey(TabControl tab, string key)
    {
        WpfItemContainers.WaitForContainersGenerated(tab);
        int? matchIndex = null;

        for (var i = 0; i < tab.Items.Count; i++)
        {
            var item = tab.Items[i];
            var tabItem =
                item as TabItem
                ?? tab.ItemContainerGenerator.ContainerFromIndex(i) as TabItem
                ?? WpfItemContainers.RealizeContainer(tab, i) as TabItem;
            EnsureTemplateApplied(tabItem);
            var displayName = ResolveTabItemKey(tab, tabItem, item);
            if (!string.Equals(displayName, key, StringComparison.Ordinal))
            {
                continue;
            }

            if (matchIndex is not null)
            {
                throw new ElementResolveException(GraftErrorCodes.ElementAmbiguous, $"Multiple tab items matched key '{key}'.");
            }

            matchIndex = i;
        }

        if (matchIndex is null)
        {
            throw new ElementResolveException(GraftErrorCodes.ElementNotFound, $"No tab item matched key '{key}'.");
        }

        var matchedTab =
            tab.Items[matchIndex.Value] as TabItem
            ?? tab.ItemContainerGenerator.ContainerFromIndex(matchIndex.Value) as TabItem
            ?? WpfItemContainers.RealizeContainer(tab, matchIndex.Value) as TabItem;
        if (matchedTab is not null && (!matchedTab.IsEnabled || matchedTab.Visibility != Visibility.Visible))
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Tab item '{key}' is not actionable (enabled={matchedTab.IsEnabled}, visibility={matchedTab.Visibility})."
            );
        }

        tab.SelectedIndex = matchIndex.Value;
    }

    private static void SelectSelectorByKey(Selector selector, string key)
    {
        var comboBox = selector as ComboBox;
        var wasOpen = comboBox?.IsDropDownOpen ?? false;
        if (comboBox is not null && !wasOpen)
        {
            comboBox.IsDropDownOpen = true;
            comboBox.UpdateLayout();
            WpfItemContainers.WaitForContainersGenerated(comboBox);
            WpfDispatch.Idle(comboBox);
        }

        try
        {
            int? matchIndex = null;

            for (var i = 0; i < selector.Items.Count; i++)
            {
                FrameworkElement? container;
                if (comboBox is not null)
                {
                    container = WpfItemContainers.RealizeContainer(comboBox, i) ?? selector.Items[i] as FrameworkElement;
                }
                else
                {
                    _ = WpfElementScroller.ScrollListItem(selector, i);
                    container = selector.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement ?? selector.Items[i] as FrameworkElement;
                }

                EnsureTemplateApplied(container);
                var displayName = ResolveItemDisplayName(selector, container, selector.Items[i]);
                if (!string.Equals(displayName, key, StringComparison.Ordinal))
                {
                    continue;
                }

                if (matchIndex is not null)
                {
                    throw new ElementResolveException(GraftErrorCodes.ElementAmbiguous, $"Multiple items matched key '{key}'.");
                }

                matchIndex = i;
            }

            if (matchIndex is null)
            {
                throw new ElementResolveException(GraftErrorCodes.ElementNotFound, $"No item matched key '{key}'.");
            }

            FrameworkElement? matchedContainer;
            if (comboBox is not null)
            {
                matchedContainer =
                    WpfItemContainers.RealizeContainer(comboBox, matchIndex.Value) ?? selector.Items[matchIndex.Value] as FrameworkElement;
            }
            else
            {
                _ = WpfElementScroller.ScrollListItem(selector, matchIndex.Value);
                matchedContainer =
                    selector.ItemContainerGenerator.ContainerFromIndex(matchIndex.Value) as FrameworkElement
                    ?? selector.Items[matchIndex.Value] as FrameworkElement;
            }

            if (matchedContainer is not null && (!matchedContainer.IsEnabled || matchedContainer.Visibility != Visibility.Visible))
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Item '{key}' is not actionable (enabled={matchedContainer.IsEnabled}, visibility={matchedContainer.Visibility})."
                );
            }

            selector.SelectedIndex = matchIndex.Value;
        }
        finally
        {
            if (comboBox is not null)
            {
                comboBox.IsDropDownOpen = wasOpen;
            }
        }
    }

    private static void EnsureTemplateApplied(FrameworkElement? container)
    {
        if (container is not null && VisualTreeHelper.GetChildrenCount(container) == 0 && VisualTreeHelper.GetParent(container) is not null)
        {
            container.ApplyTemplate();
            container.UpdateLayout();
        }
    }

    private static string ResolveTabItemKey(TabControl owner, TabItem? tabItem, object? item) =>
        WpfDisplayText.ResolveItemDisplayText(owner, tabItem ?? item as TabItem, item);

    private static string ResolveItemDisplayName(ItemsControl owner, FrameworkElement? container, object? item) =>
        WpfDisplayText.ResolveItemDisplayText(owner, container, item);
}
