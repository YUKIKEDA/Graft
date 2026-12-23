using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Graft.Instrumentation.Diagnostics;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf;

#if GRAFT_TEST

/// <summary>
/// Captures WPF data-binding trace errors and unhandled exceptions into a bounded ring buffer.
/// </summary>
/// <remarks>
/// Observation is strictly passive: application exceptions are never swallowed or marked handled.
/// </remarks>
internal sealed class WpfAppDiagnostics : IAppDiagnostics, IAppDiagnosticsLifecycle, IDisposable
{
    /// <summary>
    /// Default maximum number of buffered diagnostic entries.
    /// </summary>
    internal const int DefaultCapacity = 256;

    // _bufferGate is a leaf lock protecting only the ring buffer; callbacks never take _lifecycleGate.
    private readonly object _bufferGate = new();
    private readonly object _lifecycleGate = new();
    private readonly AppDiagnosticEntry[] _buffer;
    private readonly DataBindingTraceListener _bindingListener;
    private Application? _attachedApp;
    private SourceLevels _previousSwitchLevel;
    private bool _attached;
    private bool _bindingAttached;
    private bool _domainAttached;
    private bool _disposed;
    private int _head;
    private int _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfAppDiagnostics"/> class.
    /// </summary>
    /// <param name="capacity">Maximum number of retained entries (must be positive).</param>
    internal WpfAppDiagnostics(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive.");
        }

        _buffer = new AppDiagnosticEntry[capacity];
        _bindingListener = new DataBindingTraceListener(this);
    }

    /// <inheritdoc />
    public GetDiagnosticsResult GetDiagnostics()
    {
        lock (_bufferGate)
        {
            if (_count == 0)
            {
                return new GetDiagnosticsResult { Entries = [] };
            }

            var snapshot = new AppDiagnosticEntry[_count];
            for (var i = 0; i < _count; i++)
            {
                snapshot[i] = _buffer[(_head + i) % _buffer.Length];
            }

            return new GetDiagnosticsResult { Entries = snapshot };
        }
    }

    /// <inheritdoc />
    public void ClearDiagnostics()
    {
        lock (_bufferGate)
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            _head = 0;
            _count = 0;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Application? appToSync;
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _attached = false;
            appToSync = DetachGlobalObservers_NoLock();
        }

        SyncDispatcherIfNeeded(appToSync);
        _bindingListener.Dispose();
    }

    /// <summary>
    /// Attaches data-binding trace, AppDomain unhandled exception, and Dispatcher unhandled exception observers.
    /// </summary>
    public void Attach()
    {
        Application? appToSync;
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _attached = true;
            if (!_bindingAttached)
            {
                var source = PresentationTraceSources.DataBindingSource;
                _previousSwitchLevel = source.Switch.Level;

                // Refresh enables WPF's internal TraceData flag when no debugger is attached,
                // and resets Switch.Level back to config defaults (typically Off), so apply Level after.
                PresentationTraceSources.Refresh();
                source.Switch.Level |= _previousSwitchLevel | SourceLevels.Error;
                source.Listeners.Add(_bindingListener);
                _bindingAttached = true;
            }

            if (!_domainAttached)
            {
                AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
                _domainAttached = true;
            }

            appToSync = _attachedApp is null ? Application.Current : null;
        }

        SyncDispatcherIfNeeded(appToSync);
    }

    /// <summary>
    /// Detaches data-binding trace, AppDomain unhandled exception, and Dispatcher unhandled exception observers
    /// without permanently disposing this instance.
    /// </summary>
    public void Detach()
    {
        Application? appToSync;
        lock (_lifecycleGate)
        {
            _attached = false;
            appToSync = DetachGlobalObservers_NoLock();
        }

        SyncDispatcherIfNeeded(appToSync);
    }

    /// <summary>
    /// Records one diagnostic entry, overwriting the oldest entry when the buffer is full.
    /// </summary>
    internal void Record(string category, string message, string? source = null, DateTimeOffset? timestamp = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var entry = new AppDiagnosticEntry
        {
            Timestamp = timestamp ?? DateTimeOffset.UtcNow,
            Category = category,
            Message = message.Trim(),
            Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim(),
        };

        lock (_bufferGate)
        {
            if (_count < _buffer.Length)
            {
                _buffer[(_head + _count) % _buffer.Length] = entry;
                _count++;
            }
            else
            {
                _buffer[_head] = entry;
                _head = (_head + 1) % _buffer.Length;
            }
        }
    }

    internal void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        RecordException(AppDiagnosticCategories.DispatcherException, e.Exception);
    }

    internal void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        RecordException(AppDiagnosticCategories.UnhandledException, e.ExceptionObject);
    }

    private Application? DetachGlobalObservers_NoLock()
    {
        if (_bindingAttached)
        {
            var source = PresentationTraceSources.DataBindingSource;
            source.Listeners.Remove(_bindingListener);
            source.Switch.Level = _previousSwitchLevel;
            _bindingAttached = false;
        }

        if (_domainAttached)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
            _domainAttached = false;
        }

        return _attachedApp;
    }

    // Application.DispatcherUnhandledException += / -= marshals synchronously to the UI thread,
    // so run it on the dispatcher outside _lifecycleGate to avoid lock inversion and lost updates.
    private void SyncDispatcherIfNeeded(Application? app)
    {
        if (app is null)
        {
            return;
        }

        var dispatcher = app.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            ReconcileDispatcherSubscription(app);
        }
        else
        {
            _ = dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => ReconcileDispatcherSubscription(app)));
        }
    }

    private void ReconcileDispatcherSubscription(Application app)
    {
        lock (_lifecycleGate)
        {
            var shouldAttach = _attached && !_disposed && !app.Dispatcher.HasShutdownStarted && !app.Dispatcher.HasShutdownFinished;
            if (shouldAttach && _attachedApp is null)
            {
                app.DispatcherUnhandledException += OnDispatcherUnhandledException;
                _attachedApp = app;
            }
            else if (!shouldAttach && ReferenceEquals(_attachedApp, app))
            {
                app.DispatcherUnhandledException -= OnDispatcherUnhandledException;
                _attachedApp = null;
            }
        }
    }

    private void RecordException(string category, object? exceptionObject)
    {
        if (exceptionObject is null)
        {
            Record(category, "Unknown unhandled exception.");
            return;
        }

        var typeName = exceptionObject.GetType().FullName ?? exceptionObject.GetType().Name;
        string message;
        string? source = null;

        if (exceptionObject is Exception ex)
        {
            try
            {
                message = $"{typeName}: {ex.Message}";
            }
            catch (Exception)
            {
                message = typeName;
            }

            try
            {
                source = ex.Source;
            }
            catch (Exception)
            {
                source = null;
            }
        }
        else
        {
            try
            {
                message = exceptionObject.ToString() ?? typeName;
            }
            catch (Exception)
            {
                message = typeName;
            }
        }

        Record(category, message, source);
    }

    private sealed class DataBindingTraceListener : TraceListener
    {
        private readonly WpfAppDiagnostics _owner;

        public DataBindingTraceListener(WpfAppDiagnostics owner)
        {
            _owner = owner;
        }

        public override bool IsThreadSafe => true;

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
        {
            if (eventType is not (TraceEventType.Error or TraceEventType.Critical))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                _owner.Record(AppDiagnosticCategories.Binding, message, source);
            }
        }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args
        )
        {
            if (eventType is not (TraceEventType.Error or TraceEventType.Critical) || format is null)
            {
                return;
            }

            string message;
            try
            {
                message = args is { Length: > 0 } ? string.Format(CultureInfo.InvariantCulture, format, args) : format;
            }
            catch (Exception)
            {
                message = format;
            }

            _owner.Record(AppDiagnosticCategories.Binding, message, source);
        }

        public override void TraceData(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, object? data)
        {
            if (eventType is not (TraceEventType.Error or TraceEventType.Critical) || data is null)
            {
                return;
            }

            _owner.Record(AppDiagnosticCategories.Binding, FormatData(data), source);
        }

        public override void TraceData(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, params object?[]? data)
        {
            if (eventType is not (TraceEventType.Error or TraceEventType.Critical) || data is not { Length: > 0 })
            {
                return;
            }

            var message = string.Join(", ", data.Select(FormatData).Where(static part => !string.IsNullOrWhiteSpace(part)));
            _owner.Record(AppDiagnosticCategories.Binding, message, source);
        }

        public override void Write(string? message)
        {
            // Only structured TraceEvent/TraceData calls carry TraceEventType for Error/Critical filtering.
        }

        public override void WriteLine(string? message)
        {
            // Only structured TraceEvent/TraceData calls carry TraceEventType for Error/Critical filtering.
        }

        private static string FormatData(object? data)
        {
            if (data is null)
            {
                return string.Empty;
            }

            try
            {
                return data.ToString() ?? data.GetType().FullName ?? data.GetType().Name;
            }
            catch (Exception)
            {
                return data.GetType().FullName ?? data.GetType().Name;
            }
        }
    }
}

#endif
