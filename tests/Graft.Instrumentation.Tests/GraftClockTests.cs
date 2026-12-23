using System.Text.Json;
using Graft.Instrumentation;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Unit tests for <see cref="GraftClock"/> timer ordering, negative delta rejection, and wire dispatch.
/// </summary>
public sealed class GraftClockTests : IDisposable
{
    private readonly string _pipeName = "graft-clock-" + Guid.NewGuid().ToString("N");

    public GraftClockTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
        GraftClock.ResetRegistrationForTests();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        GraftClock.ResetRegistrationForTests();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// AdvanceTime fires one-shot and periodic ITimer callbacks deterministically in chronological order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - One-shot timer due at 150ms, one-shot timer due at 50ms, and periodic timer due at 100ms every 100ms
    ///
    /// Steps:
    /// - Call AdvanceTime(300ms)
    ///
    /// Expected:
    /// - Callbacks fire in exact order: 50ms, 100ms, 150ms, 200ms, 300ms
    /// - GetUtcNow equals 2026-01-01T00:00:00.300Z
    /// </remarks>
    [Fact]
    public void AdvanceTime_FiresDueTimersInChronologicalOrder()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        var fired = new List<string>();
        using var t150 = clock.CreateTimer(_ => fired.Add($"150@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(150), Timeout.InfiniteTimeSpan);
        using var t50 = clock.CreateTimer(_ => fired.Add($"50@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
        using var tPeriodic = clock.CreateTimer(
            _ => fired.Add($"p@{Ms(clock, start)}"),
            null,
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(100)
        );

        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.Equal(["50@50", "p@100", "150@150", "p@200", "p@300"], fired);
        Assert.Equal(start.AddMilliseconds(300), clock.GetUtcNow());
    }

    /// <summary>
    /// AdvanceTime rejects a negative delta with ArgumentOutOfRangeException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock instance
    ///
    /// Steps:
    /// - Call AdvanceTime with -1ms
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void AdvanceTime_NegativeDelta_ThrowsArgumentOutOfRange()
    {
        var clock = new GraftClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.AdvanceTime(TimeSpan.FromMilliseconds(-1)));
    }

    /// <summary>
    /// Wire clock methods reject unregistered clock and negative deltaMs with action.failed, and drive registered clock when valid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started without registering GraftClock
    ///
    /// Steps:
    /// - Call setFixedTime, advanceTime, and resetClock before registration
    /// - Register GraftClock, send negative advanceTime deltaMs and invalid utcTime
    /// - Send valid setFixedTime, advanceTime, and resetClock
    ///
    /// Expected:
    /// - Unregistered calls, negative deltaMs, and invalid utcTime fail with action.failed
    /// - Valid calls succeed and update GraftClock.GetUtcNow()
    /// </remarks>
    [Fact]
    public async Task PipeDispatch_ValidatesRegistrationAndDelta_AndDrivesClock()
    {
        PipeTestClient.Start(_pipeName);
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var unreg = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "2026-01-01T00:00:00Z" }), "2")
        );
        Assert.False(unreg.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, unreg.Error?.Code);

        var clock = GraftClock.Register();

        var badTime = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "not-a-date" }), "3")
        );
        Assert.False(badTime.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, badTime.Error?.Code);

        var negative = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.AdvanceTime, JsonSerializer.SerializeToElement(new { deltaMs = -10 }), "4")
        );
        Assert.False(negative.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, negative.Error?.Code);

        Assert.True(
            (
                await PipeTestClient.SendAsync(
                    client,
                    Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "2026-06-01T12:00:00Z" }), "5")
                )
            ).Ok
        );
        Assert.True(
            (
                await PipeTestClient.SendAsync(
                    client,
                    Request(ProtocolMethods.AdvanceTime, JsonSerializer.SerializeToElement(new { deltaMs = 500 }), "6")
                )
            ).Ok
        );
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 12, 0, 0, 500, TimeSpan.Zero), clock.GetUtcNow());

        Assert.True((await PipeTestClient.SendAsync(client, Request(ProtocolMethods.ResetClock, null, "7"))).Ok);
        Assert.False(clock.IsFrozen);
    }

    private static int Ms(GraftClock clock, DateTimeOffset start) => (int)(clock.GetUtcNow() - start).TotalMilliseconds;

    private static RequestMessage Request(string method, JsonElement? parameters, string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Method = method,
            Params = parameters,
        };
}
