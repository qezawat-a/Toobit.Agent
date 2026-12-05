using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;

namespace Toobit.Agent.Mcp.Tools;

[McpServerToolType]
public sealed class AccountTools : McpToolBase
{
    private readonly AuditLog _audit;

    public AccountTools(IExchangeService exchange, IOptions<AgentOptions> options, AuditLog audit)
        : base(exchange, options)
    {
        _audit = audit;
    }

    [McpServerTool, Description("Get spot account balances. Official tool: account_get_info.")]
    public async Task<string> account_get_info(CancellationToken ct = default)
        => Format(await Exchange.GetSpotBalancesAsync(ct));

    [McpServerTool, Description("Check whether the configured Toobit API key/secret can access the spot account. Official tool: account_check_api_key.")]
    public async Task<string> account_check_api_key(CancellationToken ct = default)
    {
        var result = await Exchange.GetSpotBalancesAsync(ct);
        return JsonSerializer.Serialize(new
        {
            valid = result.Success,
            authenticated = IsAuthenticated,
            error = result.Error?.Message
        });
    }

    [McpServerTool, Description("Get spot account balance flow / ledger. Official tool: account_get_balance_flow.")]
    public async Task<string> account_get_balance_flow(
        [Description("Optional account type: 1 for spot, 3 for futures where supported by Toobit")] int? accountType = null,
        [Description("Optional asset")] string? asset = null,
        [Description("Optional numeric flow type")] int? flowType = null,
        [Description("Optional from id")] long? fromId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetSpotTransactionHistoryAsync(
            accountType,
            asset,
            flowType,
            fromId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    [McpServerTool, Description("Get sub-accounts for the current API key. Official tool: account_get_sub_accounts.")]
    public async Task<string> account_get_sub_accounts(CancellationToken ct = default)
        => Format(await Exchange.GetSubAccountsAsync(ct));

    [McpServerTool, Description("Transfer assets between parent and child accounts. Official tool: account_sub_transfer.")]
    public async Task<string> account_sub_transfer(
        [Description("Source uid")] long fromUid,
        [Description("Destination uid")] long toUid,
        [Description("SPOT or FUTURES")] string fromAccountType,
        [Description("SPOT or FUTURES")] string toAccountType,
        [Description("Asset, e.g. USDT")] string asset,
        [Description("Quantity")] decimal quantity,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;
        if (!TryParseAccountType(fromAccountType, out var fromType))
            return Fail($"Invalid fromAccountType '{fromAccountType}'");
        if (!TryParseAccountType(toAccountType, out var toType))
            return Fail($"Invalid toAccountType '{toAccountType}'");

        var result = await Exchange.TransferAsync(fromUid, toUid, fromType, toType, asset, quantity, ct);
        if (result.Success)
            _audit.Record("account", "sub_transfer", new { fromUid, toUid, fromAccountType, toAccountType, asset, quantity });
        return Format(result);
    }

    [McpServerTool, Description("Withdraw an asset. Official tool: account_withdraw.")]
    public async Task<string> account_withdraw(
        [Description("Asset, e.g. USDT")] string asset,
        [Description("Destination address")] string address,
        [Description("Quantity")] decimal quantity,
        [Description("Optional network")] string? network = null,
        [Description("Optional address tag/memo")] string? tag = null,
        [Description("Optional vasp code")] string? vaspCode = null,
        [Description("Optional target first name")] string? targetPersonFirstName = null,
        [Description("Optional target last name")] string? targetPersonLastName = null,
        [Description("Optional client order id")] string? clientOrderId = null,
        CancellationToken ct = default)
    {
        if (RejectWrite() is { } rejected) return rejected;

        var result = await Exchange.WithdrawAsync(
            asset,
            address,
            quantity,
            network,
            tag,
            vaspCode,
            targetPersonFirstName,
            targetPersonLastName,
            clientOrderId,
            ct);

        if (result.Success)
            _audit.Record("account", "withdraw", new { asset, address, quantity, network, tag, clientOrderId, result = result.Data });
        return Format(result);
    }

    [McpServerTool, Description("Get a deposit address for an asset and network. Official tool: account_get_deposit_address.")]
    public async Task<string> account_get_deposit_address(
        [Description("Asset, e.g. USDT")] string asset,
        [Description("Network, e.g. TRC20")] string network,
        CancellationToken ct = default)
        => Format(await Exchange.GetDepositAddressAsync(asset, network, ct));

    [McpServerTool, Description("Get deposit orders/history. Official tool: account_get_deposit_orders.")]
    public async Task<string> account_get_deposit_orders(
        [Description("Optional asset")] string? asset = null,
        [Description("Optional from id")] string? fromId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetDepositsAsync(
            asset,
            fromId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    [McpServerTool, Description("Get withdrawal orders/history. Official tool: account_get_withdraw_orders.")]
    public async Task<string> account_get_withdraw_orders(
        [Description("Optional asset")] string? asset = null,
        [Description("Optional from id")] string? fromId = null,
        [Description("Optional withdraw order id")] long? withdrawOrderId = null,
        [Description("Start time in milliseconds")] long? startTime = null,
        [Description("End time in milliseconds")] long? endTime = null,
        [Description("Max results")] int? limit = null,
        CancellationToken ct = default)
        => Format(await Exchange.GetWithdrawalsAsync(
            asset,
            fromId,
            withdrawOrderId,
            ToobitEnumParser.FromMilliseconds(startTime),
            ToobitEnumParser.FromMilliseconds(endTime),
            limit,
            ct));

    [McpServerTool, Description("Get locally recorded trade history for this MCP server. Official tool: trade_get_history.")]
    public Task<string> trade_get_history(
        [Description("Number of most recent entries")] int limit = 50,
        CancellationToken ct = default)
        => Task.FromResult(_audit.Read(limit));

    private static bool TryParseAccountType(string value, out AccountType accountType)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "SPOT":
            case "MAIN":
                accountType = AccountType.Spot;
                return true;
            case "FUTURES":
                accountType = AccountType.Futures;
                return true;
            default:
                accountType = default;
                return false;
        }
    }
}
