using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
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
    private static readonly Type InjectionType = typeof(WpfGraft).Assembly.GetType(
        "Graft.Instrumentation.Wpf.WpfInputInjection",
        throwOnError: true
    )!;

    private static readonly MethodInfo ResolveClickPointMethod = InjectionType.GetMethod(
        "ResolveClickScreenPoint",
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo ResolveDragPointsMethod = InjectionType.GetMethod(
        "ResolveDragScreenPoints",
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo ClickAtElementMethod = InjectionType.GetMethod("ClickAtElement", BindingFlags.Static | BindingFlags.Public)!;

    /// <summary>
    /// Runs vertical scroll, horizontal scroll, non-scrollable clip, layout/explicit clip, root bounds, popup root, drag refresh, and <c>ClickAt</c> offset checks on the single WPF <see cref="Application"/>.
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
            ExerciseGridLayoutClippedChildren(panel, window);
            ExerciseExplicitElementClip(panel, window);
            ExerciseOutOfWindowCanvasElementThrows();
            ExercisePopupRootStaysActionable(panel, window);
            ExerciseResolveDragPointsRefreshesFromPointAfterScroll(panel, window);
            ExerciseNonFiniteClickAtAndClickablePoint(panel, window);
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

    private static void ExerciseGridLayoutClippedChildren(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var grid = new Grid
        {
            Width = 80,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var overflowingButton = new Button
        {
            Content = "Overflow",
            Width = 220,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        grid.Children.Add(overflowingButton);
        panel.Children.Add(grid);
        window.UpdateLayout();

        var clippedPoint = InvokeResolveClickPoint(overflowingButton, 0, 0);
        AssertPointInsideElement(window, grid, clippedPoint);

        var shiftedOffGrid = new Grid
        {
            Width = 80,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var shiftedButton = new Button
        {
            Content = "Off",
            Width = 60,
            Height = 24,
            Margin = new Thickness(150, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        shiftedOffGrid.Children.Add(shiftedButton);
        panel.Children.Add(shiftedOffGrid);
        window.UpdateLayout();

        var tie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(shiftedButton, 0, 0));
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseExplicitElementClip(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var clippedButton = new Button
        {
            Content = "ExplicitClip",
            Width = 100,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
            Clip = new RectangleGeometry(new Rect(0, 0, 20, 40)),
        };
        panel.Children.Add(clippedButton);
        window.UpdateLayout();

        var screenPoint = InvokeResolveClickPoint(clippedButton, 0, 0);
        var pointInButton = clippedButton.PointFromScreen(screenPoint);
        Assert.True(pointInButton.X is >= -0.5 and <= 20.5, $"Expected X inside explicit 20px clip, got {pointInButton.X}.");

        clippedButton.Clip = new RectangleGeometry(new Rect(150, 0, 20, 40));
        window.UpdateLayout();
        var tie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(clippedButton, 0, 0));
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseOutOfWindowCanvasElementThrows()
    {
        var canvas = new Canvas();
        var outsideButton = new Button
        {
            Content = "Outside",
            Width = 60,
            Height = 24,
        };
        Canvas.SetLeft(outsideButton, 300);
        Canvas.SetTop(outsideButton, 300);
        canvas.Children.Add(outsideButton);

        var smallWindow = new Window
        {
            Title = "SmallClipWindow",
            Width = 200,
            Height = 200,
            Content = canvas,
        };
        smallWindow.Show();
        try
        {
            smallWindow.UpdateLayout();
            var tie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(outsideButton, 0, 0));
            var ex = Assert.IsType<ElementActionException>(tie.InnerException);
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);

            var rightGap = smallWindow.ActualWidth - canvas.ActualWidth;
            var bottomGap = smallWindow.ActualHeight - canvas.ActualHeight;
            Assert.True(rightGap > 2, $"Expected standard Window frame overhang on the right, got {rightGap} DIP.");
            Assert.True(bottomGap > 2, $"Expected standard Window frame overhang on the bottom, got {bottomGap} DIP.");

            var rightOverhangButton = new Button
            {
                Content = "RightOverhang",
                Width = Math.Min(10, rightGap - 1),
                Height = 20,
            };
            Canvas.SetLeft(rightOverhangButton, canvas.ActualWidth + 1);
            Canvas.SetTop(rightOverhangButton, 10);
            canvas.Children.Add(rightOverhangButton);

            var bottomOverhangButton = new Button
            {
                Content = "BottomOverhang",
                Width = 20,
                Height = Math.Min(10, bottomGap - 1),
            };
            Canvas.SetLeft(bottomOverhangButton, 10);
            Canvas.SetTop(bottomOverhangButton, canvas.ActualHeight + 1);
            canvas.Children.Add(bottomOverhangButton);

            var insideButton = new Button
            {
                Content = "Inside",
                Width = 40,
                Height = 20,
            };
            Canvas.SetLeft(insideButton, 10);
            Canvas.SetTop(insideButton, 10);
            canvas.Children.Add(insideButton);

            smallWindow.UpdateLayout();

            var insidePoint = InvokeResolveClickPoint(insideButton, 0, 0);
            AssertPointInsideElement(smallWindow, insideButton, insidePoint);

            var rightTie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(rightOverhangButton, 0, 0));
            var rightEx = Assert.IsType<ElementActionException>(rightTie.InnerException);
            Assert.Equal(GraftErrorCodes.ElementNotActionable, rightEx.Code);

            var bottomTie = Assert.Throws<TargetInvocationException>(() => InvokeResolveClickPoint(bottomOverhangButton, 0, 0));
            var bottomEx = Assert.IsType<ElementActionException>(bottomTie.InnerException);
            Assert.Equal(GraftErrorCodes.ElementNotActionable, bottomEx.Code);
        }
        finally
        {
            smallWindow.Close();
        }
    }

    private static void ExercisePopupRootStaysActionable(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        foreach (var allowsTransparency in new[] { false, true })
        {
            var popupButton = new Button
            {
                Content = "PopupTarget",
                Width = 80,
                Height = 28,
            };
            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = window,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = true,
                AllowsTransparency = allowsTransparency,
                Child = new Border
                {
                    Width = 100,
                    Height = 40,
                    Background = Brushes.White,
                    Child = popupButton,
                },
            };
            panel.Children.Add(popup);
            try
            {
                popup.IsOpen = true;
                window.UpdateLayout();
                window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.Background);

                var popupRoot = PresentationSource.FromVisual(popupButton)?.RootVisual;
                Assert.NotNull(popupRoot);
                var screenPoint = InvokeResolveClickPoint(popupButton, 0, 0);
                AssertPointInsideElement(popupRoot!, popupButton, screenPoint);
            }
            finally
            {
                popup.IsOpen = false;
                panel.Children.Remove(popup);
            }
        }
    }

    private static void ExerciseResolveDragPointsRefreshesFromPointAfterScroll(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var scrollViewer = new ScrollViewer
        {
            Height = 90,
            Width = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var inner = new StackPanel();
        var item1 = new Button { Content = "Item1", Height = 40 };
        var item2 = new Button { Content = "Item2", Height = 40 };
        var item3 = new Button { Content = "Item3", Height = 40 };
        inner.Children.Add(item1);
        inner.Children.Add(item2);
        inner.Children.Add(item3);
        scrollViewer.Content = inner;
        panel.Children.Add(scrollViewer);
        window.UpdateLayout();

        // item3 (80..120) scrolls the 90px viewport to 30..120, shifting item1 to -30..10 (still partially visible).
        // The pre-scroll center of item1 (viewport Y=20) would now hit item2 instead of item1.
        var (fromPoint, toPoint) = ((Point, Point))ResolveDragPointsMethod.Invoke(null, [item1, item3])!;
        Assert.True(scrollViewer.VerticalOffset > 0);
        AssertPointInsideElement(window, item1, fromPoint);
        AssertPointInsideElement(window, item3, toPoint);

        // When destination scrolls the source completely out of view, ResolveDragScreenPoints must fail instead of dragging a neighbor.
        var farScroll = new ScrollViewer
        {
            Height = 80,
            Width = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var farInner = new StackPanel();
        var topSource = new Button { Content = "Top", Height = 40 };
        farInner.Children.Add(topSource);
        farInner.Children.Add(new Border { Height = 200 });
        var farTarget = new Button { Content = "Bottom", Height = 40 };
        farInner.Children.Add(farTarget);
        farScroll.Content = farInner;
        panel.Children.Add(farScroll);
        window.UpdateLayout();

        var tie = Assert.Throws<TargetInvocationException>(() => ResolveDragPointsMethod.Invoke(null, [topSource, farTarget]));
        var ex = Assert.IsType<ElementActionException>(tie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
    }

    private static void ExerciseNonFiniteClickAtAndClickablePoint(StackPanel panel, Window window)
    {
        panel.Children.Clear();
        var button = new Button
        {
            Content = "FiniteCheck",
            Width = 80,
            Height = 24,
        };
        panel.Children.Add(button);
        window.UpdateLayout();

        foreach (var badOffset in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var tie = Assert.Throws<TargetInvocationException>(() => ClickAtElementMethod.Invoke(null, [button, badOffset, 0.0]));
            var ex = Assert.IsType<ElementActionException>(tie.InnerException);
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }

        var infinitePeerElement = new InfiniteClickableElement { Width = 60, Height = 24 };
        panel.Children.Add(infinitePeerElement);
        window.UpdateLayout();

        var fallbackPoint = InvokeResolveClickPoint(infinitePeerElement, 0, 0);
        AssertPointInsideElement(window, infinitePeerElement, fallbackPoint);
    }

    private static Point InvokeResolveClickPoint(FrameworkElement element, double offsetX, double offsetY) =>
        (Point)ResolveClickPointMethod.Invoke(null, [element, offsetX, offsetY, true])!;

    private sealed class InfiniteClickableElement : FrameworkElement
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new InfiniteClickablePeer(this);
    }

    private sealed class InfiniteClickablePeer(InfiniteClickableElement owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override Point GetClickablePointCore() => new(double.PositiveInfinity, double.NegativeInfinity);
    }

    private static void AssertPointInsideElement(Visual rootVisual, FrameworkElement container, Point screenPoint)
    {
        var pointInRoot = rootVisual.PointFromScreen(screenPoint);
        var bounds = container.TransformToAncestor(rootVisual).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        bounds.Inflate(1, 1);
        Assert.True(bounds.Contains(pointInRoot), $"Expected point {pointInRoot} inside container bounds {bounds}.");
    }
}
