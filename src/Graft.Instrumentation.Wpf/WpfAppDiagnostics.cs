using System.Diagnostics;
using System.Globalization;
using System.Text;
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
internal sealed class WpfAppDiagnostics : IAppDiagnostics, IDisposable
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
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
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

            if (_attachedApp is { } app)
            {
                if (app.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher && dispatcher.CheckAccess())
                {
                    app.DispatcherUnhandledException -= OnDispatcherUnhandledException;
                }

                _attachedApp = null;
            }
        }

        _bindingListener.Dispose();
    }

    /// <summary>
    /// Attaches data-binding trace, AppDomain unhandled exception, and Dispatcher unhandled exception observers.
    /// </summary>
    internal void Attach()
    {
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            if (!_bindingAttached)
            {
                var source = PresentationTraceSources.DataBindingSource;
                _previousSwitchLevel = source.Switch.Level;
                if ((source.Switch.Level & SourceLevels.Error) != SourceLevels.Error)
                {
                    source.Switch.Level |= SourceLevels.Error;
                }

                source.Listeners.Add(_bindingListener);
                _bindingAttached = true;
            }

            if (!_domainAttached)
            {
                AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
                _domainAttached = true;
            }

            AttachDispatcher_NoLock();
        }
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

    private void AttachDispatcher_NoLock()
    {
        if (_disposed || _attachedApp is not null)
        {
            return;
        }

        if (
            Application.Current is { } app
            && app.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher
            && dispatcher.CheckAccess()
        )
        {
            app.DispatcherUnhandledException += OnDispatcherUnhandledException;
            _attachedApp = app;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var ex = e.Exception;
        Record(AppDiagnosticCategories.DispatcherException, $"{ex.GetType().FullName}: {ex.Message}", ex.Source);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Record(AppDiagnosticCategories.UnhandledException, $"{ex.GetType().FullName}: {ex.Message}", ex.Source);
        }
        else
        {
            Record(AppDiagnosticCategories.UnhandledException, e.ExceptionObject?.ToString() ?? "Unknown unhandled exception.");
        }
    }

    private sealed class DataBindingTraceListener : TraceListener
    {
        private readonly WpfAppDiagnostics _owner;
        private readonly StringBuilder _pending = new();

        public DataBindingTraceListener(WpfAppDiagnostics owner)
        {
            _owner = owner;
        }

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

            var message = args is { Length: > 0 } ? string.Format(CultureInfo.InvariantCulture, format, args) : format;
            _owner.Record(AppDiagnosticCategories.Binding, message, source);
        }

        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                lock (_pending)
                {
                    _pending.Append(message);
                }
            }
        }

        public override void WriteLine(string? message)
        {
            string combined;
            lock (_pending)
            {
                if (!string.IsNullOrEmpty(message))
                {
                    _pending.Append(message);
                }

                combined = _pending.ToString();
                _pending.Clear();
            }

            if (!string.IsNullOrWhiteSpace(combined))
            {
                _owner.Record(AppDiagnosticCategories.Binding, combined, PresentationTraceSources.DataBindingSource.Name);
            }
        }
    }
}

#endif
