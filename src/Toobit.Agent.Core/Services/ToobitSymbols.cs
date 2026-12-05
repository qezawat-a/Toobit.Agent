namespace Toobit.Agent.Core.Services;

/// <summary>
/// Symbol helpers based on the official Toobit symbol formats:
/// spot <c>BTCUSDT</c>, USDT-M futures <c>BTC-SWAP-USDT</c>.
/// </summary>
public static class ToobitSymbols
{
    public static bool IsFutures(string symbol) =>
        symbol.Contains("-SWAP-", StringComparison.OrdinalIgnoreCase);
}
