using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Dialogs;

#if GRAFT_TEST

/// <summary>
/// One-shot WPF MessageBox arm state for the in-process agent (test seam).
/// </summary>
public static class MessageBoxArm
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, MessageBoxArmResult> AllowedResults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["None"] = MessageBoxArmResult.None,
        ["OK"] = MessageBoxArmResult.OK,
        ["Cancel"] = MessageBoxArmResult.Cancel,
        ["Yes"] = MessageBoxArmResult.Yes,
        ["No"] = MessageBoxArmResult.No,
    };

    private static MessageBoxArmResult? _result;
    private static MessageBoxCapture? _lastCapture;

    /// <summary>
    /// Gets the payload captured from the most recent intercepted <c>MessageBox.Show</c> call, or <see langword="null"/> if none was captured since the last arm or reset.
    /// </summary>
    public static MessageBoxCapture? LastCapture
    {
        get
        {
            lock (Gate)
            {
                return _lastCapture;
            }
        }
    }

    /// <summary>
    /// Arms the next <c>MessageBox.Show</c> to return <paramref name="result"/> (one-shot) and clears any previous capture.
    /// </summary>
    /// <param name="result">
    /// Result name matching <see cref="MessageBoxArmResult"/>: <c>None</c>, <c>OK</c>, <c>Cancel</c>,
    /// <c>Yes</c>, or <c>No</c>.
    /// </param>
    public static void ArmResult(string result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        if (!AllowedResults.TryGetValue(result, out var parsed))
        {
            throw new ArgumentException("result must be one of: None, OK, Cancel, Yes, No.", nameof(result));
        }

        lock (Gate)
        {
            _result = parsed;
            _lastCapture = null;
        }
    }

    /// <summary>
    /// Clears any pending arm and the last captured <c>MessageBox.Show</c> payload (tests and disconnect cleanup).
    /// </summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _result = null;
            _lastCapture = null;
        }
    }

    /// <summary>
    /// Records the payload captured from an intercepted <c>MessageBox.Show</c> call.
    /// </summary>
    /// <param name="capture">Captured MessageBox text, caption, button, and icon.</param>
    public static void RecordCapture(MessageBoxCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        lock (Gate)
        {
            _lastCapture = capture;
        }
    }

    /// <summary>
    /// Tries to consume a pending arm as a validated <see cref="MessageBoxArmResult"/> (one-shot).
    /// </summary>
    /// <param name="result">Armed result when consumed; otherwise <see cref="MessageBoxArmResult.None"/>.</param>
    /// <returns><see langword="true"/> when an arm was consumed; otherwise <see langword="false"/>.</returns>
    public static bool TryConsumeResult(out MessageBoxArmResult result)
    {
        lock (Gate)
        {
            if (_result is null)
            {
                result = MessageBoxArmResult.None;
                return false;
            }

            result = _result.Value;
            _result = null;
            return true;
        }
    }

    /// <summary>
    /// Tries to consume a pending arm (one-shot).
    /// </summary>
    /// <param name="result">Armed result name when consumed.</param>
    /// <returns><see langword="true"/> when an arm was consumed; otherwise <see langword="false"/>.</returns>
    public static bool TryConsume(out string? result)
    {
        if (!TryConsumeResult(out var parsed))
        {
            result = null;
            return false;
        }

        result = parsed.ToString();
        return true;
    }

    /// <summary>
    /// Gets a value indicating whether an arm is currently pending without consuming it.
    /// </summary>
    internal static bool HasPendingArm
    {
        get
        {
            lock (Gate)
            {
                return _result is not null;
            }
        }
    }
}

#endif
