using System.ComponentModel;
using System.Runtime.CompilerServices;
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
/// Guards <see cref="WpfElementPaster"/> behavior for editable controls, custom paste commands, non-editable targets, and clipboard restoration.
/// </summary>
internal static class WpfElementPasterTests
{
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
                    customPasted = Clipboard.GetText();
                    e.Handled = true;
                },
                (_, e) => e.CanExecute = Clipboard.ContainsText()
            )
        );

        var nonEditableButton = new Button { Content = "NoPaste" };
        AutomationProperties.SetAutomationId(nonEditableButton, "PasterNonEditableButton");

        panel.Children.Add(textBox);
        panel.Children.Add(readOnlyTextBox);
        panel.Children.Add(passwordBox);
        panel.Children.Add(customTarget);
        panel.Children.Add(nonEditableButton);
        window.UpdateLayout();

        // Preserve any host clipboard text around the test run.
        var hostHadText = Clipboard.ContainsText();
        var hostText = hostHadText ? Clipboard.GetText() : null;
        try
        {
            // 1. TextBox paste with restoreClipboard=true (default) updates Text, flushes LostFocus binding, and restores prior clipboard.
            Clipboard.SetText("prior-clipboard-1");
            paster.Paste(new ElementSelector { AutomationId = "PasterTextBox" }, "pasted-value", restoreClipboard: true);
            Assert.Equal("pasted-value", textBox.Text);
            Assert.Equal("pasted-value", vm.Text);
            Assert.Equal("prior-clipboard-1", Clipboard.GetText());

            // 2. TextBox paste with restoreClipboard=false leaves pasted text on the clipboard.
            textBox.SelectAll();
            Clipboard.SetText("prior-clipboard-2");
            paster.Paste(new ElementSelector { AutomationId = "PasterTextBox" }, "kept-on-clipboard", restoreClipboard: false);
            Assert.Equal("kept-on-clipboard", textBox.Text);
            Assert.Equal("kept-on-clipboard", Clipboard.GetText());

            // 3. PasswordBox paste writes Password and restores prior clipboard.
            Clipboard.SetText("prior-clipboard-3");
            paster.Paste(new ElementSelector { AutomationId = "PasterPasswordBox" }, "p4ss-pasted!", restoreClipboard: true);
            Assert.Equal("p4ss-pasted!", passwordBox.Password);
            Assert.Equal("prior-clipboard-3", Clipboard.GetText());

            // 4. Custom CommandBinding(ApplicationCommands.Paste) receives pasted text and restores clipboard.
            Clipboard.SetText("prior-clipboard-4");
            paster.Paste(new ElementSelector { AutomationId = "PasterCustomTarget" }, "custom-pasted", restoreClipboard: true);
            Assert.Equal("custom-pasted", customPasted);
            Assert.Equal("prior-clipboard-4", Clipboard.GetText());

            // 5. Non-editable control throws action.failed and restores clipboard.
            Clipboard.SetText("prior-clipboard-5");
            var nonEditableEx = Assert.Throws<ElementActionException>(() =>
                paster.Paste(new ElementSelector { AutomationId = "PasterNonEditableButton" }, "nope", restoreClipboard: true)
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, nonEditableEx.Code);
            Assert.Equal("prior-clipboard-5", Clipboard.GetText());

            // 6. Read-only TextBox throws action.failed without mutating text.
            var readOnlyEx = Assert.Throws<ElementActionException>(() =>
                paster.Paste(new ElementSelector { AutomationId = "PasterReadOnlyTextBox" }, "blocked", restoreClipboard: true)
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, readOnlyEx.Code);
            Assert.Equal("fixed", readOnlyTextBox.Text);
        }
        finally
        {
            panel.Children.Remove(textBox);
            panel.Children.Remove(readOnlyTextBox);
            panel.Children.Remove(passwordBox);
            panel.Children.Remove(customTarget);
            panel.Children.Remove(nonEditableButton);
            window.UpdateLayout();

            if (hostHadText && hostText is not null)
            {
                Clipboard.SetText(hostText);
            }
            else
            {
                Clipboard.Clear();
            }
        }
    }

    private sealed class PasteViewModel : INotifyPropertyChanged
    {
        private string _text = string.Empty;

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

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
