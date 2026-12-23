using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// WPF DataGrid selection / sort header / row CRUD (Phase 28).
/// </summary>
internal sealed class WpfDataGridOperator : IDataGridOperator
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfDataGridOperator"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfDataGridOperator(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void SelectCell(ElementSelector selector, int row, int? column, string? columnKey)
    {
        ArgumentNullException.ThrowIfNull(selector);
        InvokeOnUi(() =>
        {
            SelectCellOnUiThread(selector, row, column, columnKey);
            return 0;
        });
    }

    /// <inheritdoc />
    public void SelectRow(ElementSelector selector, string columnKey, string value)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(value);
        InvokeOnUi(() =>
        {
            SelectRowOnUiThread(selector, columnKey, value);
            return 0;
        });
    }

    /// <inheritdoc />
    public void ClickColumnHeader(ElementSelector selector, string columnKey)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        InvokeOnUi(() =>
        {
            ClickColumnHeaderOnUiThread(selector, columnKey);
            return 0;
        });
    }

    /// <inheritdoc />
    public void AddRow(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        InvokeOnUi(() =>
        {
            AddRowOnUiThread(selector);
            return 0;
        });
    }

    /// <inheritdoc />
    public void DeleteSelectedRows(ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        InvokeOnUi(() =>
        {
            DeleteSelectedRowsOnUiThread(selector);
            return 0;
        });
    }

    private void SelectCellOnUiThread(ElementSelector selector, int row, int? column, string? columnKey)
    {
        var dataGrid = ResolveActionableDataGrid(selector);
        if (dataGrid.SelectionUnit is not (DataGridSelectionUnit.Cell or DataGridSelectionUnit.CellOrRowHeader))
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"selectCell requires SelectionUnit Cell or CellOrRowHeader (got {dataGrid.SelectionUnit})."
            );
        }

        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column, columnKey);
        WpfDataGridCells.EnsureRowIndex(dataGrid, row);
        var dataColumn = dataGrid.Columns[columnIndex];
        _ = WpfElementScroller.ScrollListItem(dataGrid, row);
        var item = dataGrid.Items[row]!;
        dataGrid.ScrollIntoView(item, dataColumn);
        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        dataGrid.SelectedCells.Clear();
        var cellInfo = new DataGridCellInfo(item, dataColumn);
        dataGrid.CurrentCell = cellInfo;
        dataGrid.SelectedCells.Add(cellInfo);
        WpfDispatch.Idle(dataGrid);
    }

    private void SelectRowOnUiThread(ElementSelector selector, string columnKey, string value)
    {
        var dataGrid = ResolveActionableDataGrid(selector);
        if (dataGrid.SelectionUnit == DataGridSelectionUnit.Cell)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"selectRow requires SelectionUnit FullRow or CellOrRowHeader (got {dataGrid.SelectionUnit})."
            );
        }

        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column: null, columnKey);
        var dataColumn = dataGrid.Columns[columnIndex];
        var matches = new List<int>();

        for (var row = 0; row < dataGrid.Items.Count; row++)
        {
            if (ReferenceEquals(dataGrid.Items[row], CollectionView.NewItemPlaceholder))
            {
                continue;
            }

            _ = WpfElementScroller.ScrollListItem(dataGrid, row);
            dataGrid.ScrollIntoView(dataGrid.Items[row], dataColumn);
            dataGrid.UpdateLayout();
            WpfDispatch.Idle(dataGrid);

            var rowContainer = WpfDataGridCells.RequireRow(dataGrid, row);
            var content = dataColumn.GetCellContent(rowContainer);
            if (content is null)
            {
                continue;
            }

            var text = ReadCellDisplayText(dataColumn, content);
            if (string.Equals(text, value, StringComparison.Ordinal))
            {
                matches.Add(row);
            }
        }

        if (matches.Count == 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"No DataGrid row matched columnKey '{columnKey}' value '{value}'.");
        }

        if (matches.Count > 1)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementAmbiguous,
                $"Multiple DataGrid rows matched columnKey '{columnKey}' value '{value}' ({matches.Count})."
            );
        }

        var matchRow = matches[0];
        _ = WpfElementScroller.ScrollListItem(dataGrid, matchRow);
        var matchItem = dataGrid.Items[matchRow]!;
        dataGrid.ScrollIntoView(matchItem);
        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        // SelectedItems can only be mutated when SelectionMode is Extended.
        ClearDataGridSelection(dataGrid);
        dataGrid.SelectedItem = matchItem;
        dataGrid.SelectedIndex = matchRow;
        WpfDispatch.Idle(dataGrid);
    }

    private void ClickColumnHeaderOnUiThread(ElementSelector selector, string columnKey)
    {
        var dataGrid = ResolveActionableDataGrid(selector);
        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column: null, columnKey);
        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        var column = dataGrid.Columns[columnIndex];
        if (!column.CanUserSort || !dataGrid.CanUserSortColumns)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Column '{columnKey}' is not user-sortable.");
        }

        if (string.IsNullOrEmpty(column.SortMemberPath))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Column '{columnKey}' has no SortMemberPath; cannot clickColumnHeader-sort."
            );
        }

        var view =
            (dataGrid.ItemsSource is null ? dataGrid.Items : CollectionViewSource.GetDefaultView(dataGrid.ItemsSource))
            ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, "DataGrid has no ICollectionView for sorting.");

        // Read existing direction from the column or its SortDescription so we never double-toggle.
        var currentDirection = column.SortDirection;
        if (currentDirection is null)
        {
            foreach (var description in view.SortDescriptions)
            {
                if (string.Equals(description.PropertyName, column.SortMemberPath, StringComparison.Ordinal))
                {
                    currentDirection = description.Direction;
                    break;
                }
            }
        }

        // Emulate column-header click sort cycle: none → Asc → Desc → none.
        ListSortDirection? nextDirection = currentDirection switch
        {
            ListSortDirection.Ascending => ListSortDirection.Descending,
            ListSortDirection.Descending => null,
            _ => ListSortDirection.Ascending,
        };

        column.SortDirection = nextDirection;

        foreach (var other in dataGrid.Columns)
        {
            if (!ReferenceEquals(other, column))
            {
                other.SortDirection = null;
            }
        }

        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            if (nextDirection is { } direction)
            {
                view.SortDescriptions.Add(new SortDescription(column.SortMemberPath, direction));
            }
        }

        // Do not raise DataGridColumnHeader ClickEvent here: WPF DataGrid.PerformSort would toggle SortDirection a second time.
        WpfDispatch.Idle(dataGrid);
    }

    private void AddRowOnUiThread(ElementSelector selector)
    {
        var dataGrid = ResolveActionableDataGrid(selector);
        if (dataGrid.IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "DataGrid is read-only; cannot addRow.");
        }

        if (!dataGrid.CanUserAddRows)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "DataGrid CanUserAddRows is false; cannot addRow.");
        }

        if (dataGrid.ItemsSource is IEditableCollectionView editable)
        {
            var added = editable.AddNew();
            editable.CommitNew();
            if (added is not null)
            {
                dataGrid.SelectedItem = added;
                dataGrid.ScrollIntoView(added);
            }

            WpfDispatch.Idle(dataGrid);
            return;
        }

        if (dataGrid.ItemsSource is IList list && !list.IsFixedSize && !list.IsReadOnly)
        {
            Type? itemType = null;
            if (dataGrid.ItemsSource is IEnumerable enumerable)
            {
                foreach (var existing in enumerable)
                {
                    itemType = existing?.GetType();
                    if (itemType is not null)
                    {
                        break;
                    }
                }
            }

            itemType ??= list.GetType().IsGenericType ? list.GetType().GetGenericArguments()[0] : null;

            if (itemType is null || itemType == typeof(object))
            {
                throw new ElementActionException(GraftErrorCodes.ActionFailed, "addRow could not infer item type for ItemsSource.");
            }

            var instance =
                Activator.CreateInstance(itemType)
                ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Failed to create instance of '{itemType.Name}' for addRow.");
            list.Add(instance);
            dataGrid.SelectedItem = instance;
            dataGrid.ScrollIntoView(instance);
            WpfDispatch.Idle(dataGrid);
            return;
        }

        throw new ElementActionException(GraftErrorCodes.ActionFailed, "addRow requires IEditableCollectionView or mutable IList ItemsSource.");
    }

    private void DeleteSelectedRowsOnUiThread(ElementSelector selector)
    {
        var dataGrid = ResolveActionableDataGrid(selector);
        if (dataGrid.IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "DataGrid is read-only; cannot deleteSelectedRows.");
        }

        if (!dataGrid.CanUserDeleteRows)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "DataGrid CanUserDeleteRows is false; cannot deleteSelectedRows.");
        }

        var selected = dataGrid.SelectedItems.Cast<object>().ToList();
        if (selected.Count == 0 && dataGrid.SelectedItem is { } single)
        {
            selected.Add(single);
        }

        var hadSelection = selected.Count > 0;
        selected.RemoveAll(static item => ReferenceEquals(item, CollectionView.NewItemPlaceholder));
        if (selected.Count == 0)
        {
            if (hadSelection)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    "deleteSelectedRows cannot delete CollectionView.NewItemPlaceholder."
                );
            }

            throw new ElementActionException(GraftErrorCodes.ActionFailed, "deleteSelectedRows requires at least one selected row.");
        }

        RemoveSelectedItems(dataGrid.ItemsSource, selected);

        ClearDataGridSelection(dataGrid);
        dataGrid.SelectedItem = null;
        WpfDispatch.Idle(dataGrid);
    }

    private static void RemoveSelectedItems(IEnumerable? itemsSource, List<object> selected)
    {
        if (itemsSource is IEditableCollectionView editable)
        {
            if (!editable.CanRemove)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    "deleteSelectedRows requires a removable IEditableCollectionView or mutable IList ItemsSource."
                );
            }

            foreach (var item in selected)
            {
                if (!ReferenceEquals(item, CollectionView.NewItemPlaceholder))
                {
                    editable.Remove(item);
                }
            }

            return;
        }

        if (itemsSource is ICollectionView collectionView && collectionView.SourceCollection is IList sourceList)
        {
            RemoveFromMutableList(sourceList, selected);
            return;
        }

        if (itemsSource is IList list)
        {
            RemoveFromMutableList(list, selected);
            return;
        }

        throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            "deleteSelectedRows requires an IEditableCollectionView, ICollectionView over a mutable IList, or mutable IList ItemsSource."
        );
    }

    private static void RemoveFromMutableList(IList list, List<object> selected)
    {
        if (list.IsFixedSize || list.IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "deleteSelectedRows requires a mutable IList ItemsSource.");
        }

        foreach (var item in selected)
        {
            if (!ReferenceEquals(item, CollectionView.NewItemPlaceholder))
            {
                list.Remove(item);
            }
        }
    }

    /// <summary>
    /// Clears row selection without throwing on <see cref="DataGridSelectionMode.Single"/>
    /// (WPF forbids mutating <c>DataGrid.SelectedItems</c> in Single mode).
    /// </summary>
    private static void ClearDataGridSelection(DataGrid dataGrid)
    {
        if (dataGrid.SelectionMode == DataGridSelectionMode.Extended)
        {
            dataGrid.SelectedItems.Clear();
        }
        else
        {
            dataGrid.SelectedItem = null;
        }
    }

    private DataGrid ResolveActionableDataGrid(ElementSelector selector)
    {
        var (dataGrid, _) = WpfElementResolve.Resolve<DataGrid>(_resolver, selector, "DataGrid operation requires a DataGrid");
        WpfElementResolve.RequireActionable(dataGrid, selector.AutomationId ?? string.Empty, "DataGrid");
        return dataGrid;
    }

    private static string ReadCellDisplayText(DataGridColumn column, FrameworkElement content) =>
        column switch
        {
            DataGridCheckBoxColumn => WpfDataGridCells.ReadCheckBoxText(content),
            DataGridComboBoxColumn => WpfDataGridCells.ReadComboBoxText(content),
            DataGridHyperlinkColumn => WpfDataGridCells.ReadHyperlinkText(content),
            DataGridTemplateColumn => WpfDataGridCells.ReadTemplateText(content),
            _ => WpfDataGridCells.ReadDisplayText(content),
        };

    private static T InvokeOnUi<T>(Func<T> action) =>
        WpfDispatch.InvokeOnUi(action, "WPF Application.Current is not available; cannot operate DataGrid.");
}
