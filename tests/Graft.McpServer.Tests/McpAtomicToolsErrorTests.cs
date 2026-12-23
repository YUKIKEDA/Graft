using System.Text.Json;
using Graft.Core;
using Graft.McpServer.Tools;
using Graft.Protocol;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Error-mapping tests for <see cref="GraftAtomicTools"/>.
/// </summary>
public sealed class McpAtomicToolsErrorTests
{
    /// <summary>
    /// InvokeGuardedAsync maps ArgumentException and ArgumentNullException to structured error payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Delegates throwing ArgumentException and ArgumentNullException
    ///
    /// Steps:
    /// - Pass each delegate to GraftAtomicTools.InvokeGuardedAsync
    ///
    /// Expected:
    /// - Both return IsError true with ok=false, code=action.failed, and the exception message
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_ArgumentExceptions_ReturnsStructuredError()
    {
        var argResult = await GraftAtomicTools.InvokeGuardedAsync(() =>
            Task.FromException<CallToolResult>(new ArgumentException("At least one of title or automationId must be provided."))
        );

        Assert.True(argResult.IsError);
        using (var doc = JsonDocument.Parse(GetText(argResult)))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("title or automationId", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        var nullArgResult = await GraftAtomicTools.InvokeGuardedAsync(() => Task.FromException<CallToolResult>(new ArgumentNullException("indexes")));

        Assert.True(nullArgResult.IsError);
        using (var doc = JsonDocument.Parse(GetText(nullArgResult)))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("indexes", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// InvokeGuardedAsync preserves GraftException error codes and messages.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Delegate throwing GraftException with selector.invalid
    ///
    /// Steps:
    /// - Pass the delegate to GraftAtomicTools.InvokeGuardedAsync
    ///
    /// Expected:
    /// - Returns IsError true with ok=false, code=selector.invalid, and the exception message
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_GraftException_PreservesCodeAndMessage()
    {
        var result = await GraftAtomicTools.InvokeGuardedAsync(() =>
            Task.FromException<CallToolResult>(new GraftException(GraftErrorCodes.SelectorInvalid, "bad selector"))
        );

        Assert.True(result.IsError);
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.SelectorInvalid, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal("bad selector", doc.RootElement.GetProperty("message").GetString());
    }

    /// <summary>
    /// ResolveLaunchTimeout accepts null or finite positive durations and rejects invalid values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid cases: null (default), 12.5 seconds
    /// - Invalid cases: 0, -5, NaN, PositiveInfinity, NegativeInfinity, double.MaxValue
    ///
    /// Steps:
    /// - Call GraftAtomicTools.ResolveLaunchTimeout for valid and invalid values
    ///
    /// Expected:
    /// - Null returns LaunchOptions.DefaultTimeout and 12.5 returns 12.5s
    /// - Each invalid value throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(0d)]
    [InlineData(-5d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    public void ResolveLaunchTimeout_InvalidValues_ThrowsArgumentOutOfRangeException(double seconds)
    {
        Assert.Equal(LaunchOptions.DefaultTimeout, GraftAtomicTools.ResolveLaunchTimeout(null));
        Assert.Equal(TimeSpan.FromSeconds(12.5), GraftAtomicTools.ResolveLaunchTimeout(12.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveLaunchTimeout(seconds));
    }

    /// <summary>
    /// ResolveGetTreeLimits applies defaults and enforces hard depth and maxNodes ceilings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Server ceilings MaxGetTreeDepth=25 and MaxGetTreeMaxNodes=2000
    ///
    /// Steps:
    /// - Call ResolveGetTreeLimits with null/null and valid custom limits
    /// - Call ResolveGetTreeLimits with out-of-range depth (-1, 26) and maxNodes (0, -1, 2001)
    ///
    /// Expected:
    /// - Null/null returns (25, 2000) and custom values pass through
    /// - Out-of-range arguments throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void ResolveGetTreeLimits_ValidAndOutOfRange_EnforcesCeilings()
    {
        Assert.Equal((GraftAtomicTools.MaxGetTreeDepth, GraftAtomicTools.MaxGetTreeMaxNodes), GraftAtomicTools.ResolveGetTreeLimits(null, null));
        Assert.Equal((0, 1), GraftAtomicTools.ResolveGetTreeLimits(0, 1));
        Assert.Equal((10, 500), GraftAtomicTools.ResolveGetTreeLimits(10, 500));

        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(-1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(GraftAtomicTools.MaxGetTreeDepth + 1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, GraftAtomicTools.MaxGetTreeMaxNodes + 1));
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
