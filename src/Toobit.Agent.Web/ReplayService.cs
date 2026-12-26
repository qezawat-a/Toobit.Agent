namespace Toobit.Agent.Web;

/// <summary>Per-user/per-symbol chart replay state (mirrors the frontend Replay class).</summary>
public sealed record ReplayState
{
    public string State { get; set; } = "off"; // off | paused | playing
    public string Tf { get; set; } = "1m";
    public int Cursor { get; set; }
    public int Speed { get; set; } = 1;
    public int Len { get; set; }
}

/// <summary>
/// Replay state machine shared by the /api/replay endpoints and advanced by
/// the quote poller while playing.
/// </summary>
public sealed class ReplayService
{
    private readonly object _lock = new();
    private readonly Dictionary<(long UserId, int SymbolId), ReplayState> _states = new();

    private ReplayState GetLocked(long userId, int symbolId)
    {
        if (!_states.TryGetValue((userId, symbolId), out var s))
        {
            s = new ReplayState();
            _states[(userId, symbolId)] = s;
        }
        return s;
    }

    public ReplayState Get(long userId, int symbolId, int len)
    {
        lock (_lock)
        {
            var s = GetLocked(userId, symbolId);
            s.Len = len;
            if (s.State == "off") s.Cursor = Math.Max(0, len - 1);
            else s.Cursor = Math.Clamp(s.Cursor, 0, Math.Max(0, len - 1));
            return Clone(s);
        }
    }

    public ReplayState Peek(long userId, int symbolId)
    {
        lock (_lock)
        {
            return Clone(GetLocked(userId, symbolId));
        }
    }

    public ReplayState Start(long userId, int symbolId, string tf, int? index, int len)
    {
        lock (_lock)
        {
            var s = GetLocked(userId, symbolId);
            s.Tf = tf;
            s.Len = len;
            s.State = "paused";
            s.Cursor = len == 0 ? 0 : Math.Clamp(index ?? Math.Max(0, len - 100), 0, len - 1);
            return Clone(s);
        }
    }

    public ReplayState Apply(long userId, int symbolId, string action, int? index, int? value, int len)
    {
        lock (_lock)
        {
            var s = GetLocked(userId, symbolId);
            s.Len = len;
            switch ((action ?? "").ToLowerInvariant())
            {
                case "play":
                    if (s.State != "off") s.State = "playing";
                    break;
                case "pause":
                    if (s.State != "off") s.State = "paused";
                    break;
                case "step":
                    if (s.State == "playing") s.State = "paused";
                    StepLocked(s);
                    break;
                case "speed":
                    if (value is 1 or 2 or 5 or 10) s.Speed = value.Value;
                    break;
                case "seek":
                    s.Cursor = len == 0 ? 0 : Math.Clamp(index ?? 0, 0, len - 1);
                    break;
                case "stop":
                    s.State = "off";
                    s.Cursor = Math.Max(0, len - 1);
                    break;
                default:
                    throw new ArgumentException("Unknown replay action");
            }
            return Clone(s);
        }
    }

    /// <summary>Advance every playing replay by one poll tick.</summary>
    public void AdvanceAll()
    {
        lock (_lock)
        {
            foreach (var s in _states.Values)
            {
                if (s.State == "playing")
                    StepLocked(s);
            }
        }
    }

    private static void StepLocked(ReplayState s)
    {
        if (s.State == "off" || s.Len == 0) return;
        var target = s.Cursor + s.Speed;
        if (target >= s.Len - 1)
        {
            s.Cursor = s.Len - 1;
            s.State = "paused";
        }
        else
        {
            s.Cursor = target;
        }
    }

    private static ReplayState Clone(ReplayState s) => new()
    {
        State = s.State, Tf = s.Tf, Cursor = s.Cursor, Speed = s.Speed, Len = s.Len
    };
}
