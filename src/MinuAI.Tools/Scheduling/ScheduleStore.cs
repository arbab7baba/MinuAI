using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Scheduling;

public sealed class Schedule
{
    public string Id { get; set; } = "sch_" + Guid.NewGuid().ToString("n")[..12];
    public string Title { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Model { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public int IntervalMinutes { get; set; } = 60;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset NextRunAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastRunAt { get; set; }
    public string LastStatus { get; set; } = "";
    public string LastReport { get; set; } = "";
    public int MissedRuns { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ScheduleStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<Schedule> _items;

    public ScheduleStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "schedules.json");
        _items = JsonFile.Load<List<Schedule>>(_path);
    }

    public List<Schedule> All()
    {
        lock (_gate) return _items.OrderBy(s => s.NextRunAt).ToList();
    }

    public Schedule? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(s => s.Id == id);
    }

    public Schedule Create(string title, string prompt, string model, int intervalMinutes,
        string projectId = "")
    {
        var schedule = new Schedule
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Scheduled task" : title.Trim(),
            Prompt = prompt ?? "",
            Model = model ?? "",
            ProjectId = projectId ?? "",
            IntervalMinutes = Math.Clamp(intervalMinutes, 1, 60 * 24 * 30),
            NextRunAt = DateTimeOffset.UtcNow
        };
        lock (_gate)
        {
            _items.Add(schedule);
            JsonFile.Save(_path, _items);
        }
        return schedule;
    }

    public bool Update(string id, string? title = null, string? prompt = null,
        string? model = null, int? intervalMinutes = null, bool? enabled = null)
    {
        lock (_gate)
        {
            var schedule = _items.FirstOrDefault(s => s.Id == id);
            if (schedule is null) return false;
            if (title is not null) schedule.Title = title.Trim();
            if (prompt is not null) schedule.Prompt = prompt;
            if (model is not null) schedule.Model = model;
            if (intervalMinutes is not null)
                schedule.IntervalMinutes = Math.Clamp(intervalMinutes.Value, 1, 60 * 24 * 30);
            if (enabled is not null) schedule.Enabled = enabled.Value;
            JsonFile.Save(_path, _items);
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(s => s.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }

    /// <summary>When the app was off, the due time is in the past; count it once.</summary>
    public List<Schedule> TakeDue(DateTimeOffset now)
    {
        lock (_gate)
        {
            var due = _items.Where(s => s.Enabled && s.NextRunAt <= now).ToList();
            foreach (var schedule in due)
            {
                if (now - schedule.NextRunAt > TimeSpan.FromMinutes(schedule.IntervalMinutes))
                    schedule.MissedRuns++;
                schedule.NextRunAt = now.AddMinutes(schedule.IntervalMinutes);
            }
            if (due.Count > 0) JsonFile.Save(_path, _items);
            return due;
        }
    }

    public void MarkRun(string id, bool ok, string report)
    {
        lock (_gate)
        {
            var schedule = _items.FirstOrDefault(s => s.Id == id);
            if (schedule is null) return;
            schedule.LastRunAt = DateTimeOffset.UtcNow;
            schedule.LastStatus = ok ? "ok" : "failed";
            schedule.LastReport = report.Length > 4000 ? report[..4000] : report;
            JsonFile.Save(_path, _items);
        }
    }
}
