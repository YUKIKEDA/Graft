using System.Globalization;
using Graft.Core.Scenario;
using Graft.Protocol;

namespace Graft.Core.Imaging;

/// <summary>
/// Shared validation, baseline management, artifact writing, and evaluation logic for <c>ExpectScreenshotAsync</c>.
/// </summary>
internal static class ScreenshotExpectEvaluator
{
    internal readonly record struct EvaluationResult(
        ScreenshotDiffResult? Success,
        string? FailureCode,
        string? FailureMessage,
        string? Expected,
        string? Actual,
        Exception? InnerException
    );

    internal static ScreenshotExpectOptions ValidateAndNormalizeOptions(string baselinePath, ScreenshotExpectOptions? options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baselinePath);

        var resolved = options ?? new ScreenshotExpectOptions();
        if (resolved.ChannelTolerance is < 0 or > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(options), resolved.ChannelTolerance, "ChannelTolerance must be between 0 and 255.");
        }

        if (!double.IsFinite(resolved.MaxDiffPixelRatio) || resolved.MaxDiffPixelRatio < 0.0 || resolved.MaxDiffPixelRatio > 1.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                resolved.MaxDiffPixelRatio,
                "MaxDiffPixelRatio must be a finite number between 0.0 and 1.0."
            );
        }

        if (resolved.MaxDiffPixels is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), resolved.MaxDiffPixels, "MaxDiffPixels must be non-negative.");
        }

        if (resolved.MaskRegions is { } regions)
        {
            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];
                if (region.X < 0 || region.Y < 0 || region.Width <= 0 || region.Height <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(options),
                        region,
                        $"MaskRegions[{i}] must have non-negative X/Y and positive Width/Height."
                    );
                }
            }
        }

        if (resolved.DiffOutputDirectory is not null && string.IsNullOrWhiteSpace(resolved.DiffOutputDirectory))
        {
            throw new ArgumentException("DiffOutputDirectory must be null or a non-empty path.", nameof(options));
        }

        _ = AgentConnection.ValidateScreenshotCaptureOptions(resolved.CaptureOptions);
        return resolved;
    }

    internal static bool ShouldUpdateBaseline(ScreenshotExpectOptions options)
    {
        if (options.UpdateBaseline)
        {
            return true;
        }

        var env = Environment.GetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable);
        return string.Equals(env, "1", StringComparison.OrdinalIgnoreCase) || string.Equals(env, "true", StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<EvaluationResult> EvaluateAsync(
        string baselinePath,
        byte[] actualPngBytes,
        ScreenshotExpectOptions options,
        CancellationToken cancellationToken
    )
    {
        var fullBaselinePath = Path.GetFullPath(baselinePath);
        var artifactRecorder = ScenarioExecutionScope.Current?.CurrentArtifacts;
        artifactRecorder?.RecordBaseline(fullBaselinePath);
        PngCodec.RgbaImage actualImage;
        try
        {
            actualImage = PngCodec.Decode(actualPngBytes);
        }
        catch (InvalidDataException ex)
        {
            return new EvaluationResult(
                Success: null,
                FailureCode: GraftErrorCodes.ActionFailed,
                FailureMessage: $"Failed to decode captured screenshot PNG: {ex.Message}",
                Expected: null,
                Actual: null,
                InnerException: ex
            );
        }

        var totalPixels = checked(actualImage.Width * actualImage.Height);

        if (ShouldUpdateBaseline(options))
        {
            await WriteFileEnsuringDirectoryAsync(fullBaselinePath, actualPngBytes, cancellationToken).ConfigureAwait(false);
            return new EvaluationResult(
                Success: new ScreenshotDiffResult
                {
                    Matched = true,
                    Width = actualImage.Width,
                    Height = actualImage.Height,
                    DiffPixelCount = 0,
                    TotalPixelCount = totalPixels,
                    DiffPixelRatio = 0.0,
                    BaselinePath = fullBaselinePath,
                    ActualPath = null,
                    DiffPath = null,
                    BaselineUpdated = true,
                },
                FailureCode: null,
                FailureMessage: null,
                Expected: null,
                Actual: null,
                InnerException: null
            );
        }

        var diffDir = string.IsNullOrWhiteSpace(options.DiffOutputDirectory)
            ? (Path.GetDirectoryName(fullBaselinePath) ?? Environment.CurrentDirectory)
            : Path.GetFullPath(options.DiffOutputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(fullBaselinePath);
        if (string.IsNullOrEmpty(baseName))
        {
            baseName = "screenshot";
        }

        var actualPath = Path.Combine(diffDir, $"{baseName}.actual.png");
        var diffPath = Path.Combine(diffDir, $"{baseName}.diff.png");

        if (!File.Exists(fullBaselinePath))
        {
            await WriteFileEnsuringDirectoryAsync(actualPath, actualPngBytes, cancellationToken).ConfigureAwait(false);
            artifactRecorder?.RecordActual(actualPath);
            var message =
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Baseline screenshot '{fullBaselinePath}' does not exist (actual {actualImage.Width}x{actualImage.Height}, {totalPixels} pixels). "
                )
                + $"Wrote actual screenshot to '{actualPath}'. Set UpdateBaseline=true or {ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable}=1 to create it.";
            return new EvaluationResult(
                Success: null,
                FailureCode: GraftErrorCodes.ExpectFailed,
                FailureMessage: message,
                Expected: $"baseline at '{fullBaselinePath}'",
                Actual: $"missing baseline; actual {actualImage.Width}x{actualImage.Height} saved to '{actualPath}'",
                InnerException: null
            );
        }

        byte[] baselineBytes;
        try
        {
            baselineBytes = await File.ReadAllBytesAsync(fullBaselinePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new EvaluationResult(
                Success: null,
                FailureCode: GraftErrorCodes.ActionFailed,
                FailureMessage: $"Failed to read baseline screenshot '{fullBaselinePath}': {ex.Message}",
                Expected: null,
                Actual: null,
                InnerException: ex
            );
        }

        PngCodec.RgbaImage baselineImage;
        try
        {
            baselineImage = PngCodec.Decode(baselineBytes);
        }
        catch (InvalidDataException ex)
        {
            return new EvaluationResult(
                Success: null,
                FailureCode: GraftErrorCodes.ActionFailed,
                FailureMessage: $"Failed to decode baseline screenshot PNG '{fullBaselinePath}': {ex.Message}",
                Expected: null,
                Actual: null,
                InnerException: ex
            );
        }

        if (baselineImage.Width != actualImage.Width || baselineImage.Height != actualImage.Height)
        {
            await WriteFileEnsuringDirectoryAsync(actualPath, actualPngBytes, cancellationToken).ConfigureAwait(false);
            artifactRecorder?.RecordActual(actualPath);
            var message =
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Screenshot dimension mismatch for '{fullBaselinePath}': expected {baselineImage.Width}x{baselineImage.Height}, actual {actualImage.Width}x{actualImage.Height} ({totalPixels} diff pixels, ratio 1.0000). "
                ) + $"Actual saved to '{actualPath}'.";
            return new EvaluationResult(
                Success: null,
                FailureCode: GraftErrorCodes.ExpectFailed,
                FailureMessage: message,
                Expected: $"{baselineImage.Width}x{baselineImage.Height}",
                Actual: $"{actualImage.Width}x{actualImage.Height} (actual='{actualPath}')",
                InnerException: null
            );
        }

        var comparison = ScreenshotComparer.Compare(baselineImage, actualImage, options);
        if (comparison.Matched)
        {
            return new EvaluationResult(
                Success: new ScreenshotDiffResult
                {
                    Matched = true,
                    Width = actualImage.Width,
                    Height = actualImage.Height,
                    DiffPixelCount = comparison.DiffPixelCount,
                    TotalPixelCount = comparison.TotalPixelCount,
                    DiffPixelRatio = comparison.DiffPixelRatio,
                    BaselinePath = fullBaselinePath,
                    ActualPath = null,
                    DiffPath = null,
                    BaselineUpdated = false,
                },
                FailureCode: null,
                FailureMessage: null,
                Expected: null,
                Actual: null,
                InnerException: null
            );
        }

        await WriteFileEnsuringDirectoryAsync(actualPath, actualPngBytes, cancellationToken).ConfigureAwait(false);
        artifactRecorder?.RecordActual(actualPath);
        await WriteFileEnsuringDirectoryAsync(diffPath, comparison.DiffPngBytes!, cancellationToken).ConfigureAwait(false);
        artifactRecorder?.RecordDiff(diffPath);

        var failMessage =
            string.Create(
                CultureInfo.InvariantCulture,
                $"Screenshot mismatch for '{fullBaselinePath}' ({actualImage.Width}x{actualImage.Height}): {comparison.DiffPixelCount}/{comparison.TotalPixelCount} pixels differed (ratio {comparison.DiffPixelRatio:0.######}). "
            ) + $"Actual: '{actualPath}'; Diff: '{diffPath}'.";
        return new EvaluationResult(
            Success: null,
            FailureCode: GraftErrorCodes.ExpectFailed,
            FailureMessage: failMessage,
            Expected: FormatThresholdDescription(options),
            Actual: string.Create(
                CultureInfo.InvariantCulture,
                $"{comparison.DiffPixelCount}/{comparison.TotalPixelCount} pixels ({comparison.DiffPixelRatio:0.######}), actual='{actualPath}', diff='{diffPath}'"
            ),
            InnerException: null
        );
    }

    private static string FormatThresholdDescription(ScreenshotExpectOptions options)
    {
        if (options.MaxDiffPixels is { } maxPixels && !options.HasExplicitMaxDiffPixelRatio)
        {
            return string.Create(CultureInfo.InvariantCulture, $"<= {maxPixels} diff pixels (channelTolerance={options.ChannelTolerance})");
        }

        if (options.MaxDiffPixels is { } cap)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"<= {cap} diff pixels and ratio <= {options.MaxDiffPixelRatio:0.######} (channelTolerance={options.ChannelTolerance})"
            );
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"diff ratio <= {options.MaxDiffPixelRatio:0.######} (channelTolerance={options.ChannelTolerance})"
        );
    }

    private static async Task WriteFileEnsuringDirectoryAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
    }
}
