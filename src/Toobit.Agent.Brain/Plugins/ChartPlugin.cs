using System.ComponentModel;
using System.Text.Json;
using Microsoft.SemanticKernel;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Brain.Plugins;

/// <summary>
/// Semantic Kernel functions that let the agent draw on the user's Mini App
/// chart. Drawings persist in the server-side drawing store and are pushed
/// to any open Mini App session over SSE immediately.
/// </summary>
public sealed class ChartPlugin
{
    private static readonly string[] FrontendTimeframes = { "1m", "5m", "15m", "30m", "1h", "4h", "1d", "1w" };

    private readonly IDrawingStore _store;
    private readonly TelegramOptions _telegram;

    public ChartPlugin(IDrawingStore store, TelegramOptions telegram)
    {
        _store = store;
        _telegram = telegram;
    }

    private long OwnerId => ChartUserIds.OwnerId(_telegram);

    internal static string? NormalizeType(string? type) => ChartDrawings.NormalizeType(type);

    internal static JsonElement BuildDrawing(string normalizedType, long id, long t1, decimal p1, long? t2, decimal? p2, string color, string? text, decimal? sl, decimal? tp)
        => ChartDrawings.Build(normalizedType, id, t1, p1, t2, p2, color, text, sl, tp);

    private static long NewDrawingId() => ChartDrawings.NewId();

    [KernelFunction, Description("Draw a line/shape on the user's live chart in the Telegram Mini App. It appears instantly in their open chart. Types: trend, ray, ext, hline, vline, rect, fib, long, short, text. Times are unix seconds.")]
    public async Task<string> ChartDrawAsync(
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
        if (inst is null)
            return ToobitResultFormatter.Error($"Unknown symbol '{symbol}'. Use BTC/ETH/SOL/XRP futures symbols.");
        var normalized = NormalizeType(type);
        if (normalized is null)
            return ToobitResultFormatter.Error($"Unknown drawing type '{type}'. Use trend, ray, ext, hline, vline, rect, fib, long, short or text.");
        if (p1 <= 0)
            return ToobitResultFormatter.Error("p1 must be a positive price");

        var id = NewDrawingId();
        var drawing = BuildDrawing(normalized, id, t1, p1, t2, p2, color ?? "#f59e0b", text, sl, tp);
        var list = await _store.UpsertAsync(OwnerId, inst.Id, drawing, ct);
        return $"Drew {normalized} on {inst.DisplaySymbol} at {p1} (drawing id {id}). {list.Count} drawing(s) on this symbol now.";
    }

    [KernelFunction, Description("List the drawings currently on the user's chart (one symbol, or all symbols when omitted).")]
    public async Task<string> ChartListDrawingsAsync(
        [Description("Optional symbol filter: BTC-SWAP-USDT, BTCUSDT, BTCUSD or BTC")] string? symbol = null,
        CancellationToken ct = default)
    {
        if (symbol is not null)
        {
            var inst = ChartSymbolMap.Resolve(symbol);
            if (inst is null) return ToobitResultFormatter.Error($"Unknown symbol '{symbol}'.");
            var list = await _store.GetAsync(OwnerId, inst.Id, ct);
            return ToobitResultFormatter.Serialize(new { symbol = inst.DisplaySymbol, count = list.Count, drawings = list });
        }
        var all = await _store.GetAllAsync(OwnerId, ct);
        var map = all.ToDictionary(kv => ChartSymbolMap.ById(kv.Key)?.DisplaySymbol ?? kv.Key.ToString(), kv => (object)kv.Value);
        return ToobitResultFormatter.Serialize(new { drawingsBySymbol = map });
    }

    [KernelFunction, Description("Delete one drawing from the user's chart by symbol and drawing id (see ChartListDrawings).")]
    public async Task<string> ChartDeleteDrawingAsync(
        [Description("Symbol of the chart holding the drawing")] string symbol,
        [Description("Drawing id, as returned by ChartListDrawings")] string drawingId,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return ToobitResultFormatter.Error($"Unknown symbol '{symbol}'.");
        var list = await _store.DeleteAsync(OwnerId, inst.Id, drawingId, ct);
        return $"Deleted drawing {drawingId} on {inst.DisplaySymbol}. {list.Count} drawing(s) remain.";
    }

    [KernelFunction, Description("Remove every drawing from one of the user's charts.")]
    public async Task<string> ChartClearDrawingsAsync(
        [Description("Symbol whose drawings should be cleared")] string symbol,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return ToobitResultFormatter.Error($"Unknown symbol '{symbol}'.");
        await _store.ClearAsync(OwnerId, inst.Id, ct);
        return $"Cleared all drawings on {inst.DisplaySymbol}.";
    }

    [KernelFunction, Description("Switch the user's open Mini App chart to a symbol/timeframe. Fails gracefully if no Mini App is open (the view is still saved).")]
    public async Task<string> ChartSetViewAsync(
        [Description("Symbol: BTC-SWAP-USDT, BTCUSDT, BTCUSD or BTC")] string symbol,
        [Description("Timeframe: 1m, 5m, 15m, 30m, 1h, 4h, 1d or 1w")] string timeframe,
        CancellationToken ct = default)
    {
        var inst = ChartSymbolMap.Resolve(symbol);
        if (inst is null) return ToobitResultFormatter.Error($"Unknown symbol '{symbol}'.");
        if (!FrontendTimeframes.Contains(timeframe))
            return ToobitResultFormatter.Error($"Unsupported timeframe '{timeframe}'. Use one of: {string.Join(", ", FrontendTimeframes)}.");
        await _store.SetViewAsync(OwnerId, inst.Id, timeframe, ct);
        return $"Chart view set to {inst.DisplaySymbol} {timeframe}.";
    }
}
