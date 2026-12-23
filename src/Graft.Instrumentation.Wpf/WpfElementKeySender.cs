using System.Windows;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Focuses a WPF element and types literal text or presses a keyboard chord via SendInput.
/// </summary>
internal sealed class WpfElementKeySender : IElementKeySender
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementKeySender"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementKeySender(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void SendKeys(ElementSelector selector, string text)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(text);
        RunOnUiThread(() => SendKeysOnUiThread(selector, text), ProtocolMethods.SendKeys);
    }

    /// <inheritdoc />
    public void TypeHuman(ElementSelector selector, string text, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(text);
        if (delay < TimeSpan.Zero)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "typeHuman delay must be zero or positive.");
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"WPF Application.Current is not available; cannot {ProtocolMethods.TypeHuman}."
            );
        }

        FrameworkElement element = null!;
        RunOnUiThread(
            () =>
            {
                element = ResolveActionableFrameworkElement(selector);
                WpfInputInjection.FocusAndType(element, string.Empty, clearFirst: false);
            },
            ProtocolMethods.TypeHuman
        );

        var started = false;
        var shutdownToken = Agent.ShutdownToken;
        foreach (var piece in EnumerateTypeHumanPieces(text))
        {
            if (shutdownToken.IsCancellationRequested)
            {
                throw new ElementActionException(GraftErrorCodes.ActionFailed, "typeHuman was canceled because the agent is shutting down.");
            }

            if (started && delay > TimeSpan.Zero)
            {
                if (shutdownToken.CanBeCanceled && !dispatcher.CheckAccess())
                {
                    if (shutdownToken.WaitHandle.WaitOne(delay))
                    {
                        throw new ElementActionException(GraftErrorCodes.ActionFailed, "typeHuman was canceled because the agent is shutting down.");
                    }
                }
                else
                {
                    WpfDispatch.Delay(dispatcher, delay);
                    if (shutdownToken.IsCancellationRequested)
                    {
                        throw new ElementActionException(GraftErrorCodes.ActionFailed, "typeHuman was canceled because the agent is shutting down.");
                    }
                }
            }

            started = true;
            RunOnUiThread(
                () =>
                {
                    if (!element.IsLoaded || !element.IsEnabled || !WpfElementResolve.IsEffectivelyVisible(element))
                    {
                        throw new ElementActionException(
                            GraftErrorCodes.ElementNotActionable,
                            "typeHuman target element is no longer loaded, enabled, or visible."
                        );
                    }

                    if (!element.IsKeyboardFocusWithin && !element.IsFocused)
                    {
                        throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "typeHuman target element lost keyboard focus.");
                    }

                    WpfInputInjection.TypeIntoFocused(element, piece);
                },
                ProtocolMethods.TypeHuman
            );
        }
    }

    /// <inheritdoc />
    public void PressKeys(ElementSelector selector, string keys)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(keys);
        RunOnUiThread(() => PressKeysOnUiThread(selector, keys), ProtocolMethods.PressKeys);
    }

    /// <summary>
    /// Yields rune-sized pieces for <see cref="TypeHuman"/> after normalizing CRLF sequences to LF so each line ending emits one Return key press.
    /// </summary>
    internal static IEnumerable<string> EnumerateTypeHumanPieces(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (var rune in normalized.EnumerateRunes())
        {
            yield return rune.ToString();
        }
    }

    private static void RunOnUiThread(Action action, string operation)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"WPF Application.Current is not available; cannot {operation}.");
        }

        if (dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.InvokeWithTimeout(action);
    }

    private void SendKeysOnUiThread(ElementSelector selector, string text)
    {
        var element = ResolveActionableFrameworkElement(selector);
        WpfInputInjection.FocusAndType(element, text, clearFirst: false);
    }

    private void PressKeysOnUiThread(ElementSelector selector, string keys)
    {
        var element = ResolveActionableFrameworkElement(selector);
        WpfInputInjection.FocusAndPress(element, keys);
    }

    private FrameworkElement ResolveActionableFrameworkElement(ElementSelector selector) =>
        WpfElementResolve.ResolveActionable(_resolver, selector).Element;
}
