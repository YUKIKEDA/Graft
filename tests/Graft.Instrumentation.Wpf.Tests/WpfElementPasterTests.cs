using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <see cref="WpfElementPaster"/> behavior for editable controls, custom paste commands, non-editable targets, clipboard snapshot retries, and clipboard restoration.
/// </summary>
public sealed class WpfElementPasterTests
{
    private const int TestClipboardRetryDelayMs = 20;

    /// <summary>
    /// SnapshotClipboardWithRetry retries when GetData throws CLIPBRD_E_CANT_OPEN instead of swallowing the error and returning null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fake IDataObject exposing UnicodeText whose GetData throws COMException (0x800401D0) on the first call and returns "prior" on the second call.
    ///
    /// Steps:
    /// - Call WpfElementPaster.SnapshotClipboardWithRetry with a recording sleep delegate.
    ///
    /// Expected:
    /// - getDataObject is invoked twice, sleep is invoked once, and the returned DataObject preserves "prior".
    /// </remarks>
    [StaFact]
    public void SnapshotClipboardWithRetry_CantOpenDuringGetData_RetriesAndPreservesData()
    {
        var calls = 0;
        var sleeps = 0;
        var snapshot = WpfElementPaster.SnapshotClipboardWithRetry(
            () =>
            {
                calls++;
                return new FakeDataObject(
                    [DataFormats.UnicodeText],
                    _ => calls == 1 ? throw new COMException("OpenClipboard failed", WpfElementPaster.ClipboardCantOpenHResult) : "prior"
                );
            },
            "TargetBox",
            _ =>
            {
                sleeps++;
            }
        );

        Assert.Equal(2, calls);
        Assert.Equal(1, sleeps);
        Assert.NotNull(snapshot);
        Assert.Equal("prior", snapshot.GetData(DataFormats.UnicodeText, autoConvert: false));
    }

    /// <summary>
    /// SnapshotClipboardWithRetry throws ElementActionException with action.failed when CLIPBRD_E_CANT_OPEN persists across all retry attempts.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fake IDataObject exposing UnicodeText whose GetData always throws COMException (0x800401D0).
    ///
    /// Steps:
    /// - Call WpfElementPaster.SnapshotClipboardWithRetry with a recording sleep delegate.
    ///
    /// Expected:
    /// - ElementActionException with GraftErrorCodes.ActionFailed is thrown after MaxClipboardAttempts calls and MaxClipboardAttempts - 1 sleeps.
    /// </remarks>
    [StaFact]
    public void SnapshotClipboardWithRetry_CantOpenExhausted_ThrowsActionFailed()
    {
        var calls = 0;
        var sleeps = 0;
        var ex = Assert.Throws<ElementActionException>(() =>
            WpfElementPaster.SnapshotClipboardWithRetry(
                () =>
                {
                    calls++;
                    return new FakeDataObject(
                        [DataFormats.UnicodeText],
                        _ => throw new COMException("OpenClipboard failed", WpfElementPaster.ClipboardCantOpenHResult)
                    );
                },
                "TargetBox",
                _ =>
                {
                    sleeps++;
                }
            )
        );

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Equal(WpfElementPaster.MaxClipboardAttempts, calls);
        Assert.Equal(WpfElementPaster.MaxClipboardAttempts - 1, sleeps);
    }

    /// <summary>
    /// SnapshotClipboardWithRetry skips non-lock format errors without retrying while keeping readable formats.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fake IDataObject exposing a failing delayed-rendering format ("DelayedFormat") and a readable UnicodeText format ("kept").
    ///
    /// Steps:
    /// - Call WpfElementPaster.SnapshotClipboardWithRetry with a recording sleep delegate.
    ///
    /// Expected:
    /// - getDataObject is invoked once, sleep is never invoked, and the returned DataObject retains UnicodeText while omitting "DelayedFormat".
    /// </remarks>
    [StaFact]
    public void SnapshotClipboardWithRetry_NonLockFormatError_SkipsFormatWithoutRetrying()
    {
        var calls = 0;
        var sleeps = 0;
        var snapshot = WpfElementPaster.SnapshotClipboardWithRetry(
            () =>
            {
                calls++;
                return new FakeDataObject(
                    ["DelayedFormat", DataFormats.UnicodeText],
                    format => format == "DelayedFormat" ? throw new InvalidOperationException("Delayed rendering failed.") : "kept"
                );
            },
            "TargetBox",
            _ =>
            {
                sleeps++;
            }
        );

        Assert.Equal(1, calls);
        Assert.Equal(0, sleeps);
        Assert.NotNull(snapshot);
        Assert.False(snapshot.GetDataPresent("DelayedFormat", autoConvert: false));
        Assert.Equal("kept", snapshot.GetData(DataFormats.UnicodeText, autoConvert: false));
    }

    /// <summary>
    /// Runs clipboard paste checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var panel = (StackPanel)window.Content;
        var paster = Agent.Backend?.ElementPaster ?? throw new InvalidOperationException("Element paster was not registered.");

        var vm = new PasteViewModel();
        var textBox = new TextBox();
        AutomationProperties.SetAutomationId(textBox, "PasterTextBox");
        textBox.SetBinding(
            TextBox.TextProperty,
            new Binding(nameof(PasteViewModel.Text))
            {
                Source = vm,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            }
        );

        var editableComboBox = new ComboBox { IsEditable = true };
        AutomationProperties.SetAutomationId(editableComboBox, "PasterEditableComboBox");
        editableComboBox.SetBinding(
            ComboBox.TextProperty,
            new Binding(nameof(PasteViewModel.ComboText))
            {
                Source = vm,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            }
        );

        var readOnlyTextBox = new TextBox { IsReadOnly = true, Text = "fixed" };
        AutomationProperties.SetAutomationId(readOnlyTextBox, "PasterReadOnlyTextBox");

        var passwordBox = new PasswordBox();
        AutomationProperties.SetAutomationId(passwordBox, "PasterPasswordBox");

        string? customPasted = null;
        var customTarget = new ContentControl { Focusable = true, Content = "Custom" };
        AutomationProperties.SetAutomationId(customTarget, "PasterCustomTarget");
        customTarget.CommandBindings.Add(
            new CommandBinding(
                ApplicationCommands.Paste,
                (_, e) =>
                {
                    customPasted = GetClipboardText();
                    e.Handled = true;
                },
                (_, e) => e.CanExecute = ClipboardContainsText()
            )
        );

        var nonEditableButton = new Button { Content = "NoPaste" };
        AutomationProperties.SetAutomationId(nonEditableButton, "PasterNonEditableButton");

        panel.Children.Add(textBox);
        panel.Children.Add(editableComboBox);
        panel.Children.Add(readOnlyTextBox);
        panel.Children.Add(passwordBox);
        panel.Children.Add(customTarget);
        panel.Children.Add(nonEditableButton);
        window.UpdateLayout();

        // Preserve any host clipboard text around the test run.
        var hostHadText = ClipboardContainsText();
        var hostText = hostHadText ? GetClipboardText() : null;
        var step = "init";
        Exception? primaryFailure = null;
        try
        {
            // 1. TextBox paste with restoreClipboard=true (default) updates Text, flushes LostFocus binding, and restores prior clipboard.
            step = "1-set";
            SetClipboardText("prior-clipboard-1");
            step = "1-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterTextBox" }, "pasted-value", restoreClipboard: true);
            Assert.Equal("pasted-value", textBox.Text);
            Assert.Equal("pasted-value", vm.Text);
            step = "1-get";
            Assert.Equal("prior-clipboard-1", GetClipboardText());

            // 2. TextBox paste with restoreClipboard=false leaves pasted text on the clipboard.
            step = "2-set";
            textBox.SelectAll();
            SetClipboardText("prior-clipboard-2");
            step = "2-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterTextBox" }, "kept-on-clipboard", restoreClipboard: false);
            Assert.Equal("kept-on-clipboard", textBox.Text);
            step = "2-get";
            Assert.Equal("kept-on-clipboard", GetClipboardText());

            // 3. PasswordBox paste writes Password and restores prior clipboard.
            step = "3-set";
            SetClipboardText("prior-clipboard-3");
            step = "3-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterPasswordBox" }, "p4ss-pasted!", restoreClipboard: true);
            Assert.Equal("p4ss-pasted!", passwordBox.Password);
            step = "3-get";
            Assert.Equal("prior-clipboard-3", GetClipboardText());

            // 4. Custom CommandBinding(ApplicationCommands.Paste) receives pasted text and restores clipboard.
            step = "4-set";
            SetClipboardText("prior-clipboard-4");
            step = "4-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterCustomTarget" }, "custom-pasted", restoreClipboard: true);
            Assert.Equal("custom-pasted", customPasted);
            step = "4-get";
            Assert.Equal("prior-clipboard-4", GetClipboardText());

            // 5. Non-editable control throws action.failed and restores clipboard.
            step = "5-set";
            SetClipboardText("prior-clipboard-5");
            step = "5-paste";
            var nonEditableEx = Assert.Throws<ElementActionException>(() =>
                paster.Paste(new ElementSelector { AutomationId = "PasterNonEditableButton" }, "nope", restoreClipboard: true)
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, nonEditableEx.Code);
            step = "5-get";
            Assert.Equal("prior-clipboard-5", GetClipboardText());

            // 6. Read-only TextBox throws action.failed without mutating text.
            step = "6-paste";
            var readOnlyEx = Assert.Throws<ElementActionException>(() =>
                paster.Paste(new ElementSelector { AutomationId = "PasterReadOnlyTextBox" }, "blocked", restoreClipboard: true)
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, readOnlyEx.Code);
            Assert.Equal("fixed", readOnlyTextBox.Text);

            // 7. Editable ComboBox (PART_EditableTextBox) updates Text, flushes LostFocus binding, and restores prior clipboard.
            step = "7-set";
            SetClipboardText("prior-clipboard-7");
            step = "7-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterEditableComboBox" }, "combo-pasted", restoreClipboard: true);
            Assert.Equal("combo-pasted", editableComboBox.Text);
            Assert.Equal("combo-pasted", vm.ComboText);
            step = "7-get";
            Assert.Equal("prior-clipboard-7", GetClipboardText());

            // 8. Empty-string paste succeeds without throwing, follows WPF empty-clipboard no-op semantics, and restores prior clipboard.
            step = "8-set";
            textBox.SelectAll();
            SetClipboardText("prior-clipboard-8");
            step = "8-paste";
            paster.Paste(new ElementSelector { AutomationId = "PasterTextBox" }, string.Empty, restoreClipboard: true);
            Assert.Equal("kept-on-clipboard", textBox.Text);
            Assert.Equal("kept-on-clipboard", vm.Text);
            step = "8-get";
            Assert.Equal("prior-clipboard-8", GetClipboardText());
        }
        catch (Exception ex)
        {
            primaryFailure = new InvalidOperationException($"Failed at step '{step}': {ex.Message}", ex);
            throw;
        }
        finally
        {
            panel.Children.Remove(textBox);
            panel.Children.Remove(editableComboBox);
            panel.Children.Remove(readOnlyTextBox);
            panel.Children.Remove(passwordBox);
            panel.Children.Remove(customTarget);
            panel.Children.Remove(nonEditableButton);
            window.UpdateLayout();

            try
            {
                if (hostHadText && hostText is not null)
                {
                    SetClipboardText(hostText);
                }
                else
                {
                    ClearClipboard();
                }
            }
            catch (Exception restoreEx) when (primaryFailure is not null)
            {
                throw new AggregateException($"Failed at step '{step}' and failed to restore host clipboard.", primaryFailure, restoreEx);
            }
        }
    }

    private static bool ClipboardContainsText() => RetryClipboard(Clipboard.ContainsText);

    private static string GetClipboardText() => RetryClipboard(Clipboard.GetText);

    private static void SetClipboardText(string text) =>
        _ = RetryClipboard(() =>
        {
            Clipboard.SetText(text);
            return true;
        });

    private static void ClearClipboard() =>
        _ = RetryClipboard(() =>
        {
            Clipboard.Clear();
            return true;
        });

    private static T RetryClipboard<T>(Func<T> operation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (Exception ex) when (WpfElementPaster.IsClipboardCantOpen(ex) && attempt < WpfElementPaster.MaxClipboardAttempts)
            {
                WpfElementPaster.DelayWithMessagePump(TestClipboardRetryDelayMs);
            }
        }
    }

    private sealed class FakeDataObject : IDataObject
    {
        private readonly string[] _formats;
        private readonly Func<string, object?> _getData;

        public FakeDataObject(string[] formats, Func<string, object?> getData)
        {
            _formats = formats;
            _getData = getData;
        }

        public object? GetData(string format) => _getData(format);

        public object? GetData(Type format) => throw new NotSupportedException();

        public object? GetData(string format, bool autoConvert) => _getData(format);

        public bool GetDataPresent(string format) => _formats.Contains(format, StringComparer.Ordinal);

        public bool GetDataPresent(Type format) => false;

        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);

        public string[] GetFormats() => _formats;

        public string[] GetFormats(bool autoConvert) => _formats;

        public void SetData(object data) => throw new NotSupportedException();

        public void SetData(string format, object data) => throw new NotSupportedException();

        public void SetData(Type format, object data) => throw new NotSupportedException();

        public void SetData(string format, object data, bool autoConvert) => throw new NotSupportedException();
    }

    private sealed class PasteViewModel : INotifyPropertyChanged
    {
        private string _text = string.Empty;
        private string _comboText = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Text
        {
            get => _text;
            set
            {
                if (_text == value)
                {
                    return;
                }

                _text = value;
                OnPropertyChanged();
            }
        }

        public string ComboText
        {
            get => _comboText;
            set
            {
                if (_comboText == value)
                {
                    return;
                }

                _comboText = value;
                OnPropertyChanged();
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
