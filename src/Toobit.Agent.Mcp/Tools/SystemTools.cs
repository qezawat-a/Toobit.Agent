using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Mcp.Tools;

[McpServerToolType]
public sealed class SystemTools : McpToolBase
{
    public SystemTools(IExchangeService exchange, IOptions<AgentOptions> options)
        : base(exchange, options)
    {
    }

    [McpServerTool, Description("Get Toobit MCP server capabilities, read-only state, auth state and the official tool groups implemented by this server. Official tool: system_get_capabilities.")]
    public Task<string> system_get_capabilities(CancellationToken ct = default)
    {
        var payload = new
        {
            name = Options.Mcp.ServerName,
            version = Options.Mcp.ServerVersion,
            library = "Toobit.Net",
            libraryVersion = "4.11.0",
            readOnly = IsReadOnly,
            authenticated = IsAuthenticated,
            modules = new[] { "market", "spot", "futures", "account", "system", "trade" },
            symbolFormats = new
            {
                spot = "BTCUSDT",
                usdtFutures = "BTC-SWAP-USDT"
            },
            futuresOrderSideValues = new[] { "BUY_OPEN", "SELL_OPEN", "BUY_CLOSE", "SELL_CLOSE" },
            unsupportedByLibrary = new[]
            {
                "market_get_merged_depth",
                "market_get_open_interest",
                "market_get_long_short_ratio",
                "market_get_insurance_fund",
                "futures_amend_order",
                "futures_get_history_positions",
                "futures_auto_add_margin",
                "futures_get_today_pnl"
            }
        };

        return Task.FromResult(JsonSerializer.Serialize(payload));
    }
}
