using System.Collections.Concurrent;
using Toobit.Agent.Core.Services;
using Toobit.Net.Enums;

namespace Toobit.Agent.Web;

/// <summary>
/// Caches the last 3000 futures klines per (symbol, timeframe) for 5 seconds
/// and pages backwards through Toobit (max 1000 candles per request) so the
/// chart gets limit+1500 warm-up bars for its indicators.
/// </summary>
public sealed class KlineCache
{
    private const int TargetBars = 3000;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<(string Symbol, string Tf), (DateTimeOffset At, List<Bar> Bars)> _cache = new();
    private readonly SemaphoreSlim _fetchLock = new(1, 1);

    public async Task<List<Bar>> GetAsync(IExchangeService exchange, string symbol, KlineInterval interval, string tfKey, CancellationToken ct = default)
    {
        var key = (symbol, tfKey);
        if (_cache.TryGetValue(key, out var hit) && DateTimeOffset.UtcNow - hit.At < Ttl)
            return hit.Bars;

        await _fetchLock.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out hit) && DateTimeOffset.UtcNow - hit.At < Ttl)
                return hit.Bars;
            var bars = await FetchAsync(exchange, symbol, interval, ct);
            _cache[key] = (DateTimeOffset.UtcNow, bars);
            return bars;
        }
        finally
        {
            _fetchLock.Release();
        }
    }

    private static async Task<List<Bar>> FetchAsync(IExchangeService exchange, string symbol, KlineInterval interval, CancellationToken ct)
    {
        var bars = new List<Bar>();
        DateTime? endTime = null;
        while (bars.Count < TargetBars)
        {
            var result = await exchange.GetFuturesKlinesAsync(symbol, interval, startTime: null, endTime: endTime, limit: 1000, ct: ct);
            if (!result.Success || result.Data is null || result.Data.Length == 0)
                break;
            foreach (var k in result.Data)
            {
                var openUtc = k.OpenTime.Kind == DateTimeKind.Local
                    ? k.OpenTime.ToUniversalTime()
                    : DateTime.SpecifyKind(k.OpenTime, DateTimeKind.Utc);
                bars.Add(new Bar(
                    (long)(openUtc - DateTime.UnixEpoch).TotalSeconds,
                    (double)k.OpenPrice, (double)k.HighPrice, (double)k.LowPrice, (double)k.ClosePrice, (double)k.Volume));
            }
            if (result.Data.Length < 1000)
                break;
            var earliest = result.Data.Min(k => k.OpenTime);
            var earliestUtc = earliest.Kind == DateTimeKind.Local
                ? earliest.ToUniversalTime()
                : DateTime.SpecifyKind(earliest, DateTimeKind.Utc);
            endTime = earliestUtc.AddMilliseconds(-1);
        }
        return bars
            .GroupBy(b => b.T)
            .Select(g => g.First())
            .OrderBy(b => b.T)
            .ToList();
    }
}

/// <summary>Fan-out of per-user SSE messages (drawings/view changes from the agent).</summary>
public sealed class SseHub
{
    private readonly ConcurrentDictionary<long, ConcurrentDictionary<Guid, System.Threading.Channels.Channel<string>>> _subs = new();

    public IDisposable Subscribe(long userId, System.Threading.Channels.Channel<string> channel)
    {
        var id = Guid.NewGuid();
        var map = _subs.GetOrAdd(userId, _ => new ConcurrentDictionary<Guid, System.Threading.Channels.Channel<string>>());
        map[id] = channel;
        return new Unsubscriber(() =>
        {
            map.TryRemove(id, out _);
            channel.Writer.TryComplete();
        });
    }

    public void Publish(long userId, string json)
    {
        if (!_subs.TryGetValue(userId, out var map)) return;
        foreach (var channel in map.Values)
            channel.Writer.TryWrite(json);
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
