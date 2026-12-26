using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Web;

public sealed class QuoteInfo
{
    public int Id { get; set; }
    public decimal Last { get; set; }
    public decimal Bid { get; set; }
    public decimal Ask { get; set; }
    public double Change24h { get; set; }
}

/// <summary>
/// Live quote cache fed by a 2-second REST poll of the four chart instruments
/// (futures tickers; best bid/ask refreshed every ~10s). Also evaluates price
/// alerts and advances playing replays on every poll.
/// </summary>
public sealed class QuoteService
{
    private readonly IExchangeService _exchange;
    private readonly AlertService _alerts;
    private readonly ReplayService _replay;
    private readonly ILogger<QuoteService> _logger;
    private readonly ConcurrentDictionary<int, QuoteInfo> _quotes = new();
    private int _pollCount;

    public QuoteService(IExchangeService exchange, AlertService alerts, ReplayService replay, ILogger<QuoteService> logger)
    {
        _exchange = exchange;
        _alerts = alerts;
        _replay = replay;
        _logger = logger;
    }

    public QuoteInfo? Get(int id) => _quotes.TryGetValue(id, out var q) ? q : null;

    public IReadOnlyList<QuoteInfo> All() => _quotes.Values.OrderBy(q => q.Id).ToList();

    public async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Quote poll failed: {Message}", ex.Message);
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
        }
    }

    private async Task PollOnceAsync(CancellationToken ct)
    {
        _pollCount++;
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var inst in ChartSymbolMap.Instruments)
        {
            var tickers = await _exchange.GetFuturesTickersAsync(inst.FuturesSymbol, ct: ct);
            var ticker = tickers.Data?.FirstOrDefault();
            if (ticker is null) continue;

            var last = ticker.LastPrice ?? 0m;
            var open = ticker.OpenPrice ?? 0m;
            var prevLast = _quotes.TryGetValue(inst.Id, out var cached) ? cached.Last : last;
            if (last > 0 && prevLast > 0 && last != prevLast)
                _alerts.Evaluate(inst.Id, prevLast, last, nowSec);

            var change = open > 0
                ? (double)((last - open) / open * 100m)
                : (double)ticker.PriceChangePercentage;

            var quote = new QuoteInfo
            {
                Id = inst.Id,
                Last = last,
                Bid = cached?.Bid ?? last,
                Ask = cached?.Ask ?? last,
                Change24h = change
            };

            if (_pollCount % 5 == 0)
            {
                try
                {
                    var books = await _exchange.GetFuturesBookTickersAsync(inst.FuturesSymbol, ct);
                    var book = books.Data?.FirstOrDefault();
                    var bestBid = book?.BestBidPrice ?? 0m;
                    var bestAsk = book?.BestAskPrice ?? 0m;
                    if (book is not null && (bestBid > 0 || bestAsk > 0))
                    {
                        if (bestBid > 0) quote.Bid = bestBid;
                        if (bestAsk > 0) quote.Ask = bestAsk;
                    }
                }
                catch
                {
                    // keep last bid/ask
                }
            }

            _quotes[inst.Id] = quote;
        }
        _replay.AdvanceAll();
    }
}

/// <summary>
/// Maps the frontend's small numeric position ids to the real
/// (symbol, side, qty) at the moment /api/account built them, so
/// close/modify calls resolve safely.
/// </summary>
public sealed class PositionRegistry
{
    public sealed record Entry(int SymbolId, string Symbol, string Side, decimal Quantity);

    private readonly ConcurrentDictionary<long, Entry> _entries = new();

    public void Replace(IEnumerable<(long Id, Entry Entry)> entries)
    {
        _entries.Clear();
        foreach (var (id, entry) in entries)
            _entries[id] = entry;
    }

    public bool TryGet(long id, out Entry entry) => _entries.TryGetValue(id, out entry!);
}
