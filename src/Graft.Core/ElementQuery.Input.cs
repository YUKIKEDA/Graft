using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Text input, keyboard chord, and selection operations for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the element is present and actionable, then replaces its value.
    /// For <c>Slider</c>, <paramref name="value"/> is parsed as an invariant-culture double.
    /// </summary>
    /// <param name="value">Replacement text (empty string clears TextBox). Slider: invariant number string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setValue failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SetValueAsync(string value, CancellationToken cancellationToken = default) => SetValueAsync(value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then replaces its value.
    /// For <c>Slider</c>, <paramref name="value"/> is parsed as an invariant-culture double.
    /// </summary>
    /// <param name="value">Replacement text (empty string clears TextBox). Slider: invariant number string.</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setValue failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SetValueAsync(string value, bool redact, CancellationToken cancellationToken = default) =>
        SetValueWithRedactionInfoAsync(value, redact, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types literal text.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when sendKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or sendKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SendKeysAsync(string text, CancellationToken cancellationToken = default) => SendKeysAsync(text, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types literal text.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="text"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when sendKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or sendKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task SendKeysAsync(string text, bool redact, CancellationToken cancellationToken = default) =>
        SendKeysWithRedactionInfoAsync(text, redact, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types text one character at a time.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL). Existing text is left in place.</param>
    /// <param name="delay">Wait between Unicode scalars. Zero still types one scalar per input.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when typeHuman succeeds.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is negative or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="GraftException">Wait, resolve, or typeHuman failed (may include <see cref="GraftException.Report"/>).</exception>
    /// <remarks>
    /// The agent waits on its request thread, so the UI dispatcher can run debounce between characters.
    /// <see cref="SetValueAsync(string, CancellationToken)"/> and <see cref="SendKeysAsync(string, CancellationToken)"/> stay immediate.
    /// </remarks>
    public Task TypeHumanAsync(string text, TimeSpan delay, CancellationToken cancellationToken = default) =>
        TypeHumanAsync(text, delay, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then types text one character at a time.
    /// </summary>
    /// <param name="text">Literal text (no chord DSL). Existing text is left in place.</param>
    /// <param name="delay">Wait between Unicode scalars. Zero still types one scalar per input.</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="text"/> in logs, timelines, and failure reports. <c>PasswordBox</c> targets are always redacted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when typeHuman succeeds.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is negative or longer than <see cref="int.MaxValue"/> milliseconds.</exception>
    /// <exception cref="GraftException">Wait, resolve, or typeHuman failed (may include <see cref="GraftException.Report"/>).</exception>
    /// <remarks>
    /// The agent waits on its request thread, so the UI dispatcher can run debounce between characters.
    /// <see cref="SetValueAsync(string, CancellationToken)"/> and <see cref="SendKeysAsync(string, CancellationToken)"/> stay immediate.
    /// </remarks>
    public Task TypeHumanAsync(string text, TimeSpan delay, bool redact, CancellationToken cancellationToken = default) =>
        TypeHumanWithRedactionInfoAsync(text, delay, redact, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then pastes <paramref name="text"/> via the clipboard without SendInput.
    /// </summary>
    /// <param name="text">Text to place on the clipboard and paste.</param>
    /// <param name="options">Optional clipboard-restore and redaction settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when paste succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or paste failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task PasteAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default) =>
        PasteWithRedactionInfoAsync(text, options, cancellationToken);

    /// <summary>
    /// Waits until the element is present and actionable, then presses one keyboard chord.
    /// </summary>
    /// <param name="keys">Chord DSL (e.g. <c>Control+A</c>, <c>Delete</c>). One call = one chord.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when pressKeys succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, invalid chord, or pressKeys failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task PressAsync(string keys, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);

        try
        {
            _ = KeyChordParser.Parse(keys);
        }
        catch (ArgumentException ex)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
        }

        return RunActionAsync(
            FailureSteps.PressKeys,
            id => _session.Connection.PressKeysAsync(id, keys, cancellationToken),
            cancellationToken,
            expected: keys,
            detail: id => $"{id}={keys}"
        );
    }

    /// <summary>
    /// Waits until the list/combo is actionable, then selects the item at
    /// <paramref name="index"/> (auto scroll/realize when needed).
    /// </summary>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or select failed.</exception>
    public Task SelectAsync(int index, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return RunActionAsync(
            FailureSteps.Select,
            id => _session.Connection.SelectAsync(id, index, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{index}]"
        );
    }

    /// <summary>
    /// Waits until the list/combo is actionable, then selects the item whose name equals
    /// <paramref name="key"/>.
    /// </summary>
    /// <param name="key">Item display / automation name (ordinal).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or select failed.</exception>
    public Task SelectAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RunActionAsync(
            FailureSteps.Select,
            id => _session.Connection.SelectByKeyAsync(id, key, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[key={key}]"
        );
    }

    /// <summary>
    /// Waits until the TreeView is actionable, then expands along a slash-separated AutomationId
    /// path and selects the leaf.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId segments (root TreeView not included).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectTree succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectTree failed.</exception>
    public Task SelectTreeAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunActionAsync(
            FailureSteps.SelectTree,
            id => _session.Connection.SelectTreeAsync(id, path, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{path}"
        );
    }

    /// <summary>
    /// Waits until the ListBox or DataGrid is actionable, then replaces multi-selection with
    /// <paramref name="indexes"/> (auto scroll/realize when needed). Empty clears.
    /// </summary>
    /// <param name="indexes">Zero-based item indexes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMany succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectMany failed.</exception>
    public Task SelectManyAsync(IReadOnlyList<int> indexes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        foreach (var index in indexes)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(indexes), index, "Indexes must be zero or positive.");
            }
        }

        return RunActionAsync(
            FailureSteps.SelectMany,
            id => _session.Connection.SelectManyAsync(id, indexes, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{string.Join(',', indexes)}]"
        );
    }

    /// <summary>
    /// Waits until the menu root is actionable, then selects a slash-separated AutomationId path.
    /// </summary>
    /// <param name="path">Slash-separated AutomationId segments (this query is the Menu / ContextMenu root).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMenu succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or selectMenu failed.</exception>
    public Task SelectMenuAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunActionAsync(
            FailureSteps.SelectMenu,
            id => _session.Connection.SelectMenuAsync(id, path, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{path}"
        );
    }

    internal Task<bool> SetValueWithRedactionInfoAsync(string value, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return RunTextInputAsync(
            FailureSteps.SetValue,
            id => _session.Connection.SetValueAsync(id, value, cancellationToken),
            value,
            redact,
            static (id, displayed) => $"{id}={displayed}",
            cancellationToken
        );
    }

    internal Task<bool> SendKeysWithRedactionInfoAsync(string text, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunTextInputAsync(
            FailureSteps.SendKeys,
            id => _session.Connection.SendKeysAsync(id, text, cancellationToken),
            text,
            redact,
            static (id, displayed) => $"{id}={displayed}",
            cancellationToken
        );
    }

    internal Task<bool> TypeHumanWithRedactionInfoAsync(string text, TimeSpan delay, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (delay < TimeSpan.Zero || delay.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(delay));
        }

        var delayMs = (int)delay.TotalMilliseconds;
        return RunTextInputAsync(
            FailureSteps.TypeHuman,
            id => _session.Connection.TypeHumanAsync(id, text, delayMs, cancellationToken),
            text,
            redact,
            (id, displayed) => $"{id}={displayed};delayMs={delayMs}",
            cancellationToken
        );
    }

    internal Task<bool> PasteWithRedactionInfoAsync(string text, PasteOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var restoreClipboard = options?.RestoreClipboard ?? true;
        var redact = options?.Redact ?? false;
        return RunTextInputAsync(
            FailureSteps.Paste,
            id => _session.Connection.PasteAsync(id, text, restoreClipboard, cancellationToken),
            text,
            redact,
            (id, displayed) => restoreClipboard ? $"{id}={displayed}" : $"{id}={displayed};restoreClipboard=false",
            cancellationToken
        );
    }

    private async Task<bool> RunTextInputAsync(
        string step,
        Func<SelectorQuery, Task> send,
        string input,
        bool redact,
        Func<string, string, string> detail,
        CancellationToken cancellationToken
    )
    {
        if (_call.Value is null)
        {
            return await InCallAsync(() => RunTextInputAsync(step, send, input, redact, detail, cancellationToken)).ConfigureAwait(false);
        }

        var (target, node) = await RequireTargetNodeAsync(cancellationToken).ConfigureAwait(false);
        var shouldRedact = redact || string.Equals(node.ControlType, "PasswordBox", StringComparison.Ordinal);
        if (shouldRedact)
        {
            Scenario.ScenarioExecutionScope.Current?.RecordRedactedSecret(input);
        }

        var recorded = shouldRedact ? OperationLog.RedactedValue : input;
        var label = DescribeQuery(target);
        try
        {
            await send(target).ConfigureAwait(false);
            await RecordSuccessAsync(step, detail(label, recorded), cancellationToken).ConfigureAwait(false);
            return shouldRedact;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            var message = shouldRedact ? ScrubSecret(ex.Message, input) : ex.Message;
            var inner = shouldRedact ? null : ex;
            throw await CreateFailureAsync(
                    ex.Code,
                    message,
                    step,
                    expected: recorded,
                    cancellationToken: cancellationToken,
                    innerException: inner,
                    redactDiagnostics: shouldRedact
                )
                .ConfigureAwait(false);
        }
    }
}
