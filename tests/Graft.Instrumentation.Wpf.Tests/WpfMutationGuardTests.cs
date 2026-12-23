using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies that scroll and hover helpers do not permanently mutate application UI state.
/// </summary>
public sealed class WpfMutationGuardTests
{
    /// <summary>
    /// ToIdentity does not assign a synthetic AutomationId when the container has none.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a ListBoxItem with no AutomationId.
    ///
    /// Steps:
    /// - Call WpfElementScroller.ToIdentity on the container.
    ///
    /// Expected:
    /// - Returned identity has an empty AutomationId and AutomationProperties.GetAutomationId remains empty.
    /// </remarks>
    [StaFact]
    public void ToIdentity_WithoutAutomationId_DoesNotMutateContainer()
    {
        var item = new ListBoxItem { Content = "Row 0" };

        var identity = WpfElementScroller.ToIdentity(item);

        Assert.Equal(string.Empty, identity.AutomationId);
        Assert.Equal(string.Empty, AutomationProperties.GetAutomationId(item));
    }

    /// <summary>
    /// ToIdentity preserves an existing AutomationId without mutating the container.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a ListBoxItem with AutomationId "ListItem-40".
    ///
    /// Steps:
    /// - Call WpfElementScroller.ToIdentity on the container.
    ///
    /// Expected:
    /// - Returned identity has AutomationId "ListItem-40" and the attached property is unchanged.
    /// </remarks>
    [StaFact]
    public void ToIdentity_WithAutomationId_ReturnsExistingId()
    {
        var item = new ListBoxItem { Content = "Row 40" };
        AutomationProperties.SetAutomationId(item, "ListItem-40");

        var identity = WpfElementScroller.ToIdentity(item);

        Assert.Equal("ListItem-40", identity.AutomationId);
        Assert.Equal("ListItem-40", AutomationProperties.GetAutomationId(item));
    }

    /// <summary>
    /// OpenToolTipIfPresent leaves a string ToolTip value unchanged.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a Button whose ToolTip is the string "Save".
    ///
    /// Steps:
    /// - Call WpfInputInjection.OpenToolTipIfPresent.
    ///
    /// Expected:
    /// - Button.ToolTip remains the exact string "Save" rather than a wrapped ToolTip control.
    /// </remarks>
    [StaFact]
    public void OpenToolTipIfPresent_StringToolTip_DoesNotOverwriteToolTip()
    {
        var button = new Button { ToolTip = "Save" };

        WpfInputInjection.OpenToolTipIfPresent(button);

        Assert.Equal("Save", Assert.IsType<string>(button.ToolTip));
    }

    /// <summary>
    /// OpenToolTipIfPresent leaves a FrameworkElement ToolTip value unchanged.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a Button whose ToolTip is a TextBlock instance.
    ///
    /// Steps:
    /// - Call WpfInputInjection.OpenToolTipIfPresent.
    ///
    /// Expected:
    /// - Button.ToolTip remains the exact same TextBlock instance.
    /// </remarks>
    [StaFact]
    public void OpenToolTipIfPresent_FrameworkElementToolTip_DoesNotOverwriteToolTip()
    {
        var content = new TextBlock { Text = "Hint" };
        var button = new Button { ToolTip = content };

        WpfInputInjection.OpenToolTipIfPresent(button);

        Assert.Same(content, button.ToolTip);
    }

    /// <summary>
    /// OpenToolTipIfPresent preserves a ToolTip binding expression.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a Button with a one-way binding on ToolTipProperty.
    ///
    /// Steps:
    /// - Call WpfInputInjection.OpenToolTipIfPresent.
    ///
    /// Expected:
    /// - The BindingExpression remains attached and ToolTip retains the bound string.
    /// </remarks>
    [StaFact]
    public void OpenToolTipIfPresent_BoundToolTip_PreservesBinding()
    {
        var button = new Button { DataContext = new { Hint = "Bound hint" } };
        button.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Hint"));

        WpfInputInjection.OpenToolTipIfPresent(button);

        Assert.NotNull(BindingOperations.GetBindingExpression(button, FrameworkElement.ToolTipProperty));
        Assert.Equal("Bound hint", button.ToolTip);
    }

    /// <summary>
    /// OpenToolTipIfPresent opens an existing ToolTip instance without replacing it.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; a Button whose ToolTip is a closed ToolTip control.
    ///
    /// Steps:
    /// - Call WpfInputInjection.OpenToolTipIfPresent.
    ///
    /// Expected:
    /// - Button.ToolTip remains the same ToolTip instance and IsOpen becomes true.
    /// </remarks>
    [StaFact]
    public void OpenToolTipIfPresent_ToolTipControl_OpensWithoutReplacing()
    {
        var tip = new ToolTip { Content = "Tip", IsOpen = false };
        var button = new Button { ToolTip = tip };

        WpfInputInjection.OpenToolTipIfPresent(button);

        Assert.Same(tip, button.ToolTip);
        Assert.True(tip.IsOpen);
        tip.IsOpen = false;
    }
}
