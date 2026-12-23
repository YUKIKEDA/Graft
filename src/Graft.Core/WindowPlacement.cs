using System.Diagnostics;
using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Best-effort helper to apply optional initial window bounds over IPC after connect.
/// </summary>
internal static class WindowPlacement
{
    /// <summary>
    /// Default budget spent waiting for a main window to appear after connect.
    /// </summary>
    internal static readonly TimeSpan DefaultRetryTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// Validates initial window dimensions and ensures size and position coordinates are provided in pairs.
    /// </summary>
    /// <param name="options">Launch options carrying optional initial window geometry.</param>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="LaunchOptions.InitialWindowWidth"/> or <see cref="LaunchOptions.InitialWindowHeight"/> is not positive.</exception>
    /// <exception cref="ArgumentException">Only one member of the width/height pair or X/Y pair is specified.</exception>
    public static void ValidateInitialBounds(LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.InitialWindowWidth is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "InitialWindowWidth must be positive when specified.");
        }

        if (options.InitialWindowHeight is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "InitialWindowHeight must be positive when specified.");
        }

        if ((options.InitialWindowWidth is null) != (options.InitialWindowHeight is null))
        {
            throw new ArgumentException(
                "InitialWindowWidth and InitialWindowHeight must both be specified when setting initial window size.",
                nameof(options)
            );
        }

        if ((options.InitialWindowX is null) != (options.InitialWindowY is null))
        {
            throw new ArgumentException(
                "InitialWindowX and InitialWindowY must both be specified when setting initial window position.",
                nameof(options)
            );
        }
    }

    /// <summary>
    /// Resizes and/or moves the target window over <paramref name="connection"/> when initial bounds are configured.
    /// </summary>
    /// <param name="connection">Connected agent session targeting the live app process.</param>
    /// <param name="options">Launch options carrying optional initial window geometry.</param>
    /// <param name="retryTimeout">Optional time budget for retrying while the agent reports <c>window.notFound</c> during startup.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when configured bounds were applied; <see langword="false"/> when none were configured or no window appeared before <paramref name="retryTimeout"/> elapsed.</returns>
    public static async Task<bool> TryApplyInitialBoundsAsync(
        AgentConnection connection,
        LaunchOptions options,
        TimeSpan? retryTimeout = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ValidateInitialBounds(options);

        var hasSize = options.InitialWindowWidth is not null && options.InitialWindowHeight is not null;
        var hasMove = options.InitialWindowX is not null && options.InitialWindowY is not null;
        if (!hasSize && !hasMove)
        {
            return false;
        }

        var deadline = retryTimeout is null ? DefaultRetryTimeout : (retryTimeout.Value > TimeSpan.Zero ? retryTimeout.Value : TimeSpan.Zero);
        var started = Stopwatch.GetTimestamp();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (hasSize)
                {
                    await connection
                        .ResizeWindowAsync(
                            options.InitialWindowWidth!.Value,
                            options.InitialWindowHeight!.Value,
                            cancellationToken: cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                if (hasMove)
                {
                    await connection
                        .MoveWindowAsync(options.InitialWindowX!.Value, options.InitialWindowY!.Value, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            }
            catch (GraftException ex) when (ex.Code == GraftErrorCodes.WindowNotFound)
            {
                var remaining = deadline - Stopwatch.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero)
                {
                    return false;
                }

                await Task.Delay(remaining < PollInterval ? remaining : PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
