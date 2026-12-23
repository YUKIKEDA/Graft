using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <see cref="WpfElementInvoker.BeginInvoke"/> synchronous validation and async exception handling.
/// </summary>
internal static class WpfBeginInvokeGuardTests
{
    /// <summary>
    /// Runs <c>BeginInvoke</c> guard checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");

        ExerciseSynchronousValidation(panel, window, invoker);
        ExerciseAsyncExceptionGuard(panel, window, invoker);
        ExerciseDisabledBeforeCallback(panel, window, invoker);
    }

    private static void ExerciseSynchronousValidation(StackPanel panel, Window window, IElementInvoker invoker)
    {
        var unhandled = false;
        DispatcherUnhandledExceptionEventHandler handler = (_, args) =>
        {
            unhandled = true;
            args.Handled = true;
        };

        Application.Current.DispatcherUnhandledException += handler;
        try
        {
            var missing = Assert.Throws<ElementResolveException>(() =>
                invoker.BeginInvoke(new ElementSelector { AutomationId = "MissingBeginInvoke" })
            );
            Assert.Equal(GraftErrorCodes.ElementNotFound, missing.Code);

            var disabledButton = new Button { Content = "Disabled", IsEnabled = false };
            AutomationProperties.SetAutomationId(disabledButton, "DisabledBeginInvoke");
            panel.Children.Add(disabledButton);
            window.UpdateLayout();

            var notActionable = Assert.Throws<ElementActionException>(() =>
                invoker.BeginInvoke(new ElementSelector { AutomationId = "DisabledBeginInvoke" })
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, notActionable.Code);

            window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            Assert.False(unhandled);
        }
        finally
        {
            Application.Current.DispatcherUnhandledException -= handler;
        }
    }

    private static void ExerciseAsyncExceptionGuard(StackPanel panel, Window window, IElementInvoker invoker)
    {
        var throwingButton = new Button { Content = "Throw" };
        AutomationProperties.SetAutomationId(throwingButton, "ThrowingBeginInvoke");
        panel.Children.Add(throwingButton);
        window.UpdateLayout();

        var unhandled = false;
        DispatcherUnhandledExceptionEventHandler handler = (_, args) =>
        {
            unhandled = true;
            args.Handled = true;
        };

        var listener = new CapturingTraceListener();
        Trace.Listeners.Add(listener);
        Application.Current.DispatcherUnhandledException += handler;
        WpfControlActions.RegisterInvoke<Button>(button =>
        {
            if (ReferenceEquals(button, throwingButton))
            {
                throw new InvalidOperationException("Boom from BeginInvoke");
            }

            return false;
        });

        try
        {
            invoker.BeginInvoke(new ElementSelector { AutomationId = "ThrowingBeginInvoke" });
            window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

            Assert.False(unhandled);
            Assert.Contains(
                listener.Messages,
                m => m.Contains("ThrowingBeginInvoke", StringComparison.Ordinal) && m.Contains("Boom from BeginInvoke", StringComparison.Ordinal)
            );
        }
        finally
        {
            WpfControlActions.Clear();
            Application.Current.DispatcherUnhandledException -= handler;
            Trace.Listeners.Remove(listener);
        }
    }

    private static void ExerciseDisabledBeforeCallback(StackPanel panel, Window window, IElementInvoker invoker)
    {
        var clicks = 0;
        var button = new Button { Content = "LaterDisabled" };
        AutomationProperties.SetAutomationId(button, "LaterDisabledBeginInvoke");
        button.Click += (_, _) => clicks++;
        panel.Children.Add(button);
        window.UpdateLayout();

        var unhandled = false;
        DispatcherUnhandledExceptionEventHandler handler = (_, args) =>
        {
            unhandled = true;
            args.Handled = true;
        };

        var listener = new CapturingTraceListener();
        Trace.Listeners.Add(listener);
        Application.Current.DispatcherUnhandledException += handler;
        try
        {
            invoker.BeginInvoke(new ElementSelector { AutomationId = "LaterDisabledBeginInvoke" });
            button.IsEnabled = false;
            window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

            Assert.False(unhandled);
            Assert.Equal(0, clicks);
            Assert.Contains(listener.Messages, m => m.Contains("LaterDisabledBeginInvoke", StringComparison.Ordinal));
        }
        finally
        {
            Application.Current.DispatcherUnhandledException -= handler;
            Trace.Listeners.Remove(listener);
        }
    }

    private sealed class CapturingTraceListener : TraceListener
    {
        public List<string> Messages { get; } = [];

        public override void Write(string? message)
        {
            if (message is not null)
            {
                Messages.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                Messages.Add(message);
            }
        }
    }
}
