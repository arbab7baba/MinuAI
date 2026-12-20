using System.Text;
using MinuAI.Agent;
using MinuAI.Computer;
using MinuAI.Core;
using MinuAI.Core.Chat;
using MinuAI.Tools.Projects;

namespace MinuAI.Tools.Search;

public sealed record SearchHit(
    string Source,
    string Title,
    string Snippet,
    string Route,
    long CreatedAt);

/// <summary>
/// One query across chats, Cowork jobs, Computer Use runs, project files and
/// settings. Everything is local; nothing is sent anywhere.
/// </summary>
public sealed class SearchService
{
    private static readonly string[] SkipDirs = { "bin", "obj", ".git", "node_modules", ".vs", "dist" };
    private static readonly string[] TextExtensions =
    {
        ".md", ".txt", ".json", ".cs", ".js", ".ts", ".html", ".css", ".csv", ".xml",
        ".yml", ".yaml", ".ps1", ".py", ".sql", ".log", ".ini", ".toml"
    };

    private readonly ChatStore _chats;
    private readonly CoworkStore _cowork;
    private readonly ComputerStore _computer;
    private readonly ProjectStore _projects;
    private readonly Func<AppState> _state;

    public SearchService(ChatStore chats, CoworkStore cowork, ComputerStore computer,
        ProjectStore projects, Func<AppState> state)
    {
        _chats = chats;
        _cowork = cowork;
        _computer = computer;
        _projects = projects;
        _state = state;
    }

    public List<SearchHit> Search(string query, int limit = 60)
    {
        var hits = new List<SearchHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        var trimmed = query.Trim();

        foreach (var hit in _chats.Search(trimmed, limit))
            hits.Add(new SearchHit("chat", hit.ConversationTitle, hit.Snippet,
                "chat/" + hit.ConversationId, hit.CreatedAt));

        foreach (var hit in _cowork.Search(trimmed, limit))
            hits.Add(new SearchHit("cowork", hit.RunTitle, hit.Snippet,
                "cowork/" + hit.RunId, hit.CreatedAt));

        foreach (var hit in _computer.Search(trimmed, limit))
            hits.Add(new SearchHit("computer", hit.Kind, hit.Snippet,
                "computer/" + hit.RunId, hit.CreatedAt));

        hits.AddRange(SearchSettings(trimmed));
        hits.AddRange(SearchFiles(trimmed, 40));

        return hits.OrderByDescending(h => h.CreatedAt).Take(limit).ToList();
    }

    private IEnumerable<SearchHit> SearchSettings(string query)
    {
        var state = _state();
        foreach (var provider in state.Providers)
        {
            if (Contains(provider.Name, query))
                yield return new SearchHit("settings", provider.Name,
                    "provider · " + provider.BaseUrl, "settings/connections", 0);
            foreach (var account in provider.Accounts)
                if (Contains(account.Name, query))
                    yield return new SearchHit("settings", account.Name,
                        "account in " + provider.Name, "settings/connections", 0);
        }
        foreach (var model in state.Models)
            if (Contains(model.ModelId, query) || Contains(model.DisplayName, query))
                yield return new SearchHit("settings", model.ModelId,
                    "model · " + (model.DisplayName ?? ""), "settings/models", 0);
        foreach (var key in state.ClientKeys)
            if (Contains(key.Name, query))
                yield return new SearchHit("settings", key.Name,
                    "api key · " + key.Prefix, "settings/keys", 0);
        foreach (var project in _projects.All())
            if (Contains(project.Name, query) || Contains(project.WorkspacePath, query))
                yield return new SearchHit("project", project.Name,
                    project.WorkspacePath, "settings/projects", 0);
    }

    private IEnumerable<SearchHit> SearchFiles(string query, int limit)
    {
        var results = new List<SearchHit>();
        foreach (var project in _projects.All())
        {
            if (string.IsNullOrWhiteSpace(project.WorkspacePath) ||
                !Directory.Exists(project.WorkspacePath)) continue;
            Walk(project, project.WorkspacePath, query, results, limit, 0);
            if (results.Count >= limit) break;
        }
        return results;
    }

    private static void Walk(Project project, string directory, string query,
        List<SearchHit> results, int limit, int depth)
    {
        if (depth > 4 || results.Count >= limit) return;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(directory); }
        catch { return; }
        foreach (var file in files)
        {
            if (results.Count >= limit) return;
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (!TextExtensions.Contains(extension)) continue;
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 1_000_000) continue;
                var text = File.ReadAllText(file, Encoding.UTF8);
                var index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                var start = Math.Max(0, index - 60);
                var length = Math.Min(text.Length - start, 200);
                var snippet = text.Substring(start, length).Replace('\n', ' ').Replace('\r', ' ');
                results.Add(new SearchHit("file",
                    Path.GetRelativePath(project.WorkspacePath, file).Replace('\\', '/'),
                    (start > 0 ? "…" : "") + snippet + "…",
                    "settings/projects", 0));
            }
            catch
            {
                // unreadable or binary file
            }
        }
        IEnumerable<string> directories;
        try { directories = Directory.EnumerateDirectories(directory); }
        catch { return; }
        foreach (var child in directories)
        {
            var name = Path.GetFileName(child);
            if (SkipDirs.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            Walk(project, child, query, results, limit, depth + 1);
        }
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrEmpty(value) &&
        value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
