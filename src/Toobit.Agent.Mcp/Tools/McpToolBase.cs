using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Mcp.Tools;

/// <summary>
/// Shared dependency and formatting helpers for the official Toobit MCP tool
/// names. Write tools are disabled when <c>Agent:Mcp:ReadOnly</c> is true.
/// </summary>
public abstract class McpToolBase
{
    protected IExchangeService Exchange { get; }
    protected AgentOptions Options { get; }

    protected McpToolBase(IExchangeService exchange, IOptions<AgentOptions> options)
    {
        Exchange = exchange;
        Options = options.Value;
    }

    protected bool IsReadOnly => Options.Mcp.ReadOnly;

    protected bool IsAuthenticated =>
        !string.IsNullOrWhiteSpace(Options.Toobit.ApiKey) &&
        !string.IsNullOrWhiteSpace(Options.Toobit.ApiSecret);

    protected string? RejectWrite()
        => IsReadOnly
            ? ToobitResultFormatter.Error("The Toobit MCP server is running in read-only mode; write tools are disabled")
            : null;

    protected static string Format<T>(CryptoExchange.Net.Objects.HttpResult<T> result)
        => ToobitResultFormatter.Format(result);

    protected static string Format(CryptoExchange.Net.Objects.HttpResult result)
        => ToobitResultFormatter.Format(result);

    protected static string Fail(string message)
        => ToobitResultFormatter.Error(message);

    protected static bool IsFutures(string symbol) => ToobitSymbols.IsFutures(symbol);
}
