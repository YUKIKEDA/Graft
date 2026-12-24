using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <c>WpfInputInjection</c> extended drag point computation (<c>center</c>, <c>topLeft</c>, <c>ratio</c>, same-element scrolling)
/// and <c>WpfElementInvoker</c> upfront validation for extended drag options.
/// </summary>
internal static class WpfExtendedDragTests
{
    private static readonly Type InjectionType = typeof(WpfGraft).Assembly.GetType(
        "Graft.Instrumentation.Wpf.WpfInputInjection",
        throwOnError: true
    )!;

    private static readonly MethodInfo ResolveSameElementMethod = InjectionType.GetMethod(
        "ResolveSameElementDragScreenPoints",
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo ResolveWithOptionsMethod = InjectionType.GetMethod(
        "ResolveDragScreenPointsWithOptions",
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    /// <summary>
    /// Exercises center, topLeft, and ratio coordinate mapping, ratio 1.0 interior clamping, viewport clipping, empty-bounds handling,
    /// same-element single scroll, and invoker upfront option validation on the single WPF <see cref="Application"/>.
    /// </summary>
    /// <param name="ownerWindow">Shown owner window (unused; a dedicated window keeps layout isolated).</param>
    internal static void Exercise(Window ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(ownerWindow);

        var panel = new StackPanel();
        var window = new Window
        {
            Title = "ExtendedDragTestWindow",
            Width = 360,
            Height = 320,
            Content = panel,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            ExerciseCenterOffsets(panel, window);
            ExerciseTopLeftMappingAndClipping(panel, window);
            ExerciseRatioMappingAndBoundaryClamp(panel, window);
            ExerciseEmptyBoundsRejectsLocalOrigins(panel, window);
            ExerciseSameElementScrollsIntoViewOnce(panel, window);
            ExerciseElementToElementWithPointSpecs(panel, window);
            ExerciseInvokerUpfrontValidation();
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseCenterOffsets(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var canvas = new Border
        {
            Width = 200,
            Height = 100,
            Background = Brushes.LightGray,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.Children.Add(canvas);
        window.UpdateLayout();

        var (from, to) = InvokeSameElement(
            canvas,
            new DragPointSpec(-20, -10, DragPointOrigins.Center),
            new DragPointSpec(30, 15, DragPointOrigins.Center)
        );

        var localFrom = canvas.PointFromScreen(from);
        var localTo = canvas.PointFromScreen(to);
        Assert.InRange(localFrom.X, 79.0, 81.0);
        Assert.InRange(localFrom.Y, 39.0, 41.0);
        Assert.InRange(localTo.X, 129.0, 131.0);
        Assert.InRange(localTo.Y, 64.0, 66.0);

        var tie = Assert.Throws<TargetInvocationException>(() =>
            InvokeSameElement(canvas, new DragPointSpec(0, 0, DragPointOrigins.Center), new DragPointSpec(150, 0, DragPointOrigins.Center))
        );
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseTopLeftMappingAndClipping(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var surface = new Border
        {
            Width = 220,
            Height = 80,
            Background = Brushes.LightBlue,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var clipHost = new Border
        {
            Width = 100,
            Height = 80,
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = surface,
        };
        panel.Children.Add(clipHost);
        window.UpdateLayout();

        var (from, to) = InvokeSameElement(
            surface,
            new DragPointSpec(10, 15, DragPointOrigins.TopLeft),
            new DragPointSpec(80, 60, DragPointOrigins.TopLeft)
        );
        var localFrom = surface.PointFromScreen(from);
        var localTo = surface.PointFromScreen(to);
        Assert.InRange(localFrom.X, 9.5, 10.5);
        Assert.InRange(localFrom.Y, 14.5, 15.5);
        Assert.InRange(localTo.X, 79.5, 80.5);
        Assert.InRange(localTo.Y, 59.5, 60.5);

        // Point (150, 40) is inside the 220px element but outside the 100px clipped viewport.
        var tie = Assert.Throws<TargetInvocationException>(() =>
            InvokeSameElement(surface, new DragPointSpec(10, 15, DragPointOrigins.TopLeft), new DragPointSpec(150, 40, DragPointOrigins.TopLeft))
        );
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseRatioMappingAndBoundaryClamp(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var surface = new Border
        {
            Width = 200,
            Height = 100,
            Background = Brushes.LightGreen,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.Children.Add(surface);
        window.UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(surface);
        var (from, to) = InvokeSameElement(
            surface,
            new DragPointSpec(0.0, 0.0, DragPointOrigins.Ratio),
            new DragPointSpec(1.0, 1.0, DragPointOrigins.Ratio)
        );

        var localFrom = surface.PointFromScreen(from);
        var localTo = surface.PointFromScreen(to);
        var expectedMaxX = surface.ActualWidth - (1.0 / dpi.DpiScaleX);
        var expectedMaxY = surface.ActualHeight - (1.0 / dpi.DpiScaleY);

        Assert.InRange(localFrom.X, -0.5, 0.5);
        Assert.InRange(localFrom.Y, -0.5, 0.5);
        Assert.InRange(localTo.X, expectedMaxX - 0.5, expectedMaxX + 0.5);
        Assert.InRange(localTo.Y, expectedMaxY - 0.5, expectedMaxY + 0.5);
        Assert.True(localTo.X < surface.ActualWidth, $"Expected ratio 1.0 X ({localTo.X}) strictly inside ActualWidth ({surface.ActualWidth}).");
        Assert.True(localTo.Y < surface.ActualHeight, $"Expected ratio 1.0 Y ({localTo.Y}) strictly inside ActualHeight ({surface.ActualHeight}).");

        var (midFrom, midTo) = InvokeSameElement(
            surface,
            new DragPointSpec(0.25, 0.5, DragPointOrigins.Ratio),
            new DragPointSpec(0.75, 0.5, DragPointOrigins.Ratio)
        );
        var localMidFrom = surface.PointFromScreen(midFrom);
        var localMidTo = surface.PointFromScreen(midTo);
        Assert.InRange(localMidFrom.X, 49.5, 50.5);
        Assert.InRange(localMidFrom.Y, 49.5, 50.5);
        Assert.InRange(localMidTo.X, 149.5, 150.5);
        Assert.InRange(localMidTo.Y, 49.5, 50.5);

        // Ratio 0.9 on a 200px element clipped to 80px lands outside the visible viewport.
        panel.Children.Clear();
        var clippedSurface = new Border
        {
            Width = 200,
            Height = 60,
            Background = Brushes.LightYellow,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.Children.Add(
            new Border
            {
                Width = 80,
                Height = 60,
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = clippedSurface,
            }
        );
        window.UpdateLayout();

        var clipTie = Assert.Throws<TargetInvocationException>(() =>
            InvokeSameElement(
                clippedSurface,
                new DragPointSpec(0.1, 0.5, DragPointOrigins.Ratio),
                new DragPointSpec(0.9, 0.5, DragPointOrigins.Ratio)
            )
        );
        var clipEx = Assert.IsType<ElementActionException>(clipTie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, clipEx.Code);
    }

    private static void ExerciseEmptyBoundsRejectsLocalOrigins(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var zeroElement = new Border
        {
            Width = 0,
            Height = 0,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.Children.Add(zeroElement);
        window.UpdateLayout();

        foreach (var origin in new[] { DragPointOrigins.TopLeft, DragPointOrigins.Ratio })
        {
            var tie = Assert.Throws<TargetInvocationException>(() =>
                InvokeSameElement(zeroElement, new DragPointSpec(0, 0, origin), new DragPointSpec(0, 0, origin))
            );
            var ex = Assert.IsType<ElementActionException>(tie.InnerException);
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    private static void ExerciseSameElementScrollsIntoViewOnce(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var scrollViewer = new ScrollViewer
        {
            Height = 80,
            Width = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var inner = new StackPanel();
        inner.Children.Add(new Border { Height = 200 });
        var target = new Border
        {
            Width = 180,
            Height = 50,
            Background = Brushes.LightCoral,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        inner.Children.Add(target);
        scrollViewer.Content = inner;
        panel.Children.Add(scrollViewer);
        window.UpdateLayout();

        Assert.Equal(0, scrollViewer.VerticalOffset);
        var (from, to) = InvokeSameElement(
            target,
            new DragPointSpec(0.1, 0.5, DragPointOrigins.Ratio),
            new DragPointSpec(0.9, 0.5, DragPointOrigins.Ratio)
        );
        Assert.True(scrollViewer.VerticalOffset > 0);
        Assert.True(to.X > from.X);
    }

    private static void ExerciseElementToElementWithPointSpecs(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var left = new Border
        {
            Width = 100,
            Height = 60,
            Background = Brushes.LightGray,
        };
        var right = new Border
        {
            Width = 100,
            Height = 60,
            Background = Brushes.DarkGray,
        };
        row.Children.Add(left);
        row.Children.Add(right);
        panel.Children.Add(row);
        window.UpdateLayout();

        var result = ResolveWithOptionsMethod.Invoke(
            null,
            [left, right, new DragPointSpec(10, 10, DragPointOrigins.TopLeft), new DragPointSpec(0.8, 0.5, DragPointOrigins.Ratio)]
        )!;
        var (from, to) = ((Point, Point))result;
        var localFrom = left.PointFromScreen(from);
        var localTo = right.PointFromScreen(to);
        Assert.InRange(localFrom.X, 9.5, 10.5);
        Assert.InRange(localFrom.Y, 9.5, 10.5);
        Assert.InRange(localTo.X, 79.5, 80.5);
        Assert.InRange(localTo.Y, 29.5, 30.5);
    }

    private static void ExerciseInvokerUpfrontValidation()
    {
        var invoker = new WpfElementInvoker(new WpfElementResolver(new WpfWindowHost()));
        var from = new ElementSelector { AutomationId = "Missing" };
        var motion = new HumanMouseMotion(DurationMs: 50);

        var badOptions = new[]
        {
            new DragActionOptions(Button: "xbutton1"),
            new DragActionOptions(Modifiers: ["Win"]),
            new DragActionOptions(Modifiers: ["Ctrl", "Control"]),
            new DragActionOptions(FromPoint: new DragPointSpec(0, 0, "bottomRight")),
            new DragActionOptions(FromPoint: new DragPointSpec(double.NaN, 0, DragPointOrigins.Center)),
            new DragActionOptions(FromPoint: new DragPointSpec(-1, 0, DragPointOrigins.TopLeft)),
            new DragActionOptions(ToPoint: new DragPointSpec(1.1, 0.5, DragPointOrigins.Ratio)),
        };

        foreach (var opts in badOptions)
        {
            var dragEx = Assert.Throws<ElementActionException>(() => invoker.Drag(from, null, opts));
            Assert.Equal(GraftErrorCodes.ActionFailed, dragEx.Code);

            var dragHumanEx = Assert.Throws<ElementActionException>(() => invoker.DragHuman(from, null, motion, 0, 30, opts));
            Assert.Equal(GraftErrorCodes.ActionFailed, dragHumanEx.Code);
        }
    }

    private static (Point From, Point To) InvokeSameElement(FrameworkElement element, DragPointSpec? fromPoint, DragPointSpec? toPoint) =>
        ((Point, Point))ResolveSameElementMethod.Invoke(null, [element, fromPoint, toPoint])!;
}
