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
                panel.Children.Add(saveButton);
                panel.Children.Add(escapedButton);
                panel.Children.Add(mixedButton);
                panel.Children.Add(accessTextButton);
                panel.Children.Add(accessText);
                return (panel, (object)saveButton);
            },
            (saveButton, _) =>
            {
                var tree = treeProvider.GetTree(new GetTreeOptions());
                Assert.Equal("Save", FindByAutomationId(tree.Root, "SaveMnemonicButton")?.Name);
                Assert.Equal("_Literal", FindByAutomationId(tree.Root, "EscapedMnemonicButton")?.Name);
                Assert.Equal("Save_As", FindByAutomationId(tree.Root, "MixedMnemonicButton")?.Name);
                Assert.Equal("Open", FindByAutomationId(tree.Root, "AccessTextButton")?.Name);
                Assert.Equal("Label", FindByAutomationId(tree.Root, "StandaloneAccessText")?.Name);

                var resolved = resolver.Resolve(new ElementSelector { Name = "Save", ControlType = nameof(Button) });
                Assert.Same(saveButton, resolved.Target);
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
