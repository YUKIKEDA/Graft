using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Marshals agent work from the pipe I/O thread to the WPF UI thread with a bounded wait.
/// </summary>
/// <remarks>
/// A plain <see cref="Dispatcher.Invoke(Action, DispatcherPriority)"/> blocks forever when the UI
/// thread is stuck (an unpatched modal dialog, an app deadlock), which also pins the pipe thread so
/// the agent can never recover. These helpers wait at most <see cref="Timeout"/> and then fail with
/// <c>action.timeout</c>, freeing the pipe thread to report the hang. Aborted operations and agent
/// shutdown cancellation fail with <c>action.failed</c>.
/// </remarks>
internal static class WpfDispatch
{
    /// <summary>
    /// Maximum time the pipe thread waits for the UI thread to run one operation.
    /// </summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Maximum time <see cref="Idle(DispatcherObject, TimeSpan?)"/> waits for the dispatcher to reach <see cref="DispatcherPriority.ContextIdle"/>.
    /// </summary>
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread and waits at most <see cref="Timeout"/>.
    /// </summary>
    /// <param name="dispatcher">UI dispatcher.</param>
    /// <param name="action">Work to run.</param>
    /// <param name="cancellationToken">Optional cancellation token; defaults to <see cref="Agent.ShutdownToken"/> when not cancelable.</param>
    /// <exception cref="ElementActionException">The UI thread did not complete in time (<c>action.timeout</c>), or was aborted/canceled (<c>action.failed</c>).</exception>
    public static void InvokeWithTimeout(this Dispatcher dispatcher, Action action, CancellationToken cancellationToken = default) =>
        _ = dispatcher.InvokeWithTimeout(
            () =>
            {
                action();
                return true;
            },
            cancellationToken
        );

    /// <summary>
    /// Runs <paramref name="func"/> on the UI thread, waits at most <see cref="Timeout"/>, and returns its result.
    /// </summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="dispatcher">UI dispatcher.</param>
    /// <param name="func">Work to run.</param>
    /// <param name="cancellationToken">Optional cancellation token; defaults to <see cref="Agent.ShutdownToken"/> when not cancelable.</param>
    /// <returns>The value returned by <paramref name="func"/>.</returns>
    /// <exception cref="ElementActionException">The UI thread did not complete in time (<c>action.timeout</c>), or was aborted/canceled (<c>action.failed</c>).</exception>
    public static T InvokeWithTimeout<T>(this Dispatcher dispatcher, Func<T> func, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(func);

        var effectiveToken = cancellationToken.CanBeCanceled ? cancellationToken : Agent.ShutdownToken;
        if (effectiveToken.IsCancellationRequested)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "The WPF UI operation was canceled because the agent is shutting down.");
        }

        if (dispatcher.CheckAccess())
        {
            return func();
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "The WPF dispatcher is shutting down; cannot invoke operation.");
        }

        var operation = dispatcher.InvokeAsync(func, DispatcherPriority.Normal);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed += (_, _) => done.TrySetResult(true);
        operation.Aborted += (_, _) => done.TrySetResult(true);
        if (operation.Status is DispatcherOperationStatus.Completed or DispatcherOperationStatus.Aborted)
        {
            done.TrySetResult(true);
        }

        bool signaled;
        try
        {
            signaled = done.Task.Wait(Timeout, effectiveToken);
        }
        catch (OperationCanceledException)
        {
            _ = operation.Abort();
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "The WPF UI operation was canceled because the agent is shutting down.");
        }

        if (!signaled)
        {
            // Abort only succeeds while still queued; a running callback keeps going, but the pipe thread is released.
            _ = operation.Abort();
            throw new ElementActionException(
                GraftErrorCodes.ActionTimeout,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The WPF UI thread did not respond within {Timeout.TotalSeconds:0}s (blocked by a modal dialog or a deadlock?)."
                )
            );
        }

        if (operation.Status == DispatcherOperationStatus.Aborted)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                "The WPF UI operation was aborted before it completed (dispatcher shutting down or operation canceled)."
            );
        }

        // Rethrows the callback's exception unwrapped, like a synchronous Dispatcher.Invoke.
        return operation.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Pumps the dispatcher toward <see cref="DispatcherPriority.ContextIdle"/> with a bounded wait so continuous animations cannot hang forever.
    /// </summary>
    /// <param name="element">Element whose dispatcher is pumped.</param>
    /// <param name="timeout">Maximum time to wait; defaults to <see cref="IdleTimeout"/>.</param>
    internal static void Idle(DispatcherObject element, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        Idle(element.Dispatcher, timeout);
    }

    /// <summary>
    /// Pumps <paramref name="dispatcher"/> toward <see cref="DispatcherPriority.ContextIdle"/> with a bounded wait so continuous animations cannot hang forever.
    /// </summary>
    /// <param name="dispatcher">Dispatcher to pump.</param>
    /// <param name="timeout">Maximum time to wait; defaults to <see cref="IdleTimeout"/>.</param>
    internal static void Idle(Dispatcher dispatcher, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        var wait = timeout ?? IdleTimeout;
        if (!dispatcher.CheckAccess())
        {
            _ = dispatcher.InvokeWithTimeout(() =>
            {
                Idle(dispatcher, wait);
                return true;
            });
            return;
        }

        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = wait };
        DispatcherOperation? idleOp = null;

        void Stop()
        {
            timer.Stop();
            frame.Continue = false;
        }

        timer.Tick += (_, _) => Stop();
        idleOp = dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(Stop));
        timer.Start();
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
            if (idleOp is { Status: DispatcherOperationStatus.Pending })
            {
                _ = idleOp.Abort();
            }
        }
    }

    /// <summary>
    /// Waits for <paramref name="duration"/> without stalling the WPF UI thread message pump.
    /// </summary>
    /// <param name="dispatcher">UI dispatcher.</param>
    /// <param name="duration">Wait duration.</param>
    /// <param name="cancellationToken">Optional cancellation token; defaults to <see cref="Agent.ShutdownToken"/> when not cancelable.</param>
    internal static void Delay(Dispatcher dispatcher, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (duration <= TimeSpan.Zero || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        var effectiveToken = cancellationToken.CanBeCanceled ? cancellationToken : Agent.ShutdownToken;
        if (effectiveToken.IsCancellationRequested)
        {
            return;
        }

        if (!dispatcher.CheckAccess())
        {
            if (effectiveToken.CanBeCanceled)
            {
                _ = effectiveToken.WaitHandle.WaitOne(duration);
            }
            else
            {
                Thread.Sleep(duration);
            }

            return;
        }

        var frame = new DispatcherFrame();

        // Use Send so continuous Render/Normal animation work cannot starve the delay/timeout deadline.
        var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = duration };

        void Stop()
        {
            timer.Stop();
            frame.Continue = false;
        }

        timer.Tick += (_, _) => Stop();
        using var registration = effectiveToken.CanBeCanceled
            ? effectiveToken.Register(
                static state =>
                {
                    var (targetDispatcher, stop) = ((Dispatcher, Action))state!;
                    if (!targetDispatcher.HasShutdownStarted && !targetDispatcher.HasShutdownFinished)
                    {
                        _ = targetDispatcher.BeginInvoke(DispatcherPriority.Send, stop);
                    }
                },
                (dispatcher, (Action)Stop)
            )
            : default;

        timer.Start();
        try
        {
            if (!effectiveToken.IsCancellationRequested)
            {
                Dispatcher.PushFrame(frame);
            }
        }
        finally
        {
            timer.Stop();
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> off the UI thread while keeping the dispatcher responsive if called from the UI thread.
    /// </summary>
    /// <param name="dispatcher">UI dispatcher.</param>
    /// <param name="action">Blocking or delayed work (for example Win32 input injection).</param>
    internal static void RunOffUiThread(Dispatcher dispatcher, Action action)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(action);

        if (!dispatcher.CheckAccess())
        {
            action();
            return;
        }

        var task = Task.Run(action);
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(
            _ => dispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.Send),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        if (!task.IsCompleted)
        {
            Dispatcher.PushFrame(frame);
        }

        task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the WPF application dispatcher.
    /// </summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="action">Work to run.</param>
    /// <param name="unavailableMessage">Message when <c>Application.Current</c> has no dispatcher.</param>
    /// <returns>The value returned by <paramref name="action"/>.</returns>
    /// <exception cref="ElementActionException">No dispatcher is available, or the UI thread did not finish in time.</exception>
    internal static T InvokeOnUi<T>(Func<T> action, string unavailableMessage)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, unavailableMessage);
        }

        if (dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.InvokeWithTimeout(action);
    }
}
