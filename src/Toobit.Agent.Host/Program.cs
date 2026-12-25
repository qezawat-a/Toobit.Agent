using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using ModelContextProtocol.Server;
using Toobit.Agent.Brain;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Agent.Exchange;
using Toobit.Agent.Mcp;

// ─────────────────────────────────────────────────────────────
// Toobit.Agent Host
// Hybrid: MCP Server + Autonomous Background Agent + Telegram/CLI chat
// Built on Toobit.Net (full REST + WebSocket)
// ─────────────────────────────────────────────────────────────

var cliMode = args.Any(a => a is "--cli" or "--chat" or "-i");
var hostArgs = args.Where(a => a is not ("--cli" or "--chat" or "-i")).ToArray();

var builder = Host.CreateApplicationBuilder(hostArgs);

// Configuration
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables();

// Accept the classic Telegram environment variable names as fallbacks so an
// existing Railway/Telegram setup can be reused without renaming variables.
var legacyOverrides = new Dictionary<string, string?>();
void MapLegacy(string envName, string configKey)
{
    if (!string.IsNullOrWhiteSpace(builder.Configuration[configKey]))
        return;
    var value = Environment.GetEnvironmentVariable(envName);
    if (!string.IsNullOrWhiteSpace(value))
        legacyOverrides[configKey] = value;
}
MapLegacy("TELEGRAM_BOT_TOKEN", "Agent:Telegram:BotToken");
MapLegacy("TELEGRAM_ALLOWED_USER_IDS", "Agent:Telegram:AllowedUserIds");
MapLegacy("TELEGRAM_API_URL", "Agent:Telegram:ApiUrl");
MapLegacy("TELEGRAM_PROXY", "Agent:Telegram:Proxy");
if (legacyOverrides.Count > 0)
    builder.Configuration.AddInMemoryCollection(legacyOverrides);

builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.SectionName));

// Logging (stderr, so stdout stays clean for MCP stdio)
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Information);

// Core services
builder.Services.AddToobitExchange();
builder.Services.AddToobitBrain(registerBackgroundServices: !cliMode);

// MCP Server (stdio)
var agentOptions = builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new();

if (!cliMode && agentOptions.Mcp.Enabled)
{
    builder.Services.AddToobitMcpTools();
    builder.Services
        .AddMcpServer()
        .WithStdioServerTransport()
        .WithToolsFromAssembly(typeof(Toobit.Agent.Mcp.Tools.MarketTools).Assembly);
}

var host = builder.Build();

if (cliMode)
{
    await RunCliAsync(host.Services);
    return;
}

var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Toobit.Agent");
logger.LogInformation("Toobit.Agent starting...");
logger.LogInformation("MCP Server: {McpEnabled}", agentOptions.Mcp.Enabled);
logger.LogInformation("Autonomous Agent: {AutoEnabled}", agentOptions.Autonomous.Enabled);
logger.LogInformation(
    "Telegram Bot: {TelegramEnabled}",
    agentOptions.Telegram.Enabled && !string.IsNullOrWhiteSpace(agentOptions.Telegram.BotToken));

await host.RunAsync();

static async Task RunCliAsync(IServiceProvider services)
{
    var kernel = services.GetRequiredService<Kernel>();
    if (kernel.Services.GetService(typeof(IChatCompletionService)) is null)
    {
        Console.Error.WriteLine(
            "No chat completion service is configured. Set Agent:Llm (Provider/Model/Endpoint/ApiKey) " +
            "or the matching Agent__Llm__* environment variables, then run again.");
        Environment.ExitCode = 1;
        return;
    }

    var chat = services.GetRequiredService<ChatService>();
    Console.WriteLine("Toobit Agent interactive chat. Type /help, /reset or /exit.");
    Console.WriteLine();

    while (true)
    {
        Console.Write("You> ");
        var line = await Console.In.ReadLineAsync();
        if (line is null)
            break;

        line = line.Trim();
        if (line.Length == 0)
            continue;

        if (line is "/exit" or "/quit")
            break;

        if (line == "/help")
        {
            Console.WriteLine("Talk in plain language, e.g. \"analyze BTC-SWAP-USDT on 4h\" or \"show my balances and positions\".");
            Console.WriteLine("Commands: /reset (clear conversation), /exit (quit).");
            Console.WriteLine();
            continue;
        }

        if (line == "/reset")
        {
            chat.Reset("cli");
            Console.WriteLine("Conversation reset.");
            Console.WriteLine();
            continue;
        }

        try
        {
            var reply = await chat.SendAsync("cli", line);
            Console.WriteLine();
            Console.WriteLine($"Agent> {reply}");
            Console.WriteLine();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
        }
    }
}
