using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Models;
using Toobit.Agent.Core.Services;
using Toobit.Net.Clients;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Options;
using CryptoExchange.Net.Authentication;
using CryptoExchange.Net.Objects;
using CryptoExchange.Net.Objects.Sockets;

namespace Toobit.Agent.Exchange;

/// <summary>
/// Full-power Toobit exchange service built on official Toobit.Net (REST + WebSocket).
/// Uses the real enums and patterns from https://github.com/JKorf/Toobit.Net AGENTS.md
/// </summary>
public sealed class ToobitExchangeService : IExchangeService, IAsyncDisposable
{
    private readonly ILogger<ToobitExchangeService> _logger;
    private readonly ToobitRestClient _rest;
    private readonly ToobitSocketClient _socket;
    private readonly List<UpdateSubscription> _subscriptions = new();

    public ToobitExchangeService(
        IOptions<AgentOptions> options,
        ILogger<ToobitExchangeService> logger)
    {
        _logger = logger;
        var opts = options.Value.Toobit;

        var restOptions = new ToobitRestOptions();
        var socketOptions = new ToobitSocketOptions();

        if (!string.IsNullOrWhiteSpace(opts.ApiKey) && !string.IsNullOrWhiteSpace(opts.ApiSecret))
        {
            var credentials = new ApiCredentials(opts.ApiKey, opts.ApiSecret);
            restOptions.ApiCredentials = credentials;
            socketOptions.ApiCredentials = credentials;
        }

        _rest = new ToobitRestClient(restOptions);
        _socket = new ToobitSocketClient(socketOptions);

        _logger.LogInformation("ToobitExchangeService initialized (credentials present: {HasCreds})",
            !string.IsNullOrWhiteSpace(opts.ApiKey));
    }

    public async Task<AgentResult<TickerInfo>> GetTickerAsync(string symbol, CancellationToken ct = default)
    {
        try
        {
            if (IsFuturesSymbol(symbol))
            {
                var result = await _rest.UsdtFuturesApi.ExchangeData.GetTickerAsync(symbol, ct);
                if (!result.Success)
                    return AgentResult<TickerInfo>.Fail(result.Error?.Message ?? "Failed to get futures ticker");

                var t = result.Data;
                return AgentResult<TickerInfo>.Ok(new TickerInfo
                {
                    Symbol = t.Symbol,
                    LastPrice = t.LastPrice,
                    BidPrice = t.BestBidPrice,
                    AskPrice = t.BestAskPrice,
                    High24h = t.HighPrice,
                    Low24h = t.LowPrice,
                    Volume24h = t.Volume,
                    QuoteVolume24h = t.QuoteVolume,
                    PriceChangePercent = t.PriceChangePercent,
                    Timestamp = t.Timestamp
                });
            }
            else
            {
                var result = await _rest.SpotApi.ExchangeData.GetTickerAsync(symbol, ct);
                if (!result.Success)
                    return AgentResult<TickerInfo>.Fail(result.Error?.Message ?? "Failed to get spot ticker");

                var t = result.Data;
                return AgentResult<TickerInfo>.Ok(new TickerInfo
                {
                    Symbol = t.Symbol,
                    LastPrice = t.LastPrice,
                    BidPrice = t.BestBidPrice,
                    AskPrice = t.BestAskPrice,
                    High24h = t.HighPrice,
                    Low24h = t.LowPrice,
                    Volume24h = t.Volume,
                    QuoteVolume24h = t.QuoteVolume,
                    PriceChangePercent = t.PriceChangePercent,
                    Timestamp = t.Timestamp
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetTickerAsync failed for {Symbol}", symbol);
            return AgentResult<TickerInfo>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<IReadOnlyList<TickerInfo>>> GetTickersAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.ExchangeData.GetTickersAsync(ct);
            if (!result.Success)
                return AgentResult<IReadOnlyList<TickerInfo>>.Fail(result.Error?.Message ?? "Failed to get tickers");

            var list = result.Data.Select(t => new TickerInfo
            {
                Symbol = t.Symbol,
                LastPrice = t.LastPrice,
                BidPrice = t.BestBidPrice,
                AskPrice = t.BestAskPrice,
                High24h = t.HighPrice,
                Low24h = t.LowPrice,
                Volume24h = t.Volume,
                QuoteVolume24h = t.QuoteVolume,
                PriceChangePercent = t.PriceChangePercent,
                Timestamp = t.Timestamp
            }).ToList();

            return AgentResult<IReadOnlyList<TickerInfo>>.Ok(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetTickersAsync failed");
            return AgentResult<IReadOnlyList<TickerInfo>>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<object>> GetOrderBookAsync(string symbol, int limit = 20, CancellationToken ct = default)
    {
        try
        {
            if (IsFuturesSymbol(symbol))
            {
                var result = await _rest.UsdtFuturesApi.ExchangeData.GetOrderBookAsync(symbol, limit, ct);
                if (!result.Success)
                    return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get order book");
                return AgentResult<object>.Ok(result.Data);
            }
            else
            {
                var result = await _rest.SpotApi.ExchangeData.GetOrderBookAsync(symbol, limit, ct);
                if (!result.Success)
                    return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get order book");
                return AgentResult<object>.Ok(result.Data);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetOrderBookAsync failed for {Symbol}", symbol);
            return AgentResult<object>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<object>> GetKlinesAsync(string symbol, string interval, int limit = 100, CancellationToken ct = default)
    {
        try
        {
            var klineInterval = ParseKlineInterval(interval);

            if (IsFuturesSymbol(symbol))
            {
                var result = await _rest.UsdtFuturesApi.ExchangeData.GetKlinesAsync(symbol, klineInterval, limit: limit, ct: ct);
                if (!result.Success)
                    return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get klines");
                return AgentResult<object>.Ok(result.Data);
            }
            else
            {
                var result = await _rest.SpotApi.ExchangeData.GetKlinesAsync(symbol, klineInterval, limit: limit, ct: ct);
                if (!result.Success)
                    return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get klines");
                return AgentResult<object>.Ok(result.Data);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetKlinesAsync failed for {Symbol}", symbol);
            return AgentResult<object>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<object>> GetMarkPriceAsync(string symbol, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.ExchangeData.GetMarkPriceAsync(symbol, ct);
            if (!result.Success)
                return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get mark price");
            return AgentResult<object>.Ok(result.Data);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetMarkPriceAsync failed for {Symbol}", symbol);
            return AgentResult<object>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<object>> GetFundingRateAsync(string symbol, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.ExchangeData.GetFundingRateAsync(symbol, ct);
            if (!result.Success)
                return AgentResult<object>.Fail(result.Error?.Message ?? "Failed to get funding rate");
            return AgentResult<object>.Ok(result.Data);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetFundingRateAsync failed for {Symbol}", symbol);
            return AgentResult<object>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<AccountSummary>> GetAccountSummaryAsync(CancellationToken ct = default)
    {
        try
        {
            var balancesTask = GetBalancesAsync(ct);
            var positionsTask = GetPositionsAsync(null, ct);
            await Task.WhenAll(balancesTask, positionsTask);

            var balances = balancesTask.Result;
            var positions = positionsTask.Result;

            if (!balances.Success)
                return AgentResult<AccountSummary>.Fail(balances.Error ?? "Failed to get balances");

            var summary = new AccountSummary
            {
                Balances = balances.Data?.ToList() ?? new(),
                Positions = positions.Success ? positions.Data?.ToList() ?? new() : new(),
                AvailableBalance = balances.Data?.FirstOrDefault(b => b.Asset == "USDT")?.Free ?? 0,
                TotalEquity = balances.Data?.Sum(b => b.Total) ?? 0,
                Timestamp = DateTime.UtcNow
            };

            return AgentResult<AccountSummary>.Ok(summary);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetAccountSummaryAsync failed");
            return AgentResult<AccountSummary>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<IReadOnlyList<BalanceInfo>>> GetBalancesAsync(CancellationToken ct = default)
    {
        try
        {
            var list = new List<BalanceInfo>();

            var spotResult = await _rest.SpotApi.Account.GetBalancesAsync(ct);
            if (spotResult.Success && spotResult.Data != null)
            {
                list.AddRange(spotResult.Data.Select(b => new BalanceInfo
                {
                    Asset = b.Asset,
                    Free = b.Available,
                    Locked = b.Locked
                }));
            }

            var futResult = await _rest.UsdtFuturesApi.Account.GetBalancesAsync(ct);
            if (futResult.Success && futResult.Data != null)
            {
                foreach (var b in futResult.Data)
                {
                    if (list.All(x => x.Asset != b.Asset))
                    {
                        list.Add(new BalanceInfo
                        {
                            Asset = b.Asset,
                            Free = b.AvailableBalance,
                            Locked = b.WalletBalance - b.AvailableBalance
                        });
                    }
                }
            }

            return AgentResult<IReadOnlyList<BalanceInfo>>.Ok(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetBalancesAsync failed");
            return AgentResult<IReadOnlyList<BalanceInfo>>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<IReadOnlyList<PositionInfo>>> GetPositionsAsync(string? symbol = null, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.Account.GetPositionsAsync(symbol, ct);
            if (!result.Success)
                return AgentResult<IReadOnlyList<PositionInfo>>.Fail(result.Error?.Message ?? "Failed to get positions");

            var list = result.Data
                .Where(p => p.PositionAmount != 0)
                .Select(p => new PositionInfo
                {
                    Symbol = p.Symbol,
                    PositionSide = p.PositionSide.ToString(),
                    PositionAmount = p.PositionAmount,
                    EntryPrice = p.EntryPrice,
                    MarkPrice = p.MarkPrice,
                    UnrealizedPnl = p.UnrealizedPnl,
                    Leverage = p.Leverage,
                    MarginType = p.MarginType.ToString(),
                    LiquidationPrice = p.LiquidationPrice
                }).ToList();

            return AgentResult<IReadOnlyList<PositionInfo>>.Ok(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetPositionsAsync failed");
            return AgentResult<IReadOnlyList<PositionInfo>>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<OrderInfo>> PlaceSpotOrderAsync(OrderRequest request, CancellationToken ct = default)
    {
        try
        {
            var side = request.Side.Equals("BUY", StringComparison.OrdinalIgnoreCase)
                ? OrderSide.Buy
                : OrderSide.Sell;

            var orderType = request.OrderType.ToUpperInvariant() switch
            {
                "MARKET" => OrderType.Market,
                _ => OrderType.Limit
            };

            var tif = ParseTimeInForce(request.TimeInForce);

            var result = await _rest.SpotApi.Trading.PlaceOrderAsync(
                symbol: request.Symbol,
                orderSide: side,
                orderType: orderType,
                quantity: request.Quantity ?? 0,
                price: request.Price,
                timeInForce: tif,
                clientOrderId: request.ClientOrderId,
                ct: ct);

            if (!result.Success)
                return AgentResult<OrderInfo>.Fail(result.Error?.Message ?? "Failed to place spot order");

            return AgentResult<OrderInfo>.Ok(MapOrder(result.Data));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PlaceSpotOrderAsync failed");
            return AgentResult<OrderInfo>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<bool>> CancelSpotOrderAsync(string symbol, string orderId, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.SpotApi.Trading.CancelOrderAsync(symbol, orderId, ct: ct);
            if (!result.Success)
                return AgentResult<bool>.Fail(result.Error?.Message ?? "Failed to cancel spot order");
            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CancelSpotOrderAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenSpotOrdersAsync(string? symbol = null, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.SpotApi.Trading.GetOpenOrdersAsync(symbol, ct: ct);
            if (!result.Success)
                return AgentResult<IReadOnlyList<OrderInfo>>.Fail(result.Error?.Message ?? "Failed to get open spot orders");

            return AgentResult<IReadOnlyList<OrderInfo>>.Ok(result.Data.Select(MapOrder).ToList());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetOpenSpotOrdersAsync failed");
            return AgentResult<IReadOnlyList<OrderInfo>>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<OrderInfo>> PlaceFuturesOrderAsync(OrderRequest request, CancellationToken ct = default)
    {
        try
        {
            var side = ParseFuturesOrderSide(request.Side, request.ReduceOnly);

            var orderType = request.OrderType.ToUpperInvariant() switch
            {
                "MARKET" => FuturesNewOrderType.Market,
                "STOP_MARKET" or "STOP" => FuturesNewOrderType.StopMarket,
                "TAKE_PROFIT_MARKET" or "TAKE_PROFIT" => FuturesNewOrderType.TakeProfitMarket,
                _ => FuturesNewOrderType.Limit
            };

            var tif = ParseTimeInForce(request.TimeInForce);

            var result = await _rest.UsdtFuturesApi.Trading.PlaceOrderAsync(
                symbol: request.Symbol,
                orderSide: side,
                orderType: orderType,
                quantity: request.Quantity ?? 0,
                price: request.Price,
                timeInForce: tif,
                clientOrderId: request.ClientOrderId,
                ct: ct);

            if (!result.Success)
                return AgentResult<OrderInfo>.Fail(result.Error?.Message ?? "Failed to place futures order");

            return AgentResult<OrderInfo>.Ok(MapOrder(result.Data));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PlaceFuturesOrderAsync failed");
            return AgentResult<OrderInfo>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<bool>> CancelFuturesOrderAsync(string symbol, string orderId, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.Trading.CancelOrderAsync(symbol, orderId, ct: ct);
            if (!result.Success)
                return AgentResult<bool>.Fail(result.Error?.Message ?? "Failed to cancel futures order");
            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CancelFuturesOrderAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenFuturesOrdersAsync(string? symbol = null, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.Trading.GetOpenOrdersAsync(symbol, ct: ct);
            if (!result.Success)
                return AgentResult<IReadOnlyList<OrderInfo>>.Fail(result.Error?.Message ?? "Failed to get open futures orders");

            return AgentResult<IReadOnlyList<OrderInfo>>.Ok(result.Data.Select(MapOrder).ToList());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetOpenFuturesOrdersAsync failed");
            return AgentResult<IReadOnlyList<OrderInfo>>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<bool>> SetLeverageAsync(string symbol, int leverage, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.Account.SetLeverageAsync(symbol, leverage, ct);
            if (!result.Success)
                return AgentResult<bool>.Fail(result.Error?.Message ?? "Failed to set leverage");
            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SetLeverageAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<bool>> SetMarginTypeAsync(string symbol, string marginType, CancellationToken ct = default)
    {
        try
        {
            var type = marginType.Equals("isolated", StringComparison.OrdinalIgnoreCase)
                ? FuturesMarginType.Isolated
                : FuturesMarginType.Cross;

            var result = await _rest.UsdtFuturesApi.Account.SetMarginTypeAsync(symbol, type, ct);
            if (!result.Success)
                return AgentResult<bool>.Fail(result.Error?.Message ?? "Failed to set margin type");
            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SetMarginTypeAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public async Task<AgentResult<bool>> ClosePositionAsync(string symbol, string? positionSide = null, CancellationToken ct = default)
    {
        try
        {
            var positions = await GetPositionsAsync(symbol, ct);
            if (!positions.Success || positions.Data == null || positions.Data.Count == 0)
                return AgentResult<bool>.Fail("No open position found");

            foreach (var pos in positions.Data)
            {
                if (!string.IsNullOrEmpty(positionSide) &&
                    !pos.PositionSide.Equals(positionSide, StringComparison.OrdinalIgnoreCase))
                    continue;

                var closeSide = pos.PositionAmount > 0
                    ? FuturesOrderSide.SellClose
                    : FuturesOrderSide.BuyClose;

                var qty = Math.Abs(pos.PositionAmount);

                var result = await _rest.UsdtFuturesApi.Trading.PlaceOrderAsync(
                    symbol: symbol,
                    orderSide: closeSide,
                    orderType: FuturesNewOrderType.Market,
                    quantity: qty,
                    ct: ct);

                if (!result.Success)
                    return AgentResult<bool>.Fail(result.Error?.Message ?? "Failed to close position");
            }

            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ClosePositionAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public async Task StartUserDataStreamAsync(CancellationToken ct = default)
    {
        try
        {
            var sub = await _socket.UsdtFuturesApi.SubscribeToUserDataUpdatesAsync(
                onOrderUpdate: data => _logger.LogInformation("Order update received"),
                onAccountUpdate: data => _logger.LogInformation("Account update received"),
                onPositionUpdate: data => _logger.LogInformation("Position update received"),
                ct: ct);

            if (sub.Success)
                _subscriptions.Add(sub.Data);
            else
                _logger.LogWarning("Failed to start user data stream: {Error}", sub.Error?.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "StartUserDataStreamAsync failed");
        }
    }

    public async Task SubscribeTickerAsync(string symbol, Action<TickerInfo> onUpdate, CancellationToken ct = default)
    {
        try
        {
            if (IsFuturesSymbol(symbol))
            {
                var sub = await _socket.UsdtFuturesApi.SubscribeToTickerUpdatesAsync(symbol, data =>
                {
                    var t = data.Data;
                    onUpdate(new TickerInfo
                    {
                        Symbol = t.Symbol,
                        LastPrice = t.LastPrice,
                        BidPrice = t.BestBidPrice,
                        AskPrice = t.BestAskPrice,
                        High24h = t.HighPrice,
                        Low24h = t.LowPrice,
                        Volume24h = t.Volume,
                        QuoteVolume24h = t.QuoteVolume,
                        PriceChangePercent = t.PriceChangePercent,
                        Timestamp = t.Timestamp
                    });
                }, ct);

                if (sub.Success)
                    _subscriptions.Add(sub.Data);
            }
            else
            {
                var sub = await _socket.SpotApi.SubscribeToTickerUpdatesAsync(symbol, data =>
                {
                    var t = data.Data;
                    onUpdate(new TickerInfo
                    {
                        Symbol = t.Symbol,
                        LastPrice = t.LastPrice,
                        BidPrice = t.BestBidPrice,
                        AskPrice = t.BestAskPrice,
                        High24h = t.HighPrice,
                        Low24h = t.LowPrice,
                        Volume24h = t.Volume,
                        QuoteVolume24h = t.QuoteVolume,
                        PriceChangePercent = t.PriceChangePercent,
                        Timestamp = t.Timestamp
                    });
                }, ct);

                if (sub.Success)
                    _subscriptions.Add(sub.Data);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SubscribeTickerAsync failed for {Symbol}", symbol);
        }
    }

    public async Task UnsubscribeAllAsync(CancellationToken ct = default)
    {
        foreach (var sub in _subscriptions)
        {
            try { await sub.CloseAsync(); }
            catch { /* ignore */ }
        }
        _subscriptions.Clear();
    }

    private static bool IsFuturesSymbol(string symbol)
        => symbol.Contains("-SWAP-", StringComparison.OrdinalIgnoreCase);

    private static FuturesOrderSide ParseFuturesOrderSide(string side, bool reduceOnly)
    {
        var isBuy = side.Equals("BUY", StringComparison.OrdinalIgnoreCase);
        if (reduceOnly)
            return isBuy ? FuturesOrderSide.BuyClose : FuturesOrderSide.SellClose;
        return isBuy ? FuturesOrderSide.BuyOpen : FuturesOrderSide.SellOpen;
    }

    private static TimeInForce? ParseTimeInForce(string? tif) =>
        tif?.ToUpperInvariant() switch
        {
            "GTC" => TimeInForce.GoodTillCanceled,
            "IOC" => TimeInForce.ImmediateOrCancel,
            "FOK" => TimeInForce.FillOrKill,
            _ => null
        };

    private static KlineInterval ParseKlineInterval(string interval) =>
        interval.ToLowerInvariant() switch
        {
            "1m" => KlineInterval.OneMinute,
            "3m" => KlineInterval.ThreeMinutes,
            "5m" => KlineInterval.FiveMinutes,
            "15m" => KlineInterval.FifteenMinutes,
            "30m" => KlineInterval.ThirtyMinutes,
            "1h" => KlineInterval.OneHour,
            "2h" => KlineInterval.TwoHours,
            "4h" => KlineInterval.FourHours,
            "6h" => KlineInterval.SixHours,
            "8h" => KlineInterval.EightHours,
            "12h" => KlineInterval.TwelveHours,
            "1d" => KlineInterval.OneDay,
            "1w" => KlineInterval.OneWeek,
            _ => KlineInterval.FifteenMinutes
        };

    private static OrderInfo MapOrder(dynamic order)
    {
        return new OrderInfo
        {
            OrderId = order.Id?.ToString() ?? order.OrderId?.ToString() ?? "",
            ClientOrderId = order.ClientOrderId,
            Symbol = order.Symbol,
            Side = order.Side?.ToString() ?? "",
            OrderType = order.Type?.ToString() ?? order.OrderType?.ToString() ?? "",
            Status = order.Status?.ToString() ?? "",
            Quantity = order.Quantity,
            Price = order.Price,
            ExecutedQuantity = order.QuantityFilled ?? order.ExecutedQuantity ?? 0m,
            AveragePrice = order.AveragePrice,
            CreateTime = order.CreateTime,
            UpdateTime = order.UpdateTime
        };
    }

    public async ValueTask DisposeAsync()
    {
        await UnsubscribeAllAsync();
        _rest?.Dispose();
        _socket?.Dispose();
    }
}
