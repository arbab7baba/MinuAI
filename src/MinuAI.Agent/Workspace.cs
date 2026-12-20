namespace MinuAI.Agent;

/// <summary>A folder the agent may read and write, and nothing outside it.</summary>
public sealed class Workspace
{
    private readonly string _rootWithSeparator;

    public Workspace(string root)
    {
        Root = Path.GetFullPath(root);
        _rootWithSeparator = Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
    }

    public string Root { get; }

    public static bool TryOpen(string? root, out Workspace workspace, out string error)
    {
        workspace = new Workspace(Path.GetTempPath());
        error = "";
        if (string.IsNullOrWhiteSpace(root)) { error = "workspace_required"; return false; }
        if (!Path.IsPathRooted(root)) { error = "workspace_not_absolute"; return false; }

        string full;
        try { full = Path.GetFullPath(root); }
        catch { error = "workspace_invalid"; return false; }

        if (!Directory.Exists(full)) { error = "workspace_missing"; return false; }
        workspace = new Workspace(full);
        return true;
    }

    /// <summary>Maps a relative path into the workspace, rejecting escapes.</summary>
    public bool TryResolve(string? relative, out string full, out string error)
    {
        full = "";
        error = "";
        if (string.IsNullOrWhiteSpace(relative)) { error = "empty_path"; return false; }
        if (relative.Contains('\0')) { error = "invalid_path"; return false; }
        if (Path.IsPathRooted(relative)) { error = "absolute_path"; return false; }

        string candidate;
        try { candidate = Path.GetFullPath(Path.Combine(Root, relative)); }
        catch { error = "invalid_path"; return false; }

        if (!candidate.StartsWith(_rootWithSeparator, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidate, Root, StringComparison.OrdinalIgnoreCase))
        {
            error = "outside_workspace";
            return false;
        }

        full = candidate;
        return true;
    }

    public string Relative(string full) =>
        Path.GetRelativePath(Root, full).Replace('\\', '/');
}
