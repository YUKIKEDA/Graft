using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <c>WpfInputInjection</c> viewport scrolling and clipping checks for vertical/horizontal <see cref="ScrollViewer"/> and <c>ClipToBounds</c>.
/// </summary>
internal static class WpfViewportClippingTests
{
    private static readonly MethodInfo ResolveClickPointMethod = typeof(WpfGraft)
        .Assembly.GetType("Graft.Instrumentation.Wpf.WpfInputInjection", throwOnError: true)!
        .GetMethod("ResolveClickScreenPoint", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>
    /// Runs vertical scroll, horizontal scroll, non-scrollable clip, and <c>ClickAt</c> offset bounds checks on the single WPF <see cref="Application"/>.
    /// </summary>
    /// <param name="ownerWindow">Shown owner window (unused; a dedicated window keeps the test viewport unclipped).</param>
    internal static void Exercise(Window ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(ownerWindow);

        var panel = new StackPanel();
        var window = new Window
        {
            Title = "ViewportClippingTestWindow",
            Width = 360,
            Height = 320,
            Content = panel,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            ExerciseVerticalScrollBringsTargetIntoView(panel, window);
            ExerciseHorizontalScrollBringsTargetIntoView(panel, window);
            ExerciseClippedOutsideViewportThrows(panel, window);
            ExerciseClickAtOffsetValidatedAgainstVisibleRect(panel, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseVerticalScrollBringsTargetIntoView(StackPanel panel, Window window)
    {
        var scrollViewer = new ScrollViewer
        {
            Height = 60,
            Width = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var inner = new StackPanel();
        inner.Children.Add(new Border { Height = 260 });
        var target = new Button
        {
            Content = "BottomTarget",
            Height = 28,
            Width = 100,
        };
        inner.Children.Add(target);
        scrollViewer.Content = inner;
        panel.Children.Add(scrollViewer);
        window.UpdateLayout();

        Assert.Equal(0, scrollViewer.VerticalOffset);
        var screenPoint = InvokeResolveClickPoint(target, 0, 0);
        Assert.True(scrollViewer.VerticalOffset > 0);
        AssertPointInsideElement(window, scrollViewer, screenPoint);
    }

    private static void ExerciseHorizontalScrollBringsTargetIntoView(StackPanel panel, Window window)
    {
        var scrollViewer = new ScrollViewer
        {
            Height = 50,
            Width = 100,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var inner = new StackPanel { Orientation = Orientation.Horizontal };
        inner.Children.Add(new Border { Width = 320, Height = 28 });
        var target = new Button
        {
            Content = "RightTarget",
            Height = 28,
            Width = 80,
        };
        inner.Children.Add(target);
        scrollViewer.Content = inner;
        panel.Children.Add(scrollViewer);
        window.UpdateLayout();

        Assert.Equal(0, scrollViewer.HorizontalOffset);
        var screenPoint = InvokeResolveClickPoint(target, 0, 0);
        Assert.True(scrollViewer.HorizontalOffset > 0);
        AssertPointInsideElement(window, scrollViewer, screenPoint);
    }

    private static void ExerciseClippedOutsideViewportThrows(StackPanel panel, Window window)
    {
        var canvas = new Canvas { Width = 400, Height = 400 };
        var hiddenTarget = new Button
        {
            Content = "ClippedOut",
            Width = 60,
            Height = 24,
        };
        Canvas.SetLeft(hiddenTarget, 300);
        Canvas.SetTop(hiddenTarget, 300);
        canvas.Children.Add(hiddenTarget);

        var clipHost = new Border
        {
            Width = 80,
            Height = 40,
            ClipToBounds = true,
            Child = canvas,
        };
        panel.Children.Add(clipHost);
        window.UpdateLayout();

        var tie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(hiddenTarget, 0, 0));
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseClickAtOffsetValidatedAgainstVisibleRect(StackPanel panel, Window window)
    {
        var wideButton = new Button
        {
            Content = "WideClipped",
            Width = 220,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var clipHost = new Border
        {
            Width = 80,
            Height = 32,
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = wideButton,
        };
        panel.Children.Add(clipHost);
        window.UpdateLayout();

        // Center of the visible slice (40, 16) + (10, 0) stays inside the 80px clip.
        var insidePoint = InvokeResolveClickPoint(wideButton, 10, 0);
        AssertPointInsideElement(window, clipHost, insidePoint);

        // Center of the visible slice (40, 16) + (60, 0) escapes the 80px clip.
        var tie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(wideButton, 60, 0));
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static Point InvokeResolveClickPoint(FrameworkElement element, double offsetX, double offsetY) =>
        (Point)ResolveClickPointMethod.Invoke(null, [element, offsetX, offsetY])!;

    private static void AssertPointInsideElement(Visual rootVisual, FrameworkElement container, Point screenPoint)
    {
        var pointInRoot = rootVisual.PointFromScreen(screenPoint);
        var bounds = container.TransformToAncestor(rootVisual).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        bounds.Inflate(1, 1);
        Assert.True(bounds.Contains(pointInRoot), $"Expected point {pointInRoot} inside container bounds {bounds}.");
    }
}
