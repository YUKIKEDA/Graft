using System.Windows;
using Graft.Instrumentation.Actions;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for <see cref="WpfWindowHost"/> geometry and window-state helpers.
/// </summary>
public sealed class WpfWindowGeometryTests
{
    /// <summary>
    /// ApplyResize restores a maximized window to Normal, updates Width/Height, and fires SizeChanged.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window initially set to Maximized
    ///
    /// Steps:
    /// - Call WpfWindowHost.ApplyResize(window, 640, 480)
    ///
    /// Expected:
    /// - WindowState becomes Normal, Width is 640, Height is 480
    /// </remarks>
    [Fact]
    public void ApplyResize_FromMaximized_RestoresNormalAndSetsDimensions()
    {
        RunOnSta(() =>
        {
            var window = new Window
            {
                Width = 300,
                Height = 200,
                WindowState = WindowState.Maximized,
            };
            try
            {
                WpfWindowHost.ApplyResize(window, 640, 480);

                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.Equal(640, window.Width);
                Assert.Equal(480, window.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ApplyResize rejects non-positive or non-finite dimensions with ElementActionException (action.failed).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window
    /// - InlineData covers zero, negative, NaN, and Infinity dimensions
    ///
    /// Steps:
    /// - Call WpfWindowHost.ApplyResize with each invalid dimension pair
    ///
    /// Expected:
    /// - Throws ElementActionException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData(0, 400)]
    [InlineData(-10, 400)]
    [InlineData(400, 0)]
    [InlineData(double.NaN, 400)]
    [InlineData(400, double.PositiveInfinity)]
    public void ApplyResize_InvalidDimensions_ThrowsActionFailed(double width, double height)
    {
        RunOnSta(() =>
        {
            var window = new Window();
            try
            {
                var ex = Assert.Throws<ElementActionException>(() => WpfWindowHost.ApplyResize(window, width, height));
                Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ApplyMove updates Left and Top on a WPF Window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window
    ///
    /// Steps:
    /// - Call WpfWindowHost.ApplyMove(window, 120, 80)
    ///
    /// Expected:
    /// - Window.Left is 120 and Window.Top is 80
    /// </remarks>
    [Fact]
    public void ApplyMove_ValidCoordinates_UpdatesLeftAndTop()
    {
        RunOnSta(() =>
        {
            var window = new Window { WindowState = WindowState.Maximized };
            try
            {
                WpfWindowHost.ApplyMove(window, 120, 80);

                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.Equal(120, window.Left);
                Assert.Equal(80, window.Top);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ApplyMove rejects non-finite coordinates with ElementActionException (action.failed).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window
    /// - InlineData covers NaN, PositiveInfinity, and NegativeInfinity for Left and Top
    ///
    /// Steps:
    /// - Call WpfWindowHost.ApplyMove with each non-finite coordinate pair
    ///
    /// Expected:
    /// - Throws ElementActionException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData(double.NaN, 10)]
    [InlineData(10, double.NaN)]
    [InlineData(double.PositiveInfinity, 10)]
    [InlineData(10, double.NegativeInfinity)]
    public void ApplyMove_NonFiniteCoordinates_ThrowsActionFailed(double left, double top)
    {
        RunOnSta(() =>
        {
            var window = new Window();
            try
            {
                var ex = Assert.Throws<ElementActionException>(() => WpfWindowHost.ApplyMove(window, left, top));
                Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ApplyWindowState transitions between normal, minimized, and maximized, and rejects unknown state names.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window
    ///
    /// Steps:
    /// - Call ApplyWindowState for maximized, minimized, and normal
    /// - Call ApplyWindowState for an unknown state string
    ///
    /// Expected:
    /// - WindowState matches each valid wire state
    /// - Unknown state throws ElementActionException with code action.failed
    /// </remarks>
    [Fact]
    public void ApplyWindowState_TransitionsAndRejectsUnknown()
    {
        RunOnSta(() =>
        {
            var window = new Window();
            try
            {
                WpfWindowHost.ApplyWindowState(window, WindowStates.Maximized);
                Assert.Equal(WindowState.Maximized, window.WindowState);

                WpfWindowHost.ApplyWindowState(window, WindowStates.Minimized);
                Assert.Equal(WindowState.Minimized, window.WindowState);

                WpfWindowHost.ApplyWindowState(window, WindowStates.Normal);
                Assert.Equal(WindowState.Normal, window.WindowState);

                var ex = Assert.Throws<ElementActionException>(() => WpfWindowHost.ApplyWindowState(window, "fullscreen"));
                Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            }
            finally
            {
                window.Close();
            }
        });
    }

    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);
        var host = new WpfWindowHost();
        var originalId = host.ListWindows().Windows.Single(w => w.Title == originalWindow.Title).WindowId;

        var secondary = new Window
        {
            Title = "WindowGeometryHostTest",
            SizeToContent = SizeToContent.WidthAndHeight,
            Left = 40,
            Top = 40,
            Content = new System.Windows.Controls.Border { Width = 100, Height = 60 },
        };

        try
        {
            secondary.Show();
            secondary.UpdateLayout();
            var secondaryId = host.ListWindows().Windows.Single(w => w.Title == secondary.Title).WindowId;

            host.ResizeWindow(secondaryId, 420, 310);
            Assert.Equal(SizeToContent.Manual, secondary.SizeToContent);
            Assert.InRange(secondary.Width, 419, 421);
            Assert.InRange(secondary.Height, 309, 311);

            host.MoveWindow(secondaryId, 110, 90);
            Assert.InRange(secondary.Left, 109, 111);
            Assert.InRange(secondary.Top, 89, 91);

            host.SetWindowState(secondaryId, WindowStates.Maximized);
            Assert.Equal(WindowState.Maximized, secondary.WindowState);

            host.SetWindowState(secondaryId, WindowStates.Normal);
            Assert.Equal(WindowState.Normal, secondary.WindowState);

            secondary.Close();

            var resizeClosed = Assert.Throws<Graft.Instrumentation.Elements.ElementResolveException>(() => host.ResizeWindow(secondaryId, 300, 200));
            Assert.Equal(GraftErrorCodes.WindowNotFound, resizeClosed.Code);

            var moveClosed = Assert.Throws<Graft.Instrumentation.Elements.ElementResolveException>(() => host.MoveWindow(secondaryId, 50, 50));
            Assert.Equal(GraftErrorCodes.WindowNotFound, moveClosed.Code);

            var stateClosed = Assert.Throws<Graft.Instrumentation.Elements.ElementResolveException>(() =>
                host.SetWindowState(secondaryId, WindowStates.Normal)
            );
            Assert.Equal(GraftErrorCodes.WindowNotFound, stateClosed.Code);
        }
        finally
        {
            host.SwitchWindow(originalId);
            if (secondary.IsVisible)
            {
                secondary.Close();
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                WpfTestDispatcher.ShutdownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA thread did not complete in time.");
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
