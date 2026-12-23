using System.Diagnostics;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit tests for <see cref="WpfAppDiagnostics"/> ring-buffer retention and data-binding trace capture.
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
}
