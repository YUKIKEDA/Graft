using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;

namespace SampleWpfApp.FlaUI.Tests;

internal sealed class FlaUIWorkbenchSession : IDisposable
{
    public FlaUIWorkbenchSession(global::FlaUI.Core.Application app, UIA3Automation automation, Window mainWindow)
    {
        App = app;
        Automation = automation;
        MainWindow = mainWindow;
    }

    public global::FlaUI.Core.Application App { get; }

    public UIA3Automation Automation { get; }

    public Window MainWindow { get; }

    public void Dispose()
    {
        try
        {
            if (!App.HasExited)
            {
                App.Close();
                if (!App.WaitWhileMainHandleIsMissing(TimeSpan.FromSeconds(2)) && !App.HasExited)
                {
                    App.Kill();
                }
            }
        }
        catch
        {
            try
            {
                App.Kill();
            }
            catch
            {
                // Best effort cleanup.
            }
        }
        finally
        {
            Automation.Dispose();
            App.Dispose();
        }
    }
}
