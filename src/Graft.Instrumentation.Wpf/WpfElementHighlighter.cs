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

            DispatcherTimer? timer = null;
            ActiveHighlight? entry = null;
            if (durationMs is > 0)
            {
                timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(durationMs.Value) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (entry is not null)
                    {
                        RemoveEntryOnUiThread(entry);
                    }
                };
                entry = new ActiveHighlight(layer, adorner, timer);
                _active.Add(entry);
                timer.Start();
            }
            else
            {
                entry = new ActiveHighlight(layer, adorner, null);
                _active.Add(entry);
            }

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
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            ClearOnUiThread();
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
        catch (FormatException)
        {
            // Throw uniform action.failed below.
        }

        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Invalid highlight color '{color}'.");
    }

    private void ClearOnUiThread()
    {
        var copy = _active.ToArray();
        _active.Clear();
        foreach (var entry in copy)
        {
            entry.Timer?.Stop();
            entry.Layer.Remove(entry.Adorner);
        }
    }

    private void RemoveEntryOnUiThread(ActiveHighlight entry)
    {
        _active.Remove(entry);
        entry.Timer?.Stop();
        entry.Layer.Remove(entry.Adorner);
    }

    private sealed record ActiveHighlight(AdornerLayer Layer, HighlightAdorner Adorner, DispatcherTimer? Timer);
}
