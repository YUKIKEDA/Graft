namespace Graft.Core.Scenario;

/// <summary>
/// Optional default wait and polling budgets declared at the root of a Scenario document.
/// </summary>
/// <param name="ActionTimeout">Optional default pre-action wait budget. Falls back to <see cref="WaitOptions.DefaultActionTimeout"/> when <see langword="null"/>.</param>
/// <param name="ExpectTimeout">Optional default wait and expect polling budget. Falls back to <see cref="WaitOptions.DefaultExpectTimeout"/> when <see langword="null"/>.</param>
/// <param name="PollInterval">Optional delay between visual tree polls. Falls back to <see cref="WaitOptions.DefaultPollInterval"/> when <see langword="null"/>.</param>
public sealed record ScenarioWaitOptions(TimeSpan? ActionTimeout = null, TimeSpan? ExpectTimeout = null, TimeSpan? PollInterval = null)
{
    /// <summary>
    /// Converts these scenario defaults into a <see cref="WaitOptions"/> instance, applying <see cref="WaitOptions"/> defaults for omitted properties.
    /// </summary>
    /// <returns>Resolved wait options.</returns>
    internal WaitOptions ToWaitOptions() =>
        new()
        {
            ActionTimeout = ActionTimeout ?? WaitOptions.DefaultActionTimeout,
            ExpectTimeout = ExpectTimeout ?? WaitOptions.DefaultExpectTimeout,
            PollInterval = PollInterval ?? WaitOptions.DefaultPollInterval,
        };
}
