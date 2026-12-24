using System.Globalization;
using Graft.Core.Diagnostics;
using Graft.Core.Imaging;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Visibility, text, value, multi-element count, and screenshot queries for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the element is present and returns its display text (<see cref="TreeNode.Name"/>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The element name/text.</returns>
    public async Task<string> GetTextAsync(CancellationToken cancellationToken = default)
    {
        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        return node.Name;
    }

    /// <summary>
    /// Waits until the element is present and returns its value (<see cref="TreeNode.Value"/>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The element value, or <see langword="null"/> when unavailable.</returns>
    public async Task<string?> GetValueAsync(CancellationToken cancellationToken = default)
    {
        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        return node.Value;
    }

    /// <summary>
    /// Counts all elements currently matching this query (including chained relative steps).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of matched nodes in the current visual tree snapshot.</returns>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var nodes = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return nodes.Count;
    }

    /// <summary>
    /// Returns all elements currently matching this query in tree order (including chained relative steps).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matched nodes from the current visual tree snapshot.</returns>
    public async Task<IReadOnlyList<TreeNode>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
        return ResolveAllNodes(tree.Root);
    }

    /// <summary>
    /// Returns the display names (<see cref="TreeNode.Name"/>) of all elements currently matching this query in tree order.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Display names of matched nodes from the current visual tree snapshot.</returns>
    public async Task<IReadOnlyList<string>> GetAllNamesAsync(CancellationToken cancellationToken = default)
    {
        var nodes = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return nodes.Select(static node => node.Name).ToList();
    }

    /// <summary>
    /// Returns the values (<see cref="TreeNode.Value"/>) of all elements currently matching this query in tree order.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Values of matched nodes from the current visual tree snapshot (<see langword="null"/> where unavailable).</returns>
    public async Task<IReadOnlyList<string?>> GetAllValuesAsync(CancellationToken cancellationToken = default)
    {
        var nodes = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return nodes.Select(static node => node.Value).ToList();
    }

    /// <summary>
    /// Waits until the number of elements matching this query equals <paramref name="expectedCount"/>.
    /// </summary>
    /// <param name="expectedCount">Expected number of matching elements (must be >= 0).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the matching count equals <paramref name="expectedCount"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the observed count differs at timeout;
    /// <c>action.timeout</c> when no tree snapshot could be evaluated before timeout.
    /// </exception>
    public Task ExpectCountAsync(int expectedCount, CancellationToken cancellationToken = default) =>
        ExpectCountAsync(expectedCount, waitOptions: null, cancellationToken);

    /// <summary>
    /// Waits until the number of elements matching this query equals <paramref name="expectedCount"/>.
    /// </summary>
    /// <param name="expectedCount">Expected number of matching elements (must be >= 0).</param>
    /// <param name="waitOptions">Optional wait timeout / poll overrides; falls back to session <see cref="GraftSession.WaitOptions"/> when null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the matching count equals <paramref name="expectedCount"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedCount"/> is negative.</exception>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the observed count differs at timeout;
    /// <c>action.timeout</c> when no tree snapshot could be evaluated before timeout.
    /// </exception>
    public async Task ExpectCountAsync(int expectedCount, WaitOptions? waitOptions, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await ExpectCountAsync(expectedCount, waitOptions, cancellationToken).ConfigureAwait(false);
                    return true;
                })
                .ConfigureAwait(false);
            return;
        }

        var timeout = waitOptions?.ResolvedExpectTimeout ?? _session.WaitOptions.ResolvedExpectTimeout;
        var poll = waitOptions?.ResolvedPollInterval ?? _session.WaitOptions.ResolvedPollInterval;
        var expectedText = expectedCount.ToString(CultureInfo.InvariantCulture);
        int? lastActual = null;
        TreeNode? lastRoot = null;
        var matched = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var count = ResolveAllNodes(tree.Root).Count;
                        if (count == expectedCount)
                        {
                            Call.SuccessRoot = tree.Root;
                            await RecordSuccessAsync(FailureSteps.ExpectCount, expectedText, ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual = count;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ActionFailed)
                    {
                        // Keep polling while the tree is transiently unavailable.
                        return false;
                    }
                },
                cancellationToken,
                poll
            )
            .ConfigureAwait(false);

        if (matched)
        {
            return;
        }

        if (lastActual is { } actualCount)
        {
            var actualText = actualCount.ToString(CultureInfo.InvariantCulture);
            throw await CreateFailureAsync(
                    GraftErrorCodes.ExpectFailed,
                    $"Expected count '{expectedText}' but was '{actualText}'.",
                    FailureSteps.ExpectCount,
                    expected: expectedText,
                    actual: actualText,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for count '{expectedText}'."),
                FailureSteps.ExpectCount,
                expected: expectedText,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Returns whether the element is currently present and visible (without waiting).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if found and visible; <see langword="false"/> if not found or hidden.</returns>
    public async Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => IsVisibleAsync(cancellationToken)).ConfigureAwait(false);
        }

        try
        {
            var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
            var node = ResolveNode(tree.Root, allowHeal: false);
            return node.Visible;
        }
        catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns whether the element is currently present and enabled (without waiting).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if found and enabled; <see langword="false"/> if not found or disabled.</returns>
    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => IsEnabledAsync(cancellationToken)).ConfigureAwait(false);
        }

        try
        {
            var tree = await _session.Connection.GetTreeAsync(cancellationToken).ConfigureAwait(false);
            var node = ResolveNode(tree.Root, allowHeal: false);
            return node.Enabled;
        }
        catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// Waits until the element is present (<see cref="WaitForAsync"/> / ExpectTimeout), then captures a PNG clip of it.
    /// Open ToolTips and Popup overlays of this element or its descendants are composited in screen space.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">Wait, resolve, or screenshot failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task<Screenshot> ScreenshotAsync(CancellationToken cancellationToken = default) => ScreenshotAsync(options: null, cancellationToken);

    /// <summary>
    /// Waits until the element is present (<see cref="WaitForAsync"/> / ExpectTimeout), then captures a PNG clip of it with optional padding, background, and atomic target bounds.
    /// Open ToolTips and Popup overlays of this element or its descendants are composited in screen space.
    /// </summary>
    /// <param name="options">Optional capture options (targets, padding, background).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta, DPI, optional bounds, and PNG bytes.</returns>
    /// <exception cref="GraftException">Wait, resolve, or screenshot failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<Screenshot> ScreenshotAsync(ScreenshotCaptureOptions? options, CancellationToken cancellationToken = default)
    {
        _ = AgentConnection.ValidateScreenshotCaptureOptions(options);
        if (_call.Value is null)
        {
            return await InCallAsync(() => ScreenshotAsync(options, cancellationToken)).ConfigureAwait(false);
        }

        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        var target = TargetFor(node);
        try
        {
            var (meta, pngBytes) = await _session.Connection.ScreenshotAsync(target, options, cancellationToken).ConfigureAwait(false);
            var shot = new Screenshot(
                meta.Format,
                meta.Width,
                meta.Height,
                pngBytes,
                meta.PixelWidth,
                meta.PixelHeight,
                meta.DpiX,
                meta.DpiY,
                meta.Bounds,
                meta.Obstacles
            );
            await RecordSuccessAsync(FailureSteps.Screenshot, $"{shot.Width}x{shot.Height}:{pngBytes.Length}", cancellationToken, pngBytes)
                .ConfigureAwait(false);
            return shot;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await CreateFailureAsync(ex.Code, ex.Message, FailureSteps.Screenshot, cancellationToken: cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until the element is present, captures a PNG clip of it, and compares it against <paramref name="baselinePath"/>.
    /// </summary>
    /// <param name="baselinePath">Path to the baseline PNG file.</param>
    /// <param name="options">Optional pixel-diff thresholds, mask regions, baseline-update mode, artifact directory, and capture options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pixel comparison result.</returns>
    /// <exception cref="ArgumentException"><paramref name="baselinePath"/> or <see cref="ScreenshotExpectOptions.DiffOutputDirectory"/> is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">One or more option values are out of range or non-finite.</exception>
    /// <exception cref="GraftException">
    /// Thrown with <see cref="GraftErrorCodes.ExpectFailed"/> when the baseline is missing, dimensions differ, or pixel diff exceeds the configured threshold.
    /// </exception>
    public async Task<ScreenshotDiffResult> ExpectScreenshotAsync(
        string baselinePath,
        ScreenshotExpectOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var validated = ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(baselinePath, options);
        if (_call.Value is null)
        {
            return await InCallAsync(() => ExpectScreenshotAsync(baselinePath, validated, cancellationToken)).ConfigureAwait(false);
        }

        var node = await WaitForCoreAsync(recordSuccess: false, cancellationToken).ConfigureAwait(false);
        var target = TargetFor(node);
        byte[] pngBytes;
        try
        {
            (_, pngBytes) = await _session.Connection.ScreenshotAsync(target, validated.CaptureOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await CreateFailureAsync(
                    ex.Code,
                    ex.Message,
                    FailureSteps.ExpectScreenshot,
                    cancellationToken: cancellationToken,
                    innerException: ex
                )
                .ConfigureAwait(false);
        }

        var evaluation = await ScreenshotExpectEvaluator.EvaluateAsync(baselinePath, pngBytes, validated, cancellationToken).ConfigureAwait(false);
        if (evaluation.Success is { } result)
        {
            var detail = result.BaselineUpdated
                ? $"updated:{result.Width}x{result.Height}"
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{result.Width}x{result.Height};diff={result.DiffPixelCount}/{result.TotalPixelCount}"
                );
            await RecordSuccessAsync(FailureSteps.ExpectScreenshot, detail, cancellationToken, pngBytes).ConfigureAwait(false);
            return result;
        }

        throw await CreateFailureAsync(
                evaluation.FailureCode!,
                evaluation.FailureMessage!,
                FailureSteps.ExpectScreenshot,
                expected: evaluation.Expected,
                actual: evaluation.Actual,
                innerException: evaluation.InnerException,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }
}
