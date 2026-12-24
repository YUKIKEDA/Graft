using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for best-effort window activation via <see cref="WpfInputInjection.TryActivateWindow"/>,
/// <see cref="WpfWindowHost.SwitchWindow"/>, and <see cref="WpfElementInvoker"/>.
/// </summary>
public sealed class WpfWindowActivationTests
{
    /// <summary>
    /// TryActivateWindow ignores a null window without throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread
    ///
    /// Steps:
    /// - Call WpfInputInjection.TryActivateWindow(null)
    ///
    /// Expected:
    /// - Returns without throwing
    /// </remarks>
    [Fact]
    public void TryActivateWindow_NullWindow_DoesNotThrow()
    {
        RunOnSta(() =>
        {
            var ex = Record.Exception(() => WpfInputInjection.TryActivateWindow(null));
            Assert.Null(ex);
        });
    }

    /// <summary>
    /// TryActivateWindow catches InvalidOperationException on a closed window without throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window that has already been closed
    ///
    /// Steps:
    /// - Create a Window, close it, then call WpfInputInjection.TryActivateWindow(window)
    ///
    /// Expected:
    /// - Returns without throwing
    /// </remarks>
    [Fact]
    public void TryActivateWindow_ClosedWindow_DoesNotThrow()
    {
        RunOnSta(() =>
        {
            var window = new Window { Width = 200, Height = 120 };
            window.Close();

            var ex = Record.Exception(() => WpfInputInjection.TryActivateWindow(window));
            Assert.Null(ex);
        });
    }

    /// <summary>
    /// TryActivateWindowCore restores a minimized window to Normal and does not throw when SetForegroundWindow returns false.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a minimized WPF Window
    /// - Custom SetForegroundWindow delegate returning false to simulate OS foreground lock denial
    ///
    /// Steps:
    /// - Call WpfInputInjection.TryActivateWindowCore with a delegate returning false
    ///
    /// Expected:
    /// - WindowState becomes Normal
    /// - SetForegroundWindow receives a non-zero window handle
    /// - Returns without throwing
    /// </remarks>
    [Fact]
    public void TryActivateWindowCore_SetForegroundDenied_RestoresMinimizedAndDoesNotThrow()
    {
        RunOnSta(() =>
        {
            var window = new Window
            {
                Width = 200,
                Height = 120,
                WindowState = WindowState.Minimized,
            };
            var receivedHandle = IntPtr.Zero;
            try
            {
                var ex = Record.Exception(() =>
                    WpfInputInjection.TryActivateWindowCore(
                        window,
                        handle =>
                        {
                            receivedHandle = handle;
                            return false;
                        }
                    )
                );

                Assert.Null(ex);
                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.NotEqual(IntPtr.Zero, receivedHandle);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// TryActivateWindow returns immediately without invoking SetForegroundWindow when the window dispatcher has shut down.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a WPF Window whose Dispatcher is shut down before activation
    ///
    /// Steps:
    /// - Shut down the current thread's Dispatcher
    /// - Call WpfInputInjection.TryActivateWindowCore on the window
    ///
    /// Expected:
    /// - Returns immediately without throwing and without calling SetForegroundWindow
    /// </remarks>
    [Fact]
    public void TryActivateWindow_ShutdownDispatcher_ReturnsImmediatelyWithoutThrowing()
    {
        RunOnSta(() =>
        {
            var window = new Window
            {
                Width = 200,
                Height = 120,
                WindowState = WindowState.Minimized,
            };
            WpfTestDispatcher.ShutdownCurrent();
            Assert.True(window.Dispatcher.HasShutdownFinished);

            var called = false;
            var ex = Record.Exception(() =>
                WpfInputInjection.TryActivateWindowCore(
                    window,
                    _ =>
                    {
                        called = true;
                        return true;
                    }
                )
            );

            Assert.Null(ex);
            Assert.False(called);
        });
    }

    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);

        var windowsCatalog = Agent.Backend?.WindowCatalog ?? throw new InvalidOperationException("Window catalog was not registered.");
        var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");
        var originalId = windowsCatalog.ListWindows().Windows.Single(w => w.Title == originalWindow.Title).WindowId;

        var buttonClicks = 0;
        var button = new Button { Content = "ActivateAndInvoke" };
        AutomationProperties.SetAutomationId(button, "ActivationInvokeButton");
        button.Click += (_, _) => buttonClicks++;

        var linkClicks = 0;
        var link = new Hyperlink(new Run("ActivateAndClickLink"));
        AutomationProperties.SetAutomationId(link, "ActivationInvokeHyperlink");
        link.Click += (_, _) => linkClicks++;
        var linkHost = new TextBlock();
        linkHost.Inlines.Add(link);

        var panel = new StackPanel();
        panel.Children.Add(button);
        panel.Children.Add(linkHost);

        var secondary = new Window
        {
            Title = "WindowActivationTestSecondary",
            Width = 260,
            Height = 180,
            Content = panel,
        };

        try
        {
            secondary.Show();
            secondary.UpdateLayout();

            var secondaryId = windowsCatalog.ListWindows().Windows.Single(w => w.Title == secondary.Title).WindowId;

            secondary.WindowState = WindowState.Minimized;
            windowsCatalog.SwitchWindow(secondaryId);
            Assert.Equal(WindowState.Normal, secondary.WindowState);

            secondary.WindowState = WindowState.Minimized;
            invoker.Invoke(new ElementSelector { AutomationId = "ActivationInvokeButton" });
            Assert.Equal(WindowState.Normal, secondary.WindowState);
            Assert.Equal(1, buttonClicks);

            secondary.WindowState = WindowState.Minimized;
            invoker.Invoke(new ElementSelector { AutomationId = "ActivationInvokeHyperlink" });
            Assert.Equal(WindowState.Normal, secondary.WindowState);
            Assert.Equal(1, linkClicks);

            secondary.WindowState = WindowState.Minimized;
            invoker.BeginInvoke(new ElementSelector { AutomationId = "ActivationInvokeButton" });
            secondary.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            Assert.Equal(WindowState.Normal, secondary.WindowState);
            Assert.Equal(2, buttonClicks);

            secondary.WindowState = WindowState.Minimized;
            invoker.BeginInvoke(new ElementSelector { AutomationId = "ActivationInvokeHyperlink" });
            secondary.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            Assert.Equal(WindowState.Normal, secondary.WindowState);
            Assert.Equal(2, linkClicks);

            ExerciseHostActivateWindow(originalWindow, secondary);
        }
        finally
        {
            windowsCatalog.SwitchWindow(originalId);
            if (secondary.IsVisible)
            {
                secondary.Close();
            }
        }
    }

    private static void ExerciseHostActivateWindow(Window originalWindow, Window secondary)
    {
        var host = new WpfWindowHost();
        var windows = host.ListWindows().Windows;
        var originalId = windows.Single(w => w.Title == originalWindow.Title).WindowId;
        var secondaryId = windows.Single(w => w.Title == secondary.Title).WindowId;

        host.SwitchWindow(originalId);
        Assert.Same(originalWindow, host.GetTargetWindow());

        // Activating secondary by explicit id restores it from Minimized without changing the target window.
        secondary.WindowState = WindowState.Minimized;
        host.ActivateWindow(secondaryId);
        Assert.Equal(WindowState.Normal, secondary.WindowState);
        Assert.Same(originalWindow, host.GetTargetWindow());

        // Activating with windowId == null targets the current target window.
        host.SwitchWindow(secondaryId);
        secondary.WindowState = WindowState.Minimized;
        host.ActivateWindow(null);
        Assert.Equal(WindowState.Normal, secondary.WindowState);
        Assert.Same(secondary, host.GetTargetWindow());

        // Closing secondary makes both explicit-id and closed-target ActivateWindow throw window.notFound.
        secondary.Close();

        var explicitClosed = Assert.Throws<ElementResolveException>(() => host.ActivateWindow(secondaryId));
        Assert.Equal(GraftErrorCodes.WindowNotFound, explicitClosed.Code);

        var targetClosed = Assert.Throws<ElementResolveException>(() => host.ActivateWindow(null));
        Assert.Equal(GraftErrorCodes.WindowNotFound, targetClosed.Code);

        host.SwitchWindow(originalId);
        host.ActivateWindow(null);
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
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
