using System.Text.Json;
using System.Text.Json.Nodes;
using Toobit.Agent.Core.Configuration;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// One futures instrument shown in the Mini App chart. The frontend
/// (vendored OpenTick) identifies markets by the numeric <see cref="Id"/>;
/// the agent and the server map ids to real Toobit USDT-M symbols here.
/// </summary>
public sealed record ChartInstrument(int Id, string DisplaySymbol, string FuturesSymbol, string SpotSymbol, string BaseAsset, decimal DefaultTickSize, int MaxLeverage);

public static class ChartSymbolMap
{
    public static readonly IReadOnlyList<ChartInstrument> Instruments = new[]
    {
        new ChartInstrument(1, "BTCUSD", "BTC-SWAP-USDT", "BTCUSDT", "BTC", 0.1m, 20),
        new ChartInstrument(2, "ETHUSD", "ETH-SWAP-USDT", "ETHUSDT", "ETH", 0.01m, 20),
        new ChartInstrument(3, "SOLUSD", "SOL-SWAP-USDT", "SOLUSDT", "SOL", 0.01m, 10),
        new ChartInstrument(4, "XRPUSD", "XRP-SWAP-USDT", "XRPUSDT", "XRP", 0.0001m, 10),
    };

    public static ChartInstrument? ById(int id) => Instruments.FirstOrDefault(i => i.Id == id);

    /// <summary>
    /// Resolve a frontend id (1..4), a display symbol (BTCUSD), a spot symbol
    /// (BTCUSDT), a futures symbol (BTC-SWAP-USDT) or a bare base (BTC).
    /// </summary>
    public static ChartInstrument? Resolve(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().ToUpperInvariant();
        if (int.TryParse(v, out var id))
            return ById(id);
        return Instruments.FirstOrDefault(i =>
            i.DisplaySymbol.Equals(v, StringComparison.OrdinalIgnoreCase) ||
            i.FuturesSymbol.Equals(v, StringComparison.OrdinalIgnoreCase) ||
            i.SpotSymbol.Equals(v, StringComparison.OrdinalIgnoreCase) ||
            i.BaseAsset.Equals(v, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Server-side chart drawings, per Telegram user and per instrument.
/// The Mini App replaces every symbol's list through <see cref="SaveAllAsync"/>;
/// the agent uses Upsert/Delete/Clear. Every mutation raises <see cref="Changed"/>
/// so the web host can broadcast it to open Mini App sessions over SSE.
/// Drawings are opaque JSON objects in the frontend's own shape
/// ({id,type,a:{t,p},b:{t,p},color,text?,sl?,tp?}).
/// </summary>
public interface IDrawingStore
{
    /// <summary>Raised after a mutation: (userId, symbolId, drawings for that symbol).</summary>
    event Action<long, int, IReadOnlyList<JsonElement>>? Changed;

    /// <summary>Raised when the agent switches a user's chart view: (userId, symbolId, timeframe).</summary>
    event Action<long, int, string>? ViewChanged;

    Task<IReadOnlyDictionary<int, List<JsonElement>>> GetAllAsync(long userId, CancellationToken ct = default);
    Task<List<JsonElement>> GetAsync(long userId, int symbolId, CancellationToken ct = default);

    /// <summary>Replace the whole drawings map (Mini App save). Keys are instrument ids.</summary>
    Task SaveAllAsync(long userId, IReadOnlyDictionary<int, List<JsonElement>> drawings, CancellationToken ct = default);

    /// <summary>Insert or replace one drawing (matched by its "id" property). Returns the symbol's list.</summary>
    Task<List<JsonElement>> UpsertAsync(long userId, int symbolId, JsonElement drawing, CancellationToken ct = default);

    /// <summary>Delete one drawing by id. Returns the symbol's remaining list.</summary>
    Task<List<JsonElement>> DeleteAsync(long userId, int symbolId, string drawingId, CancellationToken ct = default);

    /// <summary>Delete every drawing of one symbol. Returns an empty list.</summary>
    Task<List<JsonElement>> ClearAsync(long userId, int symbolId, CancellationToken ct = default);

    Task<(int SymbolId, string Timeframe)?> GetViewAsync(long userId, CancellationToken ct = default);
    Task SetViewAsync(long userId, int symbolId, string timeframe, CancellationToken ct = default);
}

/// <summary>
/// The single bucket the agent draws into: the first allow-listed Telegram
/// user (the owner), or 0 when no allow-list is configured (local/dev mode,
/// which is also the bucket the Mini App uses when auth is disabled).
/// </summary>
/// <summary>
/// Builds drawing JSON in the exact shape the Mini App frontend renders:
/// {id, type, a:{t,p}, b?:{t,p}, color, text?, sl?, tp?} with frontend type
/// names trend/ray/ext/hline/vline/rect/fib/long/short/measure/text.
/// </summary>
public static class ChartDrawings
{
    public static string? NormalizeType(string? type) => (type ?? "").Trim().ToLowerInvariant() switch
    {
        "trend" or "trendline" => "trend",
        "ray" => "ray",
        "ext" or "extended" or "extendedline" or "extended-line" => "ext",
        "hline" or "horizontal" or "horizontal-line" or "horizontalline" => "hline",
        "vline" or "vertical" or "vertical-line" or "verticalline" => "vline",
        "rect" or "rectangle" => "rect",
        "fib" or "fibonacci" => "fib",
        "long" => "long",
        "short" => "short",
        "text" or "note" => "text",
        "measure" => "measure",
        _ => null
    };

    public static JsonElement Build(string normalizedType, long id, long t1, decimal p1, long? t2, decimal? p2, string? color, string? text, decimal? sl, decimal? tp)
    {
        var obj = new JsonObject
        {
            ["id"] = id,
            ["type"] = normalizedType,
            ["a"] = new JsonObject { ["t"] = t1, ["p"] = (double)p1 },
            ["color"] = string.IsNullOrWhiteSpace(color) ? "#f59e0b" : color
        };
        var twoPoint = normalizedType is "trend" or "ray" or "ext" or "rect" or "fib" or "long" or "short" or "measure";
        if (twoPoint)
        {
            obj["b"] = new JsonObject
            {
                ["t"] = t2 ?? t1,
                ["p"] = (double)(p2 ?? p1)
            };
        }
        if (normalizedType == "text")
        {
            var safe = string.IsNullOrWhiteSpace(text) ? "note" : text;
            obj["text"] = safe[..Math.Min(120, safe.Length)];
        }
        if (normalizedType == "long")
        {
            obj["sl"] = new JsonObject { ["t"] = t2 ?? t1, ["p"] = (double)(sl ?? p1 * 0.98m) };
            obj["tp"] = new JsonObject { ["t"] = t2 ?? t1, ["p"] = (double)(tp ?? p1 * 1.04m) };
        }
        if (normalizedType == "short")
        {
            obj["sl"] = new JsonObject { ["t"] = t2 ?? t1, ["p"] = (double)(sl ?? p1 * 1.02m) };
            obj["tp"] = new JsonObject { ["t"] = t2 ?? t1, ["p"] = (double)(tp ?? p1 * 0.96m) };
        }
        return JsonSerializer.Deserialize<JsonElement>(obj.ToJsonString());
    }

    public static long NewId()
        => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000 + Random.Shared.Next(0, 1000);
}

public static class ChartUserIds
{
    public static long OwnerId(TelegramOptions telegram)
    {
        if (!string.IsNullOrWhiteSpace(telegram.AllowedUserIds))
        {
            foreach (var part in telegram.AllowedUserIds.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (long.TryParse(part.Trim(), out var id))
                    return id;
            }
        }
        return 0;
    }
}
