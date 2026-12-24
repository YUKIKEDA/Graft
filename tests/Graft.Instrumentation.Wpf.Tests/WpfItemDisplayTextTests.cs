using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards shared visible display-text resolution across <see cref="ComboBox"/>, <see cref="ListBox"/>,
/// <see cref="ListView"/>, <see cref="TabControl"/>, <see cref="TreeView"/>, headered controls, and <c>getTree</c>.
/// </summary>
public sealed class WpfItemDisplayTextTests
{
    /// <summary>
    /// HasOverriddenToString excludes both object.ToString and ValueType.ToString while accepting explicit overrides, primitives, enums, and records.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Plain class and plain struct without ToString() overrides
    /// - Class, derived class, struct, record, record struct, primitive, enum, and string with ToString() overrides
    ///
    /// Steps:
    /// - Call WpfDisplayText.HasOverriddenToString for each runtime type
    ///
    /// Expected:
    /// - Plain class and plain struct return false; all overridden types, primitives, enums, and records return true
    /// </remarks>
    [Fact]
    public void HasOverriddenToString_ClassAndValueTypeAndOverrides_MatchesDesignPredicate()
    {
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(PlainPoco)));
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(PlainStruct)));
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(object)));
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(ValueType)));

        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(OverriddenPoco)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(DerivedOverriddenPoco)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(OverriddenStruct)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(SampleRecord)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(SampleRecordStruct)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(string)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(int)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(double)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(bool)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(DayOfWeek)));
    }

    /// <summary>
    /// HasOverriddenToString rejects static and non-override instance hiding ToString declarations while keeping inherited overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Class declaring public static new string ToString() without overriding object.ToString
    /// - Class declaring non-override instance public new string ToString() without overriding object.ToString
    /// - Derived class inheriting an overridden ToString() while also declaring public static new string ToString()
    ///
    /// Steps:
    /// - Call WpfDisplayText.HasOverriddenToString for each type
    ///
    /// Expected:
    /// - Static and instance hiding declarations without an override return false
    /// - Derived class with an inherited override and a static ToString() returns true
    /// </remarks>
    [Fact]
    public void HasOverriddenToString_StaticAndInstanceHidingDeclarations_RejectsNonOverrides()
    {
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(StaticHiddenToStringPoco)));
        Assert.False(WpfDisplayText.HasOverriddenToString(typeof(InstanceHiddenToStringPoco)));
        Assert.True(WpfDisplayText.HasOverriddenToString(typeof(DerivedOverriddenWithStaticToStringPoco)));
    }

    /// <summary>
    /// TryResolveDisplayMemberPath resolves dotted properties safely while rejecting missing segments, nulls, indexers, throwing getters, and sentinels.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ViewModels with single, nested, shadowed, indexer, throwing, and null intermediate properties
    /// - WPF sentinel objects (UnsetValue, DisconnectedSource, NewItemPlaceholder)
    ///
    /// Steps:
    /// - Call WpfDisplayText.TryResolveDisplayMemberPath across valid and invalid paths
    ///
    /// Expected:
    /// - Valid single, nested, shadowed, primitive, and enum paths succeed; missing, null, malformed, indexer, throwing, and sentinel inputs return false
    /// </remarks>
    [Fact]
    public void TryResolveDisplayMemberPath_NestedMissingNullIndexerAndShadowedProperties_ResolvesSafely()
    {
        var vm = new ItemVm("Alpha", new ItemMeta("Nested Alpha"), 42, DayOfWeek.Wednesday, new PlainStruct(7));

        Assert.True(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Title", out var title));
        Assert.Equal("Alpha", title);

        Assert.True(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Meta.Label", out var nested));
        Assert.Equal("Nested Alpha", nested);

        Assert.True(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Count", out var count));
        Assert.Equal(42, count);

        Assert.True(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Day", out var day));
        Assert.Equal(DayOfWeek.Wednesday, day);

        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Meta.Missing", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(vm, string.Empty, out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(vm, "   ", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(vm, ".Title", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(vm, "Meta..Label", out _));

        var nullMetaVm = new ItemVm("Beta", null, 1, DayOfWeek.Monday, new PlainStruct(1));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(nullMetaVm, "Meta.Label", out _));

        var shadowed = new DerivedShadowVm();
        Assert.True(WpfDisplayText.TryResolveDisplayMemberPath(shadowed, "Value", out var shadowedValue));
        Assert.Equal("DerivedValue", shadowedValue);

        var indexed = new IndexedAndThrowingVm();
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(indexed, "Item", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(indexed, "Exploding", out _));

        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(DependencyProperty.UnsetValue, "Title", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(BindingOperations.DisconnectedSource, "Title", out _));
        Assert.False(WpfDisplayText.TryResolveDisplayMemberPath(CollectionView.NewItemPlaceholder, "Title", out _));
    }

    /// <summary>
    /// ResolveItemDisplayText handles unrealized null containers, sentinel items, and un-overridden class/struct values without emitting CLR type names.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Unrealized ItemsControl owners with and without DisplayMemberPath on an STA thread
    /// - Plain POCOs, plain structs, overridden classes/structs, DependencyObjects with AutomationProperties.Name, and WPF sentinels
    ///
    /// Steps:
    /// - Call WpfDisplayText.ResolveItemDisplayText and WpfDisplayText.ResolveContainerDisplayText with null containers and sentinel values
    ///
    /// Expected:
    /// - DisplayMemberPath, AutomationProperties.Name, and overridden ToString() resolve cleanly; plain POCOs, plain structs, and sentinels yield empty string
    /// </remarks>
    [StaFact]
    public void ResolveItemDisplayText_NullContainerAndSentinels_FallsBackWithoutClrTypeNames()
    {
        var ownerWithPath = new ListBox { DisplayMemberPath = "Meta.Label" };
        var vm = new ItemVm("Alpha", new ItemMeta("Virtual Label"), 10, DayOfWeek.Friday, new PlainStruct(5));
        Assert.Equal("Virtual Label", WpfDisplayText.ResolveItemDisplayText(ownerWithPath, null, vm));

        var ownerWithStructPath = new ListBox { DisplayMemberPath = "RawStruct" };
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(ownerWithStructPath, null, vm));

        var namedItem = new Border();
        AutomationProperties.SetName(namedItem, "NamedItem");
        Assert.Equal("NamedItem", WpfDisplayText.ResolveItemDisplayText(null, null, namedItem));

        Assert.Equal("OverriddenPocoText", WpfDisplayText.ResolveItemDisplayText(null, null, new OverriddenPoco("OverriddenPocoText")));
        Assert.Equal("OverriddenStructText", WpfDisplayText.ResolveItemDisplayText(null, null, new OverriddenStruct("OverriddenStructText")));
        Assert.Equal("DirectString", WpfDisplayText.ResolveItemDisplayText(null, null, "DirectString"));

        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, new PlainPoco("HiddenName")));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, new PlainStruct(99)));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, DependencyProperty.UnsetValue));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, BindingOperations.DisconnectedSource));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, CollectionView.NewItemPlaceholder));

        var detachedContainer = new ListBoxItem { DataContext = DependencyProperty.UnsetValue };
        Assert.Equal(string.Empty, WpfDisplayText.ResolveContainerDisplayText(detachedContainer));

        var detachedDisconnected = new ListBoxItem { DataContext = BindingOperations.DisconnectedSource };
        Assert.Equal(string.Empty, WpfDisplayText.ResolveContainerDisplayText(detachedDisconnected));

        var detachedStructContainer = new ListBoxItem { Content = new PlainStruct(12) };
        Assert.Equal(string.Empty, WpfDisplayText.ResolveContainerDisplayText(detachedStructContainer));

        var detachedOverriddenStruct = new ListBoxItem { Content = new OverriddenStruct("StructLabel") };
        Assert.Equal("StructLabel", WpfDisplayText.ResolveContainerDisplayText(detachedOverriddenStruct));

        // Leaf TextBlock and unlaid-out AccessText containers extract their own text directly.
        var leafTextBlock = new TextBlock { Text = "LeafBlock" };
        Assert.Equal("LeafBlock", WpfDisplayText.ResolveItemDisplayText(null, leafTextBlock, leafTextBlock));
        var leafAccessText = new AccessText { Text = "_LeafAccess" };
        Assert.Equal("LeafAccess", WpfDisplayText.ResolveItemDisplayText(null, leafAccessText, leafAccessText));
    }

    /// <summary>
    /// ResolveItemDisplayText and ResolveContainerDisplayText return empty text for types that hide ToString with static or new instance methods instead of overriding object.ToString.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Instances of classes declaring public static new string ToString() and public new string ToString()
    /// - Instance of a derived class inheriting an overridden ToString() alongside a static ToString()
    /// - Unrealized ListBox with DisplayMemberPath pointing to a property returning each hiding type
    ///
    /// Steps:
    /// - Call WpfDisplayText.TryFormatOverriddenValue, ResolveItemDisplayText (direct item and DisplayMemberPath), and ResolveContainerDisplayText
    ///
    /// Expected:
    /// - Static and instance hiding types return null from TryFormatOverriddenValue and empty string from ResolveItemDisplayText and ResolveContainerDisplayText without leaking CLR type names
    /// - Inherited override with a static ToString() resolves to its overridden text
    /// </remarks>
    [StaFact]
    public void ResolveItemDisplayText_StaticAndInstanceHidingToString_DoesNotLeakClrTypeName()
    {
        var staticHidden = new StaticHiddenToStringPoco();
        var instanceHidden = new InstanceHiddenToStringPoco();
        var inheritedWithStatic = new DerivedOverriddenWithStaticToStringPoco("InheritedOverride");

        Assert.Null(WpfDisplayText.TryFormatOverriddenValue(staticHidden));
        Assert.Null(WpfDisplayText.TryFormatOverriddenValue(instanceHidden));
        Assert.Equal("InheritedOverride", WpfDisplayText.TryFormatOverriddenValue(inheritedWithStatic));

        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, staticHidden));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(null, null, instanceHidden));
        Assert.Equal("InheritedOverride", WpfDisplayText.ResolveItemDisplayText(null, null, inheritedWithStatic));

        Assert.Equal(string.Empty, WpfDisplayText.ResolveContainerDisplayText(new ListBoxItem { Content = staticHidden }));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveContainerDisplayText(new ListBoxItem { Content = instanceHidden }));
        Assert.Equal("InheritedOverride", WpfDisplayText.ResolveContainerDisplayText(new ListBoxItem { Content = inheritedWithStatic }));

        var ownerStaticPath = new ListBox { DisplayMemberPath = nameof(HiddenToStringHolderVm.StaticHidden) };
        var ownerInstancePath = new ListBox { DisplayMemberPath = nameof(HiddenToStringHolderVm.InstanceHidden) };
        var holder = new HiddenToStringHolderVm(staticHidden, instanceHidden);
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(ownerStaticPath, null, holder));
        Assert.Equal(string.Empty, WpfDisplayText.ResolveItemDisplayText(ownerInstancePath, null, holder));
    }

    /// <summary>
    /// ExtractVisibleText enforces Visibility, PasswordBox, AccessText mnemonic stripping, trimming, depth cap 16, and node cap 128.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Visual trees containing visible, Hidden, Collapsed, whitespace-only TextBlocks, AccessText, PasswordBox, a 17-level deep Border chain, and 130 sibling TextBlocks
    ///
    /// Steps:
    /// - Call WpfDisplayText.ExtractVisibleText on each root element
    ///
    /// Expected:
    /// - Non-visible visuals and PasswordBox are skipped; AccessText strips the mnemonic without duplication; segments are trimmed and joined by a single space; traversal stops at depth 16 and 128 visited nodes
    /// </remarks>
    [StaFact]
    public void ExtractVisibleText_VisibilityPasswordBoxAccessTextAndCaps_EnforcesAllGuards()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "  First  " });
        panel.Children.Add(new TextBlock { Text = "   " });
        panel.Children.Add(new TextBlock { Text = "HiddenLeaf", Visibility = Visibility.Hidden });
        panel.Children.Add(new TextBlock { Text = "CollapsedLeaf", Visibility = Visibility.Collapsed });
        panel.Children.Add(new StackPanel { Visibility = Visibility.Collapsed, Children = { new TextBlock { Text = "CollapsedDescendant" } } });
        var passwordBox = new PasswordBox { Password = "SuperSecretPassword!" };
        panel.Children.Add(passwordBox);
        panel.Children.Add(new AccessText { Text = "_Save_As" });
        panel.Children.Add(new AccessText { Text = "__Literal" });

        Assert.Equal("First Save_As _Literal", WpfDisplayText.ExtractVisibleText(panel));

        var collapsedRoot = new StackPanel { Visibility = Visibility.Collapsed, Children = { new TextBlock { Text = "ShouldSkip" } } };
        Assert.Equal(string.Empty, WpfDisplayText.ExtractVisibleText(collapsedRoot));

        // Depth cap: root (0) -> 16 Borders -> TextBlock at depth 16 is included; one more Border puts TextBlock at depth 17 (excluded).
        FrameworkElement depth16 = new TextBlock { Text = "AtDepth16" };
        for (var i = 0; i < WpfDisplayText.MaxTraversalDepth; i++)
        {
            depth16 = new Border { Child = depth16 };
        }

        Assert.Equal("AtDepth16", WpfDisplayText.ExtractVisibleText(depth16));

        var depth17 = new Border { Child = depth16 };
        Assert.Equal(string.Empty, WpfDisplayText.ExtractVisibleText(depth17));

        // Node cap: root (1 node) + 127 TextBlocks = 128 visited nodes; TextBlock index 127 (129th visited node) is excluded.
        var widePanel = new StackPanel();
        for (var i = 0; i < WpfDisplayText.MaxVisitedNodes + 5; i++)
        {
            widePanel.Children.Add(new TextBlock { Text = $"T{i}" });
        }

        var wideText = WpfDisplayText.ExtractVisibleText(widePanel);
        Assert.Contains("T0", wideText, StringComparison.Ordinal);
        Assert.Contains($"T{WpfDisplayText.MaxVisitedNodes - 2}", wideText, StringComparison.Ordinal);
        Assert.DoesNotContain($"T{WpfDisplayText.MaxVisitedNodes - 1}", wideText, StringComparison.Ordinal);
    }

    /// <summary>
    /// WpfDataGridCells.FormatComboItem preserves existing DataGrid formatting behavior including dotted paths and Convert.ToString fallback.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Plain POCO, nested ViewModel, and null input
    ///
    /// Steps:
    /// - Call WpfDataGridCells.FormatComboItem with dotted DisplayMemberPath, null path, and null item
    ///
    /// Expected:
    /// - Dotted DisplayMemberPath returns the property string; null returns empty string; plain object without path retains Convert.ToString fallback
    /// </remarks>
    [Fact]
    public void FormatComboItem_ExistingDataGridBehavior_RemainsCompatible()
    {
        var vm = new ItemVm("RowA", new ItemMeta("Option A"), 1, DayOfWeek.Tuesday, new PlainStruct(1));
        Assert.Equal("Option A", WpfDataGridCells.FormatComboItem(vm, "Meta.Label"));
        Assert.Equal(string.Empty, WpfDataGridCells.FormatComboItem(null, "Meta.Label"));

        var plain = new PlainPoco("Ignored");
        Assert.Equal(plain.ToString(), WpfDataGridCells.FormatComboItem(plain, null));
    }

    /// <summary>
    /// Runs live WPF selection and <c>getTree</c> display-text tests on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="originalWindow">Main window owned by <see cref="WpfUiCaptureTests"/>.</param>
    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);

        var treeProvider = Agent.Backend?.TreeProvider ?? throw new InvalidOperationException("Tree provider was not registered.");
        var chooser = Agent.Backend?.ElementChooser ?? throw new InvalidOperationException("Element chooser was not registered.");
        var treeSelector = Agent.Backend?.TreeSelector ?? throw new InvalidOperationException("Tree selector was not registered.");
        var windows = Agent.Backend?.WindowCatalog ?? throw new InvalidOperationException("Window catalog was not registered.");
        var originalId = windows.ListWindows().Windows.Single(w => w.Title == originalWindow.Title).WindowId;

        ExerciseComboBoxDisplayText(windows, originalId, chooser, treeProvider);
        ExerciseListBoxAndListViewDisplayText(windows, originalId, chooser, treeProvider);
        ExerciseTabControlDisplayText(windows, originalId, chooser, treeProvider);
        ExerciseTreeViewDisplayText(windows, originalId, treeSelector, treeProvider);
        ExerciseHeaderedAndLayoutContainerNames(windows, originalId, treeProvider);
    }

    private static void ExerciseComboBoxDisplayText(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        IElementChooser chooser,
        IUiTreeProvider treeProvider
    )
    {
        WithTempWindow(
            windows,
            originalId,
            "Graft ComboBox DisplayText Test",
            () =>
            {
                var panel = new StackPanel();

                var templatedCombo = new ComboBox
                {
                    Height = 28,
                    ItemTemplate = CreateRichItemTemplate(),
                    ItemsSource = new[]
                    {
                        new TemplateItemVm("Alpha", "_Open"),
                        new TemplateItemVm("Beta", "_Save"),
                        new TemplateItemVm("Dup", "_Item"),
                        new TemplateItemVm("Dup", "_Item"),
                    },
                };
                AutomationProperties.SetAutomationId(templatedCombo, "TemplatedCombo");

                var pathCombo = new ComboBox
                {
                    Height = 28,
                    MaxDropDownHeight = 100,
                    DisplayMemberPath = "Meta.Label",
                    ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
                    ItemsSource = Enumerable
                        .Range(0, 100)
                        .Select(i => new ItemVm($"T{i}", new ItemMeta($"Choice {i}"), i, DayOfWeek.Monday, new PlainStruct(i)))
                        .ToList(),
                };
                VirtualizingPanel.SetIsVirtualizing(pathCombo, true);
                VirtualizingPanel.SetVirtualizationMode(pathCombo, VirtualizationMode.Recycling);
                AutomationProperties.SetAutomationId(pathCombo, "PathVirtualCombo");

                var plainCombo = new ComboBox
                {
                    Height = 28,
                    ItemsSource = new object[] { new PlainPoco("P1"), new PlainStruct(1), new OverriddenStruct("StructChoice") },
                };
                AutomationProperties.SetAutomationId(plainCombo, "PlainAndStructCombo");

                panel.Children.Add(templatedCombo);
                panel.Children.Add(pathCombo);
                panel.Children.Add(plainCombo);
                return (panel, (templatedCombo, pathCombo, plainCombo));
            },
            (controls, window) =>
            {
                var (templatedCombo, pathCombo, plainCombo) = controls;
                var templatedSelector = new ElementSelector { AutomationId = "TemplatedCombo" };
                chooser.Select(templatedSelector, "Beta Save");
                Assert.Equal(1, templatedCombo.SelectedIndex);

                var ambiguous = Assert.Throws<ElementResolveException>(() => chooser.Select(templatedSelector, "Dup Item"));
                Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguous.Code);

                var notFound = Assert.Throws<ElementResolveException>(() => chooser.Select(templatedSelector, "NoSuchItem"));
                Assert.Equal(GraftErrorCodes.ElementNotFound, notFound.Code);

                // Verify getTree reports ComboBoxItem.Name from DataTemplate when dropdown is open.
                templatedCombo.IsDropDownOpen = true;
                window.UpdateLayout();
                WpfDispatch.Idle(templatedCombo);
                try
                {
                    var tree = treeProvider.GetTree(new GetTreeOptions());
                    var comboItems = FindAllByControlType(tree.Root, nameof(ComboBoxItem));
                    Assert.Contains(comboItems, node => node.Name == "Alpha Open");
                    Assert.Contains(comboItems, node => node.Name == "Beta Save");
                }
                finally
                {
                    templatedCombo.IsDropDownOpen = false;
                }

                // Virtualized ComboBox with dotted DisplayMemberPath.
                chooser.Select(new ElementSelector { AutomationId = "PathVirtualCombo" }, "Choice 85");
                Assert.Equal(85, pathCombo.SelectedIndex);

                // Plain POCO and plain struct never expose CLR type names; overridden struct succeeds.
                var plainSelector = new ElementSelector { AutomationId = "PlainAndStructCombo" };
                var plainPocoEx = Assert.Throws<ElementResolveException>(() => chooser.Select(plainSelector, typeof(PlainPoco).FullName!));
                Assert.Equal(GraftErrorCodes.ElementNotFound, plainPocoEx.Code);
                var plainStructEx = Assert.Throws<ElementResolveException>(() => chooser.Select(plainSelector, typeof(PlainStruct).FullName!));
                Assert.Equal(GraftErrorCodes.ElementNotFound, plainStructEx.Code);

                chooser.Select(plainSelector, "StructChoice");
                Assert.Equal(2, plainCombo.SelectedIndex);

                plainCombo.IsDropDownOpen = true;
                window.UpdateLayout();
                WpfDispatch.Idle(plainCombo);
                try
                {
                    var tree = treeProvider.GetTree(new GetTreeOptions());
                    var comboItems = FindAllByControlType(tree.Root, nameof(ComboBoxItem));
                    Assert.DoesNotContain(comboItems, node => node.Name.Contains(nameof(PlainPoco), StringComparison.Ordinal));
                    Assert.DoesNotContain(comboItems, node => node.Name.Contains(nameof(PlainStruct), StringComparison.Ordinal));
                    Assert.Contains(comboItems, node => node.Name == "StructChoice");
                }
                finally
                {
                    plainCombo.IsDropDownOpen = false;
                }
            }
        );
    }

    private static void ExerciseListBoxAndListViewDisplayText(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        IElementChooser chooser,
        IUiTreeProvider treeProvider
    )
    {
        WithTempWindow(
            windows,
            originalId,
            "Graft ListBox And ListView DisplayText Test",
            () =>
            {
                var panel = new StackPanel();

                var templatedList = new ListBox
                {
                    Height = 90,
                    ItemTemplate = CreateRichItemTemplate(),
                    ItemsSource = new[]
                    {
                        new TemplateItemVm("RowA", "_Edit"),
                        new TemplateItemVm("RowB", "_Delete"),
                        new TemplateItemVm("Same", "_Tag"),
                        new TemplateItemVm("Same", "_Tag"),
                    },
                };
                AutomationProperties.SetAutomationId(templatedList, "TemplatedListBox");

                var precedenceList = new ListBox { Height = 60 };
                var automationOverrideItem = new ListBoxItem { Content = new StackPanel { Children = { new TextBlock { Text = "VisualText" } } } };
                AutomationProperties.SetName(automationOverrideItem, "ExplicitAutomationName");
                AutomationProperties.SetAutomationId(automationOverrideItem, "AutoOverrideListItem");
                precedenceList.Items.Add(automationOverrideItem);
                AutomationProperties.SetAutomationId(precedenceList, "PrecedenceListBox");

                var pathList = new ListBox
                {
                    Height = 60,
                    DisplayMemberPath = "Meta.Label",
                    ItemsSource = new[]
                    {
                        new ItemVm("One", new ItemMeta("First Path"), 1, DayOfWeek.Monday, new PlainStruct(1)),
                        new ItemVm("Two", new ItemMeta("Second Path"), 2, DayOfWeek.Tuesday, new PlainStruct(2)),
                    },
                };
                AutomationProperties.SetAutomationId(pathList, "PathListBox");

                var rawStructPathList = new ListBox
                {
                    Height = 50,
                    DisplayMemberPath = "RawStruct",
                    ItemsSource = new[] { new ItemVm("One", new ItemMeta("First"), 1, DayOfWeek.Monday, new PlainStruct(7)) },
                };
                AutomationProperties.SetAutomationId(rawStructPathList, "RawStructPathListBox");

                var plainList = new ListBox
                {
                    Height = 60,
                    ItemsSource = new object[]
                    {
                        new PlainPoco("NoOverride"),
                        new PlainStruct(10),
                        new PlainDependencyVm(),
                        new StaticHiddenToStringPoco(),
                        new InstanceHiddenToStringPoco(),
                        new OverriddenPoco("ClassOverride"),
                        new OverriddenStruct("StructOverride"),
                    },
                };
                AutomationProperties.SetAutomationId(plainList, "PlainAndStructListBox");

                var implicitList = new ListBox { Height = 50, ItemsSource = new[] { new ImplicitTemplateVm("Implicit Label") } };
                var implicitFactory = new FrameworkElementFactory(typeof(TextBlock));
                implicitFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(ImplicitTemplateVm.Caption)));
                implicitList.Resources.Add(
                    new DataTemplateKey(typeof(ImplicitTemplateVm)),
                    new DataTemplate(typeof(ImplicitTemplateVm)) { VisualTree = implicitFactory }
                );
                AutomationProperties.SetAutomationId(implicitList, "ImplicitTemplateListBox");

                var templatedListView = new ListView
                {
                    Height = 60,
                    ItemTemplate = CreateRichItemTemplate(),
                    ItemsSource = new[] { new TemplateItemVm("LV1", "_Open"), new TemplateItemVm("LV2", "_Close") },
                };
                AutomationProperties.SetAutomationId(templatedListView, "TemplatedListView");

                var pathListView = new ListView
                {
                    Height = 60,
                    DisplayMemberPath = "Meta.Label",
                    ItemsSource = new[]
                    {
                        new ItemVm("A", new ItemMeta("LV Path A"), 10, DayOfWeek.Monday, new PlainStruct(1)),
                        new ItemVm("B", new ItemMeta("LV Path B"), 20, DayOfWeek.Tuesday, new PlainStruct(2)),
                    },
                };
                AutomationProperties.SetAutomationId(pathListView, "PathListView");

                var gridView = new GridView();
                gridView.Columns.Add(new GridViewColumn { Header = "Name", DisplayMemberBinding = new Binding(nameof(ItemVm.Title)) });
                gridView.Columns.Add(new GridViewColumn { Header = "Count", DisplayMemberBinding = new Binding(nameof(ItemVm.Count)) });
                var gridListView = new ListView
                {
                    Height = 60,
                    View = gridView,
                    ItemsSource = new[]
                    {
                        new ItemVm("Ada", new ItemMeta("M1"), 10, DayOfWeek.Monday, new PlainStruct(1)),
                        new ItemVm("Bob", new ItemMeta("M2"), 20, DayOfWeek.Tuesday, new PlainStruct(2)),
                    },
                };
                AutomationProperties.SetAutomationId(gridListView, "GridListView");

                panel.Children.Add(templatedList);
                panel.Children.Add(precedenceList);
                panel.Children.Add(pathList);
                panel.Children.Add(rawStructPathList);
                panel.Children.Add(plainList);
                panel.Children.Add(implicitList);
                panel.Children.Add(templatedListView);
                panel.Children.Add(pathListView);
                panel.Children.Add(gridListView);
                return (
                    panel,
                    (
                        templatedList,
                        precedenceList,
                        pathList,
                        rawStructPathList,
                        plainList,
                        implicitList,
                        templatedListView,
                        pathListView,
                        gridListView
                    )
                );
            },
            (controls, _) =>
            {
                var (
                    templatedList,
                    precedenceList,
                    pathList,
                    rawStructPathList,
                    plainList,
                    implicitList,
                    templatedListView,
                    pathListView,
                    gridListView
                ) = controls;

                chooser.Select(new ElementSelector { AutomationId = "TemplatedListBox" }, "RowB Delete");
                Assert.Equal(1, templatedList.SelectedIndex);
                var dupEx = Assert.Throws<ElementResolveException>(() =>
                    chooser.Select(new ElementSelector { AutomationId = "TemplatedListBox" }, "Same Tag")
                );
                Assert.Equal(GraftErrorCodes.ElementAmbiguous, dupEx.Code);

                chooser.Select(new ElementSelector { AutomationId = "PrecedenceListBox" }, "ExplicitAutomationName");
                Assert.Equal(0, precedenceList.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "PathListBox" }, "Second Path");
                Assert.Equal(1, pathList.SelectedIndex);

                var rawStructEx = Assert.Throws<ElementResolveException>(() =>
                    chooser.Select(new ElementSelector { AutomationId = "RawStructPathListBox" }, typeof(PlainStruct).FullName!)
                );
                Assert.Equal(GraftErrorCodes.ElementNotFound, rawStructEx.Code);

                var plainListSelector = new ElementSelector { AutomationId = "PlainAndStructListBox" };
                Assert.Equal(
                    GraftErrorCodes.ElementNotFound,
                    Assert.Throws<ElementResolveException>(() => chooser.Select(plainListSelector, typeof(PlainPoco).FullName!)).Code
                );
                Assert.Equal(
                    GraftErrorCodes.ElementNotFound,
                    Assert.Throws<ElementResolveException>(() => chooser.Select(plainListSelector, typeof(PlainStruct).FullName!)).Code
                );
                Assert.Equal(
                    GraftErrorCodes.ElementNotFound,
                    Assert.Throws<ElementResolveException>(() => chooser.Select(plainListSelector, typeof(PlainDependencyVm).FullName!)).Code
                );
                Assert.Equal(
                    GraftErrorCodes.ElementNotFound,
                    Assert.Throws<ElementResolveException>(() => chooser.Select(plainListSelector, typeof(StaticHiddenToStringPoco).FullName!)).Code
                );
                Assert.Equal(
                    GraftErrorCodes.ElementNotFound,
                    Assert.Throws<ElementResolveException>(() => chooser.Select(plainListSelector, typeof(InstanceHiddenToStringPoco).FullName!)).Code
                );
                chooser.Select(plainListSelector, "ClassOverride");
                Assert.Equal(5, plainList.SelectedIndex);
                chooser.Select(plainListSelector, "StructOverride");
                Assert.Equal(6, plainList.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "ImplicitTemplateListBox" }, "Implicit Label");
                Assert.Equal(0, implicitList.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "TemplatedListView" }, "LV2 Close");
                Assert.Equal(1, templatedListView.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "PathListView" }, "LV Path B");
                Assert.Equal(1, pathListView.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "GridListView" }, "Bob 20");
                Assert.Equal(1, gridListView.SelectedIndex);

                var tree = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 4000 });
                var templatedListNode = FindByAutomationId(tree.Root, "TemplatedListBox");
                Assert.NotNull(templatedListNode);
                var listItems = FindAllByControlType(templatedListNode, nameof(ListBoxItem));
                Assert.Contains(listItems, n => n.Name == "RowA Edit");
                Assert.Contains(listItems, n => n.Name == "RowB Delete");

                var autoOverrideNode = FindByAutomationId(tree.Root, "AutoOverrideListItem");
                Assert.Equal("ExplicitAutomationName", autoOverrideNode?.Name);

                var pathListNode = FindByAutomationId(tree.Root, "PathListBox");
                Assert.NotNull(pathListNode);
                Assert.Contains(FindAllByControlType(pathListNode, nameof(ListBoxItem)), n => n.Name == "Second Path");

                var rawStructListNode = FindByAutomationId(tree.Root, "RawStructPathListBox");
                Assert.NotNull(rawStructListNode);
                Assert.All(FindAllByControlType(rawStructListNode, nameof(ListBoxItem)), n => Assert.Equal(string.Empty, n.Name));

                var plainListNode = FindByAutomationId(tree.Root, "PlainAndStructListBox");
                Assert.NotNull(plainListNode);
                var plainItems = FindAllByControlType(plainListNode, nameof(ListBoxItem));
                Assert.DoesNotContain(plainItems, n => n.Name.Contains(nameof(PlainPoco), StringComparison.Ordinal));
                Assert.DoesNotContain(plainItems, n => n.Name.Contains(nameof(PlainStruct), StringComparison.Ordinal));
                Assert.DoesNotContain(plainItems, n => n.Name.Contains(nameof(PlainDependencyVm), StringComparison.Ordinal));
                Assert.DoesNotContain(plainItems, n => n.Name.Contains(nameof(StaticHiddenToStringPoco), StringComparison.Ordinal));
                Assert.DoesNotContain(plainItems, n => n.Name.Contains(nameof(InstanceHiddenToStringPoco), StringComparison.Ordinal));
                Assert.Contains(plainItems, n => n.Name == "ClassOverride");
                Assert.Contains(plainItems, n => n.Name == "StructOverride");

                var implicitListNode = FindByAutomationId(tree.Root, "ImplicitTemplateListBox");
                Assert.NotNull(implicitListNode);
                Assert.Contains(FindAllByControlType(implicitListNode, nameof(ListBoxItem)), n => n.Name == "Implicit Label");

                var templatedLvNode = FindByAutomationId(tree.Root, "TemplatedListView");
                Assert.NotNull(templatedLvNode);
                Assert.Contains(FindAllByControlType(templatedLvNode, nameof(ListViewItem)), n => n.Name == "LV2 Close");

                var pathLvNode = FindByAutomationId(tree.Root, "PathListView");
                Assert.NotNull(pathLvNode);
                Assert.Contains(FindAllByControlType(pathLvNode, nameof(ListViewItem)), n => n.Name == "LV Path A");

                var gridLvNode = FindByAutomationId(tree.Root, "GridListView");
                Assert.NotNull(gridLvNode);
                Assert.Contains(FindAllByControlType(gridLvNode, nameof(ListViewItem)), n => n.Name == "Ada 10");
                Assert.Contains(FindAllByControlType(gridLvNode, nameof(ListViewItem)), n => n.Name == "Bob 20");
            }
        );
    }

    private static void ExerciseTabControlDisplayText(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        IElementChooser chooser,
        IUiTreeProvider treeProvider
    )
    {
        WithTempWindow(
            windows,
            originalId,
            "Graft TabControl DisplayText Test",
            () =>
            {
                var panel = new StackPanel();

                var bodyFactory = new FrameworkElementFactory(typeof(TextBlock));
                bodyFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(TabItemVm.Body)));
                var bodyTemplate = new DataTemplate { VisualTree = bodyFactory };

                var templatedTab = new TabControl
                {
                    Height = 80,
                    ItemTemplate = CreateRichItemTemplate(),
                    ContentTemplate = bodyTemplate,
                    ItemsSource = new[]
                    {
                        new TabItemVm("Overview", "_Home", "BodyOverviewShouldNotAppear"),
                        new TabItemVm("Settings", "_Prefs", "BodySettingsShouldNotAppear"),
                        new TabItemVm("DupTab", "_Key", "BodyDup1"),
                        new TabItemVm("DupTab", "_Key", "BodyDup2"),
                    },
                };
                AutomationProperties.SetAutomationId(templatedTab, "TemplatedTabControl");

                var pathTab = new TabControl
                {
                    Height = 60,
                    DisplayMemberPath = "Meta.Label",
                    ItemsSource = new[]
                    {
                        new ItemVm("A", new ItemMeta("Tab Path One"), 1, DayOfWeek.Monday, new PlainStruct(1)),
                        new ItemVm("B", new ItemMeta("Tab Path Two"), 2, DayOfWeek.Tuesday, new PlainStruct(2)),
                    },
                };
                AutomationProperties.SetAutomationId(pathTab, "PathTabControl");

                var mnemonicTab = new TabControl { Height = 50 };
                mnemonicTab.Items.Add(
                    new TabItem
                    {
                        Header = "_First",
                        Content = new TextBlock { Text = "BodyFirst" },
                    }
                );
                mnemonicTab.Items.Add(
                    new TabItem
                    {
                        Header = "_Second",
                        Content = new TextBlock { Text = "BodySecond" },
                    }
                );
                AutomationProperties.SetAutomationId(mnemonicTab, "MnemonicTabControl");

                var plainTab = new TabControl { Height = 50, ItemsSource = new object[] { new PlainPoco("TabPoco"), new PlainStruct(5) } };
                AutomationProperties.SetAutomationId(plainTab, "PlainTabControl");

                panel.Children.Add(templatedTab);
                panel.Children.Add(pathTab);
                panel.Children.Add(mnemonicTab);
                panel.Children.Add(plainTab);
                return (panel, (templatedTab, pathTab, mnemonicTab));
            },
            (controls, _) =>
            {
                var (templatedTab, pathTab, mnemonicTab) = controls;

                var templatedSelector = new ElementSelector { AutomationId = "TemplatedTabControl" };
                chooser.Select(templatedSelector, "Settings Prefs");
                Assert.Equal(1, templatedTab.SelectedIndex);

                var dupTabEx = Assert.Throws<ElementResolveException>(() => chooser.Select(templatedSelector, "DupTab Key"));
                Assert.Equal(GraftErrorCodes.ElementAmbiguous, dupTabEx.Code);

                chooser.Select(new ElementSelector { AutomationId = "PathTabControl" }, "Tab Path Two");
                Assert.Equal(1, pathTab.SelectedIndex);

                chooser.Select(new ElementSelector { AutomationId = "MnemonicTabControl" }, "Second");
                Assert.Equal(1, mnemonicTab.SelectedIndex);

                var tree = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 4000 });
                var templatedTabNode = FindByAutomationId(tree.Root, "TemplatedTabControl");
                Assert.NotNull(templatedTabNode);
                var tabNodes = FindAllByControlType(templatedTabNode, nameof(TabItem));
                Assert.Contains(tabNodes, n => n.Name == "Overview Home");
                Assert.Contains(tabNodes, n => n.Name == "Settings Prefs");
                Assert.DoesNotContain(tabNodes, n => n.Name.Contains("Body", StringComparison.Ordinal));

                var pathTabNode = FindByAutomationId(tree.Root, "PathTabControl");
                Assert.NotNull(pathTabNode);
                Assert.Contains(FindAllByControlType(pathTabNode, nameof(TabItem)), n => n.Name == "Tab Path Two");

                var plainTabNode = FindByAutomationId(tree.Root, "PlainTabControl");
                Assert.NotNull(plainTabNode);
                Assert.All(FindAllByControlType(plainTabNode, nameof(TabItem)), n => Assert.Equal(string.Empty, n.Name));
            }
        );
    }

    private static void ExerciseTreeViewDisplayText(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        ITreeSelector treeSelector,
        IUiTreeProvider treeProvider
    )
    {
        WithTempWindow(
            windows,
            originalId,
            "Graft TreeView DisplayText Test",
            () =>
            {
                var panel = new StackPanel();

                var headerPanelFactory = new FrameworkElementFactory(typeof(StackPanel));
                headerPanelFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
                var headerTitleFactory = new FrameworkElementFactory(typeof(TextBlock));
                headerTitleFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(TreeNodeDisplayVm.Title)));
                var headerHiddenFactory = new FrameworkElementFactory(typeof(TextBlock));
                headerHiddenFactory.SetValue(TextBlock.TextProperty, "HiddenTag");
                headerHiddenFactory.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
                headerPanelFactory.AppendChild(headerTitleFactory);
                headerPanelFactory.AppendChild(headerHiddenFactory);

                var hierarchicalTemplate = new HierarchicalDataTemplate(typeof(TreeNodeDisplayVm))
                {
                    ItemsSource = new Binding(nameof(TreeNodeDisplayVm.Children)),
                    VisualTree = headerPanelFactory,
                };

                var leafApi = new TreeNodeDisplayVm("API");
                var backend = new TreeNodeDisplayVm("Backend", leafApi);
                var engineering = new TreeNodeDisplayVm("Engineering", backend);
                var dupOne = new TreeNodeDisplayVm("Duplicate");
                var dupTwo = new TreeNodeDisplayVm("Duplicate");

                var templatedTree = new TreeView
                {
                    Height = 90,
                    ItemTemplate = hierarchicalTemplate,
                    ItemsSource = new[] { engineering, dupOne, dupTwo },
                };
                AutomationProperties.SetAutomationId(templatedTree, "TemplatedTree");

                var pathTree = new TreeView
                {
                    Height = 60,
                    DisplayMemberPath = "Meta.Label",
                    ItemsSource = new[]
                    {
                        new ItemVm("R1", new ItemMeta("Path Root A"), 1, DayOfWeek.Monday, new PlainStruct(1)),
                        new ItemVm("R2", new ItemMeta("Path Root B"), 2, DayOfWeek.Tuesday, new PlainStruct(2)),
                    },
                };
                AutomationProperties.SetAutomationId(pathTree, "PathTree");

                var precedenceTree = new TreeView { Height = 60 };
                var byIdNode = new TreeViewItem { Header = "DifferentLabel" };
                AutomationProperties.SetAutomationId(byIdNode, "SharedSegment");
                var byTextNode = new TreeViewItem { Header = "SharedSegment" };
                precedenceTree.Items.Add(byIdNode);
                precedenceTree.Items.Add(byTextNode);
                AutomationProperties.SetAutomationId(precedenceTree, "PrecedenceTree");

                var virtualItems = new ObservableCollection<TreeNodeDisplayVm>(
                    Enumerable.Range(0, 80).Select(i => new TreeNodeDisplayVm($"Node {i}"))
                );
                var virtualTree = new TreeView
                {
                    Height = 70,
                    ItemTemplate = hierarchicalTemplate,
                    ItemsSource = virtualItems,
                };
                VirtualizingStackPanel.SetIsVirtualizing(virtualTree, true);
                VirtualizingStackPanel.SetVirtualizationMode(virtualTree, VirtualizationMode.Recycling);
                AutomationProperties.SetAutomationId(virtualTree, "VirtualDisplayTree");

                panel.Children.Add(templatedTree);
                panel.Children.Add(pathTree);
                panel.Children.Add(precedenceTree);
                panel.Children.Add(virtualTree);
                return (panel, (templatedTree, pathTree, precedenceTree, byIdNode, virtualTree));
            },
            (controls, window) =>
            {
                var (templatedTree, pathTree, precedenceTree, byIdNode, virtualTree) = controls;
                virtualTree.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

                var templatedSelector = new ElementSelector { AutomationId = "TemplatedTree" };
                treeSelector.SelectTree(templatedSelector, "Engineering/Backend/API");
                var selectedLeaf = Assert.IsType<TreeNodeDisplayVm>(templatedTree.SelectedItem);
                Assert.Equal("API", selectedLeaf.Title);

                var ambiguousEx = Assert.Throws<ElementResolveException>(() => treeSelector.SelectTree(templatedSelector, "Duplicate"));
                Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguousEx.Code);

                var missingEx = Assert.Throws<ElementResolveException>(() => treeSelector.SelectTree(templatedSelector, "Engineering/Missing"));
                Assert.Equal(GraftErrorCodes.ElementNotFound, missingEx.Code);

                // Verify getTree reports parent TreeViewItem.Name from PART_Header only, never concatenating child items.
                window.UpdateLayout();
                var tree = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 4000 });
                var templatedTreeNode = FindByAutomationId(tree.Root, "TemplatedTree");
                Assert.NotNull(templatedTreeNode);
                var treeItems = FindAllByControlType(templatedTreeNode, nameof(TreeViewItem));
                Assert.Contains(treeItems, n => n.Name == "Engineering");
                Assert.Contains(treeItems, n => n.Name == "Backend");
                Assert.Contains(treeItems, n => n.Name == "API");
                Assert.DoesNotContain(treeItems, n => n.Name.Contains("Engineering Backend", StringComparison.Ordinal));

                // DisplayMemberPath on TreeView.
                treeSelector.SelectTree(new ElementSelector { AutomationId = "PathTree" }, "Path Root B");
                var selectedPath = Assert.IsType<ItemVm>(pathTree.SelectedItem);
                Assert.Equal("Path Root B", selectedPath.Meta?.Label);

                // AutomationId takes precedence over display text when both match the same segment.
                treeSelector.SelectTree(new ElementSelector { AutomationId = "PrecedenceTree" }, "SharedSegment");
                Assert.Same(byIdNode, precedenceTree.SelectedItem);

                // Virtualized TreeView with DataTemplate display-text lookup (no AutomationId), exercising both tail realization and early-index recycling re-realization.
                Assert.Null(virtualTree.ItemContainerGenerator.ContainerFromIndex(75));
                treeSelector.SelectTree(new ElementSelector { AutomationId = "VirtualDisplayTree" }, "Node 75");
                var selectedVirtual = Assert.IsType<TreeNodeDisplayVm>(virtualTree.SelectedItem);
                Assert.Equal("Node 75", selectedVirtual.Title);

                treeSelector.SelectTree(new ElementSelector { AutomationId = "VirtualDisplayTree" }, "Node 2");
                var selectedEarlyVirtual = Assert.IsType<TreeNodeDisplayVm>(virtualTree.SelectedItem);
                Assert.Equal("Node 2", selectedEarlyVirtual.Title);
            }
        );
    }

    private static void ExerciseHeaderedAndLayoutContainerNames(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        IUiTreeProvider treeProvider
    )
    {
        WithTempWindow(
            windows,
            originalId,
            "Graft Headered And Layout Names Test",
            () =>
            {
                var panel = new StackPanel { DataContext = new OverriddenPoco("WindowContextShouldNotLeak") };
                AutomationProperties.SetAutomationId(panel, "LayoutPanel");

                var groupBox = new GroupBox
                {
                    Header = new StackPanel { Children = { new TextBlock { Text = "Group Title" } } },
                    Content = new TextBlock { Text = "Group Body" },
                };
                AutomationProperties.SetAutomationId(groupBox, "RichGroupBox");

                var headerlessGroupBox = new GroupBox { Content = new TextBlock { Text = "Headerless Body" } };
                AutomationProperties.SetAutomationId(headerlessGroupBox, "HeaderlessGroupBox");

                var expander = new Expander
                {
                    IsExpanded = true,
                    Header = new StackPanel { Children = { new TextBlock { Text = "Expander Title" } } },
                    Content = new TextBlock { Text = "Expander Body" },
                };
                AutomationProperties.SetAutomationId(expander, "RichExpander");

                // Custom template with Collapsed header presenter must never leak Header text via fallback.
                var collapsedHeaderTemplate = new ControlTemplate(typeof(GroupBox));
                var collapsedPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
                collapsedPresenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
                collapsedPresenter.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
                collapsedHeaderTemplate.VisualTree = collapsedPresenter;
                var collapsedHeaderGroupBox = new GroupBox
                {
                    Template = collapsedHeaderTemplate,
                    Header = new StackPanel { Children = { new TextBlock { Text = "HiddenHeaderText" } } },
                    Content = new TextBlock { Text = "CollapsedHeaderBody" },
                };
                AutomationProperties.SetAutomationId(collapsedHeaderGroupBox, "CollapsedHeaderGroupBox");

                // Custom template without ContentSource="Header" where Header and Content share the same ViewModel instance but distinct templates.
                var sharedVm = new TabItemVm("SharedHeaderOnly", "_Go", "SharedBodyOnly");
                var customGroupTemplate = new ControlTemplate(typeof(GroupBox));
                var customStack = new FrameworkElementFactory(typeof(StackPanel));
                var bodyFirstPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
                bodyFirstPresenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
                bodyFirstPresenter.SetValue(
                    ContentPresenter.ContentTemplateProperty,
                    new TemplateBindingExtension(ContentControl.ContentTemplateProperty)
                );
                var headerSecondPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
                headerSecondPresenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(HeaderedContentControl.HeaderProperty));
                headerSecondPresenter.SetValue(
                    ContentPresenter.ContentTemplateProperty,
                    new TemplateBindingExtension(HeaderedContentControl.HeaderTemplateProperty)
                );
                customStack.AppendChild(bodyFirstPresenter);
                customStack.AppendChild(headerSecondPresenter);
                customGroupTemplate.VisualTree = customStack;

                var bodyTemplateFactory = new FrameworkElementFactory(typeof(TextBlock));
                bodyTemplateFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(TabItemVm.Body)));
                var headerTemplateFactory = new FrameworkElementFactory(typeof(TextBlock));
                headerTemplateFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(TabItemVm.Title)));
                var sharedVmGroupBox = new GroupBox
                {
                    Template = customGroupTemplate,
                    Header = sharedVm,
                    HeaderTemplate = new DataTemplate { VisualTree = headerTemplateFactory },
                    Content = sharedVm,
                    ContentTemplate = new DataTemplate { VisualTree = bodyTemplateFactory },
                };
                AutomationProperties.SetAutomationId(sharedVmGroupBox, "SharedVmGroupBox");

                // MenuItem header isolation: ignore Icon text, InputGestureText, and submenu child items.
                var menu = new Menu();
                var richMenuItem = new MenuItem
                {
                    Header = new StackPanel { Children = { new TextBlock { Text = "Export" } } },
                    Icon = new TextBlock { Text = "IconGlyph" },
                    InputGestureText = "Ctrl+E",
                };
                richMenuItem.Items.Add(new MenuItem { Header = "SubmenuLeaf" });
                AutomationProperties.SetAutomationId(richMenuItem, "IsolatedMenuItem");
                menu.Items.Add(richMenuItem);

                var layoutGrid = new Grid();
                layoutGrid.Children.Add(new TextBlock { Text = "Child Label" });
                AutomationProperties.SetAutomationId(layoutGrid, "PlainLayoutGrid");

                panel.Children.Add(groupBox);
                panel.Children.Add(headerlessGroupBox);
                panel.Children.Add(expander);
                panel.Children.Add(collapsedHeaderGroupBox);
                panel.Children.Add(sharedVmGroupBox);
                panel.Children.Add(menu);
                panel.Children.Add(layoutGrid);
                return (panel, panel);
            },
            (_, _) =>
            {
                var tree = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 4000 });
                Assert.Equal("Group Title", FindByAutomationId(tree.Root, "RichGroupBox")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "HeaderlessGroupBox")?.Name);
                Assert.Equal("Expander Title", FindByAutomationId(tree.Root, "RichExpander")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "CollapsedHeaderGroupBox")?.Name);
                Assert.Equal("SharedHeaderOnly", FindByAutomationId(tree.Root, "SharedVmGroupBox")?.Name);
                Assert.Equal("Export", FindByAutomationId(tree.Root, "IsolatedMenuItem")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "PlainLayoutGrid")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "LayoutPanel")?.Name);
            }
        );
    }

    private static DataTemplate CreateRichItemTemplate()
    {
        var panelFactory = new FrameworkElementFactory(typeof(StackPanel));
        panelFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var titleFactory = new FrameworkElementFactory(typeof(TextBlock));
        titleFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(TemplateItemVm.Title)));

        var accessFactory = new FrameworkElementFactory(typeof(AccessText));
        accessFactory.SetBinding(AccessText.TextProperty, new Binding(nameof(TemplateItemVm.Action)));

        var hiddenFactory = new FrameworkElementFactory(typeof(TextBlock));
        hiddenFactory.SetValue(TextBlock.TextProperty, "CollapsedBadge");
        hiddenFactory.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);

        var passwordFactory = new FrameworkElementFactory(typeof(PasswordBox));

        panelFactory.AppendChild(titleFactory);
        panelFactory.AppendChild(accessFactory);
        panelFactory.AppendChild(hiddenFactory);
        panelFactory.AppendChild(passwordFactory);
        return new DataTemplate { VisualTree = panelFactory };
    }

    private static TreeNode? FindByAutomationId(TreeNode node, string automationId)
    {
        if (string.Equals(node.AutomationId, automationId, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var match = FindByAutomationId(child, automationId);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static List<TreeNode> FindAllByControlType(TreeNode root, string controlType)
    {
        var results = new List<TreeNode>();
        CollectByControlType(root, controlType, results);
        return results;
    }

    private static void CollectByControlType(TreeNode node, string controlType, List<TreeNode> results)
    {
        if (string.Equals(node.ControlType, controlType, StringComparison.Ordinal))
        {
            results.Add(node);
        }

        foreach (var child in node.Children)
        {
            CollectByControlType(child, controlType, results);
        }
    }

    private static void WithTempWindow<TState>(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        string title,
        Func<(UIElement Content, TState State)> build,
        Action<TState, Window> assert
    )
    {
        var (content, state) = build();
        var window = new Window
        {
            Title = title,
            Width = 360,
            Height = 420,
            Content = content,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            var id = windows.ListWindows().Windows.Single(w => w.Title == title).WindowId;
            windows.SwitchWindow(id);
            assert(state, window);
        }
        finally
        {
            windows.SwitchWindow(originalId);
            window.Close();
        }
    }

    private sealed class PlainPoco(string label)
    {
        public string Label { get; } = label;
    }

    private readonly struct PlainStruct(int id)
    {
        public int Id { get; } = id;
    }

    private sealed class PlainDependencyVm : DependencyObject;

    private class OverriddenPoco(string text)
    {
        private readonly string _text = text;

        public override string ToString() => _text;
    }

    private sealed class DerivedOverriddenPoco(string text) : OverriddenPoco(text);

    private sealed class StaticHiddenToStringPoco
    {
        public static new string ToString() => "StaticHidden";
    }

    private sealed class InstanceHiddenToStringPoco
    {
        public new string ToString() => "InstanceHidden";
    }

    private sealed class DerivedOverriddenWithStaticToStringPoco(string text) : OverriddenPoco(text)
    {
        public static new string ToString() => "DerivedStaticHidden";
    }

    private sealed class HiddenToStringHolderVm(StaticHiddenToStringPoco staticHidden, InstanceHiddenToStringPoco instanceHidden)
    {
        public StaticHiddenToStringPoco StaticHidden { get; } = staticHidden;

        public InstanceHiddenToStringPoco InstanceHidden { get; } = instanceHidden;
    }

    private readonly struct OverriddenStruct(string text)
    {
        private readonly string _text = text;

        public override string ToString() => _text;
    }

    private sealed record SampleRecord(string Name);

    private readonly record struct SampleRecordStruct(int Id);

    private sealed class ItemMeta(string label)
    {
        public string Label { get; } = label;
    }

    private sealed class ItemVm(string title, ItemMeta? meta, int count, DayOfWeek day, PlainStruct rawStruct)
    {
        public string Title { get; } = title;

        public ItemMeta? Meta { get; } = meta;

        public int Count { get; } = count;

        public DayOfWeek Day { get; } = day;

        public PlainStruct RawStruct { get; } = rawStruct;
    }

    private class TemplateItemVm(string title, string action)
    {
        public string Title { get; } = title;

        public string Action { get; } = action;
    }

    private sealed class TabItemVm(string title, string action, string body) : TemplateItemVm(title, action)
    {
        public string Body { get; } = body;
    }

    private sealed class ImplicitTemplateVm(string caption)
    {
        public string Caption { get; } = caption;
    }

    private sealed class TreeNodeDisplayVm(string title, params TreeNodeDisplayVm[] children)
    {
        public string Title { get; } = title;

        public IReadOnlyList<TreeNodeDisplayVm> Children { get; } = children;
    }

    private class BaseShadowVm
    {
        public int Value => 1;
    }

    private sealed class DerivedShadowVm : BaseShadowVm
    {
        public new string Value => "DerivedValue";
    }

    private sealed class IndexedAndThrowingVm
    {
        public string this[int index] => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string Exploding => throw new InvalidOperationException("Boom");
    }
}
