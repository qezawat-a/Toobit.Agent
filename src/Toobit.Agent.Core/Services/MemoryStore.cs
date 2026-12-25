using System.Text.Json;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// Persistent long-term notes for the autonomous agent, stored as a small
/// JSON object next to the trade audit log (~/.toobit-agent/agent-memory.json).
/// The notes are injected into the system prompt every cycle so decisions
/// survive restarts, mirroring the {notes} section of the system prompt.
/// </summary>
public sealed class MemoryStore
{
    private readonly object _gate = new();
    private readonly string _path;

    public MemoryStore()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".toobit-agent");
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "agent-memory.json");
    }

    public IReadOnlyDictionary<string, string> Load()
    {
        lock (_gate)
        {
            return LoadUnlocked();
        }
    }

    public bool Remember(string key, string note)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(note))
            return false;

        lock (_gate)
        {
            var notes = LoadUnlocked();
            notes[key.Trim()] = note.Trim();
            SaveUnlocked(notes);
            return true;
        }
    }

    public bool Forget(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        lock (_gate)
        {
            var notes = LoadUnlocked();
            if (!notes.Remove(key.Trim()))
                return false;

            SaveUnlocked(notes);
            return true;
        }
    }

    /// <summary>
    /// Formats the notes for the {notes} placeholder in the system prompt,
    /// or "(none)" when nothing has been remembered yet.
    /// </summary>
    public string FormatNotes()
    {
        var notes = Load();
        return notes.Count == 0
            ? "(none)"
            : string.Join("\n", notes.OrderBy(n => n.Key).Select(n => $"- {n.Key}: {n.Value}"));
    }

    private Dictionary<string, string> LoadUnlocked()
    {
        if (!File.Exists(_path))
            return new Dictionary<string, string>();

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path))
                ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    private void SaveUnlocked(Dictionary<string, string> notes)
    {
        File.WriteAllText(_path, JsonSerializer.Serialize(notes));
    }
}
