using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using Toobit.Agent.Brain;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Exchange;
using Toobit.Agent.Mcp;

// ─────────────────────────────────────────────────────────────
// Toobit.Agent Host
// Hybrid: MCP Server + optional Autonomous Background Agent
// Built on Toobit.Net (full REST + WebSocket)
// ─────────────────────────────────────────────────────────────

var builder = Host.CreateApplicationBuilder(args);

// Configuration
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables();

builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.SectionName));

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Information);

// Core services
builder.Services.AddToobitExchange();
builder.Services.AddToobitBrain();

// MCP Server (stdio)
var agentOptions = builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new();

if (agentOptions.Mcp.Enabled)
{
    builder.Services.AddToobitMcpTools();
    builder.Services
        .AddMcpServer()
        .WithStdioServerTransport()
        .WithToolsFromAssembly(typeof(Toobit.Agent.Mcp.Tools.MarketTools).Assembly);
}

var host = builder.Build();

var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Toobit.Agent");
logger.LogInformation("Toobit.Agent starting...");
logger.LogInformation("MCP Server: {McpEnabled}", agentOptions.Mcp.Enabled);
logger.LogInformation("Autonomous Agent: {AutoEnabled}", agentOptions.Autonomous.Enabled);

await host.RunAsync();
