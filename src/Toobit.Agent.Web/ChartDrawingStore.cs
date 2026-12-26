using System.Text.Json;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Web;

/// <summary>
/// File-backed <see cref="IDrawingStore"/>: one JSON document
/// ({ userId: { drawings: { symbolId: [...] }, view: {symbolId, tf} } })
/// written atomically on every mutation under the web data directory
/// (inside the Docker volume, so drawings survive redeploys).
/// </summary>
public sealed class ChartDrawingStore : IDrawingStore
{
    private sealed class UserData
    {
        public Dictionary<int, List<JsonElement>> Drawings { get; set; } = new();
        public ChartView? View { get; set; }
    }

    private sealed class ChartView
    {
        public int SymbolId { get; set; }
        public string Tf { get; set; } = "15m";
    }

    private readonly object _lock = new();
    private readonly string _file;
    private Dictionary<long, UserData> _users = new();
    private bool _loaded;

    public ChartDrawingStore(IOptions<AgentOptions> options)
    {
        _file = Path.Combine(ChartDataPaths.Resolve(options.Value.Web), "drawings.json");
    }

    public event Action<long, int, IReadOnlyList<JsonElement>>? Changed;
    public event Action<long, int, string>? ViewChanged;

    private void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(_file))
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<long, UserData>>(File.ReadAllText(_file));
                if (parsed is not null) _users = parsed;
            }
        }
        catch
        {
            _users = new();
        }
    }

    private void SaveLocked()
    {
        var tmp = _file + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, JsonSerializer.Serialize(_users));
        File.Move(tmp, _file, overwrite: true);
    }

    private UserData UserLocked(long userId)
    {
        if (!_users.TryGetValue(userId, out var data))
        {
            data = new UserData();
            _users[userId] = data;
        }
        return data;
    }

    private static List<JsonElement> CloneList(IEnumerable<JsonElement>? items)
        => items?.Select(i => i.Clone()).ToList() ?? new List<JsonElement>();

    public Task<IReadOnlyDictionary<int, List<JsonElement>>> GetAllAsync(long userId, CancellationToken ct = default)
    {
        List<(int, List<JsonElement>)> snapshot;
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            snapshot = data.Drawings.Select(kv => (kv.Key, CloneList(kv.Value))).ToList();
        }
        IReadOnlyDictionary<int, List<JsonElement>> result = snapshot.ToDictionary(x => x.Item1, x => x.Item2);
        return Task.FromResult(result);
    }

    public Task<List<JsonElement>> GetAsync(long userId, int symbolId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            return Task.FromResult(data.Drawings.TryGetValue(symbolId, out var list) ? CloneList(list) : new List<JsonElement>());
        }
    }

    public Task SaveAllAsync(long userId, IReadOnlyDictionary<int, List<JsonElement>> drawings, CancellationToken ct = default)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            data.Drawings = drawings.ToDictionary(kv => kv.Key, kv => CloneList(kv.Value));
            SaveLocked();
        }
        foreach (var kv in drawings)
            Changed?.Invoke(userId, kv.Key, CloneList(kv.Value));
        return Task.CompletedTask;
    }

    public Task<List<JsonElement>> UpsertAsync(long userId, int symbolId, JsonElement drawing, CancellationToken ct = default)
    {
        var result = UpsertLocked(userId, symbolId, drawing);
        Changed?.Invoke(userId, symbolId, CloneList(result));
        return Task.FromResult(result);
    }

    private List<JsonElement> UpsertLocked(long userId, int symbolId, JsonElement drawing)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            if (!data.Drawings.TryGetValue(symbolId, out var list))
            {
                list = new List<JsonElement>();
                data.Drawings[symbolId] = list;
            }
            var id = DrawingIdOf(drawing);
            var idx = list.FindIndex(d => DrawingIdOf(d) == id && id is not null);
            var clone = drawing.Clone();
            if (idx >= 0) list[idx] = clone; else list.Add(clone);
            SaveLocked();
            return CloneList(list);
        }
    }

    public Task<List<JsonElement>> DeleteAsync(long userId, int symbolId, string drawingId, CancellationToken ct = default)
    {
        List<JsonElement> result;
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            if (data.Drawings.TryGetValue(symbolId, out var list))
            {
                list.RemoveAll(d => string.Equals(DrawingIdOf(d), drawingId, StringComparison.OrdinalIgnoreCase));
                SaveLocked();
            }
            result = CloneList(data.Drawings.TryGetValue(symbolId, out var l) ? l : null);
        }
        Changed?.Invoke(userId, symbolId, CloneList(result));
        return Task.FromResult(result);
    }

    public Task<List<JsonElement>> ClearAsync(long userId, int symbolId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            var data = UserLocked(userId);
            data.Drawings[symbolId] = new List<JsonElement>();
            SaveLocked();
        }
        Changed?.Invoke(userId, symbolId, new List<JsonElement>());
        return Task.FromResult(new List<JsonElement>());
    }

    public Task<(int SymbolId, string Timeframe)?> GetViewAsync(long userId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            var view = UserLocked(userId).View;
            return Task.FromResult(view is null ? ((int, string)?)null : (view.SymbolId, view.Tf));
        }
    }

    public Task SetViewAsync(long userId, int symbolId, string timeframe, CancellationToken ct = default)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            UserLocked(userId).View = new ChartView { SymbolId = symbolId, Tf = timeframe };
            SaveLocked();
        }
        ViewChanged?.Invoke(userId, symbolId, timeframe);
        return Task.CompletedTask;
    }

    internal static string? DrawingIdOf(JsonElement drawing)
    {
        if (drawing.ValueKind != JsonValueKind.Object) return null;
        if (!drawing.TryGetProperty("id", out var id)) return null;
        return id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();
    }
}
