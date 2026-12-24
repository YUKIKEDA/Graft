using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for <see cref="WpfWindowHost"/> graceful shutdown queueing and window closing.
/// </summary>
public sealed class WpfWindowShutdownTests
{
    /// <summary>
    /// RequestShutdown returns without throwing when Application.Current is not initialized.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Non-UI test process with Application.Current == null
    ///
    /// Steps:
    /// - Instantiate WpfWindowHost and call RequestShutdown
    ///
    /// Expected:
    /// - Call returns cleanly without throwing
    /// </remarks>
    [Fact]
    public void RequestShutdown_WithoutApplicationCurrent_ReturnsWithoutThrowing()
    {
        Assert.Null(Application.Current);
        var host = new WpfWindowHost();

        host.RequestShutdown();
    }

    /// <summary>
    /// ScheduleShutdown queues work via BeginInvoke without blocking on a slow closing handler.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Dedicated STA thread running a WPF Dispatcher
    /// - Callback that blocks on a ManualResetEventSlim to simulate a modal confirmation dialog in Window.Closing
    ///
    /// Steps:
    /// - Call WpfWindowHost.ScheduleShutdown from a background thread
    /// - Verify ScheduleShutdown returns promptly while the callback is still blocked
    /// - Release the gate and await callback completion
    ///
    /// Expected:
    /// - ScheduleShutdown returns immediately without blocking
    /// - Callback executes on the STA dispatcher thread
    /// </remarks>
    [Fact]
    public void ScheduleShutdown_ActiveDispatcher_IsNonBlockingAndRunsOnDispatcher()
    {
        var dispatcher = StartDispatcherThread(out var thread, out var staThreadId);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        using var finished = new ManualResetEventSlim(false);
        var callbackThreadId = -1;

        try
        {
            var sw = Stopwatch.StartNew();
            WpfWindowHost.ScheduleShutdown(
                dispatcher,
                () =>
                {
                    callbackThreadId = Environment.CurrentManagedThreadId;
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(5));
                    finished.Set();
                }
            );
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"ScheduleShutdown blocked for {sw.Elapsed}.");
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "Shutdown callback was not invoked on the dispatcher.");
            Assert.Equal(staThreadId, callbackThreadId);
            Assert.False(finished.IsSet);

            release.Set();
            Assert.True(finished.Wait(TimeSpan.FromSeconds(5)), "Shutdown callback did not finish after gate release.");
        }
        finally
        {
            release.Set();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA dispatcher thread did not shut down in time.");
        }
    }

    /// <summary>
    /// ScheduleShutdown returns immediately without running the callback when the dispatcher is null or already shut down.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null dispatcher and an STA dispatcher after InvokeShutdown
    ///
    /// Steps:
    /// - Call WpfWindowHost.ScheduleShutdown for both null and shut-down dispatchers
    ///
    /// Expected:
    /// - Neither call throws and the callback count remains 0
    /// </remarks>
    [Fact]
    public void ScheduleShutdown_NullOrShutDownDispatcher_SkipsCallback()
    {
        var calls = 0;
        WpfWindowHost.ScheduleShutdown(null, () => Interlocked.Increment(ref calls));
        Assert.Equal(0, calls);

        RunOnSta(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeShutdown();

            WpfWindowHost.ScheduleShutdown(dispatcher, () => Interlocked.Increment(ref calls));
        });

        Assert.Equal(0, calls);
    }

    /// <summary>
    /// CloseWindows closes every open window and continues past InvalidOperationException when a window closes mid-iteration.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting three WPF Window instances where the second window throws InvalidOperationException from Closing
    ///
    /// Steps:
    /// - Call WpfWindowHost.CloseWindows with a snapshot of all three windows
    ///
    /// Expected:
    /// - First and third windows receive Closing and Closed events
    /// - InvalidOperationException from the second window is ignored without aborting the loop
    /// </remarks>
    [Fact]
    public void CloseWindows_MultipleWindows_ClosesAllAndIgnoresInvalidOperationException()
    {
        RunOnSta(() =>
        {
            var closedTitles = new List<string>();
            var first = new Window { Title = "First" };
            var throwing = new Window { Title = "Throwing" };
            var third = new Window { Title = "Third" };

            first.Closing += (_, _) => closedTitles.Add("First:Closing");
            first.Closed += (_, _) => closedTitles.Add("First:Closed");
            throwing.Closing += (_, _) => throw new InvalidOperationException("Simulated mid-iteration close.");
            third.Closing += (_, _) => closedTitles.Add("Third:Closing");
            third.Closed += (_, _) => closedTitles.Add("Third:Closed");

            WpfWindowHost.CloseWindows([first, throwing, third]);

            Assert.Equal(["First:Closing", "First:Closed", "Third:Closing", "Third:Closed"], closedTitles);
        });
    }

    /// <summary>
    /// WpfElementHighlighter.ClearHighlight returns immediately when no highlights are active without marshaling to a dispatcher.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh WpfElementHighlighter with ActiveCount == 0
    ///
    /// Steps:
    /// - Call ClearHighlight on a background thread
    ///
    /// Expected:
    /// - Returns cleanly with ActiveCount == 0
    /// </remarks>
    [Fact]
    public void ClearHighlight_WhenNoActiveHighlights_ReturnsImmediately()
    {
        var highlighter = new WpfElementHighlighter(new WpfElementResolver(new WpfWindowHost()));

        Assert.Equal(0, highlighter.ActiveCount);
        highlighter.ClearHighlight();
        Assert.Equal(0, highlighter.ActiveCount);
    }

    private static Dispatcher StartDispatcherThread(out Thread thread, out int threadId)
    {
        Dispatcher? created = null;
        var id = -1;
        using var ready = new ManualResetEventSlim(false);
        thread = new Thread(() =>
        {
            id = Environment.CurrentManagedThreadId;
            created = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
        threadId = id;
        return created!;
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
