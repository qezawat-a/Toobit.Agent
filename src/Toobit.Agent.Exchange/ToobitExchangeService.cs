using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Models;
using Toobit.Agent.Core.Services;
using Toobit.Net;
using Toobit.Net.Clients;
using Toobit.Net.Enums;
using CryptoExchange.Net.Objects.Sockets;

namespace Toobit.Agent.Exchange;

/// <summary>
/// Toobit exchange service aligned with official Toobit.Net examples
/// (https://github.com/JKorf/Toobit.Net/tree/main/Examples/ai-friendly).
/// </summary>
public sealed class ToobitExchangeService : IExchangeService, IAsyncDisposable
{
    private readonly ILogger<ToobitExchangeService> _logger;
    private readonly ToobitRestClient _rest;
    private readonly ToobitSocketClient _socket;
    private readonly List<UpdateSubscription> _subscriptions = new();
    private readonly string? _apiKey;
    private readonly string? _apiSecret;

    public ToobitExchangeService(
        IOptions<AgentOptions> options,
        ILogger<ToobitExchangeService> logger)
    {
        _logger = logger;
        var opts = options.Value.Toobit;
        _apiKey = opts.ApiKey;
        _apiSecret = opts.ApiSecret;

        // Official pattern from 01-spot-quickstart.cs
        if (!string.IsNullOrWhiteSpace(_apiKey) && !string.IsNullOrWhiteSpace(_apiSecret))
        {
            _rest = new ToobitRestClient(o =>
            {
                o.ApiCredentials = new ToobitCredentials(_apiKey, _apiSecret);
            });
        }
        else
        {
            _rest = new ToobitRestClient();
        }

        _socket = new ToobitSocketClient();

        _logger.LogInformation("ToobitExchangeService initialized (credentials present: {HasCreds})",
            !string.IsNullOrWhiteSpace(_apiKey));
    }

    // ───────────────────────── Market Data ─────────────────────────

    public async Task<AgentResult<TickerInfo>> GetTickerAsync(string symbol, CancellationToken ct = default)
    {
        try
        {
            // Official: GetTickersAsync(symbol) returns collection
            var result = await _rest.SpotApi.ExchangeData.GetTickersAsync(symbol);
            if (!result.Success)
                return AgentResult<TickerInfo>.Fail(result.Error?.ToString() ?? "Ticker failed");

            var t = result.Data.FirstOrDefault();
            if (t is null)
                return AgentResult<TickerInfo>.Fail("No ticker data");

            return AgentResult<TickerInfo>.Ok(new TickerInfo
            {
                Symbol = t.Symbol,
                LastPrice = t.LastPrice,
                BidPrice = 0,
                AskPrice = 0,
                High24h = 0,
                Low24h = 0,
                Volume24h = 0,
                QuoteVolume24h = 0,
                PriceChangePercent = 0,
                Timestamp = DateTime.UtcNow
            });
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
            var result = await _rest.SpotApi.ExchangeData.GetTickersAsync();
            if (!result.Success)
                return AgentResult<IReadOnlyList<TickerInfo>>.Fail(result.Error?.ToString() ?? "Tickers failed");

            var list = result.Data.Select(t => new TickerInfo
            {
                Symbol = t.Symbol,
                LastPrice = t.LastPrice,
                Timestamp = DateTime.UtcNow
            }).ToList();

            return AgentResult<IReadOnlyList<TickerInfo>>.Ok(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetTickersAsync failed");
            return AgentResult<IReadOnlyList<TickerInfo>>.Fail(ex.Message);
        }
    }

    public Task<AgentResult<object>> GetOrderBookAsync(string symbol, int limit = 20, CancellationToken ct = default)
        => Task.FromResult(AgentResult<object>.Fail("OrderBook not wired yet — use official GetOrderBook endpoint when needed"));

    public Task<AgentResult<object>> GetKlinesAsync(string symbol, string interval, int limit = 100, CancellationToken ct = default)
        => Task.FromResult(AgentResult<object>.Fail("Klines not wired yet"));

    public Task<AgentResult<object>> GetMarkPriceAsync(string symbol, CancellationToken ct = default)
        => Task.FromResult(AgentResult<object>.Fail("MarkPrice not wired yet"));

    public Task<AgentResult<object>> GetFundingRateAsync(string symbol, CancellationToken ct = default)
        => Task.FromResult(AgentResult<object>.Fail("FundingRate not wired yet"));

    // ───────────────────────── Account ─────────────────────────────

    public async Task<AgentResult<AccountSummary>> GetAccountSummaryAsync(CancellationToken ct = default)
    {
        var balances = await GetBalancesAsync(ct);
        var positions = await GetPositionsAsync(null, ct);

        if (!balances.Success)
            return AgentResult<AccountSummary>.Fail(balances.Error ?? "balances failed");

        return AgentResult<AccountSummary>.Ok(new AccountSummary
        {
            Balances = balances.Data?.ToList() ?? new(),
            Positions = positions.Success ? positions.Data?.ToList() ?? new() : new(),
            AvailableBalance = balances.Data?.FirstOrDefault(b => b.Asset == "USDT")?.Free ?? 0,
            TotalEquity = balances.Data?.Sum(b => b.Total) ?? 0,
            Timestamp = DateTime.UtcNow
        });
    }

    public async Task<AgentResult<IReadOnlyList<BalanceInfo>>> GetBalancesAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.SpotApi.Account.GetBalancesAsync();
            if (!result.Success)
                return AgentResult<IReadOnlyList<BalanceInfo>>.Fail(result.Error?.ToString() ?? "Balances failed");

            // Official example: result.Data.Balances with .Free / .Locked / .Total
            var list = result.Data.Balances
                .Where(b => b.Total > 0)
                .Select(b => new BalanceInfo
                {
                    Asset = b.Asset,
                    Free = b.Free,
                    Locked = b.Locked
                }).ToList();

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
            // Official 02-futures.cs: UsdtFuturesApi.Trading.GetPositionsAsync
            var result = symbol is null
                ? await _rest.UsdtFuturesApi.Trading.GetPositionsAsync()
                : await _rest.UsdtFuturesApi.Trading.GetPositionsAsync(symbol);

            if (!result.Success)
                return AgentResult<IReadOnlyList<PositionInfo>>.Fail(result.Error?.ToString() ?? "Positions failed");

            var list = result.Data.Select(p => new PositionInfo
            {
                Symbol = p.Symbol,
                PositionSide = p.PositionSide.ToString(),
                PositionAmount = p.Position,
                EntryPrice = 0,
                MarkPrice = 0,
                UnrealizedPnl = 0,
                Leverage = 0
            }).ToList();

            return AgentResult<IReadOnlyList<PositionInfo>>.Ok(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetPositionsAsync failed");
            return AgentResult<IReadOnlyList<PositionInfo>>.Fail(ex.Message);
        }
    }

    // ───────────────────────── Spot Trading ────────────────────────

    public async Task<AgentResult<OrderInfo>> PlaceSpotOrderAsync(OrderRequest request, CancellationToken ct = default)
    {
        try
        {
            var side = request.Side.Equals("BUY", StringComparison.OrdinalIgnoreCase)
                ? OrderSide.Buy
                : OrderSide.Sell;

            var orderType = request.OrderType.Equals("MARKET", StringComparison.OrdinalIgnoreCase)
                ? OrderType.Market
                : OrderType.Limit;

            var result = await _rest.SpotApi.Trading.PlaceOrderAsync(
                symbol: request.Symbol,
                orderSide: side,
                orderType: orderType,
                quantity: request.Quantity ?? 0,
                timeInForce: TimeInForce.GoodTillCanceled,
                price: request.Price);

            if (!result.Success)
                return AgentResult<OrderInfo>.Fail(result.Error?.ToString() ?? "Place spot order failed");

            return AgentResult<OrderInfo>.Ok(new OrderInfo
            {
                OrderId = result.Data.OrderId.ToString(),
                Symbol = request.Symbol,
                Side = request.Side,
                OrderType = request.OrderType,
                Status = "New",
                Quantity = request.Quantity ?? 0,
                Price = request.Price,
                CreateTime = DateTime.UtcNow
            });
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
            // orderId is long in the official API
            if (!long.TryParse(orderId, out var id))
                return AgentResult<bool>.Fail("orderId must be numeric");

            var result = await _rest.SpotApi.Trading.CancelOrderAsync(symbol: symbol, orderId: id);
            return result.Success
                ? AgentResult<bool>.Ok(true)
                : AgentResult<bool>.Fail(result.Error?.ToString() ?? "Cancel failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CancelSpotOrderAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenSpotOrdersAsync(string? symbol = null, CancellationToken ct = default)
        => Task.FromResult(AgentResult<IReadOnlyList<OrderInfo>>.Ok(Array.Empty<OrderInfo>()));

    // ───────────────────────── Futures Trading ─────────────────────

    public async Task<AgentResult<OrderInfo>> PlaceFuturesOrderAsync(OrderRequest request, CancellationToken ct = default)
    {
        try
        {
            // Official: FuturesOrderSide.BuyOpen / SellOpen / BuyClose / SellClose
            var side = ParseFuturesSide(request.Side, request.ReduceOnly);

            var result = await _rest.UsdtFuturesApi.Trading.PlaceOrderAsync(
                symbol: request.Symbol,
                orderSide: side,
                orderType: FuturesNewOrderType.Limit,
                quantity: request.Quantity ?? 0,
                price: request.Price,
                timeInForce: TimeInForce.GoodTillCanceled);

            if (!result.Success)
                return AgentResult<OrderInfo>.Fail(result.Error?.ToString() ?? "Place futures order failed");

            return AgentResult<OrderInfo>.Ok(new OrderInfo
            {
                OrderId = result.Data.OrderId.ToString(),
                Symbol = request.Symbol,
                Side = request.Side,
                OrderType = request.OrderType,
                Status = "New",
                Quantity = request.Quantity ?? 0,
                Price = request.Price,
                CreateTime = DateTime.UtcNow
            });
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
            if (!long.TryParse(orderId, out var id))
                return AgentResult<bool>.Fail("orderId must be numeric");

            var result = await _rest.UsdtFuturesApi.Trading.CancelOrderAsync(symbol: symbol, orderId: id);
            return result.Success
                ? AgentResult<bool>.Ok(true)
                : AgentResult<bool>.Fail(result.Error?.ToString() ?? "Cancel failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CancelFuturesOrderAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenFuturesOrdersAsync(string? symbol = null, CancellationToken ct = default)
        => Task.FromResult(AgentResult<IReadOnlyList<OrderInfo>>.Ok(Array.Empty<OrderInfo>()));

    public async Task<AgentResult<bool>> SetLeverageAsync(string symbol, int leverage, CancellationToken ct = default)
    {
        try
        {
            var result = await _rest.UsdtFuturesApi.Account.SetLeverageAsync(symbol, leverage);
            return result.Success
                ? AgentResult<bool>.Ok(true)
                : AgentResult<bool>.Fail(result.Error?.ToString() ?? "SetLeverage failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SetLeverageAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    public Task<AgentResult<bool>> SetMarginTypeAsync(string symbol, string marginType, CancellationToken ct = default)
        => Task.FromResult(AgentResult<bool>.Fail("SetMarginType not wired yet"));

    public async Task<AgentResult<bool>> ClosePositionAsync(string symbol, string? positionSide = null, CancellationToken ct = default)
    {
        try
        {
            var positions = await GetPositionsAsync(symbol, ct);
            if (!positions.Success || positions.Data is null || positions.Data.Count == 0)
                return AgentResult<bool>.Fail("No open position");

            foreach (var pos in positions.Data)
            {
                var closeSide = pos.PositionAmount > 0
                    ? FuturesOrderSide.SellClose
                    : FuturesOrderSide.BuyClose;

                var qty = Math.Abs(pos.PositionAmount);
                var result = await _rest.UsdtFuturesApi.Trading.PlaceOrderAsync(
                    symbol: symbol,
                    orderSide: closeSide,
                    orderType: FuturesNewOrderType.Limit,
                    quantity: qty,
                    price: null,
                    timeInForce: TimeInForce.GoodTillCanceled);

                if (!result.Success)
                    return AgentResult<bool>.Fail(result.Error?.ToString() ?? "Close failed");
            }

            return AgentResult<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ClosePositionAsync failed");
            return AgentResult<bool>.Fail(ex.Message);
        }
    }

    // ───────────────────────── WebSocket ───────────────────────────

    public async Task StartUserDataStreamAsync(CancellationToken ct = default)
    {
        try
        {
            // Official 03-websocket.cs pattern
            var listenKeyResult = await _rest.SpotApi.Account.StartUserStreamAsync();
            if (!listenKeyResult.Success)
            {
                _logger.LogWarning("StartUserStream failed: {Error}", listenKeyResult.Error);
                return;
            }

            var sub = await _socket.SpotApi.SubscribeToUserDataUpdatesAsync(
                listenKeyResult.Data,
                onAccountMessage: _ => _logger.LogInformation("Account update"),
                onOrderMessage: update => _logger.LogInformation("Order updates: {Count}", update.Data.Length),
                onUserTradeMessage: update => _logger.LogInformation("Trade updates: {Count}", update.Data.Length));

            if (sub.Success)
                _subscriptions.Add(sub.Data);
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
            var sub = await _socket.SpotApi.SubscribeToTickerUpdatesAsync(
                symbol,
                update => onUpdate(new TickerInfo
                {
                    Symbol = symbol,
                    LastPrice = update.Data.LastPrice,
                    Timestamp = DateTime.UtcNow
                }));

            if (sub.Success)
                _subscriptions.Add(sub.Data);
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
            try { await _socket.UnsubscribeAsync(sub); }
            catch { /* ignore */ }
        }
        _subscriptions.Clear();
    }

    private static FuturesOrderSide ParseFuturesSide(string side, bool reduceOnly)
    {
        var isBuy = side.Equals("BUY", StringComparison.OrdinalIgnoreCase);
        if (reduceOnly)
            return isBuy ? FuturesOrderSide.BuyClose : FuturesOrderSide.SellClose;
        return isBuy ? FuturesOrderSide.BuyOpen : FuturesOrderSide.SellOpen;
    }

    public async ValueTask DisposeAsync()
    {
        await UnsubscribeAllAsync();
        _rest.Dispose();
        _socket.Dispose();
    }
}
