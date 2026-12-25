using CryptoExchange.Net.Objects.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Toobit.Agent.Brain.Plugins;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Brain;

/// <summary>
/// Background autonomous agent with real function-calling.
/// Uses Semantic Kernel + TradingPlugin so the LLM can call the documented
/// Toobit.Net endpoints directly.
/// </summary>
public sealed class AutonomousAgentService : BackgroundService
{
    private readonly ILogger<AutonomousAgentService> _logger;
    private readonly IOptions<AgentOptions> _options;
    private readonly IExchangeService _exchange;
    private readonly MemoryStore _memory;
    private readonly Kernel _kernel;

    private bool IsAuthenticated =>
        !string.IsNullOrWhiteSpace(_options.Value.Toobit.ApiKey) &&
        !string.IsNullOrWhiteSpace(_options.Value.Toobit.ApiSecret);

    public AutonomousAgentService(
        ILogger<AutonomousAgentService> logger,
        IOptions<AgentOptions> options,
        IExchangeService exchange,
        MemoryStore memory,
        Kernel kernel)
    {
        _logger = logger;
        _options = options;
        _exchange = exchange;
        _memory = memory;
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

        if (!_kernel.Plugins.Contains("Trading"))
        {
            _kernel.Plugins.AddFromObject(new TradingPlugin(_exchange, _memory), "Trading");
            _logger.LogInformation("TradingPlugin registered for function-calling.");
        }

        using var streamLifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var subscriptions = await StartUserStreamsAsync(streamLifetime.Token);

        try
        {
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
        }
        finally
        {
            await streamLifetime.CancelAsync();
            foreach (var subscription in subscriptions)
            {
                try
                {
                    await subscription.CloseAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to close user data subscription");
                }
            }

            _logger.LogInformation("Autonomous agent stopped.");
        }
    }

    private async Task<List<UpdateSubscription>> StartUserStreamsAsync(CancellationToken ct)
    {
        var subscriptions = new List<UpdateSubscription>();
        var auto = _options.Value.Autonomous;
        var needsFutures = auto.WatchSymbols.Any(ToobitSymbols.IsFutures) ||
            auto.WatchSymbols.Any(s => s.Contains("SWAP", StringComparison.OrdinalIgnoreCase));

        if (!IsAuthenticated)
        {
            _logger.LogInformation("Toobit API credentials are not configured; user data streams are disabled.");
            return subscriptions;
        }

        try
        {
            var subscription = await _exchange.SubscribeSpotUserDataAsync(
                listenKey: null,
                onAccountMessage: e => LogUpdate("spot account", e.Data),
                onOrderMessage: e => LogUpdate("spot orders", e.Data),
                onUserTradeMessage: e => LogUpdate("spot trades", e.Data),
                ct: ct);

            if (subscription.Success && subscription.Data is not null)
                subscriptions.Add(subscription.Data);
            else
                _logger.LogWarning("Could not subscribe to spot user data: {Error}", subscription.Error?.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Spot user data stream failed (continuing without it)");
        }

        if (!needsFutures)
            return subscriptions;

        try
        {
            var subscription = await _exchange.SubscribeFuturesUserDataAsync(
                listenKey: null,
                onAccountMessage: e => LogUpdate("futures account", e.Data),
                onOrderMessage: e => LogUpdate("futures orders", e.Data),
                onPositionMessage: e => LogUpdate("futures positions", e.Data),
                onUserTradeMessage: e => LogUpdate("futures trades", e.Data),
                ct: ct);

            if (subscription.Success && subscription.Data is not null)
                subscriptions.Add(subscription.Data);
            else
                _logger.LogWarning("Could not subscribe to futures user data: {Error}", subscription.Error?.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Futures user data stream failed (continuing without it)");
        }

        return subscriptions;
    }

    private void LogUpdate<T>(string channel, T data)
    {
        if (!_logger.IsEnabled(LogLevel.Debug))
            return;

        _logger.LogDebug("User data update on {Channel}: {Data}",
            channel,
            ToobitResultFormatter.Serialize(data));
    }

    private async Task RunDecisionCycleAsync(CancellationToken ct)
    {
        var auto = _options.Value.Autonomous;
        var chat = _kernel.GetRequiredService<IChatCompletionService>();
        var marketSnapshot = new System.Text.StringBuilder();

        foreach (var symbol in auto.WatchSymbols)
        {
            if (ToobitSymbols.IsFutures(symbol))
            {
                var ticker = await _exchange.GetFuturesTickersAsync(symbol, ct: ct);
                AppendTicker(marketSnapshot, symbol, ticker.Success ? ticker.Data?.FirstOrDefault() : null, ticker.Error?.Message);
            }
            else
            {
                var ticker = await _exchange.GetSpotTickersAsync(symbol, ct);
                AppendTicker(marketSnapshot, symbol, ticker.Success ? ticker.Data?.FirstOrDefault() : null, ticker.Error?.Message);
            }
        }

        var accountJson = await BuildAccountSummaryAsync(ct);
        var history = new ChatHistory();

        var notes = _memory.FormatNotes();
        var systemPrompt = auto.SystemPrompt.Contains("{notes}")
            ? auto.SystemPrompt.Replace("{notes}", notes)
            : auto.SystemPrompt + $"\n\nUSER NOTES (long-term memory):\n{notes}";

        history.AddSystemMessage(systemPrompt + """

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

        var settings = new OpenAIPromptExecutionSettings
        {
            Temperature = _options.Value.Llm.Temperature,
            MaxTokens = _options.Value.Llm.MaxTokens,
            ToolCallBehavior = ToolCallBehavior.AutoInvokeKernelFunctions
        };

        var response = await chat.GetChatMessageContentAsync(history, settings, _kernel, ct);
        var content = response.Content?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(content) || content.Equals("HOLD", StringComparison.OrdinalIgnoreCase))
            _logger.LogInformation("Autonomous cycle -> HOLD");
        else
            _logger.LogInformation("Autonomous cycle decision:\n{Decision}", content);
    }

    private static void AppendTicker(
        System.Text.StringBuilder builder,
        string symbol,
        ToobitTicker? ticker,
        string? error)
    {
        if (ticker is null)
        {
            builder.AppendLine($"- {symbol}: unavailable ({error})");
            return;
        }

        builder.AppendLine(
            $"- {symbol}: Last={ticker.LastPrice} | 24h Change={ticker.PriceChangePercentage:F2}% | " +
            $"Vol={ticker.QuoteVolume:N0}");
    }

    private async Task<string> BuildAccountSummaryAsync(CancellationToken ct)
    {
        var spot = await _exchange.GetSpotBalancesAsync(ct);
        var futures = await _exchange.GetFuturesBalancesAsync(ct);
        var positions = await _exchange.GetPositionsAsync(ct: ct);

        if (!spot.Success && !futures.Success)
            return ToobitResultFormatter.FormatError(spot.Error ?? futures.Error);

        return ToobitResultFormatter.Serialize(new
        {
            spotBalances = spot.Data,
            futuresBalances = futures.Data,
            positions = positions.Data
        });
    }
}
