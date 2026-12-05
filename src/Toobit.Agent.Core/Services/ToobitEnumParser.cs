using Toobit.Net.Enums;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// Strict parsers for the string values used by the official Toobit REST/MCP
/// documentation. Unsupported values return false with a readable reason
/// instead of being silently mapped to a different order type.
/// </summary>
public static class ToobitEnumParser
{
    public static bool TryParseOrderSide(string value, out OrderSide side)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "BUY":
                side = OrderSide.Buy;
                return true;
            case "SELL":
                side = OrderSide.Sell;
                return true;
            default:
                side = default;
                return false;
        }
    }

    public static bool TryParseOrderType(string value, out OrderType type)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "LIMIT":
                type = OrderType.Limit;
                return true;
            case "MARKET":
                type = OrderType.Market;
                return true;
            case "LIMIT_MAKER":
                type = OrderType.LimitMaker;
                return true;
            default:
                type = default;
                return false;
        }
    }

    public static bool TryParseTimeInForce(string value, out TimeInForce timeInForce)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "GTC":
                timeInForce = TimeInForce.GoodTillCanceled;
                return true;
            case "IOC":
                timeInForce = TimeInForce.ImmediateOrCancel;
                return true;
            case "FOK":
                timeInForce = TimeInForce.FillOrKill;
                return true;
            case "LIMIT_MAKER":
                timeInForce = TimeInForce.LimitMaker;
                return true;
            default:
                timeInForce = default;
                return false;
        }
    }

    public static bool TryParseFuturesOrderSide(string value, out FuturesOrderSide side)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "BUY_OPEN":
                side = FuturesOrderSide.BuyOpen;
                return true;
            case "SELL_OPEN":
                side = FuturesOrderSide.SellOpen;
                return true;
            case "BUY_CLOSE":
                side = FuturesOrderSide.BuyClose;
                return true;
            case "SELL_CLOSE":
                side = FuturesOrderSide.SellClose;
                return true;
            default:
                side = default;
                return false;
        }
    }

    public static bool TryParseFuturesOrderType(string value, out FuturesOrderType type)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "LIMIT":
                type = FuturesOrderType.Limit;
                return true;
            case "MARKET":
                type = FuturesOrderType.Market;
                return true;
            case "STOP":
                type = FuturesOrderType.Stop;
                return true;
            default:
                type = default;
                return false;
        }
    }

    public static bool TryParsePriceType(string value, out PriceType priceType)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "INPUT":
                priceType = PriceType.Input;
                return true;
            case "OPPONENT":
                priceType = PriceType.Opponent;
                return true;
            case "QUEUE":
                priceType = PriceType.Queue;
                return true;
            case "OVER":
                priceType = PriceType.Over;
                return true;
            case "MARKET":
                priceType = PriceType.Market;
                return true;
            default:
                priceType = default;
                return false;
        }
    }

    public static bool TryParsePositionSide(string value, out PositionSide side)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "LONG":
                side = PositionSide.Long;
                return true;
            case "SHORT":
                side = PositionSide.Short;
                return true;
            default:
                side = default;
                return false;
        }
    }

    public static bool TryParseMarginType(string value, out MarginType marginType)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "CROSS":
                marginType = MarginType.Cross;
                return true;
            case "ISOLATED":
                marginType = MarginType.Isolated;
                return true;
            default:
                marginType = default;
                return false;
        }
    }

    public static bool TryParseTriggerType(string value, out TriggerType triggerType)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "MARK_PRICE":
                triggerType = TriggerType.MarkPrice;
                return true;
            case "CONTRACT_PRICE":
                triggerType = TriggerType.ContractPrice;
                return true;
            default:
                triggerType = default;
                return false;
        }
    }

    public static bool TryParseKlineInterval(string value, out KlineInterval interval)
    {
        switch (value.Trim())
        {
            case "1m":
                interval = KlineInterval.OneMinute;
                return true;
            case "3m":
                interval = KlineInterval.ThreeMinutes;
                return true;
            case "5m":
                interval = KlineInterval.FiveMinutes;
                return true;
            case "15m":
                interval = KlineInterval.FifteenMinutes;
                return true;
            case "30m":
                interval = KlineInterval.ThirtyMinutes;
                return true;
            case "1h":
                interval = KlineInterval.OneHour;
                return true;
            case "2h":
                interval = KlineInterval.TwoHours;
                return true;
            case "4h":
                interval = KlineInterval.FourHours;
                return true;
            case "6h":
                interval = KlineInterval.SixHours;
                return true;
            case "8h":
                interval = KlineInterval.EightHours;
                return true;
            case "12h":
                interval = KlineInterval.TwelveHours;
                return true;
            case "1d":
                interval = KlineInterval.OneDay;
                return true;
            case "1w":
                interval = KlineInterval.OneWeek;
                return true;
            case "1M":
                interval = KlineInterval.OneMonth;
                return true;
            default:
                interval = default;
                return false;
        }
    }

    public static DateTime? FromMilliseconds(long? value) =>
        value is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(value.Value).UtcDateTime;
}
