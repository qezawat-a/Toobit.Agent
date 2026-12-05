using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Mcp.Tools;

/// <summary>
/// Local trade audit log. The official MCP server exposes a trade history tool;
/// this keeps the same capability without inventing a Toobit API endpoint.
/// </summary>
public sealed class AuditLog
{
    private readonly object _gate = new();
    private readonly string _path;

    public AuditLog()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".toobit-agent");
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "trade-history.jsonl");
    }

    public void Record(string module, string action, object payload)
    {
        var entry = ToobitResultFormatter.Serialize(new
        {
            timestamp = DateTimeOffset.UtcNow,
            module,
            action,
            payload
        });

        lock (_gate)
        {
            File.AppendAllText(_path, entry + Environment.NewLine);
        }
    }

    public string Read(int limit)
    {
        if (!File.Exists(_path))
            return "[]";

        lock (_gate)
        {
            var lines = File.ReadLines(_path).TakeLast(Math.Clamp(limit, 1, 500)).ToArray();
            return "[" + string.Join(",", lines) + "]";
        }
    }
}
