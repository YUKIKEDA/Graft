using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Shared DataGrid column, row, and cell-text helpers.
/// </summary>
internal static class WpfDataGridCells
{
    /// <summary>
    /// Returns the column index named by exactly one of <paramref name="column"/> or <paramref name="columnKey"/>.
    /// </summary>
    /// <param name="dataGrid">Target grid.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using a header.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using an index.</param>
    /// <returns>The column index.</returns>
    /// <exception cref="ElementActionException">The column arguments are invalid, or the column was not found.</exception>
    internal static int ResolveColumnIndex(DataGrid dataGrid, int? column, string? columnKey) =>
        ResolveColumnIndexCore(dataGrid.Columns.Count, column, columnKey, i => GetColumnHeaderText(dataGrid, dataGrid.Columns[i]), "DataGrid");

    /// <summary>
    /// Returns the GridView column index named by exactly one of <paramref name="column"/> or <paramref name="columnKey"/>.
    /// </summary>
    /// <param name="listView">Owning list view.</param>
    /// <param name="gridView">Target grid view.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using a header.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using an index.</param>
    /// <returns>The column index.</returns>
    /// <exception cref="ElementActionException">The column arguments are invalid, or the column was not found.</exception>
    internal static int ResolveGridViewColumnIndex(ListView listView, GridView gridView, int? column, string? columnKey) =>
        ResolveColumnIndexCore(
            gridView.Columns.Count,
            column,
            columnKey,
            i => GetGridViewColumnHeaderText(listView, gridView.Columns[i]),
            "GridView"
        );

    /// <summary>
    /// Throws when <paramref name="row"/> is outside the items control's items.
    /// </summary>
    /// <param name="itemsControl">Target items control.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <exception cref="ElementActionException">The row index is invalid or out of range.</exception>
    internal static void EnsureItemsIndex(ItemsControl itemsControl, int row)
    {
        if (row < 0)
        {
            throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "params.row must be >= 0.");
        }

        if (row >= itemsControl.Items.Count)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"Row index {row} is out of range (count={itemsControl.Items.Count}).");
        }
    }

    /// <summary>
    /// Throws when <paramref name="row"/> is outside the grid's items.
    /// </summary>
    /// <param name="dataGrid">Target grid.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <exception cref="ElementActionException">The row index is invalid or out of range.</exception>
    internal static void EnsureRowIndex(DataGrid dataGrid, int row)
    {
        EnsureItemsIndex(dataGrid, row);
        if (ReferenceEquals(dataGrid.Items[row], CollectionView.NewItemPlaceholder))
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Row index {row} targets CollectionView.NewItemPlaceholder.");
        }
    }

    /// <summary>
    /// Returns the realized row container at <paramref name="row"/>.
    /// </summary>
    /// <param name="dataGrid">Target grid.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <returns>The row container.</returns>
    /// <exception cref="ElementActionException">The row container was not realized.</exception>
    internal static DataGridRow RequireRow(DataGrid dataGrid, int row)
    {
        if (dataGrid.ItemContainerGenerator.ContainerFromIndex(row) is not DataGridRow rowContainer)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Failed to realize DataGrid row at index {row}.");
        }

        return rowContainer;
    }

    /// <summary>
    /// Returns the header text for a <see cref="DataGridColumn"/>, inspecting its realized header element when templated.
    /// </summary>
    /// <param name="dataGrid">Owning grid.</param>
    /// <param name="column">Target column.</param>
    /// <returns>The resolved header text.</returns>
    internal static string GetColumnHeaderText(DataGrid dataGrid, DataGridColumn column)
    {
        if (column.Header is string text)
        {
            return text;
        }

        if (column.HeaderTemplate is not null || (column.Header is not null and not FrameworkElement))
        {
            var headerElement = WpfVisualTree
                .FindVisualChildren<DataGridColumnHeader>(dataGrid)
                .FirstOrDefault(h => ReferenceEquals(h.Column, column));
            if (headerElement is not null)
            {
                var rendered = ReadHeaderElementText(headerElement);
                if (!string.IsNullOrEmpty(rendered))
                {
                    return rendered;
                }
            }
        }

        return FormatHeader(column.Header);
    }

    /// <summary>
    /// Returns the header text for a <see cref="GridViewColumn"/>, inspecting its realized header element when templated.
    /// </summary>
    /// <param name="listView">Owning list view.</param>
    /// <param name="column">Target column.</param>
    /// <returns>The resolved header text.</returns>
    internal static string GetGridViewColumnHeaderText(ListView listView, GridViewColumn column)
    {
        if (column.Header is string text)
        {
            return text;
        }

        if (column.HeaderTemplate is not null || (column.Header is not null and not FrameworkElement))
        {
            var headerElement = WpfVisualTree
                .FindVisualChildren<GridViewColumnHeader>(listView)
                .FirstOrDefault(h => ReferenceEquals(h.Column, column));
            if (headerElement is not null)
            {
                var rendered = ReadHeaderElementText(headerElement);
                if (!string.IsNullOrEmpty(rendered))
                {
                    return rendered;
                }
            }
        }

        return FormatHeader(column.Header);
    }

    /// <summary>
    /// Returns the header text used to match a column key.
    /// </summary>
    /// <param name="header">Column header value.</param>
    /// <returns>The header string. An empty string when <paramref name="header"/> is <see langword="null"/>.</returns>
    internal static string FormatHeader(object? header) =>
        header switch
        {
            null => string.Empty,
            string text => text,
            TextBlock textBlock => textBlock.Text ?? string.Empty,
            TextBox textBox => textBox.Text ?? string.Empty,
            ContentControl contentControl => ReadHeaderElementText(contentControl),
            Panel panel => ReadPanelHeaderText(panel),
            FrameworkElement element => ReadDisplayText(element),
            _ => Convert.ToString(header, CultureInfo.InvariantCulture) ?? string.Empty,
        };

    /// <summary>
    /// Returns the display text of a realized DataGrid cell according to its <see cref="DataGridColumn"/> subtype.
    /// </summary>
    /// <param name="column">Target DataGrid column.</param>
    /// <param name="content">Realized cell content element.</param>
    /// <param name="columnIndex">Optional zero-based column index used in unsupported-column error messages.</param>
    /// <returns>The cell display text.</returns>
    /// <exception cref="ElementActionException">The column subtype is unsupported.</exception>
    internal static string ReadCellDisplayText(DataGridColumn column, FrameworkElement content, int? columnIndex = null) =>
        column switch
        {
            DataGridTextColumn => ReadDisplayText(content),
            DataGridCheckBoxColumn => ReadCheckBoxText(content),
            DataGridComboBoxColumn => ReadComboBoxText(content),
            DataGridHyperlinkColumn => ReadHyperlinkText(content),
            DataGridTemplateColumn => ReadTemplateText(content),
            _ => throw new ElementActionException(GraftErrorCodes.ActionFailed, FormatUnsupportedColumnMessage(column, columnIndex)),
        };

    /// <summary>
    /// Scans all non-placeholder rows of <paramref name="dataGrid"/> (realizing virtualized rows as needed)
    /// and returns the unique row index whose cell at <paramref name="columnKey"/> matches <paramref name="value"/>.
    /// </summary>
    /// <param name="dataGrid">Target DataGrid.</param>
    /// <param name="columnKey">Column Header string to inspect.</param>
    /// <param name="value">Cell display text to match.</param>
    /// <param name="matchMode">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> or <see cref="DataGridRowMatchModes.Contains"/>).</param>
    /// <returns>The unique matched zero-based row index.</returns>
    /// <exception cref="ElementActionException">
    /// <c>selector.invalid</c> for invalid match arguments, <c>element.notFound</c> on 0 matches or missing column,
    /// <c>element.ambiguous</c> on 2 or more matches, or <c>action.failed</c> on unsupported column subtypes.
    /// </exception>
    internal static int ResolveRowByCondition(DataGrid dataGrid, string columnKey, string value, string matchMode)
    {
        ArgumentNullException.ThrowIfNull(dataGrid);
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "columnKey must be a non-empty string.");
        }

        ArgumentNullException.ThrowIfNull(value);
        if (!DataGridRowMatchModes.IsValid(matchMode))
        {
            throw new ElementActionException(
                GraftErrorCodes.SelectorInvalid,
                $"match must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'."
            );
        }

        var isContains = string.Equals(matchMode, DataGridRowMatchModes.Contains, StringComparison.Ordinal);
        if (isContains && value.Length == 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.SelectorInvalid,
                $"value must be non-empty when match is '{DataGridRowMatchModes.Contains}'."
            );
        }

        var matchColumnIndex = ResolveColumnIndex(dataGrid, column: null, columnKey);
        var matchColumn = dataGrid.Columns[matchColumnIndex];
        var matches = new List<int>();

        for (var row = 0; row < dataGrid.Items.Count; row++)
        {
            if (ReferenceEquals(dataGrid.Items[row], CollectionView.NewItemPlaceholder))
            {
                continue;
            }

            _ = WpfElementScroller.ScrollListItem(dataGrid, row);
            dataGrid.ScrollIntoView(dataGrid.Items[row], matchColumn);
            dataGrid.UpdateLayout();
            WpfDispatch.Idle(dataGrid);

            var rowContainer = RequireRow(dataGrid, row);
            var content = matchColumn.GetCellContent(rowContainer);
            if (content is null)
            {
                continue;
            }

            var text = ReadCellDisplayText(matchColumn, content, matchColumnIndex);
            var matched = isContains ? text.Contains(value, StringComparison.Ordinal) : string.Equals(text, value, StringComparison.Ordinal);
            if (matched)
            {
                matches.Add(row);
            }
        }

        if (matches.Count == 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotFound,
                $"No DataGrid row matched columnKey '{columnKey}' ({matchMode}) value '{value}'."
            );
        }

        if (matches.Count > 1)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementAmbiguous,
                $"Multiple DataGrid rows matched columnKey '{columnKey}' ({matchMode}) value '{value}' ({matches.Count})."
            );
        }

        return matches[0];
    }

    /// <summary>
    /// Returns the text shown in a text cell.
    /// </summary>
    /// <param name="content">Cell content element.</param>
    /// <returns>The display text.</returns>
    internal static string ReadDisplayText(FrameworkElement content) =>
        content switch
        {
            TextBlock textBlock => textBlock.Text ?? string.Empty,
            TextBox textBox => textBox.Text ?? string.Empty,
            _ => WpfVisualTree.FindVisualChild<TextBlock>(content)?.Text
                ?? WpfVisualTree.FindVisualChild<TextBox>(content)?.Text
                ?? content.ToString()
                ?? string.Empty,
        };

    /// <summary>
    /// Returns <c>True</c>, <c>False</c>, or <c>Indeterminate</c> for a check-box cell.
    /// </summary>
    /// <param name="content">Cell content element.</param>
    /// <returns><c>True</c> when checked, <c>False</c> when unchecked, or <c>Indeterminate</c> when <see langword="null"/>.</returns>
    /// <exception cref="ElementActionException">The cell has no check box.</exception>
    internal static string ReadCheckBoxText(FrameworkElement content)
    {
        var checkBox = content as CheckBox ?? WpfVisualTree.FindVisualChild<CheckBox>(content);
        if (checkBox is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Failed to read CheckBox cell content.");
        }

        return FormatCheckBoxState(checkBox.IsChecked);
    }

    /// <summary>
    /// Formats a nullable check-box state for the Graft protocol.
    /// </summary>
    /// <param name="isChecked">Check-box state.</param>
    /// <returns><c>True</c>, <c>False</c>, or <c>Indeterminate</c>.</returns>
    internal static string FormatCheckBoxState(bool? isChecked) =>
        isChecked switch
        {
            true => "True",
            false => "False",
            null => "Indeterminate",
        };

    /// <summary>
    /// Returns the display text of a combo-box cell.
    /// </summary>
    /// <param name="content">Cell content element.</param>
    /// <returns>The selected display text, or an empty string when unset.</returns>
    internal static string ReadComboBoxText(FrameworkElement content)
    {
        var comboBox = content as ComboBox ?? WpfVisualTree.FindVisualChild<ComboBox>(content);
        if (comboBox is null)
        {
            return ReadDisplayText(content);
        }

        if (!string.IsNullOrEmpty(comboBox.Text))
        {
            return comboBox.Text;
        }

        if (comboBox.SelectedItem is null)
        {
            return string.Empty;
        }

        return FormatComboItem(comboBox.SelectedItem, comboBox.DisplayMemberPath);
    }

    /// <summary>
    /// Formats a combo-box item using <paramref name="displayMemberPath"/> when provided.
    /// </summary>
    /// <param name="item">Combo-box item.</param>
    /// <param name="displayMemberPath">Optional property path.</param>
    /// <returns>The display text.</returns>
    internal static string FormatComboItem(object? item, string? displayMemberPath)
    {
        if (item is null)
        {
            return string.Empty;
        }

        if (item is DependencyObject dep)
        {
            var automationName = AutomationProperties.GetName(dep);
            if (!string.IsNullOrEmpty(automationName))
            {
                return automationName;
            }
        }

        if (item is ContentControl contentControl)
        {
            return FormatHeader(contentControl.Content);
        }

        if (item is TextBlock textBlock)
        {
            return textBlock.Text ?? string.Empty;
        }

        if (!string.IsNullOrEmpty(displayMemberPath))
        {
            object? current = item;
            foreach (var segment in displayMemberPath.Split('.'))
            {
                if (current is null)
                {
                    return string.Empty;
                }

                var property = current.GetType().GetProperty(segment);
                if (property is null)
                {
                    break;
                }

                current = property.GetValue(current);
            }

            return Convert.ToString(current, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        return Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    /// <summary>
    /// Returns the display text of a hyperlink cell, reading inline <see cref="Hyperlink"/> runs.
    /// </summary>
    /// <param name="content">Cell content element.</param>
    /// <returns>The hyperlink text.</returns>
    internal static string ReadHyperlinkText(FrameworkElement content)
    {
        var textBlock = content as TextBlock ?? WpfVisualTree.FindVisualChild<TextBlock>(content);
        if (textBlock is null)
        {
            return ReadDisplayText(content);
        }

        var parts = new List<string>();
        CollectInlineText(textBlock.Inlines, parts);
        if (parts.Count > 0)
        {
            return string.Concat(parts);
        }

        return textBlock.Text ?? string.Empty;
    }

    /// <summary>
    /// Returns the text of a template cell, using the check box or combo box when the template has no text block.
    /// </summary>
    /// <param name="content">Cell content element.</param>
    /// <returns>The display text.</returns>
    internal static string ReadTemplateText(FrameworkElement content)
    {
        var checkBox = content as CheckBox ?? WpfVisualTree.FindVisualChild<CheckBox>(content);
        if (checkBox is not null && !HasTextBlockOutside(content, checkBox))
        {
            return FormatCheckBoxState(checkBox.IsChecked);
        }

        var comboBox = content as ComboBox ?? WpfVisualTree.FindVisualChild<ComboBox>(content);
        if (comboBox is not null && !HasTextBlockOutside(content, comboBox))
        {
            return ReadComboBoxText(comboBox);
        }

        return ReadDisplayText(content);
    }

    private static string FormatUnsupportedColumnMessage(DataGridColumn column, int? columnIndex)
    {
        var label = columnIndex is { } idx ? $"Column {idx}" : $"Column '{FormatHeader(column.Header)}'";
        return $"{label} is '{column.GetType().Name}'; only DataGridTextColumn, DataGridCheckBoxColumn, DataGridComboBoxColumn, DataGridHyperlinkColumn, and DataGridTemplateColumn are supported.";
    }

    private static bool HasTextBlockOutside(DependencyObject root, DependencyObject excludedSubtree)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (ReferenceEquals(current, excludedSubtree))
            {
                continue;
            }

            if (current is TextBlock)
            {
                return true;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = childCount - 1; i >= 0; i--)
            {
                stack.Push(VisualTreeHelper.GetChild(current, i));
            }
        }

        return false;
    }

    private static int ResolveColumnIndexCore(int count, int? column, string? columnKey, Func<int, string> getHeader, string controlName)
    {
        var hasColumn = column is not null;
        var hasKey = !string.IsNullOrWhiteSpace(columnKey);
        if (hasColumn == hasKey)
        {
            throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "Exactly one of params.column or params.columnKey is required.");
        }

        if (hasColumn)
        {
            var index = column!.Value;
            if (index < 0)
            {
                throw new ElementActionException(GraftErrorCodes.SelectorInvalid, "params.column must be >= 0.");
            }

            if (index >= count)
            {
                throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"Column index {index} is out of range (count={count}).");
            }

            return index;
        }

        var key = columnKey!.Trim();
        var matches = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (string.Equals(getHeader(i), key, StringComparison.Ordinal))
            {
                matches.Add(i);
            }
        }

        if (matches.Count == 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotFound, $"No {controlName} column Header matched columnKey '{key}'.");
        }

        if (matches.Count > 1)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementAmbiguous,
                $"Multiple {controlName} columns matched columnKey '{key}' ({matches.Count})."
            );
        }

        return matches[0];
    }

    private static void CollectInlineText(InlineCollection inlines, List<string> parts)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run when !string.IsNullOrEmpty(run.Text):
                    parts.Add(run.Text);
                    break;
                case InlineUIContainer container when container.Child is FrameworkElement child:
                    var childText = ReadDisplayText(child);
                    if (!string.IsNullOrEmpty(childText))
                    {
                        parts.Add(childText);
                    }

                    break;
                case Span span:
                    var beforeCount = parts.Count;
                    CollectInlineText(span.Inlines, parts);
                    if (parts.Count == beforeCount && span is Hyperlink { NavigateUri: { } uri })
                    {
                        parts.Add(uri.OriginalString);
                    }

                    break;
            }
        }
    }

    private static string ReadHeaderElementText(ContentControl headerElement)
    {
        if (headerElement.Content is string text)
        {
            return text;
        }

        if (headerElement.Content is FrameworkElement contentElement)
        {
            var contentText = FormatHeader(contentElement);
            if (!string.IsNullOrEmpty(contentText))
            {
                return contentText;
            }
        }

        return WpfVisualTree.FindVisualChild<TextBlock>(headerElement)?.Text
            ?? WpfVisualTree.FindVisualChild<TextBox>(headerElement)?.Text
            ?? FormatHeader(headerElement.Content);
    }

    private static string ReadPanelHeaderText(Panel panel)
    {
        var visualText = WpfVisualTree.FindVisualChild<TextBlock>(panel)?.Text ?? WpfVisualTree.FindVisualChild<TextBox>(panel)?.Text;
        if (!string.IsNullOrEmpty(visualText))
        {
            return visualText;
        }

        foreach (var child in panel.Children)
        {
            var text = FormatHeader(child);
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }
        }

        return string.Empty;
    }
}
