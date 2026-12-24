using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <see cref="WpfVisualTreeWalker"/> name fallback for icon+text buttons, icon-only tooltips, headered controls, and safety guards.
/// </summary>
public sealed class WpfButtonNameFallbackTests
{
    /// <summary>
    /// HasCustomToString excludes object and ValueType default implementations while accepting primitives, enums, and explicit overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CLR types covering object, ValueType, plain class, plain struct, int, DayOfWeek, custom class, and custom struct
    ///
    /// Steps:
    /// - Call WpfVisibleText.HasCustomToString on each type
    ///
    /// Expected:
    /// - object, ValueType, PlainClass, and PlainStruct return false
    /// - int, DayOfWeek, CustomToStringClass, and CustomToStringStruct return true
    /// </remarks>
    [Fact]
    public void HasCustomToString_ObjectAndValueTypeDefaults_ReturnFalse()
    {
        Assert.False(WpfVisibleText.HasCustomToString(typeof(object)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(ValueType)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(PlainClass)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(PlainStruct)));
        Assert.True(WpfVisibleText.HasCustomToString(typeof(int)));
        Assert.True(WpfVisibleText.HasCustomToString(typeof(DayOfWeek)));
        Assert.True(WpfVisibleText.HasCustomToString(typeof(CustomToStringClass)));
        Assert.True(WpfVisibleText.HasCustomToString(typeof(CustomToStringStruct)));
    }

    /// <summary>
    /// HasCustomToString returns false for static or non-override instance hiding ToString declarations while preserving inherited overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CLR types declaring public static new string ToString(), public new string ToString(), public new virtual string ToString() (plus a subclass overriding that new virtual slot), and a derived type inheriting an object.ToString override alongside a static new ToString()
    ///
    /// Steps:
    /// - Call WpfVisibleText.HasCustomToString on each type
    ///
    /// Expected:
    /// - Static hiding and non-override instance hiding classes and structs return false
    /// - DerivedOverrideWithStaticNewClass returns true because its inherited object.ToString override runs for instance calls
    /// </remarks>
    [Fact]
    public void HasCustomToString_StaticAndHidingNewToString_ReturnFalse()
    {
        Assert.False(WpfVisibleText.HasCustomToString(typeof(StaticNewToStringClass)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(StaticNewToStringStruct)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(InstanceNewToStringClass)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(InstanceNewToStringStruct)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(VirtualNewToStringClass)));
        Assert.False(WpfVisibleText.HasCustomToString(typeof(DerivedVirtualNewToStringClass)));
        Assert.True(WpfVisibleText.HasCustomToString(typeof(DerivedOverrideWithStaticNewClass)));
    }

    /// <summary>
    /// ExtractStaticToolTipText ignores static and non-override instance hiding ToString declarations without leaking CLR type names.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread with static new, instance new, and new virtual (plus subclass override) ToString class and struct payloads (direct and wrapped in ToolTip), plus a derived type that inherits an object.ToString override alongside a static new ToString
    ///
    /// Steps:
    /// - Call WpfVisibleText.ExtractStaticToolTipText on each payload
    ///
    /// Expected:
    /// - Static hiding and non-override instance hiding payloads return an empty string instead of the CLR type name
    /// - DerivedOverrideWithStaticNewClass returns its inherited override text
    /// </remarks>
    [StaFact]
    public void ExtractStaticToolTipText_StaticAndHidingNewToString_ReturnsEmptyString()
    {
        try
        {
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new StaticNewToStringClass()));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new StaticNewToStringClass() }));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new StaticNewToStringStruct(1)));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new InstanceNewToStringClass()));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new InstanceNewToStringClass() }));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new InstanceNewToStringStruct(2)));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new VirtualNewToStringClass()));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new DerivedVirtualNewToStringClass()));
            Assert.Equal("InheritedOverride", WpfVisibleText.ExtractStaticToolTipText(new DerivedOverrideWithStaticNewClass("InheritedOverride")));
        }
        finally
        {
            WpfTestDispatcher.ShutdownCurrent();
        }
    }

    /// <summary>
    /// StripAccessKey turns doubled underscores into literal underscores and removes only the first single access-key underscore.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - InlineData covering null, empty, plain text, single underscore, doubled underscore, mixed underscores, and trailing underscore
    ///
    /// Steps:
    /// - Call WpfVisibleText.StripAccessKey for each input
    ///
    /// Expected:
    /// - Returned string matches WPF access-key conventions
    /// </remarks>
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Save", "Save")]
    [InlineData("_Save", "Save")]
    [InlineData("__Literal", "_Literal")]
    [InlineData("_Save_As", "Save_As")]
    [InlineData("__Raw__Key", "_Raw_Key")]
    [InlineData("Save_", "Save_")]
    public void StripAccessKey_WpfConventions_ReturnsExpectedText(string? input, string expected)
    {
        Assert.Equal(expected, WpfVisibleText.StripAccessKey(input));
    }

    /// <summary>
    /// ExtractStaticToolTipText reads supported static tooltip text and rejects PasswordBox, hidden visuals, non-text controls, un-overridden types, and over-depth chains.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread with static string, ToolTip, TextBlock, AccessText, ContentControl, StackPanel, PasswordBox, collapsed TextBlock, Rectangle, ProgressBar, plain class/struct, custom-ToString class/struct, and over-depth ContentControl tooltips
    ///
    /// Steps:
    /// - Call WpfVisibleText.ExtractStaticToolTipText on each tooltip payload
    ///
    /// Expected:
    /// - Supported text shapes return trimmed text (stripping underscores only on AccessText)
    /// - PasswordBox, collapsed visuals, non-text visuals, ProgressBar, un-overridden class/struct, and over-depth chains return empty string
    /// </remarks>
    [StaFact]
    public void ExtractStaticToolTipText_SupportedAndGuardedPayloads_ReturnsExpectedText()
    {
        try
        {
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(null));
            Assert.Equal("Refresh", WpfVisibleText.ExtractStaticToolTipText("  Refresh  "));
            Assert.Equal("save_as", WpfVisibleText.ExtractStaticToolTipText("save_as"));
            Assert.Equal("Delete item", WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = "Delete item" }));
            Assert.Equal("Close tab", WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new TextBlock { Text = "Close tab" } }));
            Assert.Equal("Print", WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new AccessText { Text = "_Print" } }));
            Assert.Equal("Zoom in", WpfVisibleText.ExtractStaticToolTipText(new ContentControl { Content = new TextBlock { Text = "Zoom in" } }));

            var richPanel = new StackPanel();
            richPanel.Children.Add(CreateIconPath());
            richPanel.Children.Add(new TextBlock { Text = "Save" });
            richPanel.Children.Add(new TextBlock { Text = "Ctrl+S" });
            Assert.Equal("Save Ctrl+S", WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = richPanel }));

            Assert.Equal("Upload", WpfVisibleText.ExtractStaticToolTipText(new CustomToStringClass("Upload")));
            Assert.Equal("Download", WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new CustomToStringStruct("Download") }));

            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new PasswordBox { Password = "s3cr3t" } }));
            Assert.Equal(
                string.Empty,
                WpfVisibleText.ExtractStaticToolTipText(
                    new ToolTip
                    {
                        Content = new TextBlock { Text = "HiddenTip", Visibility = Visibility.Collapsed },
                    }
                )
            );
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new Rectangle { Width = 12, Height = 12 }));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new ProgressBar() }));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new PlainClass()));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new PlainStruct(7)));
            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(new ToolTip { Content = new PlainStruct(9) }));

            object deepTipContent = new TextBlock { Text = "TooDeepTip" };
            for (var i = 0; i < WpfVisibleText.MaxDepth + 2; i++)
            {
                deepTipContent = new ContentControl { Content = deepTipContent };
            }

            Assert.Equal(string.Empty, WpfVisibleText.ExtractStaticToolTipText(deepTipContent));
        }
        finally
        {
            WpfTestDispatcher.ShutdownCurrent();
        }
    }

    /// <summary>
    /// Runs shown-window visual-tree name fallback checks inside the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="originalWindow">Main window owned by <see cref="WpfUiCaptureTests"/>.</param>
    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);

        ExerciseExplicitAutomationPropertiesName();
        ExerciseDirectStringAndAccessTextPrecedence();
        ExerciseIconAndTextButtons();
        ExerciseHiddenDescendantsAndPasswordBox();
        ExerciseIconOnlyToolTipFallback();
        ExerciseStructAndClassContent();
        ExerciseButtonBaseSubclasses();
        ExerciseHeaderedControlsHeaderOnly();
        ExerciseLayoutContainersAndPlainContentControl();
        ExerciseDepthAndNodeCaps();
    }

    private static void ExerciseExplicitAutomationPropertiesName()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var directButton = new Button
                {
                    Content = "Direct",
                    ToolTip = "Tip",
                    Name = "DirectElem",
                };
                AutomationProperties.SetAutomationId(directButton, "DirectAutoBtn");
                AutomationProperties.SetName(directButton, "Explicit Direct");

                var iconTextButton = new Button
                {
                    Content = CreateIconTextPanel("Visual Label"),
                    ToolTip = "Icon Tip",
                    Name = "IconElem",
                };
                AutomationProperties.SetAutomationId(iconTextButton, "IconAutoBtn");
                AutomationProperties.SetName(iconTextButton, "Explicit Icon");

                var groupBox = new GroupBox
                {
                    Header = CreateIconTextPanel("Header Label"),
                    Content = new TextBlock { Text = "Body Label" },
                };
                AutomationProperties.SetAutomationId(groupBox, "AutoGroupBox");
                AutomationProperties.SetName(groupBox, "Explicit Group");

                panel.Children.Add(directButton);
                panel.Children.Add(iconTextButton);
                panel.Children.Add(groupBox);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Explicit Direct", FindByAutomationId(tree.Root, "DirectAutoBtn")?.Name);
                Assert.Equal("Explicit Icon", FindByAutomationId(tree.Root, "IconAutoBtn")?.Name);
                Assert.Equal("Explicit Group", FindByAutomationId(tree.Root, "AutoGroupBox")?.Name);
            }
        );
    }

    private static void ExerciseDirectStringAndAccessTextPrecedence()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var mnemonicButton = new Button { Content = "_Save", ToolTip = "Save tooltip" };
                AutomationProperties.SetAutomationId(mnemonicButton, "DirectMnemonicBtn");

                var escapedButton = new Button { Content = "__Literal", ToolTip = "Literal tooltip" };
                AutomationProperties.SetAutomationId(escapedButton, "DirectEscapedBtn");

                var accessTextButton = new Button
                {
                    Content = new AccessText { Text = "_Open" },
                    ToolTip = "Open tooltip",
                };
                AutomationProperties.SetAutomationId(accessTextButton, "DirectAccessTextBtn");

                var whitespaceButton = new Button { Content = "   ", ToolTip = "Blank Fallback" };
                AutomationProperties.SetAutomationId(whitespaceButton, "WhitespaceContentBtn");

                var collapsedAccessButton = new Button
                {
                    Content = new AccessText { Text = "_Hidden", Visibility = Visibility.Collapsed },
                    ToolTip = "Collapsed Fallback",
                };
                AutomationProperties.SetAutomationId(collapsedAccessButton, "CollapsedAccessBtn");

                panel.Children.Add(mnemonicButton);
                panel.Children.Add(escapedButton);
                panel.Children.Add(accessTextButton);
                panel.Children.Add(whitespaceButton);
                panel.Children.Add(collapsedAccessButton);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Save", FindByAutomationId(tree.Root, "DirectMnemonicBtn")?.Name);
                Assert.Equal("_Literal", FindByAutomationId(tree.Root, "DirectEscapedBtn")?.Name);
                Assert.Equal("Open", FindByAutomationId(tree.Root, "DirectAccessTextBtn")?.Name);
                Assert.Equal("Blank Fallback", FindByAutomationId(tree.Root, "WhitespaceContentBtn")?.Name);
                Assert.Equal("Collapsed Fallback", FindByAutomationId(tree.Root, "CollapsedAccessBtn")?.Name);
            }
        );
    }

    private static void ExerciseIconAndTextButtons()
    {
        Button? saveButton = null;

        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                saveButton = new Button { Content = CreateIconTextPanel("Save"), ToolTip = "Save tooltip" };
                AutomationProperties.SetAutomationId(saveButton, "IconTextBlockBtn");

                var accessPanel = new StackPanel { Orientation = Orientation.Horizontal };
                accessPanel.Children.Add(CreateIconPath());
                accessPanel.Children.Add(new AccessText { Text = "_Export" });
                var accessButton = new Button { Content = accessPanel, ToolTip = "Export tooltip" };
                AutomationProperties.SetAutomationId(accessButton, "IconAccessTextBtn");

                var escapedAccessPanel = new StackPanel { Orientation = Orientation.Horizontal };
                escapedAccessPanel.Children.Add(CreateIconPath());
                escapedAccessPanel.Children.Add(new AccessText { Text = "__Raw__Key" });
                var escapedAccessButton = new Button { Content = escapedAccessPanel };
                AutomationProperties.SetAutomationId(escapedAccessButton, "IconEscapedAccessBtn");

                var mixedAccessPanel = new StackPanel { Orientation = Orientation.Horizontal };
                mixedAccessPanel.Children.Add(CreateIconPath());
                mixedAccessPanel.Children.Add(new AccessText { Text = "_Save_As" });
                var mixedAccessButton = new Button { Content = mixedAccessPanel };
                AutomationProperties.SetAutomationId(mixedAccessButton, "IconMixedAccessBtn");

                var multiPanel = new StackPanel { Orientation = Orientation.Horizontal };
                multiPanel.Children.Add(new TextBlock { Text = "  Save  " });
                multiPanel.Children.Add(new TextBlock { Text = "   " });
                multiPanel.Children.Add(new TextBlock { Text = "Save" });
                multiPanel.Children.Add(new TextBlock { Text = "All  " });
                var multiButton = new Button { Content = multiPanel };
                AutomationProperties.SetAutomationId(multiButton, "MultiSegmentBtn");

                var inlineText = new TextBlock();
                inlineText.Inlines.Add(new Run("Save "));
                inlineText.Inlines.Add(new Bold(new Run("Now")));
                var inlineButton = new Button { Content = inlineText };
                AutomationProperties.SetAutomationId(inlineButton, "InlineTextBtn");

                var templatedButton = new Button
                {
                    Content = new LabelModel("Sync"),
                    ContentTemplate = CreateBoundLabelTemplate(),
                    ToolTip = "Sync tooltip",
                };
                AutomationProperties.SetAutomationId(templatedButton, "TemplatedIconBtn");

                panel.Children.Add(saveButton);
                panel.Children.Add(accessButton);
                panel.Children.Add(escapedAccessButton);
                panel.Children.Add(mixedAccessButton);
                panel.Children.Add(multiButton);
                panel.Children.Add(inlineButton);
                panel.Children.Add(templatedButton);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Save", FindByAutomationId(tree.Root, "IconTextBlockBtn")?.Name);
                Assert.Equal("Export", FindByAutomationId(tree.Root, "IconAccessTextBtn")?.Name);
                Assert.Equal("_Raw_Key", FindByAutomationId(tree.Root, "IconEscapedAccessBtn")?.Name);
                Assert.Equal("Save_As", FindByAutomationId(tree.Root, "IconMixedAccessBtn")?.Name);
                Assert.Equal("Save All", FindByAutomationId(tree.Root, "MultiSegmentBtn")?.Name);
                Assert.Equal("Save Now", FindByAutomationId(tree.Root, "InlineTextBtn")?.Name);
                Assert.Equal("Sync", FindByAutomationId(tree.Root, "TemplatedIconBtn")?.Name);

                var resolved = WpfVisualTreeWalker.Resolve(window, new ElementSelector { Name = "Save", ControlType = nameof(Button) });
                Assert.Same(saveButton, resolved.Target);
            }
        );
    }

    private static void ExerciseHiddenDescendantsAndPasswordBox()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var mixedContent = new StackPanel();
                mixedContent.Children.Add(new TextBlock { Text = "Shown" });
                mixedContent.Children.Add(new TextBlock { Text = "CollapsedLeaf", Visibility = Visibility.Collapsed });
                mixedContent.Children.Add(new TextBlock { Text = "HiddenLeaf", Visibility = Visibility.Hidden });
                mixedContent.Children.Add(
                    new Border
                    {
                        Visibility = Visibility.Collapsed,
                        Child = new TextBlock { Text = "NestedCollapsed" },
                    }
                );
                var hiddenSubPanel = new StackPanel { Visibility = Visibility.Hidden };
                hiddenSubPanel.Children.Add(new TextBlock { Text = "NestedHidden" });
                mixedContent.Children.Add(hiddenSubPanel);
                mixedContent.Children.Add(new PasswordBox { Password = "s3cr3t" });

                var mixedButton = new Button { Content = mixedContent };
                AutomationProperties.SetAutomationId(mixedButton, "MixedVisibilityBtn");

                var passwordWithTipPanel = new StackPanel();
                passwordWithTipPanel.Children.Add(new TextBlock { Text = "CollapsedOnly", Visibility = Visibility.Collapsed });
                passwordWithTipPanel.Children.Add(new PasswordBox { Password = "s3cr3t" });
                var passwordWithTipButton = new Button { Content = passwordWithTipPanel, ToolTip = "Lock" };
                AutomationProperties.SetAutomationId(passwordWithTipButton, "PasswordWithTipBtn");

                var passwordOnlyButton = new Button { Content = new PasswordBox { Password = "s3cr3t" } };
                AutomationProperties.SetAutomationId(passwordOnlyButton, "PasswordOnlyBtn");

                var passwordTipButton = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new PasswordBox { Password = "s3cr3t" } },
                };
                AutomationProperties.SetAutomationId(passwordTipButton, "PasswordTipBtn");

                var collapsedTipButton = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip
                    {
                        Content = new TextBlock { Text = "HiddenTip", Visibility = Visibility.Collapsed },
                    },
                };
                AutomationProperties.SetAutomationId(collapsedTipButton, "CollapsedTipBtn");

                panel.Children.Add(mixedButton);
                panel.Children.Add(passwordWithTipButton);
                panel.Children.Add(passwordOnlyButton);
                panel.Children.Add(passwordTipButton);
                panel.Children.Add(collapsedTipButton);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Shown", FindByAutomationId(tree.Root, "MixedVisibilityBtn")?.Name);
                Assert.Equal("Lock", FindByAutomationId(tree.Root, "PasswordWithTipBtn")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "PasswordOnlyBtn")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "PasswordTipBtn")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "CollapsedTipBtn")?.Name);
            }
        );
    }

    private static void ExerciseIconOnlyToolTipFallback()
    {
        Button? refreshButton = null;

        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                refreshButton = new Button { Content = CreateIconPath(), ToolTip = "  Refresh  " };
                AutomationProperties.SetAutomationId(refreshButton, "StringTipBtn");

                var literalUnderscoreTip = new Button { Content = CreateIconPath(), ToolTip = "save_as" };
                AutomationProperties.SetAutomationId(literalUnderscoreTip, "LiteralUnderscoreTipBtn");

                var toolTipString = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = "Delete item" },
                };
                AutomationProperties.SetAutomationId(toolTipString, "ToolTipStringBtn");

                var toolTipTextBlock = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new TextBlock { Text = "Close tab" } },
                };
                AutomationProperties.SetAutomationId(toolTipTextBlock, "ToolTipTextBlockBtn");

                var toolTipAccessText = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new AccessText { Text = "_Print" } },
                };
                AutomationProperties.SetAutomationId(toolTipAccessText, "ToolTipAccessTextBtn");

                var contentControlTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ContentControl { Content = new TextBlock { Text = "Zoom in" } },
                };
                AutomationProperties.SetAutomationId(contentControlTip, "ContentControlTipBtn");

                var richTipPanel = new StackPanel();
                richTipPanel.Children.Add(CreateIconPath());
                richTipPanel.Children.Add(new TextBlock { Text = "Save" });
                richTipPanel.Children.Add(new TextBlock { Text = "Ctrl+S" });
                var richToolTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = richTipPanel },
                };
                AutomationProperties.SetAutomationId(richToolTip, "RichToolTipBtn");

                var customClassTip = new Button { Content = CreateIconPath(), ToolTip = new CustomToStringClass("Upload") };
                AutomationProperties.SetAutomationId(customClassTip, "CustomClassTipBtn");

                var customStructTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new CustomToStringStruct("Download") },
                };
                AutomationProperties.SetAutomationId(customStructTip, "CustomStructTipBtn");

                var shapeTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new Rectangle { Width = 12, Height = 12 },
                    Name = "ShapeFallback",
                };
                AutomationProperties.SetAutomationId(shapeTip, "ShapeTipBtn");

                var progressTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new ProgressBar() },
                    Name = "ProgressFallback",
                };
                AutomationProperties.SetAutomationId(progressTip, "ProgressTipBtn");

                var plainClassTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new PlainClass(),
                    Name = "PlainClassFallback",
                };
                AutomationProperties.SetAutomationId(plainClassTip, "PlainClassTipBtn");

                var plainStructTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new PlainStruct(7) },
                    Name = "PlainStructFallback",
                };
                AutomationProperties.SetAutomationId(plainStructTip, "PlainStructTipBtn");

                var staticNewTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new StaticNewToStringClass(),
                    Name = "StaticNewTipFallback",
                };
                AutomationProperties.SetAutomationId(staticNewTip, "StaticNewTipBtn");

                var instanceNewTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = new ToolTip { Content = new InstanceNewToStringClass() },
                    Name = "InstanceNewTipFallback",
                };
                AutomationProperties.SetAutomationId(instanceNewTip, "InstanceNewTipBtn");

                object deepTipContent = new TextBlock { Text = "TooDeepTip" };
                for (var i = 0; i < WpfVisibleText.MaxDepth + 2; i++)
                {
                    deepTipContent = new ContentControl { Content = deepTipContent };
                }

                var deepTip = new Button
                {
                    Content = CreateIconPath(),
                    ToolTip = deepTipContent,
                    Name = "DeepTipFallback",
                };
                AutomationProperties.SetAutomationId(deepTip, "DeepTipBtn");

                panel.Children.Add(refreshButton);
                panel.Children.Add(literalUnderscoreTip);
                panel.Children.Add(toolTipString);
                panel.Children.Add(toolTipTextBlock);
                panel.Children.Add(toolTipAccessText);
                panel.Children.Add(contentControlTip);
                panel.Children.Add(richToolTip);
                panel.Children.Add(customClassTip);
                panel.Children.Add(customStructTip);
                panel.Children.Add(shapeTip);
                panel.Children.Add(progressTip);
                panel.Children.Add(plainClassTip);
                panel.Children.Add(plainStructTip);
                panel.Children.Add(staticNewTip);
                panel.Children.Add(instanceNewTip);
                panel.Children.Add(deepTip);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Refresh", FindByAutomationId(tree.Root, "StringTipBtn")?.Name);
                Assert.Equal("save_as", FindByAutomationId(tree.Root, "LiteralUnderscoreTipBtn")?.Name);
                Assert.Equal("Delete item", FindByAutomationId(tree.Root, "ToolTipStringBtn")?.Name);
                Assert.Equal("Close tab", FindByAutomationId(tree.Root, "ToolTipTextBlockBtn")?.Name);
                Assert.Equal("Print", FindByAutomationId(tree.Root, "ToolTipAccessTextBtn")?.Name);
                Assert.Equal("Zoom in", FindByAutomationId(tree.Root, "ContentControlTipBtn")?.Name);
                Assert.Equal("Save Ctrl+S", FindByAutomationId(tree.Root, "RichToolTipBtn")?.Name);
                Assert.Equal("Upload", FindByAutomationId(tree.Root, "CustomClassTipBtn")?.Name);
                Assert.Equal("Download", FindByAutomationId(tree.Root, "CustomStructTipBtn")?.Name);
                Assert.Equal("ShapeFallback", FindByAutomationId(tree.Root, "ShapeTipBtn")?.Name);
                Assert.Equal("ProgressFallback", FindByAutomationId(tree.Root, "ProgressTipBtn")?.Name);
                Assert.Equal("PlainClassFallback", FindByAutomationId(tree.Root, "PlainClassTipBtn")?.Name);
                Assert.Equal("PlainStructFallback", FindByAutomationId(tree.Root, "PlainStructTipBtn")?.Name);
                Assert.Equal("StaticNewTipFallback", FindByAutomationId(tree.Root, "StaticNewTipBtn")?.Name);
                Assert.Equal("InstanceNewTipFallback", FindByAutomationId(tree.Root, "InstanceNewTipBtn")?.Name);
                Assert.Equal("DeepTipFallback", FindByAutomationId(tree.Root, "DeepTipBtn")?.Name);

                var resolved = WpfVisualTreeWalker.Resolve(window, new ElementSelector { Name = "Refresh", ControlType = nameof(Button) });
                Assert.Same(refreshButton, resolved.Target);
            }
        );
    }

    private static void ExerciseStructAndClassContent()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var plainStructWithTip = new Button { Content = new PlainStruct(1), ToolTip = "Struct Fallback" };
                AutomationProperties.SetAutomationId(plainStructWithTip, "PlainStructWithTipBtn");

                var plainStructNoTip = new Button { Content = new PlainStruct(2), Name = "StructNamed" };
                AutomationProperties.SetAutomationId(plainStructNoTip, "PlainStructNoTipBtn");

                var plainClassWithTip = new Button { Content = new PlainClass(), ToolTip = "Class Fallback" };
                AutomationProperties.SetAutomationId(plainClassWithTip, "PlainClassWithTipBtn");

                var staticNewClassWithTip = new Button { Content = new StaticNewToStringClass(), ToolTip = "Static New Fallback" };
                AutomationProperties.SetAutomationId(staticNewClassWithTip, "StaticNewClassWithTipBtn");

                var instanceNewClassWithTip = new Button { Content = new InstanceNewToStringClass(), ToolTip = "Instance New Fallback" };
                AutomationProperties.SetAutomationId(instanceNewClassWithTip, "InstanceNewClassWithTipBtn");

                var templatedStructIcon = new Button
                {
                    Content = new PlainStruct(3),
                    ContentTemplate = CreateIconOnlyTemplate(),
                    ToolTip = "Templated Struct Icon",
                };
                AutomationProperties.SetAutomationId(templatedStructIcon, "TemplatedStructIconBtn");

                var customStructDefaultPresenter = new Button { Content = new CustomToStringStruct("Custom Struct") };
                AutomationProperties.SetAutomationId(customStructDefaultPresenter, "CustomStructBtn");

                var customStructIconTemplate = new Button
                {
                    Content = new CustomToStringStruct("Hidden By Template"),
                    ContentTemplate = CreateIconOnlyTemplate(),
                    ToolTip = "Icon Template Tip",
                };
                AutomationProperties.SetAutomationId(customStructIconTemplate, "CustomStructIconBtn");

                panel.Children.Add(plainStructWithTip);
                panel.Children.Add(plainStructNoTip);
                panel.Children.Add(plainClassWithTip);
                panel.Children.Add(staticNewClassWithTip);
                panel.Children.Add(instanceNewClassWithTip);
                panel.Children.Add(templatedStructIcon);
                panel.Children.Add(customStructDefaultPresenter);
                panel.Children.Add(customStructIconTemplate);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Struct Fallback", FindByAutomationId(tree.Root, "PlainStructWithTipBtn")?.Name);
                Assert.Equal("StructNamed", FindByAutomationId(tree.Root, "PlainStructNoTipBtn")?.Name);
                Assert.Equal("Class Fallback", FindByAutomationId(tree.Root, "PlainClassWithTipBtn")?.Name);
                Assert.Equal("Static New Fallback", FindByAutomationId(tree.Root, "StaticNewClassWithTipBtn")?.Name);
                Assert.Equal("Instance New Fallback", FindByAutomationId(tree.Root, "InstanceNewClassWithTipBtn")?.Name);
                Assert.Equal("Templated Struct Icon", FindByAutomationId(tree.Root, "TemplatedStructIconBtn")?.Name);
                Assert.Equal("Custom Struct", FindByAutomationId(tree.Root, "CustomStructBtn")?.Name);
                Assert.Equal("Icon Template Tip", FindByAutomationId(tree.Root, "CustomStructIconBtn")?.Name);
            }
        );
    }

    private static void ExerciseButtonBaseSubclasses()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var toggleText = new ToggleButton { Content = CreateIconTextPanel("Pin") };
                AutomationProperties.SetAutomationId(toggleText, "ToggleText");

                var toggleIcon = new ToggleButton { Content = CreateIconPath(), ToolTip = "Bold" };
                AutomationProperties.SetAutomationId(toggleIcon, "ToggleIcon");

                var checkText = new CheckBox { Content = CreateIconTextPanel("Dark Mode") };
                AutomationProperties.SetAutomationId(checkText, "CheckText");

                var checkIcon = new CheckBox { Content = CreateIconPath(), ToolTip = "Mute" };
                AutomationProperties.SetAutomationId(checkIcon, "CheckIcon");

                var radioText = new RadioButton { Content = CreateIconTextPanel("Grid View") };
                AutomationProperties.SetAutomationId(radioText, "RadioText");

                var radioIcon = new RadioButton { Content = CreateIconPath(), ToolTip = "Align Left" };
                AutomationProperties.SetAutomationId(radioIcon, "RadioIcon");

                var repeatText = new RepeatButton { Content = CreateIconTextPanel("Step Up") };
                AutomationProperties.SetAutomationId(repeatText, "RepeatText");

                var repeatIcon = new RepeatButton { Content = CreateIconPath(), ToolTip = "Increment" };
                AutomationProperties.SetAutomationId(repeatIcon, "RepeatIcon");

                panel.Children.Add(toggleText);
                panel.Children.Add(toggleIcon);
                panel.Children.Add(checkText);
                panel.Children.Add(checkIcon);
                panel.Children.Add(radioText);
                panel.Children.Add(radioIcon);
                panel.Children.Add(repeatText);
                panel.Children.Add(repeatIcon);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Pin", FindByAutomationId(tree.Root, "ToggleText")?.Name);
                Assert.Equal("Bold", FindByAutomationId(tree.Root, "ToggleIcon")?.Name);
                Assert.Equal("Dark Mode", FindByAutomationId(tree.Root, "CheckText")?.Name);
                Assert.Equal("Mute", FindByAutomationId(tree.Root, "CheckIcon")?.Name);
                Assert.Equal("Grid View", FindByAutomationId(tree.Root, "RadioText")?.Name);
                Assert.Equal("Align Left", FindByAutomationId(tree.Root, "RadioIcon")?.Name);
                Assert.Equal("Step Up", FindByAutomationId(tree.Root, "RepeatText")?.Name);
                Assert.Equal("Increment", FindByAutomationId(tree.Root, "RepeatIcon")?.Name);
            }
        );
    }

    private static void ExerciseHeaderedControlsHeaderOnly()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                var visualGroup = new GroupBox
                {
                    Header = CreateIconTextPanel("Group Header"),
                    Content = new TextBlock { Text = "Group Body" },
                };
                AutomationProperties.SetAutomationId(visualGroup, "VisualGroupBox");

                var templatedGroup = new GroupBox
                {
                    Header = new LabelModel("Templated Group"),
                    HeaderTemplate = CreateBoundLabelTemplate(),
                    Content = new TextBlock { Text = "Templated Group Body" },
                };
                AutomationProperties.SetAutomationId(templatedGroup, "TemplatedGroupBox");

                var iconGroupWithTip = new GroupBox
                {
                    Header = CreateIconPath(),
                    Content = new TextBlock { Text = "Hidden From Header" },
                    ToolTip = "Group Tip Should Not Be Used",
                };
                AutomationProperties.SetAutomationId(iconGroupWithTip, "IconGroupBox");

                var visualExpander = new Expander
                {
                    IsExpanded = true,
                    Header = CreateIconTextPanel("Expander Header"),
                    Content = new TextBlock { Text = "Expander Body" },
                };
                AutomationProperties.SetAutomationId(visualExpander, "VisualExpander");

                var templatedExpander = new Expander
                {
                    IsExpanded = true,
                    Header = new LabelModel("Templated Expander"),
                    HeaderTemplate = CreateBoundLabelTemplate(),
                    Content = new TextBlock { Text = "Templated Expander Body" },
                };
                AutomationProperties.SetAutomationId(templatedExpander, "TemplatedExpander");

                var menu = new Menu();
                var visualMenuItem = new MenuItem
                {
                    Header = CreateIconTextPanel("Menu Header"),
                    Icon = new TextBlock { Text = "Glyph" },
                    InputGestureText = "Ctrl+M",
                };
                visualMenuItem.Items.Add(new MenuItem { Header = "Submenu Child" });
                AutomationProperties.SetAutomationId(visualMenuItem, "VisualMenuItem");

                var templatedMenuItem = new MenuItem
                {
                    Header = new LabelModel("Templated Menu"),
                    HeaderTemplate = CreateBoundLabelTemplate(),
                    InputGestureText = "Ctrl+T",
                };
                templatedMenuItem.Items.Add(new MenuItem { Header = "Templated Submenu" });
                AutomationProperties.SetAutomationId(templatedMenuItem, "TemplatedMenuItem");
                menu.Items.Add(visualMenuItem);
                menu.Items.Add(templatedMenuItem);

                var tabControl = new TabControl();
                var visualTabItem = new TabItem
                {
                    Header = CreateIconTextPanel("Tab Header"),
                    Content = new TextBlock { Text = "Tab Body" },
                };
                AutomationProperties.SetAutomationId(visualTabItem, "VisualTabItem");
                tabControl.Items.Add(visualTabItem);

                var treeView = new TreeView();
                var visualTreeItem = new TreeViewItem { IsExpanded = true, Header = CreateIconTextPanel("Tree Header") };
                visualTreeItem.Items.Add(new TreeViewItem { Header = "Tree Child" });
                AutomationProperties.SetAutomationId(visualTreeItem, "VisualTreeItem");

                var templatedTreeItem = new TreeViewItem
                {
                    IsExpanded = true,
                    Header = new LabelModel("Templated Tree"),
                    HeaderTemplate = CreateBoundLabelTemplate(),
                };
                templatedTreeItem.Items.Add(new TreeViewItem { Header = "Templated Child" });
                AutomationProperties.SetAutomationId(templatedTreeItem, "TemplatedTreeItem");
                treeView.Items.Add(visualTreeItem);
                treeView.Items.Add(templatedTreeItem);

                var toolBar = new ToolBar();
                AutomationProperties.SetAutomationId(toolBar, "HeaderlessToolBar");
                toolBar.Items.Add(new Button { Content = "Toolbar Save" });

                panel.Children.Add(visualGroup);
                panel.Children.Add(templatedGroup);
                panel.Children.Add(iconGroupWithTip);
                panel.Children.Add(visualExpander);
                panel.Children.Add(templatedExpander);
                panel.Children.Add(menu);
                panel.Children.Add(tabControl);
                panel.Children.Add(treeView);
                panel.Children.Add(toolBar);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal("Group Header", FindByAutomationId(tree.Root, "VisualGroupBox")?.Name);
                Assert.Equal("Templated Group", FindByAutomationId(tree.Root, "TemplatedGroupBox")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "IconGroupBox")?.Name);
                Assert.Equal("Expander Header", FindByAutomationId(tree.Root, "VisualExpander")?.Name);
                Assert.Equal("Templated Expander", FindByAutomationId(tree.Root, "TemplatedExpander")?.Name);
                Assert.Equal("Menu Header", FindByAutomationId(tree.Root, "VisualMenuItem")?.Name);
                Assert.Equal("Templated Menu", FindByAutomationId(tree.Root, "TemplatedMenuItem")?.Name);
                Assert.Equal("Tab Header", FindByAutomationId(tree.Root, "VisualTabItem")?.Name);
                Assert.Equal("Tree Header", FindByAutomationId(tree.Root, "VisualTreeItem")?.Name);
                Assert.Equal("Templated Tree", FindByAutomationId(tree.Root, "TemplatedTreeItem")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "HeaderlessToolBar")?.Name);
            }
        );
    }

    private static void ExerciseLayoutContainersAndPlainContentControl()
    {
        RunInShownWindow(
            () =>
            {
                var root = new StackPanel();

                var childPanel = new StackPanel { ToolTip = "Panel Tip" };
                AutomationProperties.SetAutomationId(childPanel, "ChildStackPanel");
                childPanel.Children.Add(new TextBlock { Text = "Alpha" });
                childPanel.Children.Add(new TextBlock { Text = "Beta" });

                var grid = new Grid { ToolTip = "Grid Tip" };
                AutomationProperties.SetAutomationId(grid, "ChildGrid");
                grid.Children.Add(new TextBlock { Text = "Gamma" });

                var border = new Border
                {
                    ToolTip = "Border Tip",
                    Child = new TextBlock { Text = "Delta" },
                };
                AutomationProperties.SetAutomationId(border, "ChildBorder");

                var plainContent = new ContentControl { Content = CreateIconPath(), ToolTip = "Content Tip" };
                AutomationProperties.SetAutomationId(plainContent, "PlainContentControl");

                root.Children.Add(childPanel);
                root.Children.Add(grid);
                root.Children.Add(border);
                root.Children.Add(plainContent);
                return root;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());

                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "ChildStackPanel")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "ChildGrid")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "ChildBorder")?.Name);
                Assert.Equal(string.Empty, FindByAutomationId(tree.Root, "PlainContentControl")?.Name);
            }
        );
    }

    private static void ExerciseDepthAndNodeCaps()
    {
        RunInShownWindow(
            () =>
            {
                var panel = new StackPanel();

                FrameworkElement deepInner = new TextBlock { Text = "TooDeep" };
                for (var i = 0; i < WpfVisibleText.MaxDepth + 2; i++)
                {
                    deepInner = new Border { Child = deepInner };
                }

                var deepButton = new Button { Content = deepInner, ToolTip = "Depth Fallback" };
                AutomationProperties.SetAutomationId(deepButton, "DeepCapBtn");

                var widePanel = new StackPanel();
                for (var i = 0; i < WpfVisibleText.MaxNodes + 10; i++)
                {
                    widePanel.Children.Add(new Border());
                }

                widePanel.Children.Add(new TextBlock { Text = "PastNodeCap" });
                var wideButton = new Button { Content = widePanel, ToolTip = "NodeCap Fallback" };
                AutomationProperties.SetAutomationId(wideButton, "NodeCapBtn");

                panel.Children.Add(deepButton);
                panel.Children.Add(wideButton);
                return panel;
            },
            window =>
            {
                var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions { MaxDepth = 50, MaxNodes = 2000 });

                Assert.Equal("Depth Fallback", FindByAutomationId(tree.Root, "DeepCapBtn")?.Name);
                Assert.Equal("NodeCap Fallback", FindByAutomationId(tree.Root, "NodeCapBtn")?.Name);
            }
        );
    }

    private static void RunInShownWindow(Func<UIElement> buildContent, Action<Window> assert)
    {
        var window = new Window
        {
            Title = "Graft Button Name Fallback Test",
            Width = 420,
            Height = 360,
            Content = buildContent(),
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            assert(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static StackPanel CreateIconTextPanel(string label)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(CreateIconPath());
        panel.Children.Add(new TextBlock { Text = label });
        return panel;
    }

    private static Path CreateIconPath() =>
        new()
        {
            Width = 14,
            Height = 14,
            Fill = Brushes.Black,
            Data = Geometry.Parse("M 0,0 L 10,0 L 10,10 Z"),
        };

    private static DataTemplate CreateBoundLabelTemplate()
    {
        var panelFactory = new FrameworkElementFactory(typeof(StackPanel));
        panelFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var iconFactory = new FrameworkElementFactory(typeof(Rectangle));
        iconFactory.SetValue(FrameworkElement.WidthProperty, 12.0);
        iconFactory.SetValue(FrameworkElement.HeightProperty, 12.0);
        panelFactory.AppendChild(iconFactory);

        var textFactory = new FrameworkElementFactory(typeof(TextBlock));
        textFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(LabelModel.Title)));
        panelFactory.AppendChild(textFactory);

        return new DataTemplate { VisualTree = panelFactory };
    }

    private static DataTemplate CreateIconOnlyTemplate()
    {
        var iconFactory = new FrameworkElementFactory(typeof(Rectangle));
        iconFactory.SetValue(FrameworkElement.WidthProperty, 12.0);
        iconFactory.SetValue(FrameworkElement.HeightProperty, 12.0);
        return new DataTemplate { VisualTree = iconFactory };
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

    private sealed class LabelModel(string title)
    {
        public string Title { get; } = title;
    }

    private sealed class PlainClass
    {
        public int Value { get; init; }
    }

    private readonly struct PlainStruct(int id)
    {
        public int Id { get; } = id;
    }

    private class CustomToStringClass(string label)
    {
        public override string ToString() => label;
    }

    private readonly struct CustomToStringStruct(string label)
    {
        public override string ToString() => label;
    }

    private sealed class StaticNewToStringClass
    {
        public static new string ToString() => "Static";
    }

    private readonly struct StaticNewToStringStruct(int id)
    {
        public int Id { get; } = id;

        public static new string ToString() => "StaticStruct";
    }

    private sealed class InstanceNewToStringClass
    {
        public new string ToString() => "Hidden";
    }

    private readonly struct InstanceNewToStringStruct(int id)
    {
        public int Id { get; } = id;

        public new string ToString() => "HiddenStruct";
    }

    private class VirtualNewToStringClass
    {
        public new virtual string ToString() => "VirtualHidden";
    }

    private sealed class DerivedVirtualNewToStringClass : VirtualNewToStringClass
    {
        public override string ToString() => "DerivedVirtualHidden";
    }

    private sealed class DerivedOverrideWithStaticNewClass(string label) : CustomToStringClass(label)
    {
        public static new string ToString() => "StaticShadow";
    }
}
