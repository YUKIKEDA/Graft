using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Exercises <c>getTree</c> limits and scored selector resolution against the single WPF <see cref="Application"/>.
/// </summary>
internal static class WpfVisualTreeWalkerTests
{
    /// <summary>
    /// Runs traversal-limit and deep/large scored resolution checks using isolated temporary windows.
    /// </summary>
    /// <param name="originalWindow">Main window owned by <see cref="WpfUiCaptureTests"/>.</param>
    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);

        var treeProvider = Agent.Backend?.TreeProvider ?? throw new InvalidOperationException("Tree provider was not registered.");
        var resolver = Agent.Backend?.ElementResolver ?? throw new InvalidOperationException("Element resolver was not registered.");
        var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");
        var screenshotProvider = Agent.Backend?.ScreenshotProvider ?? throw new InvalidOperationException("Screenshot provider was not registered.");
        var windows = Agent.Backend?.WindowCatalog ?? throw new InvalidOperationException("Window catalog was not registered.");
        var originalId = windows.ListWindows().Windows.Single(w => w.Title == originalWindow.Title).WindowId;

        WithTempWindow(
            windows,
            originalId,
            "Graft Deep Tree Test",
            () =>
            {
                var button = new Button { Content = "DeepTarget" };
                FrameworkElement current = button;
                for (var i = 0; i < GetTreeOptions.DefaultMaxDepth + 5; i++)
                {
                    current = new Border { Child = current };
                }

                return (current, (object)button);
            },
            (target, _) =>
            {
                var defaultTree = treeProvider.GetTree(new GetTreeOptions());
                Assert.True(defaultTree.Truncated);

                var resolved = resolver.Resolve(new ElementSelector { Name = "DeepTarget", ControlType = nameof(Button) });
                Assert.Same(target, resolved.Target);
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Depth 35 Within Default Test",
            () =>
            {
                var button = new Button { Content = "Depth35Target" };
                AutomationProperties.SetAutomationId(button, "Depth35Target");
                FrameworkElement current = button;
                for (var i = 0; i < 35; i++)
                {
                    current = new Border { Child = current };
                }

                return (current, (object)button);
            },
            (_, _) =>
            {
                var defaultTree = treeProvider.GetTree(new GetTreeOptions());
                Assert.False(defaultTree.Truncated);
                Assert.NotNull(FindByAutomationId(defaultTree.Root, "Depth35Target"));
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Large Tree Test",
            () =>
            {
                var panel = new StackPanel();
                for (var i = 0; i < GetTreeOptions.DefaultMaxNodes + 10; i++)
                {
                    panel.Children.Add(new TextBlock { Text = $"Item {i}" });
                }

                var target = new Button { Content = "TailTarget" };
                panel.Children.Add(target);
                return (panel, (object)target);
            },
            (target, _) =>
            {
                var defaultTree = treeProvider.GetTree(new GetTreeOptions());
                Assert.True(defaultTree.Truncated);

                var resolved = resolver.Resolve(new ElementSelector { Name = "TailTarget", ControlType = nameof(Button) });
                Assert.Same(target, resolved.Target);
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Custom Limits Test",
            () =>
            {
                var leaf = new Button { Content = "Leaf" };
                FrameworkElement current = leaf;
                for (var i = 0; i < 4; i++)
                {
                    current = new Border { Child = current };
                }

                return (current, (object)leaf);
            },
            (_, _) =>
            {
                var depthLimited = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 2, MaxNodes = 100 });
                Assert.True(depthLimited.Truncated);

                var nodeLimited = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 10, MaxNodes = 3 });
                Assert.True(nodeLimited.Truncated);

                var full = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 500 });
                Assert.False(full.Truncated);

                Assert.Throws<ArgumentOutOfRangeException>(() => treeProvider.GetTree(new GetTreeOptions { MaxNodes = 0 }));
                Assert.Throws<ArgumentOutOfRangeException>(() => treeProvider.GetTree(new GetTreeOptions { MaxNodes = -1 }));
                Assert.Throws<ArgumentOutOfRangeException>(() => treeProvider.GetTree(new GetTreeOptions { MaxDepth = -1 }));
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Mnemonic Test",
            () =>
            {
                var panel = new StackPanel();
                var saveButton = new Button { Content = "_Save" };
                AutomationProperties.SetAutomationId(saveButton, "SaveMnemonicButton");
                var escapedButton = new Button { Content = "__Literal" };
                AutomationProperties.SetAutomationId(escapedButton, "EscapedMnemonicButton");
                var mixedButton = new Button { Content = "_Save_As" };
                AutomationProperties.SetAutomationId(mixedButton, "MixedMnemonicButton");
                var accessTextButton = new Button { Content = new AccessText { Text = "_Open" } };
                AutomationProperties.SetAutomationId(accessTextButton, "AccessTextButton");
                var accessText = new AccessText { Text = "_Label" };
                AutomationProperties.SetAutomationId(accessText, "StandaloneAccessText");
                var label = new Label { Content = "_Username" };
                AutomationProperties.SetAutomationId(label, "MnemonicLabel");
                var tabControl = new TabControl();
                var tabItem = new TabItem { Header = "_General" };
                AutomationProperties.SetAutomationId(tabItem, "MnemonicTab");
                tabControl.Items.Add(tabItem);
                var groupBox = new GroupBox { Header = "_Options" };
                AutomationProperties.SetAutomationId(groupBox, "MnemonicGroupBox");
                var expander = new Expander { Header = "_Details" };
                AutomationProperties.SetAutomationId(expander, "MnemonicExpander");
                var listBox = new ListBox();
                var listBoxItem = new ListBoxItem { Content = "foo_bar" };
                AutomationProperties.SetAutomationId(listBoxItem, "LiteralListBoxItem");
                listBox.Items.Add(listBoxItem);
                var comboBox = new ComboBox();
                var comboBoxItem = new ComboBoxItem { Content = "my_choice" };
                AutomationProperties.SetAutomationId(comboBoxItem, "LiteralComboBoxItem");
                comboBox.Items.Add(comboBoxItem);
                var treeView = new TreeView();
                var treeViewItem = new TreeViewItem { Header = "node_one" };
                AutomationProperties.SetAutomationId(treeViewItem, "LiteralTreeViewItem");
                treeView.Items.Add(treeViewItem);
                var plainContent = new ContentControl { Content = "my_file.txt" };
                AutomationProperties.SetAutomationId(plainContent, "LiteralContentControl");
                var toolTipHost = new Button { Content = "TipHost" };
                var literalToolTip = new ToolTip { Content = "tip_text" };
                AutomationProperties.SetAutomationId(literalToolTip, "LiteralToolTip");
                toolTipHost.ToolTip = literalToolTip;
                panel.Children.Add(saveButton);
                panel.Children.Add(escapedButton);
                panel.Children.Add(mixedButton);
                panel.Children.Add(accessTextButton);
                panel.Children.Add(accessText);
                panel.Children.Add(label);
                panel.Children.Add(tabControl);
                panel.Children.Add(groupBox);
                panel.Children.Add(expander);
                panel.Children.Add(listBox);
                panel.Children.Add(comboBox);
                panel.Children.Add(treeView);
                panel.Children.Add(plainContent);
                panel.Children.Add(toolTipHost);
                return (panel, (object)saveButton);
            },
            (saveButton, window) =>
            {
                var children = ((StackPanel)window.Content).Children;
                var literalCombo = children.OfType<ComboBox>().Single();
                var literalTip = ((Button)children[^1]).ToolTip as ToolTip;
                Assert.NotNull(literalTip);
                literalCombo.IsDropDownOpen = true;
                literalTip.IsOpen = true;
                window.UpdateLayout();
                try
                {
                    var tree = treeProvider.GetTree(new GetTreeOptions());
                    Assert.Equal("Save", FindByAutomationId(tree.Root, "SaveMnemonicButton")?.Name);
                    Assert.Equal("_Literal", FindByAutomationId(tree.Root, "EscapedMnemonicButton")?.Name);
                    Assert.Equal("Save_As", FindByAutomationId(tree.Root, "MixedMnemonicButton")?.Name);
                    Assert.Equal("Open", FindByAutomationId(tree.Root, "AccessTextButton")?.Name);
                    Assert.Equal("Label", FindByAutomationId(tree.Root, "StandaloneAccessText")?.Name);
                    Assert.Equal("Username", FindByAutomationId(tree.Root, "MnemonicLabel")?.Name);
                    Assert.Equal("General", FindByAutomationId(tree.Root, "MnemonicTab")?.Name);
                    Assert.Equal("Options", FindByAutomationId(tree.Root, "MnemonicGroupBox")?.Name);
                    Assert.Equal("Details", FindByAutomationId(tree.Root, "MnemonicExpander")?.Name);
                    Assert.Equal("foo_bar", FindByAutomationId(tree.Root, "LiteralListBoxItem")?.Name);
                    Assert.Equal("my_choice", FindByAutomationId(tree.Root, "LiteralComboBoxItem")?.Name);
                    Assert.Equal("node_one", FindByAutomationId(tree.Root, "LiteralTreeViewItem")?.Name);
                    Assert.Equal("my_file.txt", FindByAutomationId(tree.Root, "LiteralContentControl")?.Name);
                    Assert.Equal("tip_text", FindByAutomationId(tree.Root, "LiteralToolTip")?.Name);

                    var resolved = resolver.Resolve(new ElementSelector { Name = "Save", ControlType = nameof(Button) });
                    Assert.Same(saveButton, resolved.Target);
                }
                finally
                {
                    literalTip.IsOpen = false;
                    literalCombo.IsDropDownOpen = false;
                }
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Opacity And HitTest Test",
            () =>
            {
                var panel = new StackPanel();
                var zeroSelf = new Button { Content = "ZeroSelf", Opacity = 0 };
                AutomationProperties.SetAutomationId(zeroSelf, "ZeroOpacityButton");
                var zeroAncestor = new Border { Opacity = 0 };
                var childOfZero = new Button { Content = "ChildOfZero" };
                AutomationProperties.SetAutomationId(childOfZero, "ZeroAncestorButton");
                zeroAncestor.Child = childOfZero;
                var nonHitTest = new Button { Content = "NoHit", IsHitTestVisible = false };
                AutomationProperties.SetAutomationId(nonHitTest, "NonHitTestButton");
                panel.Children.Add(zeroSelf);
                panel.Children.Add(zeroAncestor);
                panel.Children.Add(nonHitTest);
                return (panel, (object)zeroSelf);
            },
            (_, _) =>
            {
                var tree = treeProvider.GetTree(new GetTreeOptions());
                Assert.False(FindByAutomationId(tree.Root, "ZeroOpacityButton")?.Visible);
                Assert.False(FindByAutomationId(tree.Root, "ZeroAncestorButton")?.Visible);

                var zeroSelfEx = Assert.Throws<ElementActionException>(() =>
                    invoker.Invoke(new ElementSelector { AutomationId = "ZeroOpacityButton" })
                );
                Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroSelfEx.Code);

                var zeroAncestorEx = Assert.Throws<ElementActionException>(() =>
                    invoker.Invoke(new ElementSelector { AutomationId = "ZeroAncestorButton" })
                );
                Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroAncestorEx.Code);

                var nonHitEx = Assert.Throws<ElementActionException>(() =>
                    invoker.RightClick(new ElementSelector { AutomationId = "NonHitTestButton" })
                );
                Assert.Equal(GraftErrorCodes.ElementNotActionable, nonHitEx.Code);
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Adorner Test",
            () =>
            {
                var panel = new StackPanel();
                var host = new Border { Width = 80, Height = 30 };
                AutomationProperties.SetAutomationId(host, "AdornedHost");
                panel.Children.Add(host);
                return (panel, (object)host);
            },
            (target, window) =>
            {
                var host = (Border)target;
                var layer = AdornerLayer.GetAdornerLayer(host);
                Assert.NotNull(layer);
                var adorner = new TestMarkerAdorner(host);
                AutomationProperties.SetAutomationId(adorner, "CustomAdorner");
                layer.Add(adorner);
                window.UpdateLayout();

                var tree = treeProvider.GetTree(new GetTreeOptions());
                Assert.Equal(1, CountByAutomationId(tree.Root, "CustomAdorner"));
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft NonDefault RuntimeId Test",
            () =>
            {
                var panel = new Grid();
                for (var i = 0; i < GetTreeOptions.DefaultMaxNodes + 10; i++)
                {
                    panel.Children.Add(new Border());
                }

                var target = new Button
                {
                    Content = "BeyondDefault",
                    Width = 80,
                    Height = 24,
                };
                AutomationProperties.SetAutomationId(target, "BeyondDefaultButton");
                panel.Children.Add(target);
                return (panel, (object)target);
            },
            (target, _) =>
            {
                var tree = treeProvider.GetTree(new GetTreeOptions { MaxDepth = 50, MaxNodes = 10_000 });
                Assert.False(tree.Truncated);
                var node = FindByAutomationId(tree.Root, "BeyondDefaultButton");
                Assert.NotNull(node);

                var resolved = resolver.Resolve(new ElementSelector { AutomationId = "BeyondDefaultButton", RuntimeId = node.RuntimeId });
                Assert.Same(target, resolved.Target);

                var shotByRuntime = screenshotProvider.Capture(
                    new ScreenshotOptions { Selector = new ElementSelector { RuntimeId = node.RuntimeId } }
                );
                Assert.True(shotByRuntime.Meta.Width > 0);
                Assert.True(shotByRuntime.Meta.Height > 0);
            }
        );

        WithTempWindow(
            windows,
            originalId,
            "Graft Bounds Origin And Composite Background Test",
            () =>
            {
                var content = new Border
                {
                    Margin = new Thickness(16),
                    Background = Brushes.Black,
                    Child = new Button
                    {
                        Content = "OriginBtn",
                        Width = 80,
                        Height = 30,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top,
                    },
                };
                var button = (Button)content.Child;
                AutomationProperties.SetAutomationId(button, "OriginCheckButton");
                return (content, (object)button);
            },
            (target, window) =>
            {
                window.Background = Brushes.Black;
                window.UpdateLayout();

                var button = (Button)target;
                var expectedBounds = button.TransformToVisual(window).TransformBounds(new Rect(0, 0, button.ActualWidth, button.ActualHeight));
                var tree = treeProvider.GetTree(new GetTreeOptions());
                var buttonNode = FindByAutomationId(tree.Root, "OriginCheckButton");
                Assert.NotNull(buttonNode);
                Assert.Equal(expectedBounds.X, buttonNode.Bounds.X, precision: 2);
                Assert.Equal(expectedBounds.Y, buttonNode.Bounds.Y, precision: 2);

                var host = new Button
                {
                    Content = "DarkHost",
                    Width = 60,
                    Height = 24,
                    Background = Brushes.Black,
                };
                AutomationProperties.SetAutomationId(host, "DarkPopupHost");
                var popupChild = new Border
                {
                    Width = 60,
                    Height = 40,
                    Background = Brushes.Black,
                };
                var popup = new Popup
                {
                    PlacementTarget = host,
                    Placement = PlacementMode.Right,
                    HorizontalOffset = 20,
                    VerticalOffset = 30,
                    StaysOpen = true,
                    Child = popupChild,
                };
                var grid = new Grid { Background = Brushes.Black };
                grid.Children.Add(host);
                grid.Children.Add(popup);
                window.Content = grid;
                window.UpdateLayout();
                popup.IsOpen = true;
                try
                {
                    window.UpdateLayout();
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);

                    var capture = screenshotProvider.Capture(
                        new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "DarkPopupHost" } }
                    );
                    using var stream = new MemoryStream(capture.PngBytes);
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var frame = decoder.Frames[0];
                    var cornerPixel = new byte[4];
                    frame.CopyPixels(new Int32Rect(frame.PixelWidth - 1, 0, 1, 1), cornerPixel, 4, 0);

                    // Uncovered corner in composite should stay transparent (not painted solid white).
                    Assert.Equal(0, cornerPixel[3]);
                }
                finally
                {
                    popup.IsOpen = false;
                }
            }
        );
        WithTempWindow(
            windows,
            originalId,
            "Graft Screenshot Guard Test",
            () =>
            {
                var panel = new StackPanel();
                var zeroBoth = new Border { Width = 0, Height = 0 };
                AutomationProperties.SetAutomationId(zeroBoth, "ZeroBothBounds");
                var zeroHeight = new Border { Width = 100, Height = 0 };
                AutomationProperties.SetAutomationId(zeroHeight, "ZeroHeightBounds");
                panel.Children.Add(zeroBoth);
                panel.Children.Add(zeroHeight);
                return (panel, (object)panel);
            },
            (_, window) =>
            {
                var zeroBothEx = Assert.Throws<ElementActionException>(() =>
                    screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "ZeroBothBounds" } })
                );
                Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroBothEx.Code);
                Assert.Contains("empty bounds", zeroBothEx.Message, StringComparison.OrdinalIgnoreCase);

                var zeroHeightEx = Assert.Throws<ElementActionException>(() =>
                    screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "ZeroHeightBounds" } })
                );
                Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroHeightEx.Code);
                Assert.Contains("empty bounds", zeroHeightEx.Message, StringComparison.OrdinalIgnoreCase);

                window.WindowState = WindowState.Minimized;
                var minimizedEx = Assert.Throws<ElementActionException>(() => screenshotProvider.Capture(ScreenshotOptions.Default));
                Assert.Equal(GraftErrorCodes.ElementNotActionable, minimizedEx.Code);

                window.WindowState = WindowState.Normal;
                Assert.Equal((800, 600), WpfScreenshotProvider.ValidateBitmapSize(800, 600, "Screenshot"));

                var dimEx = Assert.Throws<ElementActionException>(() => WpfScreenshotProvider.ValidateBitmapSize(20_000, 200, "Screenshot"));
                Assert.Equal(GraftErrorCodes.ActionFailed, dimEx.Code);
                Assert.Contains("maximum dimension", dimEx.Message, StringComparison.OrdinalIgnoreCase);

                var budgetEx = Assert.Throws<ElementActionException>(() => WpfScreenshotProvider.ValidateBitmapSize(16_384, 16_384, "Screenshot"));
                Assert.Equal(GraftErrorCodes.ActionFailed, budgetEx.Code);
                Assert.Contains("budget", budgetEx.Message, StringComparison.OrdinalIgnoreCase);

                var nanEx = Assert.Throws<ElementActionException>(() => WpfScreenshotProvider.ValidateBitmapSize(double.NaN, 100, "Screenshot"));
                Assert.Equal(GraftErrorCodes.ActionFailed, nanEx.Code);
                Assert.Contains("not finite", nanEx.Message, StringComparison.OrdinalIgnoreCase);
            }
        );

        var unshown = new Window
        {
            Title = "Graft Unshown Window Test",
            Width = 200,
            Height = 200,
        };
        try
        {
            var unshownId = windows.ListWindows().Windows.Single(w => w.Title == unshown.Title).WindowId;
            windows.SwitchWindow(unshownId);
            var unshownEx = Assert.Throws<ElementActionException>(() => screenshotProvider.Capture(ScreenshotOptions.Default));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, unshownEx.Code);
        }
        finally
        {
            windows.SwitchWindow(originalId);
            unshown.Close();
        }

        ExerciseHandleInvalidationAndMaxDepth(windows, originalId);
        ExerciseMenuHeaderAndOverlayHandles(windows, originalId);
    }

    private static void ExerciseHandleInvalidationAndMaxDepth(Graft.Instrumentation.Windows.IWindowCatalog windows, int originalId)
    {
        var panel = new StackPanel();
        var tipHost = new Button { Content = "TipOwner" };
        var tip = new ToolTip { Content = "OverlayTip" };
        AutomationProperties.SetAutomationId(tip, "ClosedTipId");
        tipHost.ToolTip = tip;

        var cmHost = new Button { Content = "MenuOwner" };
        var cm = new ContextMenu();
        var cmItem = new MenuItem { Header = "Item" };
        AutomationProperties.SetAutomationId(cmItem, "ClosedMenuItemId");
        cm.Items.Add(cmItem);
        cmHost.ContextMenu = cm;

        var link = new Hyperlink(new Run("Docs"));
        AutomationProperties.SetAutomationId(link, "DetachedHyperlinkId");
        var textBlock = new TextBlock(link);

        var movedButton = new Button { Content = "Movable" };
        AutomationProperties.SetAutomationId(movedButton, "MovedButtonId");

        panel.Children.Add(tipHost);
        panel.Children.Add(cmHost);
        panel.Children.Add(textBlock);
        panel.Children.Add(movedButton);

        var window = new Window
        {
            Title = "Graft Handle Invalidation Test",
            Width = 240,
            Height = 200,
            Content = panel,
        };
        var otherWindow = new Window
        {
            Title = "Graft Handle Other Window",
            Width = 120,
            Height = 100,
            Content = new StackPanel(),
        };

        try
        {
            window.Show();
            otherWindow.Show();
            tip.IsOpen = true;
            cm.IsOpen = true;
            window.UpdateLayout();

            // MaxDepth=0 must truncate open ToolTip on the root Window (before capturing handles on window).
            window.ToolTip = new ToolTip { Content = "RootTip", IsOpen = true };
            var rootDepthZero = WpfVisualTreeWalker.Capture(window, new GetTreeOptions { MaxDepth = 0, MaxNodes = 100 });
            Assert.True(rootDepthZero.Truncated);
            Assert.Empty(rootDepthZero.Root.Children);
            ((ToolTip)window.ToolTip).IsOpen = false;
            window.ToolTip = null;

            // MaxDepth equal to TextBlock depth must truncate its Hyperlink children.
            var tbContent = new TextBlock(new Hyperlink(new Run("Link")));
            AutomationProperties.SetAutomationId(tbContent, "DepthLimitedTextBlock");
            var tbWindow = new Window
            {
                Title = "Graft Depth Limited Hyperlink Test",
                Width = 120,
                Height = 80,
                Content = tbContent,
            };
            tbWindow.Show();
            tbWindow.UpdateLayout();
            try
            {
                var fullTbTree = WpfVisualTreeWalker.Capture(tbWindow, new GetTreeOptions());
                var tbDepth = FindDepthByAutomationId(fullTbTree.Root, "DepthLimitedTextBlock", 0);
                Assert.True(tbDepth >= 0);

                var limitedTbTree = WpfVisualTreeWalker.Capture(tbWindow, new GetTreeOptions { MaxDepth = tbDepth, MaxNodes = 100 });
                var limitedTbNode = FindByAutomationId(limitedTbTree.Root, "DepthLimitedTextBlock");
                Assert.NotNull(limitedTbNode);
                Assert.True(limitedTbTree.Truncated);
                Assert.Empty(limitedTbNode.Children);
            }
            finally
            {
                tbWindow.Close();
            }

            // Walk path (window with no prior Capture handle cache) preserves target AutomationId when resolving by RuntimeId alone.
            var uncachedButton = new Button { Content = "WalkTarget" };
            AutomationProperties.SetAutomationId(uncachedButton, "WalkAutomationId");
            var uncachedWindow = new Window
            {
                Title = "Graft Walk AutomationId Test",
                Width = 120,
                Height = 80,
                Content = uncachedButton,
            };
            uncachedWindow.Show();
            uncachedWindow.UpdateLayout();
            try
            {
                var walkRuntimeId = WpfVisualTreeWalker.FindRuntimeId(uncachedWindow, uncachedButton);
                Assert.NotNull(walkRuntimeId);
                var walkResolved = WpfVisualTreeWalker.ResolveForScreenshot(uncachedWindow, new ElementSelector { RuntimeId = walkRuntimeId });
                Assert.Equal("WalkAutomationId", walkResolved.AutomationId);
            }
            finally
            {
                uncachedWindow.Close();
            }

            tip.IsOpen = true;
            cm.IsOpen = true;
            window.UpdateLayout();
            var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());
            var tipNode = FindByAutomationId(tree.Root, "ClosedTipId");
            var cmItemNode = FindByAutomationId(tree.Root, "ClosedMenuItemId");
            var linkNode = FindByAutomationId(tree.Root, "DetachedHyperlinkId");
            var movedNode = FindByAutomationId(tree.Root, "MovedButtonId");
            Assert.NotNull(tipNode);
            Assert.NotNull(cmItemNode);
            Assert.NotNull(linkNode);
            Assert.NotNull(movedNode);

            // Close overlays, detach Hyperlink, and reparent movedButton to another Window.
            tip.IsOpen = false;
            cm.IsOpen = false;
            textBlock.Inlines.Remove(link);
            panel.Children.Remove(movedButton);
            ((StackPanel)otherWindow.Content).Children.Add(movedButton);
            window.UpdateLayout();
            otherWindow.UpdateLayout();

            var tipSelector = new ElementSelector { RuntimeId = tipNode.RuntimeId };
            var cmItemSelector = new ElementSelector { RuntimeId = cmItemNode.RuntimeId };
            var linkSelector = new ElementSelector { RuntimeId = linkNode.RuntimeId };
            var movedSelector = new ElementSelector { RuntimeId = movedNode.RuntimeId };

            Assert.Equal(
                GraftErrorCodes.ElementNotFound,
                Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, tipSelector)).Code
            );
            Assert.Equal(
                GraftErrorCodes.ElementNotFound,
                Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, cmItemSelector)).Code
            );
            Assert.Equal(
                GraftErrorCodes.ElementNotFound,
                Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, linkSelector)).Code
            );
            Assert.Equal(
                GraftErrorCodes.ElementNotFound,
                Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, movedSelector)).Code
            );
        }
        finally
        {
            tip.IsOpen = false;
            cm.IsOpen = false;
            windows.SwitchWindow(originalId);
            otherWindow.Close();
            window.Close();
        }
    }

    private static void ExerciseMenuHeaderAndOverlayHandles(Graft.Instrumentation.Windows.IWindowCatalog windows, int originalId)
    {
        var menuBar = new Menu();

        var headerTb = new TextBlock { Text = "RichHeader" };
        AutomationProperties.SetAutomationId(headerTb, "MenuHeaderTb");
        var iconBorder = new Border { Width = 12, Height = 12 };
        AutomationProperties.SetAutomationId(iconBorder, "MenuIconBorder");
        var richMenu = new MenuItem
        {
            Header = new StackPanel { Children = { headerTb } },
            Icon = iconBorder,
        };
        AutomationProperties.SetAutomationId(richMenu, "RichMenu");
        var submenuChild = new MenuItem { Header = "SubChild" };
        AutomationProperties.SetAutomationId(submenuChild, "ClosedSubmenuChild");
        richMenu.Items.Add(submenuChild);

        var buttonHeader = new Button { Content = "HeaderAction" };
        AutomationProperties.SetAutomationId(buttonHeader, "HeaderBtn");
        var buttonHeaderMenu = new MenuItem { Header = buttonHeader };

        var fileMenu = new MenuItem { Header = "_File" };
        AutomationProperties.SetAutomationId(fileMenu, "FileMenu");
        fileMenu.ItemsSource = new[] { "BoundSub" };

        menuBar.Items.Add(richMenu);
        menuBar.Items.Add(buttonHeaderMenu);
        menuBar.Items.Add(fileMenu);

        var cmHost = new Button { Content = "CmOwner" };
        var cm = new ContextMenu();
        var cmSubHeaderTb = new TextBlock { Text = "CmSubHeader" };
        AutomationProperties.SetAutomationId(cmSubHeaderTb, "CmSubHeaderTb");
        var cmItem = new MenuItem { Header = cmSubHeaderTb };
        var cmItemTip = new ToolTip { Content = "TipInContextMenu" };
        AutomationProperties.SetAutomationId(cmItemTip, "TipOnCmItem");
        cmItem.ToolTip = cmItemTip;
        var cmNestedSubItem = new MenuItem { Header = "NestedSub" };
        var cmNestedSubTip = new ToolTip { Content = "TipInNestedSubmenu" };
        AutomationProperties.SetAutomationId(cmNestedSubTip, "TipOnNestedCmSubItem");
        cmNestedSubItem.ToolTip = cmNestedSubTip;
        cmItem.Items.Add(cmNestedSubItem);
        cm.Items.Add(cmItem);
        cmHost.ContextMenu = cm;

        var panel = new StackPanel();
        panel.Children.Add(menuBar);
        panel.Children.Add(cmHost);

        var window = new Window
        {
            Title = "Graft Menu Header And Overlay Handle Test",
            Width = 300,
            Height = 200,
            Content = panel,
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            cm.IsOpen = true;
            cmItemTip.IsOpen = true;
            window.UpdateLayout();

            var tree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());
            var headerTbNode = FindByAutomationId(tree.Root, "MenuHeaderTb");
            var iconBorderNode = FindByAutomationId(tree.Root, "MenuIconBorder");
            var headerBtnNode = FindByAutomationId(tree.Root, "HeaderBtn");
            var fileMenuNode = FindByAutomationId(tree.Root, "FileMenu");
            var cmSubHeaderNode = FindByAutomationId(tree.Root, "CmSubHeaderTb");
            var cmTipNode = FindByAutomationId(tree.Root, "TipOnCmItem");
            Assert.NotNull(headerTbNode);
            Assert.NotNull(iconBorderNode);
            Assert.NotNull(headerBtnNode);
            Assert.NotNull(fileMenuNode);
            Assert.NotNull(cmSubHeaderNode);
            Assert.NotNull(cmTipNode);
            var accessTextNode = FindByControlType(fileMenuNode, nameof(AccessText));
            Assert.NotNull(accessTextNode);

            Assert.Same(
                headerTb,
                WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = headerTbNode.RuntimeId }).Target
            );
            Assert.Same(
                iconBorder,
                WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = iconBorderNode.RuntimeId }).Target
            );
            Assert.Same(
                buttonHeader,
                WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = headerBtnNode.RuntimeId }).Target
            );
            var resolvedAccessText = WpfVisualTreeWalker
                .ResolveForScreenshot(window, new ElementSelector { RuntimeId = accessTextNode.RuntimeId })
                .Target;
            Assert.Equal("_File", Assert.IsType<AccessText>(resolvedAccessText).Text);
            Assert.Same(
                cmSubHeaderTb,
                WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = cmSubHeaderNode.RuntimeId }).Target
            );
            Assert.Same(cmItemTip, WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = cmTipNode.RuntimeId }).Target);

            // Open nested submenu inside ContextMenu and verify its ToolTip (PlacementTarget == null) resolves while open.
            cmItem.IsSubmenuOpen = true;
            cmNestedSubTip.IsOpen = true;
            window.UpdateLayout();
            var nestedOpenTree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());
            var nestedTipNode = FindByAutomationId(nestedOpenTree.Root, "TipOnNestedCmSubItem");
            Assert.NotNull(nestedTipNode);
            Assert.Same(
                cmNestedSubTip,
                WpfVisualTreeWalker.ResolveForScreenshot(window, new ElementSelector { RuntimeId = nestedTipNode.RuntimeId }).Target
            );
            cmNestedSubTip.IsOpen = false;
            cmItem.IsSubmenuOpen = false;
            window.UpdateLayout();

            // Closing the ContextMenu invalidates the cached ToolTip handle.
            cm.IsOpen = false;
            window.UpdateLayout();
            var cmTipSelector = new ElementSelector { RuntimeId = cmTipNode.RuntimeId };
            var cmTipEx = Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, cmTipSelector));
            Assert.Equal(GraftErrorCodes.ElementNotFound, cmTipEx.Code);
            cmItemTip.IsOpen = false;

            // Open direct and ItemsSource-backed submenus one at a time (a Menu keeps only one open), cache handles, then close and assert rejection.
            richMenu.IsSubmenuOpen = true;
            window.UpdateLayout();
            var openDirectTree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());
            var submenuChildNode = FindByAutomationId(openDirectTree.Root, "ClosedSubmenuChild");
            Assert.NotNull(submenuChildNode);

            richMenu.IsSubmenuOpen = false;
            window.UpdateLayout();
            var submenuChildSelector = new ElementSelector { RuntimeId = submenuChildNode.RuntimeId };
            var submenuChildEx = Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, submenuChildSelector));
            Assert.Equal(GraftErrorCodes.ElementNotFound, submenuChildEx.Code);

            fileMenu.IsSubmenuOpen = true;
            window.UpdateLayout();
            var boundContainer = fileMenu.ItemContainerGenerator.ContainerFromIndex(0) as MenuItem;
            Assert.NotNull(boundContainer);
            AutomationProperties.SetAutomationId(boundContainer, "BoundSubmenuContainer");
            var openBoundTree = WpfVisualTreeWalker.Capture(window, new GetTreeOptions());
            var boundSubmenuNode = FindByAutomationId(openBoundTree.Root, "BoundSubmenuContainer");
            Assert.NotNull(boundSubmenuNode);

            fileMenu.IsSubmenuOpen = false;
            window.UpdateLayout();
            var boundSubmenuSelector = new ElementSelector { RuntimeId = boundSubmenuNode.RuntimeId };
            var boundSubmenuEx = Assert.Throws<ElementResolveException>(() => WpfVisualTreeWalker.ResolveForScreenshot(window, boundSubmenuSelector));
            Assert.Equal(GraftErrorCodes.ElementNotFound, boundSubmenuEx.Code);
        }
        finally
        {
            cmNestedSubTip.IsOpen = false;
            cmItem.IsSubmenuOpen = false;
            cmItemTip.IsOpen = false;
            cm.IsOpen = false;
            richMenu.IsSubmenuOpen = false;
            fileMenu.IsSubmenuOpen = false;
            windows.SwitchWindow(originalId);
            window.Close();
        }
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

    private static TreeNode? FindByControlType(TreeNode node, string controlType)
    {
        if (string.Equals(node.ControlType, controlType, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var match = FindByControlType(child, controlType);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static int FindDepthByAutomationId(TreeNode node, string automationId, int depth)
    {
        if (string.Equals(node.AutomationId, automationId, StringComparison.Ordinal))
        {
            return depth;
        }

        foreach (var child in node.Children)
        {
            var found = FindDepthByAutomationId(child, automationId, depth + 1);
            if (found >= 0)
            {
                return found;
            }
        }

        return -1;
    }

    private static int CountByAutomationId(TreeNode node, string automationId)
    {
        var count = string.Equals(node.AutomationId, automationId, StringComparison.Ordinal) ? 1 : 0;
        foreach (var child in node.Children)
        {
            count += CountByAutomationId(child, automationId);
        }

        return count;
    }

    private sealed class TestMarkerAdorner : Adorner
    {
        public TestMarkerAdorner(UIElement adornedElement)
            : base(adornedElement) { }

        protected override void OnRender(DrawingContext drawingContext)
        {
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 10, 10));
        }
    }

    private static void WithTempWindow(
        Graft.Instrumentation.Windows.IWindowCatalog windows,
        int originalId,
        string title,
        Func<(UIElement Content, object Target)> build,
        Action<object, Window> assert
    )
    {
        var (content, target) = build();
        var window = new Window
        {
            Title = title,
            Width = 200,
            Height = 200,
            Content = content,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            var id = windows.ListWindows().Windows.Single(w => w.Title == title).WindowId;
            windows.SwitchWindow(id);
            assert(target, window);
        }
        finally
        {
            windows.SwitchWindow(originalId);
            window.Close();
        }
    }
}
