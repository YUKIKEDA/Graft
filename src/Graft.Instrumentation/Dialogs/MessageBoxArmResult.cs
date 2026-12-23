namespace Graft.Instrumentation.Dialogs;

#if GRAFT_TEST

/// <summary>
/// Validated result values supported by <see cref="MessageBoxArm"/>.
/// </summary>
/// <remarks>
/// Numeric values match <c>System.Windows.MessageBoxResult</c> without adding a WPF dependency to <c>Graft.Instrumentation</c>.
/// </remarks>
public enum MessageBoxArmResult
{
    /// <summary>Returns no button result.</summary>
    None = 0,

    /// <summary>Returns OK.</summary>
    OK = 1,

    /// <summary>Returns Cancel.</summary>
    Cancel = 2,

    /// <summary>Returns Yes.</summary>
    Yes = 6,

    /// <summary>Returns No.</summary>
    No = 7,
}

#endif
