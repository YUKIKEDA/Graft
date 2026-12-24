using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Windows;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Tracks session-local window ids and the current agent target window.
/// </summary>
internal sealed class WpfWindowHost : IWindowCatalog
{
    private static readonly PropertyInfo? IsShowingAsDialogProperty =
        typeof(Window).GetProperty("IsShowingAsDialog", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? typeof(Window).GetProperty("IsModal", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private readonly object _gate = new();
    private readonly Dictionary<Window, int> _idsByWindow = new();
    private readonly Dictionary<int, Window> _windowsById = new();
    private int _nextId = 1;
    private Window? _target;
    private int? _targetWindowId;

    /// <inheritdoc />
    public ListWindowsResult ListWindows() =>
        InvokeOnUi(() =>
        {
            PruneClosed_NoLock();
            EnsureIds_NoLock();
            var list = new List<WindowInfo>();
            foreach (Window window in Application.Current.Windows)
            {
                if (!_idsByWindow.TryGetValue(window, out var id))
                {
                    continue;
                }

                list.Add(ToInfo(window, id));
            }

            return new ListWindowsResult { Windows = list };
        });

    /// <inheritdoc />
    public void SwitchWindow(int windowId) =>
        InvokeLockedThenOnUi(
            () =>
            {
                PruneClosed_NoLock();
                if (!_windowsById.TryGetValue(windowId, out var window))
                {
                    throw new ElementResolveException(GraftErrorCodes.WindowNotFound, $"Window id {windowId} was not found.");
                }

                _target = window;
                _targetWindowId = windowId;
                return window;
            },
            WpfInputInjection.TryActivateWindow
        );

    public void ActivateWindow(int? windowId = null) => InvokeWindowActionOnUi(windowId, WpfInputInjection.TryActivateWindow);

    /// <inheritdoc />
    public void ResizeWindow(int? windowId, double width, double height) =>
        InvokeWindowActionOnUi(windowId, window => ApplyResize(window, width, height));

    /// <inheritdoc />
    public void MoveWindow(int? windowId, double left, double top) => InvokeWindowActionOnUi(windowId, window => ApplyMove(window, left, top));

    /// <inheritdoc />
    public void SetWindowState(int? windowId, string state) => InvokeWindowActionOnUi(windowId, window => ApplyWindowState(window, state));

    /// <inheritdoc />
    public void RequestShutdown() => ScheduleShutdown(Application.Current?.Dispatcher, CloseOpenApplicationWindows);

    /// <summary>
    /// Gets the current target window (defaults to <see cref="Application.MainWindow"/>).
    /// </summary>
    public Window GetTargetWindow() =>
        InvokeOnUi(() =>
        {
            PruneClosed_NoLock();
            return ResolveTarget_NoLock();
        });

    /// <summary>
    /// Queues <paramref name="closeWindows"/> on <paramref name="dispatcher"/> at normal priority unless the dispatcher is unavailable or already shutting down.
    /// </summary>
    internal static void ScheduleShutdown(Dispatcher? dispatcher, Action closeWindows)
    {
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = dispatcher.BeginInvoke(closeWindows, DispatcherPriority.Normal);
    }

    /// <summary>
    /// Closes every window in <paramref name="windows"/>, ignoring <see cref="InvalidOperationException"/> when a window closes mid-iteration.
    /// </summary>
    internal static void CloseWindows(IReadOnlyList<Window> windows)
    {
        foreach (var window in windows)
        {
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // Window closed or application shutdown progressed mid-iteration.
            }
        }
    }

    /// <summary>
    /// Applies a DIP resize on a WPF window (restoring from non-normal state first), updates layout, and pumps idle.
    /// </summary>
    internal static void ApplyResize(Window window, double width, double height)
    {
        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Window width must be a positive finite number.");
        }

        if (!double.IsFinite(height) || height <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Window height must be a positive finite number.");
        }

        if (window.WindowState != WindowState.Normal)
        {
            window.WindowState = WindowState.Normal;
        }

        if (window.SizeToContent != SizeToContent.Manual)
        {
            window.SizeToContent = SizeToContent.Manual;
        }

        window.Width = width;
        window.Height = height;
        window.UpdateLayout();
        WpfDispatch.Idle(window);
    }

    /// <summary>
    /// Applies a DIP move on a WPF window (restoring from non-normal state first), updates layout, and pumps idle.
    /// </summary>
    internal static void ApplyMove(Window window, double left, double top)
    {
        if (!double.IsFinite(left))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Window left coordinate must be a finite number.");
        }

        if (!double.IsFinite(top))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "Window top coordinate must be a finite number.");
        }

        if (window.WindowState != WindowState.Normal)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Left = left;
        window.Top = top;
        window.UpdateLayout();
        WpfDispatch.Idle(window);
    }

    /// <summary>
    /// Applies a wire window state name on a WPF window and pumps idle.
    /// </summary>
    internal static void ApplyWindowState(Window window, string state)
    {
        var targetState = state switch
        {
            WindowStates.Normal => WindowState.Normal,
            WindowStates.Minimized => WindowState.Minimized,
            WindowStates.Maximized => WindowState.Maximized,
            _ => throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"Window state must be one of: {string.Join(", ", WindowStates.All)}."
            ),
        };

        window.WindowState = targetState;
        if (targetState != WindowState.Minimized)
        {
            window.UpdateLayout();
        }

        WpfDispatch.Idle(window);
    }

    private Window ResolveWindow_NoLock(int? windowId)
    {
        PruneClosed_NoLock();
        if (windowId is null)
        {
            return ResolveTarget_NoLock();
        }

        if (!_windowsById.TryGetValue(windowId.Value, out var window))
        {
            throw new ElementResolveException(GraftErrorCodes.WindowNotFound, $"Window id {windowId.Value} was not found.");
        }

        return window;
    }

    private Window ResolveTarget_NoLock()
    {
        if (_target is not null && Application.Current.Windows.OfType<Window>().Contains(_target))
        {
            return _target;
        }

        if (_targetWindowId is int closedId)
        {
            throw new ElementResolveException(GraftErrorCodes.WindowNotFound, $"Target window id {closedId} was closed or is no longer available.");
        }

        var main = Application.Current?.MainWindow ?? throw new ElementResolveException(GraftErrorCodes.WindowNotFound, "Main window was not found.");
        EnsureId_NoLock(main);
        _target = main;
        return main;
    }

    private T InvokeOnUi<T>(Func<T> action)
    {
        var dispatcher = Application.Current?.Dispatcher ?? throw new InvalidOperationException("WPF Application.Current is not available.");
        return dispatcher.InvokeWithTimeout(() =>
        {
            lock (_gate)
            {
                return action();
            }
        });
    }

    private void InvokeWindowActionOnUi(int? windowId, Action<Window> apply) => InvokeLockedThenOnUi(() => ResolveWindow_NoLock(windowId), apply);

    private void InvokeLockedThenOnUi(Func<Window> resolveUnderGate, Action<Window> applyOutsideGate)
    {
        var dispatcher = Application.Current?.Dispatcher ?? throw new InvalidOperationException("WPF Application.Current is not available.");
        dispatcher.InvokeWithTimeout(() =>
        {
            Window window;
            lock (_gate)
            {
                window = resolveUnderGate();
            }

            applyOutsideGate(window);
        });
    }

    private void PruneClosed_NoLock()
    {
        var closed = _idsByWindow.Keys.Where(w => !IsOpen(w)).ToList();
        foreach (var window in closed)
        {
            if (_idsByWindow.Remove(window, out var id))
            {
                _windowsById.Remove(id);
            }

            if (ReferenceEquals(_target, window))
            {
                _target = null;
            }
        }
    }

    private void EnsureIds_NoLock()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        foreach (Window window in app.Windows)
        {
            EnsureId_NoLock(window);
        }
    }

    private void EnsureId_NoLock(Window window)
    {
        if (_idsByWindow.ContainsKey(window))
        {
            return;
        }

        var id = _nextId++;
        _idsByWindow[window] = id;
        _windowsById[id] = window;
    }

    private static void CloseOpenApplicationWindows()
    {
        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted || app.Dispatcher.HasShutdownFinished)
        {
            return;
        }

        CloseWindows(app.Windows.OfType<Window>().ToList());
    }

    private static bool IsOpen(Window window)
    {
        try
        {
            return Application.Current is not null && Application.Current.Windows.OfType<Window>().Contains(window);
        }
        catch
        {
            return false;
        }
    }

    private static WindowInfo ToInfo(Window window, int id) =>
        new()
        {
            WindowId = id,
            Title = window.Title ?? string.Empty,
            AutomationId = AutomationProperties.GetAutomationId(window) ?? string.Empty,
            IsModal = IsShowingAsDialogProperty?.GetValue(window) is true,
            IsActive = window.IsActive,
        };
}
