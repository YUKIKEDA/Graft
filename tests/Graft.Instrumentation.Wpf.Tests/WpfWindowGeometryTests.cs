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
