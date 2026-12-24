using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Pastes text into a WPF element on the UI thread via the clipboard without <c>SendInput</c>.
/// </summary>
internal sealed class WpfElementPaster : IElementPaster
{
    internal const int MaxClipboardAttempts = 10;
    internal const int ClipboardCantOpenHResult = unchecked((int)0x800401D0);

    private const int ClipboardRetryDelayMs = 15;

    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementPaster"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementPaster(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void Paste(ElementSelector selector, string text, bool restoreClipboard = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(text);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot paste.");
        }

        if (dispatcher.CheckAccess())
        {
            PasteOnUiThread(selector, text, restoreClipboard);
            return;
        }

        dispatcher.InvokeWithTimeout(() => PasteOnUiThread(selector, text, restoreClipboard));
    }

    internal static DataObject? SnapshotClipboardWithRetry(Func<IDataObject?> getDataObject, string automationId, Action<int>? sleep = null)
    {
        try
        {
            return RetryClipboard(
                () =>
                {
                    var current = getDataObject();
                    if (current is null)
                    {
                        return null;
                    }

                    var formats = current.GetFormats(autoConvert: false);
                    if (formats is null || formats.Length == 0)
                    {
                        return null;
                    }

                    var copy = new DataObject();
                    var copiedAny = false;
                    foreach (var format in formats)
                    {
                        if (string.IsNullOrEmpty(format))
                        {
                            continue;
                        }

                        try
                        {
                            var data = current.GetData(format, autoConvert: false);
                            if (data is not null)
                            {
                                copy.SetData(format, data, autoConvert: false);
                                copiedAny = true;
                            }
                        }
                        catch (Exception ex) when (IsClipboardCantOpen(ex))
                        {
                            // Re-throw transient clipboard lock errors so RetryClipboard retries instead of dropping formats or clearing the clipboard.
                            throw;
                        }
                        catch
                        {
                            // Best-effort snapshot: skip delayed-rendering or non-serializable formats.
                        }
                    }

                    return copiedAny ? copy : null;
                },
                sleep
            );
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"paste for '{automationId}' could not snapshot the Windows clipboard after {MaxClipboardAttempts} attempts: {ex.Message}"
            );
        }
        catch (Exception ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"paste for '{automationId}' could not snapshot the Windows clipboard: {ex.Message}"
            );
        }
    }

    internal static bool IsClipboardCantOpen(Exception ex) => ex is ExternalException { ErrorCode: ClipboardCantOpenHResult };

    internal static T RetryClipboard<T>(Func<T> operation, Action<int>? sleep = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (Exception ex) when ((ex is COMException or ExternalException) && attempt < MaxClipboardAttempts)
            {
                (sleep ?? DelayWithMessagePump)(ClipboardRetryDelayMs);
            }
        }
    }

    /// <summary>
    /// Waits on a WPF UI thread while pumping pending Win32/COM messages so external clipboard listeners (such as Windows Clipboard History) can release the lock.
    /// </summary>
    /// <param name="delayMs">Delay duration in milliseconds.</param>
    internal static void DelayWithMessagePump(int delayMs)
    {
        var dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            Thread.Sleep(delayMs);
            return;
        }

        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = TimeSpan.FromMilliseconds(delayMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private void PasteOnUiThread(ElementSelector selector, string text, bool restoreClipboard)
    {
        var (element, automationId) = WpfElementResolve.ResolveActionable(_resolver, selector);

        if (element is TextBoxBase { IsReadOnly: true } || element is ComboBox { IsEditable: true, IsReadOnly: true })
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"Element '{automationId}' is read-only and cannot accept paste.");
        }

        var pasteTarget = ResolvePasteTarget(element);

        DataObject? snapshot = null;
        if (restoreClipboard)
        {
            // Fail before writing to the clipboard so an uncaptured clipboard is never clobbered without restoration (docs/design.md Q155).
            snapshot = SnapshotClipboardWithRetry(Clipboard.GetDataObject, automationId);
        }

        var clipboardModified = false;
        try
        {
            SetClipboardTextWithRetry(text, automationId);
            clipboardModified = true;

            _ = pasteTarget.Focus();
            _ = Keyboard.Focus(pasteTarget);

            if (ApplicationCommands.Paste.CanExecute(null, pasteTarget))
            {
                ApplicationCommands.Paste.Execute(null, pasteTarget);
            }
            else if (pasteTarget is TextBoxBase textBoxBase)
            {
                textBoxBase.Paste();
            }
            else if (pasteTarget is PasswordBox passwordBox)
            {
                passwordBox.Paste();
            }
            else
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"Element '{automationId}' ({element.GetType().Name}) is not editable and does not handle ApplicationCommands.Paste."
                );
            }

            if (pasteTarget is TextBox textBox)
            {
                textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            }

            if (element is ComboBox { IsEditable: true } comboBox)
            {
                comboBox.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
            }

            WpfDispatch.Idle(pasteTarget);
        }
        finally
        {
            if (restoreClipboard && clipboardModified)
            {
                TryRestoreClipboard(snapshot);
            }
        }
    }

    private static FrameworkElement ResolvePasteTarget(FrameworkElement element)
    {
        if (
            element is ComboBox { IsEditable: true } comboBox
            && comboBox.Template?.FindName("PART_EditableTextBox", comboBox) is TextBox editableTextBox
        )
        {
            return editableTextBox;
        }

        return element;
    }

    private static void SetClipboardTextWithRetry(string text, string automationId)
    {
        try
        {
            _ = RetryClipboard(() =>
            {
                Clipboard.SetText(text);
                return true;
            });
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"paste for '{automationId}' could not write to the Windows clipboard after {MaxClipboardAttempts} attempts: {ex.Message}"
            );
        }
    }

    private static void TryRestoreClipboard(DataObject? snapshot)
    {
        try
        {
            if (snapshot is not null)
            {
                _ = RetryClipboard(() =>
                {
                    Clipboard.SetDataObject(snapshot, copy: true);
                    return true;
                });
            }
            else
            {
                _ = RetryClipboard(() =>
                {
                    Clipboard.Clear();
                    return true;
                });
            }
        }
        catch
        {
            // Best-effort restore: never mask the paste outcome if the clipboard is locked during restore.
        }
    }
}
