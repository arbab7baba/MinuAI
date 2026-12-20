using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Memory;

public sealed class MemoryEntry
{
    public string Id { get; set; } = "mem_" + Guid.NewGuid().ToString("n")[..12];
    public string Text { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Long-term, user-editable memory. Injected into every chat prompt.</summary>
public sealed class MemoryStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<MemoryEntry> _items;

    public MemoryStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "memory.json");
        _items = JsonFile.Load<List<MemoryEntry>>(_path);
    }

    public List<MemoryEntry> All()
    {
        lock (_gate) return _items.OrderByDescending(m => m.CreatedAt).ToList();
    }

    public MemoryEntry Add(string text, string projectId = "")
    {
        var entry = new MemoryEntry
        {
            Text = (text ?? "").Trim(),
            ProjectId = projectId ?? ""
        };
        lock (_gate)
        {
            _items.Add(entry);
            JsonFile.Save(_path, _items);
        }
        return entry;
    }

    public bool Update(string id, string text)
    {
        lock (_gate)
        {
            var entry = _items.FirstOrDefault(m => m.Id == id);
            if (entry is null) return false;
            entry.Text = (text ?? "").Trim();
            JsonFile.Save(_path, _items);
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(m => m.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }

    public string PromptFor(string? projectId)
    {
        lock (_gate)
        {
            var entries = _items
                .Where(m => string.IsNullOrEmpty(m.ProjectId) || m.ProjectId == projectId)
                .Take(40)
                .ToList();
            if (entries.Count == 0) return "";
            return "LONG-TERM MEMORY (user-editable):\n" +
                string.Join('\n', entries.Select(m => "- " + m.Text));
        }
    }
}
