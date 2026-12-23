using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <see cref="WpfActionabilityChecker"/> stability sampling, transform tracking, timeout clamping, popup/overlay occlusion, clipping, hyperlink resolution, and shutdown cancellation.
/// </summary>
internal static class WpfActionabilityCheckerTests
{
    private static readonly MethodInfo PushShutdownTokenMethod = typeof(Agent).GetMethod(
        "PushShutdownToken",
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    /// <summary>
    /// Runs all <see cref="WpfActionabilityChecker"/> checks on the shared WPF <see cref="Application"/>.
    /// </summary>
    /// <param name="ownerWindow">Shown owner window.</param>
    internal static void Exercise(Window ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(ownerWindow);

        var rootGrid = new Grid { Width = 360, Height = 320 };
        var window = new Window
        {
            Title = "ActionabilityTestWindow",
            Width = 380,
            Height = 360,
            Left = 40,
            Top = 40,
            Content = rootGrid,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            ExerciseStationaryConvergesOnUiThread(rootGrid, window);
            ExerciseAnimatingTranslateTransformFailsWithAnimating(rootGrid, window);
            ExerciseAnimatingScaleAndRotateTransformsFailWithAnimating(rootGrid, window);
            ExerciseTimeoutClampsWaitDuration(rootGrid, window);
            ExerciseOverlayBorderOcclusionDetected(rootGrid, window);
            ExerciseOpenPopupOcclusionAndPopupTarget(rootGrid, window);
            ExerciseScrollViewerPartialAndFullClipping(rootGrid, window);
            ExerciseZeroSizeDetachedAndNotHitTestVisibleRejected(rootGrid, window);
            ExerciseHyperlinkTargetSupported(rootGrid, window);
            ExerciseOcclusionOnlyModeAllowsMovingTarget(rootGrid, window);
            ExerciseShutdownTokenInterruptsWaitPromptly(rootGrid, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseStationaryConvergesOnUiThread(Grid rootGrid, Window window)
    {
        var button = new Button
        {
            Content = "Stable",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(button, "StableBtn");
        rootGrid.Children.Add(button);
        window.UpdateLayout();

        var checker = new WpfActionabilityChecker(new FixedResolver(button, "StableBtn"));
        checker.WaitForStable(
            new ElementSelector { AutomationId = "StableBtn" },
            new ActionabilityCheckOptions
            {
                StableFrames = 3,
                FrameIntervalMs = 5,
                TimeoutMs = 1000,
                CheckOcclusion = true,
            }
        );

        rootGrid.Children.Remove(button);
    }

    private static void ExerciseAnimatingTranslateTransformFailsWithAnimating(Grid rootGrid, Window window)
    {
        var translate = new TranslateTransform(0, 0);
        var button = new Button
        {
            Content = "Slide",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = translate,
        };
        AutomationProperties.SetAutomationId(button, "SlideBtn");
        rootGrid.Children.Add(button);
        window.UpdateLayout();

        var step = 0;
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(10),
            DispatcherPriority.Render,
            (_, _) => translate.X = ++step * 4,
            window.Dispatcher
        );
        timer.Start();
        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(button, "SlideBtn"));
            var ex = Assert.Throws<ElementActionException>(() =>
                checker.WaitForStable(
                    new ElementSelector { AutomationId = "SlideBtn" },
                    new ActionabilityCheckOptions
                    {
                        StableFrames = 3,
                        FrameIntervalMs = 15,
                        TimeoutMs = 120,
                    }
                )
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
            Assert.Contains("animating", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            timer.Stop();
            rootGrid.Children.Remove(button);
        }
    }

    private static void ExerciseAnimatingScaleAndRotateTransformsFailWithAnimating(Grid rootGrid, Window window)
    {
        var scale = new ScaleTransform(1.0, 1.0);
        var scaledButton = new Button
        {
            Content = "Scale",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = scale,
        };
        AutomationProperties.SetAutomationId(scaledButton, "ScaleBtn");
        rootGrid.Children.Add(scaledButton);
        window.UpdateLayout();

        var beforeScale = WpfActionabilityChecker.SampleBounds(scaledButton, "ScaleBtn");
        scale.ScaleX = 1.5;
        window.UpdateLayout();
        var afterScale = WpfActionabilityChecker.SampleBounds(scaledButton, "ScaleBtn");
        Assert.True(Math.Abs(afterScale.Width - beforeScale.Width) > 40, $"Expected logical width change, got {beforeScale} -> {afterScale}.");

        var rotate = new RotateTransform(0);
        scaledButton.RenderTransform = rotate;
        scale.ScaleX = 1.0;
        window.UpdateLayout();
        var beforeRotate = WpfActionabilityChecker.SampleBounds(scaledButton, "ScaleBtn");
        rotate.Angle = 30;
        window.UpdateLayout();
        var afterRotate = WpfActionabilityChecker.SampleBounds(scaledButton, "ScaleBtn");
        Assert.False(beforeRotate.Matches(afterRotate, 0.5), $"Expected rotated AABB change, got {beforeRotate} -> {afterRotate}.");

        var step = 0;
        scaledButton.RenderTransform = scale;
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(10),
            DispatcherPriority.Render,
            (_, _) => scale.ScaleX = 1.0 + (++step * 0.1),
            window.Dispatcher
        );
        timer.Start();
        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(scaledButton, "ScaleBtn"));
            var ex = Assert.Throws<ElementActionException>(() =>
                checker.WaitForStable(
                    new ElementSelector { AutomationId = "ScaleBtn" },
                    new ActionabilityCheckOptions
                    {
                        StableFrames = 3,
                        FrameIntervalMs = 15,
                        TimeoutMs = 120,
                    }
                )
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
            Assert.Contains("animating", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            timer.Stop();
            rootGrid.Children.Remove(scaledButton);
        }
    }

    private static void ExerciseTimeoutClampsWaitDuration(Grid rootGrid, Window window)
    {
        var translate = new TranslateTransform(0, 0);
        var button = new Button
        {
            Content = "Clamp",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = translate,
        };
        AutomationProperties.SetAutomationId(button, "ClampBtn");
        rootGrid.Children.Add(button);
        window.UpdateLayout();

        var step = 0;
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(10),
            DispatcherPriority.Render,
            (_, _) => translate.X = ++step * 3,
            window.Dispatcher
        );
        timer.Start();
        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(button, "ClampBtn"));
            var sw = Stopwatch.StartNew();
            var ex = Assert.Throws<ElementActionException>(() =>
                checker.WaitForStable(
                    new ElementSelector { AutomationId = "ClampBtn" },
                    new ActionabilityCheckOptions
                    {
                        StableFrames = 3,
                        FrameIntervalMs = 5000,
                        TimeoutMs = 80,
                    }
                )
            );
            sw.Stop();
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"Expected wait clamped near 80ms, took {sw.Elapsed}.");
        }
        finally
        {
            timer.Stop();
            rootGrid.Children.Remove(button);
        }
    }

    private static void ExerciseOverlayBorderOcclusionDetected(Grid rootGrid, Window window)
    {
        var button = new Button
        {
            Content = "Covered",
            Width = 120,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(button, "CoveredBtn");

        var overlay = new Border
        {
            Width = 140,
            Height = 60,
            Background = Brushes.LightGray,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(overlay, "ModalOverlay");

        rootGrid.Children.Add(button);
        rootGrid.Children.Add(overlay);
        window.UpdateLayout();

        try
        {
            var occluder = WpfActionabilityChecker.DetectOccluder(button, "CoveredBtn");
            Assert.Equal("Border(ModalOverlay)", occluder);

            var checker = new WpfActionabilityChecker(new FixedResolver(button, "CoveredBtn"));
            var ex = Assert.Throws<ElementActionException>(() =>
                checker.WaitForStable(
                    new ElementSelector { AutomationId = "CoveredBtn" },
                    new ActionabilityCheckOptions
                    {
                        StableFrames = 2,
                        FrameIntervalMs = 10,
                        TimeoutMs = 60,
                        CheckOcclusion = true,
                    }
                )
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
            Assert.Contains("occluded by Border(ModalOverlay)", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            rootGrid.Children.Remove(overlay);
            rootGrid.Children.Remove(button);
        }
    }

    private static void ExerciseOpenPopupOcclusionAndPopupTarget(Grid rootGrid, Window window)
    {
        var button = new Button
        {
            Content = "UnderPopup",
            Width = 120,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(button, "UnderPopupBtn");

        var popupButton = new Button
        {
            Content = "InsidePopup",
            Width = 120,
            Height = 40,
        };
        AutomationProperties.SetAutomationId(popupButton, "InsidePopupBtn");

        var popupBorder = new Border
        {
            Background = Brushes.White,
            Width = 140,
            Height = 60,
            Child = popupButton,
        };
        AutomationProperties.SetAutomationId(popupBorder, "PopupSheet");

        var popup = new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.Center,
            StaysOpen = true,
            Child = popupBorder,
        };

        rootGrid.Children.Add(button);
        rootGrid.Children.Add(popup);
        window.UpdateLayout();
        popup.IsOpen = true;
        window.UpdateLayout();
        WpfDispatch.Idle(window, TimeSpan.FromMilliseconds(50));

        try
        {
            var occluder = WpfActionabilityChecker.DetectOccluder(button, "UnderPopupBtn");
            Assert.NotNull(occluder);

            // Target inside an open Popup must use PresentationSource.RootVisual (PopupRoot) instead of throwing InvalidOperationException.
            Assert.Null(WpfActionabilityChecker.DetectOccluder(popupButton, "InsidePopupBtn"));
        }
        finally
        {
            popup.IsOpen = false;
            rootGrid.Children.Remove(popup);
            rootGrid.Children.Remove(button);
        }
    }

    private static void ExerciseScrollViewerPartialAndFullClipping(Grid rootGrid, Window window)
    {
        var scrollViewer = new ScrollViewer
        {
            Width = 160,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var inner = new StackPanel();
        var tallButton = new Button
        {
            Content = "Tall",
            Width = 120,
            Height = 120,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetAutomationId(tallButton, "TallBtn");
        var lowerButton = new Button
        {
            Content = "Offscreen",
            Width = 120,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetAutomationId(lowerButton, "OffscreenBtn");
        inner.Children.Add(tallButton);
        inner.Children.Add(lowerButton);
        scrollViewer.Content = inner;
        rootGrid.Children.Add(scrollViewer);
        window.UpdateLayout();

        try
        {
            // Geometric center of tallButton is at y=60 (clipped by 40px viewport), so hit-test must use visible center y=20.
            Assert.Null(WpfActionabilityChecker.DetectOccluder(tallButton, "TallBtn"));

            // Fully scrolled-out lowerButton must fail with element.notActionable.
            var ex = Assert.Throws<ElementActionException>(() => WpfActionabilityChecker.DetectOccluder(lowerButton, "OffscreenBtn"));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
        }
        finally
        {
            rootGrid.Children.Remove(scrollViewer);
        }
    }

    private static void ExerciseZeroSizeDetachedAndNotHitTestVisibleRejected(Grid rootGrid, Window window)
    {
        var zero = new Border
        {
            Width = 0,
            Height = 0,
            Background = Brushes.Red,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(zero, "ZeroBorder");
        rootGrid.Children.Add(zero);
        window.UpdateLayout();
        try
        {
            var zeroBoundsEx = Assert.Throws<ElementActionException>(() => WpfActionabilityChecker.SampleBounds(zero, "ZeroBorder"));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroBoundsEx.Code);
            var zeroOccluderEx = Assert.Throws<ElementActionException>(() => WpfActionabilityChecker.DetectOccluder(zero, "ZeroBorder"));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, zeroOccluderEx.Code);
        }
        finally
        {
            rootGrid.Children.Remove(zero);
        }

        var detached = new Button
        {
            Content = "Detached",
            Width = 80,
            Height = 30,
        };
        var detachedBoundsEx = Assert.Throws<ElementActionException>(() => WpfActionabilityChecker.SampleBounds(detached, "DetachedBtn"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, detachedBoundsEx.Code);
        var detachedOccluderEx = Assert.Throws<ElementActionException>(() => WpfActionabilityChecker.DetectOccluder(detached, "DetachedBtn"));
        Assert.Equal(GraftErrorCodes.ElementNotActionable, detachedOccluderEx.Code);

        var ghost = new Button
        {
            Content = "Ghost",
            Width = 100,
            Height = 32,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(ghost, "GhostBtn");
        rootGrid.Children.Add(ghost);
        window.UpdateLayout();
        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(ghost, "GhostBtn"));
            var ghostEx = Assert.Throws<ElementActionException>(() =>
                checker.WaitForStable(
                    new ElementSelector { AutomationId = "GhostBtn" },
                    new ActionabilityCheckOptions
                    {
                        CheckStability = false,
                        CheckOcclusion = true,
                        TimeoutMs = 100,
                    }
                )
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ghostEx.Code);
        }
        finally
        {
            rootGrid.Children.Remove(ghost);
        }
    }

    private static void ExerciseHyperlinkTargetSupported(Grid rootGrid, Window window)
    {
        var link = new Hyperlink(new Run("Open docs"));
        AutomationProperties.SetAutomationId(link, "DocsLink");
        var textBlock = new TextBlock { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        textBlock.Inlines.Add(link);
        rootGrid.Children.Add(textBlock);
        window.UpdateLayout();

        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(link, "DocsLink"));
            checker.WaitForStable(
                new ElementSelector { AutomationId = "DocsLink" },
                new ActionabilityCheckOptions
                {
                    StableFrames = 2,
                    FrameIntervalMs = 5,
                    TimeoutMs = 500,
                    CheckOcclusion = true,
                }
            );
        }
        finally
        {
            rootGrid.Children.Remove(textBlock);
        }
    }

    private static void ExerciseOcclusionOnlyModeAllowsMovingTarget(Grid rootGrid, Window window)
    {
        var translate = new TranslateTransform(0, 0);
        var button = new Button
        {
            Content = "Moving",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = translate,
        };
        AutomationProperties.SetAutomationId(button, "MovingBtn");
        rootGrid.Children.Add(button);
        window.UpdateLayout();

        var step = 0;
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(5),
            DispatcherPriority.Render,
            (_, _) => translate.X = ++step * 10,
            window.Dispatcher
        );
        timer.Start();
        try
        {
            var checker = new WpfActionabilityChecker(new FixedResolver(button, "MovingBtn"));
            checker.WaitForStable(
                new ElementSelector { AutomationId = "MovingBtn" },
                new ActionabilityCheckOptions
                {
                    CheckStability = false,
                    CheckOcclusion = true,
                    StableFrames = 1,
                    FrameIntervalMs = 20,
                    TimeoutMs = 300,
                }
            );
        }
        finally
        {
            timer.Stop();
            rootGrid.Children.Remove(button);
        }
    }

    private static void ExerciseShutdownTokenInterruptsWaitPromptly(Grid rootGrid, Window window)
    {
        var button = new Button
        {
            Content = "WaitCancel",
            Width = 100,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(button, "CancelBtn");
        var overlay = new Border
        {
            Width = 120,
            Height = 50,
            Background = Brushes.LightGray,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(overlay, "CancelOverlay");
        rootGrid.Children.Add(button);
        rootGrid.Children.Add(overlay);
        window.UpdateLayout();

        try
        {
            using var cts = new CancellationTokenSource();
            cts.CancelAfter(60);

            var checker = new WpfActionabilityChecker(new FixedResolver(button, "CancelBtn"));
            var sw = Stopwatch.StartNew();
            ElementActionException ex;
            using ((IDisposable)PushShutdownTokenMethod.Invoke(null, [cts.Token])!)
            {
                ex = Assert.Throws<ElementActionException>(() =>
                    checker.WaitForStable(
                        new ElementSelector { AutomationId = "CancelBtn" },
                        new ActionabilityCheckOptions
                        {
                            CheckStability = false,
                            CheckOcclusion = true,
                            FrameIntervalMs = 5000,
                            TimeoutMs = 5000,
                        }
                    )
                );
            }

            sw.Stop();
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"Expected prompt shutdown cancellation, took {sw.Elapsed}.");
        }
        finally
        {
            rootGrid.Children.Remove(overlay);
            rootGrid.Children.Remove(button);
        }
    }

    private sealed class FixedResolver(object target, string automationId) : IElementResolver
    {
        public ResolvedElement Resolve(ElementSelector selector) =>
            new()
            {
                Target = target,
                AutomationId = automationId,
                RuntimeId = 1,
                ControlType = target.GetType().Name,
            };
    }
}
