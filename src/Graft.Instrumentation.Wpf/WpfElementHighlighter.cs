using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Manages non-hit-testable <see cref="HighlightAdorner"/> instances on WPF elements.
/// </summary>
internal sealed class WpfElementHighlighter : IElementHighlighter
{
    private static readonly Color DefaultColor = Color.FromRgb(0xFF, 0x3B, 0x30);
    private readonly IElementResolver _resolver;
    private readonly object _activeGate = new();
    private readonly List<ActiveHighlight> _active = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementHighlighter"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementHighlighter(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    internal int ActiveCount
    {
        get
        {
            lock (_activeGate)
            {
                return _active.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Highlight(ElementSelector selector, int? durationMs, string? label, string? color)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (durationMs is < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "highlight durationMs must be zero or positive.");
        }

        var parsedColor = ParseColor(color);
        var dispatcher =
            Application.Current?.Dispatcher
            ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot highlight.");

        void Apply()
        {
            var (element, automationId) = WpfElementResolve.Resolve(_resolver, selector);
            var layer = AdornerLayer.GetAdornerLayer(element);
            if (layer is null)
            {
                throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Element '{automationId}' has no AdornerLayer; cannot highlight.");
            }

            ClearOnUiThread();

            var adorner = new HighlightAdorner(element, parsedColor, label ?? (string.IsNullOrWhiteSpace(automationId) ? null : automationId));
            layer.Add(adorner);

            var ownerWindow = Window.GetWindow(element);
            DispatcherTimer? timer = null;
            if (durationMs is > 0)
            {
                timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(durationMs.Value) };
            }

            var entry = new ActiveHighlight(layer, adorner, timer, ownerWindow);
            entry.UnloadedHandler = (_, _) => RemoveEntryOnUiThread(entry);
            adorner.Unloaded += entry.UnloadedHandler;

            if (ownerWindow is not null)
            {
                entry.WindowClosedHandler = (_, _) => RemoveEntryOnUiThread(entry);
                ownerWindow.Closed += entry.WindowClosedHandler;
            }

            if (timer is not null)
            {
                entry.TickHandler = (_, _) => RemoveEntryOnUiThread(entry);
                timer.Tick += entry.TickHandler;
            }

            lock (_activeGate)
            {
                _active.Add(entry);
            }

            timer?.Start();
            WpfDispatch.Idle(element);
        }

        if (dispatcher.CheckAccess())
        {
            Apply();
            return;
        }

        dispatcher.InvokeWithTimeout(Apply);
    }

    /// <inheritdoc />
    public void ClearHighlight()
    {
        lock (_activeGate)
        {
            if (_active.Count == 0)
            {
                return;
            }
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            DropActiveWithoutDispatcher();
            return;
        }

        if (dispatcher.CheckAccess())
        {
            ClearOnUiThread();
            return;
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            DropActiveWithoutDispatcher();
            return;
        }

        dispatcher.InvokeWithTimeout(ClearOnUiThread);
    }

    internal static Color ParseColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return DefaultColor;
        }

        try
        {
            var converted = ColorConverter.ConvertFromString(color);
            if (converted is Color parsed)
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            // Throw uniform action.failed below.
        }

        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Invalid highlight color '{color}'.");
    }

    private void ClearOnUiThread()
    {
        ActiveHighlight[] copy;
        lock (_activeGate)
        {
            if (_active.Count == 0)
            {
                return;
            }

            copy = [.. _active];
            _active.Clear();
        }

        foreach (var entry in copy)
        {
            DetachEntryOnUiThread(entry);
        }
    }

    private void RemoveEntryOnUiThread(ActiveHighlight entry)
    {
        lock (_activeGate)
        {
            if (!_active.Remove(entry))
            {
                return;
            }
        }

        DetachEntryOnUiThread(entry);
    }

    private void DropActiveWithoutDispatcher()
    {
        ActiveHighlight[] copy;
        lock (_activeGate)
        {
            if (_active.Count == 0)
            {
                return;
            }

            copy = [.. _active];
            _active.Clear();
        }

        foreach (var entry in copy)
        {
            entry.Timer?.Stop();
        }
    }

    private static void DetachEntryOnUiThread(ActiveHighlight entry)
    {
        if (entry.Timer is { } timer)
        {
            timer.Stop();
            if (entry.TickHandler is { } tickHandler)
            {
                timer.Tick -= tickHandler;
                entry.TickHandler = null;
            }
        }

        if (entry.UnloadedHandler is { } unloadedHandler)
        {
            entry.Adorner.Unloaded -= unloadedHandler;
            entry.UnloadedHandler = null;
        }

        if (entry.OwnerWindow is { } ownerWindow && entry.WindowClosedHandler is { } windowClosedHandler)
        {
            ownerWindow.Closed -= windowClosedHandler;
            entry.WindowClosedHandler = null;
        }

        entry.Layer.Remove(entry.Adorner);
    }

    private sealed class ActiveHighlight(AdornerLayer layer, HighlightAdorner adorner, DispatcherTimer? timer, Window? ownerWindow)
    {
        public AdornerLayer Layer { get; } = layer;

        public HighlightAdorner Adorner { get; } = adorner;

        public DispatcherTimer? Timer { get; } = timer;

        public Window? OwnerWindow { get; } = ownerWindow;

        public EventHandler? TickHandler { get; set; }

        public RoutedEventHandler? UnloadedHandler { get; set; }

        public EventHandler? WindowClosedHandler { get; set; }
    }
}
