using System.Windows.Threading;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Drains and shuts down WPF <see cref="Dispatcher"/> instances created on test threads.
/// </summary>
internal static class WpfTestDispatcher
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Flushes pending dispatcher work up to <see cref="DispatcherPriority.ContextIdle"/> (bounded),
    /// runs an optional shutdown callback, and shuts down the current thread's dispatcher if one exists.
    /// </summary>
    /// <param name="beforeShutdown">Optional callback run after draining pending overlay and window close work (for example <c>app.Shutdown</c>).</param>
    public static void ShutdownCurrent(Action? beforeShutdown = null)
    {
        var dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
        if (dispatcher is null || dispatcher.HasShutdownFinished)
        {
            beforeShutdown?.Invoke();
            return;
        }

        if (!dispatcher.HasShutdownStarted)
        {
            DrainIdle(dispatcher);
        }

        if (beforeShutdown is not null)
        {
            beforeShutdown();
            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                // Run queued Application.Shutdown() callbacks (Normal priority) before forcing shutdown.
                DrainIdle(dispatcher);
            }
        }

        if (!dispatcher.HasShutdownFinished)
        {
            dispatcher.InvokeShutdown();
        }
    }

    private static void DrainIdle(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = DrainTimeout };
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
}
