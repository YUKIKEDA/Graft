using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards DataGrid sort/delete, non-string headers, ListView GridView cells, and ComboBox single-open key selection.
/// </summary>
internal static class WpfDataGridListViewComboBoxTests
{
    /// <summary>
    /// Runs DataGrid, ListView, and ComboBox checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var gridOp = Agent.Backend?.DataGridOperator ?? throw new InvalidOperationException("DataGrid operator was not registered.");
        var cellAccessor = Agent.Backend?.ElementCellAccessor ?? throw new InvalidOperationException("Cell accessor was not registered.");
        var chooser = Agent.Backend?.ElementChooser ?? throw new InvalidOperationException("Element chooser was not registered.");

        ExerciseDataGridSortHeadersAndCollectionViewDelete(panel, window, gridOp);
        ExerciseListViewGridViewCells(panel, window, cellAccessor);
        ExerciseComboBoxSingleDropDownOpen(panel, window, chooser);
    }

    private static void ExerciseDataGridSortHeadersAndCollectionViewDelete(
        StackPanel panel,
        Window window,
        Graft.Instrumentation.Actions.IDataGridOperator gridOp
    )
    {
        var items = new ObservableCollection<GridRow> { new("Bob", 2), new("Ada", 1), new("Cyd", 3) };
        var view = CollectionViewSource.GetDefaultView(items);
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            ItemsSource = view,
            Height = 120,
        };
        AutomationProperties.SetAutomationId(grid, "SortDeleteGrid");

        var nameColumn = new DataGridTextColumn
        {
            Header = new TextBlock { Text = "Name" },
            SortMemberPath = nameof(GridRow.Name),
            Binding = new Binding(nameof(GridRow.Name)),
        };

        var headerFactory = new FrameworkElementFactory(typeof(TextBlock));
        headerFactory.SetValue(TextBlock.TextProperty, "Score");
        var scoreColumn = new DataGridTextColumn
        {
            Header = new HeaderVm("Unused"),
            HeaderTemplate = new DataTemplate { VisualTree = headerFactory },
            SortMemberPath = nameof(GridRow.Score),
            Binding = new Binding(nameof(GridRow.Score)),
        };

        grid.Columns.Add(nameColumn);
        grid.Columns.Add(scoreColumn);
        panel.Children.Add(grid);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "SortDeleteGrid" };

        gridOp.ClickColumnHeader(selector, "Name");
        Assert.Equal(ListSortDirection.Ascending, nameColumn.SortDirection);
        Assert.Single(view.SortDescriptions);
        Assert.Equal(ListSortDirection.Ascending, view.SortDescriptions[0].Direction);

        gridOp.ClickColumnHeader(selector, "Name");
        Assert.Equal(ListSortDirection.Descending, nameColumn.SortDirection);
        Assert.Single(view.SortDescriptions);
        Assert.Equal(ListSortDirection.Descending, view.SortDescriptions[0].Direction);

        gridOp.ClickColumnHeader(selector, "Name");
        Assert.Null(nameColumn.SortDirection);
        Assert.Empty(view.SortDescriptions);

        // Pre-sort via ICollectionView without setting column.SortDirection.
        view.SortDescriptions.Add(new SortDescription(nameof(GridRow.Score), ListSortDirection.Ascending));
        gridOp.ClickColumnHeader(selector, "Score");
        Assert.Equal(ListSortDirection.Descending, scoreColumn.SortDirection);
        Assert.Single(view.SortDescriptions);
        Assert.Equal(ListSortDirection.Descending, view.SortDescriptions[0].Direction);

        grid.SelectedItem = items[1];
        gridOp.DeleteSelectedRows(selector);
        Assert.Equal(2, items.Count);
        Assert.DoesNotContain(items, row => row.Name == "Ada");
    }

    private static void ExerciseListViewGridViewCells(
        StackPanel panel,
        Window window,
        Graft.Instrumentation.Actions.IElementCellAccessor cellAccessor
    )
    {
        var gridView = new GridView();
        var col0Factory = new FrameworkElementFactory(typeof(StackPanel));
        var firstText = new FrameworkElementFactory(typeof(TextBlock));
        firstText.SetValue(TextBlock.TextProperty, "Prefix");
        var secondText = new FrameworkElementFactory(typeof(TextBlock));
        secondText.SetBinding(TextBlock.TextProperty, new Binding(nameof(GridRow.Name)));
        col0Factory.AppendChild(firstText);
        col0Factory.AppendChild(secondText);

        gridView.Columns.Add(
            new GridViewColumn
            {
                Header = new TextBlock { Text = "Title" },
                CellTemplate = new DataTemplate { VisualTree = col0Factory },
            }
        );

        var col1Factory = new FrameworkElementFactory(typeof(TextBlock));
        col1Factory.SetBinding(TextBlock.TextProperty, new Binding(nameof(GridRow.Score)));
        gridView.Columns.Add(
            new GridViewColumn
            {
                Header = "Points",
                CellTemplate = new DataTemplate { VisualTree = col1Factory },
            }
        );

        var listView = new ListView
        {
            View = gridView,
            ItemsSource = new[] { new GridRow("Alpha", 42) },
            Height = 80,
        };
        AutomationProperties.SetAutomationId(listView, "TemplateListView");
        panel.Children.Add(listView);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "TemplateListView" };
        Assert.Equal("Prefix", cellAccessor.GetCellText(selector, 0, null, "Title"));
        Assert.Equal("42", cellAccessor.GetCellText(selector, 0, null, "Points"));
    }

    private static void ExerciseComboBoxSingleDropDownOpen(StackPanel panel, Window window, Graft.Instrumentation.Actions.IElementChooser chooser)
    {
        var combo = new ComboBox { ItemsSource = Enumerable.Range(0, 20).Select(i => $"Item-{i}").ToList(), Height = 28 };
        AutomationProperties.SetAutomationId(combo, "SingleOpenCombo");
        var openCount = 0;
        combo.DropDownOpened += (_, _) => openCount++;

        panel.Children.Add(combo);
        window.UpdateLayout();

        chooser.Select(new ElementSelector { AutomationId = "SingleOpenCombo" }, "Item-17");
        Assert.Equal("Item-17", combo.SelectedItem);
        Assert.Equal(1, openCount);
        Assert.False(combo.IsDropDownOpen);
    }

    private sealed record GridRow(string Name, int Score);

    private sealed record HeaderVm(string Name);
}
