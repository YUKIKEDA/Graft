using System.Globalization;
using System.Reflection;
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
/// Reads/writes WPF <see cref="DataGrid"/> cells and reads <see cref="ListView"/>/<see cref="GridView"/> cells
/// by row and column index or Header.
/// </summary>
internal sealed class WpfDataGridCellAccessor : IElementCellAccessor
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfDataGridCellAccessor"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfDataGridCellAccessor(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public string GetCellText(ElementSelector selector, int row, int? column, string? columnKey)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return InvokeOnUi(() => GetCellTextOnUiThread(selector, row, column, columnKey));
    }

    /// <inheritdoc />
    public string GetCellText(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(rowWhere);
        return InvokeOnUi(() => GetCellTextByConditionOnUiThread(selector, rowWhere, column, columnKey));
    }

    /// <inheritdoc />
    public void SetCellValue(ElementSelector selector, int row, int? column, string? columnKey, string value)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(value);
        InvokeOnUi(() =>
        {
            SetCellValueOnUiThread(selector, row, column, columnKey, value);
            return 0;
        });
    }

    /// <inheritdoc />
    public void SetCellValue(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey, string value)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(rowWhere);
        ArgumentNullException.ThrowIfNull(value);
        InvokeOnUi(() =>
        {
            SetCellValueByConditionOnUiThread(selector, rowWhere, column, columnKey, value);
            return 0;
        });
    }

    private string GetCellTextOnUiThread(ElementSelector selector, int row, int? column, string? columnKey)
    {
        var host = ResolveCellHost(selector);
        if (host is ListView listView)
        {
            return GetListViewCellText(listView, row, column, columnKey);
        }

        var dataGrid = (DataGrid)host;
        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column, columnKey);
        WpfDataGridCells.EnsureRowIndex(dataGrid, row);
        return GetDataGridCellTextOnUiThread(dataGrid, row, columnIndex);
    }

    private string GetCellTextByConditionOnUiThread(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey)
    {
        var host = ResolveCellHost(selector);
        if (host is ListView)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "rowWhere requires a DataGrid (got ListView).");
        }

        var dataGrid = (DataGrid)host;
        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column, columnKey);
        var row = WpfDataGridCells.ResolveRowByCondition(dataGrid, rowWhere.ColumnKey, rowWhere.Value, rowWhere.MatchMode);
        return GetDataGridCellTextOnUiThread(dataGrid, row, columnIndex);
    }

    private static string GetDataGridCellTextOnUiThread(DataGrid dataGrid, int row, int columnIndex)
    {
        var dataColumn = dataGrid.Columns[columnIndex];
        _ = WpfElementScroller.ScrollListItem(dataGrid, row);
        var rowContainer = WpfDataGridCells.RequireRow(dataGrid, row);
        dataGrid.ScrollIntoView(dataGrid.Items[row], dataColumn);
        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        var content = dataColumn.GetCellContent(rowContainer);
        if (content is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Failed to get cell content at row {row}, column {columnIndex}.");
        }

        return WpfDataGridCells.ReadCellDisplayText(dataColumn, content, columnIndex);
    }

    private static string GetListViewCellText(ListView listView, int row, int? column, string? columnKey)
    {
        if (listView.View is not GridView gridView)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"getCellText for ListView requires a GridView (got {listView.View?.GetType().Name ?? "null"})."
            );
        }

        var columnIndex = WpfDataGridCells.ResolveGridViewColumnIndex(listView, gridView, column, columnKey);
        WpfDataGridCells.EnsureItemsIndex(listView, row);
        _ = WpfElementScroller.ScrollListItem(listView, row);
        listView.UpdateLayout();
        WpfDispatch.Idle(listView);

        var item = listView.Items[row];
        if (item is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"ListView row {row} is null.");
        }

        var gridColumn = gridView.Columns[columnIndex];
        if (gridColumn.DisplayMemberBinding is Binding binding)
        {
            return ReadBoundValue(item, binding);
        }

        if (listView.ItemContainerGenerator.ContainerFromIndex(row) is ListViewItem rowContainer)
        {
            listView.ScrollIntoView(item);
            listView.UpdateLayout();
            WpfDispatch.Idle(listView);

            var rowPresenter = WpfVisualTree.FindVisualChild<GridViewRowPresenter>(rowContainer);
            if (rowPresenter is not null && columnIndex < VisualTreeHelper.GetChildrenCount(rowPresenter))
            {
                if (VisualTreeHelper.GetChild(rowPresenter, columnIndex) is FrameworkElement cellElement)
                {
                    return WpfDataGridCells.ReadTemplateText(cellElement);
                }
            }

            var cells = WpfVisualTree.FindVisualChildren<TextBlock>(rowContainer).ToList();
            if (columnIndex < cells.Count)
            {
                return cells[columnIndex].Text ?? string.Empty;
            }
        }

        throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            $"Failed to read ListView cell at row {row}, column {columnIndex} (need DisplayMemberBinding or realized TextBlock)."
        );
    }

    private static string ReadBoundValue(object item, Binding binding)
    {
        var culture = binding.ConverterCulture ?? CultureInfo.InvariantCulture;
        object? current = item;
        var path = binding.Path?.Path;
        if (!string.IsNullOrEmpty(path) && !string.Equals(path, ".", StringComparison.Ordinal))
        {
            foreach (var segment in path.Split('.'))
            {
                if (current is null)
                {
                    current = null;
                    break;
                }

                current = ResolvePathSegment(current, segment, path);
            }
        }

        if (binding.Converter is not null)
        {
            current = binding.Converter.Convert(current, typeof(string), binding.ConverterParameter, culture);
        }

        if (!string.IsNullOrEmpty(binding.StringFormat))
        {
            var format = binding.StringFormat.Contains("{0", StringComparison.Ordinal) ? binding.StringFormat : $"{{0:{binding.StringFormat}}}";
            return string.Format(culture, format, current);
        }

        return Convert.ToString(current, culture) ?? string.Empty;
    }

    private static object? ResolvePathSegment(object current, string segment, string fullPath)
    {
        var bracketIndex = segment.IndexOf('[');
        if (bracketIndex < 0)
        {
            var property = current.GetType().GetProperty(segment);
            if (property is null)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"ListView binding path '{fullPath}' could not resolve property '{segment}' on {current.GetType().Name}."
                );
            }

            return property.GetValue(current);
        }

        var propertyName = segment[..bracketIndex];
        object? target = current;
        if (!string.IsNullOrEmpty(propertyName))
        {
            var property = current.GetType().GetProperty(propertyName);
            if (property is null)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"ListView binding path '{fullPath}' could not resolve property '{propertyName}' on {current.GetType().Name}."
                );
            }

            target = property.GetValue(current);
            if (target is null)
            {
                return null;
            }
        }

        var position = bracketIndex;
        while (position < segment.Length)
        {
            if (segment[position] != '[')
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"ListView binding path '{fullPath}' has an unexpected token in indexer '{segment}'."
                );
            }

            var closingBracket = segment.IndexOf(']', position + 1);
            if (closingBracket < 0)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"ListView binding path '{fullPath}' has an unclosed indexer '{segment}'."
                );
            }

            var keyText = segment[(position + 1)..closingBracket];
            target = ResolveIndexer(target, keyText, segment, fullPath);
            if (target is null)
            {
                return null;
            }

            position = closingBracket + 1;
        }

        return target;
    }

    private static object? ResolveIndexer(object target, string keyText, string segment, string fullPath)
    {
        if (target is System.Collections.IList list && int.TryParse(keyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intIndex))
        {
            return intIndex >= 0 && intIndex < list.Count ? list[intIndex] : null;
        }

        var intIndexer = target.GetType().GetProperty("Item", [typeof(int)]);
        if (intIndexer is not null && int.TryParse(keyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typedIndex))
        {
            try
            {
                return intIndexer.GetValue(target, [typedIndex]);
            }
            catch (TargetInvocationException ex)
                when (ex.InnerException is KeyNotFoundException or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        var stringIndexer = target.GetType().GetProperty("Item", [typeof(string)]);
        if (stringIndexer is not null)
        {
            try
            {
                return stringIndexer.GetValue(target, [keyText]);
            }
            catch (TargetInvocationException ex)
                when (ex.InnerException is KeyNotFoundException or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        if (target is System.Collections.IDictionary dict)
        {
            return dict.Contains(keyText) ? dict[keyText] : null;
        }

        throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            $"ListView binding path '{fullPath}' could not resolve indexer '{segment}' on {target.GetType().Name}."
        );
    }

    private void SetCellValueOnUiThread(ElementSelector selector, int row, int? column, string? columnKey, string value)
    {
        var host = ResolveCellHost(selector);
        if (host is ListView)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "setCellValue is not supported for ListView/GridView (read-only).");
        }

        var dataGrid = (DataGrid)host;
        WpfElementResolve.RequireActionable(dataGrid, selector.AutomationId ?? string.Empty, "DataGrid");

        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column, columnKey);
        WpfDataGridCells.EnsureRowIndex(dataGrid, row);
        SetDataGridCellValueOnUiThread(dataGrid, row, columnIndex, value);
    }

    private void SetCellValueByConditionOnUiThread(
        ElementSelector selector,
        DataGridRowCondition rowWhere,
        int? column,
        string? columnKey,
        string value
    )
    {
        var host = ResolveCellHost(selector);
        if (host is ListView)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "rowWhere requires a DataGrid (got ListView).");
        }

        var dataGrid = (DataGrid)host;
        WpfElementResolve.RequireActionable(dataGrid, selector.AutomationId ?? string.Empty, "DataGrid");

        var columnIndex = WpfDataGridCells.ResolveColumnIndex(dataGrid, column, columnKey);
        if (dataGrid.IsReadOnly || dataGrid.Columns[columnIndex].IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"DataGrid cell at column {columnIndex} is read-only.");
        }

        var row = WpfDataGridCells.ResolveRowByCondition(dataGrid, rowWhere.ColumnKey, rowWhere.Value, rowWhere.MatchMode);
        SetDataGridCellValueOnUiThread(dataGrid, row, columnIndex, value);
    }

    private static void SetDataGridCellValueOnUiThread(DataGrid dataGrid, int row, int columnIndex, string value)
    {
        var dataColumn = dataGrid.Columns[columnIndex];

        if (dataGrid.IsReadOnly || dataColumn.IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"DataGrid cell at column {columnIndex} is read-only.");
        }

        _ = WpfElementScroller.ScrollListItem(dataGrid, row);
        var item = dataGrid.Items[row]!;
        dataGrid.ScrollIntoView(item, dataColumn);
        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        dataGrid.CurrentCell = new DataGridCellInfo(item, dataColumn);
        if (!dataGrid.BeginEdit())
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"BeginEdit failed at row {row}, column {columnIndex}.");
        }

        dataGrid.UpdateLayout();
        WpfDispatch.Idle(dataGrid);

        try
        {
            var rowContainer = WpfDataGridCells.RequireRow(dataGrid, row);
            var content = dataColumn.GetCellContent(rowContainer);
            switch (dataColumn)
            {
                case DataGridTextColumn:
                case DataGridHyperlinkColumn:
                    SetTextCell(content, value, row, columnIndex);
                    break;
                case DataGridCheckBoxColumn:
                    SetCheckBoxCell(content, value, row, columnIndex);
                    break;
                case DataGridComboBoxColumn comboColumn:
                    SetComboBoxCell(content, comboColumn, value, row, columnIndex);
                    break;
                case DataGridTemplateColumn:
                    SetTemplateCell(content, value, row, columnIndex);
                    break;
                default:
                    throw new ElementActionException(
                        GraftErrorCodes.ActionFailed,
                        $"Column {columnIndex} is '{dataColumn.GetType().Name}'; only DataGridTextColumn, DataGridCheckBoxColumn, DataGridComboBoxColumn, DataGridHyperlinkColumn, and DataGridTemplateColumn are supported."
                    );
            }

            if (!dataGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !dataGrid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                var validationDetails = FormatValidationErrors(rowContainer, content);
                CancelCellAndRowEdit(dataGrid);
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"CommitEdit failed at row {row}, column {columnIndex}{validationDetails}."
                );
            }
        }
        catch
        {
            CancelCellAndRowEdit(dataGrid);
            throw;
        }

        WpfDispatch.Idle(dataGrid);
    }

    private static void SetTextCell(FrameworkElement? content, string value, int row, int columnIndex)
    {
        var textBox = content as TextBox ?? WpfVisualTree.FindVisualChild<TextBox>(content);
        if (textBox is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"No TextBox editor found at row {row}, column {columnIndex}.");
        }

        if (!textBox.IsEnabled || textBox.IsReadOnly)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"TextBox editor at row {row}, column {columnIndex} is not editable."
            );
        }

        if (textBox.MaxLength > 0 && value.Length > textBox.MaxLength)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setCellValue at row {row}, column {columnIndex} exceeds MaxLength {textBox.MaxLength} (got length {value.Length})."
            );
        }

        textBox.Text = value;
        textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private static void SetCheckBoxCell(FrameworkElement? content, string value, int row, int columnIndex)
    {
        if (!TryParseCheckBoxValue(value, out var isChecked))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "setCellValue for CheckBox requires 'True', 'False', or 'Indeterminate'.");
        }

        var checkBox = content as CheckBox ?? WpfVisualTree.FindVisualChild<CheckBox>(content);
        if (checkBox is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"No CheckBox editor found at row {row}, column {columnIndex}.");
        }

        if (!checkBox.IsEnabled)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"CheckBox editor at row {row}, column {columnIndex} is disabled."
            );
        }

        if (isChecked is null && !checkBox.IsThreeState)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setCellValue 'Indeterminate' requires IsThreeState=true on CheckBox at row {row}, column {columnIndex}."
            );
        }

        checkBox.IsChecked = isChecked;
        checkBox.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateSource();
    }

    private static void SetComboBoxCell(FrameworkElement? content, DataGridComboBoxColumn? column, string value, int row, int columnIndex)
    {
        var comboBox = content as ComboBox ?? WpfVisualTree.FindVisualChild<ComboBox>(content);
        if (comboBox is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"No ComboBox editor found at row {row}, column {columnIndex}.");
        }

        if (!comboBox.IsEnabled)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"ComboBox editor at row {row}, column {columnIndex} is disabled."
            );
        }

        var displayMemberPath = !string.IsNullOrEmpty(comboBox.DisplayMemberPath) ? comboBox.DisplayMemberPath : column?.DisplayMemberPath;
        int? matchIndex = null;
        for (var i = 0; i < comboBox.Items.Count; i++)
        {
            var text = WpfDataGridCells.FormatComboItem(comboBox.Items[i], displayMemberPath);
            if (!string.Equals(text, value, StringComparison.Ordinal))
            {
                continue;
            }

            if (matchIndex is not null)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementAmbiguous,
                    $"Multiple ComboBox items matched the requested value at row {row}, column {columnIndex}."
                );
            }

            matchIndex = i;
        }

        if (matchIndex is not null)
        {
            comboBox.SelectedIndex = matchIndex.Value;
            comboBox.GetBindingExpression(Selector.SelectedItemProperty)?.UpdateSource();
            comboBox.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateSource();
            return;
        }

        if (comboBox.IsEditable)
        {
            if (comboBox.IsReadOnly)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Editable ComboBox editor at row {row}, column {columnIndex} is read-only."
                );
            }

            comboBox.Text = value;
            comboBox.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
            return;
        }

        throw new ElementActionException(
            GraftErrorCodes.ElementNotFound,
            $"No ComboBox item matched the requested value at row {row}, column {columnIndex}."
        );
    }

    private static void SetTemplateCell(FrameworkElement? content, string value, int row, int columnIndex)
    {
        // Check ComboBox before TextBox so PART_EditableTextBox inside an editable ComboBox is never misidentified.
        var comboBox = content as ComboBox ?? WpfVisualTree.FindVisualChild<ComboBox>(content);
        if (comboBox is not null)
        {
            SetComboBoxCell(comboBox, column: null, value, row, columnIndex);
            return;
        }

        var checkBox = content as CheckBox ?? WpfVisualTree.FindVisualChild<CheckBox>(content);
        if (checkBox is not null)
        {
            SetCheckBoxCell(checkBox, value, row, columnIndex);
            return;
        }

        var textBox = content as TextBox ?? WpfVisualTree.FindVisualChild<TextBox>(content);
        if (textBox is not null)
        {
            SetTextCell(textBox, value, row, columnIndex);
            return;
        }

        throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            $"Template column at row {row}, column {columnIndex} has no single TextBox/CheckBox/ComboBox editor."
        );
    }

    private static void CancelCellAndRowEdit(DataGrid dataGrid)
    {
        try
        {
            _ = dataGrid.CancelEdit(DataGridEditingUnit.Cell);
        }
        catch
        {
            // Best-effort cell cancel.
        }

        try
        {
            _ = dataGrid.CancelEdit(DataGridEditingUnit.Row);
        }
        catch
        {
            // Best-effort row cancel.
        }
    }

    private static string FormatValidationErrors(DataGridRow rowContainer, FrameworkElement? cellContent)
    {
        var messages = new List<string>();
        CollectValidationErrors(rowContainer, messages);
        if (cellContent is not null)
        {
            CollectValidationErrors(cellContent, messages);
            foreach (var child in WpfVisualTree.FindVisualChildren<FrameworkElement>(cellContent))
            {
                CollectValidationErrors(child, messages);
            }
        }

        foreach (var child in WpfVisualTree.FindVisualChildren<FrameworkElement>(rowContainer))
        {
            CollectValidationErrors(child, messages);
        }

        if (messages.Count == 0)
        {
            return string.Empty;
        }

        return $" (validation errors: {string.Join("; ", messages.Distinct(StringComparer.Ordinal))})";
    }

    private static void CollectValidationErrors(DependencyObject element, List<string> messages)
    {
        if (!Validation.GetHasError(element))
        {
            return;
        }

        foreach (var error in Validation.GetErrors(element))
        {
            var text = error.ErrorContent?.ToString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                messages.Add(text);
            }
        }
    }

    private FrameworkElement ResolveCellHost(ElementSelector selector)
    {
        var resolved = WpfElementResolve.Lookup(_resolver, selector);
        return resolved.Target switch
        {
            DataGrid dataGrid => dataGrid,
            ListView listView => listView,
            _ => throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"getCellText/setCellValue requires a DataGrid or ListView (got {resolved.Target.GetType().Name})."
            ),
        };
    }

    private static bool TryParseCheckBoxValue(string value, out bool? isChecked)
    {
        if (string.Equals(value, "True", StringComparison.Ordinal))
        {
            isChecked = true;
            return true;
        }

        if (string.Equals(value, "False", StringComparison.Ordinal))
        {
            isChecked = false;
            return true;
        }

        if (string.Equals(value, "Indeterminate", StringComparison.Ordinal))
        {
            isChecked = null;
            return true;
        }

        isChecked = null;
        return false;
    }

    private static T InvokeOnUi<T>(Func<T> action) =>
        WpfDispatch.InvokeOnUi(action, "WPF Application.Current is not available; cannot access DataGrid cells.");
}
