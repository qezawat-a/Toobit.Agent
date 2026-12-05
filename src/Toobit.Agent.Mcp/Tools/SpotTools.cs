using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Mcp.Tools;

[McpServerToolType]
public sealed class SpotTools : McpToolBase
{
    private readonly AuditLog _audit;

    public SpotTools(IExchangeService exchange, IOptions<AgentOptions> options, AuditLog audit)
        : base(exchange, options)
    {
        _audit = audit;
    }

    public sealed class SpotOrderInput
    {
        public string Symbol { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal? Price { get; set; }
        public string? TimeInForce { get; set; }
        public string? ClientOrderId { get; set; }
    }

    [McpServerTool, Description("Test a spot order without placing it. Official tool: spot_place_order_test.")]
    public async Task<string> spot_place_order_test(
        [Description("Spot symbol, e.g. BTCUSDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT, MARKET or LIMIT_MAKER")] string type,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit price")] decimal? price = null,
        [Description("GTC, IOC, FOK or LIMIT_MAKER")] string? timeInForce = null,
        [Description("Optional client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseOrderSide(side, out var orderSide))
            return Fail($"Invalid spot side '{side}'");
        if (!ToobitEnumParser.TryParseOrderType(type, out var orderType))
            return Fail($"Invalid spot order type '{type}'");
        if (!TryParseTimeInForce(timeInForce, out var tif, out var error))
            return Fail(error);

        return Format(await Exchange.PlaceSpotTestOrderAsync(symbol, orderSide, orderType, quantity, tif, price, clientOrderId, ct));
    }

    [McpServerTool, Description("Place a spot order. Official tool: spot_place_order.")]
    public async Task<string> spot_place_order(
        [Description("Spot symbol, e.g. BTCUSDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT, MARKET or LIMIT_MAKER")] string type,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit price")] decimal? price = null,
        [Description("GTC, IOC, FOK or LIMIT_MAKER")] string? timeInForce = null,
        [Description("Optional client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParseOrderSide(side, out var orderSide))
            return Fail($"Invalid spot side '{side}'");
        if (!ToobitEnumParser.TryParseOrderType(type, out var orderType))
            return Fail($"Invalid spot order type '{type}'");
        if (!TryParseTimeInForce(timeInForce, out var tif, out var error))
            return Fail(error);

        var result = await Exchange.PlaceSpotOrderAsync(symbol, orderSide, orderType, quantity, tif, price, clientOrderId, ct);
        if (result.Success)
        {
            _audit.Record("spot", "place_order", new
            {
                request = new { symbol, side, type, quantity, price, timeInForce, clientOrderId },
                order = result.Data
            });
        }
        return Format(result);
    }

    [McpServerTool, Description("Place multiple spot orders in one request. Official tool: spot_batch_orders.")]
    public async Task<string> spot_batch_orders(
        [Description("Orders to place")] SpotOrderInput[] orders,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orders is null || orders.Length == 0)
            return Fail("At least one order is required");

        var requests = new List<ToobitOrderRequest>(orders.Length);
        foreach (var order in orders)
        {
            if (!ToobitEnumParser.TryParseOrderSide(order.Side, out var orderSide))
                return Fail($"Invalid spot side '{order.Side}'");
            if (!ToobitEnumParser.TryParseOrderType(order.Type, out var orderType))
                return Fail($"Invalid spot order type '{order.Type}'");
            if (!TryParseTimeInForce(order.TimeInForce, out var tif, out var error))
                return Fail(error);

            requests.Add(new ToobitOrderRequest
            {
                Symbol = order.Symbol,
                OrderSide = orderSide,
                OrderType = orderType,
                Quantity = order.Quantity,
                Price = order.Price,
                TimeInForce = tif,
                ClientOrderId = order.ClientOrderId ?? string.Empty
            });
        }

        var result = await Exchange.PlaceSpotMultipleOrdersAsync(requests, ct);
        if (result.Success)
            _audit.Record("spot", "batch_orders", new { orders, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Cancel a spot order by order id or client order id. Official tool: spot_cancel_order.")]
    public async Task<string> spot_cancel_order(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orderId is null && string.IsNullOrWhiteSpace(clientOrderId))
            return Fail("Provide orderId or clientOrderId");

        var result = await Exchange.CancelSpotOrderAsync(orderId, clientOrderId, ct);
        if (result.Success)
            _audit.Record("spot", "cancel_order", new { orderId, clientOrderId, order = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Cancel all open spot orders, optionally filtered by symbol and side. Official tool: spot_cancel_open_orders.")]
    public async Task<string> spot_cancel_open_orders(
        [Description("Optional symbol")] string? symbol = null,
        [Description("Optional BUY or SELL")] string? side = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;

        OrderSide? orderSide = null;
        if (!string.IsNullOrWhiteSpace(side))
        {
            if (!ToobitEnumParser.TryParseOrderSide(side, out var parsed))
                return Fail($"Invalid spot side '{side}'");
            orderSide = parsed;
        }

        var result = await Exchange.CancelAllSpotOrdersAsync(symbol, orderSide, ct);
        if (result.Success)
            _audit.Record("spot", "cancel_open_orders", new { symbol, side });
        return Format(result);
    }

    [McpServerTool, Description("Cancel multiple spot orders by id. Official tool: spot_cancel_order_by_ids.")]
    public async Task<string> spot_cancel_order_by_ids(
        [Description("Order ids")] long[] orderIds,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orderIds is null || orderIds.Length == 0)
            return Fail("At least one order id is required");

        var result = await Exchange.CancelSpotMultipleOrdersAsync(orderIds, ct);
        if (result.Success)
            _audit.Record("spot", "cancel_order_by_ids", new { orderIds, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Get a spot order by order id or client order id. Official tool: spot_get_order.")]
    public async Task<string> spot_get_order(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        if (orderId is null && string.IsNullOrWhiteSpace(clientOrderId))
            return Fail("Provide orderId or clientOrderId");

        return Format(await Exchange.GetSpotOrderAsync(orderId, clientOrderId, ct));
    }

    [McpServerTool, Description("Get open spot orders. Official tool: spot_get_open_orders.")]
    public async Task<string> spot_get_open_orders(
        [Description("Optional order id")] long? orderId = null,
        [Description("Optional symbol")] string? symbol = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetSpotOpenOrdersAsync(orderId, symbol, limit, ct));

    [McpServerTool, Description("Get historical spot orders. Official tool: spot_get_trade_orders.")]
    public async Task<string> spot_get_trade_orders(
        [Description("Optional order id")] long? orderId = null,
        [Description("Optional symbol")] string? symbol = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetSpotOrdersAsync(
            orderId,
            symbol,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    [McpServerTool, Description("Get spot fills/trades for a symbol. Official tool: spot_get_fills.")]
    public async Task<string> spot_get_fills(
        [Description("Spot symbol")] string symbol,
        [Description("Optional from id")] long? fromId = null,
        [Description("Optional to id")] long? toId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetSpotUserTradesAsync(
            symbol,
            fromId,
            toId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    private static bool TryParseTimeInForce(string? value, out TimeInForce? timeInForce, out string error)
    {
        timeInForce = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(value))
            return true;

        if (!ToobitEnumParser.TryParseTimeInForce(value, out var parsed))
        {
            error = $"Invalid timeInForce '{value}'";
            return false;
        }

        timeInForce = parsed;
        return true;
    }
}
