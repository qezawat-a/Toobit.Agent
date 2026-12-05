using CryptoExchange.Net.Objects;
using CryptoExchange.Net.Objects.Sockets;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// Exchange abstraction used by the agent. Every return type is the official
/// Toobit.Net / CryptoExchange.Net type so agent-facing code cannot drift from
/// the documented API surface.
/// </summary>
public interface IExchangeService
{
    // ----- Spot market data -----
    Task<HttpResult<DateTime>> GetServerTimeAsync(CancellationToken ct = default);
    Task<HttpResult<ToobitExchangeInfo>> GetSpotExchangeInfoAsync(CancellationToken ct = default);
    Task<HttpResult<ToobitOrderBook>> GetSpotOrderBookAsync(string symbol, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitTrade[]>> GetSpotRecentTradesAsync(string symbol, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitKline[]>> GetSpotKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitTicker[]>> GetSpotTickersAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitPrice[]>> GetSpotPricesAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitBookTicker[]>> GetSpotBookTickersAsync(string? symbol = null, CancellationToken ct = default);

    // ----- USDT-M futures market data -----
    Task<HttpResult<ToobitExchangeInfo>> GetFuturesExchangeInfoAsync(CancellationToken ct = default);
    Task<HttpResult<ToobitOrderBook>> GetFuturesOrderBookAsync(string symbol, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitTrade[]>> GetFuturesRecentTradesAsync(string symbol, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitKline[]>> GetFuturesKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitMarkKline[]>> GetMarkPriceKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesKline[]>> GetIndexPriceKlinesAsync(string symbol, KlineInterval interval, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitTicker[]>> GetFuturesTickersAsync(string? symbol = null, TickerInterval? interval = null, CancellationToken ct = default);
    Task<HttpResult<ToobitPrice[]>> GetFuturesPricesAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitBookTicker[]>> GetFuturesBookTickersAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitIndexPrices>> GetIndexPricesAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitMarkPrice>> GetMarkPriceAsync(string symbol, CancellationToken ct = default);
    Task<HttpResult<ToobitFundingRate[]>> GetFundingRateAsync(string? symbol = null, CancellationToken ct = default);
    Task<HttpResult<ToobitFundingHistory[]>> GetFundingRateHistoryAsync(string symbol, long? fromId = null, long? endId = null, int? limit = null, CancellationToken ct = default);

    // ----- Spot account -----
    Task<HttpResult<ToobitUserBalance>> GetSpotBalancesAsync(CancellationToken ct = default);
    Task<HttpResult<ToobitTransaction[]>> GetSpotTransactionHistoryAsync(int? accountType = null, string? asset = null, int? flowType = null, long? fromId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitSubAccount[]>> GetSubAccountsAsync(CancellationToken ct = default);
    Task<HttpResult> TransferAsync(long fromUid, long toUid, AccountType fromAccountType, AccountType toAccountType, string asset, decimal quantity, CancellationToken ct = default);
    Task<HttpResult<ToobitWithdrawResult>> WithdrawAsync(string asset, string address, decimal quantity, string? network = null, string? tag = null, string? vaspCode = null, string? targetPersonFirstName = null, string? targetPersonLastName = null, string? clientOrderId = null, CancellationToken ct = default);
    Task<HttpResult<ToobitWithdrawal[]>> GetWithdrawalsAsync(string? asset = null, string? fromId = null, long? withdrawOrderId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitDepositAddress>> GetDepositAddressAsync(string asset, string network, CancellationToken ct = default);
    Task<HttpResult<ToobitDeposit[]>> GetDepositsAsync(string? asset = null, string? fromId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);

    // ----- USDT-M futures account -----
    Task<HttpResult<ToobitFuturesBalance[]>> GetFuturesBalancesAsync(CancellationToken ct = default);
    Task<HttpResult<ToobitPosition[]>> GetPositionsAsync(string? symbol = null, PositionSide? positionSide = null, CancellationToken ct = default);
    Task<HttpResult<ToobitLeverageInfo>> GetLeverageInfoAsync(string symbol, CancellationToken ct = default);
    Task<HttpResult<ToobitLeverage>> SetLeverageAsync(string symbol, int leverage, CancellationToken ct = default);
    Task<HttpResult<ToobitMarginType>> SetMarginTypeAsync(string symbol, MarginType marginType, CancellationToken ct = default);
    Task<HttpResult<ToobitPositionMargin>> SetPositionMarginAsync(string symbol, PositionSide positionSide, decimal quantity, CancellationToken ct = default);
    Task<HttpResult<ToobitFeeRates>> GetFeesAsync(string symbol, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesTransaction[]>> GetFuturesTransactionHistoryAsync(string? asset = null, FlowType? flowType = null, long? fromId = null, long? endId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);

    // ----- Spot trading -----
    Task<HttpResult> PlaceSpotTestOrderAsync(string symbol, OrderSide orderSide, OrderType orderType, decimal quantity, TimeInForce? timeInForce = null, decimal? price = null, string? clientOrderId = null, CancellationToken ct = default);
    Task<HttpResult<ToobitOrder>> PlaceSpotOrderAsync(string symbol, OrderSide orderSide, OrderType orderType, decimal quantity, TimeInForce? timeInForce = null, decimal? price = null, string? clientOrderId = null, CancellationToken ct = default);
    Task<HttpResult<CallResult<ToobitOrder>[]>> PlaceSpotMultipleOrdersAsync(IEnumerable<ToobitOrderRequest> orders, CancellationToken ct = default);
    Task<HttpResult<ToobitOrder>> CancelSpotOrderAsync(long? orderId = null, string? clientOrderId = null, CancellationToken ct = default);
    Task<HttpResult> CancelAllSpotOrdersAsync(string? symbol = null, OrderSide? side = null, CancellationToken ct = default);
    Task<HttpResult<ToobitCancelResult[]>> CancelSpotMultipleOrdersAsync(IEnumerable<long> orderIds, CancellationToken ct = default);
    Task<HttpResult<ToobitOrder>> GetSpotOrderAsync(long? orderId = null, string? clientOrderId = null, CancellationToken ct = default);
    Task<HttpResult<ToobitOrder[]>> GetSpotOpenOrdersAsync(long? orderId = null, string? symbol = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitOrder[]>> GetSpotOrdersAsync(long? orderId = null, string? symbol = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitUserTrade[]>> GetSpotUserTradesAsync(string symbol, long? fromId = null, long? toId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);

    // ----- USDT-M futures trading -----
    Task<HttpResult<ToobitFuturesOrder>> PlaceFuturesOrderAsync(string symbol, FuturesOrderSide orderSide, FuturesNewOrderType orderType, decimal quantity, decimal? price = null, PriceType? priceType = null, decimal? stopPrice = null, TimeInForce? timeInForce = null, string? clientOrderId = null, decimal? takeProfit = null, TriggerType? takeProfitTriggerType = null, decimal? takeProfitLimitPrice = null, OrderType? takeProfitOrderType = null, decimal? stopLoss = null, TriggerType? stopLossTriggerType = null, decimal? stopLossLimitPrice = null, OrderType? stopLossOrderType = null, CancellationToken ct = default);
    Task<HttpResult<CallResult<ToobitFuturesOrder>[]>> PlaceFuturesMultipleOrdersAsync(IEnumerable<ToobitFuturesOrderRequest> orders, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesOrder>> GetFuturesOrderAsync(long? orderId = null, string? clientOrderId = null, FuturesOrderType? orderType = null, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesOrder>> CancelFuturesOrderAsync(long? orderId = null, string? clientOrderId = null, FuturesOrderType? orderType = null, CancellationToken ct = default);
    Task<HttpResult> CancelAllFuturesOrdersAsync(string symbol, OrderSide side, CancellationToken ct = default);
    Task<HttpResult<ToobitCancelResult[]>> CancelFuturesMultipleOrdersAsync(IEnumerable<long> orderIds, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesOrder[]>> GetFuturesOpenOrdersAsync(string? symbol = null, long? orderId = null, FuturesOrderType? orderType = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesOrder[]>> GetFuturesOrderHistoryAsync(string? symbol = null, long? toId = null, FuturesOrderType? orderType = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);
    Task<HttpResult<ToobitTradingStop>> SetFuturesTradingStopAsync(string symbol, PositionSide positionSide, decimal? takeProfitPrice = null, decimal? stopLossPrice = null, TriggerType? takeProfitTriggerType = null, TriggerType? stopLossTriggerType = null, CancellationToken ct = default);
    Task<HttpResult<ToobitFuturesUserTrade[]>> GetFuturesUserTradesAsync(string symbol, long? fromId = null, long? toId = null, DateTime? startTime = null, DateTime? endTime = null, int? limit = null, CancellationToken ct = default);

    // ----- WebSocket market subscriptions -----
    Task<WebSocketResult<UpdateSubscription>> SubscribeSpotTickerAsync(string symbol, Action<DataEvent<ToobitTickerUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeSpotKlineAsync(string symbol, KlineInterval interval, Action<DataEvent<ToobitKlineUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeSpotOrderBookAsync(string symbol, Action<DataEvent<ToobitOrderBookUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeSpotTradesAsync(string symbol, Action<DataEvent<ToobitTradeUpdate[]>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesTickerAsync(string symbol, Action<DataEvent<ToobitTickerUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesKlineAsync(string symbol, KlineInterval interval, Action<DataEvent<ToobitKlineUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesOrderBookAsync(string symbol, Action<DataEvent<ToobitOrderBookUpdate>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesTradesAsync(string symbol, Action<DataEvent<ToobitTradeUpdate[]>> onMessage, CancellationToken ct = default);
    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesIndexPriceAsync(string symbol, Action<DataEvent<ToobitIndexUpdate>> onMessage, CancellationToken ct = default);

    // ----- User data subscriptions -----
    // Passing null lets Toobit.Net create, keep alive and stop the listen key.
    Task<WebSocketResult<UpdateSubscription>> SubscribeSpotUserDataAsync(
        string? listenKey,
        Action<DataEvent<ToobitAccountUpdate>>? onAccountMessage = null,
        Action<DataEvent<ToobitOrderUpdate[]>>? onOrderMessage = null,
        Action<DataEvent<ToobitUserTradeUpdate[]>>? onUserTradeMessage = null,
        CancellationToken ct = default);

    Task<WebSocketResult<UpdateSubscription>> SubscribeFuturesUserDataAsync(
        string? listenKey,
        Action<DataEvent<ToobitAccountUpdate[]>>? onAccountMessage = null,
        Action<DataEvent<ToobitFuturesOrderUpdate[]>>? onOrderMessage = null,
        Action<DataEvent<ToobitPositionUpdate[]>>? onPositionMessage = null,
        Action<DataEvent<ToobitUserTradeUpdate[]>>? onUserTradeMessage = null,
        CancellationToken ct = default);
}
