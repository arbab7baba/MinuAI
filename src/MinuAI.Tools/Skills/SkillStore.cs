using System.Text;
using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Skills;

public sealed class Skill
{
    public string Id { get; set; } = "skl_" + Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Skills are folders under data/skills/{id}: SKILL.md holds the instructions,
/// and any other file in the folder is a resource the model may read.
/// </summary>
public sealed class SkillStore
{
    private readonly string _dataDir;
    private readonly string _path;
    private readonly object _gate = new();
    private List<Skill> _items;

    public SkillStore(string dataDir)
    {
        _dataDir = dataDir;
        _path = Path.Combine(dataDir, "skills.json");
        _items = JsonFile.Load<List<Skill>>(_path);
    }

    public List<Skill> All()
    {
        lock (_gate) return _items.OrderBy(s => s.Name).ToList();
    }

    public Skill? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(s => s.Id == id);
    }

    public string Folder(string id)
    {
        var dir = Path.Combine(_dataDir, "skills", id);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public string InstructionsPath(string id) => Path.Combine(Folder(id), "SKILL.md");

    public string ReadInstructions(string id)
    {
        var path = InstructionsPath(id);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
    }

    public Skill Create(string name, string description, string instructions)
    {
        var skill = new Skill
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Skill" : name.Trim(),
            Description = description ?? ""
        };
        lock (_gate)
        {
            _items.Add(skill);
            JsonFile.Save(_path, _items);
        }
        File.WriteAllText(InstructionsPath(skill.Id),
            "# " + skill.Name + "\n\n" + (instructions ?? ""), new UTF8Encoding(false));
        return skill;
    }

    public bool Update(string id, string? name = null, string? description = null,
        string? instructions = null, bool? enabled = null)
    {
        lock (_gate)
        {
            var skill = _items.FirstOrDefault(s => s.Id == id);
            if (skill is null) return false;
            if (name is not null) skill.Name = name.Trim();
            if (description is not null) skill.Description = description;
            if (enabled is not null) skill.Enabled = enabled.Value;
            JsonFile.Save(_path, _items);
        }
        if (instructions is not null)
            File.WriteAllText(InstructionsPath(id), "# " + name + "\n\n" + instructions,
                new UTF8Encoding(false));
        return true;
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(s => s.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            if (!removed) return false;
        }
        try
        {
            var dir = Path.Combine(_dataDir, "skills", id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // The metadata is gone even if a locked file remains.
        }
        return true;
    }

    public List<string> Resources(string id)
    {
        var dir = Folder(id);
        return Directory.EnumerateFiles(dir)
            .Where(f => !string.Equals(Path.GetFileName(f), "SKILL.md", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();
    }

    public string PromptFor(IEnumerable<string>? ids)
    {
        var selected = ids?.ToHashSet(StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (var skill in All().Where(s => s.Enabled))
        {
            if (selected is { Count: > 0 } && !selected.Contains(skill.Id)) continue;
            var instructions = ReadInstructions(skill.Id);
            if (instructions.Length == 0) continue;
            builder.AppendLine($"SKILL {skill.Name}:\n{instructions}");
            var resources = Resources(skill.Id);
            if (resources.Count > 0)
                builder.AppendLine("resources: " + string.Join(", ", resources));
        }
        return builder.ToString();
    }
}
