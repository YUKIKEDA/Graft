using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Sets WPF element values on the UI dispatcher (TextBox / Slider native first).
/// </summary>
internal sealed class WpfElementValueSetter : IElementValueSetter
{
    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfElementValueSetter"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfElementValueSetter(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void SetValue(ElementSelector selector, string value)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(value);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot setValue.");
        }

        if (dispatcher.CheckAccess())
        {
            SetValueOnUiThread(selector, value);
            return;
        }

        dispatcher.InvokeWithTimeout(() => SetValueOnUiThread(selector, value));
    }

    private void SetValueOnUiThread(ElementSelector selector, string value)
    {
        var (element, automationId) = WpfElementResolve.ResolveActionable(_resolver, selector);

        if (WpfControlActions.TrySetValue(element, value))
        {
            return;
        }

        // Native replace first (project.md Q51 / Q114 / Q135).
        if (element is TextBox textBox)
        {
            if (textBox.IsReadOnly)
            {
                throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{automationId}' is read-only.");
            }

            ValidateMaxLength(textBox.MaxLength, value, automationId);
            textBox.Text = value;
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            textBox.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            return;
        }

        if (element is PasswordBox passwordBox)
        {
            ValidateMaxLength(passwordBox.MaxLength, value, automationId);
            passwordBox.Password = value;
            passwordBox.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
            return;
        }

        if (element is RichTextBox richTextBox)
        {
            if (richTextBox.IsReadOnly)
            {
                throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{automationId}' is read-only.");
            }

            SetRichTextPlain(richTextBox, value);
            return;
        }

        if (element is Slider slider)
        {
            SetSliderValue(slider, value, automationId);
            return;
        }

        if (element is DatePicker datePicker)
        {
            SetDatePickerValue(datePicker, value, automationId);
            return;
        }

        if (TrySetValueViaAutomationPeer(element, value, automationId))
        {
            return;
        }

        // Clear + SendInput type (project.md Q51).
        WpfInputInjection.FocusAndType(element, value, clearFirst: true);
    }

    private static void SetRichTextPlain(RichTextBox richTextBox, string value)
    {
        richTextBox.Document.Blocks.Clear();
        richTextBox.Document.Blocks.Add(new Paragraph(new Run(value)));
        richTextBox.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static void ValidateMaxLength(int maxLength, string value, string automationId)
    {
        if (maxLength > 0 && value.Length > maxLength)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for '{automationId}' exceeds MaxLength {maxLength} (got length {value.Length})."
            );
        }
    }

    private static void SetSliderValue(Slider slider, string value, string automationId)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for Slider '{automationId}' requires an invariant-culture number (got '{value}')."
            );
        }

        if (double.IsNaN(parsed) || double.IsInfinity(parsed))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for Slider '{automationId}' rejected non-finite value '{value}'."
            );
        }

        if (parsed < slider.Minimum || parsed > slider.Maximum)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for Slider '{automationId}' value {parsed.ToString(CultureInfo.InvariantCulture)} is outside [{slider.Minimum.ToString(CultureInfo.InvariantCulture)}, {slider.Maximum.ToString(CultureInfo.InvariantCulture)}]."
            );
        }

        if (slider.IsSnapToTickEnabled && !IsOnSliderTick(slider, parsed))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for Slider '{automationId}' value {parsed.ToString(CultureInfo.InvariantCulture)} does not align with configured ticks."
            );
        }

        slider.Value = parsed;
        slider.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static bool IsOnSliderTick(Slider slider, double value)
    {
        if (slider.Ticks is { Count: > 0 } ticks)
        {
            foreach (var tick in ticks)
            {
                var tickTolerance = Math.Max(1e-9, Math.Abs(tick) * 1e-9);
                if (Math.Abs(value - tick) <= tickTolerance)
                {
                    return true;
                }
            }

            return false;
        }

        if (slider.TickFrequency <= 0)
        {
            return true;
        }

        var tolerance = Math.Max(1e-9, slider.TickFrequency * 1e-6);
        if (Math.Abs(value - slider.Maximum) <= tolerance)
        {
            return true;
        }

        var steps = Math.Round((value - slider.Minimum) / slider.TickFrequency);
        var snapped = slider.Minimum + (steps * slider.TickFrequency);
        return Math.Abs(value - snapped) <= tolerance;
    }

    private static void SetDatePickerValue(DatePicker datePicker, string value, string automationId)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for DatePicker '{automationId}' requires yyyy-MM-dd (got '{value}')."
            );
        }

        var date = parsed.Date;
        if (datePicker.DisplayDateStart is DateTime start && date < start.Date)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for DatePicker '{automationId}' date '{value}' is before DisplayDateStart '{start:yyyy-MM-dd}'."
            );
        }

        if (datePicker.DisplayDateEnd is DateTime end && date > end.Date)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for DatePicker '{automationId}' date '{value}' is after DisplayDateEnd '{end:yyyy-MM-dd}'."
            );
        }

        if (datePicker.BlackoutDates.Contains(date))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for DatePicker '{automationId}' rejected blackout date '{value}'."
            );
        }

        try
        {
            datePicker.SelectedDate = date;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"setValue for DatePicker '{automationId}' rejected date '{value}': {ex.Message}"
            );
        }

        datePicker.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static bool TrySetValueViaAutomationPeer(FrameworkElement element, string value, string automationId)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element);
        if (peer is null && element is UIElement uiElement)
        {
            peer = UIElementAutomationPeer.CreatePeerForElement(uiElement);
        }

        if (peer?.GetPattern(PatternInterface.Value) is not IValueProvider valueProvider)
        {
            return false;
        }

        if (valueProvider.IsReadOnly)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{automationId}' ValuePattern is read-only.");
        }

        valueProvider.SetValue(value);
        if (element is ComboBox { IsEditable: true } comboBox)
        {
            comboBox.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
        }

        element.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
        return true;
    }
}
