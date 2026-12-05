using System.ComponentModel;
using Microsoft.SemanticKernel;
using Toobit.Agent.Core.Models;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Brain.Plugins;

/// <summary>
/// Semantic Kernel plugin that exposes Toobit exchange operations
/// as callable functions for the autonomous agent (real function-calling).
/// </summary>
public sealed class TradingPlugin
{
    private readonly IExchangeService _exchange;

    public TradingPlugin(IExchangeService exchange)
    {
        _exchange = exchange;
    }

    // ───────────────────────── Market ──────────────────────────────

    [KernelFunction, Description("Get the latest ticker price and 24h stats for a symbol (spot or futures).")]
    public async Task<string> GetTickerAsync(
        [Description("Trading symbol, e.g. BTCUSDT or BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetTickerAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Get order book depth for a symbol.")]
    public async Task<string> GetOrderBookAsync(
        [Description("Trading symbol")] string symbol,
        [Description("Depth limit, default 10")] int limit = 10,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetOrderBookAsync(symbol, limit, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Get recent candlestick / kline data.")]
    public async Task<string> GetKlinesAsync(
        [Description("Trading symbol")] string symbol,
        [Description("Interval: 1m, 5m, 15m, 1h, 4h, 1d")] string interval = "15m",
        [Description("Number of candles")] int limit = 50,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetKlinesAsync(symbol, interval, limit, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Get mark price for a futures symbol.")]
    public async Task<string> GetMarkPriceAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetMarkPriceAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Get current funding rate for a futures symbol.")]
    public async Task<string> GetFundingRateAsync(
        [Description("Futures symbol")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetFundingRateAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    // ───────────────────────── Account ─────────────────────────────

    [KernelFunction, Description("Get full account summary including balances and open positions.")]
    public async Task<string> GetAccountSummaryAsync(CancellationToken ct = default)
    {
        var result = await _exchange.GetAccountSummaryAsync(ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Get open futures positions. Optionally filter by symbol.")]
    public async Task<string> GetPositionsAsync(
        [Description("Optional symbol filter")] string? symbol = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetPositionsAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    // ───────────────────────── Spot Trading ────────────────────────

    [KernelFunction, Description("Place a spot order (LIMIT or MARKET).")]
    public async Task<string> PlaceSpotOrderAsync(
        [Description("Symbol, e.g. BTCUSDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT or MARKET")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit price (required for LIMIT orders)")] decimal? price = null,
        CancellationToken ct = default)
    {
        var req = new OrderRequest
        {
            Symbol = symbol,
            Side = side,
            OrderType = orderType,
            Quantity = quantity,
            Price = price
        };
        var result = await _exchange.PlaceSpotOrderAsync(req, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Cancel a spot order.")]
    public async Task<string> CancelSpotOrderAsync(
        [Description("Symbol")] string symbol,
        [Description("Order ID")] string orderId,
        CancellationToken ct = default)
    {
        var result = await _exchange.CancelSpotOrderAsync(symbol, orderId, ct);
        return result.Success ? "Spot order cancelled" : $"Error: {result.Error}";
    }

    // ───────────────────────── Futures Trading ─────────────────────

    [KernelFunction, Description("Place a USDT-M futures order (LIMIT, MARKET, STOP_MARKET, TAKE_PROFIT_MARKET).")]
    public async Task<string> PlaceFuturesOrderAsync(
        [Description("Symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT, MARKET, STOP_MARKET, TAKE_PROFIT_MARKET")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit or trigger price")] decimal? price = null,
        [Description("Stop price for conditional orders")] decimal? stopPrice = null,
        [Description("Reduce-only order")] bool reduceOnly = false,
        CancellationToken ct = default)
    {
        var req = new OrderRequest
        {
            Symbol = symbol,
            Side = side,
            OrderType = orderType,
            Quantity = quantity,
            Price = price,
            StopPrice = stopPrice,
            ReduceOnly = reduceOnly
        };
        var result = await _exchange.PlaceFuturesOrderAsync(req, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Cancel a futures order.")]
    public async Task<string> CancelFuturesOrderAsync(
        [Description("Symbol")] string symbol,
        [Description("Order ID")] string orderId,
        CancellationToken ct = default)
    {
        var result = await _exchange.CancelFuturesOrderAsync(symbol, orderId, ct);
        return result.Success ? "Futures order cancelled" : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Set leverage for a futures symbol.")]
    public async Task<string> SetLeverageAsync(
        [Description("Symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("Leverage value, e.g. 5, 10, 25, 50")] int leverage,
        CancellationToken ct = default)
    {
        var result = await _exchange.SetLeverageAsync(symbol, leverage, ct);
        return result.Success ? $"Leverage set to {leverage}x on {symbol}" : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Set margin type (cross or isolated) for a futures symbol.")]
    public async Task<string> SetMarginTypeAsync(
        [Description("Symbol")] string symbol,
        [Description("cross or isolated")] string marginType,
        CancellationToken ct = default)
    {
        var result = await _exchange.SetMarginTypeAsync(symbol, marginType, ct);
        return result.Success ? $"Margin type set to {marginType}" : $"Error: {result.Error}";
    }

    [KernelFunction, Description("Close an open futures position using a reduce-only market order.")]
    public async Task<string> ClosePositionAsync(
        [Description("Symbol")] string symbol,
        [Description("Optional: LONG or SHORT")] string? positionSide = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.ClosePositionAsync(symbol, positionSide, ct);
        return result.Success ? $"Position closed on {symbol}" : $"Error: {result.Error}";
    }
}
