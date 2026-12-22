using CryptoExchange.Net.Authentication;
using CryptoExchange.Net.Objects;
using CryptoExchange.Net.Objects.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net;
using Toobit.Net.Clients;
using Toobit.Net.Enums;
using Toobit.Net.Objects;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Exchange;

/// <summary>
/// Thin adapter over the official Toobit.Net 4.11.0 clients. There are no
/// hand-written REST calls or symbol/response mappings here: every method
/// forwards to the documented Toobit.Net API.
/// </summary>
public sealed class ToobitExchangeService : IExchangeService, IDisposable
{
    private readonly ToobitRestClient _rest;
    private readonly ToobitSocketClient _socket;
    private readonly ILogger<ToobitExchangeService> _logger;

    public ToobitExchangeService(IOptions<AgentOptions> options, ILogger<ToobitExchangeService> logger)
    {
        _logger = logger;
        var credentials = options.Value.Toobit;
        var environment = CreateEnvironment(credentials);

        _rest = new ToobitRestClient(rest =>
        {
            if (!string.IsNullOrWhiteSpace(credentials.ApiKey) && !string.IsNullOrWhiteSpace(credentials.ApiSecret))
                rest.ApiCredentials = new ToobitCredentials(credentials.ApiKey, credentials.ApiSecret);
            if (environment is not null)
                rest.Environment = environment;
        });

        _socket = new ToobitSocketClient(socket =>
        {
            if (!string.IsNullOrWhiteSpace(credentials.ApiKey) && !string.IsNullOrWhiteSpace(credentials.ApiSecret))
                socket.ApiCredentials = new ToobitCredentials(credentials.ApiKey, credentials.ApiSecret);
            if (environment is not null)
                socket.Environment = environment;
        });

        if (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.ApiSecret))
            _logger.LogWarning("Toobit API credentials are not configured; only public endpoints will work");
    }

    /// <summary>
    /// Builds a custom environment only when a URL override is configured.
    /// Previously the REST https:// base URL was also used as the WebSocket
    /// address, which broke every stream (including user data) whenever
    /// BaseUrl was set.
    /// </summary>
    private static ToobitEnvironment? CreateEnvironment(ToobitCredentialsOptions credentials)
    {
        var hasRest = !string.IsNullOrWhiteSpace(credentials.BaseUrl);
        var hasSocket = !string.IsNullOrWhiteSpace(credentials.SocketUrl);
        if (!hasRest && !hasSocket)
            return null;

        var rest = hasRest ? credentials.BaseUrl!.TrimEnd('/') : ToobitApiAddresses.Default.RestClientAddress;
        var socket = hasSocket ? credentials.SocketUrl!.TrimEnd('/') : ToobitApiAddresses.Default.SocketClientAddress;
        return ToobitEnvironment.CreateCustom("custom", rest, socket);
    }

    // ----- Spot market data -----
    public Task<HttpResult<DateTime>> GetServerTimeAsync(CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetServerTimeAsync(ct);

    public Task<HttpResult<ToobitExchangeInfo>> GetSpotExchangeInfoAsync(CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetExchangeInfoAsync(ct);

    public Task<HttpResult<ToobitOrderBook>> GetSpotOrderBookAsync(string symbol, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetOrderBookAsync(symbol, limit, ct);

    public Task<HttpResult<ToobitTrade[]>> GetSpotRecentTradesAsync(string symbol, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetRecentTradesAsync(symbol, limit, ct);

    public Task<HttpResult<ToobitKline[]>> GetSpotKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetKlinesAsync(symbol, interval, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitTicker[]>> GetSpotTickersAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetTickersAsync(symbol, ct);

    public Task<HttpResult<ToobitPrice[]>> GetSpotPricesAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetPricesAsync(symbol, ct);

    public Task<HttpResult<ToobitBookTicker[]>> GetSpotBookTickersAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.SpotApi.ExchangeData.GetBookTickersAsync(symbol, ct);

    // ----- USDT-M futures market data -----
    public Task<HttpResult<ToobitExchangeInfo>> GetFuturesExchangeInfoAsync(CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetExchangeInfoAsync(ct);

    public Task<HttpResult<ToobitOrderBook>> GetFuturesOrderBookAsync(string symbol, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetOrderBookAsync(symbol, limit, ct);

    public Task<HttpResult<ToobitTrade[]>> GetFuturesRecentTradesAsync(string symbol, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetRecentTradesAsync(symbol, limit, ct);

    public Task<HttpResult<ToobitKline[]>> GetFuturesKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetKlinesAsync(symbol, interval, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitMarkKline[]>> GetMarkPriceKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetMarkPriceKlinesAsync(symbol, interval, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitFuturesKline[]>> GetIndexPriceKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetIndexPriceKlinesAsync(symbol, interval, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitTicker[]>> GetFuturesTickersAsync(string? symbol = null, TickerInterval? interval = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetTickersAsync(symbol, interval, ct);

    public Task<HttpResult<ToobitPrice[]>> GetFuturesPricesAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetPricesAsync(symbol, ct);

    public Task<HttpResult<ToobitBookTicker[]>> GetFuturesBookTickersAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetBookTickersAsync(symbol, ct);

    public Task<HttpResult<ToobitIndexPrices>> GetIndexPricesAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetIndexPricesAsync(symbol, ct);

    public Task<HttpResult<ToobitMarkPrice>> GetMarkPriceAsync(string symbol, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetMarkPriceAsync(symbol, ct);

    public Task<HttpResult<ToobitFundingRate[]>> GetFundingRateAsync(string? symbol = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetFundingRateAsync(symbol, ct);

    public Task<HttpResult<ToobitFundingHistory[]>> GetFundingRateHistoryAsync(string symbol, long? fromId = null, long? endId = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.ExchangeData.GetFundingRateHistoryAsync(symbol, fromId, endId, limit, ct);

    // ----- Spot account -----
    public Task<HttpResult<ToobitUserBalance>> GetSpotBalancesAsync(CancellationToken ct = default)
        => _rest.SpotApi.Account.GetBalancesAsync(ct);

    public Task<HttpResult<ToobitTransaction[]>> GetSpotTransactionHistoryAsync(int? accountType = null, string? asset = null, int? flowType = null, long? fromId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Account.GetTransactionHistoryAsync(accountType, asset, flowType, fromId, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitSubAccount[]>> GetSubAccountsAsync(CancellationToken ct = default)
        => _rest.SpotApi.Account.GetSubAccountsAsync(ct);

    public Task<HttpResult> TransferAsync(long fromUid, long toUid, AccountType fromAccountType, AccountType toAccountType, string asset, decimal quantity, CancellationToken ct = default)
        => _rest.SpotApi.Account.TransferAsync(fromUid, toUid, fromAccountType, toAccountType, asset, quantity, ct);

    public Task<HttpResult<ToobitWithdrawResult>> WithdrawAsync(string asset, string address, decimal quantity, string? network = null, string? tag = null, string? vaspCode = null, string? targetPersonFirstName = null, string? targetPersonLastName = null, string? clientOrderId = null, CancellationToken ct = default)
        => _rest.SpotApi.Account.WithdrawAsync(asset, address, quantity, network, tag, vaspCode, targetPersonFirstName, targetPersonLastName, clientOrderId, ct);

    public Task<HttpResult<ToobitWithdrawal[]>> GetWithdrawalsAsync(string? asset = null, string? fromId = null, long? withdrawOrderId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Account.GetWithdrawalsAsync(asset, fromId, withdrawOrderId, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitDepositAddress>> GetDepositAddressAsync(string asset, string network, CancellationToken ct = default)
        => _rest.SpotApi.Account.GetDepositAddressAsync(asset, network, ct);

    public Task<HttpResult<ToobitDeposit[]>> GetDepositsAsync(string? asset = null, string? fromId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Account.GetDepositsAsync(asset, fromId, startTime, endTime, limit, ct);

    // ----- USDT-M futures account -----
    public Task<HttpResult<ToobitFuturesBalance[]>> GetFuturesBalancesAsync(CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.GetBalancesAsync(ct);

    public Task<HttpResult<ToobitPosition[]>> GetPositionsAsync(string? symbol = null, PositionSide? positionSide = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.GetPositionsAsync(symbol, positionSide, ct);

    public Task<HttpResult<ToobitLeverageInfo>> GetLeverageInfoAsync(string symbol, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.GetLeverageInfoAsync(symbol, ct);

    public Task<HttpResult<ToobitLeverage>> SetLeverageAsync(string symbol, int leverage, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.SetLeverageAsync(symbol, leverage, ct);

    public Task<HttpResult<ToobitMarginType>> SetMarginTypeAsync(string symbol, MarginType marginType, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.SetMarginTypeAsync(symbol, marginType, ct);

    public Task<HttpResult<ToobitPositionMargin>> SetPositionMarginAsync(string symbol, PositionSide positionSide, decimal quantity, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.SetPositionMarginAsync(symbol, positionSide, quantity, ct);

    public Task<HttpResult<ToobitFeeRates>> GetFeesAsync(string symbol, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.GetFeesAsync(symbol, ct);

    public Task<HttpResult<ToobitFuturesTransaction[]>> GetFuturesTransactionHistoryAsync(string? asset = null, FlowType? flowType = null, long? fromId = null, long? endId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Account.GetTransactionHistoryAsync(asset, flowType, fromId, endId, startTime, endTime, limit, ct);

    // ----- Spot trading -----
    public Task<HttpResult> PlaceSpotTestOrderAsync(string symbol, OrderSide orderSide, OrderType orderType, decimal quantity, TimeInForce? timeInForce = null, decimal? price = null, string? clientOrderId = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.PlaceTestOrderAsync(symbol, orderSide, orderType, quantity, timeInForce, price, clientOrderId, ct);

    public Task<HttpResult<ToobitOrder>> PlaceSpotOrderAsync(string symbol, OrderSide orderSide, OrderType orderType, decimal quantity, TimeInForce? timeInForce = null, decimal? price = null, string? clientOrderId = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.PlaceOrderAsync(symbol, orderSide, orderType, quantity, timeInForce, price, clientOrderId, ct);

    public Task<HttpResult<CallResult<ToobitOrder>[]>> PlaceSpotMultipleOrdersAsync(IEnumerable<ToobitOrderRequest> orders, CancellationToken ct = default)
        => _rest.SpotApi.Trading.PlaceMultipleOrdersAsync(orders, ct);

    public Task<HttpResult<ToobitOrder>> CancelSpotOrderAsync(long? orderId = null, string? clientOrderId = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.CancelOrderAsync(orderId, clientOrderId, ct);

    public Task<HttpResult> CancelAllSpotOrdersAsync(string? symbol = null, OrderSide? side = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.CancelAllOrdersAsync(symbol, side, ct);

    public Task<HttpResult<ToobitCancelResult[]>> CancelSpotMultipleOrdersAsync(IEnumerable<long> orderIds, CancellationToken ct = default)
        => _rest.SpotApi.Trading.CancelMultipleOrdersAsync(orderIds, ct);

    public Task<HttpResult<ToobitOrder>> GetSpotOrderAsync(long? orderId = null, string? clientOrderId = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.GetOrderAsync(orderId, clientOrderId, ct);

    public Task<HttpResult<ToobitOrder[]>> GetSpotOpenOrdersAsync(long? orderId = null, string? symbol = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.GetOpenOrdersAsync(orderId, symbol, limit, ct);

    public Task<HttpResult<ToobitOrder[]>> GetSpotOrdersAsync(long? orderId = null, string? symbol = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.GetOrdersAsync(orderId, symbol, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitUserTrade[]>> GetSpotUserTradesAsync(string symbol, long? fromId = null, long? toId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.SpotApi.Trading.GetUserTradesAsync(symbol, fromId, toId, startTime, endTime, limit, ct);

    // ----- USDT-M futures trading -----
    public Task<HttpResult<ToobitFuturesOrder>> PlaceFuturesOrderAsync(string symbol, FuturesOrderSide orderSide, FuturesNewOrderType orderType, decimal quantity, decimal? price = null, PriceType? priceType = null, decimal? stopPrice = null, TimeInForce? timeInForce = null, string? clientOrderId = null, decimal? takeProfit = null, TriggerType? takeProfitTriggerType = null, decimal? takeProfitLimitPrice = null, OrderType? takeProfitOrderType = null, decimal? stopLoss = null, TriggerType? stopLossTriggerType = null, decimal? stopLossLimitPrice = null, OrderType? stopLossOrderType = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.PlaceOrderAsync(symbol, orderSide, orderType, quantity, price, priceType, stopPrice, timeInForce, clientOrderId, takeProfit, takeProfitTriggerType, takeProfitLimitPrice, takeProfitOrderType, stopLoss, stopLossTriggerType, stopLossLimitPrice, stopLossOrderType, ct);

    public Task<HttpResult<CallResult<ToobitFuturesOrder>[]>> PlaceFuturesMultipleOrdersAsync(IEnumerable<ToobitFuturesOrderRequest> orders, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.PlaceMultipleOrdersAsync(orders, ct);

    public Task<HttpResult<ToobitFuturesOrder>> GetFuturesOrderAsync(long? orderId = null, string? clientOrderId = null, FuturesOrderType? orderType = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.GetOrderAsync(orderId, clientOrderId, orderType, ct);

    public Task<HttpResult<ToobitFuturesOrder>> CancelFuturesOrderAsync(long? orderId = null, string? clientOrderId = null, FuturesOrderType? orderType = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.CancelOrderAsync(orderId, clientOrderId, orderType, ct);

    public Task<HttpResult> CancelAllFuturesOrdersAsync(string symbol, OrderSide side, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.CancelAllOrdersAsync(symbol, side, ct);

    public Task<HttpResult<ToobitCancelResult[]>> CancelFuturesMultipleOrdersAsync(IEnumerable<long> orderIds, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.CancelMultipleOrdersAsync(orderIds, ct);

    public Task<HttpResult<ToobitFuturesOrder[]>> GetFuturesOpenOrdersAsync(string? symbol = null, long? orderId = null, FuturesOrderType? orderType = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.GetOpenOrdersAsync(symbol, orderId, orderType, limit, ct);

    public Task<HttpResult<ToobitFuturesOrder[]>> GetFuturesOrderHistoryAsync(string? symbol = null, long? toId = null, FuturesOrderType? orderType = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.GetOrderHistoryAsync(symbol, toId, orderType, startTime, endTime, limit, ct);

    public Task<HttpResult<ToobitTradingStop>> SetFuturesTradingStopAsync(string symbol, PositionSide positionSide, decimal? takeProfitPrice = null, decimal? stopLossPrice = null, TriggerType? takeProfitTriggerType = null, TriggerType? stopLossTriggerType = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.SetTradingStopAsync(symbol, positionSide, takeProfitPrice, stopLossPrice, takeProfitTriggerType, stopLossTriggerType, ct);

    public Task<HttpResult<ToobitFuturesUserTrade[]>> GetFuturesUserTradesAsync(string symbol, long? fromId = null, long? toId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default)
        => _rest.UsdtFuturesApi.Trading.GetUserTradesAsync(symbol, fromId, toId, startTime, endTime, limit, ct);

    // ----- WebSocket market subscriptions -----
    public Task<WebSocketResult<UpdateSubscription>> SubscribeSpotTickerAsync(string symbol, Action<DataEvent<ToobitTickerUpdate>> onMessage, CancellationToken ct = default)
        => _socket.SpotApi.SubscribeToTickerUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeSpotKlineAsync(string symbol, KlineInterval interval, Action<DataEvent<ToobitKlineUpdate>> onMessage, CancellationToken ct = default)
        => _socket.SpotApi.SubscribeToKlineUpdatesAsync(symbol, interval, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeSpotOrderBookAsync(string symbol, Action<DataEvent<ToobitOrderBookUpdate>> onMessage, CancellationToken ct = default)
        => _socket.SpotApi.SubscribeToOrderBookUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeSpotTradesAsync(string symbol, Action<DataEvent<ToobitTradeUpdate[]>> onMessage, CancellationToken ct = default)
        => _socket.SpotApi.SubscribeToTradeUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesTickerAsync(string symbol, Action<DataEvent<ToobitTickerUpdate>> onMessage, CancellationToken ct = default)
        => _socket.UsdtFuturesApi.SubscribeToTickerUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesKlineAsync(string symbol, KlineInterval interval, Action<DataEvent<ToobitKlineUpdate>> onMessage, CancellationToken ct = default)
        => _socket.UsdtFuturesApi.SubscribeToKlineUpdatesAsync(symbol, interval, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesOrderBookAsync(string symbol, Action<DataEvent<ToobitOrderBookUpdate>> onMessage, CancellationToken ct = default)
        => _socket.UsdtFuturesApi.SubscribeToOrderBookUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesTradesAsync(string symbol, Action<DataEvent<ToobitTradeUpdate[]>> onMessage, CancellationToken ct = default)
        => _socket.UsdtFuturesApi.SubscribeToTradeUpdatesAsync(symbol, onMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesIndexPriceAsync(string symbol, Action<DataEvent<ToobitIndexUpdate>> onMessage, CancellationToken ct = default)
        => _socket.UsdtFuturesApi.SubscribeToIndexPriceUpdatesAsync(symbol, onMessage, ct);

    // ----- User data subscriptions -----
    public Task<WebSocketResult<UpdateSubscription>> SubscribeSpotUserDataAsync(
        string? listenKey,
        Action<DataEvent<ToobitAccountUpdate>>? onAccountMessage = null,
        Action<DataEvent<ToobitOrderUpdate[]>>? onOrderMessage = null,
        Action<DataEvent<ToobitUserTradeUpdate[]>>? onUserTradeMessage = null,
        CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(listenKey)
            ? _socket.SpotApi.SubscribeToUserDataUpdatesAsync(onAccountMessage, onOrderMessage, onUserTradeMessage, ct)
            : _socket.SpotApi.SubscribeToUserDataUpdatesAsync(listenKey, onAccountMessage, onOrderMessage, onUserTradeMessage, ct);

    public Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesUserDataAsync(
        string? listenKey,
        Action<DataEvent<ToobitAccountUpdate[]>>? onAccountMessage = null,
        Action<DataEvent<ToobitFuturesOrderUpdate[]>>? onOrderMessage = null,
        Action<DataEvent<ToobitPositionUpdate[]>>? onPositionMessage = null,
        Action<DataEvent<ToobitUserTradeUpdate[]>>? onUserTradeMessage = null,
        CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(listenKey)
            ? _socket.UsdtFuturesApi.SubscribeToUserDataUpdatesAsync(onAccountMessage, onOrderMessage, onPositionMessage, onUserTradeMessage, ct)
            : _socket.UsdtFuturesApi.SubscribeToUserDataUpdatesAsync(listenKey, onAccountMessage, onOrderMessage, onPositionMessage, onUserTradeMessage, ct);

    public void Dispose()
    {
        _socket.Dispose();
        _rest.Dispose();
    }
}
