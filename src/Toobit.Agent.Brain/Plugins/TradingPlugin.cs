using System.ComponentModel;
using Microsoft.SemanticKernel;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Brain.Plugins;

/// <summary>
/// Semantic Kernel functions exposed to the autonomous agent. Each function
/// forwards to the official Toobit.Net API through <see cref="IExchangeService"/>.
/// </summary>
public sealed class TradingPlugin
{
    private readonly IExchangeService _exchange;
    private readonly MemoryStore _memory;

    public TradingPlugin(IExchangeService exchange, MemoryStore memory)
    {
        _exchange = exchange;
        _memory = memory;
    }

    // ----- Long-term memory -----

    [KernelFunction, Description("Save a long-term note that is included in the system prompt of every future cycle.")]
    public Task<string> RememberNoteAsync(
        [Description("Short key for the note, e.g. 'user-risk' or 'btc-level'")] string key,
        [Description("The note to remember")] string note,
        CancellationToken ct = default)
        => Task.FromResult(_memory.Remember(key, note)
            ? $"Remembered: {key.Trim()}"
            : ToobitResultFormatter.Error("A non-empty key and note are required"));

    [KernelFunction, Description("Forget a previously remembered long-term note by key.")]
    public Task<string> ForgetNoteAsync(
        [Description("Key of the note to forget")] string key,
        CancellationToken ct = default)
        => Task.FromResult(_memory.Forget(key)
            ? $"Forgotten: {key.Trim()}"
            : ToobitResultFormatter.Error($"No remembered note with key '{key}'"));

    // ----- Market -----

    [KernelFunction, Description("Get the latest 24h ticker for a spot or USDT-M futures symbol.")]
    public async Task<string> GetTickerAsync(
        [Description("Symbol, e.g. BTCUSDT or BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        return ToobitSymbols.IsFutures(symbol)
            ? ToobitResultFormatter.Format(await _exchange.GetFuturesTickersAsync(symbol, ct: ct))
            : ToobitResultFormatter.Format(await _exchange.GetSpotTickersAsync(symbol, ct));
    }

    [KernelFunction, Description("Get order book depth for a spot or USDT-M futures symbol.")]
    public async Task<string> GetOrderBookAsync(
        [Description("Symbol")] string symbol,
        [Description("Depth limit, max 200")] int limit = 10,
        CancellationToken ct = default)
    {
        return ToobitSymbols.IsFutures(symbol)
            ? ToobitResultFormatter.Format(await _exchange.GetFuturesOrderBookAsync(symbol, limit, ct))
            : ToobitResultFormatter.Format(await _exchange.GetSpotOrderBookAsync(symbol, limit, ct));
    }

    [KernelFunction, Description("Get candlestick / kline data.")]
    public async Task<string> GetKlinesAsync(
        [Description("Symbol")] string symbol,
        [Description("Interval: 1m,3m,5m,15m,30m,1h,2h,4h,6h,8h,12h,1d,1w,1M")] string interval = "15m",
        [Description("Number of candles")] int limit = 50,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseKlineInterval(interval, out var kline))
            return ToobitResultFormatter.Error($"Unsupported kline interval '{interval}'");

        return ToobitSymbols.IsFutures(symbol)
            ? ToobitResultFormatter.Format(await _exchange.GetFuturesKlinesAsync(symbol, kline, limit: limit, ct: ct))
            : ToobitResultFormatter.Format(await _exchange.GetSpotKlinesAsync(symbol, kline, limit: limit, ct: ct));
    }

    [KernelFunction, Description("Get mark price for a USDT-M futures symbol.")]
    public async Task<string> GetMarkPriceAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetMarkPriceAsync(symbol, ct));

    [KernelFunction, Description("Get funding rate for a USDT-M futures symbol.")]
    public async Task<string> GetFundingRateAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetFundingRateAsync(symbol, ct));

    // ----- Account -----

    [KernelFunction, Description("Get spot balances, futures balances and open futures positions.")]
    public async Task<string> GetAccountSummaryAsync(CancellationToken ct = default)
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

    [KernelFunction, Description("Get open USDT-M futures positions. Optionally filter by symbol.")]
    public async Task<string> GetPositionsAsync(
        [Description("Optional symbol filter")] string? symbol = null,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetPositionsAsync(symbol, ct: ct));

    // ----- Spot trading -----

    [KernelFunction, Description("Place a spot order (LIMIT, MARKET or LIMIT_MAKER).")]
    public async Task<string> PlaceSpotOrderAsync(
        [Description("Symbol, e.g. BTCUSDT")] string symbol,
        [Description("BUY or SELL")] string side,
        [Description("LIMIT, MARKET or LIMIT_MAKER")] string orderType,
        [Description("Order quantity")] decimal quantity,
        [Description("Limit price (required for LIMIT / LIMIT_MAKER)")] decimal? price = null,
        [Description("GTC, IOC, FOK or LIMIT_MAKER")] string? timeInForce = null,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseOrderSide(side, out var orderSide))
            return ToobitResultFormatter.Error($"Invalid spot side '{side}'");
        if (!ToobitEnumParser.TryParseOrderType(orderType, out var type))
            return ToobitResultFormatter.Error($"Invalid spot order type '{orderType}'");

        TimeInForce? tif = null;
        if (!string.IsNullOrWhiteSpace(timeInForce))
        {
            if (!ToobitEnumParser.TryParseTimeInForce(timeInForce, out var parsed))
                return ToobitResultFormatter.Error($"Invalid timeInForce '{timeInForce}'");
            tif = parsed;
        }

        var result = await _exchange.PlaceSpotOrderAsync(symbol, orderSide, type, quantity, tif, price, ct: ct);
        return ToobitResultFormatter.Format(result);
    }

    [KernelFunction, Description("Cancel a spot order by order id or client order id.")]
    public async Task<string> CancelSpotOrderAsync(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.CancelSpotOrderAsync(orderId, clientOrderId, ct));

    // ----- Futures trading -----

    [KernelFunction, Description("Place a USDT-M futures order. MARKET is sent as LIMIT + priceType MARKET, matching the official Toobit.Net API. Optional leverage is set first, and optional takeProfit/stopLoss are attached to the order.")]
    public async Task<string> PlaceFuturesOrderAsync(
        [Description("Symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("BUY_OPEN, SELL_OPEN, BUY_CLOSE or SELL_CLOSE")] string side,
        [Description("MARKET, LIMIT, LIMIT_MAKER or STOP")] string orderType,
        [Description("Order quantity (contracts)")] decimal quantity,
        [Description("Order price for LIMIT / LIMIT_MAKER orders")] decimal? price = null,
        [Description("Stop (trigger) price for STOP orders")] decimal? stopPrice = null,
        [Description("INPUT, OPPONENT, QUEUE, OVER or MARKET")] string? priceType = null,
        [Description("GTC, IOC, FOK or LIMIT_MAKER")] string? timeInForce = null,
        [Description("Optional leverage to set before placing the order")] int? leverage = null,
        [Description("Optional take profit trigger price")] decimal? takeProfit = null,
        [Description("Optional stop loss trigger price")] decimal? stopLoss = null,
        [Description("MARK_PRICE or CONTRACT_PRICE for TP/SL triggers")] string? triggerType = null,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseFuturesOrderSide(side, out var orderSide))
            return ToobitResultFormatter.Error($"Invalid futures side '{side}'");

        var normalized = orderType.Trim().ToUpperInvariant();
        TimeInForce? tif = null;
        FuturesNewOrderType newOrderType;
        PriceType? parsedPriceType = null;

        if (normalized == "LIMIT_MAKER")
        {
            newOrderType = FuturesNewOrderType.Limit;
            tif = TimeInForce.LimitMaker;
        }
        else
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(normalized, out var type))
                return ToobitResultFormatter.Error($"Invalid futures order type '{orderType}'");

            newOrderType = type == FuturesOrderType.Stop ? FuturesNewOrderType.Stop : FuturesNewOrderType.Limit;
            if (type == FuturesOrderType.Stop && stopPrice is null)
                return ToobitResultFormatter.Error("stopPrice is required for STOP futures orders");

            if (type == FuturesOrderType.Market)
            {
                // A market order must always carry priceType MARKET; an LLM-supplied
                // INPUT here used to turn it into a priceless limit order that failed.
                parsedPriceType = PriceType.Market;
            }
            else if (!string.IsNullOrWhiteSpace(priceType))
            {
                if (!ToobitEnumParser.TryParsePriceType(priceType, out var parsed))
                    return ToobitResultFormatter.Error($"Invalid priceType '{priceType}'");
                parsedPriceType = parsed;
            }
        }

        if (!string.IsNullOrWhiteSpace(timeInForce))
        {
            if (!ToobitEnumParser.TryParseTimeInForce(timeInForce, out var parsedTif))
                return ToobitResultFormatter.Error($"Invalid timeInForce '{timeInForce}'");
            tif = parsedTif;
        }

        TriggerType? trigger = null;
        if (!string.IsNullOrWhiteSpace(triggerType))
        {
            if (!ToobitEnumParser.TryParseTriggerType(triggerType, out var parsedTrigger))
                return ToobitResultFormatter.Error($"Invalid trigger type '{triggerType}'");
            trigger = parsedTrigger;
        }

        if (leverage is not null)
        {
            var lev = await _exchange.SetLeverageAsync(symbol, leverage.Value, ct);
            if (!lev.Success)
                return ToobitResultFormatter.FormatError(lev.Error);
        }

        var result = await _exchange.PlaceFuturesOrderAsync(
            symbol, orderSide, newOrderType, quantity, price, parsedPriceType, stopPrice, tif,
            takeProfit: takeProfit,
            takeProfitTriggerType: takeProfit is null ? null : trigger,
            stopLoss: stopLoss,
            stopLossTriggerType: stopLoss is null ? null : trigger,
            ct: ct);
        return ToobitResultFormatter.Format(result);
    }

    [KernelFunction, Description("Set or update take profit / stop loss on an open USDT-M futures position.")]
    public async Task<string> SetTradingStopAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("LONG or SHORT")] string positionSide,
        [Description("Take profit trigger price")] decimal? takeProfitPrice = null,
        [Description("Stop loss trigger price")] decimal? stopLossPrice = null,
        [Description("MARK_PRICE or CONTRACT_PRICE")] string? triggerType = null,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var side))
            return ToobitResultFormatter.Error($"Invalid position side '{positionSide}'");

        TriggerType? trigger = null;
        if (!string.IsNullOrWhiteSpace(triggerType))
        {
            if (!ToobitEnumParser.TryParseTriggerType(triggerType, out var parsed))
                return ToobitResultFormatter.Error($"Invalid trigger type '{triggerType}'");
            trigger = parsed;
        }

        return ToobitResultFormatter.Format(await _exchange.SetFuturesTradingStopAsync(
            symbol, side, takeProfitPrice, stopLossPrice,
            takeProfitPrice is null ? null : trigger,
            stopLossPrice is null ? null : trigger,
            ct));
    }

    [KernelFunction, Description("Get open USDT-M futures orders, optionally for one symbol.")]
    public async Task<string> GetFuturesOpenOrdersAsync(
        [Description("Optional futures symbol")] string? symbol = null,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetFuturesOpenOrdersAsync(symbol, ct: ct));

    [KernelFunction, Description("Get open spot orders, optionally for one symbol.")]
    public async Task<string> GetSpotOpenOrdersAsync(
        [Description("Optional spot symbol")] string? symbol = null,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetSpotOpenOrdersAsync(symbol: symbol, ct: ct));

    [KernelFunction, Description("Cancel all open USDT-M futures orders for a symbol (both sides unless side is given).")]
    public async Task<string> CancelAllFuturesOrdersAsync(
        [Description("Futures symbol")] string symbol,
        [Description("Optional BUY or SELL")] string? side = null,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(side))
        {
            if (!ToobitEnumParser.TryParseOrderSide(side, out var parsed))
                return ToobitResultFormatter.Error($"Invalid side '{side}'");
            return ToobitResultFormatter.Format(await _exchange.CancelAllFuturesOrdersAsync(symbol, parsed, ct));
        }

        var buy = await _exchange.CancelAllFuturesOrdersAsync(symbol, OrderSide.Buy, ct);
        var sell = await _exchange.CancelAllFuturesOrdersAsync(symbol, OrderSide.Sell, ct);
        return ToobitResultFormatter.Serialize(new
        {
            buy = buy.Success ? "ok" : buy.Error?.Message,
            sell = sell.Success ? "ok" : sell.Error?.Message
        });
    }

    [KernelFunction, Description("Get the current leverage and margin type for a USDT-M futures symbol.")]
    public async Task<string> GetLeverageAsync(
        [Description("Futures symbol")] string symbol,
        CancellationToken ct = default)
        => ToobitResultFormatter.Format(await _exchange.GetLeverageInfoAsync(symbol, ct));

    [KernelFunction, Description("Get USDT-M futures exchange info (contract sizes, tick sizes, min quantity, max leverage). Use it to size orders correctly.")]
    public async Task<string> GetFuturesSymbolInfoAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        CancellationToken ct = default)
    {
        var info = await _exchange.GetFuturesExchangeInfoAsync(ct);
        if (!info.Success)
            return ToobitResultFormatter.FormatError(info.Error);

        var contract = info.Data?.ContractSymbols.FirstOrDefault(c =>
            string.Equals(c.Symbol, symbol, StringComparison.OrdinalIgnoreCase));
        return contract is null
            ? ToobitResultFormatter.Error($"Futures contract '{symbol}' was not found")
            : ToobitResultFormatter.Serialize(contract);
    }

    [KernelFunction, Description("Cancel a USDT-M futures order.")]
    public async Task<string> CancelFuturesOrderAsync(
        [Description("Order id")] long? orderId = null,
        [Description("Client order id")] string? clientOrderId = null,
        [Description("LIMIT, MARKET or STOP")] string? orderType = null,
        CancellationToken ct = default)
    {
        FuturesOrderType? type = null;
        if (!string.IsNullOrWhiteSpace(orderType))
        {
            if (!ToobitEnumParser.TryParseFuturesOrderType(orderType, out var parsed))
                return ToobitResultFormatter.Error($"Invalid futures order type '{orderType}'");
            type = parsed;
        }

        return ToobitResultFormatter.Format(await _exchange.CancelFuturesOrderAsync(orderId, clientOrderId, type, ct));
    }

    [KernelFunction, Description("Set leverage for a USDT-M futures symbol.")]
    public async Task<string> SetLeverageAsync(
        [Description("Futures symbol, e.g. BTC-SWAP-USDT")] string symbol,
        [Description("Leverage value")] int leverage,
        CancellationToken ct = default)
    {
        var result = await _exchange.SetLeverageAsync(symbol, leverage, ct);
        return result.Success
            ? $"Leverage set to {leverage}x on {symbol}"
            : ToobitResultFormatter.FormatError(result.Error);
    }

    [KernelFunction, Description("Set margin type (CROSS or ISOLATED) for a USDT-M futures symbol.")]
    public async Task<string> SetMarginTypeAsync(
        [Description("Futures symbol")] string symbol,
        [Description("CROSS or ISOLATED")] string marginType,
        CancellationToken ct = default)
    {
        if (!ToobitEnumParser.TryParseMarginType(marginType, out var parsed))
            return ToobitResultFormatter.Error($"Invalid margin type '{marginType}'");

        var result = await _exchange.SetMarginTypeAsync(symbol, parsed, ct);
        return result.Success
            ? $"Margin type set to {parsed} on {symbol}"
            : ToobitResultFormatter.FormatError(result.Error);
    }

    [KernelFunction, Description("Close an open USDT-M futures position with a market reduce order.")]
    public async Task<string> ClosePositionAsync(
        [Description("Futures symbol")] string symbol,
        [Description("Optional LONG or SHORT filter")] string? positionSide = null,
        CancellationToken ct = default)
    {
        PositionSide? side = null;
        if (!string.IsNullOrWhiteSpace(positionSide))
        {
            if (!ToobitEnumParser.TryParsePositionSide(positionSide, out var parsed))
                return ToobitResultFormatter.Error($"Invalid position side '{positionSide}'");
            side = parsed;
        }

        var positions = await _exchange.GetPositionsAsync(symbol, side, ct);
        if (!positions.Success)
            return ToobitResultFormatter.FormatError(positions.Error);

        var open = positions.Data?.Where(p => p.Position != 0).ToArray() ?? [];
        if (open.Length == 0)
            return ToobitResultFormatter.Error($"No open position for {symbol}");

        var results = new List<object>();
        foreach (var position in open)
        {
            var closeSide = position.PositionSide == PositionSide.Long
                ? FuturesOrderSide.SellClose
                : FuturesOrderSide.BuyClose;

            var result = await _exchange.PlaceFuturesOrderAsync(
                position.Symbol,
                closeSide,
                FuturesNewOrderType.Limit,
                Math.Abs(position.Position),
                priceType: PriceType.Market,
                ct: ct);

            results.Add(result.Success ? result.Data! : new { success = false, error = result.Error?.Message });
        }

        return ToobitResultFormatter.Serialize(results);
    }
}
