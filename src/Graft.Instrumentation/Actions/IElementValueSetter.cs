using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific <c>setValue</c> action (e.g. TextBox replace).
/// </summary>
public interface IElementValueSetter
{
    /// <summary>
    /// Replaces the value of the element matched by <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Element selector (automationId required).</param>
    /// <param name="value">Replacement text (empty string clears).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable or setValue failed.</exception>
    void SetValue(ElementSelector selector, string value);

    /// <summary>
    /// Replaces the value of the element matched by <paramref name="selector"/> asynchronously, allowing off-dispatcher work such as WebView2 CDP actions.
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="value">Replacement text (empty string clears).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the value update finishes.</returns>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable or setValue failed.</exception>
    Task SetValueAsync(ElementSelector selector, string value, CancellationToken cancellationToken = default)
    {
        SetValue(selector, value);
        return Task.CompletedTask;
    }
}

#endif
