using System.Text.Json;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;

namespace Toobit.Agent.Web;

/// <summary>One server-side price alert (frontend alert shape, plus owner user id).</summary>
public sealed class ChartAlert
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public int SymbolId { get; set; }
    public string Kind { get; set; } = "horizontal";
    public long T1 { get; set; }
    public decimal P1 { get; set; }
    public long T2 { get; set; }
    public decimal P2 { get; set; }
    public bool Enabled { get; set; } = true;
    public string Label { get; set; } = "";
    public long Last { get; set; }
}

/// <summary>
/// Server-side alerts: persisted to alerts.json next to the drawings, evaluated
/// against live prices by the quote poller (same crossing/cooldown semantics as
/// the frontend engine: 30s cooldown). Fired events queue per user and are
/// drained into that user's SSE stream.
/// </summary>
public sealed class AlertService
{
    private const long CooldownSec = 30;
    private const int MaxAlertsPerUser = 200;

    private readonly object _lock = new();
    private readonly string _file;
    private readonly Dictionary<long, List<ChartAlert>> _byUser = new();
    private readonly Dictionary<long, Queue<object>> _pending = new();
    private bool _loaded;

    public AlertService(IOptions<AgentOptions> options)
    {
        _file = Path.Combine(ChartDataPaths.Resolve(options.Value.Web), "alerts.json");
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(_file))
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<long, List<ChartAlert>>>(File.ReadAllText(_file));
                if (parsed is not null)
                {
                    foreach (var kv in parsed) _byUser[kv.Key] = kv.Value;
                }
            }
        }
        catch
        {
            _byUser.Clear();
        }
    }

    private void SaveLocked()
    {
        var tmp = _file + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, JsonSerializer.Serialize(_byUser));
        File.Move(tmp, _file, overwrite: true);
    }

    public IReadOnlyList<ChartAlert> List(long userId, int symbolId = 0)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            if (!_byUser.TryGetValue(userId, out var list)) return Array.Empty<ChartAlert>();
            return list.Where(a => symbolId == 0 || a.SymbolId == symbolId).Select(Clone).ToList();
        }
    }

    private static string SafeLabel(string? label)
    {
        var safe = label ?? "";
        return safe.Length > 80 ? safe[..80] : safe;
    }

    private static ChartAlert Clone(ChartAlert a) => new()
    {
        Id = a.Id, UserId = a.UserId, SymbolId = a.SymbolId, Kind = a.Kind,
        T1 = a.T1, P1 = a.P1, T2 = a.T2, P2 = a.P2, Enabled = a.Enabled, Label = a.Label, Last = a.Last
    };

    public ChartAlert? Create(long userId, int symbolId, string kind, long t1, decimal p1, long t2, decimal p2, string label)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            if (!_byUser.TryGetValue(userId, out var list))
            {
                list = new List<ChartAlert>();
                _byUser[userId] = list;
            }
            if (list.Count >= MaxAlertsPerUser) return null;
            var alert = new ChartAlert
            {
                Id = (list.Count == 0 ? 0 : list.Max(a => a.Id)) + 1,
                UserId = userId, SymbolId = symbolId, Kind = kind,
                T1 = t1, P1 = p1, T2 = t2, P2 = p2, Enabled = true,
                Label = SafeLabel(label), Last = 0
            };
            list.Add(alert);
            SaveLocked();
            return Clone(alert);
        }
    }

    public bool Delete(long userId, long id)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            if (!_byUser.TryGetValue(userId, out var list)) return false;
            var removed = list.RemoveAll(a => a.Id == id) > 0;
            if (removed) SaveLocked();
            return removed;
        }
    }

    /// <summary>Evaluate every user's alerts for one symbol after a price change.</summary>
    public void Evaluate(int symbolId, decimal prev, decimal price, long nowSec)
    {
        var firedAny = false;
        lock (_lock)
        {
            EnsureLoadedLocked();
            foreach (var (userId, list) in _byUser)
            {
                foreach (var a in list)
                {
                    if (a.SymbolId != symbolId || !a.Enabled) continue;
                    var lp = LinePriceAt(a, nowSec);
                    if (lp is null) continue;
                    var crossed = (prev < lp.Value) != (price < lp.Value);
                    var cooled = a.Last == 0 || (nowSec >= a.Last && nowSec - a.Last >= CooldownSec);
                    if (crossed && cooled)
                    {
                        a.Last = nowSec;
                        firedAny = true;
                        if (!_pending.TryGetValue(userId, out var q))
                        {
                            q = new Queue<object>();
                            _pending[userId] = q;
                        }
                        q.Enqueue(new
                        {
                            type = "alert",
                            alertId = a.Id,
                            symbolId = a.SymbolId,
                            linePrice = (double)lp.Value,
                            price = (double)price,
                            label = a.Label,
                            t = nowSec
                        });
                    }
                }
            }
            if (firedAny) SaveLocked();
        }
    }

    public List<object> Drain(long userId)
    {
        lock (_lock)
        {
            if (!_pending.TryGetValue(userId, out var q) || q.Count == 0) return new List<object>();
            var result = q.ToList();
            q.Clear();
            return result;
        }
    }

    /// <summary>Same geometry as the frontend engine's linePriceAt.</summary>
    private static decimal? LinePriceAt(ChartAlert a, long t)
    {
        if (!a.Enabled) return null;
        if (a.Kind == "horizontal") return a.P1;
        if (a.T2 == a.T1) return null;
        var lo = Math.Min(a.T1, a.T2);
        var hi = Math.Max(a.T1, a.T2);
        var inside = a.Kind switch
        {
            "trendline" => t >= lo && t <= hi,
            "ray" => a.T2 >= a.T1 ? t >= a.T1 : t <= a.T1,
            _ => true // extended
        };
        if (!inside) return null;
        return a.P1 + ((a.P2 - a.P1) / (a.T2 - a.T1)) * (t - a.T1);
    }
}
