using System.ComponentModel;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Models;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Mcp;

/// <summary>
/// MCP tools exposing the full Toobit.Net capability to any MCP client
/// (Claude, Cursor, etc.).
/// </summary>
[McpServerToolType]
public sealed class ToobitMcpTools
{
    private readonly IExchangeService _exchange;

    public ToobitMcpTools(IExchangeService exchange)
    {
        _exchange = exchange;
    }

    // ───────────────────────── Market ──────────────────────────────

    [McpServerTool, Description("Get the latest ticker for a symbol (spot or futures). Example symbols: BTCUSDT (spot), BTC-SWAP-USDT (futures).")]
    public async Task<string> GetTicker(
        [Description("Trading symbol, e.g. BTCUSDT or BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetTickerAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get tickers for all USDT-M futures symbols.")]
    public async Task<string> GetAllTickers(CancellationToken ct = default)
    {
        var result = await _exchange.GetTickersAsync(ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get order book (depth) for a symbol.")]
    public async Task<string> GetOrderBook(
        [Description("Trading symbol")] string symbol,
        [Description("Depth limit (default 20)")] int limit = 20,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetOrderBookAsync(symbol, limit, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get candlestick / kline data for a symbol.")]
    public async Task<string> GetKlines(
        [Description("Trading symbol")] string symbol,
        [Description("Interval, e.g. 1m, 5m, 15m, 1h, 4h, 1d")] string interval,
        [Description("Number of candles (default 100)")] int limit = 100,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetKlinesAsync(symbol, interval, limit, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get mark price for a futures symbol.")]
    public async Task<string> GetMarkPrice(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetMarkPriceAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get current funding rate for a futures symbol.")]
    public async Task<string> GetFundingRate(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetFundingRateAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    // ───────────────────────── Account ─────────────────────────────

    [McpServerTool, Description("Get full account summary (balances + open positions).")]
    public async Task<string> GetAccountSummary(CancellationToken ct = default)
    {
        var result = await _exchange.GetAccountSummaryAsync(ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get account balances (spot + futures).")]
    public async Task<string> GetBalances(CancellationToken ct = default)
    {
        var result = await _exchange.GetBalancesAsync(ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get open futures positions. Optionally filter by symbol.")]
    public async Task<string> GetPositions(
        [Description("Optional symbol filter")] string? symbol = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetPositionsAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    // ───────────────────────── Spot Trading ────────────────────────

    [McpServerTool, Description("Place a spot order.")]
    public async Task<string> PlaceSpotOrder(
        [Description("Symbol, e.g. BTCUSDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT or MARKET")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit price (required for LIMIT)")] decimal? price = null,
        [Description("Time in force: GTC, IOC, FOK")] string? timeInForce = null,
        [Description("Optional client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        var req = new OrderRequest
        {
            Symbol = symbol,
            Side = side,
            OrderType = orderType,
            Quantity = quantity,
            Price = price,
            TimeInForce = timeInForce,
            ClientOrderId = clientOrderId
        };

        var result = await _exchange.PlaceSpotOrderAsync(req, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Cancel a spot order.")]
    public async Task<string> CancelSpotOrder(
        [Description("Symbol")] string symbol,
        [Description("Order ID")] string orderId,
        CancellationToken ct = default)
    {
        var result = await _exchange.CancelSpotOrderAsync(symbol, orderId, ct);
        return result.Success ? "Order cancelled successfully" : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get open spot orders.")]
    public async Task<string> GetOpenSpotOrders(
        [Description("Optional symbol filter")] string? symbol = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetOpenSpotOrdersAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    // ───────────────────────── Futures Trading ─────────────────────

    [McpServerTool, Description("Place a USDT-M futures order.")]
    public async Task<string> PlaceFuturesOrder(
        [Description("Symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT, MARKET, STOP_MARKET, TAKE_PROFIT_MARKET")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit / trigger price")] decimal? price = null,
        [Description("Stop price for stop/take-profit orders")] decimal? stopPrice = null,
        [Description("Reduce only")] bool reduceOnly = false,
        [Description("Time in force: GTC, IOC, FOK")] string? timeInForce = null,
        [Description("Optional client order id")] string? clientOrderId = null,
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
            ReduceOnly = reduceOnly,
            TimeInForce = timeInForce,
            ClientOrderId = clientOrderId
        };

        var result = await _exchange.PlaceFuturesOrderAsync(req, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Cancel a futures order.")]
    public async Task<string> CancelFuturesOrder(
        [Description("Symbol")] string symbol,
        [Description("Order ID")] string orderId,
        CancellationToken ct = default)
    {
        var result = await _exchange.CancelFuturesOrderAsync(symbol, orderId, ct);
        return result.Success ? "Order cancelled successfully" : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Get open futures orders.")]
    public async Task<string> GetOpenFuturesOrders(
        [Description("Optional symbol filter")] string? symbol = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.GetOpenFuturesOrdersAsync(symbol, ct);
        return result.Success
            ? System.Text.Json.JsonSerializer.Serialize(result.Data)
            : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Set leverage for a futures symbol.")]
    public async Task<string> SetLeverage(
        [Description("Symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("Leverage value (e.g. 10, 25, 50, 100)")] int leverage,
        CancellationToken ct = default)
    {
        var result = await _exchange.SetLeverageAsync(symbol, leverage, ct);
        return result.Success ? $"Leverage set to {leverage}x" : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Set margin type (cross or isolated) for a futures symbol.")]
    public async Task<string> SetMarginType(
        [Description("Symbol")] string symbol,
        [Description("cross or isolated")] string marginType,
        CancellationToken ct = default)
    {
        var result = await _exchange.SetMarginTypeAsync(symbol, marginType, ct);
        return result.Success ? $"Margin type set to {marginType}" : $"Error: {result.Error}";
    }

    [McpServerTool, Description("Close an open futures position (market reduce-only).")]
    public async Task<string> ClosePosition(
        [Description("Symbol")] string symbol,
        [Description("Optional position side: LONG or SHORT")] string? positionSide = null,
        CancellationToken ct = default)
    {
        var result = await _exchange.ClosePositionAsync(symbol, positionSide, ct);
        return result.Success ? "Position closed" : $"Error: {result.Error}";
    }
}
