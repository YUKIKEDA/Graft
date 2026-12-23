using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for <see cref="WpfDispatch"/> abort, cancellation, and bounded idle behavior.
/// </summary>
public sealed class WpfDispatchTests
{
    /// <summary>
    /// InvokeWithTimeout reports action.failed rather than action.timeout when the dispatcher is shutting down or aborts the operation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A dedicated STA thread running a WPF Dispatcher
    ///
    /// Steps:
    /// - Queue a blocking gate on the STA dispatcher, enqueue InvokeWithTimeout, then invoke BeginInvokeShutdown on the dispatcher
    /// - Release the blocking gate so the queued InvokeWithTimeout operation is aborted
    ///
    /// Expected:
    /// - InvokeWithTimeout throws ElementActionException with code action.failed
    /// </remarks>
    [Fact]
    public void InvokeWithTimeout_AbortedOperation_ThrowsActionFailed()
    {
        var dispatcher = StartDispatcherThread(out var thread);
        using var gate = new ManualResetEventSlim(false);
        using var entered = new ManualResetEventSlim(false);

        try
        {
            _ = dispatcher.BeginInvoke(() =>
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            });

            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));

            var invokeTask = Task.Run(() => dispatcher.InvokeWithTimeout(() => 42));
            Thread.Sleep(50);
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            gate.Set();

            var ex = Assert.Throws<ElementActionException>(() => invokeTask.GetAwaiter().GetResult());
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
        finally
        {
            gate.Set();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA dispatcher thread did not shut down in time.");
        }
    }

    /// <summary>
    /// InvokeWithTimeout aborts promptly with action.failed when the cancellation token is signaled while queued.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A dedicated STA thread whose dispatcher is blocked on a ManualResetEventSlim
    ///
    /// Steps:
    /// - Cancel a CancellationTokenSource after 50ms while InvokeWithTimeout waits on the blocked dispatcher
    ///
    /// Expected:
    /// - InvokeWithTimeout throws ElementActionException with code action.failed well before the 30s timeout
    /// </remarks>
    [Fact]
    public void InvokeWithTimeout_CanceledToken_ThrowsActionFailedPromptly()
    {
        var dispatcher = StartDispatcherThread(out var thread);
        using var gate = new ManualResetEventSlim(false);
        using var entered = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        try
        {
            _ = dispatcher.BeginInvoke(() =>
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            });

            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            cts.CancelAfter(50);

            var sw = Stopwatch.StartNew();
            var ex = Assert.Throws<ElementActionException>(() => dispatcher.InvokeWithTimeout(() => 42, cts.Token));
            sw.Stop();

            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected prompt cancellation, took {sw.Elapsed}.");
        }
        finally
        {
            gate.Set();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA dispatcher thread did not shut down in time.");
        }
    }

    /// <summary>
    /// Idle returns within its bounded timeout even when continuous Normal-priority work starves ContextIdle.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A dedicated STA thread with a DependencyObject bound to its dispatcher
    /// - A Normal-priority callback that continuously re-posts itself to starve ContextIdle
    ///
    /// Steps:
    /// - Call WpfDispatch.Idle with a 150ms timeout on the STA thread
    ///
    /// Expected:
    /// - Idle returns within 2 seconds instead of hanging indefinitely
    /// </remarks>
    [Fact]
    public void Idle_ContinuousHigherPriorityWork_ReturnsWithinTimeout()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var stop = false;
            try
            {
                var target = new DependencyObject();
                var dispatcher = target.Dispatcher;
                void Flood()
                {
                    if (!stop)
                    {
                        _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Flood));
                    }
                }

                _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Flood));

                var sw = Stopwatch.StartNew();
                WpfDispatch.Idle(target, TimeSpan.FromMilliseconds(150));
                sw.Stop();
                stop = true;

                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Expected bounded idle wait, took {sw.Elapsed}.");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                stop = true;
                WpfTestDispatcher.ShutdownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA thread did not complete in time.");
        if (failure is not null)
        {
            throw failure;
        }
    }

    /// <summary>
    /// Delay completes promptly on the UI thread even when continuous Normal-priority work reposts itself.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Dedicated STA thread with a Normal-priority callback continuously reposting itself.
    ///
    /// Steps:
    /// - Call WpfDispatch.Delay with a 50ms duration while the Normal-priority flood runs.
    ///
    /// Expected:
    /// - Delay returns within 1 second instead of starving behind Normal-priority work.
    /// </remarks>
    [Fact]
    public void Delay_ContinuousNormalPriorityWork_ReturnsPromptly()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var stop = false;
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                void Flood()
                {
                    if (!stop)
                    {
                        _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Flood));
                    }
                }

                _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Flood));

                var sw = Stopwatch.StartNew();
                WpfDispatch.Delay(dispatcher, TimeSpan.FromMilliseconds(50));
                sw.Stop();
                stop = true;

                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"Expected Delay not to starve, took {sw.Elapsed}.");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                stop = true;
                WpfTestDispatcher.ShutdownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA thread did not complete in time.");
        if (failure is not null)
        {
            throw failure;
        }
    }

    /// <summary>
    /// Delay exits promptly when the cancellation token fires or when the dispatcher is shutting down.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Dedicated STA thread running a WPF Dispatcher.
    ///
    /// Steps:
    /// - Call WpfDispatch.Delay for 10s with a CancellationTokenSource canceled after 50ms.
    /// - Initiate dispatcher shutdown and call WpfDispatch.Delay for 10s.
    ///
    /// Expected:
    /// - Both calls return well under 2 seconds without throwing.
    /// </remarks>
    [Fact]
    public void Delay_CanceledOrShuttingDown_ReturnsPromptly()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                using var cts = new CancellationTokenSource();
                cts.CancelAfter(50);

                var sw = Stopwatch.StartNew();
                WpfDispatch.Delay(dispatcher, TimeSpan.FromSeconds(10), cts.Token);
                sw.Stop();
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Expected canceled Delay to exit promptly, took {sw.Elapsed}.");

                dispatcher.InvokeShutdown();
                var shutdownSw = Stopwatch.StartNew();
                WpfDispatch.Delay(dispatcher, TimeSpan.FromSeconds(10));
                shutdownSw.Stop();
                Assert.True(
                    shutdownSw.Elapsed < TimeSpan.FromSeconds(1),
                    $"Expected shutdown Delay to return immediately, took {shutdownSw.Elapsed}."
                );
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
            throw failure;
        }
    }

    private static Dispatcher StartDispatcherThread(out Thread thread)
    {
        Dispatcher? created = null;
        using var ready = new ManualResetEventSlim(false);
        thread = new Thread(() =>
        {
            created = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
        return created!;
    }
}
