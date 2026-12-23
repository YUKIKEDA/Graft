using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards DataGrid ComboBox/Hyperlink columns, validation diagnostics, SelectionUnit=Cell, ReadOnly, placeholder, and tri-state CheckBox behavior.
/// </summary>
internal static class WpfDataGridColumnsAndGuardsTests
{
    /// <summary>
    /// Runs DataGrid column and guard checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var gridOp = Agent.Backend?.DataGridOperator ?? throw new InvalidOperationException("DataGrid operator was not registered.");
        var cellAccessor = Agent.Backend?.ElementCellAccessor ?? throw new InvalidOperationException("Cell accessor was not registered.");

        ExerciseComboBoxHyperlinkAndTriState(panel, window, cellAccessor);
        ExerciseReadBoundValueEnhancements(panel, window, cellAccessor);
        ExerciseValidationDiagnosticsAndGuards(panel, window, gridOp, cellAccessor);
        ExerciseReadOnlyTemplateEditorGuard(panel, window, cellAccessor);
    }

    private static void ExerciseComboBoxHyperlinkAndTriState(StackPanel panel, Window window, IElementCellAccessor cellAccessor)
    {
        var row = new ColumnRow
        {
            Status = "Open",
            Url = "https://example.com",
            Flag = null,
        };
        var items = new ObservableCollection<ColumnRow> { row };

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            ItemsSource = items,
            Height = 120,
        };
        AutomationProperties.SetAutomationId(grid, "ColumnsGrid");

        grid.Columns.Add(
            new DataGridComboBoxColumn
            {
                Header = "Status",
                ItemsSource = new[] { "Open", "Closed" },
                SelectedItemBinding = new Binding(nameof(ColumnRow.Status)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(
            new DataGridHyperlinkColumn
            {
                Header = "Link",
                Binding = new Binding(nameof(ColumnRow.Url)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(
            new DataGridCheckBoxColumn
            {
                Header = "Flag",
                IsThreeState = true,
                Binding = new Binding(nameof(ColumnRow.Flag)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );

        panel.Children.Add(grid);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "ColumnsGrid" };

        Assert.Equal("Open", cellAccessor.GetCellText(selector, 0, null, "Status"));
        cellAccessor.SetCellValue(selector, 0, null, "Status", "Closed");
        Assert.Equal("Closed", row.Status);

        Assert.Equal("https://example.com", cellAccessor.GetCellText(selector, 0, null, "Link"));
        cellAccessor.SetCellValue(selector, 0, null, "Link", "https://example.org");
        Assert.Equal("https://example.org", row.Url);

        Assert.Equal("Indeterminate", cellAccessor.GetCellText(selector, 0, null, "Flag"));
        cellAccessor.SetCellValue(selector, 0, null, "Flag", "True");
        Assert.True(row.Flag);
        cellAccessor.SetCellValue(selector, 0, null, "Flag", "Indeterminate");
        Assert.Null(row.Flag);

        // Placeholder row is at index 1 when CanUserAddRows = true.
        var placeholder = Assert.Throws<ElementActionException>(() => cellAccessor.GetCellText(selector, 1, null, "Status"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, placeholder.Code);
    }

    private static void ExerciseReadBoundValueEnhancements(StackPanel panel, Window window, IElementCellAccessor cellAccessor)
    {
        var gridView = new GridView();
        gridView.Columns.Add(
            new GridViewColumn
            {
                Header = "Converted",
                DisplayMemberBinding = new Binding(nameof(BoundRow.Amount)) { Converter = new UpperPrefixConverter() },
            }
        );
        gridView.Columns.Add(
            new GridViewColumn
            {
                Header = "Formatted",
                DisplayMemberBinding = new Binding(nameof(BoundRow.Amount)) { StringFormat = "N2" },
            }
        );
        gridView.Columns.Add(new GridViewColumn { Header = "Indexed", DisplayMemberBinding = new Binding("Tags[1]") });

        var listView = new ListView
        {
            View = gridView,
            ItemsSource = new[] { new BoundRow(12.5, ["first", "second"]) },
            Height = 80,
        };
        AutomationProperties.SetAutomationId(listView, "BoundListView");
        panel.Children.Add(listView);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "BoundListView" };
        Assert.Equal("VAL:12.5", cellAccessor.GetCellText(selector, 0, null, "Converted"));
        Assert.Equal("12.50", cellAccessor.GetCellText(selector, 0, null, "Formatted"));
        Assert.Equal("second", cellAccessor.GetCellText(selector, 0, null, "Indexed"));
    }

    private static void ExerciseValidationDiagnosticsAndGuards(
        StackPanel panel,
        Window window,
        IDataGridOperator gridOp,
        IElementCellAccessor cellAccessor
    )
    {
        var items = new ObservableCollection<ValidatedRow> { new() { Name = "Valid" } };
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            SelectionUnit = DataGridSelectionUnit.Cell,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            ItemsSource = items,
            Height = 100,
        };
        AutomationProperties.SetAutomationId(grid, "GuardGrid");
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Name",
                Binding = new Binding(nameof(ValidatedRow.Name)) { ValidatesOnDataErrors = true, UpdateSourceTrigger = UpdateSourceTrigger.Explicit },
            }
        );
        panel.Children.Add(grid);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "GuardGrid" };

        var cellUnitEx = Assert.Throws<ElementActionException>(() => gridOp.SelectRow(selector, "Name", "Valid"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, cellUnitEx.Code);

        var noAdd = Assert.Throws<ElementActionException>(() => gridOp.AddRow(selector));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, noAdd.Code);

        var noDelete = Assert.Throws<ElementActionException>(() => gridOp.DeleteSelectedRows(selector));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, noDelete.Code);

        grid.IsReadOnly = true;
        grid.CanUserAddRows = true;
        grid.CanUserDeleteRows = true;
        var readOnlyAdd = Assert.Throws<ElementActionException>(() => gridOp.AddRow(selector));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, readOnlyAdd.Code);
        var readOnlyDelete = Assert.Throws<ElementActionException>(() => gridOp.DeleteSelectedRows(selector));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, readOnlyDelete.Code);

        grid.IsReadOnly = false;
        var commitFailure = Assert.Throws<ElementActionException>(() => cellAccessor.SetCellValue(selector, 0, null, "Name", "BAD"));
        Assert.Equal(GraftErrorCodes.ActionFailed, commitFailure.Code);
        Assert.Contains("Name cannot be BAD", commitFailure.Message, StringComparison.Ordinal);
        Assert.Equal("Valid", items[0].Name);
        var rowContainer = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.False(rowContainer.IsEditing);
    }

    private static void ExerciseReadOnlyTemplateEditorGuard(StackPanel panel, Window window, IElementCellAccessor cellAccessor)
    {
        var cellTemplateFactory = new FrameworkElementFactory(typeof(TextBox));
        cellTemplateFactory.SetBinding(TextBox.TextProperty, new Binding(nameof(ColumnRow.Status)));
        cellTemplateFactory.SetValue(TextBox.IsReadOnlyProperty, true);

        var editTemplateFactory = new FrameworkElementFactory(typeof(TextBox));
        editTemplateFactory.SetBinding(TextBox.TextProperty, new Binding(nameof(ColumnRow.Status)));
        editTemplateFactory.SetValue(TextBox.IsReadOnlyProperty, true);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            ItemsSource = new ObservableCollection<ColumnRow> { new() { Status = "Locked" } },
            Height = 80,
        };
        AutomationProperties.SetAutomationId(grid, "ReadOnlyTemplateGrid");
        grid.Columns.Add(
            new DataGridTemplateColumn
            {
                Header = "Status",
                CellTemplate = new DataTemplate { VisualTree = cellTemplateFactory },
                CellEditingTemplate = new DataTemplate { VisualTree = editTemplateFactory },
            }
        );

        panel.Children.Add(grid);
        window.UpdateLayout();

        var ex = Assert.Throws<ElementActionException>(() =>
            cellAccessor.SetCellValue(new ElementSelector { AutomationId = "ReadOnlyTemplateGrid" }, 0, null, "Status", "Changed")
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private sealed class ColumnRow
    {
        public string Status { get; set; } = string.Empty;

        public string Url { get; set; } = string.Empty;

        public bool? Flag { get; set; }
    }

    private sealed record BoundRow(double Amount, string[] Tags);

    private sealed class UpperPrefixConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            $"VAL:{System.Convert.ToString(value, culture)}";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    private sealed class ValidatedRow : IDataErrorInfo, IEditableObject
    {
        private string? _backupName;

        public string Name { get; set; } = string.Empty;

        public string Error => string.Empty;

        public string this[string columnName] =>
            columnName == nameof(Name) && string.Equals(Name, "BAD", StringComparison.Ordinal) ? "Name cannot be BAD" : string.Empty;

        public void BeginEdit() => _backupName = Name;

        public void EndEdit() => _backupName = null;

        public void CancelEdit()
        {
            if (_backupName is not null)
            {
                Name = _backupName;
                _backupName = null;
            }
        }
    }
}
