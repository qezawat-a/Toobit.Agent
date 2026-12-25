using System.Text.Json;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// One user or assistant message stored in a chat conversation.
/// </summary>
public sealed record ChatTurn(string Role, string Content);

/// <summary>
/// Persistent per-conversation chat history stored under
/// ~/.toobit-agent/chats so Telegram and CLI conversations survive restarts.
/// </summary>
public sealed class ChatHistoryStore
{
    private readonly object _gate = new();
    private readonly string _directory;

    public ChatHistoryStore()
    {
        _directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".toobit-agent",
            "chats");
        Directory.CreateDirectory(_directory);
    }

    public IReadOnlyList<ChatTurn> Load(string sessionId)
    {
        lock (_gate)
        {
            return LoadUnlocked(sessionId);
        }
    }

    public void Append(string sessionId, string userMessage, string assistantMessage, int maxMessages)
    {
        lock (_gate)
        {
            var turns = LoadUnlocked(sessionId).ToList();
            turns.Add(new ChatTurn("user", userMessage));
            turns.Add(new ChatTurn("assistant", assistantMessage));

            var limit = maxMessages < 2 ? 2 : maxMessages;
            if (turns.Count > limit)
                turns = turns.Skip(turns.Count - limit).ToList();

            SaveUnlocked(sessionId, turns);
        }
    }

    public void Clear(string sessionId)
    {
        lock (_gate)
        {
            var path = PathFor(sessionId);
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
                // Nothing else to do; the next message simply starts fresh in memory.
            }
        }
    }

    private List<ChatTurn> LoadUnlocked(string sessionId)
    {
        var path = PathFor(sessionId);
        if (!File.Exists(path))
            return new List<ChatTurn>();

        try
        {
            var turns = JsonSerializer.Deserialize<List<ChatTurn>>(File.ReadAllText(path));
            return turns?.Where(t =>
                    !string.IsNullOrWhiteSpace(t.Content) &&
                    (t.Role == "user" || t.Role == "assistant"))
                .ToList() ?? new List<ChatTurn>();
        }
        catch (JsonException)
        {
            return new List<ChatTurn>();
        }
        catch (IOException)
        {
            return new List<ChatTurn>();
        }
    }

    private void SaveUnlocked(string sessionId, List<ChatTurn> turns)
    {
        var path = PathFor(sessionId);
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(turns));
        }
        catch (IOException)
        {
            // Chat still works in memory for the current request if the disk is unavailable.
        }
    }

    private string PathFor(string sessionId)
    {
        var safe = new string((sessionId ?? string.Empty)
            .Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')
            .ToArray());
        if (string.IsNullOrEmpty(safe))
            safe = "default";
        return Path.Combine(_directory, safe + ".json");
    }
}
