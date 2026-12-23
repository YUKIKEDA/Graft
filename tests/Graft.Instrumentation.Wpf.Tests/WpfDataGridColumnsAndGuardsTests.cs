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
        ExerciseIssue331DataGridEdgeCases(panel, window, gridOp, cellAccessor);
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
        gridView.Columns.Add(new GridViewColumn { Header = "IntMap", DisplayMemberBinding = new Binding("IntMap[1]") });
        gridView.Columns.Add(new GridViewColumn { Header = "Matrix", DisplayMemberBinding = new Binding("Matrix[0][1]") });
        gridView.Columns.Add(new GridViewColumn { Header = "Self", DisplayMemberBinding = new Binding(".") });
        gridView.Columns.Add(new GridViewColumn { Header = "Missing", DisplayMemberBinding = new Binding("SafeMap[missing]") });

        var listView = new ListView
        {
            View = gridView,
            ItemsSource = new[]
            {
                new BoundRow(
                    12.5,
                    ["first", "second"],
                    new Dictionary<int, string> { [1] = "One" },
                    [
                        ["A0", "A1"],
                    ],
                    new Dictionary<string, string>()
                ),
            },
            Height = 80,
        };
        AutomationProperties.SetAutomationId(listView, "BoundListView");
        panel.Children.Add(listView);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "BoundListView" };
        Assert.Equal("VAL:12.5", cellAccessor.GetCellText(selector, 0, null, "Converted"));
        Assert.Equal("12.50", cellAccessor.GetCellText(selector, 0, null, "Formatted"));
        Assert.Equal("second", cellAccessor.GetCellText(selector, 0, null, "Indexed"));
        Assert.Equal("One", cellAccessor.GetCellText(selector, 0, null, "IntMap"));
        Assert.Equal("A1", cellAccessor.GetCellText(selector, 0, null, "Matrix"));
        Assert.Equal("RowSelf", cellAccessor.GetCellText(selector, 0, null, "Self"));
        Assert.Equal(string.Empty, cellAccessor.GetCellText(selector, 0, null, "Missing"));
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

    private static void ExerciseIssue331DataGridEdgeCases(
        StackPanel panel,
        Window window,
        IDataGridOperator gridOp,
        IElementCellAccessor cellAccessor
    )
    {
        // Editable read-only ComboBox template column selects matching items instead of hitting PART_EditableTextBox.
        DataTemplate CreateComboTemplate(bool isReadOnly, string[] items, bool bindStatus)
        {
            var factory = new FrameworkElementFactory(typeof(ComboBox));
            factory.SetValue(ComboBox.IsEditableProperty, true);
            if (isReadOnly)
            {
                factory.SetValue(ComboBox.IsReadOnlyProperty, true);
            }

            factory.SetValue(ItemsControl.ItemsSourceProperty, items);
            if (bindStatus)
            {
                factory.SetBinding(
                    ComboBox.SelectedItemProperty,
                    new Binding(nameof(ColumnRow.Status)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
                );
            }

            return new DataTemplate { VisualTree = factory };
        }

        var checkFactory = new FrameworkElementFactory(typeof(CheckBox));
        checkFactory.SetValue(ContentControl.ContentProperty, "Enabled");
        checkFactory.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(ColumnRow.Flag)));

        var editStyle = new Style(typeof(TextBox));
        editStyle.Setters.Add(new Setter(TextBox.MaxLengthProperty, 4));

        var rows = new ObservableCollection<ColumnRow>
        {
            new()
            {
                Status = "Alpha",
                Url = "ok",
                Flag = true,
            },
        };
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            CanUserDeleteRows = true,
            ItemsSource = rows,
            Height = 100,
        };
        AutomationProperties.SetAutomationId(grid, "Issue331Grid");
        grid.Columns.Add(
            new DataGridTemplateColumn
            {
                Header = "Combo",
                CellTemplate = CreateComboTemplate(isReadOnly: true, ["Alpha", "Beta"], bindStatus: true),
                CellEditingTemplate = CreateComboTemplate(isReadOnly: true, ["Alpha", "Beta"], bindStatus: true),
            }
        );
        grid.Columns.Add(
            new DataGridTemplateColumn
            {
                Header = "DupCombo",
                CellTemplate = CreateComboTemplate(isReadOnly: false, ["Dup", "Dup"], bindStatus: false),
                CellEditingTemplate = CreateComboTemplate(isReadOnly: false, ["Dup", "Dup"], bindStatus: false),
            }
        );
        grid.Columns.Add(
            new DataGridTemplateColumn
            {
                Header = "CheckLabel",
                CellTemplate = new DataTemplate { VisualTree = checkFactory },
            }
        );
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "ShortText",
                Binding = new Binding(nameof(ColumnRow.Url)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                EditingElementStyle = editStyle,
            }
        );

        panel.Children.Add(grid);
        window.UpdateLayout();
        var selector = new ElementSelector { AutomationId = "Issue331Grid" };

        cellAccessor.SetCellValue(selector, 0, null, "Combo", "Beta");
        Assert.Equal("Beta", rows[0].Status);

        var dupEx = Assert.Throws<ElementActionException>(() => cellAccessor.SetCellValue(selector, 0, null, "DupCombo", "Dup"));
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, dupEx.Code);

        Assert.Equal("True", cellAccessor.GetCellText(selector, 0, null, "CheckLabel"));

        var maxLenEx = Assert.Throws<ElementActionException>(() => cellAccessor.SetCellValue(selector, 0, null, "ShortText", "12345678"));
        Assert.Equal(GraftErrorCodes.ActionFailed, maxLenEx.Code);
        Assert.Equal("ok", rows[0].Url);

        grid.SelectedItem = CollectionView.NewItemPlaceholder;
        var deletePlaceholderEx = Assert.Throws<ElementActionException>(() => gridOp.DeleteSelectedRows(selector));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, deletePlaceholderEx.Code);
        Assert.Single(rows);
    }

    private sealed class ColumnRow
    {
        public string Status { get; set; } = string.Empty;

        public string Url { get; set; } = string.Empty;

        public bool? Flag { get; set; }
    }

    private sealed record BoundRow(
        double Amount,
        string[] Tags,
        Dictionary<int, string> IntMap,
        string[][] Matrix,
        Dictionary<string, string> SafeMap
    )
    {
        public override string ToString() => "RowSelf";
    }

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
