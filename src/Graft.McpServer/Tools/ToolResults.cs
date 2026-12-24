using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tools;

/// <summary>
/// Shared JSON <see cref="CallToolResult"/> helpers for Graft MCP tools.
/// </summary>
internal static class ToolResults
{
    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    public static CallToolResult Ok(JsonObject payload)
    {
        payload["ok"] = true;
        return Text(payload.ToJsonString(JsonOptions), isError: false);
    }

    public static CallToolResult Error(JsonObject payload)
    {
        payload["ok"] = false;
        return Text(payload.ToJsonString(JsonOptions), isError: true);
    }

    public static CallToolResult Error(string code, string message, FailureReport? report = null)
    {
        var node = new JsonObject
        {
            ["ok"] = false,
            ["code"] = code,
            ["message"] = message,
        };

        if (report is not null)
        {
            node["report"] = JsonSerializer.SerializeToNode(report, FailureReportJson.Options);
        }

        return Text(node.ToJsonString(JsonOptions), isError: true);
    }

    public static CallToolResult FromException(GraftException ex) => Error(ex.Code, ex.Message, ex.Report);

    private static CallToolResult Text(string text, bool isError) => new() { IsError = isError, Content = [new TextContentBlock { Text = text }] };

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            WriteIndented = false,
            MaxDepth = 256,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
