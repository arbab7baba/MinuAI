using System.Text;
using System.Text.Json;

namespace MinuAI.Agent;

/// <summary>One recorded file change, enough to show a diff and undo it.</summary>
public sealed class CheckpointEntry
{
    public string Id { get; set; } = "";
    public string RunId { get; set; } = "";
    public string TaskId { get; set; } = "";
    /// <summary>Path relative to the workspace, with forward slashes.</summary>
    public string Path { get; set; } = "";
    /// <summary>Absolute path at the time of the write; used by revert.</summary>
    public string FullPath { get; set; } = "";
    /// <summary>Absolute workspace root, so revert can refuse an escaped path.</summary>
    public string Root { get; set; } = "";
    public bool Created { get; set; }
    public long OldBytes { get; set; }
    public long NewBytes { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    public string Diff { get; set; } = "";
    public string At { get; set; } = "";
    public bool Reverted { get; set; }
}

internal sealed class CheckpointFile
{
    public List<CheckpointEntry> Entries { get; set; } = new();
}

/// <summary>
/// Keeps the previous bytes of every file the agent writes, plus a unified diff,
/// so a run can be inspected and undone. Metadata lives in checkpoints.json and
/// the original bytes live in checkpoints/&lt;id&gt;.orig.
/// </summary>
public sealed class CheckpointStore
{
    private const int MaxEntries = 1000;
    private const int MaxDiffChars = 20_000;
    private const int MaxTextBytes = 400_000;

    private readonly string _dir;
    private readonly string _file;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public CheckpointStore(string dataDir)
    {
        _dir = System.IO.Path.Combine(dataDir, "checkpoints");
        _file = System.IO.Path.Combine(dataDir, "checkpoints.json");
        Directory.CreateDirectory(_dir);
    }

    /// <summary>
    /// Records a write. Must be called with the old bytes (before the write) and
    /// the new text (after it). Returns the stored entry.
    /// </summary>
    public CheckpointEntry Record(
        string runId, string taskId, string root, string fullPath, string relativePath,
        byte[]? oldBytes, string newText)
    {
        var entry = new CheckpointEntry
        {
            Id = "ckp_" + Guid.NewGuid().ToString("n")[..12],
            RunId = runId,
            TaskId = taskId,
            Path = relativePath,
            FullPath = fullPath,
            Root = root,
            Created = oldBytes is null,
            OldBytes = oldBytes?.LongLength ?? 0,
            NewBytes = Encoding.UTF8.GetByteCount(newText),
            At = DateTimeOffset.UtcNow.ToString("O")
        };

        if (oldBytes is not null)
        {
            try { File.WriteAllBytes(BlobPath(entry.Id), oldBytes); }
            catch { /* the diff and the revert marker still work without the blob */ }
        }

        // A created file is shown as a diff from empty, so the review UI shows
        // exactly what the agent added instead of an empty panel.
        var oldText = oldBytes is null
            ? ""
            : oldBytes.Length > MaxTextBytes ? null : Decode(oldBytes);
        var diff = oldText is null
            ? "(binary or large file)"
            : UnifiedDiff.Create(relativePath, oldText, newText);
        entry.Diff = diff.Length > MaxDiffChars ? diff[..MaxDiffChars] + "\n…(truncated)" : diff;
        Count(entry, diff);

        lock (_gate)
        {
            var data = Load();
            data.Entries.Add(entry);
            Trim(data);
            Save(data);
        }
        return entry;
    }

    public IReadOnlyList<CheckpointEntry> List(string? runId = null)
    {
        lock (_gate)
        {
            var data = Load();
            return data.Entries
                .Where(entry => runId is null || entry.RunId == runId)
                .OrderByDescending(entry => entry.At, StringComparer.Ordinal)
                .ToArray();
        }
    }

    public CheckpointEntry? Get(string id)
    {
        lock (_gate)
            return Load().Entries.FirstOrDefault(e => e.Id == id);
    }

    /// <summary>Restores the previous bytes, or deletes a file the run created.</summary>
    public (bool Ok, string Error) Revert(string id)
    {
        CheckpointEntry? entry;
        lock (_gate) entry = Load().Entries.FirstOrDefault(e => e.Id == id);
        if (entry is null) return (false, "checkpoint_not_found");
        if (entry.Reverted) return (false, "already_reverted");
        if (!IsInside(entry.Root, entry.FullPath)) return (false, "outside_workspace");

        try
        {
            if (entry.Created)
            {
                if (File.Exists(entry.FullPath)) File.Delete(entry.FullPath);
            }
            else
            {
                var blob = BlobPath(entry.Id);
                if (!File.Exists(blob)) return (false, "snapshot_missing");
                var directory = System.IO.Path.GetDirectoryName(entry.FullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(entry.FullPath, File.ReadAllBytes(blob));
            }
        }
        catch (Exception ex)
        {
            return (false, "revert_failed: " + ex.Message);
        }

        lock (_gate)
        {
            var data = Load();
            var stored = data.Entries.FirstOrDefault(e => e.Id == id);
            if (stored is not null) stored.Reverted = true;
            Save(data);
        }
        return (true, "");
    }

    private CheckpointFile Load()
    {
        try
        {
            if (!File.Exists(_file)) return new CheckpointFile();
            var json = File.ReadAllText(_file, Encoding.UTF8);
            return JsonSerializer.Deserialize<CheckpointFile>(json, Options) ?? new CheckpointFile();
        }
        catch
        {
            return new CheckpointFile();
        }
    }

    private void Save(CheckpointFile data)
    {
        var directory = System.IO.Path.GetDirectoryName(_file);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, Options), new UTF8Encoding(false));
        File.Move(temp, _file, overwrite: true);
    }

    private string BlobPath(string id) => System.IO.Path.Combine(_dir, id + ".orig");

    private static bool IsInside(string root, string path)
    {
        if (root.Length == 0 || path.Length == 0) return false;
        try
        {
            var fullRoot = System.IO.Path.GetFullPath(root)
                .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            var fullPath = System.IO.Path.GetFullPath(path);
            return fullPath.StartsWith(fullRoot + System.IO.Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? Decode(byte[] bytes)
    {
        var text = new UTF8Encoding(false, false).GetString(bytes);
        return text.Contains('\0') ? null : text;
    }

    private static void Count(CheckpointEntry entry, string diff)
    {
        var added = 0;
        var removed = 0;
        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("+++", StringComparison.Ordinal) ||
                line.StartsWith("---", StringComparison.Ordinal)) continue;
            if (line.StartsWith('+')) added++;
            else if (line.StartsWith('-')) removed++;
        }
        entry.Added = added;
        entry.Removed = removed;
    }

    private void Trim(CheckpointFile data)
    {
        if (data.Entries.Count <= MaxEntries) return;
        var drop = data.Entries.Count - MaxEntries;
        for (var index = 0; index < drop; index++)
        {
            try
            {
                var blob = BlobPath(data.Entries[index].Id);
                if (File.Exists(blob)) File.Delete(blob);
            }
            catch { }
        }
        data.Entries.RemoveRange(0, drop);
    }
}

/// <summary>
/// Single-hunk unified diff: trims the common prefix and suffix and shows the
/// changed block with three lines of context. Enough to review an edit.
/// </summary>
public static class UnifiedDiff
{
    private const int Context = 3;

    public static string Create(string path, string oldText, string newText)
    {
        if (string.Equals(oldText, newText, StringComparison.Ordinal)) return "";

        var a = Split(oldText);
        var b = Split(newText);

        var prefix = 0;
        while (prefix < a.Length && prefix < b.Length &&
               string.Equals(a[prefix], b[prefix], StringComparison.Ordinal)) prefix++;

        var suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix &&
               string.Equals(a[a.Length - 1 - suffix], b[b.Length - 1 - suffix], StringComparison.Ordinal))
            suffix++;

        var oldMid = a.AsSpan(prefix, a.Length - prefix - suffix);
        var newMid = b.AsSpan(prefix, b.Length - prefix - suffix);
        var before = Math.Min(Context, prefix);
        var after = Math.Min(Context, suffix);
        var start = prefix - before;
        var oldCount = oldMid.Length + before + after;
        var newCount = newMid.Length + before + after;

        var builder = new StringBuilder();
        builder.Append("--- a/").Append(path).Append('\n');
        builder.Append("+++ b/").Append(path).Append('\n');
        builder.Append("@@ -").Append(start + 1).Append(',').Append(oldCount)
            .Append(" +").Append(start + 1).Append(',').Append(newCount).Append(" @@\n");
        for (var index = start; index < prefix; index++)
            builder.Append(' ').Append(a[index]).Append('\n');
        foreach (var line in oldMid) builder.Append('-').Append(line).Append('\n');
        foreach (var line in newMid) builder.Append('+').Append(line).Append('\n');
        for (var index = a.Length - suffix; index < a.Length - suffix + after; index++)
            builder.Append(' ').Append(a[index]).Append('\n');
        return builder.ToString();
    }

    private static string[] Split(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }
}
