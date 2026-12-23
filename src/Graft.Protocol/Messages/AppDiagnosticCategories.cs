namespace Graft.Protocol.Messages;

/// <summary>
/// Wire category names for <see cref="AppDiagnosticEntry"/>.
/// </summary>
public static class AppDiagnosticCategories
{
    /// <summary>
    /// WPF data-binding error emitted via <c>PresentationTraceSources.DataBindingSource</c>.
    /// </summary>
    public const string Binding = "binding";

    /// <summary>
    /// Unhandled exception observed on the WPF UI dispatcher.
    /// </summary>
    public const string DispatcherException = "dispatcherException";

    /// <summary>
    /// Unhandled exception observed on the application domain.
    /// </summary>
    public const string UnhandledException = "unhandledException";
}
