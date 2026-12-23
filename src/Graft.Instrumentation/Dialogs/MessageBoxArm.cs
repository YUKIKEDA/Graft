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

    /// <summary>
    /// Arms the next <c>MessageBox.Show</c> to return <paramref name="result"/> (one-shot).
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
        }
    }

    /// <summary>
    /// Clears any pending arm without consuming (tests).
    /// </summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _result = null;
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
