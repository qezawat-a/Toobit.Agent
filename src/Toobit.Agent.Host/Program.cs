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
using Toobit.Agent.Web;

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
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables();

// Accept the classic LLM_/TELEGRAM_/AUTONOMOUS_/TOOBIT_/MCP_/CHAT_ environment
// names as fallbacks so existing container panels (Railway, Enzonic, …) work
// without renaming variables. Explicit Agent__* environment variables always
// take precedence over these aliases.
var legacyOverrides = new Dictionary<string, string?>();
string ToEnvName(string configKey) => configKey.Replace(":", "__");
bool HasExplicitAgentEnv(string configKey) =>
    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ToEnvName(configKey))) ||
    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ToEnvName(configKey) + "__0"));
void MapLegacy(string envName, string configKey)
{
    if (HasExplicitAgentEnv(configKey))
        return;
    var value = Environment.GetEnvironmentVariable(envName);
    if (!string.IsNullOrWhiteSpace(value))
        legacyOverrides[configKey] = value;
}
MapLegacy("TOOBIT_API_KEY", "Agent:Toobit:ApiKey");
MapLegacy("TOOBIT_API_SECRET", "Agent:Toobit:ApiSecret");
MapLegacy("TOOBIT_BASE_URL", "Agent:Toobit:BaseUrl");
MapLegacy("TOOBIT_SOCKET_URL", "Agent:Toobit:SocketUrl");
MapLegacy("LLM_PROVIDER", "Agent:Llm:Provider");
MapLegacy("LLM_MODEL", "Agent:Llm:Model");
MapLegacy("LLM_API_KEY", "Agent:Llm:ApiKey");
MapLegacy("LLM_ENDPOINT", "Agent:Llm:Endpoint");
MapLegacy("LLM_ORGANIZATION", "Agent:Llm:Organization");
MapLegacy("LLM_TEMPERATURE", "Agent:Llm:Temperature");
MapLegacy("LLM_MAX_TOKENS", "Agent:Llm:MaxTokens");
MapLegacy("AUTONOMOUS_ENABLED", "Agent:Autonomous:Enabled");
MapLegacy("AUTONOMOUS_INTERVAL_SECONDS", "Agent:Autonomous:IntervalSeconds");
MapLegacy("AUTONOMOUS_WATCH_SYMBOLS", "Agent:Autonomous:WatchSymbols");
MapLegacy("AUTONOMOUS_SYSTEM_PROMPT", "Agent:Autonomous:SystemPrompt");
MapLegacy("MCP_ENABLED", "Agent:Mcp:Enabled");
MapLegacy("MCP_READ_ONLY", "Agent:Mcp:ReadOnly");
MapLegacy("CHAT_MAX_HISTORY_MESSAGES", "Agent:Chat:MaxHistoryMessages");
MapLegacy("TELEGRAM_ENABLED", "Agent:Telegram:Enabled");
MapLegacy("TELEGRAM_BOT_TOKEN", "Agent:Telegram:BotToken");
MapLegacy("TELEGRAM_ALLOWED_USER_IDS", "Agent:Telegram:AllowedUserIds");
MapLegacy("TELEGRAM_API_URL", "Agent:Telegram:ApiUrl");
MapLegacy("TELEGRAM_PROXY", "Agent:Telegram:Proxy");
MapLegacy("TELEGRAM_POLL_TIMEOUT_SECONDS", "Agent:Telegram:PollTimeoutSeconds");
MapLegacy("WEB_ENABLED", "Agent:Web:Enabled");
MapLegacy("WEB_PORT", "Agent:Web:Port");
MapLegacy("WEB_PUBLIC_URL", "Agent:Web:PublicUrl");
MapLegacy("WEB_TRADING_ENABLED", "Agent:Web:TradingEnabled");
MapLegacy("WEB_REQUIRE_TELEGRAM_AUTH", "Agent:Web:RequireTelegramAuth");
MapLegacy("WEB_DATA_DIR", "Agent:Web:DataDir");
if (legacyOverrides.Count > 0)
    builder.Configuration.AddInMemoryCollection(legacyOverrides);

builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.SectionName));

// A comma/semicolon-separated WatchSymbols value (e.g. the classic
// AUTONOMOUS_WATCH_SYMBOLS env var) does not bind to List<string> directly.
var watchSymbolsRaw = builder.Configuration["Agent:Autonomous:WatchSymbols"];
if (!string.IsNullOrWhiteSpace(watchSymbolsRaw))
{
    var parsedWatchSymbols = watchSymbolsRaw
        .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToList();
    if (parsedWatchSymbols.Count > 0)
        builder.Services.PostConfigure<AgentOptions>(options => options.Autonomous.WatchSymbols = parsedWatchSymbols);
}

// Logging (stderr, so stdout stays clean for MCP stdio)
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Information);

// Core services
builder.Services.AddToobitExchange();
builder.Services.AddToobitBrain(registerBackgroundServices: !cliMode);

// MCP Server (stdio)
var agentOptions = builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new();

// Telegram Mini App web host (chart + live trading UI). The drawing store is
// registered regardless so the agent/MCP chart tools work in every mode.
builder.Services.AddToobitWeb(registerHostedService: !cliMode && agentOptions.Web.Enabled);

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
logger.LogInformation(
    "Mini App Web: {WebEnabled} (port {Port}, public URL: {PublicUrl})",
    agentOptions.Web.Enabled && !cliMode,
    agentOptions.Web.Port,
    string.IsNullOrWhiteSpace(agentOptions.Web.PublicUrl) ? "(not set)" : agentOptions.Web.PublicUrl);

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
