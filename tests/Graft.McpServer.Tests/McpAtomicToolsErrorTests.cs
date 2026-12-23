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

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
