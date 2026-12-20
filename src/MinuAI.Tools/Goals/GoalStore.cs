using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Goals;

public sealed class Goal
{
    public string Id { get; set; } = "gol_" + Guid.NewGuid().ToString("n")[..12];
    public string Title { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Model { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Workspace { get; set; } = "";
    public long BudgetTokens { get; set; } = 20_000;
    public int BudgetSeconds { get; set; } = 600;
    public long UsedTokens { get; set; }
    public double ElapsedSeconds { get; set; }
    public string Status { get; set; } = "active";
    public string Result { get; set; } = "";
    public string Error { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GoalStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<Goal> _items;

    public GoalStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "goals.json");
        _items = JsonFile.Load<List<Goal>>(_path);
    }

    public List<Goal> All()
    {
        lock (_gate) return _items.OrderByDescending(g => g.CreatedAt).ToList();
    }

    public Goal? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(g => g.Id == id);
    }

    public Goal Create(string title, string prompt, string model, string projectId,
        string workspace, long budgetTokens, int budgetSeconds)
    {
        var goal = new Goal
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Goal" : title.Trim(),
            Prompt = prompt ?? "",
            Model = model ?? "",
            ProjectId = projectId ?? "",
            Workspace = workspace ?? "",
            BudgetTokens = Math.Clamp(budgetTokens, 1_000, 2_000_000),
            BudgetSeconds = Math.Clamp(budgetSeconds, 10, 60 * 60 * 6)
        };
        lock (_gate)
        {
            _items.Add(goal);
            JsonFile.Save(_path, _items);
        }
        return goal;
    }

    public void Update(string id, Action<Goal> change)
    {
        lock (_gate)
        {
            var goal = _items.FirstOrDefault(g => g.Id == id);
            if (goal is null) return;
            change(goal);
            goal.UpdatedAt = DateTimeOffset.UtcNow;
            JsonFile.Save(_path, _items);
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(g => g.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }
}
