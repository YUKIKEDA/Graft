using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards hidden/collapsed <see cref="TabItem"/> rejection, virtualized <see cref="ComboBox"/> scrolling, and read-only <c>ValuePattern</c> error details.
/// </summary>
internal static class WpfTabAndComboBoxVirtualizationTests
{
    /// <summary>
    /// Runs TabItem visibility, virtualized ComboBox scrolling, and ValuePattern diagnostic checks on the single WPF <see cref="Application"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var chooser = Agent.Backend?.ElementChooser ?? throw new InvalidOperationException("Element chooser was not registered.");
        var scroller = Agent.Backend?.ElementScroller ?? throw new InvalidOperationException("Element scroller was not registered.");
        var valueSetter = Agent.Backend?.ElementValueSetter ?? throw new InvalidOperationException("Element value setter was not registered.");

        ExerciseTabItemVisibilityGuards(panel, window, chooser);
        ExerciseVirtualizedComboBoxScrollAndSelect(panel, window, scroller, chooser);
        ExerciseReadOnlyValuePatternIncludesAutomationId(panel, window, valueSetter);
    }

    private static void ExerciseTabItemVisibilityGuards(StackPanel panel, Window window, IElementChooser chooser)
    {
        var tab = new TabControl { Height = 80 };
        AutomationProperties.SetAutomationId(tab, "VisibilityTabControl");

        var visibleA = new TabItem { Header = "VisibleA" };
        var hiddenB = new TabItem { Header = "HiddenB", Visibility = Visibility.Hidden };
        var collapsedC = new TabItem { Header = "CollapsedC", Visibility = Visibility.Collapsed };
        var visibleD = new TabItem { Header = "VisibleD" };
        tab.Items.Add(visibleA);
        tab.Items.Add(hiddenB);
        tab.Items.Add(collapsedC);
        tab.Items.Add(visibleD);
        tab.SelectedIndex = 0;

        panel.Children.Add(tab);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "VisibilityTabControl" };

        var hiddenByIndex = Assert.Throws<ElementActionException>(() => chooser.Select(selector, 1));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, hiddenByIndex.Code);
        Assert.Equal(0, tab.SelectedIndex);

        var collapsedByIndex = Assert.Throws<ElementActionException>(() => chooser.Select(selector, 2));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsedByIndex.Code);
        Assert.Equal(0, tab.SelectedIndex);

        var hiddenByKey = Assert.Throws<ElementActionException>(() => chooser.Select(selector, "HiddenB"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, hiddenByKey.Code);
        Assert.Equal(0, tab.SelectedIndex);

        var collapsedByKey = Assert.Throws<ElementActionException>(() => chooser.Select(selector, "CollapsedC"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, collapsedByKey.Code);
        Assert.Equal(0, tab.SelectedIndex);

        chooser.Select(selector, "VisibleD");
        Assert.Equal(3, tab.SelectedIndex);
    }

    private static void ExerciseVirtualizedComboBoxScrollAndSelect(
        StackPanel panel,
        Window window,
        IElementScroller scroller,
        IElementChooser chooser
    )
    {
        var combo = new ComboBox { Height = 28, MaxDropDownHeight = 100 };
        VirtualizingPanel.SetIsVirtualizing(combo, true);
        VirtualizingPanel.SetVirtualizationMode(combo, VirtualizationMode.Recycling);
        combo.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        combo.ItemsSource = Enumerable.Range(0, 120).Select(i => $"Item {i}").ToList();
        AutomationProperties.SetAutomationId(combo, "VirtualizedComboBox");

        panel.Children.Add(combo);
        window.UpdateLayout();

        var selector = new ElementSelector { AutomationId = "VirtualizedComboBox" };
        var identity = scroller.ScrollIntoView(selector, 100);
        Assert.Equal("graft-item-100", identity.AutomationId);

        chooser.Select(selector, "Item 100");
        Assert.Equal(100, combo.SelectedIndex);
    }

    private static void ExerciseReadOnlyValuePatternIncludesAutomationId(StackPanel panel, Window window, IElementValueSetter valueSetter)
    {
        var control = new ReadOnlyValueElement { Width = 40, Height = 20 };
        AutomationProperties.SetAutomationId(control, "ReadOnlyValueId");
        panel.Children.Add(control);
        window.UpdateLayout();

        var ex = Assert.Throws<ElementActionException>(() => valueSetter.SetValue(new ElementSelector { AutomationId = "ReadOnlyValueId" }, "abc"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
        Assert.Contains("ReadOnlyValueId", ex.Message, StringComparison.Ordinal);
    }

    private sealed class ReadOnlyValueElement : FrameworkElement
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ReadOnlyValuePeer(this);
    }

    private sealed class ReadOnlyValuePeer(ReadOnlyValueElement owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        public bool IsReadOnly => true;

        public string Value => string.Empty;

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        public void SetValue(string value) => throw new InvalidOperationException("Should not be called when read-only.");
    }
}
