using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards chooser enablement/rollback, toggler RadioButton/tri-state/Command, Hyperlink visibility/handler, WpfGraft lock, leaf expand, and iterative visual walk.
/// </summary>
internal static class WpfControlsHardeningTests
{
    /// <summary>
    /// Runs WPF control hardening checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var chooser = Agent.Backend?.ElementChooser ?? throw new InvalidOperationException("Element chooser was not registered.");
        var toggler = Agent.Backend?.ElementToggler ?? throw new InvalidOperationException("Element toggler was not registered.");
        var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");
        var expander = Agent.Backend?.ElementExpander ?? throw new InvalidOperationException("Element expander was not registered.");

        ExerciseChooserGuardsAndRollback(panel, window, chooser);
        ExerciseTogglerRadioAndTriState(panel, window, toggler);
        ExerciseHyperlinkVisibilityAndHandler(panel, window, invoker);
        ExerciseLeafTreeExpandGuard(panel, window, expander);
        ExerciseIterativeVisualTreePreOrder(panel, window);
        ExerciseConcurrentUseLock();
    }

    private static void ExerciseChooserGuardsAndRollback(StackPanel panel, Window window, IElementChooser chooser)
    {
        var listBox = new ListBox { SelectionMode = SelectionMode.Multiple, Height = 80 };
        AutomationProperties.SetAutomationId(listBox, "ChooserGuardList");
        var item0 = new ListBoxItem { Content = "Zero" };
        var item1 = new ListBoxItem { Content = "One", IsEnabled = false };
        var item2 = new ListBoxItem { Content = "Two" };
        listBox.Items.Add(item0);
        listBox.Items.Add(item1);
        listBox.Items.Add(item2);
        listBox.SelectedItems.Add(item2);

        var cellGrid = new DataGrid { SelectionUnit = DataGridSelectionUnit.Cell, Height = 60 };
        AutomationProperties.SetAutomationId(cellGrid, "ChooserCellGrid");
        cellGrid.ItemsSource = new[] { "Row0" };

        panel.Children.Add(listBox);
        panel.Children.Add(cellGrid);
        window.UpdateLayout();

        var listSelector = new ElementSelector { AutomationId = "ChooserGuardList" };
        var disabledSelect = Assert.Throws<ElementActionException>(() => chooser.Select(listSelector, 1));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, disabledSelect.Code);

        var disabledMany = Assert.Throws<ElementActionException>(() => chooser.SelectMany(listSelector, [0, 1]));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, disabledMany.Code);
        Assert.Single(listBox.SelectedItems);
        Assert.Same(item2, listBox.SelectedItems[0]);

        var cellGridSelect = Assert.Throws<ElementActionException>(() => chooser.Select(new ElementSelector { AutomationId = "ChooserCellGrid" }, 0));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, cellGridSelect.Code);

        var collapsedListItem = new ListBoxItem { Content = "CollapsedItem", Visibility = Visibility.Collapsed };
        listBox.Items.Add(collapsedListItem);
        window.UpdateLayout();
        var collapsedSelect = Assert.Throws<ElementActionException>(() => chooser.Select(listSelector, 3));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsedSelect.Code);
        var collapsedMany = Assert.Throws<ElementActionException>(() => chooser.SelectMany(listSelector, [0, 3]));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsedMany.Code);
        var collapsedKey = Assert.Throws<ElementActionException>(() => chooser.Select(listSelector, "CollapsedItem"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsedKey.Code);

        var placeholderGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            Height = 80,
            ItemsSource = new System.Collections.ObjectModel.ObservableCollection<PlaceholderRow> { new() },
        };
        AutomationProperties.SetAutomationId(placeholderGrid, "ChooserPlaceholderGrid");
        panel.Children.Add(placeholderGrid);
        window.UpdateLayout();
        Assert.Equal(2, placeholderGrid.Items.Count);
        Assert.Same(CollectionView.NewItemPlaceholder, placeholderGrid.Items[1]);
        var placeholderGridSelector = new ElementSelector { AutomationId = "ChooserPlaceholderGrid" };
        var placeholderSingle = Assert.Throws<ElementActionException>(() => chooser.Select(placeholderGridSelector, 1));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, placeholderSingle.Code);
        var placeholderMany = Assert.Throws<ElementActionException>(() => chooser.SelectMany(placeholderGridSelector, [0, 1]));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, placeholderMany.Code);
        Assert.Empty(placeholderGrid.SelectedItems);
    }

    private static void ExerciseTogglerRadioAndTriState(StackPanel panel, Window window, IElementToggler toggler)
    {
        var radioClicks = 0;
        var radioCommands = 0;
        var radio = new RadioButton { Content = "Opt A", Command = new CountingCommand(() => radioCommands++) };
        radio.Click += (_, _) => radioClicks++;
        AutomationProperties.SetAutomationId(radio, "HardeningRadio");

        var checkCommands = 0;
        var check = new CheckBox
        {
            Content = "Tri",
            IsThreeState = true,
            IsChecked = false,
            Command = new CountingCommand(() => checkCommands++),
        };
        AutomationProperties.SetAutomationId(check, "HardeningTriCheck");

        panel.Children.Add(radio);
        panel.Children.Add(check);
        window.UpdateLayout();

        var radioSelector = new ElementSelector { AutomationId = "HardeningRadio" };
        toggler.Toggle(radioSelector);
        Assert.True(radio.IsChecked);
        Assert.Equal(1, radioClicks);
        Assert.Equal(1, radioCommands);

        var checkSelector = new ElementSelector { AutomationId = "HardeningTriCheck" };
        toggler.Toggle(checkSelector);
        Assert.True(check.IsChecked);
        toggler.Toggle(checkSelector);
        Assert.Null(check.IsChecked);
        toggler.Toggle(checkSelector);
        Assert.False(check.IsChecked);
        Assert.Equal(3, checkCommands);

        // OneWay binding must survive ToggleControl, and RoutedCommand must target CommandTarget ?? button.
        var oneWaySource = new OneWayState { Checked = false };
        var oneWayCheck = new CheckBox { Content = "OneWay" };
        AutomationProperties.SetAutomationId(oneWayCheck, "OneWayCheck");
        oneWayCheck.SetBinding(
            ToggleButton.IsCheckedProperty,
            new Binding(nameof(OneWayState.Checked)) { Source = oneWaySource, Mode = BindingMode.OneWay }
        );

        var oneWayRadio = new RadioButton { Content = "OneWayRadio", GroupName = "OneWayGroup" };
        AutomationProperties.SetAutomationId(oneWayRadio, "OneWayRadio");
        oneWayRadio.SetBinding(
            ToggleButton.IsCheckedProperty,
            new Binding(nameof(OneWayState.Checked)) { Source = oneWaySource, Mode = BindingMode.OneWay }
        );

        var routed = new RoutedCommand("HardeningRouted", typeof(WpfControlsHardeningTests));
        var routedCount = 0;
        var routedHost = new StackPanel();
        routedHost.CommandBindings.Add(new CommandBinding(routed, (_, _) => routedCount++, (_, e) => e.CanExecute = true));
        var routedCheck = new CheckBox
        {
            Content = "Routed",
            CommandTarget = routedHost,
            Command = routed,
        };
        AutomationProperties.SetAutomationId(routedCheck, "RoutedCheck");
        routedHost.Children.Add(routedCheck);

        var nonThreeNullCheck = new CheckBox
        {
            Content = "NullNonThree",
            IsThreeState = false,
            IsChecked = null,
        };
        AutomationProperties.SetAutomationId(nonThreeNullCheck, "NullNonThreeCheck");

        panel.Children.Add(oneWayCheck);
        panel.Children.Add(oneWayRadio);
        panel.Children.Add(routedHost);
        panel.Children.Add(nonThreeNullCheck);
        window.UpdateLayout();

        toggler.Toggle(new ElementSelector { AutomationId = "OneWayCheck" });
        Assert.NotNull(BindingOperations.GetBindingExpression(oneWayCheck, ToggleButton.IsCheckedProperty));
        toggler.Toggle(new ElementSelector { AutomationId = "OneWayRadio" });
        Assert.NotNull(BindingOperations.GetBindingExpression(oneWayRadio, ToggleButton.IsCheckedProperty));

        Keyboard.ClearFocus();
        toggler.Toggle(new ElementSelector { AutomationId = "RoutedCheck" });
        Assert.Equal(1, routedCount);

        toggler.Toggle(new ElementSelector { AutomationId = "NullNonThreeCheck" });
        Assert.False(nonThreeNullCheck.IsChecked);
    }

    private static void ExerciseHyperlinkVisibilityAndHandler(StackPanel panel, Window window, IElementInvoker invoker)
    {
        var hiddenLink = new Hyperlink(new Run("HiddenLink"));
        AutomationProperties.SetAutomationId(hiddenLink, "HiddenHyperlink");
        var hiddenHost = new TextBlock { Visibility = Visibility.Collapsed };
        hiddenHost.Inlines.Add(hiddenLink);

        var transparentLink = new Hyperlink(new Run("TransparentLink"));
        AutomationProperties.SetAutomationId(transparentLink, "TransparentHyperlink");
        var transparentHost = new TextBlock { Opacity = 0 };
        transparentHost.Inlines.Add(transparentLink);

        var visibleLink = new Hyperlink(new Run("VisibleLink"));
        AutomationProperties.SetAutomationId(visibleLink, "VisibleHyperlink");
        var visibleHost = new TextBlock();
        visibleHost.Inlines.Add(visibleLink);

        panel.Children.Add(hiddenHost);
        panel.Children.Add(transparentHost);
        panel.Children.Add(visibleHost);
        window.UpdateLayout();

        var hiddenEx = Assert.Throws<ElementActionException>(() => invoker.Invoke(new ElementSelector { AutomationId = "HiddenHyperlink" }));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, hiddenEx.Code);

        var transparentEx = Assert.Throws<ElementActionException>(() =>
            invoker.Invoke(new ElementSelector { AutomationId = "TransparentHyperlink" })
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, transparentEx.Code);

        var detachedLink = new Hyperlink(new Run("DetachedLink"));
        var invokerType = typeof(WpfGraft).Assembly.GetType("Graft.Instrumentation.Wpf.WpfElementInvoker", throwOnError: true)!;
        var targetType = invokerType.GetNestedType("InvokeTarget", System.Reflection.BindingFlags.NonPublic)!;
        var validateTarget = invokerType.GetMethod(
            "ValidateInvokeTarget",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
        )!;
        var detachedTarget = Activator.CreateInstance(targetType, [detachedLink, null, "DetachedHyperlink"])!;
        var detachedTie = Assert.Throws<System.Reflection.TargetInvocationException>(() => validateTarget.Invoke(null, [detachedTarget]));
        var detachedEx = Assert.IsType<ElementActionException>(detachedTie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, detachedEx.Code);

        var handlerInvoked = false;
        WpfControlActions.RegisterInvoke<Hyperlink>(link =>
        {
            if (ReferenceEquals(link, visibleLink))
            {
                handlerInvoked = true;
                return true;
            }

            return false;
        });

        try
        {
            invoker.Invoke(new ElementSelector { AutomationId = "VisibleHyperlink" });
            Assert.True(handlerInvoked);
        }
        finally
        {
            WpfControlActions.Clear();
        }
    }

    private static void ExerciseLeafTreeExpandGuard(StackPanel panel, Window window, IElementExpander expander)
    {
        var tree = new TreeView { Height = 60 };
        var leaf = new TreeViewItem { Header = "Leaf" };
        AutomationProperties.SetAutomationId(leaf, "LeafTreeItem");
        tree.Items.Add(leaf);
        panel.Children.Add(tree);
        window.UpdateLayout();

        var ex = Assert.Throws<ElementActionException>(() => expander.Expand(new ElementSelector { AutomationId = "LeafTreeItem" }));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);

        var collapseEx = Assert.Throws<ElementActionException>(() => expander.Collapse(new ElementSelector { AutomationId = "LeafTreeItem" }));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapseEx.Code);
    }

    private static void ExerciseIterativeVisualTreePreOrder(StackPanel panel, Window window)
    {
        var root = new StackPanel();
        var branchA = new StackPanel();
        var a1 = new TextBlock { Text = "A1" };
        var a2 = new TextBlock { Text = "A2" };
        branchA.Children.Add(a1);
        branchA.Children.Add(a2);

        var branchB = new StackPanel();
        var b1 = new TextBlock { Text = "B1" };
        branchB.Children.Add(b1);

        root.Children.Add(branchA);
        root.Children.Add(branchB);
        panel.Children.Add(root);
        window.UpdateLayout();

        var visualTreeType = typeof(WpfGraft).Assembly.GetType("Graft.Instrumentation.Wpf.WpfVisualTree", throwOnError: true)!;
        var method = visualTreeType
            .GetMethod("FindVisualChildren", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .MakeGenericMethod(typeof(TextBlock));
        var results = (IEnumerable<TextBlock>)method.Invoke(null, [root])!;
        var texts = results.Select(t => t.Text).ToList();
        Assert.Equal(["A1", "A2", "B1"], texts);
    }

    private static void ExerciseConcurrentUseLock()
    {
        var tasks = Enumerable
            .Range(0, 8)
            .Select(_ =>
                Task.Run(() =>
                {
                    WpfGraft.Use();
                    Assert.NotNull(Agent.Backend);
                })
            )
            .ToArray();
        Task.WaitAll(tasks);
        Assert.NotNull(Agent.Backend);
    }

    private sealed class PlaceholderRow
    {
        public string Name { get; set; } = "Row0";
    }

    private sealed class OneWayState
    {
        public bool Checked { get; set; }
    }

    private sealed class CountingCommand(Action onExecute) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => onExecute();
    }
}
