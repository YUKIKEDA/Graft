using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <see cref="WpfMenuSelector"/> and <see cref="WpfTreeSelector"/> hardening on the shared WPF window.
/// </summary>
internal static class WpfMenuAndTreeSelectorTests
{
    /// <summary>
    /// Runs menu and tree selector checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var menuSelector = Agent.Backend?.MenuSelector ?? throw new InvalidOperationException("Menu selector was not registered.");
        var treeSelector = Agent.Backend?.TreeSelector ?? throw new InvalidOperationException("Tree selector was not registered.");

        ExerciseMenuRollbackAndDuplicates(panel, window, menuSelector);
        ExerciseMenuLeafIdleFlush(panel, window, menuSelector);
        ExerciseTreeDuplicatesAndVirtualization(panel, window, treeSelector);
    }

    private static void ExerciseMenuRollbackAndDuplicates(StackPanel panel, Window window, Graft.Instrumentation.Actions.IMenuSelector menuSelector)
    {
        var menu = new Menu();
        AutomationProperties.SetAutomationId(menu, "TestMenu");

        var file = new MenuItem { Header = "File" };
        AutomationProperties.SetAutomationId(file, "File");
        var recent = new MenuItem { Header = "Recent" };
        AutomationProperties.SetAutomationId(recent, "Recent");
        var disabledLeaf = new MenuItem { Header = "Disabled", IsEnabled = false };
        AutomationProperties.SetAutomationId(disabledLeaf, "DisabledLeaf");
        var dupA = new MenuItem { Header = "Dup A" };
        AutomationProperties.SetAutomationId(dupA, "DupMenu");
        var dupB = new MenuItem { Header = "Dup B" };
        AutomationProperties.SetAutomationId(dupB, "DupMenu");
        var collapsedLeaf = new MenuItem { Header = "Collapsed", Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(collapsedLeaf, "CollapsedLeaf");

        recent.Items.Add(new MenuItem { Header = "One" });
        file.Items.Add(recent);
        file.Items.Add(disabledLeaf);
        file.Items.Add(dupA);
        file.Items.Add(dupB);
        file.Items.Add(collapsedLeaf);
        menu.Items.Add(file);

        panel.Children.Add(menu);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "TestMenu" };

        var missing = Assert.Throws<ElementResolveException>(() => menuSelector.SelectMenu(selector, "File/Recent/Missing"));
        Assert.Equal(GraftErrorCodes.ElementNotFound, missing.Code);
        Assert.False(recent.IsSubmenuOpen, "Nested submenu should be closed after failure.");
        Assert.False(file.IsSubmenuOpen, "Parent submenu should be closed after failure.");

        var disabled = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            menuSelector.SelectMenu(selector, "File/DisabledLeaf")
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, disabled.Code);
        Assert.False(file.IsSubmenuOpen, "Parent submenu should be closed when leaf is disabled.");

        var ambiguous = Assert.Throws<ElementResolveException>(() => menuSelector.SelectMenu(selector, "File/DupMenu"));
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguous.Code);
        Assert.False(file.IsSubmenuOpen, "Parent submenu should be closed when sibling AutomationIds are duplicated.");

        var collapsed = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            menuSelector.SelectMenu(selector, "File/CollapsedLeaf")
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsed.Code);
        Assert.False(file.IsSubmenuOpen, "Parent submenu should be closed when leaf is collapsed.");
    }

    private static void ExerciseMenuLeafIdleFlush(StackPanel panel, Window window, Graft.Instrumentation.Actions.IMenuSelector menuSelector)
    {
        var menu = new Menu();
        AutomationProperties.SetAutomationId(menu, "IdleMenu");

        var actions = new MenuItem { Header = "Actions" };
        AutomationProperties.SetAutomationId(actions, "Actions");
        var queuedRan = false;
        var run = new MenuItem { Header = "Run" };
        AutomationProperties.SetAutomationId(run, "Run");
        run.Click += (_, _) => _ = run.Dispatcher.BeginInvoke(() => queuedRan = true, DispatcherPriority.Normal);
        actions.Items.Add(run);
        menu.Items.Add(actions);

        panel.Children.Add(menu);
        window.UpdateLayout();

        menuSelector.SelectMenu(new ElementSelector { AutomationId = "IdleMenu" }, "Actions/Run");
        Assert.True(queuedRan, "SelectMenu should pump ContextIdle after invoking a leaf MenuItem.");
    }

    private static void ExerciseTreeDuplicatesAndVirtualization(
        StackPanel panel,
        Window window,
        Graft.Instrumentation.Actions.ITreeSelector treeSelector
    )
    {
        var dupTree = new TreeView { Height = 60 };
        AutomationProperties.SetAutomationId(dupTree, "DupTree");
        var parent = new TreeViewItem { Header = "Root" };
        AutomationProperties.SetAutomationId(parent, "Root");
        var dupA = new TreeViewItem { Header = "A" };
        AutomationProperties.SetAutomationId(dupA, "DupNode");
        var dupB = new TreeViewItem { Header = "B" };
        AutomationProperties.SetAutomationId(dupB, "DupNode");
        parent.Items.Add(dupA);
        parent.Items.Add(dupB);
        dupTree.Items.Add(parent);

        panel.Children.Add(dupTree);
        window.UpdateLayout();

        var ambiguous = Assert.Throws<ElementResolveException>(() =>
            treeSelector.SelectTree(new ElementSelector { AutomationId = "DupTree" }, "Root/DupNode")
        );
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguous.Code);

        var hiddenNode = new TreeViewItem { Header = "Hidden", Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(hiddenNode, "HiddenNode");
        var zeroOpacityNode = new TreeViewItem { Header = "ZeroOpacity", Opacity = 0 };
        AutomationProperties.SetAutomationId(zeroOpacityNode, "ZeroOpacityNode");
        parent.Items.Add(hiddenNode);
        parent.Items.Add(zeroOpacityNode);
        window.UpdateLayout();

        var hiddenEx = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            treeSelector.SelectTree(new ElementSelector { AutomationId = "DupTree" }, "Root/HiddenNode")
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, hiddenEx.Code);

        var opacityEx = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            treeSelector.SelectTree(new ElementSelector { AutomationId = "DupTree" }, "Root/ZeroOpacityNode")
        );
        Assert.Equal(GraftErrorCodes.ElementNotActionable, opacityEx.Code);

        var items = new ObservableCollection<TreeNodeVm>();
        for (var i = 0; i < 80; i++)
        {
            items.Add(new TreeNodeVm($"node-{i}", $"Node {i}"));
        }

        var style = new Style(typeof(TreeViewItem));
        style.Setters.Add(new Setter(AutomationProperties.AutomationIdProperty, new Binding(nameof(TreeNodeVm.Id))));
        style.Setters.Add(new Setter(HeaderedItemsControl.HeaderProperty, new Binding(nameof(TreeNodeVm.Label))));

        var virtualTree = new TreeView
        {
            Height = 80,
            ItemContainerStyle = style,
            ItemsSource = items,
        };
        VirtualizingStackPanel.SetIsVirtualizing(virtualTree, true);
        VirtualizingStackPanel.SetVirtualizationMode(virtualTree, VirtualizationMode.Recycling);
        AutomationProperties.SetAutomationId(virtualTree, "VirtualTree");

        panel.Children.Add(virtualTree);
        window.UpdateLayout();
        virtualTree.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

        Assert.Null(virtualTree.ItemContainerGenerator.ContainerFromIndex(75));

        treeSelector.SelectTree(new ElementSelector { AutomationId = "VirtualTree" }, "node-75");
        var selected = Assert.IsType<TreeNodeVm>(virtualTree.SelectedItem);
        Assert.Equal("node-75", selected.Id);
    }

    private sealed record TreeNodeVm(string Id, string Label);
}
