using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Atomic deterministic clock seam MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Pins the app's registered <c>GraftClock</c> to an ISO-8601 UTC timestamp.
    /// </summary>
    /// <param name="utcTime">ISO-8601 UTC timestamp string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_fixed_time")]
    [Description("Pin the app's registered GraftClock (TimeProvider) to an ISO-8601 UTC timestamp.")]
    public partial Task<CallToolResult> SetFixedTime(
        [Description("ISO-8601 UTC timestamp (e.g. 2026-01-01T00:00:00Z).")] string utcTime,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (
                    !DateTimeOffset.TryParse(
                        utcTime,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
                        out var timestamp
                    )
                )
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "utcTime must be a valid ISO-8601 timestamp.");
                }

                await session.SetFixedTimeAsync(timestamp, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["utcTime"] = timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) });
            },
            cancellationToken
        );

    /// <summary>
    /// Advances the app's registered <c>GraftClock</c> by a non-negative delta in milliseconds.
    /// </summary>
    /// <param name="deltaMs">Non-negative duration in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_advance_time")]
    [Description("Advance the app's registered GraftClock (TimeProvider) by deltaMs milliseconds, firing due timers deterministically in order.")]
    public partial Task<CallToolResult> AdvanceTime(
        [Description("Non-negative duration in milliseconds.")] double deltaMs,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (!double.IsFinite(deltaMs) || deltaMs < 0)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "deltaMs must be a non-negative finite number.");
                }

                await session.AdvanceTimeAsync(TimeSpan.FromMilliseconds(deltaMs), cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["deltaMs"] = deltaMs });
            },
            cancellationToken
        );
}
