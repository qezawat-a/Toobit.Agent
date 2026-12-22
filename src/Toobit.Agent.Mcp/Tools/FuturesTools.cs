using System.ComponentModel;
using System.Text.Json;
using CryptoExchange.Net;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Mcp.Tools;

[McpServerToolType]
public sealed class FuturesTools : McpToolBase
{
    private readonly AuditLog _audit;

    public FuturesTools(IExchangeService exchange, IOptions<AgentOptions> options, AuditLog audit)
        : base(exchange, options)
    {
        _audit = audit;
    }

    public sealed class FuturesOrderInput
    {
        public string Symbol { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;
        public string OrderType { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal? Price { get; set; }
        public decimal? StopPrice { get; set; }
        public string? PriceType { get; set; }
        public string? TimeInForce { get; set; }
        public string? ClientOrderId { get; set; }
    }

    [McpServerTool, Description("Place a USDT-M futures order. Sides: BUY_OPEN, SELL_OPEN, BUY_CLOSE, SELL_CLOSE. MARKET is sent as LIMIT + priceType MARKET, matching the official Toobit.Net API. Official tool: futures_place_order.")]
    public async Task<string> futures_place_order(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("BUY_OPEN, SELL_OPEN, BUY_CLOSE or SELL_CLOSE")] string side,
        [Description("MARKET, LIMIT, LIMIT_MAKER or STOP")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Order / limit price")] decimal? price = null,
        [Description("Stop price for STOP orders")] decimal? stopPrice = null,
        [Description("INPUT, OPPONENT, QUEUE, OVER or MARKET")] string? priceType = null,
        [Description("GTC, IOC, FOK or LIMIT_MAKER")] string? timeInForce = null,
        [Description("Optional client order id")] string? clientOrderId = null,
        [Description("Optional leverage to set before placing the order")] int? leverage = null,
        [Description("Optional take profit trigger price")] decimal? takeProfit = null,
        [Description("MARK_PRICE or CONTRACT_PRICE for take profit")] string? takeProfitTriggerType = null,
        [Description("Optional stop loss trigger price")] decimal? stopLoss = null,
        [Description("MARK_PRICE or CONTRACT_PRICE for stop loss")] string? stopLossTriggerType = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParseFuturesOrderSide(side, out var orderSide))
            return Fail($"Invalid futures side '{side}'");

        if (!TryResolveOrderType(orderType, priceType, stopPrice, timeInForce, out var newOrderType, out var resolvedPriceType, out var tif, out var error))
            return Fail(error);
        if (!TryResolveTrigger(takeProfitTriggerType, out var tpTrigger, out error))
            return Fail(error);
        if (!TryResolveTrigger(stopLossTriggerType, out var slTrigger, out error))
            return Fail(error);

        if (leverage is not null)
        {
            var leverageResult = await Exchange.SetLeverageAsync(symbol, leverage.Value, ct);
            if (!leverageResult.Success)
                return Format(leverageResult);
        }

        var result = await Exchange.PlaceFuturesOrderAsync(
            symbol,
            orderSide,
            newOrderType,
            quantity,
            price,
            resolvedPriceType,
            stopPrice,
            tif,
            clientOrderId,
            takeProfit,
            tpTrigger,
            null,
            null,
            stopLoss,
            slTrigger,
            null,
            null,
            ct);

        if (result.Success)
        {
            _audit.Record("futures", "place_order", new
            {
                request = new { symbol, side, orderType, quantity, price, stopPrice, priceType, timeInForce, clientOrderId, leverage, takeProfit, stopLoss },
                order = result.Data
            });
        }

        return Format(result);
    }

    [McpServerTool, Description("Place multiple USDT-M futures orders in one request. Official tool: futures_batch_orders.")]
    public async Task<string> futures_batch_orders(
        [Description("Orders to place")] FuturesOrderInput[] orders,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orders is null || orders.Length == 0)
            return Fail("At least one order is required");

        var requests = new List<ToobitFuturesOrderRequest>(orders.Length);
        foreach (var order in orders)
        {
            if (!ToobitEnumParser.TryParseFuturesOrderSide(order.Side, out var orderSide))
                return Fail($"Invalid futures side '{order.Side}'");
            if (order.OrderType.Equals("STOP", StringComparison.OrdinalIgnoreCase))
                return Fail("futures_batch_orders does not support STOP orders; use futures_place_order so stopPrice can be sent");
            if (!TryResolveOrderType(order.OrderType, order.PriceType, order.StopPrice, order.TimeInForce, out _, out var priceType, out var tif, out var error))
                return Fail(error);

            // Toobit only accepts type LIMIT/STOP on new orders; a market order is
            // LIMIT + priceType MARKET (same as futures_place_order and the official
            // Toobit.Net shared adapter). Sending type "Market" was rejected.
            var requestType = FuturesOrderType.Limit;

            requests.Add(new ToobitFuturesOrderRequest
            {
                Symbol = order.Symbol,
                OrderSide = orderSide,
                OrderType = requestType,
                Quantity = order.Quantity,
                Price = order.Price,
                PriceType = priceType ?? PriceType.Input,
                TimeInForce = tif,
                ClientOrderId = string.IsNullOrWhiteSpace(order.ClientOrderId)
                    ? ExchangeHelpers.RandomString(24)
                    : order.ClientOrderId
            });
        }

        var result = await Exchange.PlaceFuturesMultipleOrdersAsync(requests, ct);
        if (result.Success)
            _audit.Record("futures", "batch_orders", new { orders, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Cancel a USDT-M futures order. Official tool: futures_cancel_order.")]
    public async Task<string> futures_cancel_order(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        [Description("LIMIT, MARKET or STOP")] string? orderType = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orderId is null && string.IsNullOrWhiteSpace(clientOrderId))
            return Fail("Provide orderId or clientOrderId");

        FuturesOrderType? type = null;
        if (!string.IsNullOrWhiteSpace(orderType))
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsed))
                return Fail($"Invalid futures order type '{orderType}'");
            type = parsed;
        }

        var result = await Exchange.CancelFuturesOrderAsync(orderId, clientOrderId, type, ct);
        if (result.Success)
            _audit.Record("futures", "cancel_order", new { orderId, clientOrderId, orderType, order = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Cancel all open USDT-M futures orders for a symbol. Official tool: futures_cancel_all_orders.")]
    public async Task<string> futures_cancel_all_orders(
        [Description("Futures symbol")] string symbol,
        [Description("Optional BUY or SELL; when omitted both sides are cancelled")] string? side = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;

        if (!string.IsNullOrWhiteSpace(side))
        {
            if (!ToobitEnumParser.TryParseOrderSide(side, out var parsed))
                return Fail($"Invalid side '{side}'");

            var result = await Exchange.CancelAllFuturesOrdersAsync(symbol, parsed, ct);
            if (result.Success)
                _audit.Record("futures", "cancel_all_orders", new { symbol, side });
            return Format(result);
        }

        var buy = await Exchange.CancelAllFuturesOrdersAsync(symbol, OrderSide.Buy, ct);
        var sell = await Exchange.CancelAllFuturesOrdersAsync(symbol, OrderSide.Sell, ct);

        return JsonSerializer.Serialize(new
        {
            buy = buy.Success ? (object)new { success = true } : new { success = false, error = buy.Error?.Message },
            sell = sell.Success ? (object)new { success = true } : new { success = false, error = sell.Error?.Message }
        });
    }

    [McpServerTool, Description("Cancel multiple USDT-M futures orders by id. Official tool: futures_cancel_order_by_ids.")]
    public async Task<string> futures_cancel_order_by_ids(
        [Description("Order ids")] long[] orderIds,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (orderIds is null || orderIds.Length == 0)
            return Fail("At least one order id is required");

        var result = await Exchange.CancelFuturesMultipleOrdersAsync(orderIds, ct);
        if (result.Success)
            _audit.Record("futures", "cancel_order_by_ids", new { orderIds, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Get a USDT-M futures order by order id or client order id. Official tool: futures_get_order.")]
    public async Task<string> futures_get_order(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        [Description("LIMIT, MARKET or STOP")] string? orderType = null,
        CancellationToken ct = default)
    {
        if (orderId is null && string.IsNullOrWhiteSpace(clientOrderId))
            return Fail("Provide orderId or clientOrderId");

        FuturesOrderType? type = null;
        if (!string.IsNullOrWhiteSpace(orderType))
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsed))
                return Fail($"Invalid futures order type '{orderType}'");
            type = parsed;
        }

        return Format(await Exchange.GetFuturesOrderAsync(orderId, clientOrderId, type, ct));
    }

    [McpServerTool, Description("Get open USDT-M futures orders. Official tool: futures_get_open_orders.")]
    public async Task<string> futures_get_open_orders(
        [Description("Optional symbol")] string? symbol = null,
        [Description("Optional order id")] long? orderId = null,
        [Description("LIMIT, MARKET or STOP")] string? orderType = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
    {
        FuturesOrderType? type = null;
        if (!string.IsNullOrWhiteSpace(orderType))
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsed))
                return Fail($"Invalid futures order type '{orderType}'");
            type = parsed;
        }

        return Format(await Exchange.GetFuturesOpenOrdersAsync(symbol, orderId, type, limit, ct));
    }

    [McpServerTool, Description("Get USDT-M futures order history. Official tool: futures_get_history_orders.")]
    public async Task<string> futures_get_history_orders(
        [Description("Optional symbol")] string? symbol = null,
        [Description("Optional to id")] long? toId = null,
        [Description("LIMIT, MARKET or STOP")] string? orderType = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
    {
        FuturesOrderType? type = null;
        if (!string.IsNullOrWhiteSpace(orderType))
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsed))
                return Fail($"Invalid futures order type '{orderType}'");
            type = parsed;
        }

        return Format(await Exchange.GetFuturesOrderHistoryAsync(
            symbol,
            toId,
            type,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));
    }

    [McpServerTool, Description("Get open USDT-M futures positions. Official tool: futures_get_positions.")]
    public async Task<string> futures_get_positions(
        [Description("Optional symbol")] string? symbol = null,
        [Description("Optional LONG or SHORT")] string? positionSide = null,
        CancellationToken ct = default)
    {
        PositionSide? side = null;
        if (!string.IsNullOrWhiteSpace(positionSide))
        {
            if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var parsed))
                return Fail($"Invalid position side '{positionSide}'");
            side = parsed;
        }

        return Format(await Exchange.GetPositionsAsync(symbol, side, ct));
    }

    [McpServerTool, Description("Set leverage for a USDT-M futures symbol. Official tool: futures_set_leverage.")]
    public async Task<string> futures_set_leverage(
        [Description("Futures symbol")] string symbol,
        [Description("Leverage value")] int leverage,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;

        var result = await Exchange.SetLeverageAsync(symbol, leverage, ct);
        if (result.Success)
            _audit.Record("futures", "set_leverage", new { symbol, leverage, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Get current leverage for a USDT-M futures symbol. Official tool: futures_get_leverage.")]
    public async Task<string> futures_get_leverage(
        [Description("Futures symbol")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetLeverageInfoAsync(symbol, ct));

    [McpServerTool, Description("Set margin type (CROSS or ISOLATED) for a USDT-M futures symbol. Official tool: futures_set_margin_type.")]
    public async Task<string> futures_set_margin_type(
        [Description("Futures symbol")] string symbol,
        [Description("CROSS or ISOLATED")] string marginType,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParseMarginType(marginType, out var parsed))
            return Fail($"Invalid margin type '{marginType}'");

        var result = await Exchange.SetMarginTypeAsync(symbol, parsed, ct);
        if (result.Success)
            _audit.Record("futures", "set_margin_type", new { symbol, marginType, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Set take profit / stop loss on an open USDT-M futures position. Official tool: futures_set_trading_stop.")]
    public async Task<string> futures_set_trading_stop(
        [Description("Futures symbol")] string symbol,
        [Description("LONG or SHORT")] string positionSide,
        [Description("Take profit trigger price")] decimal? takeProfitPrice = null,
        [Description("Stop loss trigger price")] decimal? stopLossPrice = null,
        [Description("MARK_PRICE or CONTRACT_PRICE for take profit")] string? takeProfitTriggerType = null,
        [Description("MARK_PRICE or CONTRACT_PRICE for stop loss")] string? stopLossTriggerType = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var side))
            return Fail($"Invalid position side '{positionSide}'");
        if (!TryResolveTrigger(takeProfitTriggerType, out var tpTrigger, out var error))
            return Fail(error);
        if (!TryResolveTrigger(stopLossTriggerType, out var slTrigger, out error))
            return Fail(error);

        var result = await Exchange.SetFuturesTradingStopAsync(
            symbol, side, takeProfitPrice, stopLossPrice, tpTrigger, slTrigger, ct);

        if (result.Success)
            _audit.Record("futures", "set_trading_stop", new { symbol, positionSide, takeProfitPrice, stopLossPrice, takeProfitTriggerType, stopLossTriggerType, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Close an entire USDT-M futures position at market price. Official tool: futures_flash_close.")]
    public async Task<string> futures_flash_close(
        [Description("Futures symbol")] string symbol,
        [Description("LONG or SHORT")] string positionSide,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var side))
            return Fail($"Invalid position side '{positionSide}'");

        return await ClosePositionInternalAsync(symbol, side, ct);
    }

    [McpServerTool, Description("Reverse (flip) an open USDT-M futures position: close the current position and open the opposite side at market. Official tool: futures_reverse_position.")]
    public async Task<string> futures_reverse_position(
        [Description("Futures symbol")] string symbol,
        [Description("LONG or SHORT")] string positionSide,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var side))
            return Fail($"Invalid position side '{positionSide}'");

        var positions = await Exchange.GetPositionsAsync(symbol, side, ct);
        if (!positions.Success)
            return Format(positions);

        var position = positions.Data?.FirstOrDefault(p => p.Position != 0);
        if (position is null)
            return Fail($"No open {positionSide} position for {symbol}");

        var quantity = Math.Abs(position.Position);
        var closeSide = side == PositionSide.Long ? FuturesOrderSide.SellClose : FuturesOrderSide.BuyClose;
        var openSide = side == PositionSide.Long ? FuturesOrderSide.SellOpen : FuturesOrderSide.BuyOpen;

        var close = await Exchange.PlaceFuturesOrderAsync(
            symbol, closeSide, FuturesNewOrderType.Limit, quantity, priceType: PriceType.Market, ct: ct);
        if (!close.Success)
            return Format(close);

        var open = await Exchange.PlaceFuturesOrderAsync(
            symbol, openSide, FuturesNewOrderType.Limit, quantity, priceType: PriceType.Market, ct: ct);

        _audit.Record("futures", "reverse_position", new
        {
            symbol,
            positionSide,
            quantity,
            close = close.Data,
            open = open.Data
        });

        return ToobitResultFormatter.Serialize(new
        {
            close = close.Data,
            open = open.Success ? (object?)open.Data : new { success = false, error = open.Error?.Message }
        });
    }

    [McpServerTool, Description("Adjust isolated margin for a USDT-M futures position. Official tool: futures_adjust_margin.")]
    public async Task<string> futures_adjust_margin(
        [Description("Futures symbol")] string symbol,
        [Description("LONG or SHORT")] string positionSide,
        [Description("Margin quantity to add (or remove)")] decimal quantity,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var side))
            return Fail($"Invalid position side '{positionSide}'");

        var result = await Exchange.SetPositionMarginAsync(symbol, side, quantity, ct);
        if (result.Success)
            _audit.Record("futures", "adjust_margin", new { symbol, positionSide, quantity, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Get USDT-M futures account balances. Official tool: futures_get_balance.")]
    public async Task<string> futures_get_balance(CancellationToken ct = default)
        => Format(await Exchange.GetFuturesBalancesAsync(ct));

    [McpServerTool, Description("Get USDT-M futures fills/trades for a symbol. Official tool: futures_get_fills.")]
    public async Task<string> futures_get_fills(
        [Description("Futures symbol")] string symbol,
        [Description("Optional from id")] long? fromId = null,
        [Description("Optional to id")] long? toId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetFuturesUserTradesAsync(
            symbol,
            fromId,
            toId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    [McpServerTool, Description("Get commission rate for a USDT-M futures symbol. Official tool: futures_get_commission_rate.")]
    public async Task<string> futures_get_commission_rate(
        [Description("Futures symbol")] string symbol,
        CancellationToken ct = default)
        => Format(await Exchange.GetFeesAsync(symbol, ct));

    [McpServerTool, Description("Get USDT-M futures balance flow (ledger). Official tool: futures_get_balance_flow.")]
    public async Task<string> futures_get_balance_flow(
        [Description("Optional asset")] string? asset = null,
        [Description("Fee, FundingFee, RealizedPnl, Transfer, ForceLiquidation or AutoDeleverage")] string? flowType = null,
        [Description("Optional from id")] long? fromId = null,
        [Description("Optional end id")] long? endId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
    {
        if (!TryParseFlowType(flowType, out var parsedFlow, out var error))
            return Fail(error);

        return Format(await Exchange.GetFuturesTransactionHistoryAsync(
            asset,
            parsedFlow,
            fromId,
            endId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));
    }

    private async Task<string> ClosePositionInternalAsync(string symbol, PositionSide side, CancellationToken ct)
    {
        var positions = await Exchange.GetPositionsAsync(symbol, side, ct);
        if (!positions.Success)
            return Format(positions);

        var open = positions.Data?.Where(p => p.Position != 0).ToArray() ?? [];
        if (open.Length == 0)
            return Fail($"No open {side} position for {symbol}");

        var results = new List<object>();
        foreach (var position in open)
        {
            var closeSide = position.PositionSide == PositionSide.Long
                ? FuturesOrderSide.SellClose
                : FuturesOrderSide.BuyClose;

            var result = await Exchange.PlaceFuturesOrderAsync(
                position.Symbol,
                closeSide,
                FuturesNewOrderType.Limit,
                Math.Abs(position.Position),
                priceType: PriceType.Market,
                ct: ct);

            results.Add(result.Success ? result.Data! : new { success = false, error = result.Error?.Message });
        }

        _audit.Record("futures", "flash_close", new { symbol, positionSide = side, results });
        return ToobitResultFormatter.Serialize(results);
    }

    private static bool TryResolveOrderType(
        string orderType,
        string? priceType,
        decimal? stopPrice,
        string? timeInForce,
        out FuturesNewOrderType newOrderType,
        out PriceType? resolvedPriceType,
        out TimeInForce? resolvedTimeInForce,
        out string error)
    {
        newOrderType = FuturesNewOrderType.Limit;
        resolvedPriceType = null;
        resolvedTimeInForce = null;
        error = string.Empty;

        if (orderType.Equals("LIMIT_MAKER", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(priceType))
            {
                if (!ToobitEnumParser.TryParsePriceType(priceType, out var parsedPrice))
                {
                    error = $"Invalid priceType '{priceType}'";
                    return false;
                }
                resolvedPriceType = parsedPrice;
            }

            resolvedTimeInForce = TimeInForce.LimitMaker;
            return true;
        }

        if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsedType))
        {
            error = $"Invalid futures order type '{orderType}'";
            return false;
        }

        switch (parsedType)
        {
            case FuturesOrderType.Market:
                newOrderType = FuturesNewOrderType.Limit;
                resolvedPriceType = PriceType.Market;
                if (!string.IsNullOrWhiteSpace(priceType) &&
                    !priceType.Equals("MARKET", StringComparison.OrdinalIgnoreCase))
                {
                    error = "MARKET futures orders must use priceType MARKET";
                    return false;
                }
                break;

            case FuturesOrderType.Stop:
                newOrderType = FuturesNewOrderType.Stop;
                if (stopPrice is null)
                {
                    error = "stopPrice is required for STOP futures orders";
                    return false;
                }
                break;

            default:
                newOrderType = FuturesNewOrderType.Limit;
                break;
        }

        if (!string.IsNullOrWhiteSpace(priceType))
        {
            if (!ToobitEnumParser.TryParsePriceType(priceType, out var parsedPrice))
            {
                error = $"Invalid priceType '{priceType}'";
                return false;
            }
            resolvedPriceType = parsedPrice;
        }

        if (!string.IsNullOrWhiteSpace(timeInForce))
        {
            if (!ToobitEnumParser.TryParseTimeInForce(timeInForce, out var parsedTif))
            {
                error = $"Invalid timeInForce '{timeInForce}'";
                return false;
            }
            resolvedTimeInForce = parsedTif;
        }
        else if (orderType.Equals("LIMIT_MAKER", StringComparison.OrdinalIgnoreCase))
        {
            resolvedTimeInForce = TimeInForce.LimitMaker;
        }

        return true;
    }

    private static bool TryResolveTrigger(string? value, out TriggerType? trigger, out string error)
    {
        trigger = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(value))
            return true;

        if (!ToobitEnumParser.TryParseTriggerType(value, out var parsed))
        {
            error = $"Invalid trigger type '{value}'";
            return false;
        }

        trigger = parsed;
        return true;
    }

    private static bool TryParseFlowType(string? value, out FlowType? flowType, out string error)
    {
        flowType = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(value))
            return true;

        switch (value.Trim())
        {
            case "Fee":
                flowType = FlowType.Fee;
                return true;
            case "FundingFee":
                flowType = FlowType.FundingFee;
                return true;
            case "RealizedPnl":
                flowType = FlowType.RealizedPnl;
                return true;
            case "Transfer":
                flowType = FlowType.Transfer;
                return true;
            case "ForceLiquidation":
                flowType = FlowType.ForceLiquidation;
                return true;
            case "AutoDeleverage":
                flowType = FlowType.AutoDeleverage;
                return true;
            default:
                error = $"Invalid flow type '{value}'";
                return false;
        }
    }
}
