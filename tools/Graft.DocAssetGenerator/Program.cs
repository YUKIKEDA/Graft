using System.Diagnostics;
using Graft.Core;
using Graft.Docs;
using Graft.Docs.Skia;

namespace Graft.DocAssetGenerator;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var repoRoot = FindRepositoryRoot();
        var outputDir = Path.Combine(repoRoot, "docs", "guide", "assets");
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--output", StringComparison.OrdinalIgnoreCase))
            {
                outputDir = Path.GetFullPath(args[i + 1]);
            }
        }

        Directory.CreateDirectory(outputDir);
        var tempDir = Path.Combine(Path.GetTempPath(), $"graft-doc-assets-{Guid.NewGuid():N}");
        var workspaceDir = Path.Combine(tempDir, "workspace");
        var timelineDir = Path.Combine(tempDir, "timeline");
        Directory.CreateDirectory(workspaceDir);

        try
        {
            var sampleProject = Path.Combine(repoRoot, "tests", "sample-apps", "SampleWpfApp", "SampleWpfApp.csproj");
            await using var app = await Application.LaunchAsync(
                new LaunchOptions
                {
                    AppPath = sampleProject,
                    Configuration = LaunchOptions.DefaultConfiguration,
                    Timeout = TimeSpan.FromSeconds(120),
                    Arguments = ["--workspace", workspaceDir],
                    InitialWindowWidth = 1200,
                    InitialWindowHeight = 800,
                    Timeline = new TimelineOptions
                    {
                        OutputDirectory = timelineDir,
                        Retention = TimelineRetention.Always,
                        FrameDelayMilliseconds = 0,
                        AutoHighlight = true,
                        HighlightDurationMs = 120,
                    },
                }
            );

            await app.SetFixedTimeAsync(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

            // Capture baseline before editing the study name and regenerating the dataset.
            var captureOptions = new ScreenshotCaptureOptions { Dpi = 96.0, Background = "white" };
            var baselinePath = Path.Combine(tempDir, "workbench.png");
            var beforeShot = await app.ScreenshotAsync(captureOptions);
            await beforeShot.SaveAsync(baselinePath);

            await app.StepAsync(
                "Update study and generate dataset",
                "Edits study name and generates 48 rows.",
                async () =>
                {
                    await app.GetByAutomationId("StudyNameTextBox").SetValueAsync("DocsDemo");
                    await app.GetByAutomationId("ProjectNameStatusText").ExpectNameAsync("DocsDemo");
                    await app.GetByAutomationId("GenerateSmallButton").InvokeAsync();
                    await app.GetByAutomationId("StatusText").ExpectNameAsync("Generated:48");
                    await app.AdvanceTimeAsync(TimeSpan.FromMilliseconds(3500));
                    await app.GetByAutomationId("ToastBanner").ExpectGoneAsync();
                }
            );

            await app.ClearHighlightAsync();

            // Capture annotated baked PNG and embedded SVG with strict collision-free layout.
            var theme = new AnnotationTheme
            {
                AccentColor = "#2563EB",
                StrokeWidth = 3.0,
                CornerRadius = 6.0,
                HighlightBorderPlacement = HighlightBorderPlacement.Outside,
                HighlightBorderOffsetPx = 2.0,
                CalloutStyle = CalloutStyle.Leader,
            };

            var annotated = await app.CaptureAnnotatedScreenshotAsync(a =>
                a.WithTheme(theme)
                    .WithDpi(96.0)
                    .WithBackground("white")
                    .WithCanvasPadding(new CanvasPadding(top: 72, right: 140, bottom: 72, left: 80), "#F8FAFC")
                    .WithLayoutMode(AnnotationLayoutMode.Strict)
                    .WithAutoObstacles(true)
                    .WithImagePath("workbench-annotated.png")
                    .Highlight("GenerateSmallButton")
                    .NumberedStep("GenerateSmallButton", 1)
                    .Callout("GenerateSmallButton", "Generate 48 synthetic rows", CalloutPlacement.Auto)
                    .Highlight("StudyNameTextBox")
                    .Badge("StudyNameTextBox", "2-a")
                    .Callout("StudyNameTextBox", "Edit study name", CalloutPlacement.Auto)
                    .Highlight("DatasetGrid")
                    .Callout("DatasetGrid", "Inspect generated dataset", CalloutPlacement.Auto)
            );

            var renderer = new SkiaAnnotationRenderer();
            await annotated.SaveBakedPngAsync(renderer, Path.Combine(outputDir, "workbench-annotated.png"));
            await annotated.SaveSvgAsync(Path.Combine(outputDir, "workbench-annotated.svg"), embedPng: true);

            await app.ClearHighlightAsync();

            // Capture a real visual diff image via ExpectScreenshotAsync against the pre-change baseline.
            var diffDir = Path.Combine(tempDir, "diff");
            Directory.CreateDirectory(diffDir);
            try
            {
                await app.ExpectScreenshotAsync(
                    baselinePath,
                    new ScreenshotExpectOptions { CaptureOptions = captureOptions, DiffOutputDirectory = diffDir }
                );
                throw new InvalidOperationException("Expected screenshot comparison to detect visual changes.");
            }
            catch (GraftException)
            {
                var diffPath = Path.Combine(diffDir, "workbench.diff.png");
                if (!File.Exists(diffPath))
                {
                    throw new FileNotFoundException($"Expected diff image at '{diffPath}'.", diffPath);
                }

                File.Copy(diffPath, Path.Combine(outputDir, "screenshot-diff-example.png"), overwrite: true);
            }

            string? timelineIndex = app.SaveTimeline();
            if (string.IsNullOrWhiteSpace(timelineIndex) || !File.Exists(timelineIndex))
            {
                throw new FileNotFoundException($"Expected timeline HTML viewer at '{timelineIndex}'.", timelineIndex);
            }

            var timelinePngPath = Path.Combine(outputDir, "timeline-viewer-example.png");
            await RenderHtmlScreenshotAsync(timelineIndex, timelinePngPath, Path.Combine(tempDir, "browser-profile"));

            Console.WriteLine($"Generated documentation assets in '{outputDir}'.");
            return 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (IOException)
            {
                // Ignore best-effort temporary cleanup failures.
            }
        }
    }

    private static async Task RenderHtmlScreenshotAsync(string htmlPath, string outputPngPath, string profileDir)
    {
        string[] candidates =
        [
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        ];
        string browserPath =
            candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Could not locate Microsoft Edge or Google Chrome to render timeline screenshot.");

        Directory.CreateDirectory(profileDir);
        if (File.Exists(outputPngPath))
        {
            File.Delete(outputPngPath);
        }

        string fileUri = new Uri(htmlPath).AbsoluteUri;
        var psi = new ProcessStartInfo(browserPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("--headless");
        psi.ArgumentList.Add("--disable-gpu");
        psi.ArgumentList.Add("--hide-scrollbars");
        psi.ArgumentList.Add("--window-size=1280,800");
        psi.ArgumentList.Add("--virtual-time-budget=2000");
        psi.ArgumentList.Add($"--user-data-dir={profileDir}");
        psi.ArgumentList.Add($"--screenshot={outputPngPath}");
        psi.ArgumentList.Add(fileUri);

        using Process process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{browserPath}'.");
        string stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Browser exited with code {process.ExitCode} while rendering timeline screenshot: {stderr}");
        }

        var info = new FileInfo(outputPngPath);
        if (!info.Exists || info.Length == 0)
        {
            throw new InvalidOperationException($"Timeline screenshot was not written to '{outputPngPath}'. {stderr}");
        }
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Graft.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' contains Graft.slnx.");
    }
}
