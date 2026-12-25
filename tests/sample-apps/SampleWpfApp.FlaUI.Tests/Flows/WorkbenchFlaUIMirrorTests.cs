using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace SampleWpfApp.FlaUI.Tests.Flows;

/// <summary>
/// FlaUI (UIA3) mirror tests for SampleWpfApp Flows 1-5 where supported by UIA.
/// </summary>
/// <remarks>
/// Graft-only advantages not mirrored here:
/// - Deterministic TimeProvider / GraftClock control (Flow 6)
/// - WPF binding-error diagnostics capture (Flow 6)
/// - Zero-dialog-flake ArmOpenFile / ArmSaveFile / ArmOpenFolder / ArmMessageBox (Flows 1, 4)
/// - PasswordBox redaction & Timeline HTML viewer & YAML Scenario runner (Flows 4, 6)
/// - Self-healing selectors & in-process virtualized DataGrid cell R/W (Flows 1, 5, Contracts)
/// </remarks>
[Collection(SampleWpfUiCollection.Name)]
public sealed class WorkbenchFlaUIMirrorTests
{
    /// <summary>
    /// FlaUI mirror of core Flow 1/2/3 workbench operations supported over UIA3.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Built SampleWpfApp.exe under bin/Debug or bin/GraftTest
    ///
    /// Steps:
    /// - Launch SampleWpfApp with an isolated workspace directory
    /// - Click GenerateSmallButton and verify StatusText = Generated:48
    /// - Click AddRowButton and verify StatusText = RowAdded:49
    /// - Click TrainButton and verify StatusText = TrainingDone:Polynomial
    /// - Verify MetricsR2Text updates with a numeric R2 score
    ///
    /// Expected:
    /// - UIA3 invokes controls and observes expected StatusText and MetricsR2Text transitions
    /// </remarks>
    [Fact]
    public void Workbench_CoreGenerateAddAndTrain_WorksViaFlaUI()
    {
        var workspace = Path.Combine(Path.GetTempPath(), $"graft-flaui-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspace);

        try
        {
            StaRunner.Run(() =>
            {
                using var session = FlaUIWorkbenchLaunch.Launch(workspace);
                var main = session.MainWindow;

                ClickButton(main, "GenerateSmallButton");
                FlaUIWorkbenchLaunch.WaitForStatus(main, "Generated:48", TimeSpan.FromSeconds(15));

                ClickButton(main, "AddRowButton");
                FlaUIWorkbenchLaunch.WaitForStatus(main, "RowAdded:49", TimeSpan.FromSeconds(15));

                ClickButton(main, "TrainButton");
                FlaUIWorkbenchLaunch.WaitForStatus(main, "TrainingDone:Polynomial", TimeSpan.FromSeconds(30));

                var r2 = Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("MetricsR2Text")), TimeSpan.FromSeconds(10)).Result;
                Assert.NotNull(r2);
                Assert.Contains("0.", r2!.Name, StringComparison.Ordinal);
            });
        }
        finally
        {
            try
            {
                if (Directory.Exists(workspace))
                {
                    Directory.Delete(workspace, recursive: true);
                }
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    private static void ClickButton(AutomationElement root, string automationId)
    {
        var button = Retry.WhileNull(() => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)), TimeSpan.FromSeconds(15)).Result;
        Assert.NotNull(button);
        var btn = button!.AsButton();
        if (btn.Patterns.Invoke.IsSupported)
        {
            btn.Invoke();
        }
        else
        {
            btn.Click();
        }
    }
}
