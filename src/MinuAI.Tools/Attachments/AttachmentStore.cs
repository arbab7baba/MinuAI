using System.Text;
using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Attachments;

public sealed class Attachment
{
    public string Id { get; set; } = "att_" + Guid.NewGuid().ToString("n")[..12];
    public string ConversationId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public long Size { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Stores uploaded files under the data folder and keeps their extracted text.</summary>
public sealed class AttachmentStore
{
    private const long MaxBytes = 20 * 1024 * 1024;
    private readonly string _dataDir;
    private readonly string _path;
    private readonly object _gate = new();
    private List<Attachment> _items;

    public AttachmentStore(string dataDir)
    {
        _dataDir = dataDir;
        _path = Path.Combine(dataDir, "attachments.json");
        _items = JsonFile.Load<List<Attachment>>(_path);
    }

    public List<Attachment> List(string conversationId)
    {
        lock (_gate)
            return _items.Where(a => a.ConversationId == conversationId)
                .OrderBy(a => a.CreatedAt).ToList();
    }

    public Attachment? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(a => a.Id == id);
    }

    public Attachment Save(string conversationId, string fileName, byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidOperationException("file_too_large");
        var safe = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safe)) safe = "file.bin";
        var attachment = new Attachment
        {
            ConversationId = conversationId,
            Name = safe,
            Size = bytes.Length
        };
        var dir = Path.Combine(_dataDir, "attachments", attachment.Id);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, safe), bytes);

        var extracted = TextExtractor.Extract(safe, bytes);
        attachment.Kind = extracted.Kind;
        attachment.Note = extracted.Note;
        File.WriteAllText(Path.Combine(dir, "text.txt"), extracted.Text, new UTF8Encoding(false));

        lock (_gate)
        {
            _items.Add(attachment);
            JsonFile.Save(_path, _items);
        }
        return attachment;
    }

    public string Text(string id)
    {
        var path = Path.Combine(_dataDir, "attachments", id, "text.txt");
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
    }

    public string FilePath(string id)
    {
        var attachment = Get(id);
        if (attachment is null) return "";
        return Path.Combine(_dataDir, "attachments", id, attachment.Name);
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(a => a.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            if (!removed) return false;
        }
        try
        {
            var dir = Path.Combine(_dataDir, "attachments", id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // ignore locked files
        }
        return true;
    }

    /// <summary>Builds the text block appended to the user's message.</summary>
    public string PromptFor(IEnumerable<string> ids)
    {
        var builder = new StringBuilder();
        foreach (var id in ids)
        {
            var attachment = Get(id);
            if (attachment is null) continue;
            var text = Text(id);
            builder.AppendLine($"[ATTACHMENT {attachment.Name} · {attachment.Kind} · {attachment.Size} bytes]");
            if (text.Length > 0)
                builder.AppendLine(text.Length > 60_000 ? text[..60_000] + "\n…(truncated)" : text);
            else
                builder.AppendLine("(no text could be extracted" +
                    (attachment.Note.Length > 0 ? ": " + attachment.Note : "") + ")");
            builder.AppendLine();
        }
        return builder.ToString();
    }
}
