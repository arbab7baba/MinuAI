using System.Text;
using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Projects;

public sealed class Project
{
    public string Id { get; set; } = "prj_" + Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    public string WorkspacePath { get; set; } = "";
    public string Model { get; set; } = "";
    public string Instructions { get; set; } = "";
    public List<string> ContextFiles { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Projects bind a workspace folder, context files and instructions. The
/// project memory lives in context.md inside the data folder, and AGENTS.md is
/// read straight from the workspace root.
/// </summary>
public sealed class ProjectStore
{
    private readonly string _dataDir;
    private readonly string _path;
    private readonly object _gate = new();
    private List<Project> _items;

    public ProjectStore(string dataDir)
    {
        _dataDir = dataDir;
        _path = Path.Combine(dataDir, "projects.json");
        _items = JsonFile.Load<List<Project>>(_path);
    }

    public List<Project> All()
    {
        lock (_gate) return _items.OrderByDescending(p => p.CreatedAt).ToList();
    }

    public Project? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(p => p.Id == id);
    }

    public Project Create(string name, string workspacePath, string model, string instructions)
    {
        var project = new Project
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Project" : name.Trim(),
            WorkspacePath = workspacePath ?? "",
            Model = model ?? "",
            Instructions = instructions ?? ""
        };
        lock (_gate)
        {
            _items.Add(project);
            JsonFile.Save(_path, _items);
        }
        return project;
    }

    public bool Update(string id, string? name = null, string? workspacePath = null,
        string? model = null, string? instructions = null, List<string>? contextFiles = null)
    {
        lock (_gate)
        {
            var project = _items.FirstOrDefault(p => p.Id == id);
            if (project is null) return false;
            if (name is not null) project.Name = name.Trim();
            if (workspacePath is not null) project.WorkspacePath = workspacePath;
            if (model is not null) project.Model = model;
            if (instructions is not null) project.Instructions = instructions;
            if (contextFiles is not null) project.ContextFiles = contextFiles;
            JsonFile.Save(_path, _items);
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(p => p.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }

    public string ContextPath(string id)
    {
        var dir = Path.Combine(_dataDir, "projects", id);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "context.md");
    }

    public string ReadContext(string id)
    {
        var path = ContextPath(id);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
    }

    public void WriteContext(string id, string text)
    {
        File.WriteAllText(ContextPath(id), text ?? "", new UTF8Encoding(false));
    }

    /// <summary>Reads AGENTS.md from the workspace root, if it exists.</summary>
    public static string ReadAgentsMd(string? workspacePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return "";
        foreach (var name in new[] { "AGENTS.md", "agents.md", "Agents.md" })
        {
            var path = Path.Combine(workspacePath, name);
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                return text.Length > 20_000 ? text[..20_000] : text;
            }
        }
        return "";
    }

    /// <summary>Builds the system prompt additions for one project.</summary>
    public string PromptFor(string? projectId)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return "";
        var project = Get(projectId);
        if (project is null) return "";

        var builder = new StringBuilder();
        builder.AppendLine("PROJECT: " + project.Name);
        if (!string.IsNullOrWhiteSpace(project.Instructions))
            builder.AppendLine("PROJECT INSTRUCTIONS:\n" + project.Instructions);

        var agents = ReadAgentsMd(project.WorkspacePath);
        if (agents.Length > 0)
            builder.AppendLine("AGENTS.md (must be followed):\n" + agents);

        var context = ReadContext(project.Id);
        if (context.Length > 0)
            builder.AppendLine("PROJECT MEMORY (context.md):\n" + context);

        foreach (var file in project.ContextFiles.Take(12))
        {
            try
            {
                var full = Path.IsPathRooted(file)
                    ? file
                    : Path.Combine(project.WorkspacePath, file);
                if (!File.Exists(full)) continue;
                var info = new FileInfo(full);
                if (info.Length > 200_000) continue;
                var text = File.ReadAllText(full, Encoding.UTF8);
                builder.AppendLine($"CONTEXT FILE {file}:\n{text}");
            }
            catch
            {
                // A missing or binary context file must not break the prompt.
            }
        }
        return builder.ToString();
    }
}
