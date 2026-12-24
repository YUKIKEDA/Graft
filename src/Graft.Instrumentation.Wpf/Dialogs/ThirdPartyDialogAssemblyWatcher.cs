using System.Reflection;

namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Subscribes once to <see cref="AppDomain.AssemblyLoad"/> and dispatches non-dynamic assemblies
/// to optional third-party dialog patchers without causing nested assembly loads.
/// </summary>
internal static class ThirdPartyDialogAssemblyWatcher
{
    private static readonly object Gate = new();
    private static bool _subscribed;

    /// <summary>
    /// Subscribes to future assembly loads once per process.
    /// </summary>
    public static void EnsureSubscribed()
    {
        lock (Gate)
        {
            if (_subscribed)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            _subscribed = true;
        }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
    {
        var assembly = args.LoadedAssembly;
        if (assembly.IsDynamic)
        {
            return;
        }

        CommonFileDialogPatch.TryPatchAssembly(assembly);
        WinFormsDialogPatch.TryPatchAssembly(assembly);
    }
}
