using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace SampleWpfApp.FlaUI.Tests;

internal static class FlaUIWorkbenchLaunch
{
    public static FlaUIWorkbenchSession Launch(string workspaceDir)
    {
        var exePath = ResolveExecutablePath();
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--workspace");
        startInfo.ArgumentList.Add(workspaceDir);

        var app = global::FlaUI.Core.Application.Launch(startInfo);
        var automation = new UIA3Automation();
        var main = WaitForWindowById(automation, "Main", TimeSpan.FromSeconds(30));
        return new FlaUIWorkbenchSession(app, automation, main);
    }

    public static Window WaitForWindowById(UIA3Automation automation, string automationId, TimeSpan timeout)
    {
        var window = Retry
            .WhileNull(
                () =>
                {
                    try
                    {
                        var desktop = automation.GetDesktop();
                        return desktop.FindFirstChild(cf => cf.ByAutomationId(automationId))?.AsWindow();
                    }
                    catch
                    {
                        return null;
                    }
                },
                timeout
            )
            .Result;

        return window ?? throw new TimeoutException($"Window with AutomationId '{automationId}' did not appear within {timeout}.");
    }

    public static void WaitForStatus(AutomationElement mainWindow, string expected, TimeSpan timeout)
    {
        var result = Retry.WhileFalse(
            () =>
            {
                try
                {
                    var el = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"));
                    return string.Equals(el?.Name, expected, StringComparison.Ordinal);
                }
                catch
                {
                    return false;
                }
            },
            timeout
        );

        if (!result.Success)
        {
            var actual = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"))?.Name ?? "<null>";
            throw new TimeoutException($"StatusText did not become '{expected}' within {timeout} (actual: '{actual}').");
        }
    }

    private static string ResolveExecutablePath()
    {
        var sampleAppsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var debugExe = Path.Combine(sampleAppsDir, "SampleWpfApp", "bin", "Debug", "net8.0-windows10.0.19041.0", "SampleWpfApp.exe");
        if (File.Exists(debugExe))
        {
            return debugExe;
        }

        var graftTestExe = Path.Combine(sampleAppsDir, "SampleWpfApp", "bin", "GraftTest", "net8.0-windows10.0.19041.0", "SampleWpfApp.exe");
        if (File.Exists(graftTestExe))
        {
            return graftTestExe;
        }

        throw new FileNotFoundException($"Could not locate SampleWpfApp.exe under '{sampleAppsDir}\\SampleWpfApp\\bin'.");
    }
}
