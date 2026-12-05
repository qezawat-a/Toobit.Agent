using Toobit.Agent.Core.Models;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// Abstraction over the Toobit exchange (Spot + USDT-M Futures).
/// Implemented by Toobit.Agent.Exchange using Toobit.Net.
/// </summary>
public interface IExchangeService
{
    // ─── Market Data ───────────────────────────────────────────────

    Task<AgentResult<TickerInfo>> GetTickerAsync(string symbol, CancellationToken ct = default);

    Task<AgentResult<IReadOnlyList<TickerInfo>>> GetTickersAsync(CancellationToken ct = default);

    Task<AgentResult<object>> GetOrderBookAsync(string symbol, int limit = 20, CancellationToken ct = default);

    Task<AgentResult<object>> GetKlinesAsync(string symbol, string interval, int limit = 100, CancellationToken ct = default);

    Task<AgentResult<object>> GetMarkPriceAsync(string symbol, CancellationToken ct = default);

    Task<AgentResult<object>> GetFundingRateAsync(string symbol, CancellationToken ct = default);

    // ─── Account ───────────────────────────────────────────────────

    Task<AgentResult<AccountSummary>> GetAccountSummaryAsync(CancellationToken ct = default);

    Task<AgentResult<IReadOnlyList<BalanceInfo>>> GetBalancesAsync(CancellationToken ct = default);

    Task<AgentResult<IReadOnlyList<PositionInfo>>> GetPositionsAsync(string? symbol = null, CancellationToken ct = default);

    // ─── Spot Trading ──────────────────────────────────────────────

    Task<AgentResult<OrderInfo>> PlaceSpotOrderAsync(OrderRequest request, CancellationToken ct = default);

    Task<AgentResult<bool>> CancelSpotOrderAsync(string symbol, string orderId, CancellationToken ct = default);

    Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenSpotOrdersAsync(string? symbol = null, CancellationToken ct = default);

    // ─── Futures Trading ───────────────────────────────────────────

    Task<AgentResult<OrderInfo>> PlaceFuturesOrderAsync(OrderRequest request, CancellationToken ct = default);

    Task<AgentResult<bool>> CancelFuturesOrderAsync(string symbol, string orderId, CancellationToken ct = default);

    Task<AgentResult<IReadOnlyList<OrderInfo>>> GetOpenFuturesOrdersAsync(string? symbol = null, CancellationToken ct = default);

    Task<AgentResult<bool>> SetLeverageAsync(string symbol, int leverage, CancellationToken ct = default);

    Task<AgentResult<bool>> SetMarginTypeAsync(string symbol, string marginType, CancellationToken ct = default);

    Task<AgentResult<bool>> ClosePositionAsync(string symbol, string? positionSide = null, CancellationToken ct = default);

    // ─── WebSocket ─────────────────────────────────────────────────

    Task StartUserDataStreamAsync(CancellationToken ct = default);

    Task SubscribeTickerAsync(string symbol, Action<TickerInfo> onUpdate, CancellationToken ct = default);

    Task UnsubscribeAllAsync(CancellationToken ct = default);
}
