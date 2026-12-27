using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Docs;
using Graft.Docs.Skia;
using Graft.Instrumentation;
using Graft.Instrumentation.Wpf;
using ExitEventArgs = System.Windows.ExitEventArgs;
using StartupEventArgs = System.Windows.StartupEventArgs;

namespace Graft.Guide.Tests.Snippets;

/// <summary>
/// Compiled C# snippets embedded in the Tutorial documentation pages.
/// </summary>
internal static class TutorialSnippets
{
    /// <summary>
    /// Launches the app under test, enters a name, clicks the greeting button, and asserts the greeting and binding diagnostics.
    /// </summary>
    /// <param name="appPath">Path to the app under test project or executable.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task FirstAppTestAsync(string appPath)
    {
        // <snippet:first-app-test>
        await using var app = await Application.LaunchAsync(
            new LaunchOptions
            {
                AppPath = appPath,
                Configuration = LaunchOptions.DefaultConfiguration,
                Timeout = TimeSpan.FromSeconds(60),
            }
        );

        await app.GetByAutomationId("NameInput").SetValueAsync("Ada");
        await app.GetByAutomationId("GreetButton").InvokeAsync();
        await app.GetByAutomationId("GreetingText").ExpectNameAsync("Hello, Ada");
        await app.ExpectNoBindingErrorsAsync();

        // </snippet:first-app-test>
    }

    /// <summary>
    /// Catches a <see cref="GraftException"/> and prints the stable error code and serialized failure report.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task FirstAppFailureReportAsync(GraftSession app)
    {
        // <snippet:first-app-failure-report>
        try
        {
            await app.GetByAutomationId("GreetingText").ExpectNameAsync("Unexpected");
        }
        catch (GraftException ex)
        {
            Console.WriteLine($"Error code: {ex.Code}");
            if (ex.Report is not null)
            {
                Console.WriteLine(FailureReportJson.Serialize(ex.Report));
            }
        }

        // </snippet:first-app-failure-report>
    }

    /// <summary>
    /// Arms save and multi-select open file dialog seams, triggers them without blocking, and confirms consumption.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <param name="exportPath">Target path returned by the save file dialog seam.</param>
    /// <param name="firstCsvPath">First file path returned by the open file dialog seam.</param>
    /// <param name="secondCsvPath">Second file path returned by the open file dialog seam.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DialogOpenSaveArmsAsync(GraftSession app, string exportPath, string firstCsvPath, string secondCsvPath)
    {
        // <snippet:dialog-open-save-arms>
        await app.ArmSaveFileCancelAsync();
        await app.GetByAutomationId("ExportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.GetByAutomationId("StatusText").ExpectNameAsync("ExportCancelled");
        await app.ExpectDialogConsumedAsync();

        await app.ArmSaveFileAsync(exportPath);
        await app.GetByAutomationId("ExportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.GetByAutomationId("StatusText").ExpectNameAsync($"ExportDone:{exportPath}");

        await app.ArmOpenFileAsync([firstCsvPath, secondCsvPath]);
        await app.GetByAutomationId("ImportCsvButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.ExpectDialogConsumedAsync();

        // </snippet:dialog-open-save-arms>
    }

    /// <summary>
    /// Arms folder picker and message box seams and reads the captured message box payload.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <param name="workspacePath">Folder path returned by the open folder dialog seam.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DialogFolderAndMessageBoxAsync(GraftSession app, string workspacePath)
    {
        // <snippet:dialog-folder-and-messagebox>
        await app.ArmOpenFolderAsync(workspacePath);
        await app.GetByAutomationId("SelectWorkspaceButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.ExpectDialogConsumedAsync();

        await app.ArmMessageBoxAsync("No");
        await app.GetByAutomationId("ClearDatasetButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        var captured = await app.GetLastMessageBoxAsync();
        Console.WriteLine($"{captured?.Caption}: {captured?.Text}");
        await app.GetByAutomationId("StatusText").ExpectNameAsync("ClearCancelled");
        await app.ExpectDialogConsumedAsync();

        // </snippet:dialog-folder-and-messagebox>
    }

    /// <summary>
    /// Opens a modal settings window, edits and saves it, waits for it to close, and switches back to the main window.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task WindowModalSwitchAsync(GraftSession app)
    {
        // <snippet:window-modal-switch>
        var settings = await app.GetByAutomationId("OpenSettingsButton").InvokeOpeningWindowAsync();
        await app.GetByAutomationId("DisplayNameBox").SetValueAsync("Release Check");
        await app.GetByAutomationId("SettingsSaveButton").InvokeAsync();
        await app.WaitForWindowClosedAsync(automationId: settings?.AutomationId ?? "SettingsWindow");

        var windows = await app.ListWindowsAsync();
        await app.SwitchToWindowAsync(windows.Windows[0].WindowId);
        await app.GetByAutomationId("StatusText").ExpectNameAsync("SettingsSaved");

        // </snippet:window-modal-switch>
    }

    /// <summary>
    /// Reads, edits, verifies, selects, sorts, adds, and deletes rows in a virtualized <c>DataGrid</c>.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DataGridVirtualizedCrudAsync(GraftSession app)
    {
        // <snippet:datagrid-virtualized-crud>
        var grid = app.GetByAutomationId("DatasetGrid");
        var targetRow = new DataGridRowCondition("Label", "Sample-0005");

        var before = await grid.GetCellTextAsync(targetRow, "Label");
        await grid.SetCellValueAsync(targetRow, "Notes", "Reviewed");
        await grid.ExpectCellTextAsync(targetRow, "Notes", "Reviewed");
        await grid.SelectCellAsync(targetRow, "Label");
        await grid.SelectRowAsync("Label", "Sample-0005");

        await grid.ClickColumnHeaderAsync("Id");
        await grid.AddRowAsync();
        await grid.SelectManyAsync([0, 1]);
        await grid.DeleteSelectedRowsAsync();
        Console.WriteLine($"Original label: {before}");

        // </snippet:datagrid-virtualized-crud>
    }

    /// <summary>
    /// Parses a Scenario JSON file and executes it with structured result output and an extra environment variable.
    /// </summary>
    /// <param name="scenarioPath">Path to the scenario JSON file.</param>
    /// <param name="appPath">Path to the app under test project or executable.</param>
    /// <param name="resultPath">Destination path for the serialized scenario run result.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task ScenarioRunWithResultAsync(string scenarioPath, string appPath, string resultPath)
    {
        // <snippet:scenario-run-with-result>
        var scenario = ScenarioJson.ParseFile(scenarioPath);
        var result = await ScenarioRunner.RunWithResultAsync(
            scenario,
            new ScenarioRunOptions
            {
                AppPath = appPath,
                ResultOutputPath = resultPath,
                Environment = new Dictionary<string, string> { ["SAMPLE_MODE"] = "tutorial" },
            }
        );

        Console.WriteLine($"Status: {result.Status} ({result.PassedSteps}/{result.TotalSteps} passed)");
        result.ThrowIfFailed();

        // </snippet:scenario-run-with-result>
    }

    /// <summary>
    /// Reads and deserializes a saved <c>v: 1</c> scenario run result JSON file.
    /// </summary>
    /// <param name="resultPath">Path to the saved scenario run result JSON file.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task ScenarioReadResultAsync(string resultPath)
    {
        // <snippet:scenario-read-result>
        var json = await File.ReadAllTextAsync(resultPath);
        var loaded = ScenarioRunResultJson.Deserialize(json);
        foreach (var step in loaded.Steps)
        {
            Console.WriteLine($"{step.Action}: {step.Status} ({step.DurationMs:0.#} ms)");
        }

        // </snippet:scenario-read-result>
    }

    /// <summary>
    /// Captures an annotated screenshot and writes the base PNG, SVG 2.0 overlay, and sidecar JSON.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <param name="rawPngPath">Destination path for the unannotated PNG image.</param>
    /// <param name="svgPath">Destination path for the SVG overlay.</param>
    /// <param name="sidecarPath">Destination path for the <c>.graft.json</c> sidecar file.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DocsCaptureSvgAndSidecarAsync(GraftSession app, string rawPngPath, string svgPath, string sidecarPath)
    {
        // <snippet:docs-capture-svg-and-sidecar>
        var annotated = await app.CaptureAnnotatedScreenshotAsync(shot =>
            shot.WithImagePath("workbench.png")
                .WithBackground("theme")
                .WithCanvasPadding(24, "#F1F5F9")
                .Highlight("AddRowButton", spotlight: true)
                .NumberedStep("AddRowButton", step: 1)
                .Callout("DatasetGrid", "Rows appear here", CalloutPlacement.Top, CalloutStyle.Leader)
                .Arrow("AddRowButton", "DatasetGrid", "Adds a row")
        );

        await annotated.Screenshot.SaveAsync(rawPngPath);
        await annotated.SaveSvgAsync(svgPath, embedPng: false, sidecarPath: sidecarPath, version: SvgVersion.Svg20);

        // </snippet:docs-capture-svg-and-sidecar>
    }

    /// <summary>
    /// Captures an annotated screenshot cropped to annotations, applies destructive solid redaction, and writes a baked PNG.
    /// </summary>
    /// <param name="app">Active Graft session.</param>
    /// <param name="bakedPngPath">Destination path for the baked PNG image.</param>
    /// <param name="sidecarPath">Destination path for the <c>.graft.json</c> sidecar file.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DocsCaptureBakedPngRedactionAsync(GraftSession app, string bakedPngPath, string sidecarPath)
    {
        // <snippet:docs-capture-baked-png-redaction>
        var highlight = new HighlightOptions(Spotlight: false, BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 2);
        var annotated = await app.CaptureAnnotatedScreenshotAsync(shot =>
            shot.WithImagePath("settings-redacted.png")
                .WithBackground("theme")
                .WithCropToAnnotations(paddingPx: 24)
                .Highlight("SettingsSaveButton", highlight)
                .Redact("SettingsApiTokenBox", RedactionMode.Solid)
                .Callout("SettingsSaveButton", "Saves settings", CalloutPlacement.Top, CalloutStyle.Tag)
        );

        var renderer = new SkiaAnnotationRenderer();
        await annotated.SaveBakedPngAsync(renderer, bakedPngPath, sidecarPath);

        // </snippet:docs-capture-baked-png-redaction>
    }

    /// <summary>
    /// Runs a declarative Scenario JSON file with <see cref="DocsScenarioAnnotationWriter"/> and <see cref="SkiaAnnotationRenderer"/>.
    /// </summary>
    /// <param name="scenarioPath">Path to the scenario JSON file.</param>
    /// <param name="appPath">Path to the app under test project or executable.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task DocsScenarioWriterAsync(string scenarioPath, string appPath)
    {
        // <snippet:docs-scenario-writer>
        var writer = new DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer());
        var scenario = ScenarioJson.ParseFile(scenarioPath);
        await ScenarioRunner.RunAsync(scenario, new ScenarioRunOptions { AppPath = appPath, AnnotationWriter = writer });

        // </snippet:docs-scenario-writer>
    }

    /// <summary>
    /// Minimal WPF application subclass demonstrating startup and exit hooks guarded by <c>GRAFT_TEST</c>.
    /// </summary>
    private sealed class SampleApp : System.Windows.Application
    {
        // <snippet:first-app-startup>
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

#if GRAFT_TEST
            WpfGraft.Use();
            Agent.Start();
#endif
        }

        protected override void OnExit(ExitEventArgs e)
        {
#if GRAFT_TEST
            Agent.Stop();
#endif
            base.OnExit(e);
        }

        // </snippet:first-app-startup>
    }
}
