using System.Collections.ObjectModel;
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
/// Guards virtualized DataGrid <c>selectRow.match</c> and <c>rowWhere</c> cell operations, plus <c>ListView</c> rejection.
/// </summary>
internal static class WpfDataGridRowWhereTests
{
    /// <summary>
    /// Runs virtualized DataGrid row-condition checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var gridOp = Agent.Backend?.DataGridOperator ?? throw new InvalidOperationException("DataGrid operator was not registered.");
        var cellAccessor = Agent.Backend?.ElementCellAccessor ?? throw new InvalidOperationException("Cell accessor was not registered.");

        ExerciseVirtualizedDataGridRowWhere(panel, window, gridOp, cellAccessor);
        ExerciseListViewRowWhereRejection(panel, window, cellAccessor);
    }

    private static void ExerciseVirtualizedDataGridRowWhere(
        StackPanel panel,
        Window window,
        IDataGridOperator gridOp,
        IElementCellAccessor cellAccessor
    )
    {
        var items = new ObservableCollection<VirtualizedRow>(
            Enumerable
                .Range(0, 80)
                .Select(i => new VirtualizedRow
                {
                    Code = $"ORD-{i:D3}",
                    Title = $"Order {i:D3} - {(i == 67 ? "NeedleTarget" : "Batch")}",
                    Status = i % 2 == 0 ? "Open" : "Closed",
                    Approved = i % 3 == 0,
                    Link = $"https://example.test/{i:D3}",
                    Tag = $"Tag-{i:D3}",
                })
        );

        var templateFactory = new FrameworkElementFactory(typeof(TextBlock));
        templateFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(VirtualizedRow.Tag)));

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            EnableRowVirtualization = true,
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            ItemsSource = items,
            Height = 120,
            Width = 420,
        };
        VirtualizingPanel.SetIsVirtualizing(grid, true);
        VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
        AutomationProperties.SetAutomationId(grid, "VirtualizedRowWhereGrid");

        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Code",
                Binding = new Binding(nameof(VirtualizedRow.Code)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Title",
                Binding = new Binding(nameof(VirtualizedRow.Title)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(
            new DataGridComboBoxColumn
            {
                Header = "Status",
                ItemsSource = new[] { "Open", "Closed", "Done" },
                SelectedItemBinding = new Binding(nameof(VirtualizedRow.Status)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(
            new DataGridCheckBoxColumn
            {
                Header = "Approved",
                Binding = new Binding(nameof(VirtualizedRow.Approved)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            }
        );
        grid.Columns.Add(new DataGridHyperlinkColumn { Header = "Link", Binding = new Binding(nameof(VirtualizedRow.Link)) });
        grid.Columns.Add(
            new DataGridTemplateColumn
            {
                Header = "Tag",
                CellTemplate = new DataTemplate { VisualTree = templateFactory },
            }
        );

        panel.Children.Add(grid);
        window.UpdateLayout();

        // Confirm off-screen row 67 starts virtualized (unrealized).
        Assert.Null(grid.ItemContainerGenerator.ContainerFromIndex(67));

        var selector = new ElementSelector { AutomationId = "VirtualizedRowWhereGrid" };

        // 1. selectRow with contains finds off-screen row 67 and skips NewItemPlaceholder.
        gridOp.SelectRow(selector, "Title", "NeedleTarget", DataGridRowMatchModes.Contains);
        Assert.Same(items[67], grid.SelectedItem);
        Assert.Equal(67, grid.SelectedIndex);

        // 2. selectRow with exact matches off-screen row 72.
        gridOp.SelectRow(selector, "Code", "ORD-072", DataGridRowMatchModes.Exact);
        Assert.Same(items[72], grid.SelectedItem);

        // 3. GetCellText with rowWhere reads across Text, ComboBox, CheckBox, Hyperlink, and Template columns.
        var byContains = new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "NeedleTarget", DataGridRowMatchModes.Contains);
        Assert.Equal("ORD-067", cellAccessor.GetCellText(selector, byContains, column: 0, columnKey: null));
        Assert.Equal("Closed", cellAccessor.GetCellText(selector, byContains, column: null, columnKey: "Status"));
        Assert.Equal("False", cellAccessor.GetCellText(selector, byContains, column: null, columnKey: "Approved"));
        Assert.Equal("https://example.test/067", cellAccessor.GetCellText(selector, byContains, column: null, columnKey: "Link"));
        Assert.Equal("Tag-067", cellAccessor.GetCellText(selector, byContains, column: null, columnKey: "Tag"));

        // Matching by Template / Hyperlink column values works via shared ReadCellDisplayText.
        var byTemplate = new Graft.Instrumentation.Actions.DataGridRowCondition("Tag", "Tag-075", DataGridRowMatchModes.Exact);
        Assert.Equal("ORD-075", cellAccessor.GetCellText(selector, byTemplate, column: null, columnKey: "Code"));

        // 4. SetCellValue with rowWhere edits off-screen row 67 and commits.
        cellAccessor.SetCellValue(selector, byContains, column: null, columnKey: "Status", "Done");
        Assert.Equal("Done", items[67].Status);
        Assert.Equal("Done", cellAccessor.GetCellText(selector, byContains, column: null, columnKey: "Status"));

        // 5. SelectCell with rowWhere selects off-screen cell.
        gridOp.SelectCell(selector, byContains, column: null, columnKey: "Code");
        Assert.Single(grid.SelectedCells);
        Assert.Same(items[67], grid.SelectedCells[0].Item);
        Assert.Equal("Code", grid.SelectedCells[0].Column.Header);

        // 6. 0 matches -> element.notFound; 2+ matches -> element.ambiguous.
        var notFound = Assert.Throws<ElementActionException>(() =>
            cellAccessor.GetCellText(
                selector,
                new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "NoSuchNeedle", DataGridRowMatchModes.Contains),
                column: null,
                columnKey: "Status"
            )
        );
        Assert.Equal(GraftErrorCodes.ElementNotFound, notFound.Code);

        var ambiguous = Assert.Throws<ElementActionException>(() =>
            cellAccessor.GetCellText(
                selector,
                new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "Batch", DataGridRowMatchModes.Contains),
                column: null,
                columnKey: "Status"
            )
        );
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguous.Code);

        var selectRowAmbiguous = Assert.Throws<ElementActionException>(() =>
            gridOp.SelectRow(selector, "Title", "Batch", DataGridRowMatchModes.Contains)
        );
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, selectRowAmbiguous.Code);
    }

    private static void ExerciseListViewRowWhereRejection(StackPanel panel, Window window, IElementCellAccessor cellAccessor)
    {
        var gridView = new GridView();
        gridView.Columns.Add(new GridViewColumn { Header = "Name", DisplayMemberBinding = new Binding(nameof(VirtualizedRow.Code)) });
        var listView = new ListView
        {
            View = gridView,
            ItemsSource = new[] { new VirtualizedRow { Code = "LV-01" } },
            Height = 60,
        };
        AutomationProperties.SetAutomationId(listView, "RowWhereListView");
        panel.Children.Add(listView);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "RowWhereListView" };
        var condition = new Graft.Instrumentation.Actions.DataGridRowCondition("Name", "LV-01", DataGridRowMatchModes.Exact);

        var getEx = Assert.Throws<ElementActionException>(() => cellAccessor.GetCellText(selector, condition, column: null, columnKey: "Name"));
        Assert.Equal(GraftErrorCodes.ActionFailed, getEx.Code);
        Assert.Equal("rowWhere requires a DataGrid (got ListView).", getEx.Message);

        var setEx = Assert.Throws<ElementActionException>(() =>
            cellAccessor.SetCellValue(selector, condition, column: null, columnKey: "Name", "LV-02")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, setEx.Code);
        Assert.Equal("rowWhere requires a DataGrid (got ListView).", setEx.Message);
    }

    private sealed class VirtualizedRow
    {
        public string Code { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public bool Approved { get; set; }

        public string Link { get; set; } = string.Empty;

        public string Tag { get; set; } = string.Empty;
    }
}
