using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="GraftSession.ExpectScreenshotAsync"/>, <see cref="ElementQuery.ExpectScreenshotAsync"/>,
/// pixel-diff options, and Scenario <c>expectScreenshot</c>.
/// </summary>
[Collection(SampleUiCollection.Name)]
public sealed class ExpectScreenshotTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "graft-expect-shot-" + Guid.NewGuid().ToString("N"));

    public ExpectScreenshotTests()
    {
        Directory.CreateDirectory(_tempDir);
        Environment.SetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable, null);
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// ExpectScreenshotAsync matches an identical baseline PNG on both GraftSession and ElementQuery without writing diff artifacts.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 4x4 baseline PNG saved on disk
    /// - A mock named-pipe agent returning the identical 4x4 PNG for window and element screenshot calls
    ///
    /// Steps:
    /// - Call session.ExpectScreenshotAsync and session.GetByAutomationId("Hero").ExpectScreenshotAsync
    ///
    /// Expected:
    /// - Both return Matched=true, DiffPixelCount=0, DiffPixelRatio=0, BaselineUpdated=false, and null ActualPath/DiffPath
    /// - No .actual.png or .diff.png files are written
    /// </remarks>
    [Fact]
    public async Task ExpectScreenshotAsync_IdenticalImages_MatchesWithoutArtifacts()
    {
        var png = CreateSolidPng(4, 4, 20, 40, 60, 255);
        var baseline = Path.Combine(_tempDir, "hero.png");
        await File.WriteAllBytesAsync(baseline, png);

        await using var harness = await MockSessionHarness.StartAsync(png, width: 4, height: 4);

        var windowResult = await harness.Session.ExpectScreenshotAsync(baseline);
        Assert.True(windowResult.Matched);
        Assert.Equal(4, windowResult.Width);
        Assert.Equal(4, windowResult.Height);
        Assert.Equal(0, windowResult.DiffPixelCount);
        Assert.Equal(16, windowResult.TotalPixelCount);
        Assert.Equal(0.0, windowResult.DiffPixelRatio);
        Assert.False(windowResult.BaselineUpdated);
        Assert.Null(windowResult.ActualPath);
        Assert.Null(windowResult.DiffPath);

        var elementResult = await harness.Session.GetByAutomationId("Hero").ExpectScreenshotAsync(baseline);
        Assert.True(elementResult.Matched);
        Assert.Equal(0, elementResult.DiffPixelCount);
        Assert.False(File.Exists(Path.Combine(_tempDir, "hero.actual.png")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "hero.diff.png")));
    }

    /// <summary>
    /// ChannelTolerance, MaxDiffPixelRatio, MaxDiffPixels, and MaskRegions control pass/fail thresholds accurately.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 4x4 solid baseline PNG (16 pixels) and an actual PNG with 2 pixels shifted by +5 in R
    ///
    /// Steps:
    /// - Compare with default strict options (expect GraftException expect.failed and .actual.png / .diff.png written)
    /// - Compare with ChannelTolerance=5 (expect match)
    /// - Compare with MaxDiffPixelRatio=0.125 (2/16 = 0.125, expect match)
    /// - Compare with MaxDiffPixels=2 without explicit MaxDiffPixelRatio (expect match)
    /// - Compare with MaskRegions covering the 2 altered pixels (expect DiffPixelCount=0 and match)
    ///
    /// Expected:
    /// - Strict mode throws GraftException expect.failed with FailureSteps.ExpectScreenshot and writes .actual.png and .diff.png
    /// - Each relaxed option matches with the expected DiffPixelCount
    /// </remarks>
    [Fact]
    public async Task ExpectScreenshotAsync_ThresholdsAndMaskRegions_BehaveAsSpecified()
    {
        var baselineRgba = CreateSolidRgba(4, 4, 100, 100, 100, 255);
        var actualRgba = baselineRgba.ToArray();

        // Mutate pixels (1,1) and (2,1) by +5 in red channel.
        actualRgba[((1 * 4) + 1) * 4] = 105;
        actualRgba[((1 * 4) + 2) * 4] = 105;

        var baselinePath = Path.Combine(_tempDir, "panel.png");
        await File.WriteAllBytesAsync(baselinePath, PngCodec.EncodeRgba(4, 4, baselineRgba));
        var actualPng = PngCodec.EncodeRgba(4, 4, actualRgba);

        await using var harness = await MockSessionHarness.StartAsync(actualPng, width: 4, height: 4);

        var strictEx = await Assert.ThrowsAsync<GraftException>(() => harness.Session.ExpectScreenshotAsync(baselinePath));
        Assert.Equal(GraftErrorCodes.ExpectFailed, strictEx.Code);
        Assert.Equal(FailureSteps.ExpectScreenshot, strictEx.Report?.Step);
        Assert.Contains("2/16", strictEx.Message, StringComparison.Ordinal);

        var actualArtifact = Path.Combine(_tempDir, "panel.actual.png");
        var diffArtifact = Path.Combine(_tempDir, "panel.diff.png");
        Assert.True(File.Exists(actualArtifact));
        Assert.True(File.Exists(diffArtifact));

        // Verify diff.png highlights mismatched pixel (1,1) in magenta (255,0,255,255) and dims matched pixel (0,0).
        var decodedDiff = PngCodec.Decode(await File.ReadAllBytesAsync(diffArtifact));
        var mismatchIdx = ((1 * 4) + 1) * 4;
        Assert.Equal((byte)255, decodedDiff.Pixels[mismatchIdx]);
        Assert.Equal((byte)0, decodedDiff.Pixels[mismatchIdx + 1]);
        Assert.Equal((byte)255, decodedDiff.Pixels[mismatchIdx + 2]);
        Assert.Equal((byte)33, decodedDiff.Pixels[0]); // 100 / 3

        var tolResult = await harness.Session.ExpectScreenshotAsync(baselinePath, new ScreenshotExpectOptions { ChannelTolerance = 5 });
        Assert.True(tolResult.Matched);
        Assert.Equal(0, tolResult.DiffPixelCount);

        var ratioResult = await harness.Session.ExpectScreenshotAsync(baselinePath, new ScreenshotExpectOptions { MaxDiffPixelRatio = 0.125 });
        Assert.True(ratioResult.Matched);
        Assert.Equal(2, ratioResult.DiffPixelCount);
        Assert.Equal(0.125, ratioResult.DiffPixelRatio);

        var pixelsResult = await harness.Session.ExpectScreenshotAsync(baselinePath, new ScreenshotExpectOptions { MaxDiffPixels = 2 });
        Assert.True(pixelsResult.Matched);
        Assert.Equal(2, pixelsResult.DiffPixelCount);

        var maskedResult = await harness.Session.ExpectScreenshotAsync(
            baselinePath,
            new ScreenshotExpectOptions { MaskRegions = [new ScreenshotMaskRegion(1, 1, 2, 1)] }
        );
        Assert.True(maskedResult.Matched);
        Assert.Equal(0, maskedResult.DiffPixelCount);
    }

    /// <summary>
    /// Masked pixels are rendered neutralized in diff.png when another unmasked pixel causes failure.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 4x4 baseline and actual PNGs differing at (0,0) (masked) and (3,3) (unmasked)
    /// - Custom DiffOutputDirectory separate from baseline directory
    ///
    /// Steps:
    /// - Call ExpectScreenshotAsync with MaskRegions covering (0,0) and custom DiffOutputDirectory
    ///
    /// Expected:
    /// - Throws GraftException expect.failed reporting 1/16 diff pixels
    /// - diff.png is written in custom DiffOutputDirectory with neutral gray (128,128,128,255) at (0,0) and magenta at (3,3)
    /// </remarks>
    [Fact]
    public async Task ExpectScreenshotAsync_MaskedDiffAndCustomOutputDir_RendersNeutralMaskAndWritesInCustomDir()
    {
        var baselineRgba = CreateSolidRgba(4, 4, 60, 60, 60, 255);
        var actualRgba = baselineRgba.ToArray();
        actualRgba[0] = 250; // (0,0) masked
        actualRgba[((3 * 4) + 3) * 4] = 250; // (3,3) unmasked

        var baselinePath = Path.Combine(_tempDir, "sub", "card.png");
        Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
        await File.WriteAllBytesAsync(baselinePath, PngCodec.EncodeRgba(4, 4, baselineRgba));

        var customDiffDir = Path.Combine(_tempDir, "diffs");
        await using var harness = await MockSessionHarness.StartAsync(PngCodec.EncodeRgba(4, 4, actualRgba), width: 4, height: 4);

        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            harness.Session.ExpectScreenshotAsync(
                baselinePath,
                new ScreenshotExpectOptions { MaskRegions = [new ScreenshotMaskRegion(0, 0, 1, 1)], DiffOutputDirectory = customDiffDir }
            )
        );
        Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
        Assert.Contains("1/16", ex.Message, StringComparison.Ordinal);

        var diffPath = Path.Combine(customDiffDir, "card.diff.png");
        Assert.True(File.Exists(Path.Combine(customDiffDir, "card.actual.png")));
        Assert.True(File.Exists(diffPath));

        var decodedDiff = PngCodec.Decode(await File.ReadAllBytesAsync(diffPath));
        Assert.Equal((byte)128, decodedDiff.Pixels[0]);
        Assert.Equal((byte)128, decodedDiff.Pixels[1]);
        Assert.Equal((byte)128, decodedDiff.Pixels[2]);
        Assert.Equal((byte)255, decodedDiff.Pixels[3]);
    }

    /// <summary>
    /// Missing baseline and dimension mismatch write .actual.png (without .diff.png) and throw GraftException expect.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 4x4 actual PNG from the mock agent
    /// - Case 1: non-existent baseline path
    /// - Case 2: existing 2x2 baseline PNG
    ///
    /// Steps:
    /// - Call ExpectScreenshotAsync for both cases
    ///
    /// Expected:
    /// - Both throw GraftException expect.failed, write .actual.png, and do not write .diff.png
    /// </remarks>
    [Fact]
    public async Task ExpectScreenshotAsync_MissingBaselineAndDimensionMismatch_WriteActualOnlyAndThrow()
    {
        var actualPng = CreateSolidPng(4, 4, 10, 20, 30, 255);
        await using var harness = await MockSessionHarness.StartAsync(actualPng, width: 4, height: 4);

        var missingBaseline = Path.Combine(_tempDir, "missing.png");
        var missingEx = await Assert.ThrowsAsync<GraftException>(() => harness.Session.ExpectScreenshotAsync(missingBaseline));
        Assert.Equal(GraftErrorCodes.ExpectFailed, missingEx.Code);
        Assert.True(File.Exists(Path.Combine(_tempDir, "missing.actual.png")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "missing.diff.png")));

        var wrongSizeBaseline = Path.Combine(_tempDir, "wrong-size.png");
        await File.WriteAllBytesAsync(wrongSizeBaseline, CreateSolidPng(2, 2, 10, 20, 30, 255));
        var sizeEx = await Assert.ThrowsAsync<GraftException>(() => harness.Session.ExpectScreenshotAsync(wrongSizeBaseline));
        Assert.Equal(GraftErrorCodes.ExpectFailed, sizeEx.Code);
        Assert.Contains("2x2", sizeEx.Message, StringComparison.Ordinal);
        Assert.Contains("4x4", sizeEx.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_tempDir, "wrong-size.actual.png")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "wrong-size.diff.png")));
    }

    /// <summary>
    /// UpdateBaseline and GRAFT_UPDATE_SNAPSHOTS ("1" or case-insensitive "true") create or overwrite the baseline PNG.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 3x3 PNG returned by the mock agent
    ///
    /// Steps:
    /// - Create baseline with UpdateBaseline=true
    /// - Overwrite baseline with GRAFT_UPDATE_SNAPSHOTS set to "1" and "TRUE"
    ///
    /// Expected:
    /// - Each call writes the PNG bytes to baselinePath and returns Matched=true with BaselineUpdated=true
    /// </remarks>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "1")]
    [InlineData(false, "true")]
    [InlineData(false, "TRUE")]
    public async Task ExpectScreenshotAsync_UpdateBaselineOrEnvVar_WritesBaselineAndReturnsUpdated(bool updateOption, string? envValue)
    {
        Environment.SetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable, envValue);
        var actualPng = CreateSolidPng(3, 3, 45, 90, 135, 255);
        var baselinePath = Path.Combine(_tempDir, $"updated-{Guid.NewGuid():N}.png");

        await using var harness = await MockSessionHarness.StartAsync(actualPng, width: 3, height: 3);
        var result = await harness.Session.ExpectScreenshotAsync(baselinePath, new ScreenshotExpectOptions { UpdateBaseline = updateOption });

        Assert.True(result.Matched);
        Assert.True(result.BaselineUpdated);
        Assert.Equal(Path.GetFullPath(baselinePath), result.BaselinePath);
        Assert.Equal(actualPng, await File.ReadAllBytesAsync(baselinePath));
    }

    /// <summary>
    /// Invalid ScreenshotExpectOptions values (NaN, Infinity, out-of-range thresholds, invalid mask regions) are rejected upfront.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid option configurations covering ChannelTolerance, MaxDiffPixelRatio, MaxDiffPixels, MaskRegions, and DiffOutputDirectory
    ///
    /// Steps:
    /// - Call ScreenshotExpectEvaluator.ValidateAndNormalizeOptions for each invalid configuration
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException or ArgumentException before any IPC call
    /// </remarks>
    [Fact]
    public void ValidateOptions_InvalidThresholdsOrMasks_ThrowsArgumentException()
    {
        var path = Path.Combine(_tempDir, "ok.png");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { ChannelTolerance = -1 })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { ChannelTolerance = 256 })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixelRatio = double.NaN })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixelRatio = double.PositiveInfinity })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixelRatio = double.NegativeInfinity })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixelRatio = -0.01 })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixelRatio = 1.01 })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { MaxDiffPixels = -1 })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(
                path,
                new ScreenshotExpectOptions { MaskRegions = [new ScreenshotMaskRegion(-1, 0, 2, 2)] }
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(
                path,
                new ScreenshotExpectOptions { MaskRegions = [new ScreenshotMaskRegion(0, 0, 0, 2)] }
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(
                path,
                new ScreenshotExpectOptions { MaskRegions = [new ScreenshotMaskRegion(0, 0, 2, -1)] }
            )
        );
        Assert.Throws<ArgumentException>(() =>
            ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(path, new ScreenshotExpectOptions { DiffOutputDirectory = "   " })
        );
    }

    /// <summary>
    /// ScenarioJson parses expectScreenshot with all options and ScenarioRunner executes both window and element steps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A valid Scenario JSON containing launch and two expectScreenshot steps (window and automationId clip)
    /// - A mock launcher returning a connected GraftSession backed by an in-memory agent
    ///
    /// Steps:
    /// - Parse the Scenario JSON with ScenarioJson.Parse
    /// - Execute with ScenarioRunner.RunAsync using the mock launcher
    ///
    /// Expected:
    /// - ExpectScreenshotOperation preserves all parsed fields
    /// - Both window and element expectScreenshot steps complete cleanly
    /// </remarks>
    [Fact]
    public async Task ScenarioJson_And_ScenarioRunner_ExecuteExpectScreenshotSteps()
    {
        var baseline = Path.Combine(_tempDir, "scenario-base.png");
        var diffDir = Path.Combine(_tempDir, "scenario-diffs");
        var png = CreateSolidPng(4, 4, 80, 90, 100, 255);
        await File.WriteAllBytesAsync(baseline, png);

        var json = JsonSerializer.Serialize(
            new
            {
                v = 1,
                steps = new object[]
                {
                    new { action = "launch", appPath = "Fake.exe" },
                    new
                    {
                        action = "expectScreenshot",
                        baselinePath = baseline,
                        channelTolerance = 2,
                        maxDiffPixelRatio = 0.05,
                        maxDiffPixels = 1,
                        maskRegions = new[]
                        {
                            new
                            {
                                x = 0,
                                y = 0,
                                width = 1,
                                height = 1,
                            },
                        },
                        updateBaseline = false,
                        diffOutputDir = diffDir,
                        paddingPx = 4,
                        background = "white",
                    },
                    new
                    {
                        action = "expectScreenshot",
                        baselinePath = baseline,
                        automationId = "Hero",
                    },
                },
            }
        );

        var doc = ScenarioJson.Parse(json);
        var op = Assert.IsType<ExpectScreenshotOperation>(doc.Operations[1]);
        Assert.Equal(baseline, op.BaselinePath);
        Assert.Null(op.Target);
        Assert.Equal(2, op.ChannelTolerance);
        Assert.Equal(0.05, op.MaxDiffPixelRatio);
        Assert.Equal(1, op.MaxDiffPixels);
        Assert.Single(op.MaskRegions!);
        Assert.Equal(new ScreenshotMaskRegion(0, 0, 1, 1), op.MaskRegions![0]);
        Assert.Equal(diffDir, op.DiffOutputDir);
        Assert.Equal(4, op.PaddingPx);
        Assert.Equal("white", op.Background);

        var elemOp = Assert.IsType<ExpectScreenshotOperation>(doc.Operations[2]);
        Assert.Equal("Hero", elemOp.Target?.AutomationId);

        await using var harness = await MockSessionHarness.StartAsync(png, width: 4, height: 4);
        await ScenarioRunner.RunAsync(doc, options: null, (_, _) => Task.FromResult(harness.DetachSession()));
    }

    /// <summary>
    /// ExpectScreenshotAsync rejects invalid CaptureOptions.Dpi values with ArgumentOutOfRangeException before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a mock agent that records screenshot RPCs
    /// - Invalid CaptureOptions.Dpi values covering NaN, infinities, below 24.0, above 960.0, zero, and negative
    ///
    /// Steps:
    /// - Call session.ExpectScreenshotAsync and ElementQuery.ExpectScreenshotAsync with each invalid Dpi
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException and sends zero screenshot RPCs
    /// </remarks>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(23.9)]
    [InlineData(960.1)]
    [InlineData(0.0)]
    [InlineData(-96.0)]
    public async Task ExpectScreenshotAsync_InvalidCaptureDpi_ThrowsArgumentOutOfRangeBeforeIpc(double invalidDpi)
    {
        var png = CreateSolidPng(4, 4, 10, 20, 30, 255);
        var baseline = Path.Combine(_tempDir, "dpi-invalid.png");
        await File.WriteAllBytesAsync(baseline, png);

        await using var harness = await MockSessionHarness.StartAsync(png, width: 4, height: 4);
        var options = new ScreenshotExpectOptions { CaptureOptions = new ScreenshotCaptureOptions { Dpi = invalidDpi } };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.ExpectScreenshotAsync(baseline, options));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            harness.Session.GetByAutomationId("Hero").ExpectScreenshotAsync(baseline, options)
        );
        Assert.Empty(harness.CapturedScreenshotParams);
    }

    /// <summary>
    /// ScenarioJson rejects invalid dpi values on screenshot and expectScreenshot with GraftException action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON snippets containing out-of-range, zero, negative, non-numeric, or null dpi values
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for both screenshot and expectScreenshot actions
    ///
    /// Expected:
    /// - Throws GraftException with code GraftErrorCodes.ActionFailed
    /// </remarks>
    [Theory]
    [InlineData("screenshot", "path", "23.9")]
    [InlineData("screenshot", "path", "960.1")]
    [InlineData("screenshot", "path", "0")]
    [InlineData("screenshot", "path", "-96")]
    [InlineData("screenshot", "path", "\"144\"")]
    [InlineData("screenshot", "path", "null")]
    [InlineData("expectScreenshot", "baselinePath", "23.9")]
    [InlineData("expectScreenshot", "baselinePath", "960.1")]
    [InlineData("expectScreenshot", "baselinePath", "0")]
    [InlineData("expectScreenshot", "baselinePath", "-96")]
    [InlineData("expectScreenshot", "baselinePath", "\"192\"")]
    [InlineData("expectScreenshot", "baselinePath", "null")]
    public void ScenarioJson_InvalidDpi_ThrowsActionFailed(string action, string pathProp, string dpiLiteral)
    {
        var json =
            $$"""{"v":1,"steps":[{"action":"launch","appPath":"Fake.exe"},{"action":"{{action}}","{{pathProp}}":"out.png","dpi":{{dpiLiteral}}}]}""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("dpi", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioJson, ScenarioRunner, ScreenshotAsync, and ExpectScreenshotAsync forward dpi over the wire and omit it when unset.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Baseline PNG on disk and a Scenario JSON with screenshot (dpi=144) and expectScreenshot (dpi=192)
    /// - Mock named-pipe agent recording raw screenshot request params
    ///
    /// Steps:
    /// - Parse and execute the scenario with ScenarioRunner.RunAsync
    /// - Call session.ScreenshotAsync without dpi and with Dpi=120
    /// - Call session.ExpectScreenshotAsync with CaptureOptions.Dpi=240
    ///
    /// Expected:
    /// - Scenario operations preserve Dpi=144 and Dpi=192
    /// - Wire requests carry dpi=144, 192, omitted, 120, and 240 in order
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_And_Session_ForwardDpiOverWire()
    {
        var png = CreateSolidPng(4, 4, 80, 90, 100, 255);
        var baseline = Path.Combine(_tempDir, "dpi-base.png");
        var shotPath = Path.Combine(_tempDir, "dpi-shot.png");
        await File.WriteAllBytesAsync(baseline, png);

        var json = JsonSerializer.Serialize(
            new
            {
                v = 1,
                steps = new object[]
                {
                    new { action = "launch", appPath = "Fake.exe" },
                    new
                    {
                        action = "screenshot",
                        path = shotPath,
                        dpi = 144.0,
                    },
                    new
                    {
                        action = "expectScreenshot",
                        baselinePath = baseline,
                        dpi = 192.0,
                    },
                },
            }
        );

        var doc = ScenarioJson.Parse(json);
        Assert.Equal(144.0, Assert.IsType<ScreenshotOperation>(doc.Operations[1]).Dpi);
        Assert.Equal(192.0, Assert.IsType<ExpectScreenshotOperation>(doc.Operations[2]).Dpi);

        await using var scenarioHarness = await MockSessionHarness.StartAsync(png, width: 4, height: 4);
        await ScenarioRunner.RunAsync(doc, options: null, (_, _) => Task.FromResult(scenarioHarness.DetachSession()));

        await using var sessionHarness = await MockSessionHarness.StartAsync(png, width: 4, height: 4);
        _ = await sessionHarness.Session.ScreenshotAsync();
        _ = await sessionHarness.Session.ScreenshotAsync(new ScreenshotCaptureOptions { Dpi = 120.0 });
        _ = await sessionHarness.Session.ExpectScreenshotAsync(
            baseline,
            new ScreenshotExpectOptions { CaptureOptions = new ScreenshotCaptureOptions { Dpi = 240.0 } }
        );

        Assert.Equal(2, scenarioHarness.CapturedScreenshotParams.Count);
        Assert.Equal(144.0, scenarioHarness.CapturedScreenshotParams[0]!.Value.GetProperty("dpi").GetDouble());
        Assert.Equal(192.0, scenarioHarness.CapturedScreenshotParams[1]!.Value.GetProperty("dpi").GetDouble());

        Assert.Equal(3, sessionHarness.CapturedScreenshotParams.Count);
        Assert.False(sessionHarness.CapturedScreenshotParams[0] is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("dpi", out _));
        Assert.Equal(120.0, sessionHarness.CapturedScreenshotParams[1]!.Value.GetProperty("dpi").GetDouble());
        Assert.Equal(240.0, sessionHarness.CapturedScreenshotParams[2]!.Value.GetProperty("dpi").GetDouble());
    }

    private static byte[] CreateSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var p = i * 4;
            rgba[p] = r;
            rgba[p + 1] = g;
            rgba[p + 2] = b;
            rgba[p + 3] = a;
        }

        return rgba;
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a) =>
        PngCodec.EncodeRgba(width, height, CreateSolidRgba(width, height, r, g, b, a));

    private sealed class MockSessionHarness : IAsyncDisposable
    {
        private readonly Task _serverTask;
        private readonly List<JsonElement?> _capturedScreenshotParams;
        private GraftSession? _session;

        private MockSessionHarness(GraftSession session, Task serverTask, List<JsonElement?> capturedScreenshotParams)
        {
            _session = session;
            _serverTask = serverTask;
            _capturedScreenshotParams = capturedScreenshotParams;
        }

        public IReadOnlyList<JsonElement?> CapturedScreenshotParams => _capturedScreenshotParams;

        public GraftSession Session => _session ?? throw new ObjectDisposedException(nameof(MockSessionHarness));

        public GraftSession DetachSession()
        {
            var s = Session;
            _session = null;
            return s;
        }

        public static async Task<MockSessionHarness> StartAsync(byte[] pngBytes, int width, int height)
        {
            var pipeName = "graft-es-" + Guid.NewGuid().ToString("N");
            var captured = new List<JsonElement?>();
            var serverTask = RunAgentAsync(pipeName, pngBytes, width, height, captured);
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var dummyProcess = new Process();
            var session = new GraftSession(dummyProcess, connection);
            return new MockSessionHarness(session, serverTask, captured);
        }

        public async ValueTask DisposeAsync()
        {
            if (_session is not null)
            {
                await _session.DisposeAsync();
                _session = null;
            }

            await _serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static async Task RunAgentAsync(string pipeName, byte[] pngBytes, int width, int height, List<JsonElement?> capturedScreenshotParams)
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();

            var root = new TreeNode
            {
                RuntimeId = 1,
                AutomationId = "Main",
                Name = "Main",
                ControlType = "Window",
                Bounds = new ElementBounds
                {
                    X = 0,
                    Y = 0,
                    Width = width,
                    Height = height,
                },
                Enabled = true,
                Visible = true,
                Children =
                [
                    new TreeNode
                    {
                        RuntimeId = 2,
                        AutomationId = "Hero",
                        Name = "Hero",
                        ControlType = "Button",
                        Bounds = new ElementBounds
                        {
                            X = 0,
                            Y = 0,
                            Width = width,
                            Height = height,
                        },
                        Enabled = true,
                        Visible = true,
                        Children = [],
                    },
                ],
            };

            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(server);
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = handshake.Id,
                        Ok = true,
                    }
                );

                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(server);
                    if (req.Method == ProtocolMethods.GetTree)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = root }, JsonMessageCodec.Options),
                            }
                        );
                    }
                    else if (req.Method == ProtocolMethods.GetDiagnostics)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(new GetDiagnosticsResult { Entries = [] }, JsonMessageCodec.Options),
                            }
                        );
                    }
                    else if (req.Method == ProtocolMethods.Screenshot)
                    {
                        capturedScreenshotParams.Add(req.Params?.Clone());
                        var meta = new ScreenshotResult
                        {
                            Format = "png",
                            Width = width,
                            Height = height,
                            PixelWidth = width,
                            PixelHeight = height,
                            ByteLength = pngBytes.Length,
                        };
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(meta, JsonMessageCodec.Options),
                            }
                        );
                        await FrameIO.WriteAsync(server, pngBytes);
                    }
                    else
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = req.Id,
                                Ok = true,
                            }
                        );
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        }
    }
}
