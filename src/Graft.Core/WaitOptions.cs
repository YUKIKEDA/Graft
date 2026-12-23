namespace Graft.Core;

/// <summary>
/// Timeouts for Core-side wait / expect polling.
/// </summary>
public sealed class WaitOptions
{
    /// <summary>
    /// Gets the default pre-action wait timeout (5 seconds).
    /// </summary>
    public static TimeSpan DefaultActionTimeout { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the default expect timeout (10 seconds).
    /// </summary>
    public static TimeSpan DefaultExpectTimeout { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the default poll interval (100 ms).
    /// </summary>
    public static TimeSpan DefaultPollInterval { get; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the timeout used before actions such as invoke.
    /// </summary>
    public TimeSpan ActionTimeout { get; init; } = DefaultActionTimeout;

    /// <summary>
    /// Gets the timeout used for expect / assert polling.
    /// </summary>
    public TimeSpan ExpectTimeout { get; init; } = DefaultExpectTimeout;

    /// <summary>
    /// Gets the delay between getTree polls.
    /// </summary>
    public TimeSpan PollInterval { get; init; } = DefaultPollInterval;

    /// <summary>
    /// Gets a value indicating whether pointer and invoke actions wait for element bounds to stabilize first (opt-in, default <see langword="false"/>).
    /// </summary>
    public bool RequireStable { get; init; }

    /// <summary>
    /// Gets a value indicating whether pointer and invoke actions verify hit-test occlusion before acting (opt-in, default <see langword="false"/>).
    /// </summary>
    public bool RequireUnoccluded { get; init; }

    /// <summary>
    /// Gets the required consecutive stationary sample count when stability checking is enabled (default 3).
    /// </summary>
    public int StableFrames { get; init; } = 3;

    /// <summary>
    /// Gets the interval between stability samples when stability checking is enabled (default 16 ms).
    /// </summary>
    public TimeSpan StabilitySampleInterval { get; init; } = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// Gets the maximum allowed bounds delta in pixels/DIPs for two samples to count as stationary (default 0.01).
    /// </summary>
    public double StabilityTolerance { get; init; } = 0.01;

    /// <summary>
    /// Gets <see cref="ActionTimeout"/> when it is positive; otherwise <see cref="DefaultActionTimeout"/>.
    /// </summary>
    internal TimeSpan ResolvedActionTimeout => PositiveOrDefault(ActionTimeout, DefaultActionTimeout);

    /// <summary>
    /// Gets <see cref="ExpectTimeout"/> when it is positive; otherwise <see cref="DefaultExpectTimeout"/>.
    /// </summary>
    internal TimeSpan ResolvedExpectTimeout => PositiveOrDefault(ExpectTimeout, DefaultExpectTimeout);

    /// <summary>
    /// Gets <see cref="PollInterval"/> when it is positive; otherwise <see cref="DefaultPollInterval"/>.
    /// </summary>
    internal TimeSpan ResolvedPollInterval => PositiveOrDefault(PollInterval, DefaultPollInterval);

    private static TimeSpan PositiveOrDefault(TimeSpan value, TimeSpan fallback) => value <= TimeSpan.Zero ? fallback : value;
}
