using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

var builder = Host.CreateApplicationBuilder(args);

// MCP stdio uses stdout for protocol frames; keep logs on stderr.
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services.AddSingleton<GraftSessionHub>();
builder.Services.AddSingleton<GraftAtomicTools>();
builder.Services.AddSingleton<GraftRunScenarioTool>();
builder.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly();

await builder.Build().RunAsync().ConfigureAwait(false);
