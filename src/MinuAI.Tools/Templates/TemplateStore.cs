using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Templates;

public sealed class Template
{
    public string Id { get; set; } = "tpl_" + Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Size { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Copies an existing file into the template library and stamps new files from it.</summary>
public sealed class TemplateStore
{
    private readonly string _dataDir;
    private readonly string _path;
    private readonly object _gate = new();
    private List<Template> _items;

    public TemplateStore(string dataDir)
    {
        _dataDir = dataDir;
        _path = Path.Combine(dataDir, "templates.json");
        _items = JsonFile.Load<List<Template>>(_path);
    }

    public List<Template> All()
    {
        lock (_gate) return _items.OrderByDescending(t => t.CreatedAt).ToList();
    }

    public Template? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(t => t.Id == id);
    }

    public string FilePath(string id) =>
        Path.Combine(_dataDir, "templates", id, Get(id)?.FileName ?? "template.bin");

    public Template Create(string name, string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("source_missing", sourcePath);
        var info = new FileInfo(sourcePath);
        var template = new Template
        {
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(sourcePath) : name.Trim(),
            Kind = info.Extension.TrimStart('.').ToLowerInvariant(),
            FileName = Path.GetFileName(sourcePath),
            Size = info.Length
        };
        var dir = Path.Combine(_dataDir, "templates", template.Id);
        Directory.CreateDirectory(dir);
        File.Copy(sourcePath, Path.Combine(dir, template.FileName), overwrite: true);
        lock (_gate)
        {
            _items.Add(template);
            JsonFile.Save(_path, _items);
        }
        return template;
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(t => t.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            if (!removed) return false;
        }
        try
        {
            var dir = Path.Combine(_dataDir, "templates", id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // ignore locked files
        }
        return true;
    }

    /// <summary>Copies the template into a folder under a new name and returns the path.</summary>
    public string Materialize(string id, string outputDir, string newName)
    {
        var template = Get(id) ?? throw new InvalidOperationException("template_not_found");
        var source = FilePath(id);
        if (!File.Exists(source)) throw new FileNotFoundException("template_file_missing", source);
        Directory.CreateDirectory(outputDir);
        var extension = Path.GetExtension(template.FileName);
        var baseName = string.IsNullOrWhiteSpace(newName) ? template.Name : newName.Trim();
        var target = Path.Combine(outputDir, baseName + extension);
        var index = 1;
        while (File.Exists(target))
            target = Path.Combine(outputDir, baseName + "-" + index++ + extension);
        File.Copy(source, target);
        return target;
    }
}
