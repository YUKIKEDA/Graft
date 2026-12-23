using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for <see cref="WpfAppDiagnostics"/> ring-buffer retention, lifecycle, and data-binding trace capture.
/// </summary>
public sealed class WpfAppDiagnosticsTests
{
    /// <summary>
    /// Ring buffer retains the most recent entries in FIFO order and clears cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfAppDiagnostics configured with capacity 3
    ///
    /// Steps:
    /// - Record four diagnostic entries
    /// - Read GetDiagnostics, call ClearDiagnostics, and read GetDiagnostics again
    ///
    /// Expected:
    /// - First read returns entries 2, 3, and 4 in order
    /// - After ClearDiagnostics, entries list is empty
    /// </remarks>
    [Fact]
    public void RingBuffer_EvictsOldest_AndClears()
    {
        using var diagnostics = new WpfAppDiagnostics(capacity: 3);

        diagnostics.Record(AppDiagnosticCategories.Binding, "e1");
        diagnostics.Record(AppDiagnosticCategories.Binding, "e2");
        diagnostics.Record(AppDiagnosticCategories.DispatcherException, "e3", "App");
        diagnostics.Record(AppDiagnosticCategories.UnhandledException, "e4");

        var entries = diagnostics.GetDiagnostics().Entries;
        Assert.Equal(["e2", "e3", "e4"], entries.Select(e => e.Message).ToArray());
        Assert.Equal("App", entries[1].Source);

        diagnostics.ClearDiagnostics();
        Assert.Empty(diagnostics.GetDiagnostics().Entries);
    }

    /// <summary>
    /// Attach captures Error events on PresentationTraceSources.DataBindingSource and detaches on Dispose.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh WpfAppDiagnostics instance
    ///
    /// Steps:
    /// - Call Attach and emit an Error and a Warning event on PresentationTraceSources.DataBindingSource
    /// - Call Dispose and emit another Error event
    ///
    /// Expected:
    /// - Only the Error event emitted while attached is recorded under category "binding"
    /// </remarks>
    [Fact]
    public void Attach_CapturesBindingErrorsOnlyWhileAttached()
    {
        var diagnostics = new WpfAppDiagnostics();
        var uniqueError = "graft-binding-error-" + Guid.NewGuid().ToString("N");
        var uniqueWarn = "graft-binding-warn-" + Guid.NewGuid().ToString("N");
        var afterDispose = "graft-binding-after-" + Guid.NewGuid().ToString("N");

        diagnostics.Attach();
        try
        {
            PresentationTraceSources.DataBindingSource.TraceEvent(TraceEventType.Warning, 1, uniqueWarn);
            PresentationTraceSources.DataBindingSource.TraceEvent(TraceEventType.Error, 2, uniqueError);

            var entries = diagnostics.GetDiagnostics().Entries;
            Assert.Contains(entries, e => e.Category == AppDiagnosticCategories.Binding && e.Message.Contains(uniqueError, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Message.Contains(uniqueWarn, StringComparison.Ordinal));
        }
        finally
        {
            diagnostics.Dispose();
        }

        PresentationTraceSources.DataBindingSource.TraceEvent(TraceEventType.Error, 3, afterDispose);
        Assert.DoesNotContain(diagnostics.GetDiagnostics().Entries, e => e.Message.Contains(afterDispose, StringComparison.Ordinal));
    }

    /// <summary>
    /// TraceData overrides filter strictly for Error/Critical even when Switch.Level is All, and raw Write/WriteLine output is ignored.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - PresentationTraceSources.DataBindingSource.Switch.Level set to SourceLevels.All before Attach
    /// - Fresh WpfAppDiagnostics instance attached
    ///
    /// Steps:
    /// - Emit Warning, Information, Error, and Critical via both TraceData overloads
    /// - Emit raw strings through Write and WriteLine on the attached listener
    /// - Emit a single-object TraceData Error whose ToString throws
    ///
    /// Expected:
    /// - Only Error and Critical TraceData payloads are recorded
    /// - Warning, Information, and raw Write/WriteLine messages are ignored
    /// - Throwing TraceData payload falls back to its type name without throwing
    /// </remarks>
    [Fact]
    public void TraceData_FiltersBySeverity_AndIgnoresRawWrite()
    {
        var source = PresentationTraceSources.DataBindingSource;
        var originalLevel = source.Switch.Level;
        source.Switch.Level = SourceLevels.All;
        using var diagnostics = new WpfAppDiagnostics();
        var id = Guid.NewGuid().ToString("N");
        try
        {
            diagnostics.Attach();

            source.TraceData(TraceEventType.Warning, 1, $"warn-single-{id}");
            source.TraceData(TraceEventType.Information, 2, $"info-multi-{id}", "extra");
            source.TraceData(TraceEventType.Error, 3, $"err-single-{id}");
            source.TraceData(TraceEventType.Critical, 4, $"crit-multi-a-{id}", $"crit-multi-b-{id}");

            // Invoke only our listener for the throwing payload so the default TraceListener does not abort the call first.
            var ownListener = source.Listeners.Cast<TraceListener>().Last();
            ownListener.TraceData(new TraceEventCache(), source.Name, TraceEventType.Error, 5, new ThrowingToStringObject());

            foreach (TraceListener listener in source.Listeners)
            {
                listener.Write($"raw-write-{id}");
                listener.WriteLine($"raw-writeline-{id}");
            }

            var entries = diagnostics.GetDiagnostics().Entries;
            Assert.Contains(entries, e => e.Message == $"err-single-{id}");
            Assert.Contains(entries, e => e.Message == $"crit-multi-a-{id}, crit-multi-b-{id}");
            Assert.Contains(entries, e => e.Message == typeof(ThrowingToStringObject).FullName);
            Assert.DoesNotContain(entries, e => e.Message.Contains($"warn-single-{id}", StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Message.Contains($"info-multi-{id}", StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Message.Contains($"raw-write-{id}", StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Message.Contains($"raw-writeline-{id}", StringComparison.Ordinal));
        }
        finally
        {
            diagnostics.Detach();
            source.Switch.Level = originalLevel;
        }
    }

    /// <summary>
    /// Concurrent TraceEvent and TraceData calls record intact messages without interleaving across threads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfAppDiagnostics attached with capacity 512
    ///
    /// Steps:
    /// - Spawn 8 parallel tasks each emitting 25 Error TraceEvent messages and 25 Error TraceData messages alongside raw Write/WriteLine noise
    ///
    /// Expected:
    /// - Every emitted structured Error message appears intact as its own entry without interleaved text
    /// - No raw Write/WriteLine noise is recorded
    /// </remarks>
    [Fact]
    public async Task TraceListener_ConcurrentWrites_DoNotInterleave()
    {
        const int threadCount = 8;
        const int perThread = 25;
        using var diagnostics = new WpfAppDiagnostics(capacity: threadCount * perThread * 2);
        var source = PresentationTraceSources.DataBindingSource;
        diagnostics.Attach();
        try
        {
            var expected = new List<string>(threadCount * perThread * 2);
            var tasks = Enumerable
                .Range(0, threadCount)
                .Select(t =>
                {
                    var items = Enumerable.Range(0, perThread).Select(i => ($"ev-t{t}-i{i}", $"td-t{t}-i{i}")).ToArray();
                    lock (expected)
                    {
                        foreach (var (ev, td) in items)
                        {
                            expected.Add(ev);
                            expected.Add(td);
                        }
                    }

                    return Task.Run(() =>
                    {
                        foreach (var (ev, td) in items)
                        {
                            source.TraceEvent(TraceEventType.Error, 10, ev);
                            source.TraceData(TraceEventType.Error, 11, td);
                            foreach (TraceListener listener in source.Listeners)
                            {
                                listener.Write($"noise-{t}-");
                                listener.WriteLine($"{ev}");
                            }
                        }
                    });
                })
                .ToArray();

            await Task.WhenAll(tasks);

            var messages = diagnostics.GetDiagnostics().Entries.Select(e => e.Message).ToHashSet(StringComparer.Ordinal);
            foreach (var item in expected)
            {
                Assert.Contains(item, messages);
            }

            Assert.DoesNotContain(messages, m => m.StartsWith("noise-", StringComparison.Ordinal));
        }
        finally
        {
            diagnostics.Detach();
        }
    }

    /// <summary>
    /// OnDomainUnhandledException falls back to the type name when Message, Source, or ToString throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh WpfAppDiagnostics instance
    ///
    /// Steps:
    /// - Pass an Exception whose Message and Source throw to OnDomainUnhandledException
    /// - Pass an Exception whose Source throws (while Message succeeds) to OnDomainUnhandledException
    /// - Pass a non-Exception object whose ToString throws to OnDomainUnhandledException
    /// - Pass null as ExceptionObject to OnDomainUnhandledException
    ///
    /// Expected:
    /// - No secondary exception escapes the observer
    /// - Throwing Message falls back to the exception type name; working Message is preserved even when Source throws
    /// - Throwing non-Exception object falls back to its type name; null records "Unknown unhandled exception."
    /// </remarks>
    [Fact]
    public void OnDomainUnhandledException_FormattingThrows_FallsBackToTypeName()
    {
        using var diagnostics = new WpfAppDiagnostics();

        diagnostics.OnDomainUnhandledException(this, new UnhandledExceptionEventArgs(new ThrowingMessageAndSourceException(), isTerminating: false));
        diagnostics.OnDomainUnhandledException(
            this,
            new UnhandledExceptionEventArgs(new ThrowingSourceOnlyException("kept-msg"), isTerminating: false)
        );
        diagnostics.OnDomainUnhandledException(this, new UnhandledExceptionEventArgs(new ThrowingToStringObject(), isTerminating: false));
        diagnostics.OnDomainUnhandledException(this, new UnhandledExceptionEventArgs(null!, isTerminating: false));

        var entries = diagnostics.GetDiagnostics().Entries;
        Assert.Equal(4, entries.Count);
        Assert.Equal(typeof(ThrowingMessageAndSourceException).FullName, entries[0].Message);
        Assert.Null(entries[0].Source);
        Assert.Equal($"{typeof(ThrowingSourceOnlyException).FullName}: kept-msg", entries[1].Message);
        Assert.Null(entries[1].Source);
        Assert.Equal(typeof(ThrowingToStringObject).FullName, entries[2].Message);
        Assert.Equal("Unknown unhandled exception.", entries[3].Message);
    }

    /// <summary>
    /// Constructor rejects non-positive ring-buffer capacities.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Capacity values 0 and -1
    ///
    /// Steps:
    /// - Instantiate WpfAppDiagnostics with each invalid capacity
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_NonPositiveCapacity_ThrowsArgumentOutOfRange(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WpfAppDiagnostics(capacity));
    }

    /// <summary>
    /// Exercises real WPF data-binding capture (without a debugger), Agent Start/Stop/Start lifecycle,
    /// off-thread Attach/Dispose of DispatcherUnhandledException, and throwing Dispatcher exception formatting.
    /// </summary>
    /// <param name="window">Shown main window sharing the test AppDomain's single Application instance.</param>
    internal static void Exercise(Window window)
    {
        Assert.False(Debugger.IsAttached, "Real WPF binding error verification must run with Debugger.IsAttached == false.");
        var app = Application.Current ?? throw new InvalidOperationException("Application.Current is required.");
        var panel = (StackPanel)window.Content;
        var origEnable = Environment.GetEnvironmentVariable(GraftEnvironment.Enable);
        var origPipe = Environment.GetEnvironmentVariable(GraftEnvironment.PipeName);
        var origToken = Environment.GetEnvironmentVariable(GraftEnvironment.ConnectToken);
        var origLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
        var added = new List<UIElement>();
        DispatcherUnhandledExceptionEventHandler suppress = (_, e) => e.Handled = true;

        void TriggerBrokenBinding(string missingProperty)
        {
            var textBlock = new TextBlock { DataContext = new object() };
            textBlock.SetBinding(TextBlock.TextProperty, new Binding(missingProperty));
            panel.Children.Add(textBlock);
            added.Add(textBlock);
            window.UpdateLayout();
        }

        try
        {
            // 1. WpfGraft.Use() alone (and Agent.Start() with GRAFT_ENABLE unset) must not attach diagnostics.
            Agent.Stop();
            WpfGraft.ResetForTests();
            Environment.SetEnvironmentVariable(GraftEnvironment.Enable, null);
            Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, null);
            Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, null);
            WpfGraft.Use();
            Agent.Start();
            Assert.False(Agent.IsRunning);
            Assert.Equal(origLevel, PresentationTraceSources.DataBindingSource.Switch.Level);

            var appDiag = Agent.Backend?.AppDiagnostics ?? throw new InvalidOperationException("AppDiagnostics was not registered.");
            TriggerBrokenBinding("MissingWhenDisabled_" + Guid.NewGuid().ToString("N"));
            Assert.Empty(appDiag.GetDiagnostics().Entries);

            // 2. Agent.Start() attaches real WPF binding capture even with Debugger.IsAttached == false.
            Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
            Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, "graft-wpf-diag-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, "secret");

            Agent.Start();
            var prop1 = "MissingStart1_" + Guid.NewGuid().ToString("N");
            TriggerBrokenBinding(prop1);
            Assert.Contains(
                appDiag.GetDiagnostics().Entries,
                e => e.Category == AppDiagnosticCategories.Binding && e.Message.Contains(prop1, StringComparison.Ordinal)
            );

            // 3. Agent.Stop() detaches and restores Switch.Level without permanently disposing the collector.
            Agent.Stop();
            Assert.Equal(origLevel, PresentationTraceSources.DataBindingSource.Switch.Level);
            appDiag.ClearDiagnostics();
            var propStopped = "MissingAfterStop_" + Guid.NewGuid().ToString("N");
            TriggerBrokenBinding(propStopped);
            Assert.DoesNotContain(appDiag.GetDiagnostics().Entries, e => e.Message.Contains(propStopped, StringComparison.Ordinal));

            // 4. Restarting via Agent.Start() re-attaches and captures real binding errors again.
            Agent.Start();
            var prop2 = "MissingStart2_" + Guid.NewGuid().ToString("N");
            TriggerBrokenBinding(prop2);
            Assert.Contains(
                appDiag.GetDiagnostics().Entries,
                e => e.Category == AppDiagnosticCategories.Binding && e.Message.Contains(prop2, StringComparison.Ordinal)
            );
            Agent.Stop();
            Assert.Equal(origLevel, PresentationTraceSources.DataBindingSource.Switch.Level);

            // 5. Off-thread Attach() subscribes DispatcherUnhandledException, formats throwing exceptions safely,
            //    and off-thread Dispose() unsubscribes without leaking.
            var diagnostics = new WpfAppDiagnostics();
            Task.Run(diagnostics.Attach).GetAwaiter().GetResult();
            app.DispatcherUnhandledException += suppress;
            try
            {
                var marker1 = "offthread-attach-" + Guid.NewGuid().ToString("N");
                RaiseOnDispatcher(window.Dispatcher, () => throw new InvalidOperationException(marker1));
                RaiseOnDispatcher(window.Dispatcher, () => throw new ThrowingMessageAndSourceException());
                var attachedEntries = diagnostics.GetDiagnostics().Entries;
                Assert.Contains(
                    attachedEntries,
                    e => e.Category == AppDiagnosticCategories.DispatcherException && e.Message.Contains(marker1, StringComparison.Ordinal)
                );
                Assert.Contains(
                    attachedEntries,
                    e => e.Category == AppDiagnosticCategories.DispatcherException && e.Message == typeof(ThrowingMessageAndSourceException).FullName
                );

                Task.Run(diagnostics.Dispose).GetAwaiter().GetResult();
                diagnostics.ClearDiagnostics();

                var marker2 = "after-offthread-dispose-" + Guid.NewGuid().ToString("N");
                RaiseOnDispatcher(window.Dispatcher, () => throw new InvalidOperationException(marker2));
                Assert.DoesNotContain(diagnostics.GetDiagnostics().Entries, e => e.Message.Contains(marker2, StringComparison.Ordinal));
            }
            finally
            {
                app.DispatcherUnhandledException -= suppress;
                diagnostics.Dispose();
            }
        }
        finally
        {
            foreach (var element in added)
            {
                panel.Children.Remove(element);
            }

            Environment.SetEnvironmentVariable(GraftEnvironment.Enable, origEnable);
            Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, origPipe);
            Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, origToken);
            Agent.Stop();
            WpfGraft.ResetForTests();
            PresentationTraceSources.DataBindingSource.Switch.Level = origLevel;
        }
    }

    private static void RaiseOnDispatcher(Dispatcher dispatcher, Action action)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class ThrowingToStringObject
    {
        public override string ToString() => throw new InvalidOperationException("ToString failed");
    }

    private sealed class ThrowingMessageAndSourceException : Exception
    {
        public override string Message => throw new InvalidOperationException("Message failed");

        public override string? Source
        {
            get => throw new InvalidOperationException("Source failed");
            set => base.Source = value;
        }
    }

    private sealed class ThrowingSourceOnlyException(string message) : Exception(message)
    {
        public override string? Source
        {
            get => throw new InvalidOperationException("Source failed");
            set => base.Source = value;
        }
    }
}
