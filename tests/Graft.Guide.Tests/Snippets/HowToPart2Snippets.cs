using System.Windows.Controls;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Instrumentation;
using Graft.Instrumentation.Wpf;
using Graft.Protocol.Messages;
using Graft.TestUtilities;

namespace Graft.Guide.Tests.Snippets;

/// <summary>
/// Compiled C# snippets embedded in How-to guides 6 through 10.
/// </summary>
internal static class HowToPart2Snippets
{
    /// <summary>
    /// Demonstrates injecting <see cref="GraftClock.Current"/> in app code.
    /// </summary>
    /// <returns>The timestamp read from the registered clock.</returns>
    public static DateTimeOffset ClockAppUsage()
    {
        // <snippet:clock-app-usage>
        TimeProvider clock = GraftClock.Current;
        DateTimeOffset createdUtc = clock.GetUtcNow();
        using ITimer timer = clock.CreateTimer(_ => { }, state: null, dueTime: TimeSpan.FromMinutes(5), period: Timeout.InfiniteTimeSpan);
        return createdUtc;

        // </snippet:clock-app-usage>
    }

    /// <summary>
    /// Demonstrates controlling virtual time through <see cref="GraftSession"/>.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task ClockControlAsync(GraftSession session)
    {
        // <snippet:clock-control>
        var start = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
        await session.SetFixedTimeAsync(start);

        await session.GetByAutomationId("StartTimerButton").InvokeAsync();
        await session.AdvanceTimeAsync(TimeSpan.FromSeconds(30));
        await session.GetByAutomationId("StatusText").ExpectNameAsync("Elapsed: 30s");

        await session.ResetClockAsync();

        // </snippet:clock-control>
    }

    /// <summary>
    /// Demonstrates session-level and per-query <see cref="WaitOptions"/> configuration.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task WaitOptionsSessionAsync(GraftSession session)
    {
        // <snippet:wait-options-session>
        session.WaitOptions = new WaitOptions
        {
            ActionTimeout = TimeSpan.FromSeconds(5),
            ExpectTimeout = TimeSpan.FromSeconds(15),
            PollInterval = TimeSpan.FromMilliseconds(50),
            RequireStable = true,
            RequireUnoccluded = true,
            StableFrames = 3,
            StabilitySampleInterval = TimeSpan.FromMilliseconds(16),
            StabilityTolerance = 0.01,
        };

        var slowQuery = session.GetByAutomationId("ReportButton").WithTimeout(TimeSpan.FromSeconds(30));
        await slowQuery.InvokeAsync();

        var fastOptions = new WaitOptions { ActionTimeout = TimeSpan.FromSeconds(2), ExpectTimeout = TimeSpan.FromSeconds(2) };
        await session.GetByAutomationId("QuickBadge").WithWaitOptions(fastOptions).ExpectVisibleAsync(true);

        // </snippet:wait-options-session>
    }

    /// <summary>
    /// Demonstrates waiting for an element to stop moving and become unoccluded.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task WaitForStableAsync(GraftSession session)
    {
        // <snippet:wait-for-stable>
        await session
            .GetByAutomationId("SlidingSaveButton")
            .WaitForStableAsync(
                stableFrames: 4,
                sampleInterval: TimeSpan.FromMilliseconds(20),
                checkOcclusion: true,
                tolerance: 0.05,
                timeout: TimeSpan.FromSeconds(5)
            );
        await session.GetByAutomationId("SlidingSaveButton").InvokeAsync();

        // </snippet:wait-for-stable>
    }

    /// <summary>
    /// Demonstrates capturing a transient element and waiting for it to disappear.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task WaitForTransientAsync(GraftSession session)
    {
        // <snippet:wait-for-transient>
        TreeNode toast = await session
            .GetByAutomationId("ToastBanner")
            .WaitForTransientAsync(
                new TransientWaitOptions
                {
                    Appear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(5), PollInterval = TimeSpan.FromMilliseconds(25) },
                    Disappear = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(10), PollInterval = TimeSpan.FromMilliseconds(50) },
                    ExpectDisappear = true,
                    Predicate = node => node.Name.Contains("Saved", StringComparison.Ordinal),
                }
            );
        Assert.Contains("Saved", toast.Name, StringComparison.Ordinal);

        // </snippet:wait-for-transient>
    }

    /// <summary>
    /// Demonstrates grouping operations with <see cref="GraftSession.StepAsync(string, string?, Func{Task})"/>
    /// and <see cref="GraftSession.BeginStep(string)"/>.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task StructuredStepsAsync(GraftSession session)
    {
        // <snippet:structured-steps>
        await session.StepAsync(
            "Sign in",
            "Enters credentials and submits the form.",
            async () =>
            {
                await session.GetByAutomationId("UserBox").SetValueAsync("alice");
                await session.GetByAutomationId("SignInButton").InvokeAsync();
            }
        );

        using var verifyStep = session.BeginStep("Verify greeting");
        try
        {
            string greeting = await session.GetByAutomationId("GreetingText").GetTextAsync();
            Assert.Equal("Welcome, alice", greeting);
        }
        catch
        {
            verifyStep.MarkFailed();
            throw;
        }

        // </snippet:structured-steps>
    }

    /// <summary>
    /// Demonstrates collecting multiple <see cref="GraftException"/> failures with <see cref="GraftSession.SoftAssert"/>.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task SoftAssertAsync(GraftSession session)
    {
        // <snippet:soft-assert>
        await using var soft = session.SoftAssert();
        await soft.Check(session.GetByAutomationId("TitleText").ExpectNameAsync("Dashboard"));
        await soft.Check(session.GetByAutomationId("SaveButton").ExpectEnabledAsync(true));
        await soft.Check(session.GetByAutomationId("StatusText").ExpectVisibleAsync(true));

        // </snippet:soft-assert>
    }

    /// <summary>
    /// Demonstrates inspecting and serializing a <see cref="FailureReport"/>.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <param name="outputDir">Directory where the serialized report is written.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task FailureReportInspectAsync(GraftSession session, string outputDir)
    {
        // <snippet:failure-report-inspect>
        try
        {
            await session.GetByAutomationId("MissingButton").InvokeAsync();
        }
        catch (GraftException ex) when (ex.Report is { } report)
        {
            string json = FailureReportJson.Serialize(report);
            await File.WriteAllTextAsync(Path.Combine(outputDir, "failure-report.json"), json);
            string? screenshotPath = report.ScreenshotPath;
            int candidateCount = report.HealingCandidates?.Count ?? 0;
            int addedNodes = report.TreeDiff?.Added.Count ?? 0;
            int diagnosticCount = report.AppDiagnostics?.Count ?? 0;
            Console.WriteLine(
                $"Step={report.Step} Screenshot={screenshotPath} Candidates={candidateCount} Added={addedNodes} Diagnostics={diagnosticCount}"
            );
        }

        // </snippet:failure-report-inspect>
    }

    /// <summary>
    /// Demonstrates disabling optional failure report attachments.
    /// </summary>
    /// <param name="session">Active test session.</param>
    public static void FailureReportToggles(GraftSession session)
    {
        // <snippet:failure-report-toggles>
        session.IncludeTreeDiff = false;
        session.IncludeAppDiagnostics = false;

        // </snippet:failure-report-toggles>
    }

    /// <summary>
    /// Demonstrates clearing, inspecting, and asserting application-side runtime diagnostics.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task AppDiagnosticsAsync(GraftSession session)
    {
        // <snippet:app-diagnostics>
        await session.ClearDiagnosticsAsync();
        await session.GetByAutomationId("LoadOrdersButton").InvokeAsync();

        GetDiagnosticsResult diagnostics = await session.GetDiagnosticsAsync();
        int bindingErrors = diagnostics.Entries.Count(entry =>
            string.Equals(entry.Category, AppDiagnosticCategories.Binding, StringComparison.Ordinal)
        );
        Console.WriteLine($"Binding errors observed: {bindingErrors}");

        await session.ExpectNoBindingErrorsAsync();
        await session.ExpectNoUnhandledExceptionsAsync();

        // </snippet:app-diagnostics>
    }

    /// <summary>
    /// Demonstrates recording a failure-retained timeline with auto-highlighting and manual highlights.
    /// </summary>
    /// <param name="appPath">Path to the app under test project or executable.</param>
    /// <param name="timelineDir">Directory for timeline output artifacts.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task TimelineRecordingAsync(string appPath, string timelineDir)
    {
        // <snippet:timeline-recording>
        await using var session = await Application.LaunchAsync(
            new LaunchOptions
            {
                AppPath = appPath,
                Configuration = LaunchOptions.DefaultConfiguration,
                Timeline = new TimelineOptions
                {
                    OutputDirectory = timelineDir,
                    Retention = TimelineRetention.OnFailure,
                    FrameDelayMilliseconds = 600,
                    MaxFrames = 300,
                    AutoHighlight = true,
                    HighlightDurationMs = 500,
                },
            }
        );

        await session.GetByAutomationId("SubmitButton").HighlightAsync(durationMs: 800, label: "Primary action", color: "#FF3B30");
        await session.GetByAutomationId("SubmitButton").InvokeAsync();
        await session.ClearHighlightAsync();

        string? indexPath = session.SaveTimeline();
        Console.WriteLine($"Timeline index: {indexPath ?? "discarded"}");

        // </snippet:timeline-recording>
    }

    /// <summary>
    /// Demonstrates screenshot comparison against a PNG baseline with tolerances and masks.
    /// </summary>
    /// <param name="session">Active test session.</param>
    /// <param name="baselinePath">Path to the baseline PNG file.</param>
    /// <param name="diffDir">Directory where mismatch artifacts are saved.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task ScreenshotDiffAsync(GraftSession session, string baselinePath, string diffDir)
    {
        // <snippet:screenshot-diff>
        ScreenshotDiffResult diff = await session.ExpectScreenshotAsync(
            baselinePath,
            new ScreenshotExpectOptions
            {
                ChannelTolerance = 2,
                MaxDiffPixelRatio = 0.005,
                MaxDiffPixels = 250,
                MaskRegions = [new ScreenshotMaskRegion(X: 0, Y: 0, Width: 160, Height: 28)],
                DiffOutputDirectory = diffDir,
                UpdateBaseline = false,
            }
        );
        Console.WriteLine($"Matched={diff.Matched} Diff={diff.DiffPixelCount}/{diff.TotalPixelCount}");

        // </snippet:screenshot-diff>
    }

    /// <summary>
    /// Demonstrates configuring a custom reset delegate on a shared <see cref="GraftAppFixture"/>.
    /// </summary>
    /// <param name="fixture">Shared collection fixture instance.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task AppFixtureConfigureResetAsync(SampleAppFixture fixture)
    {
        // <snippet:app-fixture-configure-reset>
        fixture.ConfigureReset(
            async (session, ct) =>
            {
                await session.ResetClockAsync(ct);
                await session.GetByAutomationId("InputBox").SetValueAsync(string.Empty, ct);
            }
        );

        await fixture.ResetAsync();
        await fixture.Session.GetByAutomationId("InputBox").ExpectValueAsync(string.Empty);

        // </snippet:app-fixture-configure-reset>
    }

    /// <summary>
    /// Demonstrates registering custom WPF control handlers inside <c>GRAFT_TEST</c>.
    /// </summary>
    public static void CustomControlActions()
    {
        // <snippet:custom-control-actions>
#if GRAFT_TEST
        WpfGraft.Use();
        WpfControlActions.RegisterInvoke<CustomVendorButton>(button => button.TriggerCustomInvoke());
        WpfControlActions.RegisterSetValue<CustomVendorButton>((button, value) => button.ApplyCustomValue(value));
        WpfControlActions.RegisterToggle<CustomVendorButton>(button => button.FlipCustomState());
        Agent.Start();
#endif

        // </snippet:custom-control-actions>
    }

    /// <summary>
    /// Demonstrates clearing registered custom control handlers inside <c>GRAFT_TEST</c>.
    /// </summary>
    public static void CustomControlClear()
    {
        // <snippet:custom-control-clear>
#if GRAFT_TEST
        WpfControlActions.Clear();
#endif

        // </snippet:custom-control-clear>
    }

    /// <summary>
    /// Demonstrates registering a custom Harmony prefix hook for an unsupported file picker.
    /// </summary>
    public static void CustomDialogHook()
    {
        // <snippet:custom-dialog-hook>
#if GRAFT_TEST
        var showDialog = typeof(CustomFilePicker).GetMethod(nameof(CustomFilePicker.ShowDialog))!;
        WpfDialogHooks.RegisterOpenFile(
            showDialog,
            (instance, result) =>
            {
                if (instance is CustomFilePicker picker)
                {
                    picker.SelectedPath = result.Path;
                    picker.SelectedPaths = [.. result.Paths];
                }

                return !result.Canceled;
            }
        );
#endif

        // </snippet:custom-dialog-hook>
    }

    /// <summary>
    /// Demonstrates consuming an armed open-file seam inside an app-owned dialog wrapper.
    /// </summary>
    /// <returns>The armed file path when not canceled, or <see langword="null"/>.</returns>
    public static string? CustomDialogManualConsume()
    {
        // <snippet:custom-dialog-manual-consume>
#if GRAFT_TEST
        if (WpfDialogHooks.TryConsumeOpenFile(out string[] paths, out bool canceled))
        {
            return canceled ? null : paths.FirstOrDefault();
        }
#endif

        return null;

        // </snippet:custom-dialog-manual-consume>
    }

    /// <summary>
    /// Demonstrates unpatching custom dialog hooks while keeping built-in patches active.
    /// </summary>
    public static void CustomDialogClear()
    {
        // <snippet:custom-dialog-clear>
#if GRAFT_TEST
        WpfDialogHooks.Clear();
#endif

        // </snippet:custom-dialog-clear>
    }

    /// <summary>
    /// Demonstrates connecting to an already-running instrumented app over its named pipe.
    /// </summary>
    /// <param name="pipeName">Named pipe value matching <c>GRAFT_PIPE_NAME</c>.</param>
    /// <param name="token">Connect token matching <c>GRAFT_CONNECT_TOKEN</c>.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task ConnectRunningAppAsync(string pipeName, string token)
    {
        // <snippet:connect-running-app>
        await using AgentConnection connection = await Application.ConnectAsync(pipeName, token, TimeSpan.FromSeconds(15));
        GetTreeResult tree = await connection.GetTreeAsync();
        await connection.InvokeAsync("SampleButton");
        await connection.ShutdownAsync();
        Console.WriteLine($"Root control: {tree.Root.ControlType}");

        // </snippet:connect-running-app>
    }

    // <snippet:app-fixture-definition>
    /// <summary>
    /// Launches and resets the sample app once per collection.
    /// </summary>
    public sealed class SampleAppFixture : GraftAppFixture
    {
        protected override LaunchOptions CreateLaunchOptions() =>
            new()
            {
                AppPath = Path.Combine(AppContext.BaseDirectory, "SampleApp.csproj"),
                Configuration = LaunchOptions.DefaultConfiguration,
                Timeout = TimeSpan.FromSeconds(60),
            };

        protected override async Task OnResetAsync(GraftSession session, CancellationToken cancellationToken)
        {
            await session.ClearDiagnosticsAsync(cancellationToken);
            await session.GetByAutomationId("ResetButton").InvokeAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Serializes tests that share <see cref="SampleAppFixture"/>.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class SampleAppCollection : ICollectionFixture<SampleAppFixture>
    {
        public const string Name = "SampleApp";
    }

    // </snippet:app-fixture-definition>
    internal sealed class CustomVendorButton : Button
    {
        public bool IsActive { get; private set; }

        public string? CustomValue { get; private set; }

        public bool TriggerCustomInvoke()
        {
            IsActive = true;
            return true;
        }

        public bool ApplyCustomValue(string value)
        {
            CustomValue = value;
            return true;
        }

        public bool FlipCustomState()
        {
            IsActive = !IsActive;
            return true;
        }
    }

    internal sealed class CustomFilePicker
    {
        public string? SelectedPath { get; set; }

        public string[] SelectedPaths { get; set; } = [];

        public bool ShowDialog() => false;
    }
}
