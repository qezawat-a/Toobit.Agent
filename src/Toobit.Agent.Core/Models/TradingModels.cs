namespace Toobit.Agent.Core.Models;

/// <summary>
/// Simple result wrapper used across the agent.
/// </summary>
public sealed class AgentResult<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }

    public static AgentResult<T> Ok(T data) => new() { Success = true, Data = data };
    public static AgentResult<T> Fail(string error, string? code = null) =>
        new() { Success = false, Error = error, ErrorCode = code };
}

public sealed class TickerInfo
{
    public required string Symbol { get; init; }
    public decimal LastPrice { get; init; }
    public decimal BidPrice { get; init; }
    public decimal AskPrice { get; init; }
    public decimal High24h { get; init; }
    public decimal Low24h { get; init; }
    public decimal Volume24h { get; init; }
    public decimal QuoteVolume24h { get; init; }
    public decimal PriceChangePercent { get; init; }
    public DateTime Timestamp { get; init; }
}

public sealed class OrderRequest
{
    public required string Symbol { get; init; }
    public required string Side { get; init; }          // BUY / SELL
    public required string OrderType { get; init; }     // LIMIT / MARKET / etc.
    public decimal? Quantity { get; init; }
    public decimal? Price { get; init; }
    public string? TimeInForce { get; init; }
    public bool ReduceOnly { get; init; }
    public string? ClientOrderId { get; init; }
    public decimal? StopPrice { get; init; }
    public string? PositionSide { get; init; }          // LONG / SHORT / BOTH (futures)
}

public sealed class OrderInfo
{
    public required string OrderId { get; init; }
    public string? ClientOrderId { get; init; }
    public required string Symbol { get; init; }
    public required string Side { get; init; }
    public required string OrderType { get; init; }
    public required string Status { get; init; }
    public decimal Quantity { get; init; }
    public decimal? Price { get; init; }
    public decimal ExecutedQuantity { get; init; }
    public decimal? AveragePrice { get; init; }
    public DateTime CreateTime { get; init; }
    public DateTime? UpdateTime { get; init; }
}

public sealed class PositionInfo
{
    public required string Symbol { get; init; }
    public required string PositionSide { get; init; }
    public decimal PositionAmount { get; init; }
    public decimal EntryPrice { get; init; }
    public decimal MarkPrice { get; init; }
    public decimal UnrealizedPnl { get; init; }
    public decimal Leverage { get; init; }
    public string MarginType { get; init; } = "cross";
    public decimal? LiquidationPrice { get; init; }
}

public sealed class BalanceInfo
{
    public required string Asset { get; init; }
    public decimal Free { get; init; }
    public decimal Locked { get; init; }
    public decimal Total => Free + Locked;
}

public sealed class AccountSummary
{
    public List<BalanceInfo> Balances { get; init; } = new();
    public List<PositionInfo> Positions { get; init; } = new();
    public decimal TotalEquity { get; init; }
    public decimal AvailableBalance { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}
