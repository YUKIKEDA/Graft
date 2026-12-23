using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards binding source updates and ContextIdle flushing in <see cref="WpfElementValueSetter"/>.
/// </summary>
internal static class WpfElementValueSetterTests
{
    /// <summary>
    /// Runs value-setter flush checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var panel = (StackPanel)window.Content;
        var setter = Agent.Backend?.ElementValueSetter ?? throw new InvalidOperationException("Element value setter was not registered.");

        var vm = new BindingViewModel();
        var otherTextBox = new TextBox { Text = "other" };
        AutomationProperties.SetAutomationId(otherTextBox, "ValueSetterOtherTextBox");

        var boundTextBox = new TextBox();
        AutomationProperties.SetAutomationId(boundTextBox, "ValueSetterBoundTextBox");
        boundTextBox.SetBinding(
            TextBox.TextProperty,
            new Binding(nameof(BindingViewModel.Text))
            {
                Source = vm,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            }
        );

        var passwordBox = new PasswordBox();
        AutomationProperties.SetAutomationId(passwordBox, "ValueSetterPasswordBox");

        var richTextBox = new RichTextBox();
        AutomationProperties.SetAutomationId(richTextBox, "ValueSetterRichTextBox");

        var editableComboBox = new ComboBox { IsEditable = true };
        AutomationProperties.SetAutomationId(editableComboBox, "ValueSetterEditableComboBox");
        editableComboBox.SetBinding(
            ComboBox.TextProperty,
            new Binding(nameof(BindingViewModel.ComboText))
            {
                Source = vm,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            }
        );

        panel.Children.Add(otherTextBox);
        panel.Children.Add(boundTextBox);
        panel.Children.Add(passwordBox);
        panel.Children.Add(richTextBox);
        panel.Children.Add(editableComboBox);
        window.UpdateLayout();

        otherTextBox.Focus();
        Assert.False(boundTextBox.IsFocused);
        Assert.False(editableComboBox.IsFocused);

        var textBoxIdleFlushed = false;
        _ = window.Dispatcher.BeginInvoke(() => textBoxIdleFlushed = true, DispatcherPriority.ContextIdle);
        setter.SetValue(new ElementSelector { AutomationId = "ValueSetterBoundTextBox" }, "flushed-text");
        Assert.Equal("flushed-text", boundTextBox.Text);
        Assert.Equal("flushed-text", vm.Text);
        Assert.True(textBoxIdleFlushed, "Expected TextBox SetValue to flush DispatcherPriority.ContextIdle.");
        Assert.False(boundTextBox.IsFocused);

        var passwordIdleFlushed = false;
        _ = window.Dispatcher.BeginInvoke(() => passwordIdleFlushed = true, DispatcherPriority.ContextIdle);
        setter.SetValue(new ElementSelector { AutomationId = "ValueSetterPasswordBox" }, "secret");
        Assert.Equal("secret", passwordBox.Password);
        Assert.True(passwordIdleFlushed, "Expected PasswordBox SetValue to flush DispatcherPriority.ContextIdle.");

        var richTextIdleFlushed = false;
        _ = window.Dispatcher.BeginInvoke(() => richTextIdleFlushed = true, DispatcherPriority.ContextIdle);
        setter.SetValue(new ElementSelector { AutomationId = "ValueSetterRichTextBox" }, "rich-flushed");
        var richText = new TextRange(richTextBox.Document.ContentStart, richTextBox.Document.ContentEnd).Text.TrimEnd('\r', '\n');
        Assert.Equal("rich-flushed", richText);
        Assert.True(richTextIdleFlushed, "Expected RichTextBox SetValue to flush DispatcherPriority.ContextIdle.");

        var comboIdleFlushed = false;
        _ = window.Dispatcher.BeginInvoke(() => comboIdleFlushed = true, DispatcherPriority.ContextIdle);
        setter.SetValue(new ElementSelector { AutomationId = "ValueSetterEditableComboBox" }, "combo-flushed");
        Assert.Equal("combo-flushed", editableComboBox.Text);
        Assert.Equal("combo-flushed", vm.ComboText);
        Assert.True(comboIdleFlushed, "Expected editable ComboBox SetValue to flush DispatcherPriority.ContextIdle.");
        Assert.False(editableComboBox.IsFocused);

        var stop = false;
        void Flood()
        {
            if (!stop)
            {
                _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Flood));
            }
        }

        _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Flood));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            setter.SetValue(new ElementSelector { AutomationId = "ValueSetterBoundTextBox" }, "bounded");
        }
        finally
        {
            stop = true;
        }

        sw.Stop();
        Assert.Equal("bounded", boundTextBox.Text);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Expected bounded SetValue idle wait, took {sw.Elapsed}.");
    }

    private sealed class BindingViewModel : INotifyPropertyChanged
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
