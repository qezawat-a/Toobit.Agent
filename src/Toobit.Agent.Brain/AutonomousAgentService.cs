using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Toobit.Agent.Brain.Plugins;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Brain;

/// <summary>
/// Background autonomous agent with real function-calling.
/// Uses Semantic Kernel + TradingPlugin so the LLM can call exchange tools directly.
/// </summary>
public sealed class AutonomousAgentService : BackgroundService
{
    private readonly ILogger<AutonomousAgentService> _logger;
    private readonly IOptions<AgentOptions> _options;
    private readonly IExchangeService _exchange;
    private readonly Kernel _kernel;

    public AutonomousAgentService(
        ILogger<AutonomousAgentService> logger,
        IOptions<AgentOptions> options,
        IExchangeService exchange,
        Kernel kernel)
    {
        _logger = logger;
        _options = options;
        _exchange = exchange;
        _kernel = kernel;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var auto = _options.Value.Autonomous;

        if (!auto.Enabled)
        {
            _logger.LogInformation("Autonomous agent is disabled in configuration.");
            return;
        }

        _logger.LogInformation(
            "Autonomous agent started with function-calling. Interval: {Interval}s | Symbols: {Symbols}",
            auto.IntervalSeconds,
            string.Join(", ", auto.WatchSymbols));

        // Register the trading plugin so the LLM can call real exchange functions
        if (!_kernel.Plugins.Contains("Trading"))
        {
            _kernel.Plugins.AddFromObject(new TradingPlugin(_exchange), "Trading");
            _logger.LogInformation("TradingPlugin registered for function-calling.");
        }

        // Start private user data stream (orders / positions / balances)
        try
        {
            await _exchange.StartUserDataStreamAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not start user data stream (continuing without it)");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDecisionCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in autonomous decision cycle");
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, auto.IntervalSeconds)), stoppingToken);
        }

        _logger.LogInformation("Autonomous agent stopped.");
    }

    private async Task RunDecisionCycleAsync(CancellationToken ct)
    {
        var auto = _options.Value.Autonomous;
        var chat = _kernel.GetRequiredService<IChatCompletionService>();

        // Build market snapshot for the prompt
        var marketSnapshot = new System.Text.StringBuilder();
        foreach (var symbol in auto.WatchSymbols)
        {
            var ticker = await _exchange.GetTickerAsync(symbol, ct);
            if (ticker.Success && ticker.Data is not null)
            {
                marketSnapshot.AppendLine(
                    $"- {symbol}: Last={ticker.Data.LastPrice} | 24h Change={ticker.Data.PriceChangePercent:F2}% | " +
                    $"Vol={ticker.Data.QuoteVolume24h:N0}");
            }
            else
            {
                marketSnapshot.AppendLine($"- {symbol}: unavailable ({ticker.Error})");
            }
        }

        var account = await _exchange.GetAccountSummaryAsync(ct);
        var accountJson = account.Success
            ? System.Text.Json.JsonSerializer.Serialize(account.Data, new System.Text.Json.JsonSerializerOptions { WriteIndented = true })
            : $"Error: {account.Error}";

        var history = new ChatHistory();
        history.AddSystemMessage(auto.SystemPrompt + """

You have access to the Trading plugin functions. Use them when you need more data or want to execute trades.
Always prefer calling tools rather than guessing prices or positions.
If no action is required, respond with exactly: HOLD
""");

        history.AddUserMessage($"""
Current UTC time: {DateTime.UtcNow:O}

=== Market Snapshot ===
{marketSnapshot}

=== Account Summary ===
{accountJson}

Analyze the situation. Call any Trading.* functions you need, then decide and execute the best actions (or HOLD).
""");

        // Enable automatic function calling
        var settings = new OpenAIPromptExecutionSettings
        {
            Temperature = _options.Value.Llm.Temperature,
            MaxTokens = _options.Value.Llm.MaxTokens,
            ToolCallBehavior = ToolCallBehavior.AutoInvokeKernelFunctions
        };

        var response = await chat.GetChatMessageContentAsync(history, settings, _kernel, ct);
        var content = response.Content?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(content) || content.Equals("HOLD", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Autonomous cycle → HOLD");
        }
        else
        {
            _logger.LogInformation("Autonomous cycle decision:\n{Decision}", content);
        }
    }
}
