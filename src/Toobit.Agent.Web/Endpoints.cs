using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;
using Toobit.Net.Objects.Models;

namespace Toobit.Agent.Web;

/// <summary>
/// HTTP API behind the vendored OpenTick Mini App. The frontend's
/// RemoteBackend expects {ok:true} envelopes on the /api/* routes below
/// (instruments and alerts are bare arrays, exactly like the local engine).
/// All exchange calls stay server-side through IExchangeService; the browser
/// never sees Toobit credentials.
/// </summary>
public static class MiniAppEndpoints
{
    private static readonly Dictionary<string, long> TfSecs = new()
    {
        ["1m"] = 60, ["3m"] = 180, ["5m"] = 300, ["15m"] = 900, ["30m"] = 1800,
        ["1h"] = 3600, ["2h"] = 7200, ["4h"] = 14400, ["6h"] = 21600,
        ["8h"] = 28800, ["12h"] = 43200, ["1d"] = 86400, ["1w"] = 604800, ["1M"] = 2592000
    };

    public static void MapMiniApp(this WebApplication app)
    {
        var exchange = app.Services.GetRequiredService<IExchangeService>();
        var options = app.Services.GetRequiredService<IOptions<AgentOptions>>().Value;
        var auth = app.Services.GetRequiredService<TelegramAuthService>();
        var drawings = app.Services.GetRequiredService<IDrawingStore>();
        var alerts = app.Services.GetRequiredService<AlertService>();
        var replaySvc = app.Services.GetRequiredService<ReplayService>();
        var quotes = app.Services.GetRequiredService<QuoteService>();
        var klines = app.Services.GetRequiredService<KlineCache>();
        var registry = app.Services.GetRequiredService<PositionRegistry>();
        var hub = app.Services.GetRequiredService<SseHub>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Toobit.Agent.Web");

        var tickCache = new System.Collections.Concurrent.ConcurrentDictionary<int, (DateTimeOffset At, decimal Tick)>();
        var accountGate = new SemaphoreSlim(1, 1);
        (DateTimeOffset At, Dictionary<string, object?> Payload, Dictionary<string, object?> Summary)? accountCache = null;

        IResult Fail(string message) => Results.Json(new { ok = false, error = message });
        long Uid(HttpContext ctx) => ctx.Items.TryGetValue("uid", out var v) && v is long id ? id : 0;

        static long ToUnixMs(DateTime dt)
        {
            var utc = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            return (long)(utc - DateTime.UnixEpoch).TotalMilliseconds;
        }

        static decimal? BodyDecimal(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.Number => v.GetDecimal(),
                JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) => d,
                _ => null
            };
        }

        static string? BodyString(JsonElement root, string name)
            => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        static async Task<JsonElement> ReadBody(HttpContext ctx, CancellationToken ct)
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ct);
            return doc.RootElement.Clone();
        }

        string? TradingBlock()
        {
            if (!options.Web.TradingEnabled)
                return "Live trading is disabled on the server (Agent:Web:TradingEnabled=false)";
            if (options.Mcp.ReadOnly)
                return "Server is in read-only mode (Agent:Mcp:ReadOnly=true); order placement is blocked";
            return null;
        }

        async Task<decimal> TickSizeAsync(ChartInstrument inst, CancellationToken ct)
        {
            if (tickCache.TryGetValue(inst.Id, out var hit) && DateTimeOffset.UtcNow - hit.At < TimeSpan.FromMinutes(10))
                return hit.Tick;
            var tick = inst.DefaultTickSize;
            try
            {
                var info = await exchange.GetFuturesExchangeInfoAsync(ct);
                var sym = info.Data?.ContractSymbols?.FirstOrDefault(s =>
                    string.Equals(s.Symbol, inst.FuturesSymbol, StringComparison.OrdinalIgnoreCase));
                if (sym?.PriceFilter?.TickSize is { } t && t > 0)
                    tick = t;
            }
            catch
            {
                // keep default
            }
            tickCache[inst.Id] = (DateTimeOffset.UtcNow, tick);
            return tick;
        }

        async Task<(Dictionary<string, object?> Payload, Dictionary<string, object?> Summary)> BuildAccountAsync(bool force, CancellationToken ct)
        {
            if (!force && accountCache is { } c && DateTimeOffset.UtcNow - c.At < TimeSpan.FromSeconds(5))
                return (c.Payload, c.Summary);
            await accountGate.WaitAsync(ct);
            try
            {
                if (!force && accountCache is { } c2 && DateTimeOffset.UtcNow - c2.At < TimeSpan.FromSeconds(5))
                    return (c2.Payload, c2.Summary);

                var balancesTask = exchange.GetFuturesBalancesAsync(ct);
                var positionsTask = exchange.GetPositionsAsync(ct: ct);
                var ordersTask = exchange.GetFuturesOpenOrdersAsync(ct: ct);
                await Task.WhenAll(balancesTask, positionsTask, ordersTask);

                var usdt = balancesTask.Result.Data?.FirstOrDefault(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase));
                var positions = positionsTask.Result.Data ?? Array.Empty<ToobitPosition>();
                var openOrders = ordersTask.Result.Data ?? Array.Empty<ToobitFuturesOrder>();

                var posObjs = new List<object>();
                var regEntries = new List<(long, PositionRegistry.Entry)>();
                long nextId = 1;
                decimal unrealized = 0, realized = 0;
                foreach (var p in positions)
                {
                    if (p.Position == 0) continue;
                    var inst = ChartSymbolMap.Resolve(p.Symbol);
                    if (inst is null) continue;
                    var side = p.PositionSide == PositionSide.Long ? "LONG" : "SHORT";
                    var qty = Math.Abs(p.Position);
                    var id = nextId++;
                    regEntries.Add((id, new PositionRegistry.Entry(inst.Id, inst.FuturesSymbol, side, qty)));
                    unrealized += p.UnrealizedPnl;
                    realized += p.RealizedPnl;
                    posObjs.Add(new
                    {
                        id,
                        symbolId = inst.Id,
                        side,
                        qty = (double)qty,
                        entry = (double)p.AveragePrice,
                        mark = (double)p.LastPrice,
                        sl = 0.0,
                        tp = 0.0,
                        margin = (double)p.Margin,
                        pnl = (double)p.UnrealizedPnl,
                        openedMs = 0L
                    });
                }
                registry.Replace(regEntries);

                var orderObjs = openOrders.Select(o =>
                {
                    var inst = ChartSymbolMap.Resolve(o.Symbol);
                    var sideStr = o.OrderSide.ToString();
                    var kind = o.PriceType == PriceType.Market
                        ? "MARKET"
                        : o.OrderType.ToString().ToUpperInvariant();
                    return (object)new
                    {
                        id = o.OrderId,
                        symbolId = inst?.Id ?? 0,
                        side = sideStr.StartsWith("Buy", StringComparison.OrdinalIgnoreCase) ? "LONG" : "SHORT",
                        kind,
                        status = o.Status.ToString().ToUpperInvariant(),
                        triggered = false,
                        qty = (double)o.Quantity,
                        limit = (double)o.Price,
                        stop = (double)(o.StopPrice ?? 0m),
                        sl = 0.0,
                        tp = 0.0,
                        reserved = (double)(o.MarginLocked ?? 0m),
                        createdMs = ToUnixMs(o.CreateTime)
                    };
                }).ToList();

                var fills = new List<object>();
                foreach (var inst in ChartSymbolMap.Instruments)
                {
                    try
                    {
                        var trades = await exchange.GetFuturesUserTradesAsync(inst.FuturesSymbol, limit: 20, ct: ct);
                        if (trades.Data is null) continue;
                        foreach (var t in trades.Data)
                        {
                            fills.Add(new
                            {
                                id = t.Id,
                                orderId = t.OrderId,
                                symbolId = inst.Id,
                                side = (t.OrderSide?.ToString() ?? "").StartsWith("Buy", StringComparison.OrdinalIgnoreCase) ? "LONG" : "SHORT",
                                qty = (double)t.Quantity,
                                price = (double)t.Price,
                                fee = (double)t.Fee,
                                ms = ToUnixMs(t.Timestamp)
                            });
                        }
                    }
                    catch
                    {
                        // fills are best-effort
                    }
                }

                var spotBalances = new List<object>();
                try
                {
                    var spot = await exchange.GetSpotBalancesAsync(ct);
                    if (spot.Data?.Balances is not null)
                    {
                        foreach (var b in spot.Data.Balances)
                            spotBalances.Add(new { asset = b.Asset, total = (double)b.Total, free = (double)b.Free, locked = (double)b.Locked });
                    }
                }
                catch
                {
                    // spot section is informational
                }

                var total = usdt?.TotalBalance ?? 0m;
                var crossPnl = usdt?.CrossUnrealizedPnl ?? 0m;
                var summary = new Dictionary<string, object?>
                {
                    ["balance"] = (double)total,
                    ["equity"] = (double)(total + crossPnl),
                    ["marginUsed"] = (double)((usdt?.PositionMargin ?? 0) + (usdt?.OrderMargin ?? 0)),
                    ["freeMargin"] = (double)(usdt?.AvailableBalance ?? 0),
                    ["unrealizedPnl"] = (double)unrealized,
                    ["realizedPnl"] = (double)realized,
                    ["fees"] = 0.0
                };
                var payload = new Dictionary<string, object?>
                {
                    ["ok"] = true,
                    ["account"] = summary,
                    ["positions"] = posObjs,
                    ["orders"] = orderObjs,
                    ["fills"] = fills.OrderByDescending(f => ((dynamic)f).ms).Take(100).ToList(),
                    ["closed"] = Array.Empty<object>(),
                    ["rejected"] = Array.Empty<object>(),
                    ["spotBalances"] = spotBalances
                };
                accountCache = (DateTimeOffset.UtcNow, payload, summary);
                return (payload, summary);
            }
            finally
            {
                accountGate.Release();
            }
        }

        // ---------- health / auth ----------
        app.MapGet("/api/health", () => Results.Json(new { name = "opentick", server = "dotnet", version = "1.0" }));

        app.MapPost("/api/auth/telegram", async (HttpContext ctx, CancellationToken ct) =>
        {
            var body = await ReadBody(ctx, ct);
            var initData = BodyString(body, "initData");
            if (!auth.RequireAuth)
                return Results.Json(new { ok = true, token = "", user = new { id = 0L, first_name = "local" } });
            if (!auth.TryValidateInitData(initData, out var userId, out var firstName, out var error))
                return Fail(error ?? "authentication failed");
            var token = auth.IssueToken(userId);
            return Results.Json(new { ok = true, token, user = new { id = userId, first_name = firstName } });
        });

        // ---------- instruments / market data ----------
        app.MapGet("/api/instruments", async (CancellationToken ct) =>
        {
            var list = new List<object>();
            foreach (var inst in ChartSymbolMap.Instruments)
            {
                var tick = await TickSizeAsync(inst, ct);
                var q = quotes.Get(inst.Id);
                list.Add(new
                {
                    id = inst.Id,
                    symbol = inst.DisplaySymbol,
                    @base = inst.BaseAsset,
                    quote = "USD",
                    tick = (double)tick,
                    maxLeverage = inst.MaxLeverage,
                    last = q is null ? 0.0 : (double)q.Last,
                    bid = q is null ? 0.0 : (double)q.Bid,
                    ask = q is null ? 0.0 : (double)q.Ask,
                    change24h = q?.Change24h ?? 0.0
                });
            }
            return Results.Json(list);
        });

        app.MapGet("/api/candles", async (HttpContext ctx, CancellationToken ct) =>
        {
            var query = ctx.Request.Query;
            var id = int.TryParse(query["symbol"], out var sid) ? sid : 1;
            var inst = ChartSymbolMap.ById(id);
            if (inst is null) return Fail("Unknown symbol");
            var userId = Uid(ctx);

            var tf = query["tf"].ToString();
            if (!ToobitEnumParser.TryParseKlineInterval(tf, out var interval))
            {
                tf = "1m";
                ToobitEnumParser.TryParseKlineInterval(tf, out interval);
            }
            var limit = int.TryParse(query["limit"], out var lim) ? Math.Clamp(lim, 10, 1500) : 500;
            int Param(string name, int def, int min, int max)
                => int.TryParse(query[name], out var v) ? Math.Clamp(v, min, max) : def;

            var barsAll = await klines.GetAsync(exchange, inst.FuturesSymbol, interval, tf, ct);

            var peek = replaySvc.Peek(userId, id);
            List<Bar> visible = barsAll;
            string replayState = "off";
            if (peek.State != "off")
            {
                replayState = peek.State;
                var replayTf = peek.Tf;
                if (ToobitEnumParser.TryParseKlineInterval(replayTf, out var replayInterval))
                {
                    var replayBars = await klines.GetAsync(exchange, inst.FuturesSymbol, replayInterval, replayTf, ct);
                    var len = replayBars.Count;
                    var state = replaySvc.Get(userId, id, len);
                    replayState = state.State;
                    if (state.State != "off" && len > 0)
                    {
                        var cursor = Math.Clamp(state.Cursor, 0, len - 1);
                        var cutoff = replayBars[cursor].T + (TfSecs.TryGetValue(state.Tf, out var secs) ? secs : 60) - 1;
                        visible = barsAll.Where(b => b.T <= cutoff).ToList();
                    }
                }
            }

            var shown = visible.Count > limit ? visible.Skip(visible.Count - limit).ToList() : visible;
            var shownStart = visible.Count - shown.Count;

            List<object> Points(double?[] series) =>
                series.Select((v, i) => (v, i))
                      .Where(x => x.i >= shownStart && x.v is not null && double.IsFinite(x.v!.Value))
                      .Select(x => (object)new { t = visible[x.i].T, v = x.v!.Value })
                      .ToList();

            var (bbU, bbM, bbL) = Indicators.Bollinger(visible, Param("bb", 20, 1, 500), Param("bbk", 2, 1, 10));
            var (macd, macdSig, macdHist) = Indicators.Macd(visible);
            var (stochK, stochD) = Indicators.Stochastic(visible, Param("stochk", 14, 1, 500), Param("stochd", 3, 1, 500));
            var vwapAnchor = tf is "1d" or "1w" ? 0 : 86400;

            return Results.Json(new
            {
                ok = true,
                symbolId = id,
                tf,
                replay = replayState,
                candles = shown.Select(b => new { t = b.T, o = b.O, h = b.H, l = b.L, c = b.C, v = b.V }).ToList(),
                sma = Points(Indicators.Sma(visible, Param("sma", 20, 1, 500))),
                ema = Points(Indicators.Ema(visible, Param("ema", 50, 1, 500))),
                bbUpper = Points(bbU),
                bbMiddle = Points(bbM),
                bbLower = Points(bbL),
                vwap = Points(Indicators.Vwap(visible, vwapAnchor)),
                rsi = Points(Indicators.Rsi(visible, Param("rsi", 14, 1, 500))),
                macd = Points(macd),
                macdSignal = Points(macdSig),
                macdHist = Points(macdHist),
                atr = Points(Indicators.Atr(visible, Param("atr", 14, 1, 500))),
                stochK = Points(stochK),
                stochD = Points(stochD)
            });
        });

        app.MapGet("/api/dom", async (HttpContext ctx, CancellationToken ct) =>
        {
            var query = ctx.Request.Query;
            var id = int.TryParse(query["symbol"], out var sid) ? sid : 1;
            var inst = ChartSymbolMap.ById(id);
            if (inst is null) return Fail("Unknown symbol");
            var levels = int.TryParse(query["levels"], out var lv) ? Math.Clamp(lv, 1, 50) : 12;
            var book = await exchange.GetFuturesOrderBookAsync(inst.FuturesSymbol, 50, ct);
            if (!book.Success || book.Data is null)
                return Fail(book.Error?.Message ?? "order book unavailable");
            List<object> Side(IEnumerable<Toobit.Net.Objects.Models.ToobitOrderBookEntry> rows)
            {
                var result = new List<object>();
                double cum = 0;
                foreach (var r in rows.Take(levels))
                {
                    cum += (double)r.Quantity;
                    result.Add(new { p = (double)r.Price, s = (double)r.Quantity, c = cum });
                }
                return result;
            }
            var bids = Side(book.Data.Bids);
            var asks = Side(book.Data.Asks);
            var cb = bids.Count > 0 ? ((dynamic)bids[^1]).c : 0.0;
            var ca = asks.Count > 0 ? ((dynamic)asks[^1]).c : 0.0;
            return Results.Json(new
            {
                ok = true,
                bids,
                asks,
                spread = bids.Count > 0 && asks.Count > 0 ? (double)(book.Data.Asks[0].Price - book.Data.Bids[0].Price) : 0.0,
                imbalance = cb + ca > 0 ? (cb - ca) / (cb + ca) : 0.0
            });
        });

        // ---------- account / live trading (USDT-M futures) ----------
        app.MapGet("/api/account", async (CancellationToken ct) =>
        {
            var (payload, _) = await BuildAccountAsync(force: false, ct);
            return Results.Json(payload);
        });

        app.MapPost("/api/orders", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (TradingBlock() is { } blocked) return Fail(blocked);
            var body = await ReadBody(ctx, ct);
            var id = body.TryGetProperty("symbol", out var symEl) && symEl.ValueKind == JsonValueKind.Number ? symEl.GetInt32() : 1;
            var inst = ChartSymbolMap.ById(id);
            if (inst is null) return Fail("Unknown symbol");
            var sideRaw = (BodyString(body, "side") ?? "").ToUpperInvariant();
            var orderSide = sideRaw switch
            {
                "LONG" or "BUY" => FuturesOrderSide.BuyOpen,
                "SHORT" or "SELL" => FuturesOrderSide.SellOpen,
                _ => (FuturesOrderSide?)null
            };
            if (orderSide is null) return Fail("Parameter 'side' must be LONG or SHORT");
            var kind = (BodyString(body, "kind") ?? "MARKET").ToUpperInvariant();
            var qty = BodyDecimal(body, "qty") ?? 0;
            if (qty <= 0) return Fail("Parameter 'qty' must be greater than zero");
            var price = BodyDecimal(body, "price") ?? 0;
            var stop = BodyDecimal(body, "stop") ?? 0;
            var sl = BodyDecimal(body, "sl") ?? 0;
            var tp = BodyDecimal(body, "tp") ?? 0;

            FuturesNewOrderType orderType;
            PriceType? priceType = null;
            decimal? limitPrice = null;
            decimal? stopPrice = null;
            switch (kind)
            {
                case "MARKET":
                    orderType = FuturesNewOrderType.Limit;
                    priceType = PriceType.Market;
                    break;
                case "LIMIT":
                    if (price <= 0) return Fail("Parameter 'price' is required for LIMIT orders");
                    orderType = FuturesNewOrderType.Limit;
                    limitPrice = price;
                    break;
                case "STOP":
                    if (stop <= 0) return Fail("Parameter 'stop' is required for STOP orders");
                    orderType = FuturesNewOrderType.Stop;
                    stopPrice = stop;
                    break;
                case "STOP_LIMIT":
                    return Fail("STOP_LIMIT is not supported by the Toobit futures API (only LIMIT and STOP); use STOP or LIMIT");
                default:
                    return Fail("Parameter 'kind' must be MARKET, LIMIT or STOP");
            }

            var clientOrderId = "ot" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)[^10..]
                                + Guid.NewGuid().ToString("N")[..8];
            var result = await exchange.PlaceFuturesOrderAsync(
                inst.FuturesSymbol, orderSide.Value, orderType, qty,
                price: limitPrice, priceType: priceType, stopPrice: stopPrice,
                timeInForce: null, clientOrderId: clientOrderId,
                takeProfit: tp > 0 ? tp : null, stopLoss: sl > 0 ? sl : null, ct: ct);
            if (!result.Success || result.Data is null)
                return Fail(result.Error?.Message ?? "exchange rejected the order");
            logger.LogInformation("MiniApp order {Symbol} {Side} {Kind} qty={Qty} -> order {OrderId} {Status}",
                inst.FuturesSymbol, orderSide.Value, kind, qty, result.Data.OrderId, result.Data.Status);
            var filled = result.Data.Status.ToString().Contains("Filled", StringComparison.OrdinalIgnoreCase);
            return Results.Json(new { ok = true, orderId = result.Data.OrderId, filled });
        });

        app.MapPost("/api/orders/cancel", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (TradingBlock() is { } blocked) return Fail(blocked);
            var body = await ReadBody(ctx, ct);
            var id = BodyDecimal(body, "id") ?? 0;
            if (id <= 0) return Fail("Parameter 'id' is required");
            var result = await exchange.CancelFuturesOrderAsync(orderId: (long)id, ct: ct);
            if (!result.Success) return Fail(result.Error?.Message ?? "exchange could not cancel the order");
            return Results.Json(new { ok = true });
        });

        app.MapPost("/api/positions/close", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (TradingBlock() is { } blocked) return Fail(blocked);
            var body = await ReadBody(ctx, ct);
            var id = BodyDecimal(body, "id") ?? 0;
            if (!registry.TryGet((long)id, out var entry))
                return Fail("Position not found (refresh the account first)");
            var qtyArg = BodyDecimal(body, "qty");
            var qty = qtyArg is > 0 ? qtyArg.Value : entry.Quantity;
            if (qty <= 0) return Fail("Parameter 'qty' must be greater than zero");
            var closeSide = entry.Side == "LONG" ? FuturesOrderSide.BuyClose : FuturesOrderSide.SellClose;
            var result = await exchange.PlaceFuturesOrderAsync(
                entry.Symbol, closeSide, FuturesNewOrderType.Limit, qty,
                priceType: PriceType.Market, ct: ct);
            if (!result.Success || result.Data is null)
                return Fail(result.Error?.Message ?? "exchange could not close the position");
            accountCache = null;
            return Results.Json(new
            {
                ok = true,
                realizedPnl = 0.0,
                fee = 0.0,
                partial = qty < entry.Quantity
            });
        });

        app.MapPost("/api/positions/modify", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (TradingBlock() is { } blocked) return Fail(blocked);
            var body = await ReadBody(ctx, ct);
            var id = BodyDecimal(body, "id") ?? 0;
            if (!registry.TryGet((long)id, out var entry))
                return Fail("Position not found (refresh the account first)");
            var sl = BodyDecimal(body, "sl") ?? 0;
            var tp = BodyDecimal(body, "tp") ?? 0;
            var side = entry.Side == "LONG" ? PositionSide.Long : PositionSide.Short;
            var result = await exchange.SetFuturesTradingStopAsync(
                entry.Symbol, side,
                takeProfitPrice: tp > 0 ? tp : null,
                stopLossPrice: sl > 0 ? sl : null, ct: ct);
            if (!result.Success)
                return Fail(result.Error?.Message ?? "exchange could not set TP/SL");
            return Results.Json(new { ok = true });
        });

        app.MapPost("/api/account/reset", () =>
            Fail("Live Toobit account cannot be reset from the Mini App"));

        // ---------- spot (extra endpoints; the chart UI is futures-based) ----------
        app.MapGet("/api/spot/balances", async (CancellationToken ct) =>
        {
            var spot = await exchange.GetSpotBalancesAsync(ct);
            if (!spot.Success || spot.Data?.Balances is null)
                return Fail(spot.Error?.Message ?? "spot balances unavailable");
            return Results.Json(new
            {
                ok = true,
                balances = spot.Data.Balances.Select(b => new { asset = b.Asset, total = (double)b.Total, free = (double)b.Free, locked = (double)b.Locked }).ToList()
            });
        });

        app.MapPost("/api/spot/orders", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (TradingBlock() is { } blocked) return Fail(blocked);
            var body = await ReadBody(ctx, ct);
            var symbol = (BodyString(body, "symbol") ?? "").Trim().ToUpperInvariant();
            var inst = ChartSymbolMap.Resolve(symbol);
            if (inst is null) return Fail($"Unknown spot symbol '{symbol}' (use e.g. BTCUSDT)");
            var side = (BodyString(body, "side") ?? "").ToUpperInvariant() switch
            {
                "BUY" or "LONG" => OrderSide.Buy,
                "SELL" or "SHORT" => OrderSide.Sell,
                _ => (OrderSide?)null
            };
            if (side is null) return Fail("Parameter 'side' must be BUY or SELL");
            var kind = (BodyString(body, "kind") ?? "MARKET").ToUpperInvariant();
            var qty = BodyDecimal(body, "qty") ?? 0;
            if (qty <= 0) return Fail("Parameter 'qty' must be greater than zero");
            OrderType orderType;
            decimal? price = null;
            switch (kind)
            {
                case "MARKET":
                    orderType = OrderType.Market;
                    break;
                case "LIMIT":
                    var p = BodyDecimal(body, "price") ?? 0;
                    if (p <= 0) return Fail("Parameter 'price' is required for LIMIT orders");
                    orderType = OrderType.Limit;
                    price = p;
                    break;
                default:
                    return Fail("Parameter 'kind' must be MARKET or LIMIT");
            }
            var clientOrderId = "ots" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)[^10..]
                                + Guid.NewGuid().ToString("N")[..7];
            var result = await exchange.PlaceSpotOrderAsync(inst.SpotSymbol, side.Value, orderType, qty, price: price, clientOrderId: clientOrderId, ct: ct);
            if (!result.Success || result.Data is null)
                return Fail(result.Error?.Message ?? "exchange rejected the spot order");
            return Results.Json(new
            {
                ok = true,
                orderId = result.Data.OrderId,
                filled = result.Data.Status.ToString().Contains("Filled", StringComparison.OrdinalIgnoreCase)
            });
        });

        // ---------- alerts ----------
        object AlertOut(ChartAlert a) => new
        {
            id = a.Id,
            symbolId = a.SymbolId,
            kind = a.Kind,
            t1 = a.T1,
            p1 = (double)a.P1,
            t2 = a.T2,
            p2 = (double)a.P2,
            enabled = a.Enabled,
            label = a.Label
        };

        app.MapGet("/api/alerts", (HttpContext ctx) =>
        {
            var sym = int.TryParse(ctx.Request.Query["symbol"], out var s) ? s : 0;
            return Results.Json(alerts.List(Uid(ctx), sym).Select(AlertOut).ToList());
        });

        app.MapPost("/api/alerts", async (HttpContext ctx, CancellationToken ct) =>
        {
            var body = await ReadBody(ctx, ct);
            var id = body.TryGetProperty("symbol", out var symEl) && symEl.ValueKind == JsonValueKind.Number ? symEl.GetInt32() : 1;
            if (ChartSymbolMap.ById(id) is null) return Fail("Unknown symbol");
            var kind = BodyString(body, "kind") ?? "horizontal";
            if (kind is not ("horizontal" or "trendline" or "ray" or "extended")) kind = "horizontal";
            var t1 = body.TryGetProperty("t1", out var t1El) && t1El.ValueKind == JsonValueKind.Number ? t1El.GetInt64() : 0;
            var t2 = body.TryGetProperty("t2", out var t2El) && t2El.ValueKind == JsonValueKind.Number ? t2El.GetInt64() : 0;
            var p1 = BodyDecimal(body, "p1") ?? 0;
            var p2 = BodyDecimal(body, "p2") ?? p1;
            if (p1 <= 0) return Fail("Parameter 'p1' must be a positive price");
            if (kind != "horizontal" && t1 == t2) return Fail("A sloped alert needs two different times");
            var created = alerts.Create(Uid(ctx), id, kind, t1, p1, t2, p2, BodyString(body, "label") ?? "");
            if (created is null) return Fail("Too many alerts (the limit is 200); delete some first");
            return Results.Json(new { ok = true, alert = AlertOut(created) });
        });

        app.MapPost("/api/alerts/delete", async (HttpContext ctx, CancellationToken ct) =>
        {
            var body = await ReadBody(ctx, ct);
            var id = (long)(BodyDecimal(body, "id") ?? 0);
            if (!alerts.Delete(Uid(ctx), id)) return Fail("Alert not found");
            return Results.Json(new { ok = true });
        });

        // ---------- drawings (server-side, synced) ----------
        app.MapGet("/api/drawings", async (HttpContext ctx, CancellationToken ct) =>
        {
            var all = await drawings.GetAllAsync(Uid(ctx), ct);
            var map = all.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => kv.Value);
            return Results.Json(new { ok = true, drawings = map });
        });

        app.MapPost("/api/drawings", async (HttpContext ctx, CancellationToken ct) =>
        {
            var body = await ReadBody(ctx, ct);
            if (!body.TryGetProperty("drawings", out var mapEl) || mapEl.ValueKind != JsonValueKind.Object)
                return Fail("Parameter 'drawings' (object by symbol id) is required");
            var parsed = new Dictionary<int, List<JsonElement>>();
            foreach (var prop in mapEl.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, out var sid)) continue;
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                parsed[sid] = prop.Value.EnumerateArray().Select(e => e.Clone()).ToList();
            }
            await drawings.SaveAllAsync(Uid(ctx), parsed, ct);
            return Results.Json(new { ok = true });
        });

        // ---------- replay ----------
        object ReplayJson(ReplayState s, IReadOnlyList<Bar>? bars)
        {
            var cursor = s.Len > 0 ? Math.Clamp(s.Cursor, 0, s.Len - 1) : 0;
            return new
            {
                ok = true,
                state = s.State,
                tf = s.Tf,
                cursor = s.Cursor,
                len = s.Len,
                speed = s.Speed,
                time = bars is not null && cursor < bars.Count ? bars[cursor].T : 0L,
                chartOnly = true
            };
        }

        async Task<(ReplayState State, List<Bar> Bars)> ReplayBarsAsync(long userId, int id, string tf, CancellationToken ct)
        {
            var inst = ChartSymbolMap.ById(id)!;
            if (!ToobitEnumParser.TryParseKlineInterval(tf, out var interval))
            {
                tf = "1m";
                ToobitEnumParser.TryParseKlineInterval(tf, out interval);
            }
            var bars = await klines.GetAsync(exchange, inst.FuturesSymbol, interval, tf, ct);
            return (replaySvc.Get(userId, id, bars.Count), bars);
        }

        app.MapGet("/api/replay", async (HttpContext ctx, CancellationToken ct) =>
        {
            var id = int.TryParse(ctx.Request.Query["symbol"], out var sid) ? sid : 1;
            if (ChartSymbolMap.ById(id) is null) return Fail("Unknown symbol");
            var peek = replaySvc.Peek(Uid(ctx), id);
            var (state, bars) = await ReplayBarsAsync(Uid(ctx), id, peek.Tf, ct);
            // Get() ranks against the peeked tf's series; keep the stored tf.
            return Results.Json(ReplayJson(state with { Tf = peek.Tf }, bars));
        });

        app.MapPost("/api/replay", async (HttpContext ctx, CancellationToken ct) =>
        {
            var body = await ReadBody(ctx, ct);
            var id = body.TryGetProperty("symbol", out var symEl) && symEl.ValueKind == JsonValueKind.Number ? symEl.GetInt32() : 1;
            var inst = ChartSymbolMap.ById(id);
            if (inst is null) return Fail("Unknown symbol");
            var action = BodyString(body, "action") ?? "";
            var peek = replaySvc.Peek(Uid(ctx), id);
            var tf = action == "start" ? BodyString(body, "tf") ?? peek.Tf : peek.Tf;
            if (!ToobitEnumParser.TryParseKlineInterval(tf, out var interval))
            {
                tf = "1m";
                ToobitEnumParser.TryParseKlineInterval(tf, out interval);
            }
            var bars = await klines.GetAsync(exchange, inst.FuturesSymbol, interval, tf, ct);
            int? index = body.TryGetProperty("index", out var idxEl) && idxEl.ValueKind == JsonValueKind.Number ? idxEl.GetInt32() : null;
            int? value = body.TryGetProperty("value", out var valEl) && valEl.ValueKind == JsonValueKind.Number ? valEl.GetInt32() : null;
            try
            {
                ReplayState state;
                if (action == "start")
                {
                    state = replaySvc.Start(Uid(ctx), id, tf, index, bars.Count);
                }
                else
                {
                    state = replaySvc.Apply(Uid(ctx), id, action, index, value, bars.Count);
                    state = state with { Tf = peek.Tf };
                }
                return Results.Json(ReplayJson(state, bars));
            }
            catch (ArgumentException ex)
            {
                return Fail(ex.Message);
            }
        });

        // ---------- SSE live stream ----------
        app.MapGet("/api/stream", async (HttpContext ctx, CancellationToken ct) =>
        {
            var userId = Uid(ctx);
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";

            var channel = Channel.CreateUnbounded<string>();
            using var subscription = hub.Subscribe(userId, channel);
            var bodyStream = ctx.Response.Body;

            async Task SendAsync(string json, CancellationToken token)
            {
                var bytes = Encoding.UTF8.GetBytes("data: " + json + "\n\n");
                await bodyStream.WriteAsync(bytes, token);
                await bodyStream.FlushAsync(token);
            }

            async Task SendTickAsync(CancellationToken token)
            {
                Dictionary<string, object?> summary;
                try
                {
                    (_, summary) = await BuildAccountAsync(force: false, token);
                }
                catch
                {
                    summary = new Dictionary<string, object?>
                    {
                        ["balance"] = 0.0, ["equity"] = 0.0, ["marginUsed"] = 0.0, ["freeMargin"] = 0.0,
                        ["unrealizedPnl"] = 0.0, ["realizedPnl"] = 0.0, ["fees"] = 0.0
                    };
                }
                var payload = new
                {
                    t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    quotes = quotes.All().Select(q => new
                    {
                        id = q.Id,
                        last = (double)q.Last,
                        bid = (double)q.Bid,
                        ask = (double)q.Ask,
                        change24h = q.Change24h,
                        replay = replaySvc.Peek(userId, q.Id).State
                    }).ToList(),
                    account = summary,
                    events = alerts.Drain(userId),
                    feed = "live"
                };
                await SendAsync(JsonSerializer.Serialize(payload), token);
            }

            try
            {
                await SendTickAsync(ct);
                while (!ct.IsCancellationRequested)
                {
                    var readTask = channel.Reader.ReadAsync(ct).AsTask();
                    var delayTask = Task.Delay(TimeSpan.FromSeconds(1), ct);
                    var done = await Task.WhenAny(readTask, delayTask);
                    if (done == readTask)
                        await SendAsync(await readTask, ct);
                    else
                        await SendTickAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // client disconnected
            }
        });
    }
}
