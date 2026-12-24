using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;

namespace Toobit.Agent.Mcp.Tools;

[McpServerToolType]
public sealed class MarketTools : McpToolBase
{
    public MarketTools(IExchangeService exchange, IOptions<AgentOptions> options)
        : base(exchange, options)
    {
    }

    [McpServerTool, Description("Get the Toobit server time. Official tool: market_get_server_time.")]
    public async Task<string> market_get_server_time(CancellationToken ct = default)
        => Format(await Exchange.GetServerTimeAsync(ct));

    [McpServerTool, Description("Get Toobit exchange information. Use market=spot (default) or market=futures. Official tool: market_get_exchange_info.")]
    public async Task<string> market_get_exchange_info(
        [Description("spot or futures")] string market = "spot",
        CancellationToken ct = default)
    {
        return market.Equals("futures", StringComparison.OrdinalIgnoreCase)
            ? Format(await Exchange.GetFuturesExchangeInfoAsync(ct))
            : Format(await Exchange.GetSpotExchangeInfoAsync(ct));
    }

    [McpServerTool, Description("Get order book depth. Spot symbols look like BTCUSDT; USDT-M futures symbols look like BTC-SWAP-USDT. Official tool: market_get_depth.")]
    public async Task<string> market_get_depth(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        [Description("Depth limit, max 200")] int limit = 20,
        CancellationToken ct = default)
    {
        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesOrderBookAsync(symbol, limit, ct))
            : Format(await Exchange.GetSpotOrderBookAsync(symbol, limit, ct));
    }

    [McpServerTool, Description("Get recent trades for a symbol. Official tool: market_get_trades.")]
    public async Task<string> market_get_trades(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        [Description("Max results")] int limit = 60,
        CancellationToken ct = default)
    {
        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesRecentTradesAsync(symbol, limit, ct))
            : Format(await Exchange.GetSpotRecentTradesAsync(symbol, limit, ct));
    }

    [McpServerTool, Description("Get klines/candlesticks. Intervals follow Toobit docs: 1m,3m,5m,15m,30m,1h,2h,4h,6h,8h,12h,1d,1w,1M. Official tool: market_get_klines.")]
    public async Task<string> market_get_klines(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        [Description("Kline interval")] string interval = "1h",
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int limit = 100,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseKlineInterval(interval, out var kline))
            return Fail($"Unsupported kline interval '{interval}'");

        var start = ToobitEnumParser.FromMilliseconds(startTime);
        var end = ToobitEnumParser.FromMilliseconds(endTime);

        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesKlinesAsync(symbol, kline, start, end, limit, ct))
            : Format(await Exchange.GetSpotKlinesAsync(symbol, kline, start, end, limit, ct));
    }

    [McpServerTool, Description("Get 24h ticker statistics for a symbol. Official tool: market_get_ticker_24hr.")]
    public async Task<string> market_get_ticker_24hr(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
    {
        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesTickersAsync(symbol, TickerInterval.H24, ct))
            : Format(await Exchange.GetSpotTickersAsync(symbol, ct));
    }

    [McpServerTool, Description("Get the latest price for a symbol. Official tool: market_get_ticker_price.")]
    public async Task<string> market_get_ticker_price(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
    {
        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesPricesAsync(symbol, ct))
            : Format(await Exchange.GetSpotPricesAsync(symbol, ct));
    }

    [McpServerTool, Description("Get best bid/ask book ticker for a symbol. Official tool: market_get_book_ticker.")]
    public async Task<string> market_get_book_ticker(
        [Description("Spot or USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
    {
        return IsFutures(symbol)
            ? Format(await Exchange.GetFuturesBookTickersAsync(symbol, ct))
            : Format(await Exchange.GetSpotBookTickersAsync(symbol, ct));
    }

    [McpServerTool, Description("Get index price klines for USDT-M futures. Official tool: market_get_index_klines.")]
    public async Task<string> market_get_index_klines(
        [Description("Index symbol, e.g. BTCUSDT")] string symbol,
        [Description("Kline interval")] string interval = "1h",
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int limit = 100,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseKlineInterval(interval, out var kline))
            return Fail($"Unsupported kline interval '{interval}'");

        return Format(await Exchange.GetIndexPriceKlinesAsync(
            symbol,
            kline,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));
    }

    [McpServerTool, Description("Get mark price for a USDT-M futures symbol. Official tool: market_get_mark_price.")]
    public async Task<string> market_get_mark_price(
        [Description("USDT-M futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetMarkPriceAsync(symbol, ct));

    [McpServerTool, Description("Get mark price klines for a USDT-M futures symbol. Official tool: market_get_mark_price_klines.")]
    public async Task<string> market_get_mark_price_klines(
        [Description("USDT-M futures symbol")] string symbol,
        [Description("Kline interval")] string interval = "1h",
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int limit = 100,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseKlineInterval(interval, out var kline))
            return Fail($"Unsupported kline interval '{interval}'");

        return Format(await Exchange.GetMarkPriceKlinesAsync(
            symbol,
            kline,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));
    }

    [McpServerTool, Description("Get current funding rate for a USDT-M futures symbol. Official tool: market_get_funding_rate.")]
    public async Task<string> market_get_funding_rate(
        [Description("USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetFundingRateAsync(symbol, ct));

    [McpServerTool, Description("Get funding rate history for a USDT-M futures symbol. Official tool: market_get_funding_rate_history.")]
    public async Task<string> market_get_funding_rate_history(
        [Description("USDT-M futures symbol")] string symbol,
        [Description("Optional from id")] long? fromId = null,
        [Description("Optional end id")] long? endId = null,
        [Description("Max results")] int limit = 100,
        CancellationToken ct = default)
        => Format(await Exchange.GetFundingRateHistoryAsync(symbol, fromId, endId, limit, ct));

    [McpServerTool, Description("Get 24h contract ticker statistics for a USDT-M futures symbol. Official tool: market_get_contract_ticker_24hr.")]
    public async Task<string> market_get_contract_ticker_24hr(
        [Description("USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetFuturesTickersAsync(symbol, TickerInterval.H24, ct));

    [McpServerTool, Description("Get the latest contract price for a USDT-M futures symbol. Official tool: market_get_contract_ticker_price.")]
    public async Task<string> market_get_contract_ticker_price(
        [Description("USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetFuturesPricesAsync(symbol, ct));

    [McpServerTool, Description("Get index price. The optional symbol is an index symbol such as BTCUSDT, not a contract symbol. Official tool: market_get_index_price.")]
    public async Task<string> market_get_index_price(
        [Description("Optional index symbol, e.g. BTCUSDT (not the contract symbol)")] string? symbol = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetIndexPricesAsync(symbol, ct));

    [McpServerTool, Description("Get risk limits for a USDT-M futures contract from exchange info. Official tool: market_get_risk_limits.")]
    public async Task<string> market_get_risk_limits(
        [Description("USDT-M futures symbol")] string symbol,
        CancellationToken ct = default)
    {
        var info = await Exchange.GetFuturesExchangeInfoAsync(ct);
        if (!info.Success)
            return Format(info);

        var contract = info.Data?.ContractSymbols?.FirstOrDefault(c =>
            string.Equals(c.Symbol, symbol, StringComparison.OrdinalIgnoreCase));

        return contract is null
            ? Fail($"Futures contract '{symbol}' was not found in exchange info")
            : ToobitResultFormatter.Serialize(contract.RiskLimits);
    }
}
