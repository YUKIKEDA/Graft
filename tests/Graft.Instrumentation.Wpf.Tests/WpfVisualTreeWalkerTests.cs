using System.Windows;
using System.Windows.Controls;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;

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
            }
        );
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
