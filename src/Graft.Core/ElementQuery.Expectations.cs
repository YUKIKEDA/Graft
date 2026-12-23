using System.Globalization;
using System.Text.RegularExpressions;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Property and text expectation assertions for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the element's <c>name</c> equals <paramref name="expectedName"/>.
    /// </summary>
    /// <param name="expectedName">Expected tree node name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the name differs after the element is found;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// Includes <see cref="GraftException.Report"/> with diagnostics attachments when available.
    /// </exception>
    public Task<TreeNode> ExpectNameAsync(string expectedName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedName);
        return ExpectAsync(
            FailureSteps.ExpectName,
            expectedName,
            node => (string.Equals(node.Name, expectedName, StringComparison.Ordinal), node.Name),
            actual => $"Expected name '{expectedName}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name '{expectedName}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's tree <c>selected</c> equals <paramref name="expectedSelected"/>.
    /// </summary>
    /// <param name="expectedSelected">Expected selection state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectSelectedAsync(bool expectedSelected, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedSelected, static node => node.Selected, FailureSteps.ExpectSelected, "selected", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>expanded</c> equals <paramref name="expectedExpanded"/>.
    /// </summary>
    /// <param name="expectedExpanded">Expected expand state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectExpandedAsync(bool expectedExpanded, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedExpanded, static node => node.Expanded, FailureSteps.ExpectExpanded, "expanded", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>checked</c> equals <paramref name="expectedChecked"/>.
    /// </summary>
    /// <param name="expectedChecked">Expected checked state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectCheckedAsync(bool expectedChecked, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedChecked, static node => node.Checked, FailureSteps.ExpectChecked, "checked", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>enabled</c> equals <paramref name="expectedEnabled"/>.
    /// </summary>
    /// <param name="expectedEnabled">Expected enabled state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectEnabledAsync(bool expectedEnabled, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedEnabled, static node => (bool?)node.Enabled, FailureSteps.ExpectEnabled, "enabled", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>visible</c> equals <paramref name="expectedVisible"/>.
    /// </summary>
    /// <param name="expectedVisible">Expected visible state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectVisibleAsync(bool expectedVisible, CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expectedVisible, static node => (bool?)node.Visible, FailureSteps.ExpectVisible, "visible", cancellationToken);

    /// <summary>
    /// Waits until the element's tree <c>focused</c> is <c>true</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the state differs;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectFocusedAsync(CancellationToken cancellationToken = default) =>
        ExpectBoolPropertyAsync(expected: true, static node => node.Focused, FailureSteps.ExpectFocused, "focused", cancellationToken);

    /// <summary>
    /// Waits until the element's <c>name</c> contains <paramref name="substring"/>.
    /// </summary>
    /// <param name="substring">Expected non-empty ordinal substring.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public Task<TreeNode> ExpectNameContainsAsync(string substring, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(substring);
        return ExpectAsync(
            FailureSteps.ExpectNameContains,
            substring,
            node => (node.Name.Contains(substring, StringComparison.Ordinal), node.Name),
            actual => $"Expected name to contain '{substring}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name containing '{substring}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's <c>name</c> matches <paramref name="pattern"/>.
    /// </summary>
    /// <param name="pattern">.NET regular expression pattern.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    public async Task<TreeNode> ExpectNameMatchesAsync(string pattern, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        if (_call.Value is null)
        {
            return await InCallAsync(() => ExpectNameMatchesAsync(pattern, cancellationToken)).ConfigureAwait(false);
        }

        var regex = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline, NameMatchTimeout);
        try
        {
            return await ExpectAsync(
                    FailureSteps.ExpectNameMatches,
                    pattern,
                    node => (regex.IsMatch(node.Name), node.Name),
                    actual => $"Expected name to match /{pattern}/ but was '{actual}'.",
                    seconds =>
                        string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for name matching /{pattern}/."),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ActionTimeout,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Regex /{pattern}/ timed out after {NameMatchTimeout.TotalSeconds:0.###}s while matching element name."
                    ),
                    FailureSteps.ExpectNameMatches,
                    expected: pattern,
                    actual: ex.Input,
                    timedOut: true,
                    treeRoot: Call.SuccessRoot,
                    innerException: ex,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until the element's tree <c>value</c> equals <paramref name="expectedValue"/>.
    /// </summary>
    /// <param name="expectedValue">Expected tree value (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the value differs or is not applicable;
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectValueAsync(string expectedValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedValue);
        return ExpectAsync(
            FailureSteps.ExpectValue,
            expectedValue,
            node => (node.Value is not null && string.Equals(node.Value, expectedValue, StringComparison.Ordinal), node.Value ?? "n/a"),
            actual => $"Expected value '{expectedValue}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for value '{expectedValue}'."),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the element's open ToolTip display text equals <paramref name="expectedToolTip"/>.
    /// </summary>
    /// <param name="expectedToolTip">Expected ToolTip text (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched node when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when a mismatched ToolTip is observed until timeout, or
    /// <c>action.timeout</c> when the element never qualifies in time.
    /// </exception>
    public Task<TreeNode> ExpectToolTipAsync(string expectedToolTip, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedToolTip);
        return ExpectAsync(
            FailureSteps.ExpectToolTip,
            expectedToolTip,
            node => (node.ToolTip is not null && string.Equals(node.ToolTip, expectedToolTip, StringComparison.Ordinal), node.ToolTip ?? "n/a"),
            actual => $"Expected toolTip '{expectedToolTip}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for toolTip '{expectedToolTip}'."),
            cancellationToken
        );
    }

    private Task<TreeNode> ExpectBoolPropertyAsync(
        bool expected,
        Func<TreeNode, bool?> getter,
        string step,
        string propertyName,
        CancellationToken cancellationToken
    )
    {
        var expectedText = expected ? "true" : "false";
        return ExpectAsync(
            step,
            expectedText,
            node =>
            {
                var actual = getter(node);
                var text = actual is null ? "n/a" : (actual.Value ? "true" : "false");
                return (actual is { } value && value == expected, text);
            },
            actual => $"Expected {propertyName} '{expectedText}' but was '{actual}'.",
            seconds => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds:0.###}s waiting for {propertyName} '{expectedText}'."),
            cancellationToken
        );
    }

    private async Task<TreeNode> ExpectAsync(
        string step,
        string expected,
        Func<TreeNode, (bool Ok, string? Actual)> check,
        Func<string, string> mismatchMessage,
        Func<double, string> timeoutMessage,
        CancellationToken cancellationToken
    )
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => ExpectAsync(step, expected, check, mismatchMessage, timeoutMessage, cancellationToken))
                .ConfigureAwait(false);
        }

        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        string? lastActual = null;
        TreeNode? lastRoot = null;
        var sawElement = false;
        TreeNode? matched = null;
        var found = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                        lastRoot = tree.Root;
                        var node = ResolveNode(tree.Root);
                        sawElement = true;
                        var (ok, actual) = check(node);
                        if (ok)
                        {
                            await RecordSuccessAsync(step, expected, ct).ConfigureAwait(false);
                            matched = node;
                            return true;
                        }

                        lastActual = actual;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        // Still waiting for the element to appear / tree to be ready.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (found)
        {
            return matched!;
        }

        if (sawElement && lastActual is not null)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ExpectFailed,
                    mismatchMessage(lastActual),
                    step,
                    expected: expected,
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                timeoutMessage(timeout.TotalSeconds),
                step,
                expected: expected,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }
}
