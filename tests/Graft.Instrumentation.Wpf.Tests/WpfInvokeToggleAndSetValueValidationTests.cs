using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards <c>invoke</c> on toggle controls and <c>setValue</c> validation for <see cref="TextBox"/>, <see cref="PasswordBox"/>, <see cref="Slider"/>, and <see cref="DatePicker"/>.
/// </summary>
internal static class WpfInvokeToggleAndSetValueValidationTests
{
    /// <summary>
    /// Runs invoke-toggle and setValue validation checks on the single WPF <see cref="Application"/> owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="window">Shown window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;
        var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");
        var valueSetter = Agent.Backend?.ElementValueSetter ?? throw new InvalidOperationException("Element value setter was not registered.");

        ExerciseInvokeOnToggleControls(panel, window, invoker);
        ExerciseMaxLengthValidation(panel, window, valueSetter);
        ExerciseSliderValidation(panel, window, valueSetter);
        ExerciseDatePickerValidation(panel, window, valueSetter);
    }

    private static void ExerciseInvokeOnToggleControls(StackPanel panel, Window window, IElementInvoker invoker)
    {
        var checkBox = new CheckBox { Content = "InvokeCheck", IsChecked = false };
        AutomationProperties.SetAutomationId(checkBox, "InvokeCheckBox");

        var toggleButton = new ToggleButton { Content = "InvokeToggle", IsChecked = false };
        AutomationProperties.SetAutomationId(toggleButton, "InvokeToggleButton");

        var radioA = new RadioButton
        {
            Content = "A",
            GroupName = "InvokeRadioGroup",
            IsChecked = false,
        };
        AutomationProperties.SetAutomationId(radioA, "InvokeRadioA");

        panel.Children.Add(checkBox);
        panel.Children.Add(toggleButton);
        panel.Children.Add(radioA);
        window.UpdateLayout();

        invoker.Invoke(new ElementSelector { AutomationId = "InvokeCheckBox" });
        Assert.True(checkBox.IsChecked);

        invoker.Invoke(new ElementSelector { AutomationId = "InvokeToggleButton" });
        Assert.True(toggleButton.IsChecked);

        invoker.Invoke(new ElementSelector { AutomationId = "InvokeRadioA" });
        Assert.True(radioA.IsChecked);

        // Invoking an already-checked RadioButton keeps it selected.
        invoker.Invoke(new ElementSelector { AutomationId = "InvokeRadioA" });
        Assert.True(radioA.IsChecked);
    }

    private static void ExerciseMaxLengthValidation(StackPanel panel, Window window, IElementValueSetter valueSetter)
    {
        var textBox = new TextBox { MaxLength = 4 };
        AutomationProperties.SetAutomationId(textBox, "MaxLenTextBox");

        var passwordBox = new PasswordBox { MaxLength = 4 };
        AutomationProperties.SetAutomationId(passwordBox, "MaxLenPasswordBox");

        panel.Children.Add(textBox);
        panel.Children.Add(passwordBox);
        window.UpdateLayout();

        var textEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "MaxLenTextBox" }, "12345")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, textEx.Code);
        Assert.Equal(string.Empty, textBox.Text);

        valueSetter.SetValue(new ElementSelector { AutomationId = "MaxLenTextBox" }, "1234");
        Assert.Equal("1234", textBox.Text);

        var pwEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "MaxLenPasswordBox" }, "abcde")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, pwEx.Code);
        Assert.Equal(string.Empty, passwordBox.Password);

        valueSetter.SetValue(new ElementSelector { AutomationId = "MaxLenPasswordBox" }, "abcd");
        Assert.Equal("abcd", passwordBox.Password);
    }

    private static void ExerciseSliderValidation(StackPanel panel, Window window, IElementValueSetter valueSetter)
    {
        var freqSlider = new Slider
        {
            Minimum = 0,
            Maximum = 10,
            TickFrequency = 2.5,
            IsSnapToTickEnabled = true,
            Value = 0,
        };
        AutomationProperties.SetAutomationId(freqSlider, "FreqSlider");

        var ticksSlider = new Slider
        {
            Minimum = 0,
            Maximum = 10,
            Ticks = new DoubleCollection { 1, 3, 7 },
            IsSnapToTickEnabled = true,
            Value = 1,
        };
        AutomationProperties.SetAutomationId(ticksSlider, "TicksSlider");

        panel.Children.Add(freqSlider);
        panel.Children.Add(ticksSlider);
        window.UpdateLayout();

        var lowEx = Assert.Throws<ElementActionException>(() => valueSetter.SetValue(new ElementSelector { AutomationId = "FreqSlider" }, "-1"));
        Assert.Equal(GraftErrorCodes.ActionFailed, lowEx.Code);

        var highEx = Assert.Throws<ElementActionException>(() => valueSetter.SetValue(new ElementSelector { AutomationId = "FreqSlider" }, "11"));
        Assert.Equal(GraftErrorCodes.ActionFailed, highEx.Code);

        var offTickEx = Assert.Throws<ElementActionException>(() => valueSetter.SetValue(new ElementSelector { AutomationId = "FreqSlider" }, "3"));
        Assert.Equal(GraftErrorCodes.ActionFailed, offTickEx.Code);

        valueSetter.SetValue(new ElementSelector { AutomationId = "FreqSlider" }, "5");
        Assert.Equal(5, freqSlider.Value);

        var customOffTickEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "TicksSlider" }, "4")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, customOffTickEx.Code);

        valueSetter.SetValue(new ElementSelector { AutomationId = "TicksSlider" }, "7");
        Assert.Equal(7, ticksSlider.Value);

        valueSetter.SetValue(new ElementSelector { AutomationId = "TicksSlider" }, "0");
        Assert.Equal(0, ticksSlider.Value);

        valueSetter.SetValue(new ElementSelector { AutomationId = "TicksSlider" }, "10");
        Assert.Equal(10, ticksSlider.Value);
    }

    private static void ExerciseDatePickerValidation(StackPanel panel, Window window, IElementValueSetter valueSetter)
    {
        var datePicker = new DatePicker { DisplayDateStart = new DateTime(2025, 1, 10), DisplayDateEnd = new DateTime(2025, 1, 20) };
        datePicker.BlackoutDates.Add(new CalendarDateRange(new DateTime(2025, 1, 14), new DateTime(2025, 1, 15)));
        AutomationProperties.SetAutomationId(datePicker, "ValidatedDatePicker");

        panel.Children.Add(datePicker);
        window.UpdateLayout();

        var beforeEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "ValidatedDatePicker" }, "2025-01-09")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, beforeEx.Code);

        var afterEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "ValidatedDatePicker" }, "2025-01-21")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, afterEx.Code);

        var blackoutEx = Assert.Throws<ElementActionException>(() =>
            valueSetter.SetValue(new ElementSelector { AutomationId = "ValidatedDatePicker" }, "2025-01-14")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, blackoutEx.Code);

        valueSetter.SetValue(new ElementSelector { AutomationId = "ValidatedDatePicker" }, "2025-01-12");
        Assert.Equal(new DateTime(2025, 1, 12), datePicker.SelectedDate);
    }
}
