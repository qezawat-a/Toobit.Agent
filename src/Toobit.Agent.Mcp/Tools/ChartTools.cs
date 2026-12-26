using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Mcp.Tools;

/// <summary>
/// MCP tools that draw on the user's Telegram Mini App chart. Drawings are
/// stored server-side and pushed live to any open Mini App session.
/// Tool names: chart_draw, chart_list_drawings, chart_delete_drawing,
/// chart_clear_drawings, chart_set_view.
/// </summary>
[McpServerToolType]
public sealed class ChartTools : McpToolBase
{
    private static readonly string[] FrontendTimeframes = { "1m", "5m", "15m", "30m", "1h", "4h", "1d", "1w" };

    private readonly IDrawingStore _store;

    public ChartTools(IExchangeService exchange, IOptions<AgentOptions> options, IDrawingStore store)
        : base(exchange, options)
    {
        _store = store;
    }

    private long OwnerId => ChartUserIds.OwnerId(Options.Telegram);

    [McpServerTool, Description("Draw a line/shape on the user's live Mini App chart (appears instantly). Types: trend, ray, ext, hline, vline, rect, fib, long, short, text. Times are unix seconds.")]
    public async Task<string> chart_draw(
        [Description("Symbol: BTC-SWAP-USDT, BTCUSDT, BTCUSD or BTC")] string symbol,
        [Description("Drawing type: trend, ray, ext, hline, vline, rect, fib, long, short or text")] string type,
        [Description("Start time, unix seconds")] long t1,
        [Description("Start price")] decimal p1,
        [Description("End time, unix seconds (two-point drawings)")] long? t2 = null,
        [Description("End price (two-point drawings)")] decimal? p2 = null,
        [Description("Color hex, e.g. #f59e0b")] string? color = null,
        [Description("Text content for type=text")] string? text = null,
        [Description("Stop-loss price for long/short drawings")] decimal? sl = null,
        [Description("Take-profit price for long/short drawings")] decimal? tp = null,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return Fail($"Unknown symbol '{symbol}'. Use BTC/ETH/SOL/XRP futures symbols.");
        var normalized = ChartDrawings.NormalizeType(type);
        if (normalized is null) return Fail($"Unknown drawing type '{type}'. Use trend, ray, ext, hline, vline, rect, fib, long, short or text.");
        if (p1 <= 0) return Fail("p1 must be a positive price");
        var id = ChartDrawings.NewId();
        var drawing = ChartDrawings.Build(normalized, id, t1, p1, t2, p2, color, text, sl, tp);
        var list = await _store.UpsertAsync(OwnerId, inst.Id, drawing, ct);
        return JsonSerializer.Serialize(new { ok = true, drawingId = id, symbol = inst.DisplaySymbol, type = normalized, drawingsOnSymbol = list.Count });
    }

    [McpServerTool, Description("List drawings on the user's Mini App chart (one symbol, or all when symbol is omitted).")]
    public async Task<string> chart_list_drawings(
        [Description("Optional symbol filter: BTC-SWAP-USDT, BTCUSDT, BTCUSD or BTC")] string? symbol = null,
        CancellationToken ct = default)
    {
        if (symbol is not null)
        {
            var inst = ChartSymbolMap.Resolve(symbol);
            if (inst is null) return Fail($"Unknown symbol '{symbol}'.");
            var list = await _store.GetAsync(OwnerId, inst.Id, ct);
            return JsonSerializer.Serialize(new { symbol = inst.DisplaySymbol, count = list.Count, drawings = list });
        }
        var all = await _store.GetAllAsync(OwnerId, ct);
        var map = all.ToDictionary(kv => ChartSymbolMap.ById(kv.Key)?.DisplaySymbol ?? kv.Key.ToString(), kv => (object)kv.Value);
        return JsonSerializer.Serialize(new { drawingsBySymbol = map });
    }

    [McpServerTool, Description("Delete one drawing from the user's chart by symbol and drawing id.")]
    public async Task<string> chart_delete_drawing(
        [Description("Symbol of the chart holding the drawing")] string symbol,
        [Description("Drawing id, as returned by chart_list_drawings")] string drawingId,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return Fail($"Unknown symbol '{symbol}'.");
        var list = await _store.DeleteAsync(OwnerId, inst.Id, drawingId, ct);
        return JsonSerializer.Serialize(new { ok = true, symbol = inst.DisplaySymbol, remaining = list.Count });
    }

    [McpServerTool, Description("Remove every drawing from one of the user's charts.")]
    public async Task<string> chart_clear_drawings(
        [Description("Symbol whose drawings should be cleared")] string symbol,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return Fail($"Unknown symbol '{symbol}'.");
        await _store.ClearAsync(OwnerId, inst.Id, ct);
        return JsonSerializer.Serialize(new { ok = true, symbol = inst.DisplaySymbol, remaining = 0 });
    }

    [McpServerTool, Description("Switch the user's open Mini App chart to a symbol/timeframe (saved even if no Mini App is open).")]
    public async Task<string> chart_set_view(
        [Description("Symbol: BTC-SWAP-USDT, BTCUSDT, BTCUSD or BTC")] string symbol,
        [Description("Timeframe: 1m, 5m, 15m, 30m, 1h, 4h, 1d or 1w")] string timeframe,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return Fail($"Unknown symbol '{symbol}'.");
        if (!FrontendTimeframes.Contains(timeframe))
            return Fail($"Unsupported timeframe '{timeframe}'. Use one of: {string.Join(", ", FrontendTimeframes)}.");
        await _store.SetViewAsync(OwnerId, inst.Id, timeframe, ct);
        return JsonSerializer.Serialize(new { ok = true, symbol = inst.DisplaySymbol, timeframe });
    }
}
